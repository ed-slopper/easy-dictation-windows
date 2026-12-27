// "Search nano banana": looks it up in the browser. "Click the first link": opens a result, or a link on any other page.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;

static class Web
{
    // ------------------------------------------------ searching
    // Pages it is fine to leave. Anything else, such as a video, stays open and the search gets a new tab.
    static readonly Regex Reuse = new Regex(@"^(?:new tab|new private tab|untitled|about:blank)\b|[-\u2013\u2014] (?:google|brave|bing|yahoo|startpage|ecosia) search\b| - search\b| at duckduckgo\b", RegexOptions.IgnoreCase);
    public static bool Reusable(string title) { return Reuse.IsMatch(title); }

    const string Favourite = "Brave";             // used whenever it is installed, whatever else is open
    static bool Is(Apps.Win w) { foreach (string n in w.Names) if (n.StartsWith(Favourite, StringComparison.OrdinalIgnoreCase)) return true; return false; }
    // The one in front if there are several. Null if none is open.
    public static Apps.Win Choose(List<Apps.Win> open, IntPtr front, bool only)
    {
        Apps.Win best = null; int top = 0;
        foreach (Apps.Win o in open) if (Tabs.IsBrowser(o)) { int s = Is(o) ? 3 : only ? 0 : 1; if (s > 0 && o.Handle == front) s++; if (s > top) { top = s; best = o; } }
        return best;
    }
    static Apps.Win Browser() // opens it if needed
    {
        Apps.App app = null; foreach (Apps.App a in Apps.All()) if (Regex.IsMatch(a.Name, "^" + Favourite + "(?: browser)?$", RegexOptions.IgnoreCase)) app = a;
        Apps.Win w = Choose(Apps.Open(), Apps.Front(), app != null); if (w != null || app == null) return w;
        Apps.Launch(app); for (int i = 0; i < 60 && w == null; i++) { Thread.Sleep(200); w = Choose(Apps.Open(), IntPtr.Zero, true); }
        return w;
    }

    // Works from any program. Without words it only gets the address bar ready, and the next thing said is the search.
    public static string Search(string what)
    {
        bool blank = string.IsNullOrEmpty(what); Apps.Win w = Browser(); if (w == null) return blank ? "No browser" : Online(what);
        if (!Apps.Focus(w.Handle)) return blank ? "Can't reach the browser" : Online(what);
        // Only type once the cursor is really in the address bar, never into the page. A browser that is just starting needs a moment.
        string box = null; for (int i = 0; i < 24 && box == null; i++) { if (i % 8 == 0) Keyboard.Press(i > 0 || blank || Reusable(w.Title) ? "ctrl+l" : "ctrl+t"); Thread.Sleep(100); box = AddressBar(w.Handle); }
        if (blank) return box == null ? "Can't reach the address bar" : "Search for what?";
        if (box == null) return Online(what);
        // "?" makes it a search even if it looks like an address, and Delete drops whatever the browser filled in after it.
        Keyboard.Press("ctrl+a"); new Keyboard().Type("? " + what); Thread.Sleep(60); Keyboard.Press("delete");
        bool there = false; for (int i = 0; i < 10 && !there; i++) { box = AddressBar(w.Handle); there = box != null && box.Trim().EndsWith(what); if (!there) Thread.Sleep(80); }
        if (!there) return Online(what);          // the words went astray, so do not press Enter on them
        Keyboard.Press("enter"); return "Searching " + what;
    }
    static string Online(string what) { Process.Start("https://www.google.com/search?q=" + Uri.EscapeDataString(what)); return "Searching " + what; }
    static string AddressBar(IntPtr w) // what is in it, or null if the cursor is somewhere else
    {
        string text = null; Thread t = new Thread(delegate()
        {
            try
            {
                if (Apps.Front() != w) return;
                AutomationElement e = AutomationElement.FocusedElement; if (e.Current.ControlType != ControlType.Edit && e.Current.ControlType != ControlType.ComboBox) return;
                for (AutomationElement up = e; up != null && up != AutomationElement.RootElement; up = TreeWalker.ControlViewWalker.GetParent(up)) if (up.Current.ControlType == ControlType.Document) return;
                object p; text = e.TryGetCurrentPattern(ValuePattern.Pattern, out p) ? ((ValuePattern)p).Current.Value ?? "" : "";
            }
            catch (Exception) { }
        });
        t.IsBackground = true; t.Start(); t.Join(1500); return text;
    }

    // ------------------------------------------------ links by number
    public class Link { public string Name, Url; public Rectangle Box, Press; public bool Showing, Main; public AutomationElement Item; }
    static readonly Regex Advert = new Regex(@"/aclk\?|googleadservices\.|doubleclick\.|/aclick\?|duckduckgo\.com/y\.js", RegexOptions.IgnoreCase);
    static readonly Regex MoreSearch = new Regex(@"^https?://(?:www\.)?(?:google\.[a-z.]+|bing\.com|search\.brave\.com|duckduckgo\.com)/(?:search|images|videos|news)?\?", RegexOptions.IgnoreCase);

    static Rectangle Box(System.Windows.Rect b) { return b.IsEmpty || double.IsInfinity(b.Width) ? Rectangle.Empty : new Rectangle((int)b.X, (int)b.Y, (int)b.Width, (int)b.Height); }
    // The links that matter, in page order. Those that are headings, such as search results and headlines, are preferred:
    // only if a page has none do menus and links inside the text count.
    public static List<Link> Links(IntPtr window)
    {
        AutomationElement root = AutomationElement.FromHandle(window), page = null; double most = 0;
        foreach (AutomationElement d in root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document)))
        { Rectangle r = Box(d.Current.BoundingRectangle); if (!d.Current.IsOffscreen && (double)r.Width * r.Height > most) { most = (double)r.Width * r.Height; page = d; } }
        List<Link> all = new List<Link>(); List<Rectangle> heads = new List<Rectangle>(); if (page == null) return all;
        Rectangle view = Rectangle.Intersect(Box(page.Current.BoundingRectangle), Apps.Box(window));
        CacheRequest c = new CacheRequest(); foreach (AutomationProperty p in new AutomationProperty[] { AutomationElement.NameProperty, AutomationElement.ControlTypeProperty, AutomationElement.LocalizedControlTypeProperty, AutomationElement.BoundingRectangleProperty, AutomationElement.IsOffscreenProperty, ValuePattern.ValueProperty }) c.Add(p);
        c.Add(ValuePattern.Pattern); AutomationElementCollection found;
        using (c.Activate()) found = page.FindAll(TreeScope.Descendants, new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Hyperlink), new PropertyCondition(AutomationElement.LocalizedControlTypeProperty, "heading")));
        foreach (AutomationElement e in found)
        {
            Rectangle b = Box(e.Cached.BoundingRectangle); if (b.Width < 4 || b.Height < 4) continue;
            if (e.Cached.ControlType != ControlType.Hyperlink) { heads.Add(b); continue; }
            string url = e.GetCachedPropertyValue(ValuePattern.ValueProperty) as string ?? "", name = Regex.Replace(e.Cached.Name ?? "", @"\s+", " ").Trim();
            if (name.Length == 0 || Advert.IsMatch(url) || MoreSearch.IsMatch(url)) continue;
            Point mid = new Point(b.X + b.Width / 2, b.Y + b.Height / 2);
            all.Add(new Link { Name = name, Url = url, Box = b, Press = b, Item = e, Showing = !e.Cached.IsOffscreen && view.Contains(mid) });
        }
        foreach (Link l in all) foreach (Rectangle h in heads)
        {
            if (Inside(h, l.Box)) { l.Main = true; l.Press = h; break; }
            if (Inside(l.Box, h)) { l.Main = true; break; }
        }
        List<Link> main = new List<Link>(); foreach (Link l in all) if (l.Main) main.Add(l);
        List<Link> use = main.Count > 0 ? main : all, one = new List<Link>();
        foreach (Link l in use) if (one.Count == 0 || l.Url.Length == 0 || one[one.Count - 1].Url != l.Url) one.Add(l); // a picture and its title are one link
        return one;
    }
    static bool Inside(Rectangle small, Rectangle big) { big.Inflate(4, 4); return big.Contains(small); }

    // Counts from the first link showing, so it still fits what you see after scrolling. -1 is the last one showing.
    public static Link Pick(List<Link> l, int n)
    {
        int first = l.FindIndex(delegate(Link x) { return x.Showing; }), last = l.FindLastIndex(delegate(Link x) { return x.Showing; });
        int at = n == -1 ? (last < 0 ? l.Count - 1 : last) : Math.Max(first, 0) + n - 1;
        return n != 0 && at >= 0 && at < l.Count ? l[at] : null;
    }
    public static string Go(string which)
    {
        int n = Tabs.Number(which); IntPtr w = Apps.Front(); if (n == 0) return "Which link?"; if (w == IntPtr.Zero) return "No window";
        Link pick = null; int count = 0; bool stop = false, ok = false; Point at = Point.Empty; Exception bad = null;
        Thread t = new Thread(delegate()
        {
            try
            {
                Pointer.RealPixels(); List<Link> l = new List<Link>();
                for (int i = 0; i < 6 && l.Count == 0 && !stop; i++) { if (i > 0) Thread.Sleep(400); l = Links(w); } // still loading, or never asked before
                count = l.Count; pick = Pick(l, n); if (pick == null) return;
                int dx = pick.Press.X + pick.Press.Width / 2 - pick.Box.X, dy = pick.Press.Y + pick.Press.Height / 2 - pick.Box.Y; Rectangle b = pick.Box; object p;
                if (!pick.Showing && pick.Item.TryGetCurrentPattern(ScrollItemPattern.Pattern, out p))
                {
                    ((ScrollItemPattern)p).ScrollIntoView(); // then wait until it has stopped moving
                    for (int i = 0; i < 15; i++) { Thread.Sleep(80); Rectangle now = Box(pick.Item.Current.BoundingRectangle); bool still = now == b && i > 1; b = now; if (still) break; }
                }
                at = new Point(b.X + dx, b.Y + dy); ok = Apps.Box(w).Contains(at) && b.Width > 0;
            }
            catch (Exception e) { bad = e; }
        });
        t.IsBackground = true; t.Start(); if (!t.Join(7000)) { stop = true; return "Too slow here"; }
        if (bad != null) { Log.Write("Reading links: " + bad.GetType().Name); return "Can't read the links here"; }
        if (pick == null) return count == 0 ? "No links here" : "Only " + count + (count == 1 ? " link" : " links");
        if (!ok || Apps.Front() != w) return "Can't reach that link";
        Pointer.To(at); Thread.Sleep(60); Pointer.Do(new MouseOp("click", 0, 0)); return pick.Name;
    }
}
