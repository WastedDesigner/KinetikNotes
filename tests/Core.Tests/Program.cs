using System;
using System.IO;
using System.Linq;
using KinetikNotes.Core;

static class Program
{
    static int failed, passed;

    static void Check(bool ok, string name)
    {
        if (ok) passed++; else { failed++; Console.WriteLine("FAIL  " + name); }
    }

    static void Throws<T>(Action a, string name) where T : Exception
    {
        try { a(); Check(false, name); } catch (T) { Check(true, name); }
    }

    static int Main()
    {
        var root = Path.Combine(Path.GetTempPath(), "kinetik-notes-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Parsing();
            Edits();
            Files(root);
            Store(root);
            ReminderMaths();
            Attaching();
            SnapMaths();
            Settings(root);
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
        Console.WriteLine($"{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    static void Parsing()
    {
        var text = "---\ntitle: Week 50\ncolor: Orange\npinned: true\ndue: 2026-12-11\nremind: 2026-12-11T14:30\nrepeat: weekly\nattach: title:*DVC262*|figma.exe\ntags:\n  - jmc\n  - marking\n---\n# Heading here\n\n- [x] Done task #done\n  - [ ] Nested task\n* bullet\n> quote\n![shot](assets/a.png)\n```\n- [ ] not a task #nottag\n```\nPlain **bold** [link](http://x) [[Wiki|Alias]]\n\n";
        var d = NoteDocument.Parse(text, "file");
        Check(d.Title == "Week 50", "front matter title wins");
        Check(d.Color == "orange", "colour is lower-cased");
        Check(d.Pinned, "pinned flag");
        Check(d.Due == new DateTime(2026, 12, 11), "due date");
        Check(d.Remind == new DateTime(2026, 12, 11, 14, 30, 0), "remind date and time");
        Check(d.Repeat == "weekly", "repeat");
        Check(d.Attach == "title:*DVC262*|figma.exe", "attach");
        Check(d.Tags.SetEquals(new[] { "jmc", "marking", "done" }), "YAML list tags plus inline tags, not tags in code");
        Check(d.Tasks == 2 && d.DoneTasks == 1, "tasks counted outside code fences");
        var nested = d.Lines.First(l => l.Kind == LineKind.Task && !l.Done);
        Check(nested.Indent == 1 && nested.Source == 15, "nested task indent and source line");
        Check(d.Lines.Any(l => l.Kind == LineKind.Image && l.Target == "assets/a.png"), "image line");
        Check(d.Lines.Any(l => l.Kind == LineKind.Code && l.Text.Contains("not a task")), "code line kept");
        Check(d.Plain.Contains("Plain bold link Alias"), "markdown stripped for search");
        Check(d.Lines.Last().Kind != LineKind.Blank, "trailing blanks trimmed");

        var bare = NoteDocument.Parse("Just text\n# Later heading", "my-file");
        Check(bare.Title == "Later heading", "first heading is the title");
        Check(NoteDocument.Parse("text only", "my-file").Title == "my-file", "file name is the fallback title");
        Check(NoteDocument.Parse("---\ntags: [a, \"b\", #c]\n---\nx", "f").Tags.SetEquals(new[] { "a", "b", "c" }), "inline tag list");
        Check(NoteDocument.Parse("---\ncolor: chartreuse\n---\n", "f").Color == null, "unknown colour ignored");
        Check(NoteDocument.Parse("a\r\n- [ ] b\r\n", "f").Lines[1].Text == "b", "CRLF handled");
    }

    static void Edits()
    {
        var t = "# A\n- [ ] one\n  - [x] two\n";
        var t2 = NoteDocument.ToggleTask(t, 1);
        Check(t2 == "# A\n- [x] one\n  - [x] two\n", "tick task");
        Check(NoteDocument.ToggleTask(t2, 2) == "# A\n- [x] one\n  - [ ] two\n", "untick nested task");
        Throws<NoteConflictException>(() => NoteDocument.ToggleTask(t, 0), "refuses to tick a non-task line");
        Check(NoteDocument.ToggleTask("- [ ] a\r\n", 0) == "- [x] a\r\n", "keeps CRLF");

        Check(NoteDocument.SetMeta("body", "color", "blue") == "---\ncolor: blue\n---\nbody", "adds front matter");
        var fm = "---\ncolor: blue\ntags:\n  - a\n---\nbody";
        Check(NoteDocument.SetMeta(fm, "color", "green") == "---\ncolor: green\ntags:\n  - a\n---\nbody", "replaces a key");
        Check(NoteDocument.SetMeta(fm, "tags", "[x]") == "---\ncolor: blue\ntags: [x]\n---\nbody", "replaces a YAML list key");
        Check(NoteDocument.SetMeta(fm, "ontop", "true") == "---\ncolor: blue\ntags:\n  - a\nontop: true\n---\nbody", "adds a key");
        Check(NoteDocument.SetMeta("---\ncolor: blue\n---\nbody", "color", null) == "body", "removing the last key removes the front matter");
        Check(NoteDocument.SetMeta("body", "color", null) == "body", "removing a missing key is a no-op");

        Check(NoteDocument.WithBody("---\na: 1\n---\nold", "new") == "---\na: 1\n---\nnew", "body replaced, front matter kept");
        Check(NoteDocument.WithBody("old", "new") == "new", "body replaced without front matter");

        var c = NoteDocument.FromCapture("Ask IT about room\n- [ ] email", "orange", new[] { "jmc" }, out var title);
        Check(title == "Ask IT about room", "capture title from first line");
        Check(c == "---\ncolor: orange\ntags: [jmc]\n---\n# Ask IT about room\n- [ ] email\n", "capture text");
        NoteDocument.FromCapture("# Already a heading", null, null, out var t3);
        Check(t3 == "Already a heading", "capture keeps an existing heading");
        Check(FileNames.Clean("a/b:c?*") == "abc" && FileNames.Clean("  ") == "Note", "file names cleaned");
    }

    static void Files(string root)
    {
        var path = SafeFile.CreateNew(root, "Task note", "- [ ] A\n- [ ] B\n");
        var second = SafeFile.CreateNew(root, "Task note", "x");
        Check(Path.GetFileName(second) == "Task note 2.md", "CreateNew never overwrites");
        var rev = TextFile.Read(path).Revision;
        File.WriteAllText(path, "- [ ] inserted\n- [ ] A\n- [ ] B\n");
        Throws<NoteConflictException>(() => SafeFile.Update(path, rev, s => NoteDocument.ToggleTask(s, 1)), "stale revision is refused");
        Check(!File.ReadAllText(path).Contains("[x]"), "nothing ticked after a refused edit");
        rev = TextFile.Read(path).Revision;
        var newRev = SafeFile.Update(path, rev, s => NoteDocument.ToggleTask(s, 2));
        Check(File.ReadAllText(path).EndsWith("- [x] B\n"), "current revision ticks the right task");
        Check(newRev == TextFile.Read(path).Revision, "Update returns the new revision");
        Check(Directory.GetFiles(Path.Combine(root, SafeFile.RecoveryFolder), "*.bak").Length == 1, "previous version kept for recovery");

        var bom = Path.Combine(root, "bom.md");
        File.WriteAllBytes(bom, new byte[] { 0xEF, 0xBB, 0xBF }.Concat(System.Text.Encoding.UTF8.GetBytes("- [ ] é")).ToArray());
        SafeFile.Update(bom, null!, s => NoteDocument.ToggleTask(s, 0));
        var bytes = File.ReadAllBytes(bom);
        Check(bytes[0] == 0xEF && System.Text.Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3) == "- [x] é", "keeps the UTF-8 BOM and text");

        var moved = SafeFile.MoveToRecovery(second);
        Check(!File.Exists(second) && File.Exists(moved), "delete moves to recovery");
    }

    static void Store(string root)
    {
        var dir = Path.Combine(root, "store");
        Directory.CreateDirectory(Path.Combine(dir, "Teaching"));
        Directory.CreateDirectory(Path.Combine(dir, "Templates"));
        Directory.CreateDirectory(Path.Combine(dir, ".obsidian"));
        File.WriteAllText(Path.Combine(dir, "a.md"), "# A");
        File.WriteAllText(Path.Combine(dir, "Teaching", "b.md"), "# B");
        File.WriteAllText(Path.Combine(dir, "Templates", "t.md"), "# T");
        File.WriteAllText(Path.Combine(dir, ".obsidian", "x.md"), "# X");
        File.WriteAllText(Path.Combine(dir, "readme.txt"), "no");
        using (var s = new NoteStore(dir, true))
        {
            var keys = s.LoadAll().Select(n => n.Key).OrderBy(k => k).ToArray();
            Check(keys.SequenceEqual(new[] { "a.md", "Teaching/b.md" }), "scans notes, skips templates and dot folders");
            Check(s.LoadAll().First(n => n.Key == "Teaching/b.md").Folder == "Teaching", "folder of a note");
            Check(s.IsNotePath(Path.Combine(dir, "Teaching", "c.md")) && !s.IsNotePath(Path.Combine(dir, "Templates", "c.md")), "watcher filter");
            Check(s.PathOf("Teaching/b.md") == Path.GetFullPath(Path.Combine(dir, "Teaching", "b.md")), "key round trip");
            Check(s.FolderNames().SequenceEqual(new[] { "Teaching" }), "folder list");
        }
        using (var s = new NoteStore(dir, false))
            Check(s.LoadAll().Select(n => n.Key).SequenceEqual(new[] { "a.md" }), "top folder only when subfolders are off");
    }

    static void ReminderMaths()
    {
        var now = new DateTime(2026, 12, 5, 10, 0, 0);
        Check(Reminders.Next(new DateTime(2026, 12, 4, 9, 0, 0), "daily", now) == new DateTime(2026, 12, 6, 9, 0, 0), "daily skips past now");
        Check(Reminders.Next(new DateTime(2026, 12, 5, 9, 0, 0), "weekly", now) == new DateTime(2026, 12, 12, 9, 0, 0), "weekly");
        Check(Reminders.Next(new DateTime(2026, 12, 4, 9, 0, 0), "weekdays", now) == new DateTime(2026, 12, 7, 9, 0, 0), "weekdays skip the weekend");
        Check(Reminders.Next(new DateTime(2026, 1, 31, 9, 0, 0), "monthly", new DateTime(2026, 2, 1)) == new DateTime(2026, 2, 28, 9, 0, 0), "monthly clamps to February");
        Check(Reminders.Next(new DateTime(2026, 1, 31, 9, 0, 0), "monthly", new DateTime(2026, 3, 1)) == new DateTime(2026, 3, 31, 9, 0, 0), "monthly returns to the 31st");
        Check(Reminders.Next(now, "", now) == null, "one-off has no next");
        Check(Reminders.NormaliseRepeat("Weekday") == "weekdays" && Reminders.NormaliseRepeat("fortnightly") == "", "repeat names");
        Check(Reminders.IsDue(now.AddMinutes(-1), now) && !Reminders.IsDue(now.AddMinutes(1), now), "due check");
        Check(Reminders.ParseQuick("Send invoice @14:30 please", now, out var c1) == now.Date.AddHours(14.5) && c1 == "Send invoice please", "quick @time today");
        Check(Reminders.ParseQuick("Call @9:00", now, out _) == now.Date.AddDays(1).AddHours(9), "quick @time already passed means tomorrow");
        Check(Reminders.ParseQuick("Call @tomorrow 9:15", now, out var c2) == now.Date.AddDays(1).AddHours(9.25) && c2 == "Call", "quick @tomorrow time");
        Check(Reminders.ParseQuick("@2026-12-11 x", now, out var c3) == new DateTime(2026, 12, 11, 9, 0, 0) && c3 == "x", "quick date defaults to 9:00");
        Check(Reminders.ParseQuick("email me@host.com", now, out var c4) == null && c4 == "email me@host.com", "email addresses ignored");
        Check(Reminders.ParseQuick("at @25:00", now, out _) == null, "bad time ignored");
    }

    static void Attaching()
    {
        Check(AttachRule.Matches("figma", "Figma", "anything"), "app name, any case");
        Check(AttachRule.Matches("app:Figma.exe", "figma", ""), "app: prefix and .exe");
        Check(AttachRule.Matches("title:*DVC262*", "chrome", "DVC262 wireframes - Google Chrome"), "title wildcard");
        Check(!AttachRule.Matches("title:*DVC262*", "chrome", "Inbox"), "title mismatch");
        Check(AttachRule.Matches("notepad|title:*Kinetik*", "code", "Kinetik — Visual Studio Code"), "several rules");
        Check(!AttachRule.Matches("", "x", "y"), "empty rule matches nothing");
        Check(AttachRule.Wildcard("abc", "a?c") && !AttachRule.Wildcard("a.c", "a\\c"), "wildcards escape regex characters");
    }

    static void SnapMaths()
    {
        var work = new Box(0, 0, 1920, 1040);
        var other = new Box(100, 100, 300, 200);
        var s = Snapping.Snap(new Box(408, 110, 300, 200), new[] { other }, work, 12, 0);
        Check(s.X == 400 && s.Y == 100, "snaps beside a note and lines up tops");
        var g = Snapping.Snap(new Box(412, 300, 300, 200), new[] { other }, work, 12, 8);
        Check(g.X == 408, "snap keeps the gap");
        var e = Snapping.Snap(new Box(6, 1035 - 200, 300, 200), new Box[0], work, 12);
        Check(e.X == 0 && e.Bottom == 1040, "snaps to screen edges");
        var far = Snapping.Snap(new Box(700, 700, 300, 200), new[] { other }, work, 12);
        Check(far.X == 700 && far.Y == 700, "no snap when far away");
        Check(Snapping.Touching(other, new Box(400, 150, 300, 200)) && !Snapping.Touching(other, new Box(420, 150, 300, 200)), "touching");
        var spot = Snapping.FreeSpot(new[] { new Box(24, 24, 300, 200) }, work, 300, 200);
        Check(!spot.Overlaps(new Box(24, 24, 300, 200), 8), "free spot avoids existing notes");
    }

    static void Settings(string root)
    {
        var path = Path.Combine(root, "cfg", "layout.json");
        var layout = new Layout();
        var p = layout.For("a.md", true);
        p.X = 10;
        p.Edge = "left";
        var q = layout.For("b.md", false);
        Json.Save(path, layout);
        var back = Json.LoadOrNew<Layout>(path);
        Check(back.Notes["a.md"].X == 10 && back.Notes["a.md"].Edge == "left" && back.Notes["b.md"].Edge == "" && double.IsNaN(back.Notes["b.md"].X) && back.Notes["b.md"].Number == 2 && back.NextNumber == 3, "layout round trip with NaN");
        Check(back.Notes.ContainsKey("A.MD"), "layout keys ignore case");
        back.Rename("a.md", "c.md");
        Check(back.Notes.ContainsKey("c.md") && !back.Notes.ContainsKey("a.md"), "rename keeps the place");
        File.WriteAllText(path, "{ broken");
        Check(Json.LoadOrNew<Layout>(path).Notes.Count == 0 && Directory.GetFiles(Path.GetDirectoryName(path)!, "*.unreadable-*").Length == 1, "unreadable file is kept aside");
        var sd = NoteDocument.Parse("---\ncolor: \"#12AB34\"\nbg: teal\nfont: Georgia\n---\n# T\n", "T");
        Check(sd.Color == "#12ab34" && sd.Bg == "teal" && sd.Font == "Georgia", "colour, background and font parse");
        Check(NoteDocument.Parse("---\ncolor: nope\nbg: nope\n---\nx", "T").Color == null, "bad colours ignored");
        var st = new AppSettings { Theme = "Neon", SnapDistance = 500, DefaultColour = "nope" };
        st.Sanitize();
        Check(st.Theme == "Runner dark" && st.SnapDistance == 60 && st.DefaultColour == "white", "settings sanitised");
    }
}
