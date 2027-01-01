using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

// WinMM indices can change after unplugging a device. Persist the endpoint ID only.
static class Outputs
{
    [DllImport("winmm.dll")] static extern int waveOutGetNumDevs();
    [DllImport("winmm.dll")] static extern int waveOutMessage(IntPtr device, uint msg, out int index, out int flags);
    [DllImport("winmm.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern int waveOutMessage(IntPtr device, uint msg, [Out] StringBuilder id, int bytes);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Caps
    {
        public ushort manufacturer, product;
        public uint version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name;
        public uint formats;
        public ushort channels, reserved;
        public uint support;
    }
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int waveOutGetDevCaps(IntPtr index, out Caps caps, int size);

    public static int Default => waveOutMessage(new IntPtr(-1), 0x2015, out int index, out _) == 0 ? index : -1;
    static string Id(int index)
    {
        var id = new StringBuilder(512);
        return waveOutMessage(new IntPtr(index), 0x811, id, id.Capacity * 2) == 0 ? id.ToString() : null;
    }
    public static IEnumerable<(int index, string id, string name)> List()
    {
        int count = waveOutGetNumDevs();
        for (int i = 0; i < count; i++)
        {
            string id = Id(i);
            if (!string.IsNullOrEmpty(id) && waveOutGetDevCaps(new IntPtr(i), out var caps, Marshal.SizeOf(typeof(Caps))) == 0)
                yield return (i, id, caps.name);
        }
    }
    public static int Resolve(string id)
    {
        int main = Default;
        if (main >= 0 && !string.IsNullOrEmpty(id))
            foreach (var d in List()) if (d.id == id && d.index != main) return d.index;
        return -1;
    }
    public static bool Matches(int index, string id)
    {
        int main = Default;
        return main >= 0 && main != index && Id(index) == id;
    }
}
