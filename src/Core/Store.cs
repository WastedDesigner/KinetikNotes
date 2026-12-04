using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace KinetikNotes.Core
{
    public sealed class NoteFile
    {
        public string Path = "";
        public string Key = "";        // path relative to the notes folder, with '/'
        public string Folder = "";     // relative subfolder ("" for the top)
        public string Revision = "";
        public string Text = "";
        public DateTime Modified;
        public NoteDocument Doc = new NoteDocument();
    }

    /// <summary>Reads the notes folder and watches it. Raises Changed (on a worker thread) with the keys that changed.</summary>
    public sealed class NoteStore : IDisposable
    {
        public string Root { get; }
        public bool Subfolders { get; }
        public event Action<IReadOnlyCollection<string>>? Changed;

        static readonly string[] SkipFolders = { SafeFile.RecoveryFolder, "Templates", "assets", ".obsidian", ".trash", ".git" };
        FileSystemWatcher? watcher;
        readonly HashSet<string> pending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Timer debounce;
        readonly object gate = new object();

        public NoteStore(string root, bool subfolders)
        {
            Root = System.IO.Path.GetFullPath(root);
            Subfolders = subfolders;
            debounce = new Timer(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);
        }

        public string TemplatesFolder => System.IO.Path.Combine(Root, "Templates");
        public string AssetsFolder => System.IO.Path.Combine(Root, "assets");

        public IEnumerable<string> Files()
        {
            if (!Directory.Exists(Root)) yield break;
            var stack = new Stack<string>();
            stack.Push(Root);
            while (stack.Count > 0)
            {
                var dir = stack.Pop();
                string[] files;
                try { files = Directory.GetFiles(dir, "*.md"); } catch (IOException) { continue; } catch (UnauthorizedAccessException) { continue; }
                foreach (var f in files.OrderBy(x => x, StringComparer.OrdinalIgnoreCase)) yield return f;
                if (!Subfolders) continue;
                string[] dirs;
                try { dirs = Directory.GetDirectories(dir); } catch (IOException) { continue; } catch (UnauthorizedAccessException) { continue; }
                foreach (var d in dirs.OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    var name = System.IO.Path.GetFileName(d);
                    if (name.StartsWith(".") || SkipFolders.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
                    stack.Push(d);
                }
            }
        }

        public string KeyOf(string path) => System.IO.Path.GetRelativePath(Root, path).Replace('\\', '/');
        public string PathOf(string key) => System.IO.Path.GetFullPath(System.IO.Path.Combine(Root, key.Replace('/', System.IO.Path.DirectorySeparatorChar)));

        public bool IsNotePath(string path)
        {
            if (!path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) return false;
            var rel = KeyOf(path);
            if (rel.StartsWith("..")) return false;
            var parts = rel.Split('/');
            if (!Subfolders && parts.Length > 1) return false;
            return !parts.Take(parts.Length - 1).Any(p => p.StartsWith(".") || SkipFolders.Contains(p, StringComparer.OrdinalIgnoreCase));
        }

        public NoteFile? Load(string path)
        {
            try
            {
                var tf = TextFile.Read(path);
                var key = KeyOf(path);
                var folder = key.Contains('/') ? key.Substring(0, key.LastIndexOf('/')) : "";
                return new NoteFile
                {
                    Path = path, Key = key, Folder = folder, Revision = tf.Revision, Text = tf.Text,
                    Modified = File.GetLastWriteTime(path), Doc = NoteDocument.Parse(tf.Text, NoteDocument.StemOf(path))
                };
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        public List<NoteFile> LoadAll() => Files().Select(Load).Where(n => n != null).Select(n => n!).ToList();

        public IEnumerable<string> FolderNames()
        {
            if (!Subfolders || !Directory.Exists(Root)) return Enumerable.Empty<string>();
            return Directory.GetDirectories(Root).Select(System.IO.Path.GetFileName).Where(n => n != null && !n.StartsWith(".") && !SkipFolders.Contains(n, StringComparer.OrdinalIgnoreCase)).Select(n => n!).OrderBy(n => n);
        }

        public void Watch()
        {
            if (!Directory.Exists(Root)) return;
            watcher = new FileSystemWatcher(Root, "*.md") { IncludeSubdirectories = Subfolders, NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.DirectoryName, InternalBufferSize = 64 * 1024 };
            FileSystemEventHandler on = (s, e) => Queue(e.FullPath);
            watcher.Changed += on; watcher.Created += on; watcher.Deleted += on;
            watcher.Renamed += (s, e) => { Queue(e.OldFullPath); Queue(e.FullPath); };
            watcher.Error += (s, e) => Queue("*");
            watcher.EnableRaisingEvents = true;
        }

        void Queue(string path)
        {
            if (path != "*" && !IsNotePath(path)) return;
            lock (gate) { pending.Add(path == "*" ? "*" : KeyOf(path)); debounce.Change(250, Timeout.Infinite); }
        }

        void Flush()
        {
            string[] keys;
            lock (gate) { keys = pending.ToArray(); pending.Clear(); }
            if (keys.Length > 0) Changed?.Invoke(keys);
        }

        public void Dispose() { watcher?.Dispose(); debounce.Dispose(); }
    }

    // ---------------------------------------------------------------------------------------------- layout

    /// <summary>Where each note sits on the desktop. Kept out of the Markdown files so moving a note doesn't rewrite it.</summary>
    public sealed class NotePlace
    {
        public double X { get; set; } = double.NaN;
        public double Y { get; set; } = double.NaN;
        public double W { get; set; } = 300;
        public double H { get; set; } = 0;           // 0 = fit the content
        public bool Visible { get; set; } = true;
        public bool Rolled { get; set; }
        /// <summary>"" or the screen edge the note is pinned to: left, right, top or bottom. X/Y then hold the spot on that edge.</summary>
        public string Edge { get; set; } = "";
        public string Group { get; set; } = "";
        public int Number { get; set; }
    }

    public sealed class Layout
    {
        Dictionary<string, NotePlace> notes = new Dictionary<string, NotePlace>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, NotePlace> Notes
        {
            get => notes;
            set => notes = new Dictionary<string, NotePlace>(value ?? new Dictionary<string, NotePlace>(), StringComparer.OrdinalIgnoreCase);
        }
        public int NextNumber { get; set; } = 1;
        public string Folder { get; set; } = "";

        public NotePlace For(string key, bool visibleByDefault)
        {
            if (!Notes.TryGetValue(key, out var p))
            {
                p = new NotePlace { Visible = visibleByDefault, Number = NextNumber++ };
                Notes[key] = p;
            }
            return p;
        }

        public void Rename(string oldKey, string newKey)
        {
            if (Notes.TryGetValue(oldKey, out var p) && !Notes.ContainsKey(newKey)) { Notes.Remove(oldKey); Notes[newKey] = p; }
        }
    }

    // ---------------------------------------------------------------------------------------------- settings

    public sealed class AppSettings
    {
        public string Folder { get; set; } = "";
        public bool Subfolders { get; set; } = true;
        public string Theme { get; set; } = "Runner dark";   // Signal dark, Signal light, Runner dark, Runner light, Runner cyan
        public string DefaultColour { get; set; } = "white";
        public bool StartWithWindows { get; set; }
        public bool ShowHideHotkey { get; set; } = true;     // Ctrl+Alt+N
        public bool QuickNoteHotkey { get; set; } = true;    // Ctrl+Alt+Space
        public bool LibraryHotkey { get; set; } = true;      // Ctrl+Alt+L
        public bool Snap { get; set; } = true;
        public int SnapDistance { get; set; } = 14;
        public int SnapGap { get; set; } = 0;
        public int Opacity { get; set; } = 100;
        public double FontSize { get; set; } = 15;
        public bool Shadows { get; set; } = true;
        public string Template { get; set; } = "# New note\n\n- [ ] ";
        public bool Migrated2x { get; set; }

        public static readonly string[] ThemeNames = { "Runner dark", "Runner light", "Runner cyan", "Signal dark", "Signal light" };

        public void Sanitize()
        {
            if (!ThemeNames.Contains(Theme, StringComparer.OrdinalIgnoreCase)) Theme = "Runner dark";
            if (!NoteDocument.Colours.Contains(DefaultColour)) DefaultColour = "white";
            SnapDistance = Math.Clamp(SnapDistance, 0, 60); SnapGap = Math.Clamp(SnapGap, 0, 40);
            Opacity = Math.Clamp(Opacity, 30, 100); FontSize = Math.Clamp(FontSize, 10, 24);
            Template ??= "# New note\n\n- [ ] ";
        }
    }

    public static class Json
    {
        static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = true,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        };

        public static T LoadOrNew<T>(string path) where T : new()
        {
            try
            {
                if (File.Exists(path)) return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) ?? new T();
            }
            catch (JsonException)
            {
                try { File.Copy(path, path + ".unreadable-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), true); } catch (IOException) { }
            }
            catch (IOException) { }
            return new T();
        }

        /// <summary>Writes through a temp file so a crash mid-write never leaves half a settings file.</summary>
        public static void Save<T>(string path, T value)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(value, Options));
            File.Move(temp, path, true);
        }
    }
}
