using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace KinetikNotes.Core
{
    public enum LineKind { Text, Heading, Bullet, Task, Quote, Code, Image, Rule, Blank }

    public sealed class NoteLine
    {
        public LineKind Kind;
        public string Text = "";
        public bool Done;
        public int Indent;
        public int Level;      // heading level
        public int Source;     // index of the line in the file, for ticking a task
        public string? Target; // image path or link
    }

    /// <summary>
    /// A Markdown note and the options kept in its front matter, so Obsidian and Kinetik Notes 2.x see them too.
    /// Keys from 2.x: title, color, pinned, due, tags. New in 3.0: ontop, locked, remind, repeat, hideuntilremind, attach.
    /// </summary>
    public sealed class NoteDocument
    {
        public string Title = "";
        public string? Color, Bg, Font; // Bg: null follows Color, "none", or a colour
        public bool Pinned, OnTop, Locked, HideUntilReminder;
        public DateTime? Due, Remind;
        public string Repeat = "";
        public string Attach = "";
        public readonly HashSet<string> Tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly List<NoteLine> Lines = new List<NoteLine>();
        public readonly Dictionary<string, string> Meta = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public int Tasks, DoneTasks;
        public string Body = "";   // the text after the front matter
        public string Plain = "";  // body without Markdown, for search and previews

        public static readonly string[] Colours = { "white", "yellow", "orange", "red", "pink", "purple", "indigo", "blue", "teal", "green", "lime", "brown", "grey" };

        static readonly Regex HexRx = new Regex(@"^#[0-9A-Fa-f]{6}$");
        /// <summary>A named note colour or a #RRGGBB value.</summary>
        public static bool IsColour(string? c) => c != null && (Colours.Contains(c) || HexRx.IsMatch(c));

        static readonly Regex TaskRx = new Regex(@"^(\s*)[-*+]\s+\[([ xX])\]\s?(.*)$");
        public static readonly Regex TaskLineRx = new Regex(@"^(\s*[-*+]\s+\[)([ xX])(\].*)$");
        static readonly Regex BulletRx = new Regex(@"^(\s*)(?:[-*+]|\d+[.)])\s+(.*)$");
        static readonly Regex HeadingRx = new Regex(@"^(#{1,6})\s+(.*)$");
        static readonly Regex ImageRx = new Regex(@"^\s*!\[([^\]]*)\]\(([^)]+)\)\s*$");
        static readonly Regex TagRx = new Regex(@"(?<![\w&/#])#([A-Za-z][\w/-]*)");
        static readonly Regex InlineRx = new Regex(@"!\[[^\]]*\]\([^)]*\)|\[([^\]]+)\]\([^)]*\)|\[\[([^\]|]+)\|?([^\]]*)\]\]|[*_`~]+");

        public static NoteDocument Parse(string text, string fileStem)
        {
            var d = new NoteDocument();
            text = text ?? "";
            var lines = text.Split('\n');
            int start = 0;
            if (lines.Length > 0 && lines[0].TrimEnd('\r').Trim() == "---")
            {
                for (int i = 1; i < lines.Length; i++)
                {
                    var l = lines[i].TrimEnd('\r');
                    if (l.Trim() == "---" || l.Trim() == "...") { start = i + 1; break; }
                }
                if (start > 0)
                {
                    string? listKey = null;
                    for (int i = 1; i < start - 1; i++)
                    {
                        var l = lines[i].TrimEnd('\r');
                        if (listKey != null && l.TrimStart().StartsWith("- "))
                        {
                            d.Meta[listKey] = (d.Meta.TryGetValue(listKey, out var prev) && prev.Length > 0 ? prev + "," : "") + Unquote(l.TrimStart().Substring(2));
                            continue;
                        }
                        listKey = null;
                        int colon = l.IndexOf(':');
                        if (colon <= 0) continue;
                        var key = l.Substring(0, colon).Trim().ToLowerInvariant();
                        var value = l.Substring(colon + 1).Trim();
                        if (value.Length == 0) listKey = key;
                        d.Meta[key] = value.StartsWith("[") && value.EndsWith("]") ? value.Substring(1, value.Length - 2) : Unquote(value);
                    }
                }
            }
            d.Body = string.Join("\n", lines.Skip(start));
            d.ApplyMeta();

            bool fence = false;
            string? firstHeading = null;
            var plain = new List<string>();
            for (int i = start; i < lines.Length; i++)
            {
                var raw = lines[i].TrimEnd('\r');
                var line = new NoteLine { Source = i };
                if (raw.TrimStart().StartsWith("```") || raw.TrimStart().StartsWith("~~~"))
                {
                    fence = !fence;
                    continue;
                }
                if (fence) { line.Kind = LineKind.Code; line.Text = raw; d.Lines.Add(line); plain.Add(raw); continue; }
                Match m;
                if (raw.Trim().Length == 0) line.Kind = LineKind.Blank;
                else if ((m = TaskRx.Match(raw)).Success)
                {
                    line.Kind = LineKind.Task; line.Done = m.Groups[2].Value != " "; line.Text = m.Groups[3].Value; line.Indent = Depth(m.Groups[1].Value);
                    d.Tasks++; if (line.Done) d.DoneTasks++;
                }
                else if ((m = HeadingRx.Match(raw)).Success)
                {
                    line.Kind = LineKind.Heading; line.Level = m.Groups[1].Length; line.Text = m.Groups[2].Value.Trim();
                    if (firstHeading == null) firstHeading = Strip(line.Text);
                }
                else if ((m = ImageRx.Match(raw)).Success) { line.Kind = LineKind.Image; line.Text = m.Groups[1].Value; line.Target = m.Groups[2].Value.Trim(); }
                else if (Regex.IsMatch(raw.Trim(), @"^([-*_])(\s*\1){2,}$")) line.Kind = LineKind.Rule;
                else if ((m = BulletRx.Match(raw)).Success) { line.Kind = LineKind.Bullet; line.Text = m.Groups[2].Value; line.Indent = Depth(m.Groups[1].Value); }
                else if (raw.TrimStart().StartsWith(">")) { line.Kind = LineKind.Quote; line.Text = raw.TrimStart().TrimStart('>').Trim(); }
                else { line.Kind = LineKind.Text; line.Text = raw.Trim(); }
                foreach (Match t in TagRx.Matches(raw)) if (line.Kind != LineKind.Code) d.Tags.Add(t.Groups[1].Value);
                if (line.Kind != LineKind.Blank && line.Kind != LineKind.Rule) plain.Add(Strip(line.Text));
                d.Lines.Add(line);
            }
            while (d.Lines.Count > 0 && d.Lines[d.Lines.Count - 1].Kind == LineKind.Blank) d.Lines.RemoveAt(d.Lines.Count - 1);
            d.Plain = string.Join("\n", plain);
            if (d.Title.Length == 0) d.Title = firstHeading ?? fileStem;
            return d;
        }

        void ApplyMeta()
        {
            if (Meta.TryGetValue("title", out var t)) Title = t.Trim();
            if (Meta.TryGetValue("color", out var c) || Meta.TryGetValue("colour", out c))
            {
                c = c.Trim().ToLowerInvariant();
                if (IsColour(c)) Color = c;
            }
            if (Meta.TryGetValue("bg", out var bg))
            {
                bg = bg.Trim().ToLowerInvariant();
                if (bg == "none" || IsColour(bg)) Bg = bg;
            }
            if (Meta.TryGetValue("font", out var f) && f.Trim().Length > 0 && f.Length < 60) Font = f.Trim();
            Pinned = Flag("pinned"); OnTop = Flag("ontop"); Locked = Flag("locked"); HideUntilReminder = Flag("hideuntilremind");
            Due = Date("due"); Remind = Date("remind");
            if (Meta.TryGetValue("repeat", out var r)) Repeat = Reminders.NormaliseRepeat(r);
            if (Meta.TryGetValue("attach", out var a)) Attach = a.Trim();
            if (Meta.TryGetValue("tags", out var tags))
                foreach (var tag in tags.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries)) Tags.Add(Unquote(tag).TrimStart('#'));
        }

        bool Flag(string key) => Meta.TryGetValue(key, out var v) && (v.Equals("true", StringComparison.OrdinalIgnoreCase) || v == "yes" || v == "1");

        DateTime? Date(string key)
        {
            if (!Meta.TryGetValue(key, out var v) || v.Length == 0) return null;
            var formats = new[] { "yyyy-MM-dd", "yyyy-MM-ddTHH:mm", "yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm:ss" };
            if (DateTime.TryParseExact(v, formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var d)) return d;
            return null;
        }

        static int Depth(string ws) => ws.Replace("\t", "    ").Length / 2;

        static string Unquote(string s)
        {
            s = s.Trim();
            if (s.Length >= 2 && ((s[0] == '"' && s[s.Length - 1] == '"') || (s[0] == '\'' && s[s.Length - 1] == '\''))) s = s.Substring(1, s.Length - 2);
            return s;
        }

        /// <summary>Removes Markdown punctuation for previews and search.</summary>
        public static string Strip(string s) => InlineRx.Replace(s ?? "", m =>
            m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? (m.Groups[3].Value.Length > 0 ? m.Groups[3].Value : m.Groups[2].Value) : "");

        public string Preview(int max = 90)
        {
            var first = Plain.Split('\n').Select(x => x.Trim()).FirstOrDefault(x => x.Length > 0 && x != Title) ?? "";
            return first.Length > max ? first.Substring(0, max - 1) + "…" : first;
        }

        // ------------------------------------------------------------------ edits (pure: text in, text out)

        /// <summary>Ticks or unticks the task on a line. Throws if the line is no longer a task.</summary>
        public static string ToggleTask(string text, int line)
        {
            var lines = text.Split('\n');
            if (line < 0 || line >= lines.Length) throw new NoteConflictException("The task moved. The note has been refreshed.");
            var cr = lines[line].EndsWith("\r") ? "\r" : "";
            var m = TaskLineRx.Match(lines[line].TrimEnd('\r'));
            if (!m.Success) throw new NoteConflictException("The task changed. The note has been refreshed.");
            lines[line] = m.Groups[1].Value + (m.Groups[2].Value == " " ? "x" : " ") + m.Groups[3].Value + cr;
            return string.Join("\n", lines);
        }

        /// <summary>Sets (or with null removes) one front-matter key, adding front matter if the note has none.</summary>
        public static string SetMeta(string text, string key, string? value)
        {
            key = key.ToLowerInvariant();
            var lines = (text ?? "").Split('\n').ToList();
            string cr = lines.Count > 0 && lines[0].EndsWith("\r") ? "\r" : "";
            int end = -1;
            if (lines.Count > 0 && lines[0].Trim() == "---")
                for (int i = 1; i < lines.Count; i++) if (lines[i].Trim() == "---" || lines[i].Trim() == "...") { end = i; break; }
            if (end < 0)
            {
                if (value == null) return text ?? "";
                lines.InsertRange(0, new[] { "---" + cr, key + ": " + value + cr, "---" + cr });
                return string.Join("\n", lines);
            }
            int at = -1;
            for (int i = 1; i < end; i++)
            {
                var l = lines[i]; int colon = l.IndexOf(':');
                if (colon > 0 && !char.IsWhiteSpace(l[0]) && l.Substring(0, colon).Trim().ToLowerInvariant() == key) { at = i; break; }
            }
            if (at >= 0)
            {
                // a YAML list under the key ("tags:\n  - a") goes with it
                int next = at + 1;
                while (next < end && lines[next].TrimStart().StartsWith("- ") && char.IsWhiteSpace(lines[next][0])) next++;
                lines.RemoveRange(at, next - at);
                end -= next - at;
                if (value != null) lines.Insert(at, key + ": " + value + cr);
            }
            else if (value != null) lines.Insert(end, key + ": " + value + cr);
            if (end == 1 && value == null && lines.Count >= 2 && lines[0].Trim() == "---" && lines[1].Trim() == "---") lines.RemoveRange(0, 2); // empty front matter
            return string.Join("\n", lines);
        }

        /// <summary>Replaces the body (everything after the front matter), keeping the front matter as it was.</summary>
        public static string WithBody(string text, string body)
        {
            var lines = (text ?? "").Split('\n');
            if (lines.Length > 0 && lines[0].Trim() == "---")
                for (int i = 1; i < lines.Length; i++)
                    if (lines[i].Trim() == "---" || lines[i].Trim() == "...")
                        return string.Join("\n", lines.Take(i + 1)) + "\n" + body;
            return body;
        }

        public static string FormatDateTime(DateTime d) => d.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);

        /// <summary>Builds a new note's text from what was typed in quick capture: the first line is the title.</summary>
        public static string FromCapture(string typed, string? colour, IEnumerable<string>? tags, out string title)
        {
            typed = (typed ?? "").Replace("\r\n", "\n").Trim();
            var first = typed.Split('\n')[0].Trim();
            title = Strip(first.TrimStart('#', ' ', '-', '*')).Trim();
            if (title.Length == 0) title = "Note " + DateTime.Now.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture);
            var body = HeadingRx.IsMatch(first) ? typed : "# " + title + (typed.Contains('\n') ? typed.Substring(typed.IndexOf('\n')) : "");
            var text = body.TrimEnd() + "\n";
            if (colour != null) text = SetMeta(text, "color", colour);
            var tagList = tags?.Where(t => t.Length > 0).ToList();
            if (tagList != null && tagList.Count > 0) text = SetMeta(text, "tags", "[" + string.Join(", ", tagList) + "]");
            return text;
        }

        public static string StemOf(string path) => Path.GetFileNameWithoutExtension(path);
    }
}
