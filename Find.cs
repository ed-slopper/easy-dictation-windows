// "Go to home": presses a button, link or piece of text on screen, by name. "Find home" only moves the cursor there.
// Names come from the program itself where possible. Otherwise Windows' built-in text reader looks at a picture of
// the window, which stays in memory only and never leaves the PC.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;

static class OnScreen
{
    static string lastSaid = ""; static readonly List<Point> tried = new List<Point>();

    // Things that are hard to undo are only pointed at, in case a word was misheard. "Click delete" does press them.
    static readonly Regex Careful = new Regex(@"\b(?:delete|remove|erase|discard|clear|reset|format|uninstall|buy|purchase|pay|checkout|check out|order|donate|transfer|send|post|publish|submit|tweet|reply|unsubscribe|sign out|log ?out|shut down|restart|close|quit|exit|confirm|accept|agree|allow|approve|merge)\b", RegexOptions.IgnoreCase);
    public static bool OnlyPoint(string name) { return Apps.Norm(name).Split(' ').Length <= 5 && Careful.IsMatch(Apps.Norm(name)); }

    // verb: "goto" moves the cursor there, "clickon" clicks it, and "press" clicks it unless that could do harm.
    public static string Go(string what, string verb)
    {
        bool click = verb == "clickon";
        IntPtr w = Apps.Front(); if (w == IntPtr.Zero) return "No window";
        // Saying the same thing again moves on to the next match.
        string said = Apps.Norm(what); bool again = said == lastSaid && tried.Count > 0 && Near(tried[tried.Count - 1], Pointer.Position);
        if (!again) tried.Clear(); lastSaid = said;

        // "Go to Discord": programs come first, then whatever is on screen.
        if (!click && Apps.IsProgram(what)) { tried.Clear(); return Apps.Do("open", what); }
        Apps.Win c = click ? null : Chats.Window(false); string chat = c == null ? null : Chats.Go(c, what, 75); if (chat != null) { tried.Clear(); return chat; }
        Pointer.Target t = null; List<IntPtr> places = Places(Native.GetForegroundWindow());
        t = Look(places, what);
        if (t == null && again) { tried.Clear(); t = Look(places, what); } // it was the only one, so use it again
        foreach (IntPtr p in places) if (t == null) t = Read(p, what);
        if (t == null && !click && !again && Apps.Exists(what)) return Apps.Do("open", what); // perhaps a misheard program name
        if (t == null) { tried.Clear(); return "Can't find " + what; }
        tried.Add(t.Center); Pointer.To(t.Center);
        if (verb == "press" && OnlyPoint(t.Name)) return "Say \"Siri, click " + what + "\" to press it";
        if (verb != "goto") { Thread.Sleep(60); Pointer.Do(new MouseOp("click", 0, 0)); }
        return t.Name;
    }
    // "Click the button in the middle": goes to the middle, locks onto the nearest button or link, and clicks it.
    public static string Middle()
    {
        IntPtr top = Native.GetForegroundWindow(), w = Places(top)[0]; if (w == IntPtr.Zero) return "No window";
        Point mid = Center(w); Pointer.To(mid); Pointer.Target t = Nearest(w, mid);
        if (t == null) return "No button near the middle";
        if (Native.GetForegroundWindow() != top) return "The window changed";
        Thread.Sleep(80); Pointer.To(t.Center); string name = string.IsNullOrWhiteSpace(t.Name) ? "Button" : t.Name.Trim();
        if (OnlyPoint(name)) return "Say \"Siri, click\" to press " + name; // nobody named it, so be careful
        Thread.Sleep(60); Pointer.Do(new MouseOp("click", 0, 0)); return name;
    }
    public static Point Center(IntPtr w) // of the page if there is one, because the bars above it push its middle down
    {
        Rectangle all = Apps.Box(w), best = all; if (!Apps.IsWeb(Apps.Class(w))) return new Point(all.X + all.Width / 2, all.Y + all.Height / 2);
        Thread t = new Thread(delegate()
        {
            try
            {
                Pointer.RealPixels(); double most = 0.2 * all.Width * all.Height;
                foreach (AutomationElement d in AutomationElement.FromHandle(w).FindAll(TreeScope.Descendants, new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document), new PropertyCondition(AutomationElement.IsOffscreenProperty, false))))
                {
                    System.Windows.Rect b = d.Current.BoundingRectangle; if (b.IsEmpty) continue;
                    Rectangle r = Rectangle.Intersect(all, new Rectangle((int)b.X, (int)b.Y, (int)b.Width, (int)b.Height)); if ((double)r.Width * r.Height > most) { most = (double)r.Width * r.Height; best = r; }
                }
            }
            catch (Exception) { }
        });
        t.IsBackground = true; t.Start(); t.Join(2000); return new Point(best.X + best.Width / 2, best.Y + best.Height / 2);
    }
    public static Pointer.Target Nearest(IntPtr w, Point p)
    {
        List<Pointer.Target> all = ScanSafely(w, false); if (all.Count < 25 && Apps.IsWeb(Apps.Class(w))) { Thread.Sleep(500); all = ScanSafely(w, false); }
        Rectangle box = Apps.Box(w); double reach = 0.4 * Math.Min(box.Width, box.Height), least = double.MaxValue; Pointer.Target best = null;
        foreach (Pointer.Target t in all)
        {
            double dx = Math.Max(0, Math.Max(t.Box.Left - p.X, p.X - t.Box.Right)), dy = Math.Max(0, Math.Max(t.Box.Top - p.Y, p.Y - t.Box.Bottom)), edge = Math.Sqrt(dx * dx + dy * dy); if (edge > reach) continue;
            // Text boxes and list rows only win if no button or link is about as close.
            double d = edge + 0.1 * Math.Sqrt(Math.Pow(t.Center.X - p.X, 2) + Math.Pow(t.Center.Y - p.Y, 2)) + (t.Minor ? 0.15 * reach : 0); if (d < least) { least = d; best = t; }
        }
        return best;
    }
    // By name, first among what is showing. If nothing there fits well, look further down the page or list and scroll to it.
    public static Pointer.Target Look(List<IntPtr> places, string what)
    {
        Pointer.Target t = null; foreach (IntPtr p in places) if (t == null) t = Named(p, what, 70);
        if (t != null && Score(what, t.Name) >= 85) return t;
        foreach (IntPtr p in places) { Pointer.Target far = Further(p, what); if (far != null) return far; }
        return t;
    }
    static Pointer.Target Further(IntPtr w, string what)
    {
        Pointer.Target r = null; bool stop = false; Thread t = new Thread(delegate()
        {
            try
            {
                Pointer.RealPixels(); AutomationElement best = null; int top = 84; string name = null;
                foreach (AutomationElement e in Pointer.Hidden(w)) { int s = Score(what, e.Cached.Name); if (s > top) { top = s; best = e; name = e.Cached.Name; } }
                object p; if (best == null || stop || !best.TryGetCurrentPattern(ScrollItemPattern.Pattern, out p)) return;
                ((ScrollItemPattern)p).ScrollIntoView(); System.Windows.Rect was = System.Windows.Rect.Empty;
                for (int i = 0; i < 15; i++) // wait until it is showing and has stopped moving
                {
                    Thread.Sleep(80); System.Windows.Rect b = best.Current.BoundingRectangle; bool still = b == was; was = b;
                    if (!still || b.IsEmpty || b.Width < 4 || b.Height < 4 || best.Current.IsOffscreen) continue;
                    Rectangle box = new Rectangle((int)b.X, (int)b.Y, (int)b.Width, (int)b.Height); Apps.RECT o; Apps.GetWindowRect(w, out o);
                    if (Rectangle.FromLTRB(o.L, o.T, o.R, o.B).Contains(box.X + box.Width / 2, box.Y + box.Height / 2)) { r = new Pointer.Target { Box = box, Name = name }; return; }
                }
            }
            catch (Exception e) { Log.Write("Looking further down: " + e.GetType().Name); }
        });
        t.IsBackground = true; t.Start(); if (!t.Join(4000)) stop = true; return r;
    }
    // Where to look: a pop-up such as "Save changes?" first, then the window it belongs to.
    public static List<IntPtr> Places(IntPtr top)
    {
        List<IntPtr> l = new List<IntPtr>(); IntPtr main = Apps.Owner(top);
        if (main != top && main != IntPtr.Zero && Apps.Owner(main) == main) { l.Add(top); l.Add(main); } else l.Add(Apps.Front());
        return l;
    }
    static bool Near(Point a, Point b) { return Math.Abs(a.X - b.X) < 6 && Math.Abs(a.Y - b.Y) < 6; }

    // 100 is a perfect match; below 70 is not trusted.
    public static int Score(string said, string name)
    {
        string s = Apps.Norm(said), shorter = Regex.Replace(Regex.Replace(s, @"^(?:the|my|a) ", ""), @" (?:button|link|icon|menu|box|bar|field|page|text|word|words|section|option)$", "");
        int best = 0;
        foreach (string x in new string[] { s, shorter })
        {
            best = Math.Max(best, Apps.Score(x, name));
            if (x.IndexOf(' ') > 0) best = Math.Max(best, (int)(0.85 * Tabs.Score(x, name))); // most of the words, in any order
        }
        return best;
    }
    static Pointer.Target Pick(List<Pointer.Target> all, string what, int least)
    {
        Pointer.Target best = null; double top = 0; Point from = Pointer.Position;
        foreach (Pointer.Target t in all)
        {
            if (string.IsNullOrWhiteSpace(t.Name)) continue;
            int s = Score(what, t.Name); if (s < least) continue;
            bool seen = false; foreach (Point p in tried) if (Near(p, t.Center)) seen = true; if (seen) continue;
            double v = s - Math.Min(0.9, Math.Sqrt(Math.Pow(t.Center.X - from.X, 2) + Math.Pow(t.Center.Y - from.Y, 2)) / 10000); // nearest wins a tie
            if (v > top) { top = v; best = t; }
        }
        return best;
    }

    // ------------------------------------------------ names the program shares with Windows
    static List<Pointer.Target> ScanSafely(IntPtr w, bool text)
    {
        List<Pointer.Target> r = null;
        Thread t = new Thread(delegate() { 
            Pointer.RealPixels();
            for (int i = 0; i < 3 && r == null; i++) // Windows sometimes fails the first time
                try { r = Pointer.Scan(w, text); } catch (Exception e) { if (i == 2) Log.Write("Reading names: " + e.GetType().Name); else Thread.Sleep(150); }
        });
        t.IsBackground = true; t.Start(); t.Join(4000); return r ?? new List<Pointer.Target>();
    }
    public static Pointer.Target Named(IntPtr w, string what, int least)
    {
        List<Pointer.Target> all = ScanSafely(w, false);
        if (all.Count < 25 && Apps.IsWeb(Apps.Class(w))) { Thread.Sleep(500); all = ScanSafely(w, false); } // these only describe the page after being asked once
        return Pick(all, what, least) ?? Pick(ScanSafely(w, true), what, least);
    }

    // ------------------------------------------------ reading the picture
    public static Pointer.Target Read(IntPtr w, string what)
    {
        Apps.RECT r; if (Apps.DwmGetWindowAttribute(w, 9, out r, 16) != 0 && !Apps.GetWindowRect(w, out r)) return null;
        try { return Pick(Phrases(Words(Rectangle.FromLTRB(r.L, r.T, r.R, r.B)), Apps.Norm(what).Split(' ').Length), what, 70); }
        catch (Exception e) { Log.Write("Reading the screen: " + (e.InnerException ?? e).GetType().Name); return null; }
    }
    // Runs of neighbouring words, about as long as what was said.
    static List<Pointer.Target> Phrases(List<List<Pointer.Target>> lines, int count)
    {
        List<Pointer.Target> l = new List<Pointer.Target>();
        foreach (List<Pointer.Target> line in lines)
            for (int i = 0; i < line.Count; i++)
            {
                Rectangle box = line[i].Box; string name = "";
                for (int j = i; j < line.Count && j <= i + count; j++)
                {
                    box = Rectangle.Union(box, line[j].Box); name = (name + " " + line[j].Name).Trim();
                    l.Add(new Pointer.Target { Box = box, Name = name });
                }
            }
        return l;
    }
    static Type Wrt(string name, string home) { return Type.GetType(name + ", " + home + ", ContentType=WindowsRuntime", true); }
    static List<List<Pointer.Target>> Words(Rectangle area)
    {
        List<List<Pointer.Target>> lines = new List<List<Pointer.Target>>();
        area.Intersect(System.Windows.Forms.SystemInformation.VirtualScreen); if (area.Width < 10 || area.Height < 10) return lines;
        int zoom = area.Width <= 2600 && area.Height <= 2600 ? 2 : 1; // small text reads better enlarged
        byte[] px; int W = area.Width * zoom, H = area.Height * zoom;
        using (Bitmap shot = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppRgb)) using (Bitmap big = new Bitmap(W, H, PixelFormat.Format32bppRgb))
        {
            using (Graphics g = Graphics.FromImage(shot)) g.CopyFromScreen(area.Location, Point.Empty, area.Size);
            using (Graphics g = Graphics.FromImage(big)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; g.DrawImage(shot, 0, 0, W, H); }
            BitmapData d = big.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            px = new byte[W * H * 4]; for (int y = 0; y < H; y++) Marshal.Copy(new IntPtr(d.Scan0.ToInt64() + (long)y * d.Stride), px, y * W * 4, W * 4);
            big.UnlockBits(d);
        }
        Type buf = Type.GetType("System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions, System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089", true);
        object data = buf.GetMethod("AsBuffer", new Type[] { typeof(byte[]) }).Invoke(null, new object[] { px });
        Type image = Wrt("Windows.Graphics.Imaging.SoftwareBitmap", "Windows.Graphics.Imaging"), format = Wrt("Windows.Graphics.Imaging.BitmapPixelFormat", "Windows.Graphics.Imaging");
        object bitmap = null;
        foreach (MethodInfo m in image.GetMethods()) if (m.Name == "CreateCopyFromBuffer" && m.GetParameters().Length == 4) bitmap = m.Invoke(null, new object[] { data, Enum.ToObject(format, 87), W, H });
        Type engine = Wrt("Windows.Media.Ocr.OcrEngine", "Windows.Media.Ocr");
        object reader = engine.GetMethod("TryCreateFromUserProfileLanguages").Invoke(null, null); if (reader == null) throw new NotSupportedException();
        object result = Media.Wait(engine.GetMethod("RecognizeAsync").Invoke(reader, new object[] { bitmap }), Wrt("Windows.Media.Ocr.OcrResult", "Windows.Media.Ocr"));
        Type lt = Wrt("Windows.Media.Ocr.OcrLine", "Windows.Media.Ocr"), wt = Wrt("Windows.Media.Ocr.OcrWord", "Windows.Media.Ocr");
        foreach (object line in (IEnumerable)Wrt("Windows.Media.Ocr.OcrResult", "Windows.Media.Ocr").GetProperty("Lines").GetValue(result, null))
        {
            List<Pointer.Target> words = new List<Pointer.Target>();
            foreach (object word in (IEnumerable)lt.GetProperty("Words").GetValue(line, null))
            {
                object b = wt.GetProperty("BoundingRect").GetValue(word, null); Type rt = b.GetType();
                Func<string, double> v = delegate(string k) { return Convert.ToDouble(rt.GetProperty(k).GetValue(b, null)) / zoom; };
                words.Add(new Pointer.Target { Name = (string)wt.GetProperty("Text").GetValue(word, null), Box = new Rectangle(area.X + (int)v("X"), area.Y + (int)v("Y"), (int)v("Width"), (int)v("Height")) });
            }
            lines.Add(words);
        }
        return lines;
    }
}
