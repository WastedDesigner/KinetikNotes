using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace KinetikNotes.Core
{
    /// <summary>A note file as read from disk: its text, encoding and a revision (SHA-256 of the bytes).</summary>
    public sealed class TextFile
    {
        public string Text { get; private set; } = "";
        public string Revision { get; private set; } = "";
        public Encoding Encoding { get; private set; } = new UTF8Encoding(false);

        public const int MaxBytes = 4 * 1024 * 1024;

        public static TextFile Read(string path)
        {
            byte[] b;
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (f.Length > MaxBytes) throw new IOException("This note is too large to edit safely.");
                using (var m = new MemoryStream()) { f.CopyTo(m); b = m.ToArray(); }
            }
            int skip = 0;
            Encoding enc = new UTF8Encoding(false, true);
            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) { enc = new UTF8Encoding(true, true); skip = 3; }
            else if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) { enc = new UnicodeEncoding(false, true, true); skip = 2; }
            else if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) { enc = new UnicodeEncoding(true, true, true); skip = 2; }
            string text;
            try { text = enc.GetString(b, skip, b.Length - skip); }
            catch (DecoderFallbackException) { enc = Encoding.Latin1; skip = 0; text = enc.GetString(b); }
            if (text.IndexOf('\0') >= 0) throw new IOException("The note has an unsupported encoding.");
            return new TextFile { Text = text, Revision = Hash(b), Encoding = enc };
        }

        public byte[] Encode(string text) => Encoding.GetPreamble().Concat(Encoding.GetBytes(text)).ToArray();

        public static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    }

    /// <summary>
    /// Writes notes without losing anyone's edit. Kinetik apps share a per-file mutex (same name as 2.x, so
    /// Kinetik Notes 2.x and Kinetik Focus cooperate); other editors are caught by the revision check, and the
    /// replaced version is kept in a ".kinetik-recovery" folder beside the note.
    /// </summary>
    public static class SafeFile
    {
        public const string RecoveryFolder = ".kinetik-recovery";

        public static string Update(string path, string expectedRevision, Func<string, string> edit)
        {
            path = Path.GetFullPath(path);
            using (var mutex = new Mutex(false, MutexName(path)))
            {
                bool held = false;
                try
                {
                    try { held = mutex.WaitOne(5000); } catch (AbandonedMutexException) { held = true; }
                    if (!held) throw new IOException("Another Kinetik app is editing this note. Try again.");
                    var doc = TextFile.Read(path);
                    if (!string.IsNullOrEmpty(expectedRevision) && expectedRevision != doc.Revision)
                        throw new NoteConflictException("The note changed in another editor.");
                    var text = edit(doc.Text);
                    if (text == null || text == doc.Text) return doc.Revision;
                    var bytes = doc.Encode(text);
                    var temp = path + ".kinetik-" + Guid.NewGuid().ToString("N") + ".tmp";
                    var recoveryDir = Path.Combine(Path.GetDirectoryName(path)!, RecoveryFolder);
                    Directory.CreateDirectory(recoveryDir);
                    var recovery = Path.Combine(recoveryDir, Path.GetFileName(path) + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".bak");
                    try
                    {
                        using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { fs.Write(bytes, 0, bytes.Length); fs.Flush(true); }
                        if (FileHash(path) != doc.Revision) throw new NoteConflictException("The note changed while saving. Nothing was replaced.");
                        File.Replace(temp, path, recovery);
                        if (FileHash(recovery) != doc.Revision)
                            throw new NoteConflictException("A simultaneous edit was detected. Both versions were kept; the other one is at:\n" + recovery);
                        PruneRecovery(recoveryDir, Path.GetFileName(path));
                        return TextFile.Hash(bytes);
                    }
                    finally { if (File.Exists(temp)) File.Delete(temp); }
                }
                finally { if (held) mutex.ReleaseMutex(); }
            }
        }

        /// <summary>Creates a new file, never overwriting one: "name.md", then "name 2.md" and so on.</summary>
        public static string CreateNew(string folder, string stem, string text)
        {
            Directory.CreateDirectory(folder);
            stem = FileNames.Clean(stem);
            for (int n = 1; n < 1000; n++)
            {
                var path = Path.Combine(folder, (n == 1 ? stem : stem + " " + n) + ".md");
                try
                {
                    using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        var bytes = new UTF8Encoding(false).GetBytes(text);
                        fs.Write(bytes, 0, bytes.Length);
                    }
                    return path;
                }
                catch (IOException) when (File.Exists(path)) { }
            }
            throw new IOException("Couldn't find a free file name for the note.");
        }

        /// <summary>Moves a note into the recovery folder rather than deleting it outright.</summary>
        public static string MoveToRecovery(string path)
        {
            var dir = Path.Combine(Path.GetDirectoryName(path)!, RecoveryFolder);
            Directory.CreateDirectory(dir);
            var target = Path.Combine(dir, Path.GetFileName(path) + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".deleted");
            File.Move(path, target);
            return target;
        }

        static void PruneRecovery(string dir, string name)
        {
            try
            {
                var old = new DirectoryInfo(dir).GetFiles(name + ".*.bak").OrderByDescending(f => f.LastWriteTimeUtc).Skip(20);
                foreach (var f in old) f.Delete();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        static string MutexName(string path) => "Kinetik.Edit." + TextFile.Hash(Encoding.UTF8.GetBytes(path.ToUpperInvariant())).Replace("-", "");

        static string FileHash(string path)
        {
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                return Convert.ToHexString(SHA256.HashData(f));
        }
    }

    public sealed class NoteConflictException : IOException
    {
        public NoteConflictException(string message) : base(message) { }
    }

    public static class FileNames
    {
        public static string Clean(string s)
        {
            s = (s ?? "").Trim();
            foreach (var c in Path.GetInvalidFileNameChars().Concat(new[] { '<', '>', ':', '"', '/', '\\', '|', '?', '*' })) s = s.Replace(c.ToString(), "");
            s = s.Trim().TrimEnd('.');
            if (s.Length > 80) s = s.Substring(0, 80).Trim();
            return s.Length == 0 ? "Note" : s;
        }
    }
}
