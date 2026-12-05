# Kinetik Notes 3.0.0

A rewrite in WPF on .NET 10, with a window per note and the Signal and Runner themes from Kinetik Stats (Runner dark, Runner light, Runner cyan, Signal dark, Signal light). Notes stay as they were: the same Markdown files and front matter.

New:
- 12 note colours plus a custom colour, a background tint (follows the colour, or set separately), and a typeface for each note
- Paste or drag pictures and files onto a note: they are copied to an `assets` folder and linked
- Larger, clearer text; edge-pinned notes show the whole title along a longer vertical tab
- Every note is its own window: snap to edges and other notes, group snapped notes, roll up, always on top, lock
- Pin notes to a screen edge: they tuck behind a tab and roll out sideways (left/right) or vertically (top/bottom) on hover
- Edit Markdown in place (AvalonEdit) with autosave
- Reminders with repeats, snooze and "hide until due"
- Attach a note to an app or a window title (web pages)
- Notes library (Ctrl+Alt+L) with filters, folders, tags, search and per-note settings
- Quick note (Ctrl+Alt+Space) with @time reminders

Kept from 2.x: Markdown folder (with subfolders), ticking tasks, front matter (title, color, pinned, due, tags), Ctrl+Alt+N and Ctrl+Alt+Space, start with Windows, safe writes with a `.kinetik-recovery` copy. The 2.x settings (folder, subfolders, hotkeys, template) are read once on first run.

Dropped from 2.x for now: the board layout (columns of cards in one window), paper and terminal themes, sorting options, the Obsidian mirror folder and the preview window. Open an issue if you miss one.

Core logic is covered by `tests/Core.Tests`.
