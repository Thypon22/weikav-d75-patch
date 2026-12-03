using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using BetterD75.Device;

namespace BetterD75.Input;

/// <summary>
/// Receives key presses from every keyboard in the background through Raw Input (no hooks, nothing injected),
/// and reports the D75 matrix index of the key. Raw Input tells which keyboard sent the key, so presses on
/// other keyboards can be ignored. Auto-repeat is filtered out.
/// </summary>
public sealed class RawKeyboard : IDisposable
{
    private const int WM_INPUT = 0x00FF;
    private const uint RID_INPUT = 0x10000003, RIDI_DEVICENAME = 0x20000007, RIM_TYPEKEYBOARD = 1;
    private const uint RIDEV_INPUTSINK = 0x00000100;
    private const ushort RI_KEY_BREAK = 1, RI_KEY_E0 = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTHEADER { public uint Type, Size; public IntPtr Device, WParam; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWKEYBOARD { public ushort MakeCode, Flags, Reserved, VKey; public uint Message, ExtraInformation; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);
    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(IntPtr hRawInput, uint command, IntPtr data, ref uint size, uint headerSize);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, IntPtr data, ref uint size);

    private readonly HwndSource _window;
    private readonly Dictionary<IntPtr, bool> _isD75 = new();
    private readonly bool[] _down = new bool[D75Device.MatrixLength];
    private IntPtr _buffer = Marshal.AllocHGlobal(256);
    private uint _bufferSize = 256;

    private readonly bool[] _hidDown = new bool[256];

    /// <summary>(matrix index of the physical key, pressed)</summary>
    public event Action<int, bool>? Key;

    /// <summary>(HID usage the keyboard sent, pressed): used to record macros and pick keys by pressing them.</summary>
    public event Action<int, bool>? Output;

    /// <summary>When true, keys from other keyboards are ignored.</summary>
    public bool OnlyD75 { get; set; } = true;

    public RawKeyboard()
    {
        var p = new HwndSourceParameters("BetterD75.RawInput") { Width = 0, Height = 0, WindowStyle = 0 };
        _window = new HwndSource(p);
        _window.AddHook(WndProc);
        var dev = new[] { new RAWINPUTDEVICE { UsagePage = 0x01, Usage = 0x06, Flags = RIDEV_INPUTSINK, Target = _window.Handle } };
        if (!RegisterRawInputDevices(dev, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>()))
            throw new InvalidOperationException("Raw Input registration failed: " + Marshal.GetLastWin32Error());
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_INPUT) return IntPtr.Zero;
        uint headerSize = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
        uint size = 0;
        GetRawInputData(lParam, RID_INPUT, IntPtr.Zero, ref size, headerSize);
        if (size == 0) return IntPtr.Zero;
        if (size > _bufferSize) { Marshal.FreeHGlobal(_buffer); _buffer = Marshal.AllocHGlobal((int)size); _bufferSize = size; }
        if (GetRawInputData(lParam, RID_INPUT, _buffer, ref size, headerSize) != size) return IntPtr.Zero;

        var header = Marshal.PtrToStructure<RAWINPUTHEADER>(_buffer);
        if (header.Type != RIM_TYPEKEYBOARD) return IntPtr.Zero;
        var kb = Marshal.PtrToStructure<RAWKEYBOARD>(_buffer + (int)headerSize);

        if (OnlyD75 && header.Device != IntPtr.Zero && !IsD75(header.Device)) return IntPtr.Zero;

        int hid = Keys.KeyCodes.HidFromScanCode(kb.MakeCode, (kb.Flags & RI_KEY_E0) != 0);
        if (hid <= 0 || hid > 255) return IntPtr.Zero;
        bool down = (kb.Flags & RI_KEY_BREAK) == 0;
        if (_hidDown[hid] == down) return IntPtr.Zero; // auto-repeat
        _hidDown[hid] = down;
        Output?.Invoke(hid, down);

        // the keyboard reports what a key sends, which may be remapped: find the physical key for the lighting
        int index = Keys.KeyRouting.IndexFromHid(hid);
        if (index < 0) return IntPtr.Zero;
        if (_down[index] == down) return IntPtr.Zero;
        _down[index] = down;
        Key?.Invoke(index, down);
        return IntPtr.Zero;
    }

    private bool IsD75(IntPtr device)
    {
        if (_isD75.TryGetValue(device, out bool known)) return known;
        uint chars = 0;
        GetRawInputDeviceInfo(device, RIDI_DEVICENAME, IntPtr.Zero, ref chars);
        bool result = false;
        if (chars > 0)
        {
            IntPtr name = Marshal.AllocHGlobal((int)chars * 2 + 2);
            try
            {
                if (GetRawInputDeviceInfo(device, RIDI_DEVICENAME, name, ref chars) != unchecked((uint)-1))
                {
                    string n = Marshal.PtrToStringUni(name) ?? "";
                    // cable (0351) or 2.4 GHz receiver (0352)
                    result = n.Contains("VID_0603&PID_0351", StringComparison.OrdinalIgnoreCase)
                          || n.Contains("VID_0603&PID_0352", StringComparison.OrdinalIgnoreCase);
                }
            }
            finally { Marshal.FreeHGlobal(name); }
        }
        _isD75[device] = result;
        return result;
    }

    public void Dispose()
    {
        _window.Dispose();
        if (_buffer != IntPtr.Zero) { Marshal.FreeHGlobal(_buffer); _buffer = IntPtr.Zero; }
    }
}
