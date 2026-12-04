using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using KinetikNotes.Core;
using Microsoft.Win32;

namespace KinetikNotes
{
    public partial class App : Application
    {
        public const string Version = "3.0.0";
        static string? dataOverride;
        public static string DataFolder => dataOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KinetikNotes");
        public static bool SelfTesting { get; private set; }
        public static string SettingsPath => Path.Combine(DataFolder, "settings.json");
        public static string LayoutPath => Path.Combine(DataFolder, "layout.json");

        Mutex? single;
        EventWaitHandle? wake;
        public static NoteManager Manager { get; private set; } = null!;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            if (e.Args.Length >= 2 && e.Args[0] == "--self-test")
            {
                // Developer check: runs a copy against a scratch folder, opens every window, saves screenshots, then quits.
                SelfTesting = true;
                dataOverride = Path.Combine(e.Args[1], "data");
                SelfTest.Prepare(e.Args[1]);
            }
            single = new Mutex(true, SelfTesting ? "KinetikNotes.v3.SelfTest" : "KinetikNotes.v3.Single", out bool first);
            if (!first)
            {
                // Already running: ask that copy to open its library, then leave.
                try { EventWaitHandle.OpenExisting("KinetikNotes.v3.Wake").Set(); } catch (WaitHandleCannotBeOpenedException) { }
                Shutdown();
                return;
            }
            DispatcherUnhandledException += (s, ex) =>
            {
                Log(ex.Exception);
                if (SelfTesting) { SelfTest.Fail(ex.Exception); ex.Handled = true; return; }
                MessageBox.Show("Something went wrong:\n\n" + ex.Exception.Message + "\n\nYour notes are safe. Details were written to " + Path.Combine(DataFolder, "error.log"), "Kinetik Notes", MessageBoxButton.OK, MessageBoxImage.Warning);
                ex.Handled = true;
            };

            var settings = Json.LoadOrNew<AppSettings>(SettingsPath);
            if (!settings.Migrated2x && !SelfTesting) Migrate2x(settings);
            settings.Sanitize();
            ApplyAccent(settings.Accent);

            if (string.IsNullOrWhiteSpace(settings.Folder) || !Directory.Exists(settings.Folder))
            {
                var folder = AskForFolder(settings.Folder);
                if (folder == null) { Shutdown(); return; }
                settings.Folder = folder;
            }
            Json.Save(SettingsPath, settings);

            Manager = new NoteManager(settings);
            Manager.Start();

            if (SelfTesting) { SelfTest.Run(Manager); return; }
            var signal = new EventWaitHandle(false, EventResetMode.AutoReset, "KinetikNotes.v3.Wake");
            wake = signal;
            var waiter = new Thread(() =>
            {
                while (true)
                {
                    try { signal.WaitOne(); } catch (ObjectDisposedException) { return; }
                    Dispatcher.BeginInvoke(new Action(() => Manager.ShowLibrary()));
                }
            }) { IsBackground = true, Name = "Wake" };
            waiter.Start();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try { Manager?.Dispose(); } catch (Exception ex) { Log(ex); }
            wake?.Dispose();
            single?.Dispose();
            base.OnExit(e);
        }

        public static void ApplyAccent(string hex)
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            var brush = new SolidColorBrush(c); brush.Freeze();
            Current.Resources["Accent"] = brush;
            // Text on a solid accent fill: black on light accents, white on dark ones.
            double lum = (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255;
            var on = new SolidColorBrush(lum > 0.5 ? Color.FromRgb(0x0A, 0x0A, 0x0A) : Color.FromRgb(0xF2, 0xF2, 0xF0)); on.Freeze();
            Current.Resources["OnAccent"] = on;
        }

        /// <summary>Picks up the notes folder and options from Kinetik Notes 2.x (HKCU\Software\KinetikNotes).</summary>
        static void Migrate2x(AppSettings s)
        {
            s.Migrated2x = true;
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\KinetikNotes"))
                {
                    if (k == null) return;
                    if (string.IsNullOrEmpty(s.Folder) && k.GetValue("Folder") is string f && Directory.Exists(f)) s.Folder = f;
                    if (k.GetValue("Subfolders") is int sub) s.Subfolders = sub != 0;
                    if (k.GetValue("Hotkey") is int hk) s.ShowHideHotkey = hk != 0;
                    if (k.GetValue("QuickCapture") is int qc) s.QuickNoteHotkey = qc != 0;
                    if (k.GetValue("Template") is string t && t.Length > 0) s.Template = t;
                }
            }
            catch (System.Security.SecurityException) { }
            catch (UnauthorizedAccessException) { }
        }

        public static string? AskForFolder(string? current)
        {
            var d = new OpenFolderDialog { Title = "Choose the folder for your notes (Markdown files)", Multiselect = false };
            if (!string.IsNullOrEmpty(current) && Directory.Exists(current)) d.InitialDirectory = current;
            if (d.ShowDialog() == true) return d.FolderName;
            if (!string.IsNullOrEmpty(current) && Directory.Exists(current)) return current;
            // First run and no folder picked: make one in Documents with a welcome note.
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Kinetik Notes");
            if (!Directory.Exists(folder))
            {
                Directory.CreateDirectory(folder);
                SafeFile.CreateNew(folder, "Welcome", Welcome);
            }
            return folder;
        }

        const string Welcome = "---\ncolor: yellow\n---\n# Welcome to Kinetik Notes\n\nEach note is a Markdown file in this folder.\n\n- [ ] Double-click this note to edit it\n- [ ] Drag the title bar; notes snap to edges and each other\n- [ ] Press Ctrl+Alt+Space for a quick note\n- [ ] Press Ctrl+Alt+L for the notes library\n- [ ] Right-click the title for colours, reminders and attaching\n";

        public static void Log(Exception ex)
        {
            try
            {
                Directory.CreateDirectory(DataFolder);
                File.AppendAllText(Path.Combine(DataFolder, "error.log"), DateTime.Now.ToString("s") + " " + Version + "\n" + ex + "\n\n");
            }
            catch (IOException) { }
        }
    }
}
