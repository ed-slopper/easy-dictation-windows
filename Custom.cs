// Your own commands, usually made from a training recording. Kept in my-commands.txt next to Dictate.exe, one per line:
//   boat game = run D:\games\boat\play.bat; wait Boat Game - Brave; fullscreen
// Steps: run (a file or web address), wait (for a window with these words in its title, then switch to it), fullscreen,
// press (keys, such as ctrl+t), pause (milliseconds). Changes to the file count straight away.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

static class Custom
{
    static readonly string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "my-commands.txt");
    static readonly object gate = new object();
    static readonly Regex Verb = new Regex(@"^(?:please\W+)?(?:(?:open|play|start|launch|run)\W+(?:up\W+)?(?:the\W+|my\W+)?|the\W+)", RegexOptions.IgnoreCase);
    static Dictionary<string, string> all = new Dictionary<string, string>(); static DateTime read; static bool fixedList;

    public static void Use(params string[] lines) { lock (gate) { all = Parse(lines); fixedList = true; } } // for self tests
    static Dictionary<string, string> Parse(string[] lines)
    {
        Dictionary<string, string> d = new Dictionary<string, string>();
        foreach (string line in lines)
        {
            int i = line.IndexOf('='); if (i < 1 || line.TrimStart().StartsWith("#")) continue;
            string say = Apps.Norm(line.Substring(0, i)); if (say.Length > 1) d[say] = line.Substring(i + 1).Trim();
        }
        return d;
    }
    static Dictionary<string, string> All()
    {
        if (fixedList) return all;
        try
        {
            DateTime t = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            if (t != read) { all = t == DateTime.MinValue ? new Dictionary<string, string>() : Parse(File.ReadAllLines(path, Encoding.UTF8)); read = t; }
        }
        catch (IOException) { Log.Write("Could not read my-commands.txt."); }
        return all;
    }
    public static string[] List() { lock (gate) { List<string> l = new List<string>(All().Keys); l.Sort(); return l.ToArray(); } }

    // Length of one of your commands at the start of the text, with nothing after it but another command. 0 if there is none.
    public static int Match(string text, out string name)
    {
        name = null; Match v = Verb.Match(text); string rest = text.Substring(v.Length);
        Match m = Regex.Match(rest, @"^[^,.;:!?]{2,60}?(?:\W+please)?" + Rule.End, RegexOptions.IgnoreCase); if (!m.Success) return 0;
        string said = Regex.Replace(Apps.Norm(m.Value), " please$", ""); int best = 77; // "BoatGame" is close enough to "boat game"
        lock (gate) foreach (string k in All().Keys)
        {
            // Only the whole name counts, not a longer or shorter one that begins the same way.
            int s = Math.Abs(k.Replace(" ", "").Length - said.Replace(" ", "").Length) > 2 ? 0 : Apps.Score(said, k); if (s > best) { best = s; name = k; }
        }
        return name == null ? 0 : v.Length + m.Length;
    }

    static int turn;
    public static string Do(string name)
    {
        string steps; lock (gate) if (!All().TryGetValue(name, out steps)) return "No command called " + name;
        int mine = Interlocked.Increment(ref turn);
        Thread t = new Thread(delegate() { string e = Steps(steps, delegate { return mine != turn; }); if (e != null) Log.Write("Your command \"" + name + "\": " + e); });
        t.IsBackground = true; t.Start(); return "Starting " + name; // waiting for a window must not hold up other commands
    }
    // Null if every step worked.
    public static string Steps(string steps, Func<bool> stop)
    {
        Pointer.RealPixels(); IntPtr w = IntPtr.Zero; string[] list = steps.Split(';');
        for (int at = 0; at < list.Length; at++)
        {
            string s = list[at].Trim(); if (s.Length == 0) continue; if (stop()) return "stopped, because another one was started";
            int i = s.IndexOf(' '); string verb = (i < 0 ? s : s.Substring(0, i)).ToLowerInvariant(), what = i < 0 ? "" : s.Substring(i + 1).Trim().Trim('"');
            try
            {
                if (verb == "run")
                {
                    // If it is still running and its browser tab is still there, go back to that instead of starting it twice.
                    string next = at + 1 < list.Length ? list[at + 1].Trim() : "";
                    if (next.StartsWith("wait ", StringComparison.OrdinalIgnoreCase) && Running(what) && Tabs.Back(Regex.Replace(next.Substring(5).Trim(), @" [-\u2013\u2014] [^-\u2013\u2014]+$", ""))) continue;
                    ProcessStartInfo p = new ProcessStartInfo(what); p.UseShellExecute = true; if (File.Exists(what)) p.WorkingDirectory = Path.GetDirectoryName(what);
                    Process.Start(p);
                }
                else if (verb == "wait")
                {
                    w = IntPtr.Zero;
                    for (int n = 0; n < 160 && w == IntPtr.Zero && !stop(); n++)
                    {
                        foreach (Apps.Win o in Apps.Open()) if (w == IntPtr.Zero && o.Title.IndexOf(what, StringComparison.OrdinalIgnoreCase) >= 0) w = o.Handle;
                        if (w == IntPtr.Zero) Thread.Sleep(250);
                    }
                    if (w == IntPtr.Zero) return "no window called " + what;
                    Thread.Sleep(400); if (!Apps.Focus(w)) return "can't switch to " + what;
                }
                else if (verb == "fullscreen") { if (!IsFull(w == IntPtr.Zero ? Apps.Front() : w)) Keyboard.Press("f11"); }
                else if (verb == "press") Keyboard.Press(what.ToLowerInvariant());
                else if (verb == "pause") Thread.Sleep(Math.Min(10000, int.Parse(what)));
                else return "unknown step: " + s;
            }
            catch (Exception e) { return s + ": " + e.GetType().Name; }
        }
        return null;
    }
    public static bool Running(string file) // is this script or program running now?
    {
        if (!File.Exists(file)) return false;
        try
        {
            using (ManagementObjectSearcher q = new ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE CommandLine IS NOT NULL")) using (ManagementObjectCollection l = q.Get())
                foreach (ManagementBaseObject p in l) if (((string)p["CommandLine"]).IndexOf(file, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        }
        catch (Exception e) { Log.Write("Checking what is running: " + e.GetType().Name); }
        return false;
    }
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    public static bool IsFull(IntPtr h) { return (GetWindowLong(h, -16) & 0xC00000) == 0; } // a full-screen browser has no title bar, and F11 would undo it
}
