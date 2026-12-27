// Mutes the PC's sound while you are typing by voice, and puts it back afterwards.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

static class Hush
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Finder { }
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFinder { [PreserveSig] int EnumAudioEndpoints(int flow, int state, out IDevices list); }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevices { [PreserveSig] int GetCount(out int n); [PreserveSig] int Item(int i, out IDevice d); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice
    {
        [PreserveSig] int Activate(ref Guid id, int context, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        [PreserveSig] int OpenPropertyStore(int access, out IntPtr store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IVolume // only SetMute and GetMute are used; the rest keep them in the right place
    {
        void A(); void B(); void C(); void D(); void E(); void F(); void G(); void H(); void I(); void J(); void K();
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool on, ref Guid from);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool on);
    }

    // What was muted here, also kept in a file so that a crash cannot leave the PC silent: the next start puts it back.
    static readonly string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "muted-by-dictate.txt");
    static readonly object gate = new object();
    static volatile bool want; static bool now;

    static Dictionary<string, IVolume> Speakers()
    {
        Dictionary<string, IVolume> d = new Dictionary<string, IVolume>(); IDevices l; int n;
        if (((IFinder)new Finder()).EnumAudioEndpoints(0, 1, out l) != 0 || l.GetCount(out n) != 0) return d;
        for (int i = 0; i < n; i++)
        {
            IDevice v; string id; object o; Guid g = typeof(IVolume).GUID;
            if (l.Item(i, out v) == 0 && v.GetId(out id) == 0 && v.Activate(ref g, 23, IntPtr.Zero, out o) == 0) d[id] = (IVolume)o;
        }
        return d;
    }
    // For the self test: which speakers there are, and whether each is muted.
    public static Dictionary<string, bool> State() { Dictionary<string, bool> d = new Dictionary<string, bool>(); foreach (KeyValuePair<string, IVolume> s in Speakers()) { bool m; s.Value.GetMute(out m); d[s.Key] = m; } return d; }

    public static void Set(bool on) // returns at once
    {
        if (want == on) return; want = on;
        ThreadPool.QueueUserWorkItem(delegate { Apply(); });
    }
    public static void Apply()
    {
        lock (gate)
        {
            if (want == now) return;
            try { if (want) Mute(); else Restore(); now = want; } catch (Exception e) { Log.Write("Muting other sound: " + e.GetType().Name); }
        }
    }
    static void Mute()
    {
        Dictionary<string, IVolume> all = Speakers(); List<string> mine = new List<string>(); Guid none = Guid.Empty;
        foreach (KeyValuePair<string, IVolume> s in all) { bool m; if (s.Value.GetMute(out m) == 0 && !m) mine.Add(s.Key); } // already muted ones stay that way afterwards
        File.WriteAllLines(path, mine.ToArray()); // first, in case of a crash
        foreach (string id in mine) all[id].SetMute(true, ref none);
    }
    // Also run at every start, in case the last run ended while things were muted.
    public static void Restore()
    {
        lock (gate)
        {
            if (!File.Exists(path)) return; Guid none = Guid.Empty; Dictionary<string, IVolume> all = Speakers();
            foreach (string id in File.ReadAllLines(path)) { IVolume v; if (all.TryGetValue(id, out v)) v.SetMute(false, ref none); }
            File.Delete(path);
        }
    }
    public static void Off() { want = false; Apply(); } // waits until it is done, for when Dictate closes
}
