// Dictate: say "Siri, type" and talk; the words are typed into whatever window has focus.
// Everything runs locally through whisper.cpp. Audio is held in memory only and never saved.
// Build with build.ps1 (uses the C# 5 compiler that ships with Windows).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;
using Microsoft.Win32;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--test") return Tests.Files(args);
        if (args.Length > 0 && args[0] == "--text") return Tests.Text(args[1]);
        if (args.Length > 0 && args[0] == "--mouse") return Tests.Pointing();
        if (args.Length > 0 && args[0] == "--apps") return Tests.Programs(args);
        if (args.Length > 0 && args[0] == "--windows") return Tests.Windowing(args.Length > 1);
        if (args.Length > 0 && args[0] == "--tabs") return Tests.BrowserTabs(args);
        if (args.Length > 0 && args[0] == "--hold") return Tests.Hold();
        if (args.Length > 0 && args[0] == "--media") return Tests.Video(args[1]);
        if (args.Length > 0 && args[0] == "--find") return Tests.Finding(args.Length > 1 ? args[1] : null);
        if (args.Length > 0 && args[0] == "--crash") return Tests.Crash(args[1]);
        if (args.Length > 0 && args[0] == "--boxes") return Tests.Boxes(args);
        if (args.Length > 0 && args[0] == "--mic") return Tests.Mic();
        if (args.Length > 0 && args[0] == "--type") return Tests.Typing();
        if (args.Length > 0 && args[0] == "--overlay") return Tests.ShowOverlay();
        if (args.Length > 0 && args[0].StartsWith("-")) return 2;
        bool first;
        using (Mutex m = new Mutex(true, "Local\\DictateTrayApp", out first))
        {
            if (!first) { MessageBox.Show("Dictate is already running. Look for the microphone dot near the clock.", "Dictate"); return 0; }
            Application.EnableVisualStyles();
            try { Application.Run(new TrayApp()); }
            catch (Exception e) { Log.Write(e.ToString()); MessageBox.Show(e.Message, "Dictate could not start"); return 1; }
        }
        return 0;
    }
}

static class Log
{
    // Errors only. What you say is never written here.
    public static void Write(string s)
    {
        try { File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "errors.log"), DateTime.Now.ToString("s") + " " + s + "\r\n"); }
        catch { }
    }
}

// ---------------------------------------------------------------- speech to text
class Whisper : IDisposable
{
    Process proc; int port; readonly IntPtr job;

    public Whisper()
    {
        // Tie the server to this app, so it can never be left running on its own.
        job = Native.CreateJobObject(IntPtr.Zero, null);
        Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION info = new Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
        info.Basic.LimitFlags = 0x2000; // kill on close
        Native.SetInformationJobObject(job, 9, ref info, Marshal.SizeOf(info));
        Start();
    }
    void Start()
    {
        string dir = AppDomain.CurrentDomain.BaseDirectory;
        string model = Path.Combine(dir, "model.bin");
        string exe = Path.Combine(dir, "whisper", "whisper-server.exe");
        if (!File.Exists(model) || !File.Exists(exe)) throw new Exception("Missing " + (File.Exists(exe) ? model : exe));
        TcpListener l = new TcpListener(IPAddress.Loopback, 0); l.Start();
        port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
        ProcessStartInfo si = new ProcessStartInfo(exe,
            "-m \"" + model + "\" --host 127.0.0.1 --port " + port + " -t 6 -l en -nt -sns");
        si.UseShellExecute = false; si.CreateNoWindow = true; si.WorkingDirectory = Path.GetDirectoryName(exe);
        proc = Process.Start(si);
        Native.AssignProcessToJobObject(job, proc.Handle);
    }

    public void WaitReady()
    {
        for (int i = 0; i < 150; i++)
        {
            if (proc.HasExited) throw new Exception("The speech engine stopped while starting.");
            try { using (TcpClient c = new TcpClient()) { c.Connect("127.0.0.1", port); return; } }
            catch (SocketException) { Thread.Sleep(200); }
        }
        throw new Exception("The speech engine did not start.");
    }

    // Single short words are easily misheard, so in mouse mode the engine is told which ones to expect.
    const string MouseHint = "Up. Down. Left. Right. Up a little. Closer. Click. Top left. Bottom middle. Scroll down. Play. Pause. Enter. Copy. Paste. Open Claude. Type. Stop.";

    static string Hint() // plus the program names it has learned
    {
        string h = MouseHint; string[] l = Learned.List();
        for (int i = 0; i < l.Length && i < 12; i++) h += " " + char.ToUpper(l[i][0]) + l[i].Substring(1) + ".";
        return Regex.Replace(h, @"[^\w .,-]", "");
    }

    // If the engine has crashed, start it again and carry on with the same words.
    public string Transcribe(short[] pcm, bool mouse, bool quick)
    {
        try { return Ask(pcm, mouse, quick); }
        catch (WebException)
        {
            if (!proc.WaitForExit(500)) throw;
            Log.Write("The speech engine stopped, so it was started again."); Start(); WaitReady();
            return Ask(pcm, mouse, quick);
        }
    }
    public void Crash() { proc.Kill(); proc.WaitForExit(); } // for the self test

    // quick: about twice as fast, but it makes more mistakes. The engine normally works through 30 seconds
    // of sound however short the clip is; this shortens that to about 15.
    string Ask(short[] pcm, bool mouse, bool quick)
    {
        // Whisper is unreliable on clips under about a second, so pad with silence.
        int n = Math.Max(pcm.Length + 4800, 20000);
        MemoryStream ms = new MemoryStream();
        BinaryWriter w = new BinaryWriter(ms);
        const string b = "----dictate7d9f";
        w.Write(Encoding.ASCII.GetBytes("--" + b + "\r\nContent-Disposition: form-data; name=\"response_format\"\r\n\r\ntext\r\n--" + b +
            "\r\nContent-Disposition: form-data; name=\"temperature\"\r\n\r\n0.0\r\n--" + b +
            (quick ? "\r\nContent-Disposition: form-data; name=\"audio_ctx\"\r\n\r\n768\r\n--" + b : "") +
            (mouse ? "\r\nContent-Disposition: form-data; name=\"prompt\"\r\n\r\n" + Hint() + "\r\n--" + b : "") +
            "\r\nContent-Disposition: form-data; name=\"file\"; filename=\"a.wav\"\r\nContent-Type: audio/wav\r\n\r\n"));
        w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + n * 2); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(16000); w.Write(32000); w.Write((short)2); w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data")); w.Write(n * 2);
        byte[] raw = new byte[n * 2]; Buffer.BlockCopy(pcm, 0, raw, 0, pcm.Length * 2); w.Write(raw);
        w.Write(Encoding.ASCII.GetBytes("\r\n--" + b + "--\r\n")); w.Flush();

        HttpWebRequest r = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + "/inference");
        r.Method = "POST"; r.Proxy = null; r.Timeout = 30000; r.ContentType = "multipart/form-data; boundary=" + b;
        r.ServicePoint.Expect100Continue = false; r.ContentLength = ms.Length;
        using (Stream s = r.GetRequestStream()) ms.WriteTo(s);
        using (WebResponse resp = r.GetResponse())
        using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            return Commands.Clean(sr.ReadToEnd());
    }

    public void Dispose()
    {
        try { if (!proc.HasExited) proc.Kill(); } catch { }
        Native.CloseHandle(job);
    }
}

interface IOutput { void Type(string s); void Keys(string chords); void Backspace(int n); string Mouse(MouseOp op); void Missed(string s); string App(string verb, string what); string Note(string what, string text); }

// Knows when you last typed by hand. Only the time and a count are kept, never which keys.
static class Typist
{
    public const double Pause = 3;                // seconds after your last key before dictated text appears again
    static long last = long.MinValue / 2; static int count;
    public static int Count { get { return Thread.VolatileRead(ref count); } }
    public static bool Recent { get { return Stopwatch.GetTimestamp() - Interlocked.Read(ref last) < (long)(Pause * Stopwatch.Frequency); } }
    public static void Key() { Interlocked.Exchange(ref last, Stopwatch.GetTimestamp()); Interlocked.Increment(ref count); }
}

// ---------------------------------------------------------------- is this a voice, or just the room?
static class Voice
{
    // Vowels repeat 70 to 400 times a second and also have higher tones in them. Clicks, breaths and fans
    // do not repeat, and a thump on the desk has no higher tones.
    // Returns how many 30 ms steps of the clip have that repeating sound.
    const double HighTones = 0.30;                // a 140 Hz thump measures about 0.25, speech 0.35 to 0.7
    public static int Steps(short[] pcm)
    {
        int n = pcm.Length / 2; float[] x = new float[n]; float low = 0;
        for (int i = 0; i < n; i++) { float v = (pcm[2 * i] + pcm[2 * i + 1]) * 0.5f; low += 0.12f * (v - low); x[i] = v - low; } // 8 kHz, without low rumble
        const int hop = 240, size = 480; int count = Math.Max(0, (n - size) / hop + 1); double[] e = new double[count]; double top = 0;
        for (int f = 0; f < count; f++) { double s = 0; for (int i = 0; i < size; i++) s += x[f * hop + i] * x[f * hop + i]; e[f] = Math.Sqrt(s / size); top = Math.Max(top, e[f]); }
        int voiced = 0; double[] r = new double[116];
        for (int f = 0; f < count; f++)
        {
            if (e[f] < 0.25 * top || e[f] < 25) continue;
            int at = f * hop, len = size - 116; double best = 0;
            double high = 0; float deep = x[at]; for (int i = 0; i < size; i++) { deep += 0.3f * (x[at + i] - deep); if (i > 20) high += (x[at + i] - deep) * (x[at + i] - deep); }
            if (Math.Sqrt(high / size) < HighTones * e[f]) continue;
            for (int lag = 19; lag < 116; lag++)
            {
                double ab = 0, aa = 1, bb = 1;
                for (int i = 0; i < len; i++) { float a = x[at + i], b = x[at + i + lag]; ab += a * b; aa += a * a; bb += b * b; }
                r[lag] = ab / Math.Sqrt(aa * bb);
            }
            for (int lag = 20; lag < 115; lag++) if (r[lag] > best && r[lag] >= r[lag - 1] && r[lag] >= r[lag + 1]) best = r[lag];
            if (best > 0.6) voiced++;
        }
        return voiced;
    }
    // What the speech engine tends to make up when it hears only noise.
    static readonly Regex MadeUp = new Regex(@"^\W*(?:you|the|so|oh|uh|um|hmm|mm|bye|bye bye|i|a|and|yeah|okay|ok|thank you|thank you very much|thank you so much|thanks|thanks for watching|thank you for watching|see you next time|please subscribe|i'm sorry)\W*$", RegexOptions.IgnoreCase);
    public static bool Doubtful(string text, int steps) { return steps < 4 && MadeUp.IsMatch(text); }
}

// ---------------------------------------------------------------- the engine: audio in, typed text out
class Engine
{
    class Segment { public List<short> Pcm = new List<short>(); public bool HeadSent, Rejected, Called, Opened; public long Start; }
    class Waiting { public string Text; public Action Do; } // Text is null for key presses and other commands
    readonly List<Waiting> held = new List<Waiting>();      // said while you were typing by hand
    int keysThen;                                           // Typist.Count when text was last typed
    public bool Holding { get { lock (gate) return held.Count > 0; } }
    class Job { public Segment Seg; public short[] Pcm; public bool Head; }

    public const int Frame = 480;                 // 30 ms at 16 kHz
    const int WakeHead = 16000 * 5 / 2;           // check the first 2.5 s of long speech for the wake word
    const int MaxSegment = 16000 * 28;            // Whisper's window is 30 s
    const int IdleTimeout = 16000 * 20;           // stop dictating after 20 s of silence
    const int NoteTimeout = 16000 * 180;          // notes allow time to think
    const int MouseTimeout = 16000 * 45;          // mouse mode waits longer

    readonly Whisper stt; readonly IOutput output;
    readonly object gate = new object();
    readonly Queue<Job> jobs = new Queue<Job>();
    bool busy, active, muted, mouse, noting;       // noting: active, but the words go to a note. active: typing speech. mouse: moving the cursor. Never both.
    MouseOp lastMove; string note;
    readonly Stack<int> typed = new Stack<int>(); // lengths of the pieces typed since the last command, for "scratch that"
    void Forget() { lock (typed) typed.Clear(); }
    const int CallWindow = 16000 * 6;             // after "Siri" on its own, wait 6 s for the command
    long clock, calledUntil = -1;                 // counted in samples; -1 means not waiting

    // Voice detection state, used only by the thread that calls Feed.
    double noise = 60; int loud, quiet; long quietTotal;
    readonly Queue<short[]> preroll = new Queue<short[]>();
    Segment seg; volatile bool dropCurrent;

    public event Action Changed, HelpWanted, AppsWanted;
    public event Action<string> Notice;
    public static bool GateOff;                   // the self tests can switch noise checking off to compare
    public Action<string> Heard;                  // set only by the self tests
    public bool Called { get { return Interlocked.Read(ref calledUntil) >= 0; } }
    public Engine(Whisper w, IOutput o)
    {
        stt = w; output = o;
        Thread t = new Thread(Work); t.IsBackground = true; t.Start();
    }

    public bool Active { get { lock (gate) return active; } }
    public bool Noting { get { lock (gate) return noting; } }
    public bool Mouse { get { lock (gate) return mouse; } }
    public string Note { get { lock (gate) return note; } }
    public bool Busy { get { lock (gate) return busy || jobs.Count > 0; } }
    public bool Muted { get { lock (gate) return muted; } set { if (value) EndNote(); if (value && Mouse) output.Mouse(new MouseOp("drop", 0, 0)); lock (gate) { muted = value; if (value) { active = mouse = false; held.Clear(); } } dropCurrent = true; Raise(); } }
    void Raise() { Action c = Changed; if (c != null) c(); }

    public void SetActive(bool on, bool manual)
    {
        bool wasMouse; EndNote();
        lock (gate) { wasMouse = mouse; if (active == on && !mouse) return; active = on; mouse = false; note = null; if (on) muted = false; }
        if (wasMouse) output.Mouse(new MouseOp("drop", 0, 0)); // never leave the button held down
        Interlocked.Exchange(ref quietTotal, 0);
        Forget();
        if (manual) dropCurrent = true;
        Raise();
    }

    void Tell(string s) { if (s != null && Notice != null) Notice(s); }
    void EndNote()
    {
        lock (gate) { if (!noting) return; noting = false; }
        Tell(output.Note("end", null));
    }
    public void StartNote()
    {
        SetActive(true, false); EndNote();
        output.Note("begin", null); lock (gate) noting = true;
        Interlocked.Exchange(ref quietTotal, 0); Raise();
    }

    public void StartMouse()
    {
        EndNote();
        lock (gate) { active = false; mouse = true; note = null; lastMove = null; }
        Interlocked.Exchange(ref quietTotal, 0); Forget();
        output.Mouse(new MouseOp("warm", 0, 0)); // some apps only list their buttons once they have been asked
        Raise();
    }

    public void Feed(short[] f)
    {
        if (dropCurrent) { seg = null; loud = 0; preroll.Clear(); dropCurrent = false; }
        bool isActive, isMouse, isNote; lock (gate) { if (muted) return; isMouse = mouse; isNote = noting; isActive = active || mouse; }
        long now = Interlocked.Add(ref clock, f.Length), until = Interlocked.Read(ref calledUntil);
        if (until >= 0 && now > until && seg == null && !Busy) { Interlocked.Exchange(ref calledUntil, -1); Raise(); }
        double sum = 0; for (int i = 0; i < f.Length; i++) sum += (double)f[i] * f[i];
        double rms = Math.Sqrt(sum / f.Length);
        // The noise floor drops quickly in quiet and creeps up slowly, so speech does not raise it much.
        noise = rms < noise ? noise * 0.9 + rms * 0.1 : Math.Min(noise * 1.0007 + 0.01, 1500);
        double limit = Math.Max(noise * 3.0, 90);
        bool voice = rms > (seg == null ? limit : limit * 0.7);

        if (seg == null)
        {
            preroll.Enqueue(f); while (preroll.Count > 14) preroll.Dequeue();
            loud = voice ? loud + 1 : 0;
            if (loud >= 4)
            {
                seg = new Segment(); seg.Start = now; foreach (short[] p in preroll) seg.Pcm.AddRange(p);
                preroll.Clear(); loud = 0; quiet = 0; Interlocked.Exchange(ref quietTotal, 0);
            }
            else if (isActive && !Busy && Interlocked.Add(ref quietTotal, f.Length) > (isNote ? NoteTimeout : isMouse ? MouseTimeout : IdleTimeout)) SetActive(false, false);
            return;
        }

        quiet = voice ? 0 : quiet + 1;
        bool rejected; lock (gate) rejected = seg.Rejected;
        if (rejected) { if (seg.Pcm.Count > 0) seg.Pcm = new List<short>(); }
        else seg.Pcm.AddRange(f);

        bool ended = quiet * 30 >= (isMouse ? 420 : isActive ? 800 : 550);
        if (ended || seg.Pcm.Count >= MaxSegment)
        {
            if (!rejected) Push(new Job { Seg = seg, Pcm = seg.Pcm.ToArray() });
            seg = ended ? null : new Segment { Start = now };
        }
        else if (!isActive && !seg.HeadSent && seg.Pcm.Count >= WakeHead)
        {
            seg.HeadSent = true;
            Push(new Job { Seg = seg, Pcm = seg.Pcm.ToArray(), Head = true });
        }
    }

    void Push(Job j) { lock (gate) { jobs.Enqueue(j); Monitor.PulseAll(gate); } }

    void Work()
    {
        while (true)
        {
            Job j; bool on;
            lock (gate)
            {
                while (jobs.Count == 0 && (held.Count == 0 || Typist.Recent)) { if (held.Count > 0) Monitor.Wait(gate, 150); else Monitor.Wait(gate); }
                j = jobs.Count > 0 ? jobs.Dequeue() : null; busy = true; on = active || mouse;
                if (muted) { busy = false; continue; }
            }
            if (on) Raise();
            try { if (j == null) Release(); else Handle(j, on); }
            catch (Exception e) { Log.Write(e.GetType().Name + ": " + e.Message); }
            lock (gate) busy = false;
            Raise();
        }
    }

    void Handle(Job j, bool on)
    {
        if (!on && j.Seg.Rejected) return;
        if (j.Head && on) return;                 // the full segment will be typed when it ends
        int steps = Voice.Steps(j.Pcm);
        // Try the quick way for short commands, and listen again properly unless the answer is a clear one.
        bool pointing = Mouse; string text = null; bool quick = !j.Head && j.Pcm.Length < 16000 * 5 / 2 && (pointing || !on);
        if (quick) { text = stt.Transcribe(j.Pcm, pointing, true); quick = Commands.Certain(text, pointing); }
        if (!quick) text = stt.Transcribe(j.Pcm, pointing, false);
        bool doubtful = Voice.Doubtful(text, steps);
        if (Heard != null) Heard(text + " {v" + steps + (quick ? " quick" : "") + (doubtful ? " ignored" : "") + "}");
        if (doubtful && !GateOff) return;
        lock (gate) if (muted || (on && !active && !mouse)) return;
        if (text.Length == 0) return;
        long until = Interlocked.Read(ref calledUntil);
        if (until >= 0) { j.Seg.Called = j.Seg.Start <= until; Interlocked.Exchange(ref calledUntil, -1); }
        if (j.Seg.Called && !Commands.StartsWithName(text)) text = "Siri, " + text;
        if (!j.Head)
        {
            // The early look already acted on this "Siri, type", so only the words after it are left to type.
            Hit open = j.Seg.Opened ? Commands.Find(text, true, false) : null;
            if (open != null && (open.Rule.Action == Do.Start || open.Rule.Action == Do.Note)) text = Capital(open.Rest);
            Process(text); return;
        }
        // Early look at a long utterance: ignore it, start now, or wait for the rest.
        if (!Commands.StartsWithName(text)) { lock (gate) j.Seg.Rejected = true; return; }
        Hit h = Commands.Find(text, true, false);
        if (h != null && h.Rule.Action == Do.Start) { j.Seg.Opened = true; SetActive(true, false); }
        if (h != null && h.Rule.Action == Do.Note) { j.Seg.Opened = true; StartNote(); }
    }

    static string Capital(string s) { return s.Length > 0 ? char.ToUpper(s[0]) + s.Substring(1) : s; }

    // Types the text and carries out any "Siri ..." commands in it, in order.
    public void Process(string text)
    {
        while (text.Length > 0)
        {
            bool on = Active;
            if (Commands.IsOnlyName(text)) { Interlocked.Exchange(ref calledUntil, Interlocked.Read(ref clock) + CallWindow); return; }
            if (Mouse)
            {
                List<MouseOp> ops = MouseWords.Parse(Commands.StripName(text));
                Hit cmd = ops == null ? Commands.Find(text, false, false) : null;
                List<object> plan = ops == null && cmd == null ? Commands.Plan(text) : null;
                if (plan != null)
                {
                    foreach (object step in plan)
                    {
                        MouseOp move = step as MouseOp; Hit hit = step as Hit;
                        if (move != null) { if (!RunMouse(move)) return; continue; }
                        if (!Mouse) return;
                        Run(hit);
                        if (hit.Rule.Action == Do.Start || hit.Rule.Action == Do.Note) { Process(Capital(hit.Rest)); return; }
                    }
                    return;
                }
                if (cmd != null) ops = cmd.Before.Length > 0 ? MouseWords.Parse(cmd.Before) : null;
                if (ops != null) foreach (MouseOp op in ops) if (!RunMouse(op)) return;
                if (ops == null && (cmd == null || cmd.Before.Length > 0)) Missed(cmd == null ? text : cmd.Before);
                if (cmd == null) return;
                Run(cmd); text = cmd.Rest;
                if (!Mouse && !Active) return;
                if (Active) text = Capital(text);
                continue;
            }
            Hit h = Commands.Find(text, !on, on);
            if (h == null) { if (on) TypeText(text); return; }
            if (on) TypeText(h.Before);
            Run(h);
            if (on && !Active && !Mouse) return;  // stopped: drop anything said after it
            text = Capital(h.Rest);
        }
    }

    void Missed(string s)
    {
        if (!Regex.IsMatch(s, @"\w")) return;
        output.Missed(s); lock (gate) note = "? " + s;
    }

    bool RunMouse(MouseOp op) // false once mouse mode has been stopped
    {
        if (!Mouse) return false;                 // the hotkey or menu switched it off meanwhile
        if (op.Name == "stop") { SetActive(false, false); return false; }
        if (op.Name == "again") { if (lastMove == null) return true; op = lastMove; }
        else if (op.Name == "move" || op.Name == "closer" || op.Name.StartsWith("scroll")) lastMove = op;
        string n = output.Mouse(op);
        lock (gate) note = n;
        return true;
    }

    void TypeText(string s)
    {
        if (!Regex.IsMatch(s, @"\w")) return;
        s += " ";
        if (Noting) { Tell(output.Note("add", s)); return; }
        Emit(s, delegate { if (keysThen != Typist.Count) Forget(); output.Type(s); lock (typed) typed.Push(s.Length); keysThen = Typist.Count; });
    }

    // While you are typing by hand, dictated text and commands wait their turn instead of landing in the middle of it.
    void Emit(string text, Action act)
    {
        if (Active && Typist.Recent) { lock (gate) { held.Add(new Waiting { Text = text, Do = act }); Monitor.PulseAll(gate); } Raise(); return; }
        if (Active) Release();
        act();
    }
    public void Release()
    {
        Waiting[] all; lock (gate) { all = held.ToArray(); held.Clear(); }
        foreach (Waiting w in all) w.Do();
    }

    void Run(Hit hit)
    {
        Rule r = hit.Rule;
        if (Noting) // these would otherwise act on whatever window is in front
        {
            if (r.Action == Do.Enter) { SetActive(false, false); return; }
            if (r.Action == Do.Scratch) { Tell(output.Note("undo", null)); return; }
            if (r.Keys != null && r.Keys.StartsWith("shift+enter")) { Tell(output.Note("add", r.Keys == "shift+enter" ? "\n" : "\n\n")); return; }
            if (r.Keys == "clear") { Tell("Say \"Siri, scratch that\""); return; }
        }
        switch (r.Action)
        {
            case Do.Start: SetActive(true, false); return;
            case Do.Note: StartNote(); return;
            case Do.Stop: SetActive(false, false); return;
            case Do.Help: Action w = HelpWanted; if (w != null) w(); return;
            case Do.AppList: Action q = AppsWanted; if (q != null) q(); return;
            case Do.Mouse: StartMouse(); return;
            case Do.Enter:
                Emit(null, delegate { output.Keys("enter"); Forget(); });
                if (Active) SetActive(false, false);
                return;
            case Do.Scratch:
                lock (gate) if (held.Count > 0 && held[held.Count - 1].Text != null) { held.RemoveAt(held.Count - 1); return; }
                // If you have typed by hand since, backspacing would delete your own words.
                Emit(null, delegate { int n = 0; if (keysThen != Typist.Count) Forget(); lock (typed) if (typed.Count > 0) n = typed.Pop(); if (n > 0) output.Backspace(n); });
                return;
            case Do.Keys: Emit(null, delegate { output.Keys(r.Keys); Forget(); }); return;
            case Do.Point: Emit(null, delegate { output.Mouse(MouseWords.Parse(r.Keys)[0]); Forget(); }); return;
            case Do.App: Emit(null, delegate { string said = output.App(r.Keys, hit.Arg); if (said != null && Mouse && said.StartsWith("Can't find")) output.Missed(r.Help + ": " + hit.Arg); if (said != null && Notice != null) Notice(said); Forget(); }); return;
        }
    }
}

// ---------------------------------------------------------------- microphone
class Mic : IDisposable
{
    readonly Action<short[]> sink; Thread thread; volatile bool stop; readonly ManualResetEvent opened = new ManualResetEvent(false); string error;

    public Mic(Action<short[]> s)
    {
        sink = s; thread = new Thread(Run); thread.IsBackground = true; thread.Priority = ThreadPriority.AboveNormal; thread.Start();
        opened.WaitOne(5000);
        if (error != null) Log.Write(error + " (will keep retrying)");
    }
    public string Error { get { return error; } }

    void Run()
    {
        while (!stop)
        {
            try { Capture(); }
            catch (Exception e) { error = e.Message; }
            opened.Set();
            for (int i = 0; i < 20 && !stop; i++) Thread.Sleep(100); // unplugged or busy: try again shortly
        }
    }

    void Capture()
    {
        Native.WAVEFORMATEX fmt = new Native.WAVEFORMATEX();
        fmt.wFormatTag = 1; fmt.nChannels = 1; fmt.nSamplesPerSec = 16000; fmt.wBitsPerSample = 16; fmt.nBlockAlign = 2; fmt.nAvgBytesPerSec = 32000;
        const int count = 8; int bytes = Engine.Frame * 2; int hs = Marshal.SizeOf(typeof(Native.WAVEHDR));
        int flagsAt = (int)Marshal.OffsetOf(typeof(Native.WAVEHDR), "dwFlags");
        IntPtr h; IntPtr[] hdr = new IntPtr[count], buf = new IntPtr[count];
        using (AutoResetEvent ev = new AutoResetEvent(false))
        {
            int rc = Native.waveInOpen(out h, -1, ref fmt, ev.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, 0x50000);
            if (rc != 0) throw new Exception("Could not open the microphone (code " + rc + ").");
            try
            {
                for (int i = 0; i < count; i++)
                {
                    buf[i] = Marshal.AllocHGlobal(bytes); hdr[i] = Marshal.AllocHGlobal(hs);
                    Native.WAVEHDR wh = new Native.WAVEHDR(); wh.lpData = buf[i]; wh.dwBufferLength = bytes;
                    Marshal.StructureToPtr(wh, hdr[i], false);
                    Native.waveInPrepareHeader(h, hdr[i], hs); Native.waveInAddBuffer(h, hdr[i], hs);
                }
                rc = Native.waveInStart(h); if (rc != 0) throw new Exception("Could not start the microphone (code " + rc + ").");
                error = null; opened.Set();
                int next = 0; int idle = 0;
                while (!stop)
                {
                    if (!ev.WaitOne(500)) { if (++idle >= 4) throw new Exception("The microphone stopped sending audio."); }
                    while ((Marshal.ReadInt32(hdr[next], flagsAt) & 1) != 0)
                    {
                        idle = 0;
                        short[] f = new short[Engine.Frame]; Marshal.Copy(buf[next], f, 0, f.Length);
                        rc = Native.waveInAddBuffer(h, hdr[next], hs);
                        if (rc != 0) throw new Exception("The microphone was disconnected (code " + rc + ").");
                        next = (next + 1) % count;
                        sink(f);
                    }
                }
            }
            finally
            {
                Native.waveInReset(h);
                for (int i = 0; i < count; i++) if (hdr[i] != IntPtr.Zero) { Native.waveInUnprepareHeader(h, hdr[i], hs); Marshal.FreeHGlobal(hdr[i]); Marshal.FreeHGlobal(buf[i]); }
                Native.waveInClose(h);
            }
        }
    }
    public void Dispose() { stop = true; thread.Join(2000); }
}

// ---------------------------------------------------------------- typing into the focused window
class Keyboard : IOutput
{
    static Native.INPUT Key(ushort vk, ushort scan, uint flags)
    {
        Native.INPUT i = new Native.INPUT(); i.type = 1; i.ki.wVk = vk; i.ki.wScan = scan; i.ki.dwFlags = flags; return i;
    }
    static void Send(List<Native.INPUT> l)
    {
        if (l.Count == 0) return;
        uint n = Native.SendInput((uint)l.Count, l.ToArray(), Marshal.SizeOf(typeof(Native.INPUT)));
        if (n != l.Count) Log.Write("Windows blocked typing into this window (it may be running as administrator).");
    }
    static ushort Code(string k)
    {
        switch (k)
        {
            case "ctrl": return 0x11; case "shift": return 0x10; case "alt": return 0x12; case "win": return 0x5B;
            case "enter": return 0x0D; case "tab": return 0x09; case "escape": return 0x1B; case "backspace": return 0x08; case "delete": return 0x2E;
            case "left": return 0x25; case "up": return 0x26; case "right": return 0x27; case "down": return 0x28;
            case "home": return 0x24; case "end": return 0x23; case "pageup": return 0x21; case "pagedown": return 0x22;
            case "plus": return 0xBB; case "minus": return 0xBD; case "f5": return 0x74; case "f11": return 0x7A;
            case "mute": return 0xAD; case "volumedown": return 0xAE; case "volumeup": return 0xAF;
            case "nexttrack": return 0xB0; case "prevtrack": return 0xB1; case "playpause": return 0xB3;
        }
        if (k.Length == 1 && k[0] >= (char)49 && k[0] <= (char)57) return (ushort)k[0]; // 1 to 9
        if (k.Length == 1 && k[0] >= (char)97 && k[0] <= (char)122) return (ushort)char.ToUpperInvariant(k[0]);
        throw new ArgumentException("Unknown key: " + k);
    }
    public static void Press(string chords) { new Keyboard().Keys(chords); }
    static Native.INPUT Press(ushort vk, bool up)
    {   // arrows, Home, Delete, Windows and media keys need the "extended" flag
        bool ext = (vk >= 0x21 && vk <= 0x28) || vk == 0x2E || vk == 0x5B || vk >= 0xAD && vk <= 0xB3;
        return Key(vk, 0, (ext ? 1u : 0u) | (up ? 2u : 0u));
    }
    public string Mouse(MouseOp op) { return Pointer.Do(op); }
    public string App(string verb, string what) { return Apps.Do(verb, what); }
    public string Note(string what, string text) { return Notes.Do(what, text); }
    // Things said in mouse mode that are not commands yet. Words only, never audio, and only from mouse mode.
    public static readonly string MissedFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "missed-mouse-commands.txt");
    public void Missed(string s)
    {
        try { File.AppendAllText(MissedFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "  " + s + "\r\n"); }
        catch (IOException) { Log.Write("Could not write to missed-mouse-commands.txt."); }
    }
    public static void Check(string chords) { foreach (string k in chords.Split((char)32, (char)43)) Code(k); }
    public void Keys(string chords) // "ctrl+a ctrl+c": hold, press, release, then the next one
    {
        List<Native.INPUT> l = new List<Native.INPUT>();
        foreach (string chord in chords.Split((char)32))
        {
            string[] k = chord.Split((char)43);
            for (int i = 0; i < k.Length; i++) l.Add(Press(Code(k[i]), false));
            for (int i = k.Length - 1; i >= 0; i--) l.Add(Press(Code(k[i]), true));
        }
        Send(l);
    }
    public void Backspace(int n)
    {
        List<Native.INPUT> l = new List<Native.INPUT>();
        for (int i = 0; i < n; i++) { l.Add(Press(8, false)); l.Add(Press(8, true)); }
        Send(l);
    }
    public void Type(string s)
    {
        List<Native.INPUT> l = new List<Native.INPUT>();
        foreach (char c in s) { l.Add(Key(0, c, 4)); l.Add(Key(0, c, 6)); }
        Send(l);
    }
}

// ---------------------------------------------------------------- tray icon, hotkey, on-screen indicator
class Overlay : Form
{
    string text = "";
    readonly System.Windows.Forms.Timer pulse = new System.Windows.Forms.Timer(); readonly Stopwatch clock = Stopwatch.StartNew();
    // Fades smoothly between these two opacities, once per PulseSeconds.
    const double Faintest = 0.20, Strongest = 0.65, PulseSeconds = 1.6;
    public Overlay()
    {
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(24, 24, 27); Opacity = Faintest; Size = new Size(96, 26); DoubleBuffered = true;
        pulse.Interval = 40;
        pulse.Tick += delegate { Opacity = Faintest + (Strongest - Faintest) * (0.5 - 0.5 * Math.Cos(clock.Elapsed.TotalSeconds * 2 * Math.PI / PulseSeconds)); };
        VisibleChanged += delegate { pulse.Enabled = Visible; };
    }
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {   // topmost, click-through, never takes focus, hidden from Alt+Tab
        get { CreateParams p = base.CreateParams; p.ExStyle |= 0x8 | 0x20 | 0x80 | 0x80000 | 0x08000000; return p; }
    }
    public void Set(string s)
    {
        text = s.Length > 32 ? s.Substring(0, 30) + "..." : s;
        Width = Math.Max(96, TextRenderer.MeasureText(text, SystemFonts.MessageBoxFont).Width + 40);
        Rectangle a = Screen.FromPoint(Cursor.Position).WorkingArea;
        Location = new Point(a.Left + 10, a.Top + 10);
        if (!Visible) Show();
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        e.Graphics.FillEllipse(Brushes.Crimson, 9, Height / 2 - 5, 10, 10);
        using (Font f = new Font("Segoe UI", 9f))
            TextRenderer.DrawText(e.Graphics, text, f, new Rectangle(23, 0, Width - 24, Height), Color.White, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
    }
}

class HotkeyWindow : NativeWindow
{
    public Action Pressed; public bool Ok;
    public int Seen;                              // every key, including ones typed by programs; used by the self test
    [StructLayout(LayoutKind.Sequential)] struct RAWDEVICE { public ushort Page, Usage; public uint Flags; public IntPtr Target; }
    [StructLayout(LayoutKind.Sequential)] struct RAWKEY { public uint Type, Size; public IntPtr Device, W; public ushort Code, Flags, Reserved, VKey; public uint Message, Extra; }
    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterRawInputDevices(RAWDEVICE[] d, uint n, uint size);
    [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr h, uint cmd, out RAWKEY k, ref uint size, uint header);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int k);
    public bool Watch() // be told about key presses, passively: nothing is blocked, changed or recorded
    {
        RAWDEVICE d = new RAWDEVICE(); d.Page = 1; d.Usage = 6; d.Flags = 0x100; d.Target = Handle;
        return RegisterRawInputDevices(new RAWDEVICE[] { d }, 1, (uint)Marshal.SizeOf(d));
    }
    void RawKey(IntPtr h)
    {
        RAWKEY k; uint n = (uint)Marshal.SizeOf(typeof(RAWKEY));
        if (GetRawInputData(h, 0x10000003, out k, ref n, 24) == uint.MaxValue || k.Type != 1 || (k.Flags & 1) != 0) return;
        Seen++;
        if (k.Device == IntPtr.Zero) return;      // typed by a program, such as Dictate itself
        int v = k.VKey;
        bool writes = v == 8 || v == 9 || v == 13 || v == 32 || (v >= 0x25 && v <= 0x28) || v == 0x2E || (v >= 0x30 && v <= 0x5A) || (v >= 0x60 && v <= 0x6F) || (v >= 0xBA && v <= 0xE2);
        bool shortcut = GetAsyncKeyState(0x11) < 0 || GetAsyncKeyState(0x12) < 0 || GetAsyncKeyState(0x5B) < 0 || GetAsyncKeyState(0x5C) < 0;
        if (writes && !shortcut) Typist.Key();
    }
    public HotkeyWindow() { CreateHandle(new CreateParams()); Ok = Native.RegisterHotKey(Handle, 1, 0x4003, (uint)Keys.D); } // Ctrl+Alt+D
    protected override void WndProc(ref Message m) { if (m.Msg == 0x312 && Pressed != null) Pressed(); if (m.Msg == 0xFF) RawKey(m.LParam); base.WndProc(ref m); }
}

class TrayApp : ApplicationContext
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    readonly NotifyIcon tray = new NotifyIcon(); readonly Overlay overlay = new Overlay();
    readonly Icon idleIcon = Dot(Color.MediumSeaGreen), liveIcon = Dot(Color.Crimson), offIcon = Dot(Color.Gray);
    readonly HotkeyWindow hotkey; readonly Whisper stt; readonly Engine engine; readonly Mic mic;
    readonly MenuItem toggle, mute, startup;

    readonly System.Windows.Forms.Timer noticeTimer = new System.Windows.Forms.Timer(); string notice;

    public TrayApp()
    {
        IntPtr force = overlay.Handle; // created on this thread so BeginInvoke works
        stt = new Whisper(); stt.WaitReady();
        engine = new Engine(stt, new Keyboard());
        toggle = new MenuItem("", delegate { engine.SetActive(!engine.Active, true); });
        mute = new MenuItem("Microphone off", delegate { engine.Muted = !engine.Muted; });
        startup = new MenuItem("Start with Windows", delegate { SetStartup(!startup.Checked); });
        tray.ContextMenu = new ContextMenu(new MenuItem[] { toggle, mute, new MenuItem("What can I say?", delegate { ShowHelp(); }), new MenuItem("Programs I can open", delegate { ShowApps(); }), new MenuItem("Missed mouse commands", delegate { ShowMissed(); }), new MenuItem("My notes", delegate { Directory.CreateDirectory(Notes.Folder); Process.Start("explorer.exe", "\"" + Notes.Folder + "\""); }), new MenuItem("-"), startup, new MenuItem("Quit", delegate { ExitThread(); }) });
        tray.ContextMenu.Popup += delegate { startup.Checked = GetStartup(); };
        tray.DoubleClick += delegate { engine.SetActive(!engine.Active, true); };
        engine.Changed += delegate { try { overlay.BeginInvoke((Action)Refresh); } catch (InvalidOperationException) { } };
        Thread names = new Thread(Apps.Load); names.IsBackground = true; names.Start();
        noticeTimer.Interval = 2500; noticeTimer.Tick += delegate { noticeTimer.Stop(); notice = null; Refresh(); };
        engine.Notice += delegate(string s) { try { overlay.BeginInvoke((Action)delegate { notice = s; noticeTimer.Stop(); noticeTimer.Start(); Refresh(); }); } catch (InvalidOperationException) { } };
        engine.AppsWanted += delegate { try { overlay.BeginInvoke((Action)ShowApps); } catch (InvalidOperationException) { } };
        engine.HelpWanted += delegate { try { overlay.BeginInvoke((Action)ShowHelp); } catch (InvalidOperationException) { } };
        hotkey = new HotkeyWindow(); if (!hotkey.Watch()) Log.Write("Could not watch for typing, so dictation will not pause while you type."); hotkey.Pressed = delegate { engine.SetActive(!engine.Active, true); };
        mic = new Mic(engine.Feed);
        Refresh(); tray.Visible = true;
        tray.ShowBalloonTip(5000, "Dictate is ready", mic.Error ?? "Click where you want text, say \"Siri, type\", then talk. Say \"Siri, stop\" to finish, or \"Siri, help\" for every command.", mic.Error == null ? ToolTipIcon.Info : ToolTipIcon.Warning);
    }

    void Refresh()
    {
        bool on = engine.Active, off = engine.Muted;
        tray.Icon = off ? offIcon : on || engine.Mouse ? liveIcon : idleIcon;
        tray.Text = off ? "Dictate: microphone off" : engine.Mouse ? "Dictate: moving the mouse" : engine.Noting ? "Dictate: taking a note" : on ? "Dictate: typing what you say" : "Dictate: say \"Siri, type\"";
        toggle.Text = (on ? "Stop dictating" : "Start dictating") + (hotkey != null && hotkey.Ok ? "\tCtrl+Alt+D" : "");
        mute.Checked = off;
        if (notice != null) overlay.Set(notice); else if (engine.Called) overlay.Set("Yes?"); else if (engine.Holding) overlay.Set("Waiting for you"); else if (engine.Mouse) overlay.Set(engine.Note ?? "Mouse"); else if (engine.Noting) overlay.Set(engine.Busy ? "Writing note..." : "Note: listening"); else if (on) overlay.Set(engine.Busy ? "Writing..." : "Listening"); else overlay.Hide();
    }
    static void ShowMissed()
    {
        if (File.Exists(Keyboard.MissedFile)) Process.Start("notepad.exe", "\"" + Keyboard.MissedFile + "\"");
        else MessageBox.Show("Nothing missed yet. Anything you say in mouse mode that is not a command will be listed here.", "Dictate");
    }
    Form help;
    void ShowApps()
    {
        StringBuilder b = new StringBuilder(); string[] known = Learned.List();
        if (known.Length > 0) b.Append("Learned: say \"Siri\" and just the name (in mouse mode, only the name).\r\n\r\n" + string.Join("\r\n", known) + "\r\n\r\n");
        b.Append("Say \"Siri, open\" and any of these.\r\n\r\n");
        foreach (Apps.App a in Apps.All()) b.Append(a.Name).Append("\r\n");
        ShowText("Programs I can open", b.ToString());
    }
    void ShowHelp() { ShowText("Dictate commands", Commands.HelpText()); }
    void ShowText(string title, string body)
    {
        if (help != null && !help.IsDisposed) help.Close();
        help = new Form(); help.Text = title; help.Size = new Size(620, 640); help.StartPosition = FormStartPosition.CenterScreen; help.Icon = idleIcon;
        TextBox t = new TextBox(); t.Multiline = true; t.ReadOnly = true; t.ScrollBars = ScrollBars.Vertical; t.Dock = DockStyle.Fill; t.Font = new Font("Segoe UI", 10f);
        t.BackColor = SystemColors.Window; t.Text = body; t.Select(0, 0); help.Controls.Add(t); help.Show();
    }
    static bool GetStartup() { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("Dictate") != null; }
    static void SetStartup(bool on)
    {
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
            if (on) k.SetValue("Dictate", "\"" + Application.ExecutablePath + "\""); else k.DeleteValue("Dictate", false);
    }
    static Icon Dot(Color c)
    {
        using (Bitmap b = new Bitmap(32, 32)) using (Graphics g = Graphics.FromImage(b)) using (Brush f = new SolidBrush(c)) using (Pen p = new Pen(Color.White, 3))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.FillEllipse(f, 1, 1, 30, 30);
            g.FillEllipse(Brushes.White, 12, 6, 8, 8); g.FillRectangle(Brushes.White, 12, 10, 8, 5); g.FillEllipse(Brushes.White, 12, 11, 8, 8);
            g.DrawArc(p, 8, 9, 16, 13, 0, 180); g.DrawLine(p, 16, 22, 16, 27);
            return Icon.FromHandle(b.GetHicon());
        }
    }
    protected override void ExitThreadCore() { tray.Visible = false; Pointer.Release(); mic.Dispose(); stt.Dispose(); base.ExitThreadCore(); }
}

// ---------------------------------------------------------------- self tests (Dictate.exe --test a.wav ..., --mic, --type)
class Recorder : IOutput
{
    public StringBuilder Sb = new StringBuilder();
    public void Type(string s) { Sb.Append(s); }
    public string App(string verb, string what) { Sb.Append("<" + verb + (what == null ? "" : ":" + what) + ">"); return null; }
    public bool Real; // also save notes for real
    public string Note(string what, string text) { Sb.Append(what == "add" ? "(" + text.Replace("\n", "/") + ")" : "<note " + what + ">"); return Real ? Notes.Do(what, text) : null; }
    public void Missed(string s) { Sb.Append("{missed: " + s + "}"); }
    public string Mouse(MouseOp op) { if (op.Name != "warm" && op.Name != "drop") Sb.Append("<" + op + ">"); return null; }
    public void Keys(string k) { Keyboard.Check(k); Sb.Append("<" + k + ">"); }
    public void Backspace(int n) { Sb.Length = Math.Max(0, Sb.Length - n); }
}

static class Tests
{
    static readonly StringBuilder report = new StringBuilder();
    static void Say(string s) { report.AppendLine(s); }
    static int Done(int rc) { File.WriteAllText(Environment.GetEnvironmentVariable("DICTATE_REPORT") ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "test-output.txt"), report.ToString()); return rc; }

    public static int Files(string[] args) // each WAV must be 16 kHz mono 16-bit with a 44-byte style header
    {
        try
        {
            Learned.Save = false; Learned.Add("Brave browser", "Brave"); Learned.Add("Discord", "Discord"); Learned.Add("Claude", "Claude");
            Engine.GateOff = Environment.GetEnvironmentVariable("DICTATE_GATEOFF") == "1";
            using (Whisper w = new Whisper())
            {
                w.WaitReady();
                for (int a = 1; a < args.Length; a++)
                {
                    byte[] d = File.ReadAllBytes(args[a]); int at = 12;
                    while (Encoding.ASCII.GetString(d, at, 4) != "data") at += 8 + BitConverter.ToInt32(d, at + 4);
                    int len = Math.Min(BitConverter.ToInt32(d, at + 4), d.Length - at - 8) / 2; at += 8;
                    Recorder r = new Recorder(); r.Real = Environment.GetEnvironmentVariable("DICTATE_NOTES") != null; Engine e = new Engine(w, r); string heard = ""; e.Heard = delegate(string h) { heard += " / " + h; };
                    Random rnd = new Random(1); Stopwatch sw = new Stopwatch(); long worst = 0;
                    int total = len + 16000 * 2;
                    for (int i = 0; i + Engine.Frame <= total; i += Engine.Frame)
                    {
                        short[] f = new short[Engine.Frame];
                        for (int k = 0; k < f.Length; k++) f[k] = (short)Math.Max(-32768, Math.Min(32767, (i + k < len ? BitConverter.ToInt16(d, at + (i + k) * 2) : 0) + rnd.Next(-40, 41)));
                        e.Feed(f);
                        sw.Restart(); while (e.Busy) Thread.Sleep(2); worst = Math.Max(worst, sw.ElapsedMilliseconds);
                    }
                    bool before = e.Active;
                    for (int i = 0; i < 16000 * 21; i += Engine.Frame) { short[] f = new short[Engine.Frame]; for (int k = 0; k < f.Length; k++) f[k] = (short)rnd.Next(-40, 41); e.Feed(f); }
                    Say(Path.GetFileName(args[a]) + " | mouse=" + e.Mouse + " active=" + before + " | after 21s silence=" + e.Active + " | slowest=" + worst + "ms | typed: [" + r.Sb + "]\r\n      heard" + heard);
                }
            }
            return Done(0);
        }
        catch (Exception e) { Say(e.ToString()); return Done(1); }
    }

    // Checks every phrase in the command table, then each line of a file: "on|text|expected result".
    public static int Text(string file)
    {
        int bad = 0, n = 0; Learned.Save = false; Learned.Add("Brave browser", "Brave"); Learned.Add("cloud", "Claude");
        Commands.AppExists = delegate(string s) { return Regex.IsMatch(s, @"^\|?(claude|brave|browser|discord)(\|(claude|brave))?$", RegexOptions.IgnoreCase); };
        foreach (Rule r in Commands.All) foreach (string p in r.Phrases)
        {
            n++; if (r.Action == Do.Keys) Keyboard.Check(r.Keys);
            Hit h = Commands.Find("Siri, " + p + ".", true, false);
            if (h == null || h.Rule != r) { bad++; Say("WRONG RULE: " + p + " -> " + (h == null ? "none" : h.Rule.Help)); }
        }
        foreach (string line in File.ReadAllLines(file, Encoding.UTF8))
        {
            string[] a = line.Split((char)124); if (a.Length < 3) continue; n++;
            Recorder o = new Recorder(); Engine e = new Engine(null, o); e.SetActive(a[0] == "on", false); if (a[0] == "mouse") e.StartMouse(); e.Process(a[1]);
            string want = string.Join("|", a, 2, a.Length - 2), got = o.Sb + (e.Called ? "{waiting}" : "") + (e.Mouse ? "{mouse}" : e.Active ? "{on}" : "{off}");
            if (got != want) { bad++; Say("FAIL [" + a[1] + "] expected " + want + " got " + got); }
        }
        Say((n - bad) + " of " + n + " passed"); return Done(bad == 0 ? 0 : 1);
    }

    // Snaps to and clicks buttons in its own window only, then puts the cursor back. Also times a look at the window that was in front.
    public static int Pointing()
    {
        Pointer.RealPixels(); IntPtr front = Native.GetForegroundWindow(); Point home = Pointer.Position;
        int left = 0, right = 0, dbl = 0; string notes = ""; bool safe = true; Exception bad = null;
        Form f = new Form(); f.Text = "Dictate mouse test"; f.TopMost = true; f.StartPosition = FormStartPosition.CenterScreen; f.ClientSize = new Size(520, 300);
        Button a = new Button(); a.Text = "Alpha"; a.SetBounds(80, 100, 90, 34); a.Click += delegate { left++; };
        Button b = new Button(); b.Text = "Beta"; b.SetBounds(330, 100, 90, 34); b.MouseUp += delegate(object o, MouseEventArgs m) { if (m.Button == MouseButtons.Right) right++; };
        Panel p = new Panel(); p.SetBounds(200, 200, 100, 60); p.BackColor = Color.SteelBlue; p.DoubleClick += delegate { dbl++; };
        f.Controls.Add(a); f.Controls.Add(b); f.Controls.Add(p);
        f.Shown += delegate
        {
            Point start = f.PointToScreen(new Point(230, 160)), mid = f.PointToScreen(new Point(250, 230)); IntPtr h = f.Handle;
            Thread t = new Thread(delegate()
            {
                try
                {
                    Pointer.RealPixels(); Thread.Sleep(500);
                    Pointer.Do(new MouseOp("move", start.X - Pointer.Position.X, start.Y - Pointer.Position.Y));
                    foreach (string op in new string[] { "closer", "click", "closer", "rightclick", "panel", "doubleclick" })
                    {
                        if (op == "panel") { Pointer.Do(new MouseOp("move", mid.X - Pointer.Position.X, mid.Y - Pointer.Position.Y)); continue; }
                        if (Pointer.WindowUnder() != h) { safe = false; break; }
                        notes += op + ":" + Pointer.Do(new MouseOp(op, 0, 0)) + " "; Thread.Sleep(150);
                    }
                }
                catch (Exception e) { bad = e; }
                try
                {
                    Rectangle all = Screen.PrimaryScreen.Bounds;
                    foreach (string w in new string[] { "top left", "top middle", "top right", "bottom right", "bottom middle screen", "bottom left", "middle of the screen" })
                    {
                        Pointer.Do(MouseWords.Parse(w)[0]); Point q = Pointer.Position;
                        notes += "| " + w + "=" + q.X + "," + q.Y + " ";
                    }
                    notes += "| form sees screen " + all.Width + "x" + all.Height;
                }
                catch (Exception e) { bad = e; }
                f.BeginInvoke((Action)f.Close);
            }); t.IsBackground = true; t.Start();
        };
        Application.Run(f);
        Pointer.Do(new MouseOp("move", home.X - Pointer.Position.X, home.Y - Pointer.Position.Y));
        Say((bad == null && safe && left == 1 && right == 1 && dbl == 1 ? "PASS" : "FAIL") + " left=" + left + " right=" + right + " double=" + dbl + " safe=" + safe + " | " + notes + (bad == null ? "" : bad.ToString()));
        int[] count = new int[2];
        for (int i = 0; i < 2; i++)
        {
            Stopwatch sw = Stopwatch.StartNew(); int k = i; Thread t = new Thread(delegate() { try { Pointer.RealPixels(); count[k] = Pointer.Scan(front).Count; } catch { count[k] = -1; } });
            t.IsBackground = true; t.Start(); bool ok = t.Join(8000);
            Say("look " + (i + 1) + " at the front window: " + (ok ? count[i] + " buttons and links" : "gave up") + " in " + sw.ElapsedMilliseconds + "ms"); Thread.Sleep(700);
        }
        return Done(0);
    }

    public static int Programs(string[] args) // only looks; opens nothing
    {
        Stopwatch sw = Stopwatch.StartNew(); Apps.Load(); Say(Apps.All().Count + " programs in " + sw.ElapsedMilliseconds + "ms, " + Apps.Open().Count + " windows open");
        for (int i = 1; i < args.Length; i++)
        {
            sw.Restart(); Apps.Found f = Apps.Find(args[i], false, 65);
            Say(args[i] + (Apps.IsProgram(args[i]) ? " [go to: program]" : " [go to: screen]") + " -> " + (f == null ? "nothing" : (f.Window != null ? "switch to " : "start ") + f.Name) + " (" + sw.ElapsedMilliseconds + "ms)");
        }
        return Done(0);
    }

    static string Where(IntPtr h) { Apps.RECT r; Apps.DwmGetWindowAttribute(h, 9, out r, 16); return r.L + "," + r.T + "," + r.R + "," + r.B; }
    // Moves, sizes and switches between two windows of its own. With launch, also opens and closes Calculator if it is not already open.
    public static int Windowing(bool launch)
    {
        Pointer.RealPixels(); IntPtr front = Native.GetForegroundWindow(); Exception bad = null; bool ok = true;
        Form a = new Form(), b = new Form(); a.Text = "Zebra Alpha"; b.Text = "Walrus Beta"; a.Size = b.Size = new Size(500, 300);
        RichTextBox box = new RichTextBox(); box.Dock = DockStyle.Top; box.Height = 80; box.Text = "line one\nline two"; a.Controls.Add(box);
        ListBox items = new ListBox(); items.Dock = DockStyle.Bottom; items.Items.Add("one"); items.SelectedIndex = 0; a.Controls.Add(items);
        a.Shown += delegate
        {
            b.Show(); IntPtr ha = a.Handle, hb = b.Handle;
            Thread t = new Thread(delegate()
            {
                try
                {
                    Pointer.RealPixels(); Thread.Sleep(500);
                    Action<string, bool> check = delegate(string n, bool v) { Say((v ? "ok   " : "FAIL ") + n); ok &= v; };
                    string got; check("not learned yet", Learned.Match("zebra alpha", out got) == 0);
                    Apps.Do("open", "zebra alpha"); Thread.Sleep(200); check("switch to a window", Native.GetForegroundWindow() == ha);
                    if (Native.GetForegroundWindow() == ha)
                    {
                        a.Invoke((Action)delegate { items.Focus(); }); Thread.Sleep(200); string no = Apps.Do("clear", null); Thread.Sleep(200);
                        check("delete refuses in a list", no != null);
                        a.Invoke((Action)delegate { box.Focus(); }); Thread.Sleep(200); string yes = Apps.Do("clear", null); Thread.Sleep(300);
                        string left = null; a.Invoke((Action)delegate { left = box.Text; }); check("delete empties a text box", yes == null && left == "");
                    }
                    else { ok = false; Say("FAIL test window lost focus"); }
                    check("learned it", Learned.Match("Zebra Alpha.", out got) > 0); check("not in the middle of a sentence", Learned.Match("zebra alpha is nice", out got) == 0);
                    Apps.Do("open", "wolrus bita"); check("sound-alikes are learned", Learned.Match("wolrus bita", out got) > 0);
                    string rough = Apps.Do("open", "zebna alfha"); check("rough guesses open but are not learned", !rough.StartsWith("Can't") && Learned.Match("zebna alfha", out got) == 0);
                    Apps.Do("forget", "zebra alpha"); check("forgot it", Learned.Match("zebra alpha", out got) == 0);
                    Apps.Do("open", "walrus beta"); Thread.Sleep(200); check("switch to the other", Native.GetForegroundWindow() == hb);
                    if (Native.GetForegroundWindow() == hb)
                    {
                        Apps.Do("maximize", null); Thread.Sleep(400); check("maximize", Apps.IsZoomed(hb));
                        Apps.Do("restore", null); Thread.Sleep(400); check("restore", !Apps.IsZoomed(hb));
                        Apps.Do("minimize", "walrus beta"); Thread.Sleep(400); check("minimize by name", Apps.IsIconic(hb));
                        Apps.Do("open", "walrus beta"); Thread.Sleep(400); check("bring back a minimized window", !Apps.IsIconic(hb) && Native.GetForegroundWindow() == hb);
                        Apps.Do("maximize", null); Thread.Sleep(400);
                        Apps.Do("pair", "walrus beta|zebra alpha"); Thread.Sleep(400);
                        string wa = Where(ha), wb = Where(hb); Say("     left " + wb + "  right " + wa);
                        string[] l = wb.Split((char)44), r = wa.Split((char)44); check("split two programs, no gap", l[2] == r[0] && l[1] == r[1] && l[3] == r[3]);
                        Apps.Do("right", "walrus beta"); Thread.Sleep(300); check("move to the right half", Where(hb) == wa);
                        check("close needs a clear name", Apps.Do("close", "wolrus bita") != null && Apps.Find("walrus beta", true, 65) != null);
                    }
                    if (launch && Apps.Find("calculator", true, 80) == null)
                    {
                        Say("     " + Apps.Do("open", "calculator")); Apps.Found f = null;
                        for (int i = 0; i < 40 && f == null; i++) { Thread.Sleep(250); f = Apps.Find("calculator", true, 80); }
                        check("start a program", f != null);
                        if (f != null) { Thread.Sleep(800); Apps.Do("close", "calculator"); Thread.Sleep(1200); check("close it by name", Apps.Find("calculator", true, 80) == null); }
                    }
                }
                catch (Exception e) { bad = e; }
                a.BeginInvoke((Action)a.Close);
            }); t.IsBackground = true; t.Start();
        };
        Application.Run(a); Apps.Focus(front);
        Say(ok && bad == null ? "PASS" : "FAIL " + bad); return Done(0);
    }

    // "--tabs marker name=title ...": only acts if the front browser window's title contains the marker, so it never touches a real one.
    public static int BrowserTabs(string[] args)
    {
        int bad = 0; Apps.Win w = null;
        for (int i = 0; i < 40 && w == null; i++) { foreach (Apps.Win o in Apps.Open()) if (Tabs.IsBrowser(o) && o.Title.Contains(args[1])) w = o; if (w == null) Thread.Sleep(250); }
        if (w == null) { Say("FAIL no test browser window"); return Done(1); }
        Tabs.Only = w.Handle; Thread.Sleep(1200); Pointer.RealPixels(); Apps.Focus(w.Handle); Say(Tabs.Count(w.Handle) + " tabs");
        for (int i = 2; i < args.Length; i++)
        {
            if (Apps.Front() != w.Handle) { Say("STOPPED: another window came to the front"); bad++; break; }
            string[] p = args[i].Split((char)61); Stopwatch sw = Stopwatch.StartNew(); string note = Apps.Do("tab", p[0]); long ms = sw.ElapsedMilliseconds; Thread.Sleep(350);
            string now = ""; foreach (Apps.Win o in Apps.Open()) if (o.Handle == w.Handle) now = o.Title;
            bool ok = now.Contains(p[1]); if (!ok) bad++;
            Say((ok ? "ok   " : "FAIL ") + p[0] + " -> " + now + " (" + ms + "ms)" + (note == null ? "" : " badge: " + note));
        }
        Say(bad == 0 ? "PASS" : "FAILED " + bad); return Done(bad);
    }

    public static int Hold() // pretends keys are being typed by hand; types nothing for real
    {
        Recorder o = new Recorder(); Engine e = new Engine(null, o); bool ok = true;
        Action<string, string> check = delegate(string name, string want) { bool good = o.Sb.ToString() == want; ok &= good; Say((good ? "ok   " : "FAIL ") + name + (good ? "" : ": " + o.Sb)); };
        e.SetActive(true, false);
        e.Process("One."); check("types at once when you are not typing", "One. ");
        Typist.Key(); e.Process("Two."); check("waits while you type", "One. ");
        Thread.Sleep(2000); Typist.Key(); Thread.Sleep(2000); e.Process("Three."); check("still waiting if you keep typing", "One. ");
        Thread.Sleep(500); check("not before 3 seconds", "One. "); if (!e.Holding) ok = false;
        Thread.Sleep(1000); check("then types it all, in order", "One. Two. Three. "); if (e.Holding) ok = false;
        o.Sb.Length = 0; Typist.Key(); e.Process("Wrong."); e.Process("Siri, scratch that."); e.Process("Right."); e.Process("Siri, enter."); check("commands wait too", "");
        if (e.Active) { ok = false; Say("FAIL enter should stop dictation at once"); }
        Thread.Sleep(3400); check("scratch that and enter while waiting", "Right. <enter>");
        o.Sb.Length = 0; e.SetActive(true, false); e.Process("Hello."); Typist.Key(); Thread.Sleep(3200); e.Process("Siri, scratch that."); check("never backspaces over your own typing", "Hello. ");
        o.Sb.Length = 0; Typist.Key(); e.Process("Words."); e.Muted = true; Thread.Sleep(3400); check("microphone off drops waiting text", "");
        e.Muted = false; e.StartMouse(); Typist.Key(); e.Process("Click."); check("mouse mode is not held up", "<click>");
        Say(ok ? "PASS" : "FAILED"); return Done(ok ? 0 : 1);
    }

    // Plays and pauses the video in one test window, found by its title, without bringing it to the front.
    public static int Video(string marker)
    {
        Apps.Win w = null; bool ok = true; Apps.SeeHidden = true;
        for (int i = 0; i < 40 && w == null; i++) { foreach (Apps.Win o in Apps.Open()) if (Tabs.IsBrowser(o) && o.Title.Contains(marker)) w = o; if (w == null) Thread.Sleep(250); }
        if (w == null) { Say("FAIL no test window"); return Done(1); }
        Tabs.Only = w.Handle; Thread.Sleep(1500);
        string[] steps = { "play", "play", "pause", "pause", "play", "pause" }, want = { "playing", "playing", "paused", "paused", "playing", "paused" };
        for (int i = 0; i < steps.Length; i++)
        {
            string note; Stopwatch sw = Stopwatch.StartNew(); bool did = Media.In(w, steps[i], out note); long ms = sw.ElapsedMilliseconds; Thread.Sleep(700);
            string now = ""; foreach (Apps.Win o in Apps.Open()) if (o.Handle == w.Handle) now = o.Title;
            bool good = did && now.Contains(want[i]); ok &= good; Say((good ? "ok   " : "FAIL ") + steps[i] + " -> " + now + " (" + ms + "ms) " + note);
        }
        Say(ok ? "PASS" : "FAILED"); return Done(ok ? 0 : 1);
    }

    public static int Boxes(string[] args) // which of these controls, given as window handles, would "delete" be allowed in? Only looks.
    {
        for (int i = 1; i < args.Length; i++)
        {
            IntPtr h = new IntPtr(long.Parse(args[i])); AutomationElement e = AutomationElement.FromHandle(h);
            Say(Apps.Class(h) + "=" + (Apps.Editable(e, "Test") ? "yes" : "no") + " " + e.Current.ControlType.ProgrammaticName);
        }
        return Done(0);
    }
    static short[] Wav(string f)
    {
        byte[] d = File.ReadAllBytes(f); int at = 12; while (Encoding.ASCII.GetString(d, at, 4) != "data") at += 8 + BitConverter.ToInt32(d, at + 4);
        short[] p = new short[Math.Min(BitConverter.ToInt32(d, at + 4), d.Length - at - 8) / 2]; Buffer.BlockCopy(d, at + 8, p, 0, p.Length * 2); return p;
    }
    public static int Crash(string wav) // stops the speech engine and checks that it comes back
    {
        try
        {
            using (Whisper w = new Whisper())
            {
                w.WaitReady(); short[] p = Wav(wav); string a = w.Transcribe(p, false, false); w.Crash(); Stopwatch s = Stopwatch.StartNew(); string b = w.Transcribe(p, false, false);
                bool ok = a.Length > 0 && a == b; Say((ok ? "PASS" : "FAILED") + " heard the same after a crash, back in " + s.ElapsedMilliseconds + "ms"); return Done(ok ? 0 : 1);
            }
        }
        catch (Exception e) { Say("FAILED " + e); return Done(1); }
    }

    class Quiet : Form { protected override bool ShowWithoutActivation { get { return true; } } }
    // Looks for things in its own window, some of them only painted, so they have to be read. Moves nothing.
    // With a marker, looks in the browser window with that title instead.
    public static int Finding(string marker)
    {
        bool ok = true; Pointer.RealPixels();
        Action<string, IntPtr, string, bool, string> check = delegate(string label, IntPtr h, string what, bool read, string want)
        {
            Stopwatch sw = Stopwatch.StartNew(); Pointer.Target t = read ? OnScreen.Read(h, what) : OnScreen.Named(h, what, 70); long ms = sw.ElapsedMilliseconds;
            Apps.RECT r; Apps.GetWindowRect(h, out r); string got = t == null ? "nothing" : t.Name + " @" + (t.Center.X - r.L) + "," + (t.Center.Y - r.T);
            bool good = want == null ? t == null : t != null && got.StartsWith(want); ok &= good; Say((good ? "ok   " : "FAIL ") + label + " " + what + " -> " + got + " (" + ms + "ms)");
        };
        if (marker != null)
        {
            Apps.Win w = null; for (int i = 0; i < 40 && w == null; i++) { foreach (Apps.Win o in Apps.Open()) if (Tabs.IsBrowser(o) && o.Title.Contains(marker)) w = o; if (w == null) Thread.Sleep(250); }
            if (w == null) { Say("FAIL no test window"); return Done(1); }
            Thread.Sleep(1000);
            foreach (string s in new string[] { "home=Home @", "the home button=Home @", "explore=Explore", "notifications=Notifications", "message=Messages", "bookmarks=Bookmarks", "sign in=Sign in", "search=Search", "trending topics=Trending topics", "purple dinosaur=" })
            { string[] p = s.Split((char)61); check("web ", w.Handle, p[0], false, p[1].Length == 0 ? null : p[1]); }
            string cls = Apps.Class(w.Handle); AutomationElement page = AutomationElement.FromHandle(w.Handle);
            foreach (string s in new string[] { "Message box=yes", "Tweet box=yes", "Plain box=yes", "Locked box=no", "Explore=no", "Sign in=no", "My files=no", "=no" })
            {
                string[] p = s.Split((char)61); AutomationElement e = page.FindFirst(TreeScope.Descendants, p[0].Length == 0 ? new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document) : new PropertyCondition(AutomationElement.NameProperty, p[0]));
                string got = e == null ? "missing" : Apps.Editable(e, cls) ? "yes" : "no"; ok &= got == p[1];
                Say((got == p[1] ? "ok   " : "FAIL ") + "delete allowed in " + (p[0].Length == 0 ? "the page itself" : p[0]) + ": " + got + (e == null ? "" : " (" + e.Current.ControlType.ProgrammaticName + ")"));
            }
            Say(ok ? "PASS" : "FAILED"); return Done(ok ? 0 : 1);
        }
        Form f = new Quiet(); f.Text = "Dictate find test"; f.TopMost = true; f.StartPosition = FormStartPosition.Manual; f.Location = new Point(40, 40); f.ClientSize = new Size(520, 260); f.BackColor = Color.FromArgb(21, 32, 43);
        Button a = new Button(); a.Text = "Start Game"; a.BackColor = Color.White; a.SetBounds(30, 200, 110, 32); Button b = new Button(); b.Text = "Options"; b.BackColor = Color.White; b.SetBounds(180, 200, 110, 32); f.Controls.Add(a); f.Controls.Add(b);
        f.Paint += delegate(object o, PaintEventArgs e)
        {
            using (Font big = new Font("Segoe UI", 14f, FontStyle.Bold)) using (Font small = new Font("Segoe UI", 9f))
            { e.Graphics.DrawString("Home", big, Brushes.White, 30, 20); e.Graphics.DrawString("Explore", big, Brushes.White, 30, 60); e.Graphics.DrawString("Load saved world", small, Brushes.Gainsboro, 300, 30); e.Graphics.DrawString("Inventory", small, Brushes.Gainsboro, 300, 90); }
        };
        f.Shown += delegate
        {
            Form ask = new Quiet(); ask.Text = "Dictate question"; ask.StartPosition = FormStartPosition.Manual; ask.Location = new Point(600, 40); ask.ClientSize = new Size(220, 90);
            Button yes = new Button(); yes.Text = "Confirm"; yes.SetBounds(50, 30, 100, 32); ask.Controls.Add(yes); ask.Show(f); IntPtr dialog = ask.Handle;
            IntPtr h = f.Handle; Thread t = new Thread(delegate()
            {
                try
                {
                    Pointer.RealPixels(); Thread.Sleep(500);
                    List<IntPtr> order = OnScreen.Places(dialog); bool first = order.Count == 2 && order[0] == dialog && order[1] == h; ok &= first; Say((first ? "ok   " : "FAIL ") + "looks in a pop-up before the window behind it");
                    check("dialog", dialog, "confirm", false, "Confirm");
                    check("name", h, "start game", false, "Start Game"); check("name", h, "options", false, "Options"); check("name", h, "banana", false, null);
                    check("read", h, "home", true, "Home"); check("read", h, "explore", true, "Explore"); check("read", h, "inventory", true, "Inventory"); check("read", h, "load saved world", true, "Load saved world"); check("read", h, "banana", true, null);
                }
                catch (Exception e) { ok = false; Say(e.ToString()); }
                f.BeginInvoke((Action)f.Close);
            }); t.IsBackground = true; t.Start();
        };
        Application.Run(f); Say(ok ? "PASS" : "FAILED"); return Done(ok ? 0 : 1);
    }

    public static int Mic() // two seconds of levels; nothing is kept
    {
        int n = 0; double peak = 0, sum = 0;
        using (Mic m = new Mic(delegate(short[] f) { double s = 0; foreach (short x in f) s += (double)x * x; s = Math.Sqrt(s / f.Length); n++; sum += s; peak = Math.Max(peak, s); }))
        { Thread.Sleep(2000); Say("frames=" + n + " (expect about 66) average level=" + (n > 0 ? sum / n : 0).ToString("F0") + " peak level=" + peak.ToString("F0") + " error=" + (m.Error ?? "none")); }
        return Done(n > 50 ? 0 : 1);
    }

    public static int ShowOverlay() // shows the indicator for five seconds
    {
        Overlay o = new Overlay(); o.Set("Listening");
        System.Windows.Forms.Timer t = new System.Windows.Forms.Timer(); t.Interval = 5000; t.Tick += delegate { Application.ExitThread(); }; t.Start();
        Application.Run(); return 0;
    }

    public static int Typing() // types into its own window, and only if that window really has focus
    {
        string got = null;
        Form f = new Form(); f.Text = "Dictate typing test"; f.TopMost = true; f.Size = new Size(420, 160); f.StartPosition = FormStartPosition.CenterScreen;
        TextBox t = new TextBox(); t.Multiline = true; t.Dock = DockStyle.Fill; f.Controls.Add(t);
        RichTextBox full = new RichTextBox(); full.Dock = DockStyle.Bottom; full.Height = 50; full.Text = "line one\nline two"; f.Controls.Add(full);
        HotkeyWindow watch = new HotkeyWindow(); bool watching = watch.Watch(); int before = Typist.Count; string cleared = null;
        f.Shown += delegate
        {
            f.Activate(); t.Focus(); Application.DoEvents();
            if (Native.GetForegroundWindow() != f.Handle) { got = null; f.Close(); return; }
            Keyboard k = new Keyboard(); k.Type("Hello, it's a caf\u00e9. "); k.Keys("shift+enter"); k.Type("wrong "); k.Backspace(6); k.Type("Second line."); k.Keys("ctrl+home"); k.Type("Top. "); k.Keys("ctrl+end shift+home delete"); k.Type("End.");
            System.Windows.Forms.Timer tm = new System.Windows.Forms.Timer(); tm.Interval = 400; tm.Tick += delegate
            {
                tm.Stop();
                if (got == null && Native.GetForegroundWindow() == f.Handle) { got = t.Text; full.Focus(); Application.DoEvents(); k.Keys("ctrl+a delete"); tm.Start(); }
                else { cleared = full.Text; f.Close(); }
            }; tm.Start();
        };
        Application.Run(f);
        bool ok = got == "Top. Hello, it's a caf\u00e9. \r\nEnd.";
        if (got != null)
        {
            bool gone = cleared == "", own = watching && watch.Seen > 0 && Typist.Count == before; ok &= gone && own;
            Say((gone ? "ok   " : "FAIL ") + "delete all empties a text box"); Say((own ? "ok   " : "FAIL ") + "its own typing does not count as yours (saw " + watch.Seen + " keys, counted " + (Typist.Count - before) + ")");
        }
        Say(got == null ? "SKIPPED: test window could not get focus" : (ok ? "PASS" : "FAIL") + " [" + got.Replace("\r\n", "<LINE>") + "]");
        return Done(ok ? 0 : 1);
    }
}

// ---------------------------------------------------------------- Windows API
static class Native
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct WAVEFORMATEX { public ushort wFormatTag, nChannels; public uint nSamplesPerSec, nAvgBytesPerSec; public ushort nBlockAlign, wBitsPerSample, cbSize; }
    [StructLayout(LayoutKind.Sequential)] public struct WAVEHDR { public IntPtr lpData; public int dwBufferLength, dwBytesRecorded; public IntPtr dwUser; public int dwFlags, dwLoops; public IntPtr lpNext, reserved; }
    [DllImport("winmm.dll")] public static extern int waveInOpen(out IntPtr h, int dev, ref WAVEFORMATEX f, IntPtr cb, IntPtr inst, int flags);
    [DllImport("winmm.dll")] public static extern int waveInPrepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] public static extern int waveInUnprepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] public static extern int waveInAddBuffer(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] public static extern int waveInStart(IntPtr h);
    [DllImport("winmm.dll")] public static extern int waveInReset(IntPtr h);
    [DllImport("winmm.dll")] public static extern int waveInClose(IntPtr h);

    [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; public int pad1, pad2; }
    [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public KEYBDINPUT ki; }
    [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] i, int size);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();

    [StructLayout(LayoutKind.Sequential)] public struct BASIC { public long a, b; public uint LimitFlags; public UIntPtr min, max; public uint procs; public UIntPtr affinity; public uint prio, sched; }
    [StructLayout(LayoutKind.Sequential)] public struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION { public BASIC Basic; public ulong r1, r2, r3, r4, r5, r6; public UIntPtr m1, m2, m3, m4; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr CreateJobObject(IntPtr a, string name);
    [DllImport("kernel32.dll")] public static extern bool SetInformationJobObject(IntPtr job, int cls, ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, int len);
    [DllImport("kernel32.dll")] public static extern bool AssignProcessToJobObject(IntPtr job, IntPtr proc);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
}
