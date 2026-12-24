// Opens a chat in the Claude app by name or position: "go to the holiday chat", "go to the third tab".
// Made from a training recording. The sidebar shares its links with Windows, so nothing depends on where they are on screen.
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;

static class Chats
{
    public class Chat { public AutomationElement Link; public string Title; }

    public static bool Is(Apps.Win w) { foreach (string n in w.Names) if (Apps.Norm(n) == "claude") return Apps.IsWeb(Apps.Class(w.Handle)); return false; }
    // The Claude window in front, or with any set, any Claude window.
    public static Apps.Win Window(bool any)
    {
        IntPtr front = Apps.Front(); Apps.Win other = null;
        foreach (Apps.Win w in Apps.Open()) if (!Tabs.IsBrowser(w) && Is(w)) { if (w.Handle == front) return w; if (other == null) other = w; }
        return any ? other : null;
    }
    public static string Tidy(string s) // "Fix the roof Started by Claude from House jobs" is called "Fix the roof"
    {
        return Regex.Replace(s, @"\s+(?:Started by Claude from|Awaiting input|Remote Control \W|\S+ \W Merged)\b.*$|\s+(?:Running|Cloud|Awaiting input)$|\s+Remote Control\b.*$", "").Trim();
    }
    static List<Chat> Read(IntPtr w)
    {
        List<Chat> l = new List<Chat>();
        CacheRequest c = new CacheRequest(); c.Add(AutomationElement.NameProperty); c.Add(AutomationElement.ClassNameProperty); AutomationElementCollection all;
        using (c.Activate()) all = AutomationElement.FromHandle(w).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Hyperlink));
        foreach (AutomationElement e in all) if (e.Cached.ClassName.Contains("row-main") && !string.IsNullOrWhiteSpace(e.Cached.Name)) l.Add(new Chat { Link = e, Title = Tidy(e.Cached.Name) });
        return l;
    }
    public static List<Chat> List(IntPtr w) // a stuck program must not stop Dictate
    {
        List<Chat> r = null; Thread t = new Thread(delegate()
        {
            for (int i = 0; i < 3 && (r == null || r.Count == 0); i++) // it only describes itself after being asked once
                try { if (i > 0) Thread.Sleep(400); r = Read(w); } catch (Exception e) { if (i == 2) Log.Write("Reading chats: " + e.GetType().Name); }
        });
        t.IsBackground = true; t.Start(); t.Join(4000); return r ?? new List<Chat>();
    }
    // The place in the list that fits best, or -1. The start of a title beats the middle, then the top of the list and short titles win,
    // and a chat that is already open comes after an equal one that is not.
    public static int Pick(IList<string> titles, string what, string current, int least)
    {
        int n = Tabs.Number(what); if (n == -1) return titles.Count - 1; if (n > 0) return n <= titles.Count ? n - 1 : -1;
        string said = Apps.Norm(what), now = Apps.Norm(current ?? ""); int best = -1; double top = 0;
        for (int i = 0; i < titles.Count; i++)
        {
            int s = Tabs.Score(what, titles[i]); if (s < least) continue; string t = Apps.Norm(titles[i]);
            double v = s + (t.StartsWith(said) ? 5 : 0) - Math.Min(2, t.Length / 25.0) - Math.Min(2.5, i * 0.05) - (now.Length > 0 && t.StartsWith(now) ? 6 : 0);
            if (best < 0 || v > top) { top = v; best = i; }
        }
        return best;
    }
    // Null if there is no such chat.
    public static string Go(Apps.Win w, string what, int least)
    {
        List<Chat> l = List(w.Handle); List<string> names = new List<string>(); foreach (Chat c in l) names.Add(c.Title);
        int i = Pick(names, what, Regex.Replace(w.Title, @" [-\u2013\u2014] Claude$", ""), least); if (i < 0) return null;
        if (!Apps.Focus(w.Handle)) return "Can't reach Claude";
        try { ((InvokePattern)l[i].Link.GetCurrentPattern(InvokePattern.Pattern)).Invoke(); return l[i].Title; }
        catch (Exception e) { Log.Write("Opening a chat: " + e.GetType().Name); return "Claude didn't open it"; }
    }
    public static string Go(string what)
    {
        Apps.Win w = Window(true); if (w == null) return "Claude isn't open";
        return Go(w, what, 65) ?? "No chat called " + what;
    }
}
