# Kinetik Notes: Markdown sticky notes for the Windows desktop

[![Latest release](https://img.shields.io/github/v/release/WastedDesigner/KinetikNotes?label=download)](../../releases/latest)
[![License: GPL v3](https://img.shields.io/github/license/WastedDesigner/KinetikNotes)](LICENSE)
![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4)

**Kinetik Notes** is a free, open-source **sticky notes app for Windows 11 and Windows 10**. Every note is a Markdown file in a folder you choose, and every note is its own small window on your desktop: drag it anywhere, snap it to other notes, roll it up, keep it on top, set a reminder on it, or attach it to an app so it only shows while that app is in front.

It's a small app with no account and no cloud. Point it at an Obsidian folder and the notes follow it live. It's part of the Kinetik apps, with [Kinetik Stats](https://github.com/WastedDesigner/Kinetik), and uses the same Signal and Runner themes: condensed type, thin rules and one block colour.

![Notes on the desktop: a tinted note in its own typeface, a coloured checklist and a note with a due reminder](screenshots/desktop.png)

> **About this project:** I made this for my own desktop and decided to share it in case anyone else finds it useful. If you run into a bug or have an idea for a feature, please [open an issue](../../issues).

## What's new in 3.0

Version 3 is a rewrite in WPF. Your notes don't change: same folder, same Markdown, same front matter.

- **A window per note.** Each note floats on its own. Notes **snap** to screen edges and to each other (hold Shift to move freely), and notes snapped edge to edge can be **grouped** so they move together.
- **Colours, tints and typefaces.** 12 colours plus any colour you pick. A note's colour tints its card, or set the background separately (a colour, or none). Each note can use its own typeface (Segoe UI, Georgia, Segoe Print, Cascadia Mono and more, whichever are installed). Text is larger and clearer.
- **Pin a note to a screen edge.** Drag a note until the pointer touches the edge of the screen (the note fades to show it will pin), or right-click → *Pin to screen edge*. It tucks away behind a tab (the title runs along it) and rolls out when you hover over the tab: sideways from the left and right edges, up or down from the top and bottom. Click the tab to keep it open, drag the tab to slide it along the edge, and drag the note's title away from the edge to unpin it.
- **Edit in place.** Double-click a note (or press Enter) to edit its Markdown, with highlighting. Esc goes back. Changes save as you type. Lists continue when you press Enter.
- **Paste or drop anything.** Ctrl+V a picture, or files copied in Explorer, or drag them onto a note, or use *Add picture or file…* in the note menu. They are copied to an `assets` folder beside your notes; pictures show in the note and other files become links that open on click.
- **Reminders.** One-off or repeating (daily, weekdays, weekly, monthly). When one is due the note's title bar turns solid accent, it comes to the front, and a pop-up offers Snooze 10 min, 1 hour, Tomorrow or Done. A note can also **hide until its reminder**.
- **Attach a note to an app or page.** The note shows only while that program, or a window whose title matches (browsers put the page title there), is in front. Pick from your open windows, or write a rule such as `figma` or `title:*DVC262*`.
- **Notes library** (Ctrl+Alt+L): every note in the folder with a big count, filters (on desktop, hidden, always on top, reminders, attached), folders, tags, search, and each note's settings beside the list.
- **Quick note** (Ctrl+Alt+Space): the first line is the title, `@14:30` or `@tomorrow 9:00` sets a reminder, Ctrl+Enter saves.
- **Lock** a note against moving and editing, **roll up** a note to its title bar, keep it **always on top**.
- **Safer saving.** Every write checks the file hasn't changed underneath it. If another editor changed a note while you were typing, your version is kept as a separate note. The replaced version is kept in `.kinetik-recovery`, and deleted notes go there too.

Moving from 2.x: Kinetik Notes 3 picks up your notes folder, subfolder setting, hotkeys and template from 2.x the first time it runs. Close 2.x first, as the two share hotkeys. Each note starts on the desktop; hide the ones you don't need from the library.

![A note pinned to the right edge of the screen, its title running along the tab, rolled out beside it](screenshots/pinned-edge.png)

![The notes library in Runner dark: a large count, filters, search, and the selected note's settings](screenshots/library.png)

![The notes library in Signal light](screenshots/library-signal-light.png)

<img src="screenshots/quick-note.png" alt="Quick note window" width="420"> <img src="screenshots/reminder.png" alt="A reminder pop-up with snooze buttons" width="250">

## Features

- **One note per Markdown file**, followed live as files change anywhere
- **Tick tasks** (`- [ ] …`) right on the note; the file is updated
- **Markdown view:** headings, tasks, nested lists, quotes, code, links, `#tags`, pictures
- **Per-note options in front matter**, so Obsidian sees them too (see below)
- **Colours, background tints and a typeface for every note; pictures and files by paste or drop**
- **Snapping, groups, roll up, always on top, lock, opacity, pinning to screen edges**
- **Reminders** with repeats and snooze; **attached notes** for apps and web pages
- **Library** with filters, folders, tags and search
- **Hotkeys:** Ctrl+Alt+N shows or hides every note, Ctrl+Alt+Space quick note, Ctrl+Alt+L library
- **Start with Windows**, tray icon (click to show or hide notes, right-click for the menu)
- **Themes:** the Kinetik Stats themes Runner dark, Runner light, Runner cyan, Signal dark and Signal light. A solid block of the theme colour always means "due now" (or the selected item).

### Front matter

```yaml
---
title: Week 50 · Teaching      # otherwise the first heading, then the file name
color: orange                  # yellow, orange, red, pink, purple, indigo, blue, teal, green, lime, brown, grey, or "#RRGGBB"
bg: teal                       # background tint: a colour, or none (default: follows color)
font: Georgia                  # this note's typeface (default: the theme's)
pinned: true                   # first in lists
ontop: true                    # always on top
locked: true                   # no moving or editing
remind: 2026-12-11T14:30       # reminder
repeat: weekly                 # daily, weekdays, weekly, monthly
hideuntilremind: true          # keep the note hidden until the reminder
attach: "title:*DVC262*|figma" # show only while these are in front
due: 2026-12-20                # a due date (shown in the footer)
tags: [jmc, marking]
---
```

Where each note sits on screen is kept in `%APPDATA%\KinetikNotes`, not in the notes, so moving a note never rewrites its file.

## Download and use

1. Download `KinetikNotes.zip` from [Releases](../../releases/latest) and extract it anywhere.
2. Run `KinetikNotes.exe` and choose your notes folder.
3. Right-click a note's title (or press its ⋯ button) for colours, reminders, attaching and more.

## Requirements

Windows 10 or 11 (64-bit) with the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64).

## Building from source

Needs the .NET 10 SDK on Windows:

```
dotnet publish KinetikNotes.csproj -c Release -p:PublishSingleFile=true -p:DebugType=none -o .
```

That writes `KinetikNotes.exe` in this folder. The editor uses [AvalonEdit](https://github.com/icsharpcode/AvalonEdit) (MIT), which `dotnet` downloads from NuGet.

### Code layout

- `src/Core`: everything that isn't UI (reading and safely writing notes, front matter, reminders, attach rules, snapping, settings). It has no Windows dependencies.
- `src/App`: the WPF app. `Theme/Kinetik.xaml` holds the design tokens and control styles; `NoteManager` runs the app; `NoteWindow` is a note on the desktop; `LibraryWindow` is the library; `Panels.cs` has quick note, reminders and attach.
- `tests/Core.Tests`: checks for the core. Run them on any OS with `dotnet run --project tests/Core.Tests`.

`KinetikNotes.exe --self-test C:\Temp\kn` runs a separate copy against sample notes in that scratch folder: it opens every window, saves screenshots to `shots`, checks editing, ticking, reminders and quick notes, then quits (exit code 0 when everything passes; details in `selftest.log`). It doesn't touch your notes or settings.

`powershell -File package.ps1 -App KinetikNotes` (after the publish above) makes the release zip, checking every file in it against its SHA-256 hash.

## License

[GPL-3.0-or-later](LICENSE). Copyright © 2026 Akila Sella Hennedige.
