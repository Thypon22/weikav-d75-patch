using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using BetterD75.Device;

namespace BetterD75.Lighting;

public enum DeviceState { Searching, Connected, Paused, Error }

/// <summary>
/// Renders the active profile at a fixed rate and streams it to the keyboard.
/// Runs on its own thread; key events are queued from the input thread.
/// </summary>
public sealed class LightingEngine : IDisposable
{
    private const int N = D75Device.MatrixLength;

    private readonly AppConfig _config;
    private readonly Thread _thread;
    private readonly ConcurrentQueue<(int Index, bool Down)> _keys = new();
    private readonly ManualResetEventSlim _wake = new(false);
    private readonly object _frameLock = new();
    private readonly Rgbf[] _out = new Rgbf[N];
    private readonly Rgbf[] _layerColor = new Rgbf[N];
    private readonly float[] _layerAlpha = new float[N];
    private readonly byte[] _frame = new byte[N * 3];
    private readonly byte[] _previewFrame = new byte[N * 3];
    private readonly FrameContext _ctx = new();
    private volatile bool _stop, _paused;
    private volatile Profile? _profile;
    private volatile int _applyFallbackRequest;
    private D75Device? _device;
    private DeviceState _state = DeviceState.Searching;

    public event Action<DeviceState>? StateChanged;

    public LightingEngine(AppConfig config)
    {
        _config = config;
        _thread = new Thread(Run) { IsBackground = true, Name = "Better D75 engine", Priority = ThreadPriority.AboveNormal };
    }

    public DeviceState State => _state;
    public Profile? Profile { get => _profile; set => _profile = value; }
    public double MeasuredFps { get; private set; }

    public bool Paused
    {
        get => _paused;
        set
        {
            if (_paused == value) return;
            _paused = value;
            if (value) Interlocked.Exchange(ref _applyFallbackRequest, 1);
            _wake.Set();
        }
    }

    public void Start() => _thread.Start();

    /// <summary>True when only a 2.4 GHz receiver that cannot configure the keyboard is connected.</summary>
    public bool UnsupportedDongle { get; private set; }

    /// <summary>True when the keyboard is connected through the 2.4 GHz receiver.</summary>
    public bool Wireless => _device?.Wireless == true;

    /// <summary>True when effects are streamed live (always on the cable; on 2.4 GHz only with the experimental option).</summary>
    public bool IsStreaming => _device is { } d && (!d.Wireless || (_config.WirelessStreaming && d.CanConfigure && d.CanStream));

    /// <summary>
    /// True on a 2.4 GHz receiver without the configuration channel: nothing can be stored in the keyboard, and
    /// streaming without the 08 06 header freezes the keyboard (tested on real hardware, 0.8.1), so nothing is sent at all:
    /// the keyboard keeps its own stored lighting.
    /// </summary>
    public bool StreamOnlyReceiver => _device is { Wireless: true, CanConfigure: false };

    /// <summary>Raised (engine thread) when the connection appears, disappears or changes between cable and 2.4 GHz.</summary>
    public event Action? WirelessChanged;

    private Profile? _staticApplied;
    private int _sentStandbyMinutes = -1;

    private static readonly int[] LightOffMinutes = { 1, 2, 5, 10, 15, 20, 25, 30 };

    /// <summary>
    /// The keyboard's own light-off timer (2 min from the factory). On the cable Better D75 streams and handles standby itself,
    /// so the keyboard's timer goes to its maximum. On 2.4 GHz nothing is streamed: the keyboard's timer is the standby.
    /// Sleep stays at 5 minutes, as in the vendor app (battery).
    /// </summary>
    private void ApplyIdleTimers()
    {
        if (_device == null) return;
        int minutes = _config.StandbyMinutes;
        int index = 7;
        if (_device.Wireless && minutes > 0)
        {
            index = Array.FindIndex(LightOffMinutes, m => m >= minutes);
            if (index < 0) index = 7;
        }
        try { _device.SetIdleTimers(index, 1); } catch { }
        _sentStandbyMinutes = minutes;
    }

    /// <summary>Re-applies the stored lighting on 2.4 GHz (after a settings change).</summary>
    public void RefreshStaticLighting() { _staticApplied = null; _wake.Set(); }

    private readonly ConcurrentQueue<(Action<D75Device> Work, System.Threading.Tasks.TaskCompletionSource<bool> Done)> _jobs = new();

    /// <summary>Runs a command on the keyboard from the engine thread, between two frames. Result is false when no keyboard is connected.</summary>
    public System.Threading.Tasks.Task<bool> RunOnDevice(Action<D75Device> work)
    {
        var tcs = new System.Threading.Tasks.TaskCompletionSource<bool>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
        _jobs.Enqueue((work, tcs));
        _wake.Set();
        return tcs.Task;
    }

    public void PostKey(int index, bool down)
    {
        if ((uint)index < N) _keys.Enqueue((index, down));
        Volatile.Write(ref _lastKeyTicks, Stopwatch.GetTimestamp());
    }

    private long _lastKeyTicks;

    private int _held;
    private long _lastReleaseTicks;

    /// <summary>Any key pressed or released on the keyboard (not only the lit ones): used to keep the USB quiet while keys are held.</summary>
    public void PostHeld(bool down)
    {
        long t = Stopwatch.GetTimestamp();
        if (down) Interlocked.Increment(ref _held);
        else
        {
            if (Interlocked.Decrement(ref _held) < 0) Interlocked.Exchange(ref _held, 0);
            Volatile.Write(ref _lastReleaseTicks, t);
        }
        Volatile.Write(ref _lastKeyTicks, t);
    }

    /// <summary>Longest pause in sending while a key stays held (a held key, or a release the keyboard never reported).</summary>
    private const double MaxHoldOffSeconds = 0.75;

    /// <summary>Quiet time after a key release, so the next press is not reported while the keyboard is busy with colours.</summary>
    private const double ReleaseQuietSeconds = 0.03;

    /// <summary>
    /// With "typing first" on, nothing is sent while a key is held: a colour packet arriving while a key is down can make
    /// the keyboard report the release late, and Windows then repeats the letter (coooooome).
    /// </summary>
    private bool HoldOff
    {
        get
        {
            if (!_config.TypingSafe) return false;
            if (Stopwatch.GetElapsedTime(Volatile.Read(ref _lastReleaseTicks)).TotalSeconds < ReleaseQuietSeconds) return true;
            double sinceKey = Stopwatch.GetElapsedTime(Volatile.Read(ref _lastKeyTicks)).TotalSeconds;
            // a release lost while Windows was locked or on a UAC prompt must not slow things down forever
            if (sinceKey > 3) Interlocked.Exchange(ref _held, 0);
            return Volatile.Read(ref _held) > 0 && sinceKey < MaxHoldOffSeconds;
        }
    }

    /// <summary>Updates per second while typing, when <see cref="AppConfig.TypingSafe"/> is on.</summary>
    public const int TypingFps = 15;

    private bool IsTyping => Stopwatch.GetElapsedTime(Volatile.Read(ref _lastKeyTicks)).TotalSeconds < 1.5;

    /// <summary>Copy of the last rendered frame (RGB bytes per matrix index), for the on-screen preview.</summary>
    public void CopyPreview(byte[] target)
    {
        lock (_frameLock) Buffer.BlockCopy(_previewFrame, 0, target, 0, Math.Min(target.Length, _previewFrame.Length));
    }

    private void SetState(DeviceState s)
    {
        if (_state == s) return;
        _state = s;
        StateChanged?.Invoke(s);
    }

    [System.Runtime.InteropServices.DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint ms);
    [System.Runtime.InteropServices.DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint ms);

    /// <summary>Effects and on-screen preview are computed at this rate, independently of what is sent to the keyboard.</summary>
    public const int RenderFps = 60;

    /// <summary>An unchanged frame is re-sent at most this often, so the keyboard never drops out of streaming mode.</summary>
    private const double KeepAliveSeconds = 1.0;

    private void Run()
    {
        timeBeginPeriod(1); // 1 ms sleep resolution, otherwise Windows rounds waits up to ~16 ms
        var clock = Stopwatch.StartNew();
        double last = 0, nextConnectTry = 0, fpsWindowStart = 0, lastSend = double.NegativeInfinity, nextWiredCheck = 0, lastStaticApply = double.NegativeInfinity;
        int sentFrames = 0;
        var lastSent = new byte[_frame.Length];
        bool hasSent = false;

        while (!_stop)
        {
            double now = clock.Elapsed.TotalSeconds;

            if (_device == null && now >= nextConnectTry)
            {
                try { _device = D75Device.TryOpen(); } catch { _device = null; }
                if (_device == null) { try { UnsupportedDongle = D75Device.IsUnsupportedDonglePresent(); } catch { UnsupportedDongle = false; } }
                else UnsupportedDongle = false;
                nextConnectTry = now + 2;
                hasSent = false;
                if (_device != null)
                {
                    ApplyIdleTimers();
                    _staticApplied = null;
                    nextWiredCheck = now + 5;
                    SetState(_paused ? DeviceState.Paused : DeviceState.Connected);
                }
                else SetState(DeviceState.Searching);
                WirelessChanged?.Invoke();
            }

            if (_device != null && _sentStandbyMinutes != _config.StandbyMinutes) ApplyIdleTimers();

            // on 2.4 GHz, switch to the cable as soon as it is plugged in
            if (_device is { Wireless: true } && now >= nextWiredCheck)
            {
                nextWiredCheck = now + 5;
                bool wired = false;
                try { wired = D75Device.IsWiredPresent(); } catch { }
                if (wired) { DropDevice(); nextConnectTry = now; continue; }
            }

            if (Interlocked.Exchange(ref _applyFallbackRequest, 0) == 1) { ApplyFallback(); hasSent = false; }

            while (_jobs.TryDequeue(out var job))
            {
                if (_device == null) { job.Done.TrySetResult(false); continue; }
                try { job.Work(_device); job.Done.TrySetResult(true); }
                catch (Exception ex) { job.Done.TrySetException(ex); }
                hasSent = false;
            }

            // render even without a device, so the preview keeps working
            _ctx.Dt = Math.Clamp(now - last, 0, 0.25);
            _ctx.Time = now;
            last = now;
            RenderFrame();

            // Send to the keyboard at most Fps times per second and only when the colours changed:
            // every packet keeps the keyboard's controller busy, and it shares the USB interface with the keys.
            if (_device is { CanConfigure: false } && !IsStreaming)
            {
                // receiver that can only pass keys through: never write anything to it
                SetState(_paused ? DeviceState.Paused : DeviceState.Connected);
            }
            else if (_device != null && !_paused && !IsStreaming)
            {
                // standby without streaming: switch the stored lighting off, and back on at the first touch
                if (_standbyAsleep != _staticAsleep)
                {
                    _staticAsleep = _standbyAsleep;
                    if (_staticAsleep) { try { _device.SetStaticColors(new byte[N * 3], 0); } catch { } }
                    else _staticApplied = null;
                }
                // 2.4 GHz without streaming: put the chosen stored lighting on the keyboard once (again after a profile change)
                if (!_staticAsleep && !InStandby && _staticApplied != _profile && now - lastStaticApply > 0.5)
                {
                    ApplyFallback();
                    _staticApplied = _profile;
                    lastStaticApply = now;
                }
                SetState(DeviceState.Connected);
            }
            else if (_device != null && !_paused)
            {
                int fps = _config.TypingSafe && IsTyping ? Math.Min(_config.Fps, TypingFps) : _config.Fps;
                if (_device.Wireless) fps = Math.Min(fps, AppConfig.WirelessFps);
                bool due = now - lastSend >= 1.0 / fps - 0.002;
                bool changed = !hasSent || !_frame.AsSpan().SequenceEqual(lastSent);
                if (due && !HoldOff && (changed || now - lastSend >= KeepAliveSeconds))
                {
                    try
                    {
                        _device.SendFrame(_frame);
                        _frame.CopyTo(lastSent, 0);
                        hasSent = true;
                        lastSend = now;
                        sentFrames++;
                        SetState(DeviceState.Connected);
                    }
                    catch
                    {
                        DropDevice();
                        nextConnectTry = now + 1;
                    }
                }
            }
            else if (_device != null) { SetState(DeviceState.Paused); hasSent = false; }

            if (now - fpsWindowStart >= 1) { MeasuredFps = sentFrames / (now - fpsWindowStart); sentFrames = 0; fpsWindowStart = now; }

            double sleep = 1.0 / RenderFps - (clock.Elapsed.TotalSeconds - now);
            if (sleep > 0.0005) _wake.Wait(TimeSpan.FromSeconds(sleep));
            _wake.Reset();
        }

        // shutting down: leave the keyboard on its fallback lighting
        ApplyFallback();
        DropDevice();
        timeEndPeriod(1);
    }

    private void DropDevice()
    {
        try { _device?.Dispose(); } catch { }
        bool had = _device != null;
        _device = null;
        SetState(DeviceState.Searching);
        if (had) WirelessChanged?.Invoke();
    }

    private void RenderFrame()
    {
        var profile = _profile;
        Array.Clear(_out);

        if (profile != null)
        {
            lock (profile.Sync)
            {
                var layers = profile.Layers;
                while (_keys.TryDequeue(out var ev))
                    foreach (var l in layers) if (l.Enabled && l.IsInteractive) l.OnKey(_ctx, ev.Index, ev.Down);

                foreach (var layer in layers)
                {
                    if (!layer.Enabled || layer.Opacity == 0) continue;
                    Array.Clear(_layerAlpha);
                    layer.Render(_ctx, _layerColor, _layerAlpha);
                    float op = layer.Opacity / 100f;
                    bool all = layer.AllKeys;
                    var keys = layer.Keys;
                    foreach (int i in FrameContext.KeyIndices)
                    {
                        float a = _layerAlpha[i] * op;
                        if (a <= 0 || (!all && !keys.Contains(i))) continue;
                        var c = _layerColor[i];
                        if (layer.Blend == BlendMode.Add)
                            _out[i] = new Rgbf(Math.Min(1, _out[i].R + c.R * a), Math.Min(1, _out[i].G + c.G * a), Math.Min(1, _out[i].B + c.B * a));
                        else
                            _out[i] = Rgbf.Lerp(_out[i], c, Math.Min(1, a));
                    }
                }
            }
        }
        else
        {
            while (_keys.TryDequeue(out _)) { }
        }

        UpdateStandby();
        float bright = _config.Brightness / 100f * (float)_standbyLevel;
        lock (_frameLock)
        {
            Array.Clear(_frame);
            foreach (int i in FrameContext.KeyIndices)
            {
                var c = _out[i];
                _previewFrame[3 * i] = ColorUtil.ToByte(c.R);
                _previewFrame[3 * i + 1] = ColorUtil.ToByte(c.G);
                _previewFrame[3 * i + 2] = ColorUtil.ToByte(c.B);
                byte r = ColorUtil.ToByte(c.R * bright), g = ColorUtil.ToByte(c.G * bright), b = ColorUtil.ToByte(c.B * bright);
                WriteLed(i, r, g, b);
                var extra = KeyLayout.ByIndex[i]!.ExtraLeds;
                if (extra != null) foreach (int e in extra) WriteLed(e, r, g, b);
            }
        }
    }

    // ------------------------------------------------------------------ standby

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct LASTINPUTINFO { public uint cbSize, dwTime; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

    private double _standbyLevel = 1;
    private volatile bool _standbyAsleep;
    private bool _staticAsleep;

    /// <summary>True while the lights are dimmed for inactivity.</summary>
    public bool InStandby => _standbyLevel < 0.999;

    /// <summary>Seconds since the last mouse or keyboard input anywhere in the session.</summary>
    private static double IdleSeconds()
    {
        var li = new LASTINPUTINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref li)) return 0;
        return unchecked((uint)Environment.TickCount - li.dwTime) / 1000.0;
    }

    private void UpdateStandby()
    {
        int minutes = _config.StandbyMinutes;
        bool asleep = minutes > 0 && IdleSeconds() >= minutes * 60;
        _standbyAsleep = asleep;
        double target = asleep ? 0 : 1;
        // fade out slowly (1.5 s), wake up fast (0.15 s)
        double step = _ctx.Dt / (asleep ? 1.5 : 0.15);
        _standbyLevel = target > _standbyLevel ? Math.Min(target, _standbyLevel + step) : Math.Max(target, _standbyLevel - step);
    }

    private void WriteLed(int i, byte r, byte g, byte b)
    {
        _frame[3 * i] = r; _frame[3 * i + 1] = g; _frame[3 * i + 2] = b;
    }

    /// <summary>Puts the keyboard on the lighting it keeps when Better D75 is not streaming.</summary>
    private void ApplyFallback()
    {
        if (_device is not { CanConfigure: true }) return;
        var f = _config.Fallback;
        try
        {
            switch (f.Mode)
            {
                case FallbackMode.HardwareEffect:
                    _device.SetHardwareEffect(f.Effect, f.ColorIndex, f.Brightness, f.Speed);
                    break;
                case FallbackMode.Snapshot:
                    byte[] snap;
                    lock (_frameLock) snap = (byte[])_frame.Clone();
                    _device.SetStaticColors(snap, 4);
                    break;
                case FallbackMode.Off:
                    _device.SetStaticColors(new byte[N * 3], 0);
                    break;
            }
        }
        catch { /* keyboard unplugged: nothing to restore */ }
    }

    /// <summary>Applies the fallback now (from the settings page) without stopping the engine.</summary>
    public void RequestFallbackPreview() { Interlocked.Exchange(ref _applyFallbackRequest, 1); _wake.Set(); }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        if (_thread.IsAlive) _thread.Join(3000);
    }
}
