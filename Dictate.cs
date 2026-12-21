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
        if (args.Length > 0 && args[0] == "--mic") return Tests.Mic();
        if (args.Length > 0 && args[0] == "--type") return Tests.Typing();
        if (args.Length > 0 && args[0] == "--overlay") return Tests.ShowOverlay();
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
    Process proc; int port; IntPtr job;

    public Whisper()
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
        // Tie the server to this app, so it can never be left running on its own.
        job = Native.CreateJobObject(IntPtr.Zero, null);
        Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION info = new Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
        info.Basic.LimitFlags = 0x2000; // kill on close
        Native.SetInformationJobObject(job, 9, ref info, Marshal.SizeOf(info));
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
    const string MouseHint = "Up. Down. Left. Right. Up a little. Closer. Click. Top left. Bottom middle. Scroll down. Stop.";

    public string Transcribe(short[] pcm, bool mouse)
    {
        // Whisper is unreliable on clips under about a second, so pad with silence.
        int n = Math.Max(pcm.Length + 4800, 20000);
        MemoryStream ms = new MemoryStream();
        BinaryWriter w = new BinaryWriter(ms);
        const string b = "----dictate7d9f";
        w.Write(Encoding.ASCII.GetBytes("--" + b + "\r\nContent-Disposition: form-data; name=\"response_format\"\r\n\r\ntext\r\n--" + b +
            "\r\nContent-Disposition: form-data; name=\"temperature\"\r\n\r\n0.0\r\n--" + b +
            (mouse ? "\r\nContent-Disposition: form-data; name=\"prompt\"\r\n\r\n" + MouseHint + "\r\n--" + b : "") +
            "\r\nContent-Disposition: form-data; name=\"file\"; filename=\"a.wav\"\r\nContent-Type: audio/wav\r\n\r\n"));
        w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + n * 2); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(16000); w.Write(32000); w.Write((short)2); w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data")); w.Write(n * 2);
        byte[] raw = new byte[n * 2]; Buffer.BlockCopy(pcm, 0, raw, 0, pcm.Length * 2); w.Write(raw);
        w.Write(Encoding.ASCII.GetBytes("\r\n--" + b + "--\r\n")); w.Flush();

        HttpWebRequest r = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + "/inference");
        r.Method = "POST"; r.Proxy = null; r.Timeout = 60000; r.ContentType = "multipart/form-data; boundary=" + b;
        r.ServicePoint.Expect100Continue = false; r.ContentLength = ms.Length;
        using (Stream s = r.GetRequestStream()) ms.WriteTo(s);
        using (WebResponse resp = r.GetResponse())
        using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            return Commands.Clean(sr.ReadToEnd());
    }

    public void Dispose()
    {
        try { if (!proc.HasExited) proc.Kill(); } catch { }
        if (job != IntPtr.Zero) { Native.CloseHandle(job); job = IntPtr.Zero; }
    }
}

interface IOutput { void Type(string s); void Keys(string chords); void Backspace(int n); string Mouse(MouseOp op); void Missed(string s); }

// ---------------------------------------------------------------- the engine: audio in, typed text out
class Engine
{
    class Segment { public List<short> Pcm = new List<short>(); public bool HeadSent, Rejected, Called, Opened; public long Start; }
    class Job { public Segment Seg; public short[] Pcm; public bool Head; }

    public const int Frame = 480;                 // 30 ms at 16 kHz
    const int WakeHead = 16000 * 5 / 2;           // check the first 2.5 s of long speech for the wake word
    const int MaxSegment = 16000 * 28;            // Whisper's window is 30 s
    const int IdleTimeout = 16000 * 20;           // stop dictating after 20 s of silence
    const int MouseTimeout = 16000 * 45;          // mouse mode waits longer

    readonly Whisper stt; readonly IOutput output;
    readonly object gate = new object();
    readonly Queue<Job> jobs = new Queue<Job>();
    bool busy, active, muted, mouse;               // active: typing speech. mouse: moving the cursor. Never both.
    MouseOp lastMove; string note;
    int lastTyped;
    const int CallWindow = 16000 * 6;             // after "Siri" on its own, wait 6 s for the command
    long clock, calledUntil = -1;                 // counted in samples; -1 means not waiting

    // Voice detection state, used only by the thread that calls Feed.
    double noise = 60; int loud, quiet; long quietTotal;
    readonly Queue<short[]> preroll = new Queue<short[]>();
    Segment seg; volatile bool dropCurrent;

    public event Action Changed, HelpWanted;
    public bool Called { get { return Interlocked.Read(ref calledUntil) >= 0; } }
    public Engine(Whisper w, IOutput o)
    {
        stt = w; output = o;
        Thread t = new Thread(Work); t.IsBackground = true; t.Start();
    }

    public bool Active { get { lock (gate) return active; } }
    public bool Mouse { get { lock (gate) return mouse; } }
    public string Note { get { lock (gate) return note; } }
    public bool Busy { get { lock (gate) return busy || jobs.Count > 0; } }
    public bool Muted { get { lock (gate) return muted; } set { lock (gate) { muted = value; if (value) active = mouse = false; } dropCurrent = true; Raise(); } }
    void Raise() { Action c = Changed; if (c != null) c(); }

    public void SetActive(bool on, bool manual)
    {
        bool wasMouse;
        lock (gate) { wasMouse = mouse; if (active == on && !mouse) return; active = on; mouse = false; note = null; if (on) muted = false; }
        if (wasMouse) output.Mouse(new MouseOp("drop", 0, 0)); // never leave the button held down
        Interlocked.Exchange(ref quietTotal, 0);
        lastTyped = 0;
        if (manual) dropCurrent = true;
        Raise();
    }

    public void StartMouse()
    {
        lock (gate) { active = false; mouse = true; note = null; lastMove = null; }
        Interlocked.Exchange(ref quietTotal, 0); lastTyped = 0;
        output.Mouse(new MouseOp("warm", 0, 0)); // some apps only list their buttons once they have been asked
        Raise();
    }

    public void Feed(short[] f)
    {
        if (dropCurrent) { seg = null; loud = 0; preroll.Clear(); dropCurrent = false; }
        bool isActive, isMouse; lock (gate) { if (muted) return; isMouse = mouse; isActive = active || mouse; }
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
            else if (isActive && !Busy && Interlocked.Add(ref quietTotal, f.Length) > (isMouse ? MouseTimeout : IdleTimeout)) SetActive(false, false);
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
                while (jobs.Count == 0) Monitor.Wait(gate);
                j = jobs.Dequeue(); busy = true; on = active || mouse;
                if (muted) { busy = false; continue; }
            }
            if (on) Raise();
            try { Handle(j, on); }
            catch (Exception e) { Log.Write(e.GetType().Name + ": " + e.Message); }
            lock (gate) busy = false;
            Raise();
        }
    }

    void Handle(Job j, bool on)
    {
        if (!on && j.Seg.Rejected) return;
        if (j.Head && on) return;                 // the full segment will be typed when it ends
        string text = stt.Transcribe(j.Pcm, Mouse);
        lock (gate) if (muted || (on && !active && !mouse)) return;
        if (text.Length == 0) return;
        long until = Interlocked.Read(ref calledUntil);
        if (until >= 0) { j.Seg.Called = j.Seg.Start <= until; Interlocked.Exchange(ref calledUntil, -1); }
        if (j.Seg.Called && !Commands.StartsWithName(text)) text = "Siri, " + text;
        if (!j.Head)
        {
            // The early look already acted on this "Siri, type", so only the words after it are left to type.
            Hit open = j.Seg.Opened ? Commands.Find(text, true, false) : null;
            if (open != null && open.Rule.Action == Do.Start) text = Capital(open.Rest);
            Process(text); return;
        }
        // Early look at a long utterance: ignore it, start now, or wait for the rest.
        if (!Commands.StartsWithName(text)) { lock (gate) j.Seg.Rejected = true; return; }
        Hit h = Commands.Find(text, true, false);
        if (h != null && h.Rule.Action == Do.Start) { j.Seg.Opened = true; SetActive(true, false); }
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
                if (cmd != null) ops = cmd.Before.Length > 0 ? MouseWords.Parse(cmd.Before) : null;
                if (ops != null) foreach (MouseOp op in ops) if (!RunMouse(op)) return;
                if (ops == null && (cmd == null || cmd.Before.Length > 0)) Missed(cmd == null ? text : cmd.Before);
                if (cmd == null) return;
                Run(cmd.Rule); text = cmd.Rest;
                if (!Mouse && !Active) return;
                if (Active) text = Capital(text);
                continue;
            }
            Hit h = Commands.Find(text, !on, on);
            if (h == null) { if (on) TypeText(text); return; }
            if (on) TypeText(h.Before);
            Run(h.Rule);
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
        s += " "; output.Type(s); lastTyped = s.Length;
    }

    void Run(Rule r)
    {
        switch (r.Action)
        {
            case Do.Start: SetActive(true, false); return;
            case Do.Stop: SetActive(false, false); return;
            case Do.Enter: output.Keys("enter"); if (Active) SetActive(false, false); break;
            case Do.Scratch: output.Backspace(lastTyped); break;
            case Do.Help: Action w = HelpWanted; if (w != null) w(); return;
            case Do.Keys: output.Keys(r.Keys); break;
            case Do.Mouse: StartMouse(); return;
            case Do.Point: output.Mouse(MouseWords.Parse(r.Keys)[0]); break;
        }
        lastTyped = 0;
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
            case "plus": return 0xBB; case "minus": return 0xBD; case "f5": return 0x74;
            case "mute": return 0xAD; case "volumedown": return 0xAE; case "volumeup": return 0xAF;
            case "nexttrack": return 0xB0; case "prevtrack": return 0xB1; case "playpause": return 0xB3;
        }
        if (k.Length == 1 && k[0] >= (char)97 && k[0] <= (char)122) return (ushort)char.ToUpperInvariant(k[0]);
        throw new ArgumentException("Unknown key: " + k);
    }
    static Native.INPUT Press(ushort vk, bool up)
    {   // arrows, Home, Delete, Windows and media keys need the "extended" flag
        bool ext = (vk >= 0x21 && vk <= 0x28) || vk == 0x2E || vk == 0x5B || vk >= 0xAD && vk <= 0xB3;
        return Key(vk, 0, (ext ? 1u : 0u) | (up ? 2u : 0u));
    }
    public string Mouse(MouseOp op) { return Pointer.Do(op); }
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
    public HotkeyWindow() { CreateHandle(new CreateParams()); Ok = Native.RegisterHotKey(Handle, 1, 0x4003, (uint)Keys.D); } // Ctrl+Alt+D
    protected override void WndProc(ref Message m) { if (m.Msg == 0x312 && Pressed != null) Pressed(); base.WndProc(ref m); }
}

class TrayApp : ApplicationContext
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    readonly NotifyIcon tray = new NotifyIcon(); readonly Overlay overlay = new Overlay();
    readonly Icon idleIcon = Dot(Color.MediumSeaGreen), liveIcon = Dot(Color.Crimson), offIcon = Dot(Color.Gray);
    readonly HotkeyWindow hotkey; readonly Whisper stt; readonly Engine engine; readonly Mic mic;
    readonly MenuItem toggle, mute, startup;

    public TrayApp()
    {
        IntPtr force = overlay.Handle; // created on this thread so BeginInvoke works
        stt = new Whisper(); stt.WaitReady();
        engine = new Engine(stt, new Keyboard());
        toggle = new MenuItem("", delegate { engine.SetActive(!engine.Active, true); });
        mute = new MenuItem("Microphone off", delegate { engine.Muted = !engine.Muted; });
        startup = new MenuItem("Start with Windows", delegate { SetStartup(!startup.Checked); });
        tray.ContextMenu = new ContextMenu(new MenuItem[] { toggle, mute, new MenuItem("What can I say?", delegate { ShowHelp(); }), new MenuItem("Missed mouse commands", delegate { ShowMissed(); }), new MenuItem("-"), startup, new MenuItem("Quit", delegate { ExitThread(); }) });
        tray.ContextMenu.Popup += delegate { startup.Checked = GetStartup(); };
        tray.DoubleClick += delegate { engine.SetActive(!engine.Active, true); };
        engine.Changed += delegate { try { overlay.BeginInvoke((Action)Refresh); } catch (InvalidOperationException) { } };
        engine.HelpWanted += delegate { try { overlay.BeginInvoke((Action)ShowHelp); } catch (InvalidOperationException) { } };
        hotkey = new HotkeyWindow(); hotkey.Pressed = delegate { engine.SetActive(!engine.Active, true); };
        mic = new Mic(engine.Feed);
        Refresh(); tray.Visible = true;
        tray.ShowBalloonTip(5000, "Dictate is ready", mic.Error ?? "Click where you want text, say \"Siri, type\", then talk. Say \"Siri, stop\" to finish, or \"Siri, help\" for every command.", mic.Error == null ? ToolTipIcon.Info : ToolTipIcon.Warning);
    }

    void Refresh()
    {
        bool on = engine.Active, off = engine.Muted;
        tray.Icon = off ? offIcon : on || engine.Mouse ? liveIcon : idleIcon;
        tray.Text = off ? "Dictate: microphone off" : engine.Mouse ? "Dictate: moving the mouse" : on ? "Dictate: typing what you say" : "Dictate: say \"Siri, type\"";
        toggle.Text = (on ? "Stop dictating" : "Start dictating") + (hotkey != null && hotkey.Ok ? "\tCtrl+Alt+D" : "");
        mute.Checked = off;
        if (engine.Called) overlay.Set("Yes?"); else if (engine.Mouse) overlay.Set(engine.Note ?? "Mouse"); else if (on) overlay.Set(engine.Busy ? "Writing..." : "Listening"); else overlay.Hide();
    }
    static void ShowMissed()
    {
        if (File.Exists(Keyboard.MissedFile)) Process.Start("notepad.exe", "\"" + Keyboard.MissedFile + "\"");
        else MessageBox.Show("Nothing missed yet. Anything you say in mouse mode that is not a command will be listed here.", "Dictate");
    }
    Form help;
    void ShowHelp()
    {
        if (help != null && !help.IsDisposed) { help.Activate(); return; }
        help = new Form(); help.Text = "Dictate commands"; help.Size = new Size(620, 640); help.StartPosition = FormStartPosition.CenterScreen; help.Icon = idleIcon;
        TextBox t = new TextBox(); t.Multiline = true; t.ReadOnly = true; t.ScrollBars = ScrollBars.Vertical; t.Dock = DockStyle.Fill; t.Font = new Font("Segoe UI", 10f);
        t.BackColor = SystemColors.Window; t.Text = Commands.HelpText(); t.Select(0, 0); help.Controls.Add(t); help.Show();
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
    protected override void ExitThreadCore() { tray.Visible = false; mic.Dispose(); stt.Dispose(); base.ExitThreadCore(); }
}

// ---------------------------------------------------------------- self tests (Dictate.exe --test a.wav ..., --mic, --type)
class Recorder : IOutput
{
    public StringBuilder Sb = new StringBuilder();
    public void Type(string s) { Sb.Append(s); }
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
            using (Whisper w = new Whisper())
            {
                w.WaitReady();
                for (int a = 1; a < args.Length; a++)
                {
                    byte[] d = File.ReadAllBytes(args[a]); int at = 12;
                    while (Encoding.ASCII.GetString(d, at, 4) != "data") at += 8 + BitConverter.ToInt32(d, at + 4);
                    int len = Math.Min(BitConverter.ToInt32(d, at + 4), d.Length - at - 8) / 2; at += 8;
                    Recorder r = new Recorder(); Engine e = new Engine(w, r);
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
                    Say(Path.GetFileName(args[a]) + " | mouse=" + e.Mouse + " active=" + before + " | after 21s silence=" + e.Active + " | slowest=" + worst + "ms | typed: [" + r.Sb + "]");
                }
            }
            return Done(0);
        }
        catch (Exception e) { Say(e.ToString()); return Done(1); }
    }

    // Checks every phrase in the command table, then each line of a file: "on|text|expected result".
    public static int Text(string file)
    {
        int bad = 0, n = 0;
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
            string got = o.Sb + (e.Called ? "{waiting}" : "") + (e.Mouse ? "{mouse}" : e.Active ? "{on}" : "{off}");
            if (got != a[2]) { bad++; Say("FAIL [" + a[1] + "] expected " + a[2] + " got " + got); }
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
        f.Shown += delegate
        {
            f.Activate(); t.Focus(); Application.DoEvents();
            if (Native.GetForegroundWindow() != f.Handle) { got = null; f.Close(); return; }
            Keyboard k = new Keyboard(); k.Type("Hello, it's a caf\u00e9. "); k.Keys("shift+enter"); k.Type("wrong "); k.Backspace(6); k.Type("Second line."); k.Keys("ctrl+home"); k.Type("Top. "); k.Keys("ctrl+end shift+home delete"); k.Type("End.");
            System.Windows.Forms.Timer tm = new System.Windows.Forms.Timer(); tm.Interval = 400; tm.Tick += delegate { tm.Stop(); got = t.Text; f.Close(); }; tm.Start();
        };
        Application.Run(f);
        bool ok = got == "Top. Hello, it's a caf\u00e9. \r\nEnd.";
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
