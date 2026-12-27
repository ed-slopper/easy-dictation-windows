// Every spoken command. Each one only counts straight after "Siri"; anything else is typed as text.
// To add one: new Rule("what it does", "phrase|another phrase", "ctrl+k"). Several key presses are separated by spaces.
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

enum Do { Keys, Start, Stop, Enter, Scratch, Help, Mouse, Point, App, AppList, Note, Train, Teach }

class Rule
{
    public readonly Do Action; public readonly string Help, Keys; public readonly string[] Phrases;
    readonly Regex match;
    public Rule(string help, string phrases, string keys) : this(help, phrases, Do.Keys, keys) { }
    public Rule(string help, string phrases, Do action) : this(help, phrases, action, null) { }
    public Rule(string help, string phrases, Do action, string keys)
    {
        Help = help; Action = action; Keys = keys; Phrases = phrases.Split('|');
        List<string> alts = new List<string>();
        foreach (string p in Phrases) alts.Add(Regex.Escape(p).Replace("\\ ", @"\W+"));
        string any = "(?:" + string.Join("|", alts.ToArray()) + ")";
        // "Siri shut it shut up" is one command. The end, or punctuation, must follow, so "Siri stop signs are red" is text.
        string repeat = action == Do.Stop ? @"(?:\W+" + any + ")*" : "";
        match = new Regex("^" + any + repeat + @"(?:\W+please|\W+now)?" + End, RegexOptions.IgnoreCase);
    }
    public const string End = @"(?=\W*$|[,.;:!?]|\W+siri\b)"; // "Siri pause Siri play" is two commands
    public int Match(string s) { Match m = match.Match(s); return m.Success ? m.Length : 0; }
}

class Hit { public Rule Rule; public string Before, Rest, Arg; }

// A command with a program name in it, such as "open Claude".
class NamedRule
{
    public readonly Rule Rule; public readonly Regex Match;
    public NamedRule(string help, string examples, string verb, string pattern)
    {
        Rule = new Rule(help, examples, Do.App, verb);
        Match = new Regex("^(?:" + pattern + ")" + global::Rule.End, RegexOptions.IgnoreCase);
    }
}

static class Commands
{
    static readonly Rule StartRule = new Rule("Start typing what you say", "type|start typing|typing|type this|start|start listening|begin|begin typing|listen|listen up|write this|write this down|wake up", Do.Start);

    static readonly Rule MouseRule = new Rule("Mouse mode: up, down, left a little, right a lot, closer, click, scroll down, stop", "mouse|mouse mode|move mouse|move the mouse|control the mouse|use the mouse|use mouse|cursor|move cursor|move the cursor|maus|mouth|mouths|mouses", Do.Mouse);

    static readonly Rule NoteRule = new Rule("Take a note, saved in the dic-notes folder, until you say stop", "note|take a note|make a note|notes|new note|make a new note|take a new note|start a note|start a new note|write a note|take notes|make notes|note to self|noted|not", Do.Note);

    static readonly Rule TrainRule = new Rule("Watch what you click, to learn a new command from later. Say what it is, click, then say stop", "train|training|trained|trains|start training|train this|train that|train on this|learn this|watch this|watch me|watch what i do", Do.Train);
    static readonly Rule TeachRule = new Rule("Teach it how you say \"Siri\", or another word you'd like to use instead", "train my word|train my trigger word|train the trigger word|train trigger word|train the trigger|train trigger|train my wake word|train the wake word|train wake word|train the word|train the word siri|train the s word|train s word|train siri|train series|train serious|train seriously|train syria|train your name|train my voice|train on my voice|learn my voice|learn my word|learn the word siri|learn siri|trigger word|new trigger word|change the trigger word|change trigger word", Do.Teach);
    public static bool Opens(Rule r) { return r.Action == Do.Start || r.Action == Do.Note || r.Action == Do.Train; } // what follows is words, not commands

    public static readonly Rule[] All = {
        StartRule,
        NoteRule,
        TrainRule,
        TeachRule,
        new Rule("Forget the trigger words you taught it", "forget my trigger word|forget my trigger words|forget the trigger words|forget trigger words|reset trigger word|reset trigger words|reset the trigger word|reset my trigger word", Do.App, "untrain"),
        new Rule("Stop dictating", "stop|stop dictating|stop dictation|stop dictate|stop listening|stop typing|stop writing|stop it|stop that|stop recording|stop talking|please stop|" +
            "end|end dictation|end dictating|end dictate|end it|end listening|finish|finished|finish dictation|done|i'm done|im done|i am done|all done|we're done|we are done|" +
            "that's all|thats all|that is all|that's it|thats it|that is it|that's enough|that is enough|enough|quit|quit it|quit dictation|quit dictating|quit listening|exit|exit dictation|" +
            "cancel|cancel dictation|pause dictation|close dictation|shut up|shut it|shut it up|shut the hell up|shut your mouth|shut down|shush|hush|quiet|be quiet|silence|zip it|" +
            "knock it off|cut it out|give it a rest|go away|go to sleep|sleep|turn off|turn it off|off|never mind|nevermind|goodbye|good bye|bye|bye bye|thank you|thanks|" +
            // How the speech engine tends to mishear "end dictation" and "shut it"
            "and dictation|n dictation|en dictation|in dictation|an dictation|ending dictation|endictation|indictation|entictation|antictation|intictation|anti dictation|and dictating|shut in|shutup", Do.Stop),
        new Rule("Press Enter, then stop dictating", "enter|press enter|hit enter|inter|send|send it|send that|send this|send message|send the message|submit", Do.Enter),
        new Rule("New line (doesn't send in chat apps)", "new line|newline|next line|line break", "shift+enter"),
        new Rule("New paragraph", "new paragraph|next paragraph|paragraph", "shift+enter shift+enter"),
        new Rule("Delete the last thing it typed", "scratch that|scratched that|scratch this|scratch|delete that|erase that|remove that|undo that|oops", Do.Scratch),

        MouseRule,
        new Rule("Click", "click|click it|click that|click this|click here", Do.Point, "click"),
        new Rule("Double-click", "double click|double tap", Do.Point, "doubleclick"),
        new Rule("Right-click", "right click", Do.Point, "rightclick"),
        new Rule("Mouse to the top left", "top left|top left corner|top left screen", Do.Point, "top left"),
        new Rule("Mouse to the top middle", "top middle|top center|top middle screen", Do.Point, "top middle"),
        new Rule("Mouse to the top right", "top right|top right corner|top right screen", Do.Point, "top right"),
        new Rule("Mouse to the bottom left", "bottom left|bottom left corner|bottom left screen", Do.Point, "bottom left"),
        new Rule("Mouse to the bottom middle", "bottom middle|bottom center|bottom middle screen", Do.Point, "bottom middle"),
        new Rule("Mouse to the bottom right", "bottom right|bottom right corner|bottom right screen", Do.Point, "bottom right"),
        new Rule("Mouse to the middle of the screen", "middle of the screen|center of the screen|middle screen", Do.Point, "middle of the screen"),
        new Rule("Jump to the nearest button", "closer|closest|nearest|nearest button|snap", Do.Point, "closer"),

        new Rule("Select everything", "select all|select it all|select everything|highlight all|highlight everything", "ctrl+a"),
        // The arrow key afterwards drops the selection, so carrying on talking doesn't replace all the text.
        new Rule("Select everything and copy it", "copy|copy all|copy it all|copy everything|copy it|copy that|copy this", "ctrl+a ctrl+c right"),
        new Rule("Copy only what's highlighted", "copy selection|copy the selection|copy selected|copy highlighted|just copy", "ctrl+c"),
        new Rule("Paste", "paste|paste it|paste that|paste this|paste here", "ctrl+v"),
        new Rule("Paste without formatting", "paste plain|paste plain text|paste as plain text|paste without formatting", "ctrl+shift+v"),
        new Rule("Cut what's highlighted", "cut|cut it|cut that|cut this|cut selection", "ctrl+x"),
        new Rule("Select everything and cut it", "cut all|cut everything", "ctrl+a ctrl+x"),
        new Rule("Delete everything in the text box", "delete|delete this|delete text|delete the text|delete text box|delete the text box|clear|clear this|clear text|clear the text|clear text box|clear the text box|clear all|clear everything|delete all|delete it all|delete all of it|delete all text|delete all the text|delete everything|erase all|erase it all|erase everything|empty the box", Do.App, "clear"),
        new Rule("Undo", "undo|undo it|undo this", "ctrl+z"),
        new Rule("Redo", "redo|redo it|redo that", "ctrl+y"),
        new Rule("Delete the previous word", "delete word|delete the word|delete last word|delete the last word|erase word", "ctrl+backspace"),
        new Rule("Backspace", "backspace|back space", "backspace"),
        new Rule("Press the Delete key", "press delete|hit delete|delete key", "delete"),

        new Rule("Bold", "bold|make it bold", "ctrl+b"),
        new Rule("Italic", "italic|italics|make it italic", "ctrl+i"),
        new Rule("Underline", "underline|underline it", "ctrl+u"),
        new Rule("Save", "save|save it|save that|save this|save file", "ctrl+s"),
        new Rule("Find on this page", "find|find on page|find on this page|search this page|search the page", "ctrl+f"),
        new Rule("Search the web for the next thing you say", "search|search for|search google|search the web|search online|search in brave|search on brave|search in brave browser|search bar|search box|address bar|url bar", Do.App, "search"),
        new Rule("Print", "print|print it|print this", "ctrl+p"),

        new Rule("Tab / next field", "tab|press tab|next field", "tab"),
        new Rule("Previous field", "previous field|back tab|shift tab", "shift+tab"),
        new Rule("Escape", "escape|press escape", "escape"),
        new Rule("Up", "up|go up|arrow up|up arrow|move up", "up"),
        new Rule("Down", "down|go down|arrow down|down arrow|move down", "down"),
        new Rule("Left", "left|go left|arrow left|left arrow|move left", "left"),
        new Rule("Right", "right|go right|arrow right|right arrow|move right", "right"),
        new Rule("Start of the line", "start of line|start of the line|beginning of line|beginning of the line|go home", "home"),
        new Rule("End of the line", "end of line|end of the line|go to end", "end"),
        new Rule("Top of the page", "top|go to top|go to the top|top of page|scroll to top", "ctrl+home"),
        new Rule("Bottom of the page", "bottom|go to bottom|go to the bottom|bottom of page|scroll to bottom", "ctrl+end"),
        new Rule("Page up", "page up|scroll up", "pageup"),
        new Rule("Page down", "page down|scroll down", "pagedown"),

        new Rule("New tab", "new tab|open tab|open new tab|open a new tab", "ctrl+t"),
        new Rule("Close tab", "close tab|close this tab|close the tab", "ctrl+w"),
        new Rule("Reopen closed tab", "reopen tab|reopen closed tab|restore tab", "ctrl+shift+t"),
        new Rule("Next tab", "next tab", "ctrl+tab"),
        new Rule("Previous tab", "previous tab|tab before", "ctrl+shift+tab"),
        new Rule("Refresh", "refresh|reload|refresh page|reload page", "f5"),
        new Rule("Go back", "back|go back", "alt+left"),
        new Rule("Go forward", "forward|go forward", "alt+right"),
        new Rule("Zoom in", "zoom in", "ctrl+plus"),
        new Rule("Zoom out", "zoom out", "ctrl+minus"),

        new Rule("Switch to the last window", "switch window|switch windows|switch app|switch apps|alt tab", "alt+tab"),
        new Rule("Show the desktop", "show desktop|show the desktop|minimize all|minimise all|minimize everything|minimise everything|hide everything", "win+d"),
        new Rule("Minimize this window", "minimize|minimise|minimize this|minimise this|minimize it|minimise it|minimize window|minimise window|minimize this window|hide this|hide it|hide window", Do.App, "minimize"),
        new Rule("Maximize this window", "maximize|maximise|maximize this|maximise this|maximize it|maximise it|maximize window|maximise window|maximize this window|make it bigger|full size|big screen", Do.App, "maximize"),
        new Rule("Put a maximized window back to normal", "restore|restore window|restore it|unmaximize|normal size|make it smaller", Do.App, "restore"),
        new Rule("Close this window", "close window|close this window|close the window|close this|close app|close this app|close program", Do.App, "close"),
        new Rule("This window on the left half", "split left|split screen left|split to the left|snap left|left half|left side|put it on the left|put this on the left", Do.App, "left"),
        new Rule("This window on the right half", "split right|split screen right|split to the right|snap right|right half|right side|put it on the right|put this on the right", Do.App, "right"),
        new Rule("This window on the top half", "split top|split up|snap top|top half", Do.App, "tophalf"),
        new Rule("This window on the bottom half", "split bottom|split down|snap bottom|bottom half", Do.App, "bottomhalf"),
        new Rule("This window and the last one, side by side", "split screen|split|split screens|split the screen|split it|side by side", Do.App, "split"),
        new Rule("Move this window to the next monitor", "next monitor|other monitor|move to other monitor|other screen|next screen", "win+shift+right"),
        new Rule("Full screen on or off", "full screen|go full screen|make it full screen|make this full screen|enter full screen|exit full screen|leave full screen|close full screen|turn on full screen|turn off full screen|toggle full screen|full screen mode|full screen on|full screen off|fullscreen|go fullscreen|make it fullscreen|make this fullscreen|enter fullscreen|exit fullscreen|leave fullscreen|close fullscreen|turn on fullscreen|turn off fullscreen|toggle fullscreen|fullscreen mode|fullscreen on|fullscreen off|f11|f 11|press f11|press f 11|f eleven", "f11"),
        new Rule("List your programs", "list programs|list apps|list my programs|list my apps|show programs|show my programs|what programs do i have|what can you open", Do.AppList),
        new Rule("Take a screenshot", "screenshot|screen shot|take a screenshot|take screenshot", "win+shift+s"),
        new Rule("Play the video you're looking at", "play|play it|play this|play that|play video|play the video|play this video|play music|play the music|press play|hit play|resume|resume video|resume the video|unpause|un pause|unpause it|unpause the video|continue video|continue the video|keep playing|start the video", Do.App, "play"),
        new Rule("Pause the video you're looking at", "pause|pause it|pause this|pause that|pause video|pause the video|pause this video|pause music|pause the music|press pause|hit pause|stop video|stop the video|stop this video|stop music|stop the music|stop playing|paws|pass the video|pass video|paws the video", Do.App, "pause"),
        new Rule("The keyboard's play/pause key", "play pause|media key", "playpause"),
        new Rule("Next song", "next song|next track|skip song|skip this song", "nexttrack"),
        new Rule("Previous song", "previous song|previous track|last song", "prevtrack"),
        new Rule("Volume up", "volume up|turn it up|louder", "volumeup volumeup volumeup"),
        new Rule("Volume down", "volume down|turn it down|quieter", "volumedown volumedown volumedown"),
        new Rule("Mute or unmute sound", "mute|unmute|mute sound", "mute"),

        new Rule("Show this list", "help|what can i say|show commands|list commands|commands", Do.Help)
    };

    const string Sounds = @"(?:s|c|z|sh|ch|j|th|st)[aeiouy]+r+(?:y|i|ie|ies|ey|ee|e?ly|ily)s?|(?:s|c|z)[aeiouy]+r+(?:y|i|ie|e)?(?:us|ous|ously|al|ial|um)|city|sir|siris?|see you|sees?|c";
    static readonly Regex MaybeSounds = new Regex("^(?:" + Sounds + ")\\b", RegexOptions.IgnoreCase);
    const string Name = @"(?:siri|sirie|siree|sirri|syri|syrie|cyri|cyrie|seri|serie|ciri|sirry)";
    // Words Whisper sometimes writes instead of "Siri". Only trusted at the very start of what was said.
    const string Loose = @"(?:" + Name + @"|series|serious|sirius|syria|sari|surrey|sery|siry|cirie|theory|cery|serial|cereal|cyril|syrup|seriously)";
    static readonly Regex Anywhere = new Regex(@"\b(?:(?:hey|ok|okay)\W+)?" + Name + @"\b\W*", RegexOptions.IgnoreCase);
    static Regex AtStart, OnlyName, OnlyLoose, AnyLoose, Weak, Taught; // depend on the words you taught it, see Trigger.cs
    static Commands() { SetNames(new string[0], new string[0], new string[0]); }
    static string Or(IEnumerable<string> words) { string r = ""; foreach (string w in words) r += "|" + Regex.Escape(w).Replace("\\ ", @"\W+"); return r; }
    // usual: counts as much as "Siri". some: like the misheard ones above. weak: only in front of a clear command.
    public static void SetNames(IEnumerable<string> usual, IEnumerable<string> some, IEnumerable<string> weak)
    {
        const string hey = @"^\W*(?:(?:hey|ok|okay)\W+)?"; string all = "(?:" + Loose + Or(usual) + Or(some) + ")";
        AtStart = new Regex(hey + "(?:" + all + @"|see (?:you|ya)(?=\W+(?:open|type|mouse|switch to)\b))\b\W*", RegexOptions.IgnoreCase);
        OnlyName = new Regex(hey + "(?:" + Name + Or(usual) + @")\W*$", RegexOptions.IgnoreCase);
        OnlyLoose = new Regex(hey + all + @"\W*$", RegexOptions.IgnoreCase);
        AnyLoose = new Regex(@"\b(?:(?:hey|ok|okay)\W+)?" + all + @"\b", RegexOptions.IgnoreCase);
        Weak = new Regex(hey + "(?:" + Sounds + Or(weak) + @")\b\W*", RegexOptions.IgnoreCase);
        Taught = new Regex(@"^\W*(?:" + ("|" + "(?!)" + Or(usual) + Or(some) + Or(weak)).Substring(1) + @")\b", RegexOptions.IgnoreCase);
        string first = null; foreach (string w in usual) if (first == null && !MaybeSounds.IsMatch(w)) first = char.ToUpper(w[0]) + w.Substring(1); OwnWord = first;
    }
    public static string OwnWord;                 // a word of your own that is not a kind of "Siri", or null
    public static bool IsRealName(string s) { return Regex.IsMatch(s, @"^\W*(?:(?:hey|ok|okay)\W+)?" + Name + @"\W*$", RegexOptions.IgnoreCase); }
    public static bool IsCommand(string s) { foreach (Rule r in All) if (r.Match(s) >= s.Length && r.Action != Do.Note) return true; return false; }
    // One loosely heard word and nothing else: enough to answer "Yes?", but while typing it may be a word of your own.
    // A sound-alike on its own, such as "Sorry". A clear command has to follow, see Unsure.
    public static bool IsOnlyUnsure(string s) { Match m = Weak.Match(s); return m.Success && m.Length == s.Length && Regex.IsMatch(s, @"\w{4}"); }
    public static bool IsOnlyLoose(string s) { return OnlyLoose.IsMatch(s); }
    // "Sorry, open Brave": hardly "Siri", but nothing except a clear, harmless command follows.
    static readonly Regex OneWord = new Regex(@"^(?:type|mouse|note|play|pause|copy|paste|undo|redo|search|closer|click|minimi[sz]e|maximi[sz]e|screenshot|refresh|help|unpause)\W*$", RegexOptions.IgnoreCase);
    static Hit Unsure(string s)
    {
        Match m = Weak.Match(s); if (!m.Success) return null; string tail = s.Substring(m.Length);
        if (!OneWord.IsMatch(tail) && Regex.Matches(tail, @"\w+").Count < 2) return null;
        Hit h = At(s, 0, m.Length, false); if (h == null || Regex.IsMatch(h.Rest, @"\w")) return null;
        Rule r = h.Rule; string k = r.Keys ?? "";
        if (r.Action == Do.Enter || r.Action == Do.Stop || r.Action == Do.Scratch || k == "clear" || k == "close" || k == "untrain" || k == "forget" || k.Contains("delete") || k.Contains("backspace") || k.Contains("ctrl+x") || k == "ctrl+w" || k == "ctrl+p") return null;
        if (h.Arg == null || k == "custom" || k == "middle" || ((k == "tab" || k == "link") && Tabs.Number(h.Arg) != 0)) return h;
        return IsProgram(h.Arg) ? h : null;
    }
    static readonly Regex NoteThenText = new Regex(@"^(?:(?:take|make|start|write|new)\W+(?:a\W+)?(?:new\W+)?notes?|notes?(?:\W+to\W+self)?)\b", RegexOptions.IgnoreCase); // "Siri note buy milk"
    static readonly Regex TrainThenText = new Regex(@"^(?:train|trained|training)\b", RegexOptions.IgnoreCase); // "Siri train Claude tabs"
    static readonly Regex TypeThenText = new Regex(@"^(?:type|types|typed)\b", RegexOptions.IgnoreCase); // "Siri type buy milk"

    const string A = @"(?<a>[^,.;:!?|]{2,40}?)", B = @"(?<b>[^,.;:!?|]{2,40}?)";
    const string Ordinal = @"first|second|third|fourth|forth|fifth|sixth|seventh|eighth|ninth|tenth|eleventh|twelfth|last|final|very last|\d{1,2}(?:st|nd|rd|th)";
    const string Count = @"\d{1,2}|one|two|to|too|three|four|for|five|six|seven|eight|nine|ten|eleven|twelve";
    const string GoTo = @"(?:(?:go|goto|switch|switched|jump|move|change|skip|back|take me|bring me)\W+(?:(?:back|over)\W+)?to\W+|goto\W+|open\W+|to\W+|show\W+(?:me\W+)?|find\W+)(?:the\W+|my\W+)?";
    const string Thing = @"(?:links?|buttons?|bottom|thing|one|icon|box)";
    const string Middle = @"(?:(?:click|clicks|clicked|clicking|press|pressing|hit|tap|push|select)[ -]+(?:on +|in +)?(?:the +|a +|that +)?(?:(?:whatever(?:'s| +is)?|what's|" + Thing + @")(?: +(?:that's|that +is))? +(?:(?:in|on|at|near|nearest|closest|by)(?: +to)? +)?(?:the +|my +)?)?" +
        @"|(?:the +)?" + Thing + @" +(?:in|on|at|near|nearest|closest)(?: +to)? +(?:the +|my +)?|(?:the +)?(?=(?:middle|center|centre) +(?:link|button)\b))(?<a>middle|center|centre)(?: +" + Thing + @")?(?: +of)?(?: +(?:the|my|this))?(?: +(?:screen|page|window))?";
    static readonly Regex MiddleFirst = new Regex(@"^\W*(?:" + Middle + ")" + Rule.End, RegexOptions.IgnoreCase);
    public static bool IsMiddle(string s) { return MiddleFirst.IsMatch(s); }
    public static readonly NamedRule[] Named = {
        new NamedRule("Click the button or link nearest the middle", "click the button in the middle|click middle", "middle", Middle),
        new NamedRule("Search the web", "search nano banana|search for cheap flights", "search", @"(?:search|searched|searching)\W+(?:up\W+)?(?:(?:in|on)\W+(?:the\W+)?(?:brave\W+browser|brave|google|web|internet|browser|url\W+bar|address\W+bar)\W+|(?:google|brave|the\W+web|the\W+internet|online)\W+(?=for\W)|in,\W*)?(?:for\W+)?(?<a>[^|]{2,150}?)(?=\W*$|[.!?]\s|\W+siri\b)"),
        new NamedRule("Open a link or search result by number", "click first link|open the third result|last link", "link", @"(?:(?:click|clicked|clicks|clicking|press|hit|tap|select|choose|open|go\W+to|goto)\W+(?:on\W+)?)?(?:the\W+)?(?:(?<a>" + Ordinal + @")\W+(?:search\W+)?(?:link|links|result|results)|(?:link|result)\W+(?:number\W+)?(?<a>" + Count + "))"),
        new NamedRule("Browser tab by number", "go to the fourth tab|last tab|tab three", "tab", "(?:" + GoTo + @")?(?:the\W+)?(?:(?<a>" + Ordinal + @")\W+tab|tab\W+(?:number\W+)?(?<a>" + Count + "))"),
        new NamedRule("Browser tab by name", "go to the YouTube tab|go to the tab called music", "tab", GoTo + @"(?:tab\W+(?:called\W+|named\W+|with\W+|about\W+|that says\W+)?(?<a>[^,;:!?|]{1,60}?)|(?<a>[^,;:!?|]{1,60}?)\W+tab)"),
        new NamedRule("Chat in the Claude app", "go to the holiday chat|open the holiday project|Claude tab holiday", "chat", GoTo + @"(?!(?:a|an|new|this|that|the|my)\W+(?:new\W+)?(?:chat|project|session|conversation)\b)(?<a>[^,;:!?|]{1,60}?)\W+(?:chat|project|session|conversation)|(?:" + GoTo + @")?(?:claude|cloud|clod|clawed|claw|clawd)\W+(?:tab|chat|project|session)\W+(?:called\W+|named\W+|number\W+)?(?<a>[^,;:!?|]{1,60}?)"),
        new NamedRule("Two programs side by side", "split Claude and Brave|split screen with Claude", "pair", @"(?:split|side by side)\W+(?:the\W+)?(?:screens?\W+)?(?:(?:between\W+|with\W+)?" + A + @"\W+(?:and|with|next to|beside)\W+|with\W+)" + B),
        new NamedRule("Switch to a program, or open it", "open Claude|open browser|switch to Discord", "open", @"(?:please\W+)?(?:open up|open|opened|opens|opening|pin|launch|switch over to|switched over to|switch to|switched to|switch|tab over to|tab to|bring up|pull up|focus on|focus|run|start|show me|show)\W+" + A),
        new NamedRule("Press a button, link or word on screen, or open a program", "go to home|go to settings", "press", @"(?:(?:go|goto|jump)\W+(?:over\W+)?(?:to|too|two)|goto)\W+(?:the\W+)?" + A),
        new NamedRule("Move the mouse to a button, link or word on screen", "find settings|move to home", "goto", @"(?:(?:move|point)\W+(?:over\W+)?(?:to|too|two)|(?:move\W+)?(?:the\W+)?(?:mouse|cursor)\W+to|find|look for|hover over|hover on|where is|where's)\W+(?:the\W+)?" + A),
        new NamedRule("Click a button, link or word on screen", "click home|press sign in", "clickon", @"(?:click|clicked|clicking|press|hit|tap|push|select|choose)\W+(?:on\W+)?(?:the\W+)?" + A),
        new NamedRule("Minimize a program", "minimize Claude", "minimize", @"(?:minimize|minimise|hide)\W+" + A),
        new NamedRule("Maximize a program", "maximize Claude", "maximize", @"(?:maximize|maximise)\W+" + A),
        new NamedRule("Forget a learned program name", "forget Brave browser", "forget", @"(?:forget|unlearn)\W+" + A),
        new NamedRule("Close a program", "close Notepad", "close", @"close\W+" + A)
    };
    static bool AnyName(Rule r) { return r.Keys == "custom" || r.Keys == "tab" || r.Keys == "chat" || r.Keys == "middle" || r.Keys == "search" || r.Keys == "link" || r.Keys == "press" || r.Keys == "goto" || r.Keys == "clickon"; } // these can be followed by anything
    static readonly Rule CustomRule = new NamedRule("Your own command", "", "custom", "(?!)").Rule; // see Custom.cs
    public static Func<string, bool> AppExists = Apps.Exists;

    static readonly Regex MouseThenWords = new Regex(@"^(?:mouse|cursor)\b", RegexOptions.IgnoreCase); // "Siri mouse up up"

    public static string StripName(string s) { return AtStart.Replace(s, "", 1); }
    public static string Clean(string s)
    {
        s = Regex.Replace(s, @"\[[^\]]*\]|\([^)]*\)|\*[^*]*\*|♪", " "); // [BLANK_AUDIO], (music) and similar
        s = Regex.Replace(s, @"\s+", " ").Trim();
        return Regex.IsMatch(s, @"\w") ? s : "";
    }
    // Where a "Siri" begins in text that may not be finished yet, or -1. Near the end, words that are often a misheard "Siri" count too.
    public static int NameAt(string s)
    {
        Match m = Anywhere.Match(s); int at = m.Success ? m.Index : -1;
        for (m = AnyLoose.Match(s); m.Success; m = m.NextMatch())
            if ((m.Index == 0 || Regex.Matches(s.Substring(m.Index), @"\w+").Count <= 4) && (at < 0 || m.Index < at)) at = m.Index;
        m = Regex.Match(s, @"\b(?:hey|ok|okay)\W*$", RegexOptions.IgnoreCase); if (m.Success && at < 0) at = m.Index;
        return at;
    }
    // Words that may be a badly heard "Siri". These are only a reason to listen again, never enough on their own.
    static readonly Regex Similar = new Regex(@"\b(?:" + Loose + "|" + Sounds + @")\b", RegexOptions.IgnoreCase);
    public static bool MaybeName(string s) { return Similar.IsMatch(s) || Taught.IsMatch(s); }
    public static bool MaybeOnlyName(string s) { return MaybeName(s) && Regex.Matches(s, @"\w+").Count <= 2; }
    // True if the command in one hearing also shows up in the other.
    public static bool Shares(string command, string other)
    {
        foreach (Match m in Regex.Matches(StripName(command), @"\w{3,}")) if (Regex.IsMatch(other, @"\b" + m.Value + @"\b", RegexOptions.IgnoreCase)) return true;
        return false;
    }
    // The part from the first real command on, for when other sound came before "Siri". Null if there is none.
    public static string FromName(string s)
    {
        if (StartsWithName(s) || Unsure(s) != null) return s;
        for (Match m = Anywhere.Match(s); m.Success; m = m.NextMatch()) { string t = s.Substring(m.Index); if (IsOnlyName(t) || Find(t, true, false) != null) return t; }
        return null;
    }
    public static bool StartsWithName(string s) { return AtStart.IsMatch(s); }
    public static bool IsOnlyName(string s) { return OnlyName.IsMatch(s); }

    // The first command in the text, with whatever came before and after it. Null if there is none.
    // While typing, "Siri type" is not a command, so it can be typed like any other words.
    public static Hit Find(string s, bool startOnly, bool typing)
    {
        Match m = AtStart.Match(s);
        Hit h = m.Success ? At(s, 0, m.Length, typing) : null;
        if (h == null && !typing) h = Unsure(s);
        if (h != null || startOnly) return h;
        for (m = Anywhere.Match(s); m.Success; m = m.NextMatch())
            if ((h = At(s, m.Index, m.Index + m.Length, typing)) != null) return h;
        return null;
    }
    // Mouse mode, where "Siri" is optional: everything said must be mouse words and commands, or the answer is null.
    // The list holds MouseOps and Hits in the order they were said.
    public static List<object> Plan(string s)
    {
        s = s.Trim(); List<object> plan = new List<object>();
        if (!Regex.IsMatch(s, @"\w")) return plan;
        if (Regex.Matches(s, @"\w+").Count > 14 && !Regex.IsMatch(s, @"^\W*(?:type|note|train|take a note|make a note)\b", RegexOptions.IgnoreCase)) return null;
        List<MouseOp> ops = MouseWords.Parse(s);
        if (ops != null) { foreach (MouseOp o in ops) plan.Add(o); return plan; }
        Hit h = At(s, 0, s.Length - s.TrimStart(' ', ',', '.', '-').Length, false);
        // "Click, enter" is two commands, but "click home" is one.
        if (h != null && h.Rule.Keys == "clickon" && Regex.IsMatch(s, @"^\W*\w+(?:[,.;!?]|\W+enter\W*$)", RegexOptions.IgnoreCase)) h = null;
        // Everyday words such as "thank you" or "listen" need "Siri" in front; "stop" and "done" are mouse words already.
        if (h != null && h.Rule.Action != Do.Stop && (h.Arg == null || AnyName(h.Rule) || AppExists(h.Arg)))
        {
            if (h.Rule.Action == Do.Start) { if (Regex.IsMatch(s, @"^\W*(?:type|typing|start typing)\b", RegexOptions.IgnoreCase)) { plan.Add(h); return plan; } }
            else if (Opens(h.Rule)) { plan.Add(h); return plan; }
            else
            {
                List<object> rest = Plan(h.Rest);
                if (rest != null) { plan.Add(h); plan.AddRange(rest); return plan; }
            }
        }
        for (Match gap = Regex.Match(s, @"\W+"); gap.Success; gap = gap.NextMatch()) // "click, enter"
        {
            if (gap.Index == 0 || (ops = MouseWords.Parse(s.Substring(0, gap.Index))) == null) continue;
            List<object> rest = Plan(s.Substring(gap.Index + gap.Length));
            if (rest == null || rest.Count == 0) continue;
            foreach (MouseOp o in ops) plan.Add(o);
            plan.AddRange(rest); return plan;
        }
        return null;
    }
    // True if this is a complete command that leaves no doubt, so there is no need to listen to it again more carefully.
    static readonly Regex Echo = new Regex(@"\b(\w+)\W+\1\b", RegexOptions.IgnoreCase); // "click click" may be the engine repeating itself
    public static bool Certain(string s, bool mouse)
    {
        if (!Regex.IsMatch(s, @"\w") || Echo.IsMatch(s)) return false;
        if (!mouse) { Hit h = StartsWithName(s) ? Find(s, true, false) : null; return h != null && Certain(h) && !Regex.IsMatch(h.Rest, @"\w"); }
        List<object> plan = Plan(StripName(s)); if (plan == null || plan.Count == 0) return false;
        foreach (object o in plan) { Hit h = o as Hit; if (h != null && (!Certain(h) || (Opens(h.Rule) && Regex.IsMatch(h.Rest, @"\w")))) return false; }
        return true;
    }
    public static Func<string, bool> IsProgram = Apps.IsProgram;
    static bool Certain(Hit h) { if (h.Rule.Keys == "search") return false; return h.Arg == null || h.Rule.Keys == "custom" || h.Rule.Keys == "middle" || ((h.Rule.Keys == "tab" || h.Rule.Keys == "link") && Tabs.Number(h.Arg) != 0) || (h.Arg.IndexOf((char)124) < 0 && IsProgram(h.Arg)); } // other names deserve a proper listen

    static Hit At(string s, int from, int to, bool typing)
    {
        string tail = s.Substring(to); Rule best = null; int len = 0;
        foreach (Rule r in All) { if ((typing && r.Action == Do.Start) || (r == TeachRule && Regex.IsMatch(tail, @"^\w+ *[.,;!?]"))) continue; int n = r.Match(tail); if (n > len) { len = n; best = r; } }
        string arg = null;
        if (best == null) { string mine; int n = Custom.Match(tail, out mine); if (n > 0) { best = CustomRule; len = n; arg = mine; } }
        if (best == null) foreach (NamedRule n in Named)
        {
            Match a = n.Match.Match(tail); if (!a.Success) continue;
            string name = a.Groups["b"].Success ? a.Groups["a"].Value.Trim() + "|" + a.Groups["b"].Value.Trim() : a.Groups["a"].Value.Trim();
            // While typing, "Siri, open the door" is only a command if there is such a program.
            if (typing && !AnyName(n.Rule) && !AppExists(name)) continue;
            best = n.Rule; len = a.Length; arg = name; break;
        }
        if (best == null) // "Brave browser" on its own, once "go to Brave browser" has worked
        {
            string program; int n = Learned.Match(tail, out program);
            if (n > 0) { foreach (NamedRule r in Named) if (r.Rule.Keys == "open") best = r.Rule; len = n; arg = program; }
        }
        if (best == null)
        {
            Match d = typing ? Match.Empty : TypeThenText.Match(tail);
            best = StartRule;
            if (!d.Success && !typing) { d = NoteThenText.Match(tail); best = NoteRule; }
            if (!d.Success && !typing) { d = TrainThenText.Match(tail); best = TrainRule; }
            if (!d.Success)
            {
                d = MouseThenWords.Match(tail); best = MouseRule;
                if (!d.Success || MouseWords.Parse(tail.Substring(d.Length)) == null) return null;
            }
            len = d.Length;
        }
        Hit h = new Hit(); h.Rule = best; h.Arg = arg;
        h.Before = s.Substring(0, from).TrimEnd(' ', ',', ';', ':', '-');
        h.Rest = tail.Substring(len).TrimStart(' ', ',', '.', ';', ':', '!', '?', '-');
        return h;
    }

    public static string HelpText()
    {
        StringBuilder b = new StringBuilder("Say \"Siri\" first, then any of these.\r\n\r\n");
        foreach (string s in Custom.List()) b.Append("Your own command:  ").Append(s).Append("\r\n");
        foreach (Rule r in All)
        {
            string[] show = new string[Math.Min(3, r.Phrases.Length)]; Array.Copy(r.Phrases, show, show.Length);
            b.Append(r.Help).Append(":  ").Append(string.Join(", ", show)).Append("\r\n");
        }
        foreach (NamedRule n in Named) b.Append(n.Rule.Help).Append(":  ").Append(string.Join(", ", n.Rule.Phrases)).Append("\r\n");
        return b.ToString();
    }
}
