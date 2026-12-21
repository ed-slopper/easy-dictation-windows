# Easy Dictation Windows

Say "dictate" and talk. Your words are typed into whatever window you're using.

Speech recognition runs on your own PC with [whisper.cpp](https://github.com/ggml-org/whisper.cpp). Audio is kept in memory only and never saved or uploaded.

## Install

You need 64-bit Windows 10 or 11 and a microphone. Download or clone this repo, then run this in its folder:

```powershell
powershell -ExecutionPolicy Bypass -File .\setup.ps1
```

It downloads the speech engine and English model (about 157 MB) and builds `Dictate.exe` with the compiler included in Windows. Open `Dictate.exe` to start.

## Use

| Say or press | What it does |
|---|---|
| "dictate" or Ctrl+Alt+D | Starts typing what you say |
| "stop dictating" or Ctrl+Alt+D | Stops (it also stops after 20 seconds of silence) |
| "new line" / "new paragraph" | Moves down, using Shift+Enter so chat apps don't send |
| "press enter" | Presses Enter |
| "scratch that" | Deletes the last thing it typed |

Pause briefly before and after the last three rows. You can also say it in one breath: "dictate remind me to buy milk".

A small pulsing badge shows in the top left while it's typing. Right-click the microphone dot near the clock to turn the microphone off, start with Windows, or quit.

## Limits

- English only.
- The microphone stays on to hear "dictate". Other voices near it can trigger it, and while it's on it types any speech it hears.
- It can't type into programs running as administrator.

## Change it

Everything is in `Dictate.cs`. Quit Dictate, edit, then run `build.ps1`. The badge's fade is set by `Faintest`, `Strongest` and `PulseSeconds`. For better accuracy, replace `model.bin` with a larger English [whisper.cpp model](https://huggingface.co/ggerganov/whisper.cpp); it will be slower.
