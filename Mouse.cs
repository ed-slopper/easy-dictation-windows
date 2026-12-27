// Mouse mode: "Siri, mouse", then plain words such as "up", "left a lot", "closer", "click".
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;

class MouseOp
{
    public string Name; public int X, Y;
    public MouseOp(string n, int x, int y) { Name = n; X = x; Y = y; }
    public override string ToString() { return Name == "move" || Name == "spot" ? Name + " " + X + "," + Y : Name; }
}

static class MouseWords
{
    const int Step = 150, Little = 40, Lot = 450;  // pixels
    const string Number = @"\d+|one|two|to|too|three|four|for|five|six|seven|eight|nine|ten|twenty|fifty|a hundred|one hundred|hundred";
    // Places on the screen: "top left", "bottom middle screen", "right side", "middle of the screen", "bottom".
    const string End = @"(?:\W+(?:corner|side|edge|part))?(?:\W+(?:of|on)\W+(?:the\W+|my\W+)?screen|\W+screen)?\b";
    const string Spot = @"(?:to\W+(?:the\W+)?)?(?:" +
        @"(?<v>top|upper|bottom|bottoms|button|lower)\W+(?<h>left|lift|right|write|middle|center|centre)" + End +
        @"|(?<v>middle|center|centre)[ -](?<h>left|lift|right|write)" + End +
        @"|(?<h>left|right)\W+(?:side|edge)" + End +
        @"|(?<v>middle|center|centre)\W+(?:of\W+(?:the\W+|my\W+)?)?screen\b" +
        @"|(?<v>top|bottom)" + End + ")";
    static readonly Regex Word = new Regex(
        @"\G\W*(?:(?:and|then|now|please|go|move|the|mouse|cursor|okay|ok|further|farther)\b\W*)*(?:(?<right>(?:right|write)\W?(?:click|quick))\b|(?<spot>" + Spot + @")|" +
        @"(?<dir>up|down|town|left|lift|right|write|rite)\b(?:\W+(?:by\W+)?(?:(?<little>just a little|a little bit|a little|little|a tiny bit|a bit|slightly)|(?<lot>a lot more|a lot|alot|a whole lot|far|way more|lots)|further|farther|(?<num>" + Number + @")(?:\W+(?:pixels?|times?|steps?))?)\b)?" +
        @"|(?<double>double\W?(?:click|quick|tap))\b" +
        @"|(?<click>click|clicks|clicked|quick|clique|press|tap|select|click it|click that)\b(?:\W+(?:it|that|here))?" +
        @"|(?<closer>closer|close her|closure|closest|close|nearest|nearer|snap|next|next one|next button|another|other one)\b(?:\W+one\b)?" +
        @"|(?<again>again|more|keep going|same again)\b" +
        @"|(?<scroll>scroll(?:ed)?)\W+(?<way>up|down)\b|(?<center>center|centre|middle)\b" +
        @"|(?<hold>hold|drag|grab)\b|(?<drop>let go|drop|release)\b" +
        @"|(?<stop>stop|stop it|done|i'm done|finished|finish|exit|quit|end|mouse off|stop mouse|that's it|that's all|shut up)\b)", RegexOptions.IgnoreCase);
    static readonly Regex Tail = new Regex(@"\G\W*(?:(?:and|please|now)\W*)*$", RegexOptions.IgnoreCase);

    // Null unless every word is a mouse word, so ordinary talk in the room does nothing.
    public static List<MouseOp> Parse(string s)
    {
        if (Commands.IsMiddle(s)) return null;    // "click the middle" is one command, not a click and then a move
        List<MouseOp> ops = new List<MouseOp>(); int at = 0;
        while (!Tail.IsMatch(s, at))
        {
            Match m = Word.Match(s, at);
            if (!m.Success || m.Length == 0) return null;
            at = m.Index + m.Length;
            if (m.Groups["spot"].Success)
            {
                string v = m.Groups["v"].Value.ToLowerInvariant(), h = m.Groups["h"].Value.ToLowerInvariant();
                ops.Add(new MouseOp("spot", h.StartsWith("l") ? 5 : h == "right" || h == "write" ? 95 : 50,
                    v == "top" || v == "upper" ? 5 : v.StartsWith("b") || v == "lower" ? 95 : 50));
            }
            else if (m.Groups["dir"].Success)
            {
                int d = Step;
                if (m.Groups["little"].Success) d = Little;
                else if (m.Groups["lot"].Success) d = Lot;
                else if (m.Groups["num"].Success) { int n = Value(m.Groups["num"].Value); d = n >= 20 ? Math.Min(n, 5000) : n * Step; }
                char c = char.ToLowerInvariant(m.Groups["dir"].Value[0]);
                ops.Add(new MouseOp("move", c == 'l' ? -d : c == 'r' || c == 'w' ? d : 0, c == 'u' ? -d : c == 'd' || c == 't' ? d : 0));
            }
            else if (m.Groups["scroll"].Success) ops.Add(new MouseOp("scroll" + m.Groups["way"].Value.ToLowerInvariant(), 0, 0));
            else foreach (string g in new string[] { "double", "right", "click", "closer", "again", "center", "hold", "drop", "stop" })
                if (m.Groups[g].Success) { ops.Add(new MouseOp(g == "double" ? "doubleclick" : g == "right" ? "rightclick" : g, 0, 0)); break; }
        }
        return ops.Count > 0 ? ops : null;
    }
    static int Value(string s)
    {
        int n; if (int.TryParse(s, out n)) return n;
        switch (s.ToLowerInvariant())
        {
            case "one": return 1; case "two": case "to": case "too": return 2; case "three": return 3; case "four": case "for": return 4;
            case "five": return 5; case "six": return 6; case "seven": return 7; case "eight": return 8; case "nine": return 9;
            case "ten": return 10; case "twenty": return 20; case "fifty": return 50; default: return s.Length > 99 ? 1 : 100;
        }
    }
}

// Moves and clicks the real mouse. Used from one thread at a time.
static class Pointer
{
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public uint type; public MI mi; }
    [StructLayout(LayoutKind.Sequential)] struct MI { public int dx, dy; public int mouseData; public uint dwFlags, time; public IntPtr extra; }
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, MOUSEINPUT[] i, int size);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int Size; public RECT All, Work; public int Flags; }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT p, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO i);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);

    public class Target { public Rectangle Box; public string Name; public bool Minor; public Point Center { get { return new Point(Box.X + Box.Width / 2, Box.Y + Box.Height / 2); } } }
    static readonly List<Point> visited = new List<Point>();
    static bool holding; static Point anchor; // where "closer" was first said; repeats go to the next nearest from there

    // Work in real screen pixels even when Windows display scaling is on.
    public static void RealPixels() { try { SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch (EntryPointNotFoundException) { } }
    public static Point Position { get { POINT p; GetCursorPos(out p); return new Point(p.X, p.Y); } }
    public static IntPtr WindowAt(Point q) { POINT p; p.X = q.X; p.Y = q.Y; return GetAncestor(WindowFromPoint(p), 2); }
    public static Rectangle Desktop { get { return new Rectangle(GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(78), GetSystemMetrics(79)); } }
    public static IntPtr WindowUnder() { POINT p; GetCursorPos(out p); return GetAncestor(WindowFromPoint(p), 2); }

    // Carries out one action. Returns a short note for the on-screen badge, or null.
    public static string Do(MouseOp op)
    {
        RealPixels();
        Point p = Position;
        switch (op.Name)
        {
            case "move": visited.Clear(); Glide(new Point(p.X + op.X, p.Y + op.Y)); return null;
            case "spot": // X and Y are percentages of the screen the cursor is on
                visited.Clear(); MONITORINFO mi = new MONITORINFO(); mi.Size = Marshal.SizeOf(mi); POINT at; GetCursorPos(out at);
                if (GetMonitorInfo(MonitorFromPoint(at, 2), ref mi))
                    Glide(new Point(mi.All.L + (mi.All.R - mi.All.L) * op.X / 100, mi.All.T + (mi.All.B - mi.All.T) * op.Y / 100));
                return null;
            case "center":
                RECT r; visited.Clear();
                if (GetWindowRect(WindowUnder(), out r)) Glide(new Point((r.L + r.R) / 2, (r.T + r.B) / 2));
                return null;
            case "click": Send(2, 0); Send(4, 0); holding = false; return "Clicked";
            case "doubleclick": Send(2, 0); Send(4, 0); Send(2, 0); Send(4, 0); return "Double-clicked";
            case "rightclick": Send(8, 0); Send(16, 0); return "Right-clicked";
            case "hold": Send(2, 0); holding = true; return "Holding";
            case "drop": Release(); return "Let go";
            case "stillwheel": Send(0x800, 0); return null; // turns the wheel by nothing, for the self test
            case "scrollup": Send(0x800, 360); return null;
            case "scrolldown": Send(0x800, -360); return null;
            case "warm": Thread t = new Thread(delegate() { try { RealPixels(); Scan(WindowUnder()); } catch { } }); t.IsBackground = true; t.Start(); return null;
            case "closer": return Snap(p);
        }
        return null;
    }
    public static void Release() { if (holding) { Send(4, 0); holding = false; } }

    static void Send(uint flags, int data)
    {
        MOUSEINPUT i = new MOUSEINPUT(); i.mi.dwFlags = flags; i.mi.mouseData = data;
        if (SendInput(1, new MOUSEINPUT[] { i }, Marshal.SizeOf(typeof(MOUSEINPUT))) != 1) Log.Write("Windows blocked the mouse in this window (it may be running as administrator).");
    }
    public static void Nudge() { SendInput(1, new MOUSEINPUT[] { new MOUSEINPUT() }, Marshal.SizeOf(typeof(MOUSEINPUT))); } // input that does nothing
    static void Glide(Point to) // a quick slide, so your eyes can follow it
    {
        int vx = GetSystemMetrics(76), vy = GetSystemMetrics(77), vw = GetSystemMetrics(78), vh = GetSystemMetrics(79);
        to = new Point(Math.Max(vx, Math.Min(vx + vw - 1, to.X)), Math.Max(vy, Math.Min(vy + vh - 1, to.Y)));
        Point a = Position;
        for (int i = 1; i <= 10; i++) { double k = 1 - Math.Pow(1 - i / 10.0, 2); SetCursorPos((int)(a.X + (to.X - a.X) * k), (int)(a.Y + (to.Y - a.Y) * k)); Thread.Sleep(10); }
        SetCursorPos(to.X, to.Y);
    }

    public static void To(Point p) { visited.Clear(); Glide(p); }

    static string Snap(Point p)
    {
        if (visited.Count == 0) anchor = p;
        p = anchor;
        IntPtr w = WindowUnder(); List<Target> found = null;
        // Some apps answer slowly or never, so look on another thread and give up after 4 seconds.
        Thread t = new Thread(delegate() { try { RealPixels(); found = Scan(w); } catch (Exception e) { Log.Write("Finding buttons: " + e.GetType().Name); } });
        t.IsBackground = true; t.Start();
        if (!t.Join(4000)) return "Too slow here";
        Target best = null; double bestD = double.MaxValue;
        if (found != null) foreach (Target c in found)
        {
            Point m = c.Center; bool seen = false;
            foreach (Point v in visited) if (Math.Abs(v.X - m.X) < 5 && Math.Abs(v.Y - m.Y) < 5) seen = true;
            if (seen) continue;
            double dx = Math.Max(0, Math.Max(c.Box.Left - p.X, p.X - c.Box.Right)), dy = Math.Max(0, Math.Max(c.Box.Top - p.Y, p.Y - c.Box.Bottom));
            double d = Math.Sqrt(dx * dx + dy * dy) + 0.1 * Math.Sqrt(Math.Pow(m.X - p.X, 2) + Math.Pow(m.Y - p.Y, 2));
            if (d < bestD) { bestD = d; best = c; }
        }
        if (best == null) { visited.Clear(); return "No button found"; }
        visited.Add(best.Center); Glide(best.Center);
        return string.IsNullOrWhiteSpace(best.Name) ? "Snapped" : best.Name.Trim();
    }

    static readonly ControlType[] Kinds = { ControlType.Button, ControlType.Hyperlink, ControlType.CheckBox, ControlType.RadioButton, ControlType.MenuItem,
        ControlType.TabItem, ControlType.ComboBox, ControlType.Edit, ControlType.ListItem, ControlType.SplitButton, ControlType.TreeItem };

    static readonly ControlType[] Words = { ControlType.Text, ControlType.Image, ControlType.Group, ControlType.HeaderItem, ControlType.DataItem };

    // Clickable things that are in the window but scrolled out of view.
    public static AutomationElementCollection Hidden(IntPtr window)
    {
        List<Condition> any = new List<Condition>(); foreach (ControlType k in Kinds) any.Add(new PropertyCondition(AutomationElement.ControlTypeProperty, k));
        CacheRequest cache = new CacheRequest(); cache.Add(AutomationElement.NameProperty);
        using (cache.Activate()) return AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants, new AndCondition(new OrCondition(any.ToArray()), new PropertyCondition(AutomationElement.IsOffscreenProperty, true), new PropertyCondition(AutomationElement.IsEnabledProperty, true)));
    }
    // Everything clickable and visible in one window, from Windows' accessibility information.
    public static List<Target> Scan(IntPtr window) { return Scan(window, false); }
    public static List<Target> Scan(IntPtr window, bool text) // text: plain words and pictures instead of clickable things
    {
        List<Target> list = new List<Target>(); RECT r;
        if (window == IntPtr.Zero || !GetWindowRect(window, out r)) return list;
        Rectangle win = Rectangle.FromLTRB(r.L, r.T, r.R, r.B);
        List<Condition> any = new List<Condition>();
        foreach (ControlType k in text ? Words : Kinds) any.Add(new PropertyCondition(AutomationElement.ControlTypeProperty, k));
        Condition want = new AndCondition(new OrCondition(any.ToArray()), new PropertyCondition(AutomationElement.IsOffscreenProperty, false), new PropertyCondition(AutomationElement.IsEnabledProperty, true));
        CacheRequest cache = new CacheRequest(); cache.AutomationElementMode = AutomationElementMode.None;
        cache.Add(AutomationElement.BoundingRectangleProperty); cache.Add(AutomationElement.NameProperty); cache.Add(AutomationElement.ControlTypeProperty);
        AutomationElement root = AutomationElement.FromHandle(window); AutomationElementCollection all;
        using (cache.Activate()) all = root.FindAll(TreeScope.Descendants, want);
        foreach (AutomationElement e in all)
        {
            System.Windows.Rect b = e.Cached.BoundingRectangle;
            if (b.IsEmpty || double.IsInfinity(b.Width) || b.Width < 4 || b.Height < 4) continue;
            Rectangle box = Rectangle.Intersect(win, new Rectangle((int)b.X, (int)b.Y, (int)b.Width, (int)b.Height));
            if (box.Width < 4 || box.Height < 4 || (double)box.Width * box.Height > 0.4 * win.Width * win.Height) continue;
            if (e.Cached.Name == "System" && b.Y < r.T + 40) continue; // the hidden title-bar menu
            Target t = new Target(); t.Box = box; t.Name = e.Cached.Name; ControlType k = e.Cached.ControlType; t.Minor = k == ControlType.Edit || k == ControlType.ListItem || k == ControlType.TreeItem; list.Add(t);
        }
        return list;
    }
}
