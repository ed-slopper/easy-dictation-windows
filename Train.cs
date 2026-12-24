// "Siri, train": watches what you click and notes what you say about it, until "Siri, stop". The recordings are for turning
// into new commands later. Everything stays in the training folder next to Dictate.exe.
// Letters and numbers you type are never recorded, only shortcuts such as Ctrl+T and keys such as Enter.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Diagnostics;
using System.Windows.Automation;

static class Training
{
    public static readonly string Folder = Environment.GetEnvironmentVariable("DICTATE_TRAINING") ??
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "training", "new");
    static readonly object gate = new object();
    static string dir, label; static int number, words, busy, letters; static Stopwatch clock; static volatile bool on;
    public static bool On { get { return on; } }
    public static event Action Used;              // something was clicked, so the silence timer can start again

    // what is begin, add, undo or end. Returns a short message for the badge, or null.
    public static string Do(string what, string text)
    {
        try
        {
            switch (what)
            {
                case "begin": Begin(); return null;
                case "add": Say(text.Trim()); return null;
                case "undo": Write("SAID: scratch that (ignore the last thing said)"); return null;
                case "end": return End();
            }
        }
        catch (Exception e) { Log.Write("Training: " + e.GetType().Name + " " + e.Message); return "Can't save the training"; }
        return null;
    }

    static void Begin()
    {
        lock (gate)
        {
            string name = Path.Combine(Folder, DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss")); dir = name;
            for (int i = 2; Directory.Exists(dir); i++) dir = name + " " + i;
            Directory.CreateDirectory(dir); label = null; number = words = letters = 0; clock = Stopwatch.StartNew(); on = true;
        }
        Write("Training started " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        Thread h = new Thread(Hover); h.IsBackground = true; h.Start();
        Pointer.RealPixels(); See("MOUSE WAS OVER", Pointer.Position, false); // also wakes up programs that only describe themselves once asked
    }
    // Reads whatever the mouse rests on, because a menu is often gone by the time a click on it has been read.
    static string rested; static Point restedAt;
    static void Hover()
    {
        Pointer.RealPixels(); string mine = dir; Point last = new Point(int.MinValue, 0); lock (gate) rested = null;
        while (on && dir == mine)
        {
            Point p = Pointer.Position;
            if (p == last && (rested == null || p != restedAt)) { string t = null; try { t = Thing(p); } catch (Exception) { } lock (gate) { rested = t ?? ""; restedAt = p; } }
            last = p; Thread.Sleep(120);
        }
    }
    static void Say(string s)
    {
        if (!Regex.IsMatch(s, @"\w")) return;
        words++; if (label == null) label = s;
        Write("SAID: " + s); See("MOUSE WAS OVER", Pointer.Position, false);
    }
    static string End()
    {
        if (!on) return null;
        on = false; for (int i = 0; i < 120 && Thread.VolatileRead(ref busy) > 0; i++) Thread.Sleep(50); // last pictures
        Letters(); Write("Training ended"); string was = dir;
        if (number == 0 && words == 0) { File.Delete(Path.Combine(was, "session.txt")); try { Directory.Delete(was); } catch (IOException) { } return "Nothing trained"; }
        if (label != null)
        {
            string tag = Regex.Replace(label, @"[^\w \-']", "").Trim(); if (tag.Length > 40) tag = tag.Substring(0, 40).Trim();
            try { if (tag.Length > 0) Directory.Move(was, was + " " + tag); } catch (IOException) { }
        }
        return "Trained, " + number + (number == 1 ? " click" : " clicks");
    }

    static void Write(string s)
    {
        lock (gate) File.AppendAllText(Path.Combine(dir, "session.txt"), "[" + clock.Elapsed.ToString(@"mm\:ss\.f") + "] " + s + "\r\n", new UTF8Encoding(false));
    }
    static void Letters() { int n = Interlocked.Exchange(ref letters, 0); if (n > 0) Write("TYPED: " + n + " letters or numbers (which ones is not recorded)"); }

    // Called for every key while training. name is null for ordinary typing.
    public static void Key(string name)
    {
        if (!on) return;
        try { if (name == null) { Interlocked.Increment(ref letters); return; } Letters(); Write("KEY: " + name); Tell(); }
        catch (Exception e) { Log.Write("Training: " + e.GetType().Name); }
    }
    static void Tell() { Action u = Used; if (u != null) u(); }

    // Called the moment a mouse button goes down, before the program has reacted.
    public static void Click(string what, Point p)
    {
        if (!on) return;
        try { Letters(); See(what, p, true); Tell(); } catch (Exception e) { Log.Write("Training: " + e.GetType().Name); }
    }

    static void See(string what, Point p, bool pictures)
    {
        int n = pictures ? Interlocked.Increment(ref number) : 0; string at = dir; Interlocked.Increment(ref busy);
        Thread look = null; string thing = null, before = null;
        if (n > 0) lock (gate) if (!string.IsNullOrEmpty(rested) && Math.Abs(restedAt.X - p.X) < 5 && Math.Abs(restedAt.Y - p.Y) < 5) before = rested;
        Thread t = new Thread(delegate()
        {
            try
            {
                Pointer.RealPixels(); StringBuilder b = new StringBuilder(what + (n > 0 ? " " + n : "") + " at " + p.X + "," + p.Y + " on screen\r\n");
                look = new Thread(delegate() { try { Pointer.RealPixels(); thing = Thing(p); } catch (Exception e) { thing = "    thing: could not be read (" + e.GetType().Name + ")\r\n"; } });
                look.IsBackground = true; look.Start();
                IntPtr w = Pointer.WindowAt(p); Rectangle box = Apps.Box(w); string tag = Path.Combine(at, n.ToString("000"));
                if (n > 0) { Shot(box, tag + " window.png", p); Rectangle near = new Rectangle(p.X - 220, p.Y - 140, 440, 280); Shot(near, tag + " close.png", p); }
                b.Append(Apps.Describe(w));
                if (box.Width > 0) b.Append("    in the window: " + (p.X - box.X) + "," + (p.Y - box.Y) + " of " + box.Width + "x" + box.Height + ", or " + 100 * (p.X - box.X) / box.Width + "% across and " + 100 * (p.Y - box.Y) / Math.Max(1, box.Height) + "% down\r\n");
                b.Append(look.Join(4000) ? thing : "    thing: the program took too long to answer\r\n");
                if (before != null && before != thing) b.Append("  just before the click it was over:\r\n" + before);
                if (n > 0)
                {
                    b.Append("    pictures: " + n.ToString("000") + " window, close, after\r\n"); Write(b.ToString().TrimEnd());
                    Thread.Sleep(900); Shot(Apps.Box(Pointer.WindowAt(p)), tag + " after.png", Point.Empty);
                }
                else Write(b.ToString().TrimEnd());
            }
            catch (Exception e) { Log.Write("Training: " + e.GetType().Name + " " + e.Message); }
            finally { Interlocked.Decrement(ref busy); }
        });
        t.IsBackground = true; t.Start();
    }

    // What the program says is under the mouse, and everything it sits inside.
    // Apps built from web pages, such as Claude and Discord, often fail or only name the whole page when asked directly,
    // so then every part of the window is looked through for the smallest one under the mouse.
    static AutomationElement Under(Point p)
    {
        AutomationElement e = null; System.Windows.Point at = new System.Windows.Point(p.X, p.Y); IntPtr w = Pointer.WindowAt(p); bool web = Apps.IsWeb(Apps.Class(w));
        try { e = AutomationElement.FromPoint(at); ControlType k = e.Current.ControlType; if (!web && k != ControlType.Pane && k != ControlType.Window && k != ControlType.Document) return e; } catch (Exception) { }
        CacheRequest c = new CacheRequest(); c.Add(AutomationElement.BoundingRectangleProperty); c.Add(AutomationElement.NameProperty);
        for (int i = 0; i < 3; i++)
        {
            AutomationElementCollection all;
            try { using (c.Activate()) all = AutomationElement.FromHandle(w).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.IsOffscreenProperty, false)); }
            catch (Exception) { Thread.Sleep(200); continue; }
            AutomationElement best = null; double least = double.MaxValue;
            foreach (AutomationElement x in all)
            {
                System.Windows.Rect r = x.Cached.BoundingRectangle; if (r.IsEmpty || !r.Contains(at)) continue;
                double size = r.Width * r.Height * (string.IsNullOrWhiteSpace(x.Cached.Name) ? 1.5 : 1); if (size <= least) { least = size; best = x; }
            }
            if (best != null && (all.Count > 25 || i >= 1)) return best;
            Thread.Sleep(500);                    // these only describe the page after being asked once
        }
        if (e == null) throw new InvalidOperationException(); return e;
    }
    public static string Thing(Point p)
    {
        AutomationElement e = Under(p); StringBuilder b = new StringBuilder("    thing: ");
        b.Append(One(e)); System.Windows.Rect r = e.Current.BoundingRectangle; if (!r.IsEmpty) b.Append(" box=" + (int)r.X + "," + (int)r.Y + "," + (int)r.Width + "x" + (int)r.Height);
        List<string> can = new List<string>(); foreach (AutomationPattern a in e.GetSupportedPatterns()) can.Add(Regex.Replace(a.ProgrammaticName, "PatternIdentifiers.*", ""));
        b.Append("\r\n    can: " + string.Join(", ", can.ToArray()) + "\r\n");
        AutomationElement up = e; for (int i = 0; i < 16; i++) { up = TreeWalker.ControlViewWalker.GetParent(up); if (up == null || up == AutomationElement.RootElement) break; b.Append("    inside: " + One(up) + "\r\n"); }
        return b.ToString();
    }
    static string One(AutomationElement e)
    {
        AutomationElement.AutomationElementInformation c = e.Current; string kind = c.ControlType.ProgrammaticName.Replace("ControlType.", "");
        if (c.IsPassword) return kind + " (a password box, details left out)";
        string n = Regex.Replace(c.Name ?? "", @"\s+", " ").Trim(); if (n.Length > 120) n = n.Substring(0, 120) + "...";
        return kind + " \"" + n + "\"" + (string.IsNullOrEmpty(c.AutomationId) ? "" : " id=" + c.AutomationId) + (string.IsNullOrEmpty(c.ClassName) ? "" : " class=" + (c.ClassName.Length > 80 ? c.ClassName.Substring(0, 80) + "..." : c.ClassName));
    }

    static void Shot(Rectangle r, string file, Point mark)
    {
        r.Intersect(Pointer.Desktop); if (r.Width < 2 || r.Height < 2) return;
        using (Bitmap b = new Bitmap(r.Width, r.Height, PixelFormat.Format24bppRgb)) using (Graphics g = Graphics.FromImage(b))
        {
            g.CopyFromScreen(r.Location, Point.Empty, r.Size);
            if (mark != Point.Empty) using (Pen pen = new Pen(Color.Red, 3)) g.DrawEllipse(pen, mark.X - r.X - 16, mark.Y - r.Y - 16, 32, 32);
            b.Save(file, ImageFormat.Png);
        }
    }
}
