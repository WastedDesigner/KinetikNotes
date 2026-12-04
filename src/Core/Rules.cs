using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace KinetikNotes.Core
{
    public static class Reminders
    {
        public static readonly string[] Repeats = { "", "daily", "weekdays", "weekly", "monthly" };

        public static string NormaliseRepeat(string? s)
        {
            s = (s ?? "").Trim().ToLowerInvariant();
            if (s == "none" || s == "once") return "";
            if (s == "weekday") return "weekdays";
            return Repeats.Contains(s) ? s : "";
        }

        /// <summary>The next time after <paramref name="now"/> a repeating reminder is due, or null for a one-off.</summary>
        public static DateTime? Next(DateTime due, string repeat, DateTime now)
        {
            repeat = NormaliseRepeat(repeat);
            if (repeat.Length == 0) return null;
            var next = due;
            for (int guard = 0; guard < 5000 && next <= now; guard++)
            {
                switch (repeat)
                {
                    case "daily": next = next.AddDays(1); break;
                    case "weekly": next = next.AddDays(7); break;
                    case "monthly": next = AddMonthKeepDay(due, next); break;
                    case "weekdays":
                        next = next.AddDays(1);
                        while (next.DayOfWeek == DayOfWeek.Saturday || next.DayOfWeek == DayOfWeek.Sunday) next = next.AddDays(1);
                        break;
                }
            }
            return next;
        }

        // Keeps the original day of the month where it exists (31 Jan → 28/29 Feb → 31 Mar).
        static DateTime AddMonthKeepDay(DateTime original, DateTime current)
        {
            var m = new DateTime(current.Year, current.Month, 1).AddMonths(1);
            int day = Math.Min(original.Day, DateTime.DaysInMonth(m.Year, m.Month));
            return new DateTime(m.Year, m.Month, day, original.Hour, original.Minute, 0);
        }

        public static bool IsDue(DateTime? remind, DateTime now) => remind.HasValue && remind.Value <= now;

        static readonly Regex QuickRx = new Regex(@"(?<![\w@])@(?:(?<date>\d{4}-\d{2}-\d{2})|(?<tom>tomorrow))?(?:[ ]?(?<time>\d{1,2}:\d{2}))?(?=$|[\s.,;!?])", RegexOptions.IgnoreCase | RegexOptions.Multiline);

        /// <summary>
        /// Finds a quick reminder typed into a note: "@14:30" (today, or tomorrow if that's passed), "@tomorrow",
        /// "@tomorrow 9:15", "@2026-12-11" or "@2026-12-11 14:30". A date without a time means 9:00.
        /// Returns the text with the reminder removed.
        /// </summary>
        public static DateTime? ParseQuick(string text, DateTime now, out string cleaned)
        {
            cleaned = text ?? "";
            foreach (Match m in QuickRx.Matches(cleaned))
            {
                bool hasDate = m.Groups["date"].Success, tomorrow = m.Groups["tom"].Success, hasTime = m.Groups["time"].Success;
                if (!hasDate && !tomorrow && !hasTime) continue;
                var day = now.Date;
                if (hasDate && !DateTime.TryParseExact(m.Groups["date"].Value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out day)) continue;
                if (tomorrow) day = now.Date.AddDays(1);
                var time = new TimeSpan(9, 0, 0);
                if (hasTime)
                {
                    var parts = m.Groups["time"].Value.Split(':');
                    int h = int.Parse(parts[0]), min = int.Parse(parts[1]);
                    if (h > 23 || min > 59) continue;
                    time = new TimeSpan(h, min, 0);
                }
                var when = day + time;
                if (!hasDate && !tomorrow && when <= now) when = when.AddDays(1);
                cleaned = (cleaned.Substring(0, m.Index).TrimEnd(' ') + (m.Index + m.Length < cleaned.Length ? " " + cleaned.Substring(m.Index + m.Length).TrimStart(' ') : "")).Trim(' ');
                cleaned = Regex.Replace(cleaned, @" +\n", "\n");
                return when;
            }
            return null;
        }

        public static string Describe(DateTime when, DateTime now)
        {
            if (when.Date == now.Date) return "Today " + when.ToString("HH:mm");
            if (when.Date == now.Date.AddDays(1)) return "Tomorrow " + when.ToString("HH:mm");
            if (when < now.AddDays(7) && when > now) return when.ToString("ddd HH:mm");
            return when.ToString("d MMM HH:mm");
        }
    }

    /// <summary>
    /// Where a note is attached: it shows only while a matching window is in front.
    /// "figma" or "app:figma" matches the program (figma.exe); "title:*DVC262*" matches the window title,
    /// which for a browser includes the page title. * and ? are wildcards. Several rules can be joined with "|".
    /// </summary>
    public sealed class AttachRule
    {
        public string Kind = "app";   // app or title
        public string Pattern = "";

        public static List<AttachRule> Parse(string? spec)
        {
            var list = new List<AttachRule>();
            foreach (var part in (spec ?? "").Split('|'))
            {
                var p = part.Trim();
                if (p.Length == 0) continue;
                var r = new AttachRule();
                if (p.StartsWith("title:", StringComparison.OrdinalIgnoreCase)) { r.Kind = "title"; p = p.Substring(6); }
                else if (p.StartsWith("app:", StringComparison.OrdinalIgnoreCase)) p = p.Substring(4);
                p = p.Trim();
                if (r.Kind == "app" && p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) p = p.Substring(0, p.Length - 4);
                if (p.Length == 0) continue;
                r.Pattern = p;
                list.Add(r);
            }
            return list;
        }

        public static bool Matches(string? spec, string processName, string windowTitle) => Parse(spec).Any(r => r.Matches(processName, windowTitle));

        public bool Matches(string processName, string windowTitle)
        {
            var subject = Kind == "title" ? windowTitle ?? "" : (processName ?? "").Replace(".exe", "");
            return Wildcard(subject, Pattern);
        }

        public static bool Wildcard(string text, string pattern)
        {
            var rx = "^" + Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".") + "$";
            return Regex.IsMatch(text ?? "", rx, RegexOptions.IgnoreCase | RegexOptions.Singleline);
        }

        public static string Describe(string? spec)
        {
            var rules = Parse(spec);
            if (rules.Count == 0) return "";
            return string.Join(" or ", rules.Select(r => r.Kind == "title" ? "windows titled “" + r.Pattern + "”" : r.Pattern));
        }

        public override string ToString() => Kind == "title" ? "title:" + Pattern : Pattern;
    }

    public static class Search
    {
        /// <summary>Every word has to appear in the title, text, tags or folder.</summary>
        public static bool Matches(NoteDocument d, string relativePath, string query)
        {
            var words = (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return true;
            var hay = d.Title + "\n" + d.Plain + "\n" + string.Join(" ", d.Tags.Select(t => "#" + t)) + "\n" + relativePath + "\n" + d.Attach;
            return words.All(w => hay.IndexOf(w.TrimStart('#'), StringComparison.CurrentCultureIgnoreCase) >= 0);
        }
    }

    public struct Box
    {
        public double X, Y, W, H;
        public Box(double x, double y, double w, double h) { X = x; Y = y; W = w; H = h; }
        public double Right => X + W;
        public double Bottom => Y + H;
        public bool Overlaps(Box o, double slack = 0) => X < o.Right + slack && o.X < Right + slack && Y < o.Bottom + slack && o.Y < Bottom + slack;
        public override string ToString() => $"{X},{Y},{W},{H}";
    }

    public static class Snapping
    {
        /// <summary>
        /// Moves a note being dragged so its edges line up with the screen's work area and with other notes
        /// when they are within <paramref name="distance"/> pixels. Notes can butt up edge to edge (gap 0) or
        /// keep <paramref name="gap"/> pixels apart, and line up their tops/lefts.
        /// </summary>
        public static Box Snap(Box b, IEnumerable<Box> others, Box work, double distance = 12, double gap = 0)
        {
            double bestDx = distance + 1, bestDy = distance + 1;
            void TryX(double target, double edge) { var d = target - edge; if (Math.Abs(d) < Math.Abs(bestDx)) bestDx = d; }
            void TryY(double target, double edge) { var d = target - edge; if (Math.Abs(d) < Math.Abs(bestDy)) bestDy = d; }

            TryX(work.X, b.X); TryX(work.Right, b.Right);
            TryY(work.Y, b.Y); TryY(work.Bottom, b.Bottom);
            foreach (var o in others)
            {
                bool vertNear = b.Y < o.Bottom + distance && o.Y < b.Bottom + distance;
                bool horzNear = b.X < o.Right + distance && o.X < b.Right + distance;
                if (vertNear)
                {
                    TryX(o.Right + gap, b.X);    // to the right of o
                    TryX(o.X - gap, b.Right);    // to the left of o
                    TryX(o.X, b.X);              // left edges line up
                    TryX(o.Right, b.Right);
                }
                if (horzNear)
                {
                    TryY(o.Bottom + gap, b.Y);   // below o
                    TryY(o.Y - gap, b.Bottom);   // above o
                    TryY(o.Y, b.Y);              // tops line up
                    TryY(o.Bottom, b.Bottom);
                }
            }
            if (Math.Abs(bestDx) <= distance) b.X += bestDx;
            if (Math.Abs(bestDy) <= distance) b.Y += bestDy;
            return b;
        }

        /// <summary>True when two notes touch edge to edge (and overlap along that edge), so they can be grouped.</summary>
        public static bool Touching(Box a, Box b, double tolerance = 2)
        {
            bool sideBySide = (Math.Abs(a.Right - b.X) <= tolerance || Math.Abs(b.Right - a.X) <= tolerance) && a.Y < b.Bottom && b.Y < a.Bottom;
            bool stacked = (Math.Abs(a.Bottom - b.Y) <= tolerance || Math.Abs(b.Bottom - a.Y) <= tolerance) && a.X < b.Right && b.X < a.Right;
            return sideBySide || stacked;
        }

        /// <summary>A free spot for a new note: left to right, top to bottom on a grid inside the work area.</summary>
        public static Box FreeSpot(IEnumerable<Box> taken, Box work, double w, double h, double margin = 24)
        {
            var list = taken.ToList();
            for (double y = work.Y + margin; y + h <= work.Bottom - margin; y += 40)
                for (double x = work.X + margin; x + w <= work.Right - margin; x += 40)
                {
                    var c = new Box(x, y, w, h);
                    if (!list.Any(t => t.Overlaps(c, 16))) return c;
                }
            int n = list.Count % 10;
            return new Box(work.X + margin + n * 28, work.Y + margin + n * 28, w, h);
        }
    }
}
