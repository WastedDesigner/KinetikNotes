using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KinetikNotes.Core;

namespace KinetikNotes
{
    /// <summary>
    /// "KinetikNotes.exe --self-test &lt;scratch folder&gt;": a developer check. Makes sample notes in the scratch folder,
    /// opens every kind of window, saves screenshots to &lt;scratch&gt;\shots, exercises editing and ticking, then quits
    /// with exit code 0 (or 1 and selftest.log on failure). It never touches your real notes or settings.
    /// </summary>
    static class SelfTest
    {
        static string root = "";
        static string LogPath => Path.Combine(root, "selftest.log");
        static string Shots => Path.Combine(root, "shots");

        public static void Prepare(string dir)
        {
            root = Path.GetFullPath(dir);
            var notes = Path.Combine(root, "notes");
            Directory.CreateDirectory(notes);
            Directory.CreateDirectory(Path.Combine(notes, "Teaching"));
            Directory.CreateDirectory(Shots);
            File.WriteAllText(Path.Combine(notes, "Week 50.md"), "---\ncolor: white\n---\n# Week 50 · Teaching\n\n- [x] Mark ICTPRG302 module 3\n- [ ] Upload DVC262 week 9 slides\n- [ ] Validation notes for BSBXT301\n  - [ ] Attach mapping sheet\n- [ ] Book room for Thursday #chisholm\n");
            File.WriteAllText(Path.Combine(notes, "Send invoice.md"), "---\ncolor: yellow\nremind: " + NoteDocument.FormatDateTime(DateTime.Now.AddMinutes(-2)) + "\nrepeat: weekly\n---\n# Send JMC invoice\n\nExport this week's timesheet, then email it to accounts.\n");
            File.WriteAllText(Path.Combine(notes, "Must have.md"), "---\ncolor: orange\nbg: orange\nfont: Georgia\ntags: [kinetik, dev]\n---\n# Must have\n\n- Snap to edges + notes\n- **Markdown** + checklists\n- Paste `screenshots`\n- Tray + hotkeys\n");
            File.WriteAllText(Path.Combine(notes, "Teaching", "DVC262 feedback.md"), "---\ncolor: teal\nfont: Cascadia Mono\nattach: \"title:*Kinetik Notes*\"\nremind: " + NoteDocument.FormatDateTime(DateTime.Now.AddDays(2)) + "\n---\n# DVC262 wireframe feedback\n\n> Group B, common issues\n\n1. Nav labels don't match page titles\n2. Touch targets under 44 px\n3. No empty state for search\n\nSee [the brief](https://example.com) #jmc #feedback\n");
            File.WriteAllText(Path.Combine(notes, "Ideas.md"), "---\ncolor: indigo\nfont: Segoe Print\nontop: true\n---\n# 📋 Assessment due dates this term\n\n- Git sync\n- Local MCP server\n- Browser clipper\n\n```\ncode block\n```\n\n---\n\nPlain paragraph with *italic* and ~~struck~~ text.\n");
            var settings = new AppSettings { Folder = notes, Migrated2x = true, Subfolders = true, ShowHideHotkey = false, QuickNoteHotkey = true, LibraryHotkey = false };
            Json.Save(Path.Combine(root, "data", "settings.json"), settings);
            File.WriteAllText(LogPath, "self-test " + App.Version + " " + DateTime.Now.ToString("s") + "\n");
        }

        static void Log(string line) { try { File.AppendAllText(LogPath, line + "\n"); } catch (IOException) { } }

        public static void Fail(Exception ex)
        {
            Log("FAIL " + ex);
            Application.Current.Shutdown(1);
        }

        static void Check(bool ok, string what)
        {
            Log((ok ? "ok   " : "FAIL ") + what);
            if (!ok) throw new Exception("Self-test check failed: " + what);
        }

        public static async void Run(NoteManager mgr)
        {
            try
            {
                await Task.Delay(2500);
                var windows = mgr.OpenWindows.Where(w => w.IsVisible).ToList();
                Check(mgr.Notes.Count == 5, "5 notes loaded (" + mgr.Notes.Count + ")");
                Check(windows.Count >= 3, "note windows shown (" + windows.Count + ")");
                Check(mgr.IsDue("Send invoice.md"), "due reminder fired");
                Desktop(mgr, "01-desktop.png");

                mgr.ShowLibrary();
                await Task.Delay(1200);
                Shot(Application.Current.Windows.OfType<LibraryWindow>().First(), "02-library.png", "Bg");
                mgr.ShowLibrary(settingsPage: true);
                await Task.Delay(800);
                Shot(Application.Current.Windows.OfType<LibraryWindow>().First(), "03-settings.png", "Bg");

                mgr.QuickNote();
                await Task.Delay(800);
                var cap = Application.Current.Windows.OfType<QuickCaptureWindow>().First();
                Shot(cap, "04-quick-note.png", "Desktop");
                cap.Close();

                var rd = new ReminderDialog(mgr, "Week 50.md");
                rd.Show(); await Task.Delay(600);
                Shot(rd, "05-reminder.png", "Desktop");
                rd.Close();
                var ad = new AttachDialog(mgr, "Week 50.md");
                ad.Show(); await Task.Delay(600);
                Shot(ad, "06-attach.png", "Desktop");
                ad.Close();
                var toast = Application.Current.Windows.OfType<ReminderToast>().FirstOrDefault();
                Check(toast != null, "reminder pop-up open");
                Shot(toast!, "07-toast.png", "Desktop");

                // Tick a task through the window path and check the file.
                var week = mgr.Get("Week 50.md")!;
                var line = week.Doc.Lines.First(l => l.Kind == LineKind.Task && !l.Done).Source;
                Check(mgr.ToggleTask("Week 50.md", line), "tick a task");
                Check(File.ReadAllText(week.Path).Contains("- [x] Upload DVC262"), "tick written to the file");

                // Edit in place.
                var w = mgr.WindowFor("Must have.md")!;
                w.BeginEdit(false);
                await Task.Delay(600);
                Shot(w, "08-editing.png", "Desktop");
                w.EndEdit();

                mgr.SaveBody("Must have.md", mgr.Get("Must have.md")!.Revision, "# Must have\n\n- Snap to edges + notes\n- **Markdown** + checklists\n- Paste `screenshots`\n- Tray + hotkeys\n- Drop in pictures and files\n");
                Check(File.ReadAllText(mgr.Get("Must have.md")!.Path).Contains("Drop in pictures") && File.ReadAllText(mgr.Get("Must have.md")!.Path).Contains("color: orange"), "save body keeps front matter");

                // Reminder completion moves a weekly reminder on a week.
                mgr.CompleteReminder("Send invoice.md");
                await Task.Delay(300);
                var next = mgr.Get("Send invoice.md")!.Doc.Remind;
                Check(next.HasValue && next.Value > DateTime.Now.AddDays(6), "weekly reminder moved on");
                Check(!mgr.IsDue("Send invoice.md"), "pop-up closed");

                // Quick capture with a reminder.
                mgr.SaveCapture("Ask IT about room 4.12 @tomorrow 9:15\n- [ ] email", "green", "Teaching", true);
                await Task.Delay(500);
                var captured = mgr.Notes.FirstOrDefault(n => n.Doc.Title == "Ask IT about room 4.12");
                Check(captured != null && captured.Folder == "Teaching" && captured.Doc.Remind == DateTime.Today.AddDays(1).AddHours(9.25), "quick note saved with reminder");

                await Task.Delay(800);
                Desktop(mgr, "09-desktop-after.png");

                // Pinning to screen edges: tucked away behind a tab, rolls out on demand, unpins where it shows.
                var pinned = mgr.WindowFor("Ideas.md")!;
                foreach (var where in NoteWindow.Edges)
                {
                    pinned.Dock(where);
                    await Task.Delay(500);
                    // The work area of the screen the note is on (not always the primary one).
                    var sw = System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(pinned).Handle).WorkingArea;
                    var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(pinned);
                    var wa = new Rect(sw.X / dpi.DpiScaleX, sw.Y / dpi.DpiScaleY, sw.Width / dpi.DpiScaleX, sw.Height / dpi.DpiScaleY);
                    bool flush = where switch
                    {
                        "left" => Math.Abs(pinned.Left - wa.Left) < 2,
                        "right" => Math.Abs(pinned.Left + pinned.ActualWidth - wa.Right) < 2,
                        "top" => Math.Abs(pinned.Top - wa.Top) < 2,
                        _ => Math.Abs(pinned.Top + pinned.ActualHeight - wa.Bottom) < 2,
                    };
                    Check(pinned.IsDocked && !pinned.IsExpanded && mgr.Place("Ideas.md").Edge == where && flush, "pinned to the " + where + " edge, tucked away");
                    pinned.Expand(true);
                    await Task.Delay(400);
                    Check(pinned.IsExpanded, "rolls out from the " + where + " edge");
                    Shot(pinned, "10-pinned-" + where + ".png", "Desktop");
                }
                pinned.Undock();
                await Task.Delay(300);
                Check(!pinned.IsDocked && mgr.Place("Ideas.md").Edge == "", "unpinned");
                pinned.Dock("right");
                await Task.Delay(300);

                // Every theme: the desktop and the library.
                var lib = Application.Current.Windows.OfType<LibraryWindow>().First();
                lib.Select("Week 50.md");
                foreach (var theme in Themes.All)
                {
                    var st = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.Text.Json.JsonSerializer.Serialize(mgr.Settings))!;
                    st.Theme = theme.Name;
                    mgr.ApplySettings(st, false);
                    lib.Refresh();
                    await Task.Delay(700);
                    var slug = theme.Name.ToLowerInvariant().Replace(' ', '-');
                    Desktop(mgr, "theme-" + slug + "-desktop.png");
                    Shot(lib, "theme-" + slug + "-library.png", "Bg");
                }
                Check(Themes.Current.Name == "Signal light", "themes applied in turn");
                Log("PASS");
                Application.Current.Shutdown(0);
            }
            catch (Exception ex) { Fail(ex); }
        }

        static void Desktop(NoteManager mgr, string name)
        {
            var ws = mgr.OpenWindows.Where(w => w.IsVisible).ToList();
            if (ws.Count == 0) return;
            double right = ws.Max(w => w.Left + w.ActualWidth) + 40, bottom = ws.Max(w => w.Top + w.ActualHeight) + 40;
            double left = Math.Min(0, ws.Min(w => w.Left)), top = Math.Min(0, ws.Min(w => w.Top));
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle((Brush)Application.Current.FindResource("Desktop"), null, new Rect(0, 0, right - left, bottom - top));
                foreach (var w in ws.OrderBy(w => w.Topmost))
                {
                    var fe = (FrameworkElement)w.Content;
                    dc.PushOpacity(w.Opacity);
                    dc.DrawRectangle(new VisualBrush(fe), null, new Rect(w.Left - left, w.Top - top, fe.ActualWidth, fe.ActualHeight));
                    dc.Pop();
                }
            }
            Save(dv, (int)(right - left), (int)(bottom - top), name);
        }

        static void Shot(Window w, string name, string bg)
        {
            w.UpdateLayout();
            var fe = (FrameworkElement)w.Content;
            int width = (int)Math.Ceiling(fe.ActualWidth), height = (int)Math.Ceiling(fe.ActualHeight);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle((Brush)Application.Current.FindResource(bg), null, new Rect(0, 0, width, height));
                dc.DrawRectangle(new VisualBrush(fe), null, new Rect(0, 0, width, height));
            }
            Save(dv, width, height, name);
        }

        static void Save(Visual v, int width, int height, string name)
        {
            if (width <= 0 || height <= 0) { Log("skip " + name + " (empty)"); return; }
            var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(v);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = File.Create(Path.Combine(Shots, name))) enc.Save(fs);
            Log("shot " + name + " " + width + "x" + height);
        }
    }
}
