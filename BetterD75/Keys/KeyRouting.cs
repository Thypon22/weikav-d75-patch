using System;
using BetterD75.Device;

namespace BetterD75.Keys;

/// <summary>
/// Raw Input only sees what the keyboard sends. After a remap the physical key differs from the code it sends,
/// so this table finds the physical key (matrix index) behind each code, for reactive lighting.
/// </summary>
public static class KeyRouting
{
    private static volatile int[] _hidToIndex = Build(null);

    public static void Update(KeyMapConfig? map) => _hidToIndex = Build(map);

    public static int IndexFromHid(int hid) => (uint)hid < 256u ? _hidToIndex[hid] : -1;

    private static int[] Build(KeyMapConfig? map)
    {
        var a = new int[256];
        Array.Fill(a, -1);
        foreach (var k in KeyLayout.Keys)
        {
            int d = KeyCodes.Default[k.Index];
            if (d > 0 && d < 256 && a[d] < 0) a[d] = k.Index;
        }
        if (map == null) return a;

        // keys that no longer send their default code
        foreach (var (idx, act) in map.Normal)
        {
            if (KeyLayout.ByIndex[idx] == null || act.Kind == KeyActionKind.Default) continue;
            int d = KeyCodes.Default[idx];
            if (d > 0 && a[d] == idx) a[d] = -1;
        }
        // ...and the codes they send now
        foreach (var (idx, act) in map.Normal)
        {
            if (KeyLayout.ByIndex[idx] == null) continue;
            if (act.Kind is KeyActionKind.Key or KeyActionKind.Shortcut && act.Code > 0 && act.Code < 256)
                a[act.Code] = idx;
        }
        return a;
    }
}
