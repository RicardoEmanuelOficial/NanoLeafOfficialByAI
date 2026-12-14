<h1 align="center">NanoLeaf </h1>

<div align="center" data-importer="border">
  <img style="100%" src="https://capsule-render.vercel.app/api?type=waving&height=95&section=header&reversal=false&fontSize=70&fontColor=FFFFFF&fontAlign=50&fontAlignY=50&rotate=0&stroke=-&strokeWidth=0&animation=fadeIn&descSize=28&descAlign=50&descAlignY=80&textBg=false&theme=cobalt"  />
</div>

Personal organizer for **Windows, Linux and macOS**, written in **C#** with **Avalonia**. Android and iPhone versions will come later.

> A project made with **Claude** (Anthropic's AI), for personal use and for studying the code.

**Current version:** 0.1 (Beta) (C#), in the file [`versoes/CSharp/V0.0/v0.1-beta.zip`](../versoes/CSharp/V0.0/v0.1-beta.zip) and in the [pre-release](https://github.com/RicardoEmanuelOficial/NanoLeafOfficialByAI/releases).

> The app's interface is available in Portuguese, English and German: choose it in **Settings › General › Language**.

## What the app does
**Cards and tabs**: The app spreads its features across "cards" that live in tabs inside a macOS-style dock (it magnifies as you hover over it). Each card can have an image, a color and framing, and opens with a transition that grows out of its own image.

**Card types**: Tasks (*Tarefas*: a list and a calendar with reminders), Note (*Anotação*) and Mixed (*Misto*: blocks inserted with "/", including tables).

**Quick search (Alt+Q)**: searches cards across all tabs by title and content, and shows each card's tab.

**Dock clocks**: timer, alarm and pomodoro, with built-in or imported sounds (.wav, .mp3, .ogg).

**Private diary (Ctrl+Alt+Shift+Z)**: optional password and AES-256-GCM encryption.

**Profiles**: multiple profiles, with a login screen (the password is optional).

**Rest mode**: click the clock to see it large over the card images.

**And more**: weather (Open-Meteo), imported fonts, outline color, editable shortcuts, backup and import, and an option to turn off all animations.

## How to run

You need the **.NET 11 SDK**. To check whether it's installed, run `dotnet --list-sdks`.

Extract `v0.1-beta.zip`, go into the `v0.1-beta` folder that comes out of it and run:

```bash
cd v0.1-beta
dotnet run
```

On the first build, `dotnet` downloads the packages (Avalonia 11.2.3, SkiaSharp, NLayer and NVorbis), so you need an internet connection. If the build complains, delete the `bin/` and `obj/` folders and try again.

Data is stored in the user's data folder (on Windows, `%APPDATA%\NanoLeaf`), separately for each profile.

## Main shortcuts

| Key | Action |
|---|---|
| ← → | Switch cards |
| Enter | Open the current card |
| Esc | Leave the card (on the main screen: switch profile) |
| Alt+Q | Quick search |
| Ctrl + / Ctrl − | Create / delete a card |
| Alt + / Alt − | Create / delete a tab |
| Alt+← / Alt+→ | Back / forward (like in a browser) |
| Ctrl+Alt+Shift+Z | Diary |

All of them can be changed or turned off in **Settings › Shortcuts**.


## Repository layout

```
versoes/               versions ("versões")
  CSharp/              C# versions (Avalonia)
    V0.0/
      README.md        list of versions and what changed (in Portuguese)
      v0.1-beta.zip    current version, with the full source code; inside the zip:
        Program.cs     app entry point
        UI/            screens (main window, cards, styles)
        Data/          data models and saving
        Images/        image import, compression and cache
        Services/      weather, sounds, imported fonts, passwords
  Rust/                Rust versions (planned)
    V0.0/
      app/
```

The list of C# versions and what changed in each one is in [`versoes/CSharp/V0.0/README.md`](../versoes/CSharp/V0.0/README.md) (in Portuguese).

## Open source license

I'm still thinking about adding an open source license. If I add one in the future, the details will be posted here; if I don't, don't worry: I have no problem at all with you modifying, studying and redistributing your own version (whether it's paid or not). The only thing I ask is that you link back to this repository, so that others can study it, modify it and get their hands dirty.
