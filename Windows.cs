// Finds installed programs and open windows by spoken name, and switches, starts, sizes and splits them.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;
using Microsoft.Win32;

static class Apps
{
    public class App { public string Name, Id; }
    public class Win { public IntPtr Handle; public string Title; public List<string> Names = new List<string>(); }
    public class Found { public App App; public Win Window; public string Name { get { return App != null ? App.Name : Window.Names[0]; } } }

    static readonly object gate = new object();
    static List<App> list = new List<App>(); static DateTime loaded = DateTime.MinValue;
    static readonly Dictionary<string, string> describe = new Dictionary<string, string>();

    // ------------------------------------------------ what is installed
    public static List<App> All()
    {
        lock (gate) { if (list.Count > 0) return list; }
        Load(); lock (gate) return list;
    }
    public static void Load() // the same list the Start menu uses, Store apps included
    {
        List<App> l = new List<App>();
        Thread t = new Thread(delegate()
        {
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                foreach (dynamic i in shell.NameSpace("shell:AppsFolder").Items())
                {
                    App a = new App(); a.Name = i.Name; a.Id = i.Path;
                    if (!Regex.IsMatch(a.Name, @"uninstall|read ?me|website|documentation|release notes|manual\b|\bhelp\b|on the web|^about ", RegexOptions.IgnoreCase) && !a.Id.StartsWith("http")) l.Add(a);
                }
            }
            catch (Exception e) { Log.Write("Listing programs: " + e.GetType().Name); }
        });
        t.IsBackground = true; t.SetApartmentState(ApartmentState.STA); t.Start();
        if (!t.Join(15000)) return;
        l.Sort(delegate(App a, App b) { return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase); });
        lock (gate) { list = l; loaded = DateTime.Now; }
    }
    static string DefaultBrowser()
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice"))
            using (RegistryKey c = Registry.ClassesRoot.OpenSubKey((string)k.GetValue("ProgId") + @"\shell\open\command"))
                return Path.GetFileNameWithoutExtension(Regex.Match((string)c.GetValue(null), "[^\"]+\\.exe", RegexOptions.IgnoreCase).Value);
        }
        catch { return "edge"; }
    }

    // ------------------------------------------------ what is open, front to back
    public static List<Win> Open()
    {
        List<Win> l = new List<Win>();
        EnumWindows(delegate(IntPtr h, IntPtr x)
        {
            if (!IsAppWindow(h)) return true;
            Win w = new Win(); w.Handle = h; w.Title = Title(h);
            uint pid; GetWindowThreadProcessId(h, out pid);
            string path = ProcessPath(pid);
            if (path != null && !path.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
            {
                string d; lock (describe) if (!describe.TryGetValue(path, out d)) { try { d = FileVersionInfo.GetVersionInfo(path).FileDescription; } catch { d = null; } describe[path] = d; }
                if (!string.IsNullOrWhiteSpace(d)) w.Names.Add(d);
                w.Names.Add(Path.GetFileNameWithoutExtension(path));
            }
            // "Documents - File Explorer": the program's name is the last part of the title
            string[] parts = Regex.Split(w.Title, @" [-\u2013\u2014|] ");
            w.Names.Add(parts[parts.Length - 1].Trim());
            l.Add(w); return true;
        }, IntPtr.Zero);
        return l;
    }
    public static Rectangle Box(IntPtr h)
    {
        RECT r; if (h == IntPtr.Zero || (DwmGetWindowAttribute(h, 9, out r, 16) != 0 && !GetWindowRect(h, out r))) return Rectangle.Empty;
        return Rectangle.FromLTRB(r.L, r.T, r.R, r.B);
    }
    public static string Describe(IntPtr h) // for training
    {
        uint pid; GetWindowThreadProcessId(h, out pid); Rectangle r = Box(h);
        return "    program: " + (ProcessPath(pid) ?? "unknown") + "\r\n    window: \"" + Title(h) + "\" class=" + Class(h) + " at " + r.X + "," + r.Y + " size " + r.Width + "x" + r.Height + (IsZoomed(h) ? " maximized" : "") + "\r\n";
    }
    public static bool SeeHidden;                 // only for a self test that keeps its window out of the way
    static bool IsAppWindow(IntPtr h)
    {
        if (!IsWindowVisible(h) || GetWindow(h, 4) != IntPtr.Zero || (GetWindowLong(h, -20) & 0x80) != 0 || GetWindowTextLength(h) == 0) return false;
        int cloaked; if (DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0 && !SeeHidden) return false;
        string n = Class(h);
        return n != "Progman" && n != "WorkerW" && n != "Shell_TrayWnd" && n != "Windows.UI.Core.CoreWindow";
    }
    public static string Class(IntPtr h) { StringBuilder c = new StringBuilder(64); GetClassName(h, c, 64); return c.ToString(); }
    public static bool IsWeb(string cls) { return cls.StartsWith("Chrome_WidgetWin") || cls == "MozillaWindowClass"; } // browsers, and apps built from web pages such as Discord
    static string Title(IntPtr h) { StringBuilder b = new StringBuilder(512); GetWindowText(h, b, 512); return b.ToString(); }
    static string ProcessPath(uint pid)
    {
        IntPtr p = OpenProcess(0x1000, false, pid); if (p == IntPtr.Zero) return null;
        try { StringBuilder b = new StringBuilder(1024); int n = b.Capacity; return QueryFullProcessImageName(p, 0, b, ref n) ? b.ToString() : null; }
        finally { Native.CloseHandle(p); }
    }

    // ------------------------------------------------ matching what was said to a name
    public static string Norm(string s) { return Regex.Replace(Regex.Replace(s.ToLowerInvariant(), @"[^\w]+|_", " "), @"\s+", " ").Trim(); }
    static string Said(string s)
    {
        s = Norm(s);
        s = Regex.Replace(s, @"^(?:(?:up|the|my|a) )+| (?:app|application|program|please|now|for me|window)$", "");
        switch (s)
        {
            case "browser": case "web browser": case "internet": case "web": case "internet browser": return Norm(DefaultBrowser());
            case "files": case "file": case "folders": case "folder": case "explorer": case "file manager": case "documents": return "file explorer";
            case "vs code": case "v s code": case "code": return "visual studio code";
            case "steam app": return "steam"; case "calc": return "calculator"; case "o b s": return "obs studio";
            case "note pad": case "notes": return "notepad"; case "command prompt": case "cmd": return "command prompt";
            default: return s;
        }
    }
    public static string Bones(string s) { s = s.Replace(" ", "").Replace((char)116, (char)100).Replace((char)112, (char)98); // t sounds like d, and p like b
        return s.Length == 0 ? "" : s[0] + Regex.Replace(Regex.Replace(s.Substring(1), "[aeiouyhw]", ""), @"(.)\1+", "$1"); }

    // 100 is a perfect match. Below 65 is treated as no match.
    public static int Score(string said, string name)
    {
        string a = Norm(said), b = Norm(name); if (a.Length == 0 || b.Length == 0) return 0;
        string ja = a.Replace(" ", ""), jb = b.Replace(" ", "");
        if (a == b) return 100; if (ja == jb) return 98;
        int extra = Math.Min(12, Math.Abs(jb.Length - ja.Length) / 2);
        if (b.StartsWith(a + " ") || (ja.Length >= 4 && jb.StartsWith(ja))) return 92 - extra;
        if ((" " + b + " ").Contains(" " + a + " ")) return 88 - extra;
        int best = 0;
        // Misheard names keep their consonants: "cloud" and "Claude" are both c-l-d.
        string bone = Bones(a);
        if (bone.Length >= 3) { if (bone == Bones(b)) best = 78; else if (a.IndexOf(' ') < 0 && b.IndexOf(' ') > 0 && bone == Bones(b.Split(' ')[0])) best = 70; }
        if (ja.Length >= 4) { double r = 1 - Distance(ja, jb) / (double)Math.Max(ja.Length, jb.Length); if (r >= 0.75) best = Math.Max(best, (int)(100 * r) - 8); }
        return best;
    }
    static int Distance(string a, string b)
    {
        int[] p = new int[b.Length + 1]; for (int j = 0; j <= b.Length; j++) p[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            int d = p[0]; p[0] = i;
            for (int j = 1; j <= b.Length; j++) { int u = p[j]; p[j] = Math.Min(Math.Min(p[j] + 1, p[j - 1] + 1), d + (a[i - 1] == b[j - 1] ? 0 : 1)); d = u; }
        }
        return p[b.Length];
    }
    static int Best(string said, List<string> names) { int m = 0; foreach (string n in names) m = Math.Max(m, Score(said, n)); return m; }

    // An open window if there is one, otherwise the installed program. Null if nothing is close enough.
    public static Found Find(string spoken, bool openOnly, int least)
    {
        string said = Said(spoken); if (said.Length == 0) return null;
        App app = null; int appScore = 0;
        foreach (App a in All()) { int s = Score(said, a.Name); if (s > appScore) { appScore = s; app = a; } }
        Win win = null; int winScore = 0; Win own = null;
        foreach (Win w in Open())
        {
            int s = Best(said, w.Names); if (s > winScore) { winScore = s; win = w; }
            if (own == null && app != null && Best(app.Name, w.Names) >= 80) own = w;
        }
        Found f = new Found();
        if (winScore >= least && winScore >= appScore) f.Window = win;
        else if (appScore >= least) { f.App = app; f.Window = own; }
        else return null;
        if (openOnly && f.Window == null) return null;
        return f;
    }
    // True only when the program's name really contains the words, so "explore" on a web page is not File Explorer.
    public static bool IsProgram(string spoken)
    {
        Found f = Find(spoken, false, 80); if (f == null) return false;
        List<string> names = new List<string>(); if (f.App != null) names.Add(f.App.Name); if (f.Window != null) names.AddRange(f.Window.Names);
        string said = Said(spoken);
        foreach (string n in names) if (Score(said, n) >= 98 || (" " + Norm(n) + " ").Contains(" " + said + " ")) return true;
        return false;
    }
    public static bool Exists(string spoken)
    {
        foreach (string s in spoken.Split((char)124)) if (s.Length > 0 && Find(s, false, 65) == null) return false;
        return true;
    }

    // ------------------------------------------------ doing it
    // Returns a short note for the badge. what may be one name, or two separated by a bar for split screen.
    public static string Do(string verb, string what)
    {
        Pointer.RealPixels();
        if (verb == "open")
        {
            Found f = Find(what, false, 65);
            if (!IsProgram(what)) // "open holiday" while Claude is in front
            {
                Win c = Chats.Window(false); string chat = c == null ? null : Chats.Go(c, what, 75); if (chat != null) return chat;
            }
            if (f == null && (DateTime.Now - loaded).TotalSeconds > 30) { Load(); f = Find(what, false, 65); } // maybe just installed
            if (f == null) return "Can't find " + what;
            // Remember the name for next time, unless it was only a rough guess.
            string known = Find(what, false, 78) != null && Learned.Add(what, f.Name) ? " (learned)" : "";
            if (f.Window != null) return Focus(f.Window.Handle) ? f.Name + known : "Windows blocked switching to " + f.Name;
            Launch(f.App); return "Opening " + f.Name + known;
        }
        if (verb == "clear")
        {
            if (!InText()) return "Not in a text box";
            Keyboard.Press("ctrl+a delete"); return null;
        }
        if (verb == "forget") return Learned.Forget(what) ? "Forgot " + what : "Never learned " + what;
        if (verb == "untrain") return Trigger.Forget();
        if (verb == "custom") return Custom.Do(what);
        if (verb == "chat") return Chats.Go(what);
        if (verb == "tab") return Tabs.Go(what);
        if (verb == "search") return Web.Search(what);
        if (verb == "link") return Web.Go(what);
        if (verb == "middle") return OnScreen.Middle();
        if (verb == "goto" || verb == "clickon" || verb == "press") return OnScreen.Go(what, verb);
        if (verb == "play" || verb == "pause") return Media.Do(verb);
        if (verb == "pair")
        {
            string[] n = what.Split((char)124); IntPtr a, b;
            if (n[0].Length == 0) a = Front(); else { a = Bring(n[0]); if (a == IntPtr.Zero) return "Can't open " + n[0]; }
            b = Bring(n[1]); if (b == IntPtr.Zero) return "Can't open " + n[1];
            if (a == b || a == IntPtr.Zero) return "Need two windows";
            Place(b, 0.5, 0, 0.5, 1); Place(a, 0, 0, 0.5, 1); Focus(b); Focus(a); return null;
        }
        IntPtr h; 
        if (string.IsNullOrEmpty(what)) { h = Front(); if (h == IntPtr.Zero) return "No window"; }
        else
        {
            Found f = Find(what, true, verb == "close" ? 85 : 65); // closing needs a clear match
            if (f == null) return what + " isn't open";
            h = f.Window.Handle;
        }
        switch (verb)
        {
            case "minimize": ShowWindowAsync(h, 6); return null;
            case "maximize": Focus(h); ShowWindowAsync(h, 3); return null;
            case "restore": ShowWindowAsync(h, 9); return null;
            case "close": PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero); return null; // same as the X button, so apps can still ask to save
            case "left": Place(h, 0, 0, 0.5, 1); return null;
            case "right": Place(h, 0.5, 0, 0.5, 1); return null;
            case "tophalf": Place(h, 0, 0, 1, 0.5); return null;
            case "bottomhalf": Place(h, 0, 0.5, 1, 0.5); return null;
            case "split": // this window and the one behind it
                foreach (Win w in Open()) if (w.Handle != h && !IsIconic(w.Handle)) { Place(w.Handle, 0.5, 0, 0.5, 1); Place(h, 0, 0, 0.5, 1); Focus(w.Handle); Focus(h); return null; }
                Place(h, 0, 0, 0.5, 1); return "Only one window open";
        }
        return null;
    }
    // "Select all, delete" in File Explorer would delete every file, so check what has the focus first.
    static bool InText()
    {
        string c = Class(Native.GetForegroundWindow()); bool yes = false;
        Thread t = new Thread(delegate() { try { yes = Editable(AutomationElement.FocusedElement, c); } catch (Exception) { } });
        t.IsBackground = true; t.Start(); t.Join(2000); return yes;
    }
    public static bool Editable(AutomationElement e, string cls)
    {
        ControlType k = e.Current.ControlType; object p; bool known = e.TryGetCurrentPattern(ValuePattern.Pattern, out p), locked = known && ((ValuePattern)p).Current.IsReadOnly;
        if (locked) return false; // includes a web page itself, where "delete" could remove whatever is selected on it
        if (k == ControlType.Edit || k == ControlType.ComboBox) return true;
        if (IsWeb(cls)) return (known || e.TryGetCurrentPattern(TextPattern.Pattern, out p)) && (k == ControlType.Document || k == ControlType.Group || k == ControlType.Custom);
        if (k == ControlType.Document) return true;
        // Some editors describe themselves loosely, but so do some lists of files. Only allow what is clearly for text.
        IntPtr h = new IntPtr(e.Current.NativeWindowHandle); object q;
        bool text = known || e.TryGetCurrentPattern(TextPattern.Pattern, out q) || (h != IntPtr.Zero && Regex.IsMatch(Class(h), "edit|scintilla|memo|richtext", RegexOptions.IgnoreCase));
        bool files = cls == "CabinetWClass" || cls == "ExploreWClass" || cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "#32770"; // the last is open and save boxes
        return text && !files && (k == ControlType.Group || k == ControlType.Text || k == ControlType.Custom || k == ControlType.Pane);
    }
    public static void Launch(App a) { Process.Start("explorer.exe", "\"shell:AppsFolder\\" + a.Id + "\""); }
    static IntPtr Bring(string name) // the program's window, starting it first if needed
    {
        Found f = Find(name, false, 65); if (f == null) return IntPtr.Zero;
        if (f.Window != null) return f.Window.Handle;
        Launch(f.App);
        for (int i = 0; i < 40; i++) { Thread.Sleep(250); Found g = Find(f.App.Name, true, 80); if (g != null) { Thread.Sleep(400); return g.Window.Handle; } }
        return IntPtr.Zero;
    }
    public static IntPtr Front()
    {
        IntPtr h = Owner(Native.GetForegroundWindow());
        if (h != IntPtr.Zero && IsAppWindow(h)) return h;
        foreach (Win w in Open()) if (!IsIconic(w.Handle)) return w.Handle;
        return IntPtr.Zero;
    }
    public static IntPtr Owner(IntPtr h) // the main window that a dialog or pop-up belongs to
    {
        h = GetAncestor(h, 2); for (int i = 0; i < 10; i++) { IntPtr o = GetWindow(h, 4); if (o == IntPtr.Zero || !IsWindowVisible(o)) break; h = o; }
        return h;
    }
    public static bool Focus(IntPtr h)
    {
        if (IsIconic(h)) { ShowWindowAsync(h, 9); Thread.Sleep(150); }
        for (int i = 0; i < 3; i++)
        {
            Pointer.Nudge(); // Windows only lets a program change the front window if it made the latest input
            SetForegroundWindow(h); Thread.Sleep(60);
            if (Owner(Native.GetForegroundWindow()) == Owner(h)) return true;
        }
        return false;
    }
    static void Place(IntPtr h, double x, double y, double w, double t)
    {
        MONITORINFO m = new MONITORINFO(); m.Size = Marshal.SizeOf(m); if (!GetMonitorInfo(MonitorFromWindow(h, 2), ref m)) return;
        if (IsIconic(h) || IsZoomed(h)) { ShowWindow(h, 9); Thread.Sleep(200); }
        // Windows adds an invisible border around windows; allow for it so the halves meet exactly.
        RECT o, v; int l = 0, r = 0, u = 0, d = 0;
        if (GetWindowRect(h, out o) && DwmGetWindowAttribute(h, 9, out v, 16) == 0) { l = v.L - o.L; u = v.T - o.T; r = o.R - v.R; d = o.B - v.B; }
        int W = m.Work.R - m.Work.L, H = m.Work.B - m.Work.T;
        SetWindowPos(h, IntPtr.Zero, m.Work.L + (int)(W * x) - l, m.Work.T + (int)(H * y) - u, (int)(W * w) + l + r, (int)(H * t) + u + d, 0x14);
    }

    // ------------------------------------------------ Windows API
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int Size; public RECT All, Work; public int Flags; }
    delegate bool EnumProc(IntPtr h, IntPtr x);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr x);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint c);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint c);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder b, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder b, int n);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int c);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h, int c);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int t, uint flags);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint f);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO i);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int n);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT v, int n);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint a, bool i, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr p, int f, StringBuilder b, ref int n);
}
