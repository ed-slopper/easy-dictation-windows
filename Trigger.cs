// The word that comes before a command. "Siri" always works. "Siri, train my word" asks you to say it eight times, and every way
// the speech engine writes it down is remembered, so mumbling it the same way works next time. It can be a different word too.
// Kept in trigger-words.txt next to Dictate.exe: words only, never audio.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

static class Trigger
{
    public const int Times = 8;                   // how often to say it
    const int Usual = 4;                          // heard this often, it counts as fully as "Siri" itself
    public static bool Save = true;               // the self tests must not change your words
    static readonly string Path = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "trigger-words.txt");
    static readonly object gate = new object();
    static readonly Dictionary<string, int> words = new Dictionary<string, int>();

    // Everyday words. They only count in front of a clear command, never alone.
    static readonly Regex Common = new Regex(@"^(?:a|an|and|are|be|but|city|c|do|for|go|he|her|here|hey|hi|his|i|if|in|is|it|just|like|me|my|no|not|now|of|oh|on|or|say|see|sees|see you|see ya|she|sir|so|sorry|story|sure|that|the|then|there|they|this|to|us|was|we|well|what|with|yes|you|your)$");
    static readonly Regex Nothing = new Regex(@"^(?:you|the|so|oh|uh|um|hmm|mm|bye|bye bye|i|a|and|yeah|yes|no|okay|ok|thank you.*|thanks.*)$"); // what the engine makes up from noise

    public static void Load()
    {
        lock (gate)
        {
            words.Clear();
            try
            {
                if (File.Exists(Path)) foreach (string line in File.ReadAllLines(Path, Encoding.UTF8))
                {
                    Match m = Regex.Match(line.Trim().ToLowerInvariant(), @"^([\w' ]{1,24}?)(?:\s*=\s*(\d+))?$"); // a word on its own was added by hand
                    if (m.Success) words[m.Groups[1].Value.Trim()] = m.Groups[2].Success ? Math.Min(999, int.Parse("0" + m.Groups[2].Value.Substring(0, Math.Min(3, m.Groups[2].Length)))) : Usual;
                }
            }
            catch (IOException) { Log.Write("Could not read trigger-words.txt."); }
        }
        Apply();
    }
    public static void Use(string list) { lock (gate) { words.Clear(); foreach (string s in list.Split(',')) { string[] p = s.Split('='); if (p.Length == 2) words[p[0]] = int.Parse(p[1]); } } Apply(); } // for the self tests
    static void Apply()
    {
        List<string> usual = new List<string>(), some = new List<string>(), weak = new List<string>();
        lock (gate) foreach (KeyValuePair<string, int> w in words)
        {
            if (Common.IsMatch(w.Key)) weak.Add(w.Key);
            else if (w.Value >= Usual) usual.Add(w.Key);
            else if (w.Value >= 2 || Commands.MaybeName(w.Key)) some.Add(w.Key);
            else weak.Add(w.Key);                 // heard once and sounds nothing like it, so it may have been somebody else
        }
        Commands.SetNames(usual, some, weak);
    }

    // All the ways one attempt was heard. Returns what to show, or null if there was nothing useful in it.
    public static string Learn(params string[] heard)
    {
        List<string> found = new List<string>();
        foreach (string h in heard) foreach (string part in Regex.Split(h ?? "", @"[.,!?;:]+"))
        {
            string w = Regex.Replace(Regex.Replace(part.ToLowerInvariant(), @"[^\w' ]", " "), @"\s+", " ").Trim();
            if (w.Length == 0 || w.Length > 24 || w.Split(' ').Length > 3 || Nothing.IsMatch(w) || Commands.IsCommand(w) || found.Contains(w)) continue;
            found.Add(w);
        }
        if (found.Count == 0) return null;
        lock (gate) foreach (string w in found) if (!Commands.IsRealName(w)) { int n; words.TryGetValue(w, out n); words[w] = n + 1; }
        Write(); Apply(); return char.ToUpper(found[0][0]) + found[0].Substring(1);
    }
    public static int Count { get { lock (gate) return words.Count; } }
    public static string Forget() { lock (gate) words.Clear(); Write(); Apply(); return "Only \"Siri\" now"; }
    static void Write()
    {
        if (!Save) return; StringBuilder b = new StringBuilder(); lock (gate) foreach (KeyValuePair<string, int> w in words) b.Append(w.Key + " = " + w.Value + "\r\n");
        try { File.WriteAllText(Path, b.ToString(), new UTF8Encoding(false)); } catch (Exception e) { Log.Write("Could not save trigger-words.txt: " + e.GetType().Name); }
    }
}
