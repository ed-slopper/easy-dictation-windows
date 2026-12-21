// Program names that have worked once, so the name alone is enough next time: "Brave browser".
// Kept in learned-programs.txt next to Dictate.exe, one per line: what you say = the program it opens.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

static class Learned
{
    static readonly string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "learned-programs.txt");
    static readonly object gate = new object();
    static Dictionary<string, string> names;
    public static bool Save = true;               // off in self tests

    static Dictionary<string, string> Names()
    {
        if (names != null) return names;
        names = new Dictionary<string, string>();
        try
        {
            if (Save && File.Exists(path)) foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
            {
                int i = line.IndexOf('='); if (i < 1) continue;
                string say = Apps.Norm(line.Substring(0, i)), program = line.Substring(i + 1).Trim();
                if (say.Length > 1 && program.Length > 0) names[say] = program;
            }
        }
        catch (IOException) { Log.Write("Could not read learned-programs.txt."); }
        return names;
    }
    static void Store()
    {
        if (!Save) return;
        List<string> l = new List<string>(); foreach (KeyValuePair<string, string> n in names) l.Add(n.Key + " = " + n.Value);
        l.Sort();
        try { File.WriteAllLines(path, l.ToArray(), Encoding.UTF8); } catch (IOException) { Log.Write("Could not save learned-programs.txt."); }
    }

    // True if this name is new.
    public static bool Add(string said, string program)
    {
        said = Apps.Norm(said); if (said.Length < 2 || said.Length > 40) return false;
        lock (gate)
        {
            string old; if (Names().TryGetValue(said, out old) && old == program) return false;
            names[said] = program; Store(); return true;
        }
    }
    public static bool Forget(string said) // by what you say, or by the program's name
    {
        said = Apps.Norm(said); List<string> gone = new List<string>();
        lock (gate)
        {
            foreach (KeyValuePair<string, string> n in Names()) if (n.Key == said || Apps.Norm(n.Value) == said) gone.Add(n.Key);
            foreach (string g in gone) names.Remove(g);
            if (gone.Count > 0) Store();
        }
        return gone.Count > 0;
    }

    // Length of a learned name at the start of the text, with nothing but punctuation after it. 0 if there is none.
    public static int Match(string text, out string program)
    {
        program = null; int best = 0;
        lock (gate) foreach (KeyValuePair<string, string> n in Names())
        {
            Match m = Regex.Match(text, "^(?:the )?" + Regex.Escape(n.Key).Replace("\\ ", @"\W+") + @"(?:\W+please)?(?=\W*$|[,.;:!?])", RegexOptions.IgnoreCase);
            if (m.Success && m.Length > best) { best = m.Length; program = n.Value; }
        }
        return best;
    }
    public static string[] List() { lock (gate) { List<string> l = new List<string>(Names().Keys); l.Sort(); return l.ToArray(); } }
}
