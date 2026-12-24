// Jumps between browser tabs: "go to the fourth tab", "last tab", "go to the PK tab".
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;

static class Tabs
{
    class Tab { public IntPtr Window; public AutomationElement Item; public string Title; public bool Current; public int Index; }
    static readonly Regex Browser = new Regex(@"^(?:brave|chrome|msedge|firefox|opera|vivaldi|arc|zen|librewolf|waterfox|chromium)$", RegexOptions.IgnoreCase);

    public static IntPtr Only = IntPtr.Zero; // the self test limits everything to its own window
    public static bool IsBrowser(Apps.Win w) { if (Only != IntPtr.Zero && w.Handle != Only) return false; foreach (string n in w.Names) if (Browser.IsMatch(n)) return true; return false; }

    // 1, 2, 3... for a position, -1 for the last tab, 0 if it is a name
    public static int Number(string s)
    {
        s = Regex.Replace(s.ToLowerInvariant(), @"[^a-z0-9 ]", "").Trim();
        s = Regex.Replace(s, @"^(?:the |number |tab )+", "");
        Match m = Regex.Match(s, @"^(\d{1,2})(?:st|nd|rd|th)?$"); if (m.Success) return int.Parse(m.Groups[1].Value);
        string[] n = { "first|one", "second|two|to|too", "third|three", "fourth|forth|four|for|fort", "fifth|five", "sixth|six", "seventh|seven", "eighth|eight|ate", "ninth|nine", "tenth|ten", "eleventh|eleven", "twelfth|twelve" };
        for (int i = 0; i < n.Length; i++) if (Regex.IsMatch(s, "^(?:" + n[i] + ")$")) return i + 1;
        return Regex.IsMatch(s, "^(?:last|final|end|very last)$") ? -1 : 0;
    }

    // The tab strip only. Web pages can contain things called tabs too, so never look inside the page.
    static List<Tab> List(IntPtr window)
    {
        List<Tab> found = new List<Tab>(); Queue<AutomationElement> todo = new Queue<AutomationElement>();
        CacheRequest c = new CacheRequest(); c.Add(AutomationElement.ControlTypeProperty); c.Add(AutomationElement.NameProperty);
        todo.Enqueue(AutomationElement.FromHandle(window)); int looked = 0;
        while (todo.Count > 0 && looked++ < 1500)
        {
            AutomationElementCollection kids; AutomationElement e = todo.Dequeue();
            try { using (c.Activate()) kids = e.FindAll(TreeScope.Children, Condition.TrueCondition); }
            catch (ElementNotAvailableException) { continue; }
            foreach (AutomationElement k in kids)
            {
                ControlType t = k.Cached.ControlType;
                if (t == ControlType.TabItem)
                {
                    Tab b = new Tab(); b.Window = window; b.Item = k; b.Title = Regex.Replace(k.Cached.Name, @" [-\u2013] Memory usage.*$", ""); b.Index = found.Count + 1; object p;
                    if (k.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p)) b.Current = ((SelectionItemPattern)p).Current.IsSelected;
                    found.Add(b);
                }
                else if (t != ControlType.Document) todo.Enqueue(k);
            }
        }
        return found;
    }
    static List<Tab> ListSafely(IntPtr w) // a stuck browser must not stop Dictate
    {
        List<Tab> r = null; Thread t = new Thread(delegate() { try { r = List(w); } catch (Exception e) { Log.Write("Reading tabs: " + e.GetType().Name); } });
        t.IsBackground = true; t.Start(); t.Join(4000); return r ?? new List<Tab>();
    }

    // How well a tab title fits what was said: every word counts, and similar-sounding words count for less.
    public static int Score(string said, string title)
    {
        string s = Regex.Replace(Apps.Norm(said), @"\b(\w) (?=\w\b)", "$1"), n = Apps.Norm(title); if (s.Length == 0 || n.Length == 0) return 0;
        string[] have = n.Split(' '); string joined = s.Replace(" ", "");
        if ((" " + n + " ").Contains(" " + s + " ")) return 100;
        foreach (string h in have) if (h == joined) return 98;                      // "P.K." and "PK"
        if (joined.Length >= 4 && n.Replace(" ", "").Contains(joined)) return 92;
        string sound = Apps.Bones(joined); // "low fi music" and "Lofi Music"
        if (sound.Length >= 5 && Apps.Bones(n).Contains(sound)) return 80;
        double sum = 0; int count = 0;
        foreach (string w in s.Split(' '))
        {
            if (Regex.IsMatch(w, "^(?:the|a|an|my|video|page|one|of|about|with|by)$")) continue;
            count++; double best = 0; string bone = Apps.Bones(w);
            foreach (string h in have)
            {
                if (h == w) best = 1;
                else if (w.Length >= 3 && h.StartsWith(w)) best = Math.Max(best, 0.9);
                else if (w.Length == 2 && h.Length == 3 && h.StartsWith(w)) best = Math.Max(best, 0.85); // "PK" for "PKA"
                else if (bone.Length >= 3 && bone == Apps.Bones(h)) best = Math.Max(best, 0.75);
                else if (h.Length <= 3 && bone.Length == 2 && bone == Apps.Bones(h)) best = Math.Max(best, 0.7); // "peak" for "PK"
            }
            sum += best;
        }
        return count == 0 ? 0 : (int)(100 * sum / count);
    }

    public static string Go(string what)
    {
        List<Apps.Win> open = new List<Apps.Win>(); IntPtr front = Apps.Front(); int n = Number(what);
        Apps.Win claude = Only != IntPtr.Zero ? null : Chats.Window(false); // with Claude in front, its chats are the tabs
        if (claude != null) { string chat = Chats.Go(claude, what, 75); if (chat != null) return chat; if (n != 0) return "No chat number " + what; }
        if (claude == null && Only == IntPtr.Zero) foreach (Apps.Win w in Apps.Open()) if (w.Handle == front && !IsBrowser(w)) // any other program with tabs, such as Notepad
        {
            List<Tab> l = ListSafely(front); Tab pick = n == -1 && l.Count > 0 ? l[l.Count - 1] : n > 0 && n <= l.Count ? l[n - 1] : null; int top = 74;
            if (n == 0) foreach (Tab t in l) { int s = Score(what, t.Title); if (s > top) { top = s; pick = t; } }
            if (pick != null) return Select(pick, false);
        }
        foreach (Apps.Win w in Apps.Open()) if (IsBrowser(w)) { if (w.Handle == front) open.Insert(0, w); else open.Add(w); }
        if (open.Count == 0) return "No browser open";
        string word = Apps.Norm(what);
        if (n == 0 && (word == "next" || word == "previous")) { if (!Apps.Focus(open[0].Handle)) return "Can't reach the browser"; Keyboard.Press(word == "next" ? "ctrl+tab" : "ctrl+shift+tab"); return null; }
        if (n == -1 || (n >= 1 && n <= 8))
        {
            if (!Apps.Focus(open[0].Handle)) return "Can't reach the browser";
            Keyboard.Press("ctrl+" + (n == -1 ? 9 : n)); return null; // in every browser, Ctrl+9 is the last tab
        }
        if (n > 8)
        {
            List<Tab> l = ListSafely(open[0].Handle); if (l.Count < n) return "Only " + l.Count + " tabs";
            return Select(l[n - 1]);
        }
        Tab best = null; int score = 0;
        foreach (Apps.Win w in open) foreach (Tab t in ListSafely(w.Handle))
        {
            int s = Score(what, t.Title) * 2 - (t.Current && w.Handle == front ? 1 : 0); // on a tie, prefer a tab you are not already on
            if (s > score) { score = s; best = t; }
        }
        return best == null || score < 130 ? "No tab called " + what : Select(best);
    }
    public static bool Has(string title) { return Showing(title) != IntPtr.Zero || Find(title) != null; }
    static IntPtr Showing(string title) // a browser already showing it. In full screen there are no tabs to read, only this.
    {
        foreach (Apps.Win w in Apps.Open()) if (IsBrowser(w) && Apps.Norm(Regex.Replace(w.Title, @" [-\u2013\u2014] [^-\u2013\u2014]+$", "")) == Apps.Norm(title)) return w.Handle;
        return IntPtr.Zero;
    }
    public static bool Back(string title) { if (Showing(title) != IntPtr.Zero) return true; Tab t = Find(title); if (t == null) return false; Select(t); return true; }
    static Tab Find(string title) // the browser tab with exactly this title
    {
        foreach (Apps.Win w in Apps.Open()) if (IsBrowser(w)) foreach (Tab t in ListSafely(w.Handle)) if (Apps.Norm(t.Title) == Apps.Norm(title)) return t;
        return null;
    }
    static string Select(Tab t) { return Select(t, true); }
    static string Select(Tab t, bool browser)
    {
        if (!Apps.Focus(t.Window)) return "Can't reach the " + (browser ? "browser" : "window");
        string shown = t.Title.Length > 0 ? t.Title : "Tab " + t.Index; object p;
        try
        {
            if (t.Item.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p))
            {
                ((SelectionItemPattern)p).Select();
                for (int i = 0; i < 8; i++) { Thread.Sleep(50); if (((SelectionItemPattern)p).Current.IsSelected) return shown; }
            }
            if (t.Item.TryGetCurrentPattern(InvokePattern.Pattern, out p)) { ((InvokePattern)p).Invoke(); return shown; }
        }
        catch (InvalidOperationException) { }
        if (!browser) return "Can't open that tab";
        // Otherwise step there with the keyboard.
        if (t.Index <= 8) Keyboard.Press("ctrl+" + t.Index);
        else { Keyboard.Press("ctrl+8"); for (int i = 8; i < t.Index; i++) { Thread.Sleep(30); Keyboard.Press("ctrl+tab"); } }
        return shown;
    }
    public static int Count(IntPtr w) { return ListSafely(w).Count; }
}
