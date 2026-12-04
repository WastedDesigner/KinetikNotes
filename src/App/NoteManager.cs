using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using KinetikNotes.Core;
using Microsoft.Win32;

namespace KinetikNotes
{
    /// <summary>
    /// Runs the app: the notes folder, a window per note on the desktop, reminders, attached notes,
    /// the tray icon and hotkeys. Everything here runs on the UI thread.
    /// </summary>
    public sealed class NoteManager : IDisposable
    {
        public AppSettings Settings { get; private set; }
        public Layout Layout { get; private set; } = new Layout();
        NoteStore store = null!;
        readonly Dictionary<string, NoteFile> notes = new Dictionary<string, NoteFile>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, NoteWindow> windows = new Dictionary<string, NoteWindow>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, ReminderToast> toasts = new Dictionary<string, ReminderToast>(StringComparer.OrdinalIgnoreCase);
        readonly Dispatcher ui = Application.Current.Dispatcher;
        LibraryWindow? library;
        QuickCaptureWindow? capture;
        Tray? tray;
        Hotkeys? hotkeys;
        readonly DispatcherTimer reminderTimer, layoutTimer, titleTimer;
        IntPtr fgHook;
        Native.WinEventDelegate? fgProc;
        bool allHidden;
        public string ForegroundProcess { get; private set; } = "";
        public string ForegroundTitle { get; private set; } = "";

        public event Action? NotesChanged;

        const int HotkeyShowHide = 1, HotkeyQuick = 2, HotkeyLibrary = 3;

        public NoteManager(AppSettings settings)
        {
            Settings = settings;
            reminderTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            reminderTimer.Tick += (s, e) => CheckReminders();
            layoutTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            layoutTimer.Tick += (s, e) => { layoutTimer.Stop(); SaveLayout(); };
            titleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            titleTimer.Tick += (s, e) => PollForegroundTitle();
        }

        // ------------------------------------------------------------------ start and stop

        public void Start()
        {
            OpenFolder();
            tray = new Tray("Kinetik Notes", ToggleAll, BuildTrayMenu);
            hotkeys = new Hotkeys();
            hotkeys.Pressed += OnHotkey;
            RegisterHotkeys();
            fgProc = OnForeground;
            fgHook = Native.HookForeground(fgProc);
            reminderTimer.Start();
            CheckReminders();
            UpdateTitlePolling();
        }

        static string LayoutPathFor(string folder)
        {
            var hash = TextFile.Hash(Encoding.UTF8.GetBytes(Path.GetFullPath(folder).TrimEnd('\\', '/').ToUpperInvariant())).Substring(0, 12);
            return Path.Combine(App.DataFolder, "layout-" + hash + ".json");
        }

        void OpenFolder()
        {
            Layout = Json.LoadOrNew<Layout>(LayoutPathFor(Settings.Folder));
            Layout.Folder = Settings.Folder;
            bool firstRun = Layout.Notes.Count == 0;
            store = new NoteStore(Settings.Folder, Settings.Subfolders);
            int shown = 0;
            foreach (var n in store.LoadAll().OrderByDescending(n => n.Doc.Pinned).ThenByDescending(n => n.Modified))
            {
                notes[n.Key] = n;
                var place = Layout.For(n.Key, !firstRun || shown < 12);
                if (place.Visible) shown++;
            }
            foreach (var key in Layout.Notes.Keys.Where(k => !notes.ContainsKey(k)).ToList()) Layout.Notes.Remove(key);
            foreach (var n in notes.Values.OrderBy(n => Layout.For(n.Key, false).Number)) UpdateVisibility(n.Key);
            store.Changed += keys => ui.BeginInvoke(new Action(() => ApplyChanges(keys)));
            store.Watch();
            SaveLayoutSoon();
            NotesChanged?.Invoke();
        }

        void CloseFolder()
        {
            SaveLayout();
            foreach (var w in windows.Values.ToList()) w.CloseForGood();
            windows.Clear();
            foreach (var t in toasts.Values.ToList()) t.SafeClose();
            toasts.Clear();
            notes.Clear();
            store?.Dispose();
        }

        public void Dispose()
        {
            foreach (var w in windows.Values) w.FlushEdits();
            CloseFolder();
            reminderTimer.Stop(); titleTimer.Stop();
            if (fgHook != IntPtr.Zero) Native.UnhookWinEvent(fgHook);
            hotkeys?.Dispose();
            tray?.Dispose();
        }

        // ------------------------------------------------------------------ notes

        public IReadOnlyCollection<NoteFile> Notes => notes.Values;
        public NoteFile? Get(string key) => notes.TryGetValue(key, out var n) ? n : null;
        public NotePlace Place(string key) => Layout.For(key, false);
        public string Root => store.Root;
        public IEnumerable<string> Folders => store.FolderNames();
        public bool IsShown(string key) => windows.TryGetValue(key, out var w) && w.IsVisible;
        public bool IsDue(string key) => toasts.ContainsKey(key);
        internal IEnumerable<NoteWindow> OpenWindows => windows.Values;
        internal NoteWindow? WindowFor(string key) => windows.TryGetValue(key, out var w) ? w : null;

        void ApplyChanges(IReadOnlyCollection<string> keys)
        {
            IEnumerable<string> todo = keys;
            if (keys.Contains("*")) todo = notes.Keys.Concat(store.Files().Select(store.KeyOf)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var added = new List<NoteFile>();
            var removed = new List<NoteFile>();
            foreach (var key in todo)
            {
                var path = store.PathOf(key);
                if (File.Exists(path))
                {
                    var n = store.Load(path);
                    if (n == null) continue;
                    if (notes.ContainsKey(key)) { notes[key] = n; if (windows.TryGetValue(key, out var w)) w.Refresh(n); UpdateVisibility(key); }
                    else added.Add(n);
                }
                else if (notes.TryGetValue(key, out var old)) { notes.Remove(key); removed.Add(old); }
            }
            foreach (var a in added)
            {
                notes[a.Key] = a;
                var renamedFrom = removed.FirstOrDefault(r => r.Revision == a.Revision);
                if (renamedFrom != null)
                {
                    removed.Remove(renamedFrom);
                    Layout.Rename(renamedFrom.Key, a.Key);
                    if (windows.Remove(renamedFrom.Key, out var w)) { windows[a.Key] = w; w.Refresh(a); }
                    if (toasts.Remove(renamedFrom.Key, out var t)) toasts[a.Key] = t;
                }
                else Layout.For(a.Key, windows.Count < 24);
                UpdateVisibility(a.Key);
            }
            foreach (var r in removed)
            {
                if (windows.Remove(r.Key, out var w)) w.CloseForGood();
                if (toasts.Remove(r.Key, out var t)) t.SafeClose();
                Layout.Notes.Remove(r.Key);
            }
            SaveLayoutSoon();
            UpdateTitlePolling();
            NotesChanged?.Invoke();
        }

        public void Reload(string key)
        {
            var n = store.Load(store.PathOf(key));
            if (n == null) return;
            notes[key] = n;
            if (windows.TryGetValue(key, out var w)) w.Refresh(n);
            UpdateVisibility(key);
            UpdateTitlePolling();
            NotesChanged?.Invoke();
        }

        /// <summary>Changes a note's file. A conflict with another editor is reported and the note refreshed.</summary>
        public bool Edit(string key, Func<string, string> edit)
        {
            var n = Get(key);
            if (n == null) return false;
            try
            {
                SafeFile.Update(n.Path, n.Revision, edit);
                Reload(key);
                return true;
            }
            catch (NoteConflictException ex) { Reload(key); Notify(ex.Message + " The note has been refreshed; try again."); }
            catch (IOException ex) { Notify(ex.Message); }
            catch (UnauthorizedAccessException ex) { Notify(ex.Message); }
            return false;
        }

        public bool SetMeta(string key, string name, string? value) => Edit(key, t => NoteDocument.SetMeta(t, name, value));
        public bool ToggleTask(string key, int line) => Edit(key, t => NoteDocument.ToggleTask(t, line));

        /// <summary>Saves an edited body. Throws NoteConflictException if the file changed since <paramref name="revision"/>.</summary>
        public string SaveBody(string key, string revision, string body)
        {
            var n = Get(key) ?? throw new IOException("The note no longer exists.");
            var rev = SafeFile.Update(n.Path, revision, t => NoteDocument.WithBody(t, body));
            var fresh = store.Load(n.Path);
            if (fresh != null) { notes[key] = fresh; NotesChanged?.Invoke(); }
            return rev;
        }

        /// <summary>Keeps the text from an edit that clashed with another editor as its own note, so nothing is lost.</summary>
        public void SaveConflictCopy(string key, string body)
        {
            var n = Get(key);
            if (n == null) return;
            var path = SafeFile.CreateNew(Path.GetDirectoryName(n.Path)!, NoteDocument.StemOf(n.Path) + " (my edit " + DateTime.Now.ToString("HHmm") + ")", body);
            Notify("Another app changed “" + n.Doc.Title + "” while you were editing. Your version was saved as " + Path.GetFileName(path) + ".");
        }

        public string? NewNote(string? text = null, string? folder = null, bool edit = true, bool show = true)
        {
            var dir = string.IsNullOrEmpty(folder) ? store.Root : Path.Combine(store.Root, folder);
            text ??= Settings.Template;
            if (Settings.DefaultColour != "white" && !text.StartsWith("---")) text = NoteDocument.SetMeta(text, "color", Settings.DefaultColour);
            var title = NoteDocument.Parse(text, "New note").Title;
            string path;
            try { path = SafeFile.CreateNew(dir, title == "New note" ? "New note" : title, text); }
            catch (IOException ex) { Notify(ex.Message); return null; }
            var n = store.Load(path);
            if (n == null) return null;
            notes[n.Key] = n;
            var place = Layout.For(n.Key, show);
            place.Visible = show;
            UpdateVisibility(n.Key);
            if (show && windows.TryGetValue(n.Key, out var w))
            {
                w.Activate();
                if (edit) w.BeginEdit(true);
            }
            SaveLayoutSoon();
            NotesChanged?.Invoke();
            return n.Key;
        }

        public void Delete(string key)
        {
            var n = Get(key);
            if (n == null) return;
            try
            {
                if (windows.TryGetValue(key, out var w)) w.FlushEdits();
                SafeFile.MoveToRecovery(n.Path);
            }
            catch (IOException ex) { Notify(ex.Message); return; }
            if (windows.Remove(key, out var win)) win.CloseForGood();
            if (toasts.Remove(key, out var t)) t.SafeClose();
            notes.Remove(key);
            Layout.Notes.Remove(key);
            SaveLayoutSoon();
            NotesChanged?.Invoke();
        }

        public void Duplicate(string key)
        {
            var n = Get(key);
            if (n == null) return;
            NewNote(n.Text, n.Folder, edit: false);
        }

        public void OpenExternally(string key)
        {
            var n = Get(key);
            if (n != null) Shell(n.Path);
        }

        public void ShowInExplorer(string key)
        {
            var n = Get(key);
            if (n != null) Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + n.Path + "\"") { UseShellExecute = true });
        }

        public static void Shell(string target)
        {
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception ex) { MessageBox.Show(ex.Message, "Kinetik Notes"); }
        }

        public void Notify(string message) => MessageBox.Show(message, "Kinetik Notes", MessageBoxButton.OK, MessageBoxImage.Information);

        // ------------------------------------------------------------------ windows on the desktop

        public void SetVisible(string key, bool visible)
        {
            Place(key).Visible = visible;
            if (visible) allHidden = false;
            UpdateVisibility(key);
            if (visible && windows.TryGetValue(key, out var w)) w.Activate();
            SaveLayoutSoon();
            NotesChanged?.Invoke();
        }

        /// <summary>Shows or hides a note's window to match its settings, reminder and attachment.</summary>
        public void UpdateVisibility(string key)
        {
            var n = Get(key);
            if (n == null) return;
            var place = Place(key);
            bool due = IsDue(key);
            bool hiddenUntilReminder = n.Doc.HideUntilReminder && n.Doc.Remind.HasValue && n.Doc.Remind.Value > DateTime.Now;
            bool attachOk = n.Doc.Attach.Length == 0 || AttachRule.Matches(n.Doc.Attach, ForegroundProcess, ForegroundTitle)
                            || (windows.TryGetValue(key, out var cur) && (cur.IsActive || cur.IsEditing));
            bool want = due || (!allHidden && place.Visible && !hiddenUntilReminder && attachOk);
            if (want)
            {
                bool fresh = false;
                if (!windows.TryGetValue(key, out var w))
                {
                    w = new NoteWindow(this, n);
                    windows[key] = w;
                    fresh = PlaceWindow(w, place);
                }
                w.Topmost = n.Doc.OnTop || n.Doc.Attach.Length > 0 || due || place.Edge.Length > 0;
                if (!w.IsVisible) w.Show();
                if (fresh) FindSpot(w, place);
            }
            else if (windows.TryGetValue(key, out var w) && w.IsVisible && !w.IsEditing) w.Hide();
        }

        /// <summary>Sizes and places a new window. Returns true when it has no saved spot yet (see FindSpot).</summary>
        bool PlaceWindow(NoteWindow w, NotePlace place)
        {
            if (place.Edge.Length > 0 && !double.IsNaN(place.X) && !double.IsNaN(place.Y)) { w.Left = place.X; w.Top = place.Y; return false; } // pinned: placed on Loaded
            w.Width = Math.Max(NoteWindow.MinCardWidth, place.W) + NoteWindow.Inset2;
            if (place.H > 0) { w.SizeToContent = SizeToContent.Manual; w.Height = place.H + NoteWindow.Inset2; }
            var virt = new Box(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            bool onScreen = !double.IsNaN(place.X) && !double.IsNaN(place.Y) && new Box(place.X, place.Y, place.W, 60).Overlaps(virt, -40);
            if (onScreen) { w.Left = place.X - NoteWindow.Inset; w.Top = place.Y - NoteWindow.Inset; return false; }
            // Shown off screen first, so its real height is known before choosing a free spot.
            w.Left = virt.X - 10000; w.Top = virt.Y - 10000;
            return true;
        }

        void FindSpot(NoteWindow w, NotePlace place)
        {
            w.UpdateLayout();
            var work = SystemParameters.WorkArea;
            var card = w.CardBox;
            var key = windows.FirstOrDefault(kv => kv.Value == w).Key;
            var spot = Snapping.FreeSpot(CardBoxes(key).Where(b => b.X > -5000), new Box(work.X, work.Y, work.Width, work.Height), card.W, card.H, 32);
            place.X = spot.X; place.Y = spot.Y;
            w.Left = place.X - NoteWindow.Inset; w.Top = place.Y - NoteWindow.Inset;
            SaveLayoutSoon();
        }

        /// <summary>The visible cards (without their shadow margin), except the given note's group.</summary>
        public IEnumerable<Box> CardBoxes(string? exceptKey)
        {
            var group = exceptKey != null ? Place(exceptKey).Group : "";
            foreach (var kv in windows)
            {
                if (!kv.Value.IsVisible || kv.Value.IsDocked || kv.Key.Equals(exceptKey, StringComparison.OrdinalIgnoreCase)) continue;
                if (group.Length > 0 && Place(kv.Key).Group == group) continue;
                yield return kv.Value.CardBox;
            }
        }

        public void WindowMoved(string key, NoteWindow w, double dx, double dy, bool done)
        {
            var place = Place(key);
            var box = w.CardBox;
            place.X = box.X; place.Y = box.Y;
            if (place.Group.Length > 0 && (dx != 0 || dy != 0))
                foreach (var kv in windows)
                    if (kv.Value != w && Place(kv.Key).Group == place.Group && kv.Value.IsVisible && !kv.Value.IsDocked)
                    {
                        kv.Value.Left += dx; kv.Value.Top += dy;
                        var p = Place(kv.Key); p.X += dx; p.Y += dy;
                    }
            if (done) SaveLayoutSoon();
        }

        public void WindowResized(string key, NoteWindow w, bool manualHeight)
        {
            var place = Place(key);
            var box = w.CardBox;
            place.W = box.W;
            place.H = manualHeight ? box.H : 0;
            SaveLayoutSoon();
        }

        public void GroupTouching(string key)
        {
            if (!windows.ContainsKey(key)) return;
            var group = Place(key).Group.Length > 0 ? Place(key).Group : Guid.NewGuid().ToString("N").Substring(0, 8);
            var members = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { key };
            var queue = new Queue<string>(); queue.Enqueue(key);
            while (queue.Count > 0)
            {
                var k = queue.Dequeue();
                var box = windows[k].CardBox;
                foreach (var kv in windows)
                    if (kv.Value.IsVisible && !kv.Value.IsDocked && !members.Contains(kv.Key) && Snapping.Touching(box, kv.Value.CardBox, 3)) { members.Add(kv.Key); queue.Enqueue(kv.Key); }
            }
            if (members.Count < 2) { Notify("Snap another note against this one first, edge to edge, then group them."); return; }
            foreach (var k in members) Place(k).Group = group;
            foreach (var k in members) if (windows.TryGetValue(k, out var w)) w.RefreshChrome();
            SaveLayoutSoon();
        }

        public void Ungroup(string key)
        {
            var group = Place(key).Group;
            if (group.Length == 0) return;
            foreach (var kv in Layout.Notes.Where(p => p.Value.Group == group).ToList())
            {
                kv.Value.Group = "";
                if (windows.TryGetValue(kv.Key, out var w)) w.RefreshChrome();
            }
            SaveLayoutSoon();
        }

        public int GroupSize(string key)
        {
            var g = Place(key).Group;
            return g.Length == 0 ? 0 : Layout.Notes.Values.Count(p => p.Group == g);
        }

        public void ToggleAll()
        {
            allHidden = !allHidden && windows.Values.Any(w => w.IsVisible);
            foreach (var key in notes.Keys.ToList()) UpdateVisibility(key);
            if (!allHidden) foreach (var w in windows.Values.Where(w => w.IsVisible)) w.Activate();
        }

        public void ShowEveryNote()
        {
            allHidden = false;
            foreach (var key in notes.Keys.ToList()) { Place(key).Visible = true; UpdateVisibility(key); }
            SaveLayoutSoon();
            NotesChanged?.Invoke();
        }

        public void Focus(string key)
        {
            SetVisible(key, true);
            if (windows.TryGetValue(key, out var w)) { if (!w.IsVisible) w.Show(); w.Activate(); w.Reveal(); w.Flash(); }
        }

        public void SaveLayoutSoon() { layoutTimer.Stop(); layoutTimer.Start(); }

        void SaveLayout()
        {
            try { Json.Save(LayoutPathFor(Settings.Folder), Layout); }
            catch (IOException ex) { App.Log(ex); }
            catch (UnauthorizedAccessException ex) { App.Log(ex); }
        }

        // ------------------------------------------------------------------ attached notes

        void OnForeground(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            if (hwnd == IntPtr.Zero || Native.IsOwnWindow(hwnd)) return;
            ForegroundProcess = Native.ProcessName(hwnd);
            ForegroundTitle = Native.WindowTitle(hwnd);
            RefreshAttached();
        }

        // Browsers change their title when you switch tab, without changing the foreground window.
        void PollForegroundTitle()
        {
            var h = Native.GetForegroundWindow();
            if (h == IntPtr.Zero || Native.IsOwnWindow(h)) return;
            var title = Native.WindowTitle(h);
            if (title == ForegroundTitle) return;
            ForegroundTitle = title;
            ForegroundProcess = Native.ProcessName(h);
            RefreshAttached();
        }

        void RefreshAttached()
        {
            foreach (var n in notes.Values.Where(n => n.Doc.Attach.Length > 0).ToList()) UpdateVisibility(n.Key);
        }

        void UpdateTitlePolling()
        {
            bool any = notes.Values.Any(n => n.Doc.Attach.Length > 0);
            if (any && !titleTimer.IsEnabled) titleTimer.Start();
            else if (!any && titleTimer.IsEnabled) titleTimer.Stop();
        }

        public void Attach(string key, string? rule)
        {
            SetMeta(key, "attach", string.IsNullOrWhiteSpace(rule) ? null : "\"" + rule.Trim().Replace("\"", "") + "\"");
            UpdateTitlePolling();
        }

        // ------------------------------------------------------------------ reminders

        void CheckReminders()
        {
            var now = DateTime.Now;
            foreach (var n in notes.Values.ToList())
            {
                if (n.Doc.Remind.HasValue && n.Doc.Remind.Value <= now && !toasts.ContainsKey(n.Key)) Fire(n);
                else if (n.Doc.HideUntilReminder) UpdateVisibility(n.Key);
            }
        }

        void Fire(NoteFile n)
        {
            var toast = new ReminderToast(this, n.Key, n.Doc.Title, n.Doc.Preview(120), n.Doc.Remind!.Value);
            toasts[n.Key] = toast;
            toast.Show();
            PositionToasts();
            UpdateVisibility(n.Key);
            if (windows.TryGetValue(n.Key, out var w)) w.RefreshChrome();
            try { System.Media.SystemSounds.Asterisk.Play(); } catch (InvalidOperationException) { }
            NotesChanged?.Invoke();
        }

        void PositionToasts()
        {
            var work = SystemParameters.WorkArea;
            double y = work.Bottom - 16;
            foreach (var t in toasts.Values)
            {
                t.UpdateLayout();
                double h = t.ActualHeight > 0 ? t.ActualHeight : 230;
                y -= h;
                t.Left = work.Right - t.Width - 16;
                t.Top = y;
                y -= 8;
            }
        }

        void CloseToast(string key)
        {
            if (toasts.Remove(key, out var t)) t.SafeClose();
            PositionToasts();
            if (windows.TryGetValue(key, out var w)) w.RefreshChrome();
            UpdateVisibility(key);
            NotesChanged?.Invoke();
        }

        public void CompleteReminder(string key)
        {
            var n = Get(key);
            if (n == null) { CloseToast(key); return; }
            var next = n.Doc.Remind.HasValue ? Reminders.Next(n.Doc.Remind.Value, n.Doc.Repeat, DateTime.Now) : null;
            Edit(key, t =>
            {
                t = NoteDocument.SetMeta(t, "remind", next.HasValue ? NoteDocument.FormatDateTime(next.Value) : null);
                if (!next.HasValue) { t = NoteDocument.SetMeta(t, "repeat", null); t = NoteDocument.SetMeta(t, "hideuntilremind", null); }
                return t;
            });
            CloseToast(key);
        }

        public void Snooze(string key, DateTime until)
        {
            SetMeta(key, "remind", NoteDocument.FormatDateTime(until));
            CloseToast(key);
        }

        public void SetReminder(string key, DateTime? when, string repeat, bool hideUntil)
        {
            Edit(key, t =>
            {
                t = NoteDocument.SetMeta(t, "remind", when.HasValue ? NoteDocument.FormatDateTime(when.Value) : null);
                t = NoteDocument.SetMeta(t, "repeat", when.HasValue && repeat.Length > 0 ? repeat : null);
                t = NoteDocument.SetMeta(t, "hideuntilremind", when.HasValue && hideUntil ? "true" : null);
                return t;
            });
            if (toasts.ContainsKey(key)) CloseToast(key);
            CheckReminders();
        }

        // ------------------------------------------------------------------ library, quick note, settings

        public void ShowLibrary(string? select = null, bool settingsPage = false)
        {
            if (library == null)
            {
                library = new LibraryWindow(this);
                library.Closed += (s, e) => library = null;
            }
            library.Show();
            if (library.WindowState == WindowState.Minimized) library.WindowState = WindowState.Normal;
            library.Activate();
            if (settingsPage) library.ShowSettings();
            else if (select != null) library.Select(select);
        }

        public void QuickNote()
        {
            if (capture == null)
            {
                capture = new QuickCaptureWindow(this);
                capture.Closed += (s, e) => capture = null;
            }
            capture.Show();
            capture.Activate();
            capture.FocusText();
        }

        /// <summary>Saves a quick note: the first line is the title, "@14:30" sets a reminder.</summary>
        public void SaveCapture(string typed, string? colour, string? folder, bool pin)
        {
            var when = Reminders.ParseQuick(typed, DateTime.Now, out var cleaned);
            var text = NoteDocument.FromCapture(cleaned, colour, null, out _);
            if (when.HasValue) text = NoteDocument.SetMeta(text, "remind", NoteDocument.FormatDateTime(when.Value));
            NewNote(text, folder, edit: false, show: pin);
        }

        public void ApplySettings(AppSettings s, bool folderChanged)
        {
            s.Sanitize();
            Settings = s;
            Json.Save(App.SettingsPath, s);
            Themes.Apply(s.Theme);
            RegisterHotkeys();
            SetStartup(s.StartWithWindows);
            if (folderChanged)
            {
                CloseFolder();
                OpenFolder();
            }
            else foreach (var w in windows.Values) w.Restyle();
        }

        void RegisterHotkeys()
        {
            if (hotkeys == null) return;
            var failed = new List<string>();
            uint ca = Native.MOD_CONTROL | Native.MOD_ALT;
            if (Settings.ShowHideHotkey) { if (!hotkeys.Register(HotkeyShowHide, ca, 0x4E)) failed.Add("Ctrl+Alt+N"); } else hotkeys.Unregister(HotkeyShowHide);
            if (Settings.QuickNoteHotkey) { if (!hotkeys.Register(HotkeyQuick, ca, 0x20)) failed.Add("Ctrl+Alt+Space"); } else hotkeys.Unregister(HotkeyQuick);
            if (Settings.LibraryHotkey) { if (!hotkeys.Register(HotkeyLibrary, ca, 0x4C)) failed.Add("Ctrl+Alt+L"); } else hotkeys.Unregister(HotkeyLibrary);
            if (tray != null) tray.Text = failed.Count == 0 ? "Kinetik Notes " + App.Version : "Kinetik Notes: " + string.Join(", ", failed) + " in use";
        }

        void OnHotkey(int id)
        {
            if (id == HotkeyShowHide) ToggleAll();
            else if (id == HotkeyQuick) QuickNote();
            else if (id == HotkeyLibrary) ShowLibrary();
        }

        static void SetStartup(bool on)
        {
            if (App.SelfTesting) return;
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    if (on && Environment.ProcessPath != null) k.SetValue("Kinetik Notes", "\"" + Environment.ProcessPath + "\"");
                    else if (k.GetValue("Kinetik Notes") != null) k.DeleteValue("Kinetik Notes");
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (System.Security.SecurityException) { }
        }

        ContextMenu BuildTrayMenu()
        {
            var m = new ContextMenu();
            m.Items.Add(Menus.Item("New note", () => NewNote()));
            m.Items.Add(Menus.Item("Quick note", QuickNote, Settings.QuickNoteHotkey ? "Ctrl+Alt+Space" : ""));
            m.Items.Add(Menus.Item("Notes library", () => ShowLibrary(), Settings.LibraryHotkey ? "Ctrl+Alt+L" : ""));
            m.Items.Add(new Separator());
            m.Items.Add(Menus.Item(allHidden ? "Show notes" : "Hide notes", ToggleAll, Settings.ShowHideHotkey ? "Ctrl+Alt+N" : ""));
            m.Items.Add(Menus.Item("Show every note", ShowEveryNote));
            m.Items.Add(Menus.Item("Open notes folder", () => Shell(store.Root)));
            m.Items.Add(new Separator());
            m.Items.Add(Menus.Item("Settings", () => ShowLibrary(settingsPage: true)));
            m.Items.Add(Menus.Item("Quit Kinetik Notes", () => Application.Current.Shutdown()));
            return m;
        }
    }

    static class Menus
    {
        public static MenuItem Item(string header, Action click, string gesture = "", bool isChecked = false, bool enabled = true)
        {
            var mi = new MenuItem { Header = header, InputGestureText = gesture, IsChecked = isChecked, IsEnabled = enabled };
            mi.Click += (s, e) => click();
            return mi;
        }
    }
}
