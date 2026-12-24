// "Siri, note": saves what you say to a text file instead of typing it. Each note is its own file, named by date and time,
// in a dic-notes folder beside the Dictate folder. Saved after every sentence, so nothing is lost if the PC goes off.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

static class Notes
{
    public static readonly string Folder = Environment.GetEnvironmentVariable("DICTATE_NOTES") ??
        Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "dic-notes"));
    static readonly object gate = new object();
    static readonly List<string> parts = new List<string>(); static string file;

    // what is begin, add, undo or end. Returns a short message for the badge, or null.
    public static string Do(string what, string text)
    {
        lock (gate)
        {
            try
            {
                switch (what)
                {
                    case "begin": parts.Clear(); file = null; return null;
                    case "add": parts.Add(text); Save(); return null;
                    case "undo": if (parts.Count > 0) { parts.RemoveAt(parts.Count - 1); Save(); } return null;
                    case "end": bool any = parts.Count > 0; parts.Clear(); file = null; return any ? "Note saved" : "Empty note, not saved";
                }
            }
            catch (IOException) { return Failed(); }
            catch (UnauthorizedAccessException) { return Failed(); }
            return null;
        }
    }
    static string Failed() { Log.Write("Could not save a note in " + Folder); return "Can't save the note"; }
    static void Save()
    {
        string s = string.Concat(parts.ToArray()).Trim();
        if (file == null)
        {
            Directory.CreateDirectory(Folder); string name = Path.Combine(Folder, DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss"));
            file = name + ".txt"; for (int i = 2; File.Exists(file); i++) file = name + " " + i + ".txt";
        }
        if (s.Length == 0) File.Delete(file); // everything in it was scratched
        else File.WriteAllText(file, s.Replace("\n", "\r\n") + "\r\n", new UTF8Encoding(false));
    }
}
