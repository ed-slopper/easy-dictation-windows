# Easy Dictation Windows

Say "Siri, type" and talk. Your words are typed into whatever window you're using.

Speech recognition runs on your own PC with [whisper.cpp](https://github.com/ggml-org/whisper.cpp). Audio is kept in memory only and never saved or uploaded.

## Install

You need 64-bit Windows 10 or 11 and a microphone. Download or clone this repo, then run this in its folder:

```powershell
powershell -ExecutionPolicy Bypass -File .\setup.ps1
```

It downloads the speech engine and English model (about 157 MB) and builds `Dictate.exe` with the compiler included in Windows. Open `Dictate.exe` to start.

## Use

Say "Siri" before every command. Without it, words like "stop" or "enter" are typed as text.

| Say | What it does |
|---|---|
| "Siri, type" | Starts typing what you say. Other sound on the PC is muted until you stop |
| "Siri, stop" / "end dictation" / "shut up" / "that's all" | Stops (it also stops after 20 seconds of silence) |
| "Siri, enter" / "send" | Presses Enter and stops dictating |
| "Siri, new line" / "new paragraph" | Moves down, using Shift+Enter so chat apps don't send |
| "Siri, scratch that" | Deletes the last thing it typed |
| "Siri, select all" | Ctrl+A |
| "Siri, copy" | Selects everything and copies it |
| "Siri, copy selection" | Copies only what's highlighted |
| "Siri, paste" / "cut" / "undo" / "redo" / "save" / "find" | The usual shortcut |
| "Siri, delete" / "delete all" | Deletes everything in the text box (it refuses in file and list views, and on a web page outside a text box) |
| "Siri, delete word" / "backspace" | Deletes text |
| "Siri, new tab" / "close tab" / "next tab" / "go back" / "refresh" | Controls the browser |
| "Siri, scroll down" / "go to top" / "switch window" / "screenshot" | Gets around Windows |
| "Siri, play" / "pause" | Plays or pauses the video in the window you're looking at |
| "Siri, next song" / "volume up" / "mute" | Controls music and sound |
| "Siri, help" | Shows every command |

Ctrl+Alt+D also starts and stops dictation. Apart from the ones that start or stop dictation, commands work whether or not you're dictating.

You can run things together: "Siri, type remind me to buy milk", or "see you soon, Siri, stop". You can also say "Siri", pause, then the command.

Clicks, bumps and breaths are ignored: speech engines tend to turn them into words like "you", so those are only typed when there is a voice in the sound.

If you type on the keyboard while dictating, it keeps listening but holds your words until you've stopped typing for 3 seconds. The badge says "Waiting for you" meanwhile. To know this, Dictate notes when a key was last pressed, never which key.

### Open and arrange programs

| Say | What it does |
|---|---|
| "Siri, open Claude" / "switch to Discord" / "go to Discord" | Switches to the program, or starts it if it isn't open |
| "Siri, open browser" | The same, for your default browser |
| "Siri, minimize" / "maximize" / "restore" / "close window" | Changes the window you're using |
| "Siri, minimize Claude" / "maximize Brave" / "close Notepad" | Changes a program by name |
| "Siri, full screen" / "exit full screen" | Presses F11 |
| "Siri, split left" / "split right" | Puts this window on one half of the screen |
| "Siri, split screen" | This window and the last one, side by side |
| "Siri, split Claude and Brave" | Those two side by side, opening them if needed |
| "Siri, go to the fourth tab" / "last tab" / "tab three" | Jumps to that tab in the browser, or in the program in front if it has tabs |
| "Siri, go to the YouTube tab" | Jumps to the tab whose title fits best, in any open browser window |
| "Siri, go to the holiday chat" / "open the holiday project" | Opens that chat in the Claude app, from any program |
| "Siri, go to holiday" / "fourth tab" | The same, while the Claude app is in front. Chats count from the top of its sidebar |
| "Siri, list programs" | Shows every program it can open |

Program names come from your Start menu, so new ones work without any setup.

Once a name has worked, it's learned: after "Siri, go to Brave browser", just "Siri, Brave browser" is enough, or only "Brave browser" in mouse mode. "Siri, forget Brave browser" undoes that. Learned names are kept in `learned-programs.txt` next to `Dictate.exe`, which you can edit.

### Search the web and open results

| Say | What it does |
|---|---|
| "Siri, search nano banana" / "search for cheap flights" | Searches from the address bar of Brave, from any program, opening Brave if needed. Without Brave it uses another browser. The page you're on stays open unless it's a new tab or another search |
| "Siri, search", then the words | The same, with a pause in between |
| "Siri, click first link" / "open the third result" / "last link" | Opens that link, counting from the first one showing. Search results and headlines come first, and marked ads are skipped |
| "Siri, click the button in the middle" / "click middle" | Goes to the middle of the page or window, locks onto the nearest button or link, and clicks it. Works in any program that shares its buttons with Windows |

### Move the mouse

Say "Siri, mouse". Until you say "stop", you don't need "Siri" at all: the words below work, and so does every other command, such as "enter", "copy", "open Claude" or "type".

| Say | What it does |
|---|---|
| "up" / "down" / "left" / "right" | Moves the cursor one step (150 pixels) |
| "left a little" / "up a lot" / "down five" / "right 300" | Moves less, more, five steps, or 300 pixels |
| "top left" / "top middle" / "top right" | Jumps to that part of the screen |
| "bottom left" / "bottom middle" / "bottom right" | Jumps to that part of the screen |
| "left side" / "right side" / "middle of the screen" | Jumps to that part of the screen |
| "again" | Repeats the last move |
| "closer" | Jumps to the nearest button, link or text box; say it again for the next nearest |
| "click" / "double click" / "right click" | Clicks |
| "hold" / "let go" | Drags |
| "scroll up" / "scroll down" / "center" | Scrolls, or goes to the middle of the window |
| "stop" | Leaves mouse mode (so does 45 seconds of silence) |

Anything you say in mouse mode that isn't a command is added to `missed-mouse-commands.txt` next to `Dictate.exe`, so you can see what to add. It holds words only, never audio, stays on your PC, and is ignored by git. Right-click the microphone dot and choose "Missed mouse commands" to open it.

### Take a note

Say "Siri, note", then talk. "Siri, stop" saves it. Each note is a text file named by date and time, in a `dic-notes` folder beside the Dictate folder. Right-click the dot and choose **My notes** to open it. "Siri, new line" and "Siri, scratch that" work in notes too. A note also ends after 3 minutes of silence.

### Teach it your trigger word

If it doesn't always catch you saying "Siri", say "Siri, train my word" or right-click the dot and choose **Train the trigger word**. Then say "Siri" eight times, with a short pause after each, the way you normally say it, mumbles included. It remembers what it heard each time, such as "seriously", and treats that as "Siri" from then on. The badge counts along, and "stop" ends it early.

You can teach it a different word the same way, such as "computer". "Siri" keeps working too. Everyday words such as "sorry" only count when a clear command follows. "Siri, forget my trigger words" starts over. The words are kept in `trigger-words.txt` next to `Dictate.exe`, never the sound, and Git ignores that file.

### Train it

Say "Siri, train", say what you're about to do, such as "Claude tabs", then click it. "Siri, stop" saves it. For each click it records the program, the window, the name of what you clicked, and three pictures of that window. It also records what you say, and shortcuts such as Ctrl+T, but never the letters you type. A recording doesn't do anything by itself: it's there for you, or a coding assistant, to turn into a new command. Right-click the dot and choose **My training** to see them.

Commands of your own go in `my-commands.txt` next to `Dictate.exe`, one per line:

```
boat game = run D:\games\boat\play.bat; wait Boat Game - Brave; fullscreen
```

Then "Siri, boat game" or "Siri, play boat game" runs the file, waits for a window with that title, and makes it full screen. The other steps are `press ctrl+t` and `pause 500` (milliseconds).

Recordings stay on your PC in the `training` folder, which Git ignores. The pictures show whatever is in that window, so don't train on anything private.

### Go to something by name

Say "Siri, go to home" in any program and it presses the Home button, link or word, scrolling to it if needed. If a program has that name, it switches to the program instead. "Siri, find home" only moves the cursor there. Say it again to move on to the next match.

A misheard word shouldn't delete or send anything, so "go to" only points at buttons such as Delete, Send, Buy or Close. "Siri, click delete" does press them. In mouse mode, leave out "Siri"; there, "go to" only moves the cursor and "click" presses.

It uses the button and link names programs share with Windows. Where there are none, it reads the words in the window with the text reader built into Windows. That happens on your PC, only when you ask, and the picture isn't saved. It can't find icons that have no name or text.

"Siri, type" switches straight to typing. "Closer" relies on the accessibility information apps give Windows, so it can't find buttons in most games.

A small badge shows in the top left. It appears as soon as it hears "Siri", with a green dot, and then shows your latest words as you say them. While it's listening and you're quiet, it pulses with a red dot. Without "Siri" first, nothing you say is shown. Right-click the microphone dot near the clock to turn the microphone off, start with Windows, or quit.

## Limits

- English only.
- The microphone stays on to hear "Siri". An iPhone or other Apple device nearby may answer too. Other voices near it can trigger it, and while it's on it types any speech it hears.
- It can't type into programs running as administrator.

## Change it

Spoken commands are in `Commands.cs`, one line each. Mouse words and step sizes are in `Mouse.cs`, and program and window handling is in `Windows.cs`, browser tabs are in `Tabs.cs`, searching and opening links are in `Web.cs`, chats in the Claude app are in `Chats.cs`, your own commands are in `Custom.cs`, muting while you type is in `Hush.cs`, play and pause are in `Media.cs`, finding things on screen is in `Find.cs`, learned program names are in `Learned.cs`, notes are in `Notes.cs`, training is in `Train.cs`, and the trigger word is in `Trigger.cs`. Everything else is in `Dictate.cs`. Quit Dictate, edit, then run `build.ps1`. The badge's fade is set by `Faintest`, `Strongest` and `PulseSeconds`. For better accuracy, replace `model.bin` with a larger English [whisper.cpp model](https://huggingface.co/ggerganov/whisper.cpp); it will be slower.
