// "Play" and "pause" for the video you are looking at.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

static class Media
{
    // The player's own button: "Pause (k)" and "Pause keyboard shortcut k" on YouTube, "Pause video" and similar elsewhere.
    static readonly Regex Player = new Regex(@"^(?<w>play|pause)\s*(?:[\(\[]\s*(?:k|space)[^\)\]]*[\)\]]|keyboard shortcut.*|(?:current |the |this )?video)$", RegexOptions.IgnoreCase);
    static readonly Regex Plain = new Regex(@"^(?<w>play|pause)$", RegexOptions.IgnoreCase);

    class Found { public AutomationElement Strong, StrongOther, Weak; public int Buttons; }

    // want is "play" or "pause". Asking to pause something already paused does nothing.
    public static string Do(string want)
    {
        List<Apps.Win> look = new List<Apps.Win>(); IntPtr front = Apps.Front();
        foreach (Apps.Win w in Apps.Open())
            if (w.Handle == front) look.Insert(0, w); else if (Tabs.IsBrowser(w) && !Apps.IsIconic(w.Handle)) look.Add(w);
        foreach (Apps.Win w in look) { string note; if (In(w, want, out note)) return note; }
        // Nothing in the windows on screen: use whatever Windows says is playing, then the media key.
        string n; if (Session(null, want, out n)) return n;
        Keyboard.Press("playpause"); return null;
    }

    // True if this window had something to play or pause.
    public static bool In(Apps.Win w, string want, out string note)
    {
        note = null; Found f = null;
        if (Tabs.IsBrowser(w)) for (int i = 0; i < 2; i++)
        {
            f = Look(w.Handle, want); if (f == null) break;
            if (f.Strong != null || f.StrongOther != null || f.Weak != null || f.Buttons > 25) break;
            Thread.Sleep(500); // browsers only describe the page after being asked once
        }
        if (f != null && f.Strong != null && Press(f.Strong)) return true;
        if (f != null && f.StrongOther != null) { note = Already(want); return true; }
        if (Session(w, want, out note)) return true;
        return f != null && f.Weak != null && Press(f.Weak);
    }
    static string Already(string want) { return want == "play" ? "Already playing" : "Already paused"; }

    static Found Look(IntPtr h, string want)
    {
        Found r = null;
        Thread t = new Thread(delegate()
        {
            try
            {
                Found f = new Found(); double area = 0; CacheRequest c = new CacheRequest(); c.Add(AutomationElement.NameProperty); c.Add(AutomationElement.BoundingRectangleProperty);
                AutomationElementCollection all;
                using (c.Activate()) all = AutomationElement.FromHandle(h).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
                foreach (AutomationElement e in all)
                {
                    f.Buttons++; string n = (e.Cached.Name ?? "").Trim(); Match m = Player.Match(n);
                    if (m.Success) { if (m.Groups["w"].Value.ToLowerInvariant() == want) f.Strong = f.Strong ?? e; else f.StrongOther = f.StrongOther ?? e; continue; }
                    m = Plain.Match(n); if (!m.Success || m.Groups["w"].Value.ToLowerInvariant() != want) continue;
                    System.Windows.Rect b = e.Cached.BoundingRectangle; double a = b.IsEmpty ? 1 : b.Width * b.Height;
                    if (f.Weak == null || a > area) { f.Weak = e; area = a; }
                }
                r = f;
            }
            catch (Exception e) { Log.Write("Finding the player: " + e.GetType().Name); }
        });
        t.IsBackground = true; t.Start(); t.Join(4000); return r;
    }
    static bool Press(AutomationElement e)
    {
        try { object p; if (!e.TryGetCurrentPattern(InvokePattern.Pattern, out p)) return false; ((InvokePattern)p).Invoke(); return true; }
        catch (Exception) { return false; }
    }

    // ------------------------------------------------ Windows' own list of what is playing (the media flyout)
    const string Ns = "Windows.Media.Control.GlobalSystemMediaTransportControlsSession";
    static Type Wrt(string name) { return Type.GetType(name + ", Windows.Media.Control, ContentType=WindowsRuntime", true); }
    public static object Wait(object operation, Type result)
    {
        Type ext = Type.GetType("System.WindowsRuntimeSystemExtensions, System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089", true);
        foreach (MethodInfo m in ext.GetMethods())
        {
            if (m.Name != "AsTask" || !m.IsGenericMethodDefinition || m.GetGenericArguments().Length != 1 || m.GetParameters().Length != 1) continue;
            Task t = (Task)m.MakeGenericMethod(result).Invoke(null, new object[] { operation });
            if (!t.Wait(3000)) throw new TimeoutException();
            return t.GetType().GetProperty("Result").GetValue(t, null);
        }
        throw new MissingMethodException("AsTask");
    }
    // Plays or pauses the given window's program, or with no window, the one Windows considers current.
    static bool Session(Apps.Win w, string want, out string note)
    {
        note = null;
        try
        {
            Type mt = Wrt(Ns + "Manager"), st = Wrt(Ns);
            object manager = Wait(mt.GetMethod("RequestAsync").Invoke(null, null), mt), pick = null; bool playing = false;
            if (w == null) pick = mt.GetMethod("GetCurrentSession").Invoke(manager, null);
            else foreach (object s in (IEnumerable)mt.GetMethod("GetSessions").Invoke(manager, null))
            {
                string id = Apps.Norm((string)st.GetProperty("SourceAppUserModelId").GetValue(s, null) ?? "").Replace(" ", ""); bool mine = false;
                foreach (string n in w.Names) { string k = Apps.Norm(n).Replace(" ", ""); if (k.Length > 2 && id.Contains(k)) mine = true; }
                if (!mine) continue;
                bool here = TitleFits(st, s, w.Title);     // the media in this window's own page wins
                if (!here && Tabs.Only != IntPtr.Zero) continue; // the self test must not touch anything else
                if (here) { pick = s; break; }
                if (pick == null || !playing) { pick = s; playing = Playing(st, s); }
            }
            if (pick == null) return false;
            playing = Playing(st, pick);
            if (playing == (want == "play")) { note = Already(want); return true; }
            return (bool)Wait(st.GetMethod(want == "play" ? "TryPlayAsync" : "TryPauseAsync").Invoke(pick, null), typeof(bool));
        }
        catch (Exception e) { Log.Write("Media controls: " + (e.InnerException ?? e).GetType().Name); return false; }
    }
    static bool TitleFits(Type st, object s, string window)
    {
        Type pt = Wrt(Ns + "MediaProperties"); object p = Wait(st.GetMethod("TryGetMediaPropertiesAsync").Invoke(s, null), pt);
        string title = Apps.Norm((string)pt.GetProperty("Title").GetValue(p, null) ?? ""); return title.Length > 2 && Apps.Norm(window).Contains(title);
    }
    static bool Playing(Type st, object s)
    {
        object info = st.GetMethod("GetPlaybackInfo").Invoke(s, null);
        return Convert.ToInt32(Wrt(Ns + "PlaybackInfo").GetProperty("PlaybackStatus").GetValue(info, null)) == 4;
    }
}
