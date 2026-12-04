using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using KinetikNotes.Core;

namespace KinetikNotes
{
    /// <summary>Note colours: the thin rule along a note's top, and a tint for the card. "white" (no colour) follows the theme's ink.</summary>
    static class Palette
    {
        public static readonly Dictionary<string, string> Hex = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["yellow"] = "#FFD400", ["orange"] = "#FF7A1A", ["red"] = "#FF4D4D", ["pink"] = "#FF6FA8", ["purple"] = "#9B8CFF", ["indigo"] = "#5B6BFF",
            ["blue"] = "#3EC6E0", ["teal"] = "#20C9A6", ["green"] = "#5BD68A", ["lime"] = "#B8E02E", ["brown"] = "#B07A4F", ["grey"] = "#9AA5A8",
        };

        static readonly Dictionary<string, SolidColorBrush> cache = new Dictionary<string, SolidColorBrush>(StringComparer.OrdinalIgnoreCase);

        public static bool TryColor(string? name, out Color c)
        {
            c = default;
            if (name == null) return false;
            if (Hex.TryGetValue(name, out var h)) name = h;
            if (!NoteDocument.IsColour(name) || name[0] != '#') return false;
            c = (Color)ColorConverter.ConvertFromString(name);
            return true;
        }

        public static Brush Brush(string? name)
        {
            if (!TryColor(name, out var c)) return (Brush)Application.Current.FindResource("Ink");
            if (!cache.TryGetValue(name!, out var b)) { b = new SolidColorBrush(c); b.Freeze(); cache[name!] = b; }
            return b;
        }

        /// <summary>The card (or editor) background: the theme's own colour, tinted by the note's background or, failing that, its colour.</summary>
        public static Brush Fill(NoteDocument d, string themeKey)
        {
            var baseBrush = (Brush)Application.Current.FindResource(themeKey);
            string? src = d.Bg == "none" ? null : d.Bg ?? d.Color;
            if (!TryColor(src, out var tint) || !(baseBrush is SolidColorBrush sb)) return baseBrush;
            double t = d.Bg != null ? 0.34 : 0.18;
            var p = sb.Color;
            var b = new SolidColorBrush(Color.FromRgb((byte)(p.R + (tint.R - p.R) * t), (byte)(p.G + (tint.G - p.G) * t), (byte)(p.B + (tint.B - p.B) * t)));
            b.Freeze();
            return b;
        }

        public static string Label(string name) => name == "white" ? "Plain" : name[0] == '#' ? name.ToUpperInvariant() : char.ToUpper(name[0]) + name.Substring(1);
    }

    /// <summary>Typefaces a note can use, and the colour, background and typeface menus shared by the note and the library.</summary>
    static class NoteStyle
    {
        static readonly string[] Wanted =
        {
            "Segoe UI", "Bahnschrift", "Calibri", "Verdana", "Trebuchet MS", "Arial", "Arial Narrow", "Georgia", "Cambria", "Palatino Linotype",
            "Segoe Print", "Ink Free", "Comic Sans MS", "Cascadia Mono", "Consolas", "Courier New", "Impact",
        };
        static List<string>? installed;

        public static List<string> Fonts()
        {
            if (installed != null) return installed;
            var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Fonts_()) have.Add(f);
            installed = new List<string>();
            foreach (var w in Wanted) if (have.Contains(w)) installed.Add(w);
            return installed;
        }
        static IEnumerable<string> Fonts_() { foreach (var f in System.Windows.Media.Fonts.SystemFontFamilies) yield return f.Source; }

        public static FontFamily? Family(string? name) => string.IsNullOrEmpty(name) ? null : new FontFamily(name);

        static object Swatch(string label, string? colour)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new Border { Width = 12, Height = 12, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                Background = colour == null ? Brushes.Transparent : Palette.Brush(colour), BorderBrush = (Brush)Application.Current.FindResource("Line3"), BorderThickness = new Thickness(1) });
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            return row;
        }

        static string? Custom(string? current)
        {
            using var dlg = new System.Windows.Forms.ColorDialog { FullOpen = true };
            if (Palette.TryColor(current, out var c)) dlg.Color = System.Drawing.Color.FromArgb(c.R, c.G, c.B);
            if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return null;
            return "#" + dlg.Color.R.ToString("X2") + dlg.Color.G.ToString("X2") + dlg.Color.B.ToString("X2");
        }

        /// <summary>Menu items for "color" (bg=false) or "bg" (bg=true).</summary>
        public static List<Control> ColourItems(NoteManager mgr, string key, NoteDocument d, bool bg)
        {
            string meta = bg ? "bg" : "color";
            string? current = bg ? d.Bg : d.Color;
            var items = new List<Control>();
            void Set(string? v) => mgr.SetMeta(key, meta, v == null ? null : v[0] == '#' ? "\"" + v + "\"" : v);
            if (bg)
            {
                items.Add(Menus.Item("Match the colour", () => Set(null), isChecked: current == null));
                items.Add(Menus.Item("No tint", () => Set("none"), isChecked: current == "none"));
                items.Add(new Separator());
            }
            foreach (var c in NoteDocument.Colours)
            {
                var name = c;
                if (bg && c == "white") continue;
                var item = Menus.Item("", () => Set(!bg && name == "white" ? null : name), isChecked: (current ?? (bg ? "" : "white")) == c);
                item.Header = Swatch(Palette.Label(c), c == "white" ? null : c);
                items.Add(item);
            }
            var custom = Menus.Item("Custom…", () => { var v = Custom(current); if (v != null) Set(v); }, isChecked: current != null && current[0] == '#');
            items.Add(new Separator());
            items.Add(custom);
            return items;
        }

        public static List<Control> FontItems(NoteManager mgr, string key, NoteDocument d)
        {
            var items = new List<Control> { Menus.Item("Theme default", () => mgr.SetMeta(key, "font", null), isChecked: string.IsNullOrEmpty(d.Font)), new Separator() };
            foreach (var f in Fonts())
            {
                var name = f;
                var item = Menus.Item("", () => mgr.SetMeta(key, "font", name), isChecked: string.Equals(d.Font, f, StringComparison.OrdinalIgnoreCase));
                item.Header = new TextBlock { Text = f, FontFamily = new FontFamily(f), FontSize = 15 };
                items.Add(item);
            }
            return items;
        }

        public static void AddTo(ItemsControl menu, NoteManager mgr, string key, NoteDocument d)
        {
            foreach (var (title, list) in new[] { ("Colour", ColourItems(mgr, key, d, false)), ("Background", ColourItems(mgr, key, d, true)), ("Typeface", FontItems(mgr, key, d)) })
            {
                var m = new MenuItem { Header = title };
                foreach (var i in list) m.Items.Add(i);
                menu.Items.Add(m);
            }
        }
    }

    /// <summary>Draws a note's Markdown as WPF elements: headings, tasks you can tick, bullets, quotes, code and pictures.</summary>
    static class MarkdownView
    {
        static Brush R(string key) => (Brush)Application.Current.FindResource(key);
        static FontFamily F(string key) => (FontFamily)Application.Current.FindResource(key);

        static string curDir = "";
        static FontFamily? curFont;

        public static IEnumerable<UIElement> Build(NoteFile note, double size, Action<int> toggle, bool locked)
        {
            var list = new List<UIElement>();
            var dir = System.IO.Path.GetDirectoryName(note.Path) ?? "";
            curDir = dir;
            curFont = NoteStyle.Family(note.Doc.Font);
            bool lastBlank = true;
            bool skippedTitle = false;
            foreach (var l in note.Doc.Lines)
            {
                // The first heading is already the note's title bar.
                if (!skippedTitle && l.Kind == LineKind.Heading && NoteDocument.Strip(l.Text) == note.Doc.Title) { skippedTitle = true; continue; }
                if (l.Kind != LineKind.Blank) skippedTitle = true;
                switch (l.Kind)
                {
                    case LineKind.Blank:
                        if (!lastBlank) list.Add(new Border { Height = size * 0.5 });
                        lastBlank = true;
                        continue;
                    case LineKind.Heading:
                        list.Add(Text(l.Text, l.Level <= 1 ? size + 6 : l.Level == 2 ? size + 3 : size + 1, true, new Thickness(0, list.Count == 0 ? 0 : 6, 0, 4)));
                        break;
                    case LineKind.Task:
                        list.Add(Task(l, size, toggle, locked));
                        break;
                    case LineKind.Bullet:
                        list.Add(Bullet(l, size));
                        break;
                    case LineKind.Quote:
                        var q = Text(l.Text, size, false, new Thickness(12, 2, 0, 2));
                        ((TextBlock)q).Foreground = R("Ink2");
                        ((TextBlock)q).FontStyle = FontStyles.Italic;
                        list.Add(q);
                        break;
                    case LineKind.Code:
                        list.Add(new Border
                        {
                            Background = R("Well"),
                            Padding = new Thickness(8, 1, 8, 1),
                            Child = new TextBlock { Text = l.Text, FontFamily = F("CodeFont"), FontSize = size - 1.5, Foreground = R("Ink2"), TextWrapping = TextWrapping.Wrap }
                        });
                        break;
                    case LineKind.Image:
                        list.Add(Picture(dir, l, size));
                        break;
                    case LineKind.Rule:
                        list.Add(new Border { Height = 1, Background = R("Line2"), Margin = new Thickness(0, 6, 0, 6) });
                        break;
                    default:
                        list.Add(Text(l.Text, size, false, new Thickness(0, 1, 0, 1)));
                        break;
                }
                lastBlank = false;
            }
            while (list.Count > 0 && list[list.Count - 1] is Border b && b.Child == null && b.Height < size) list.RemoveAt(list.Count - 1);
            return list;
        }

        static UIElement Task(NoteLine l, double size, Action<int> toggle, bool locked)
        {
            var box = new Border
            {
                Width = 14, Height = 14, BorderThickness = new Thickness(1.5), Margin = new Thickness(0, 3, 10, 0),
                BorderBrush = l.Done ? R("Ink") : R("Muted"),
                Background = l.Done ? R("Ink") : Brushes.Transparent, VerticalAlignment = VerticalAlignment.Top,
            };
            if (l.Done) box.Child = new Path { Data = Geometry.Parse("M2,6 L5,9 L10,2.5"), Stroke = R("Panel"), StrokeThickness = 2 };
            var text = Text(l.Text, size, false, new Thickness(0));
            if (l.Done) { ((TextBlock)text).Foreground = R("Muted"); ((TextBlock)text).TextDecorations = TextDecorations.Strikethrough; }
            var row = new DockPanel { Margin = new Thickness(l.Indent * 22, 3, 0, 3), LastChildFill = true };
            DockPanel.SetDock(box, Dock.Left);
            row.Children.Add(box);
            row.Children.Add(text);
            if (locked) return row;
            // The whole row is a real button, so Tab and Space work too.
            var b = new Button
            {
                Content = row, Style = (Style)Application.Current.FindResource("RowButton"), Padding = new Thickness(0), Margin = new Thickness(-4, 0, -4, 0),
                ToolTip = l.Done ? "Untick" : "Tick", Cursor = Cursors.Hand,
            };
            System.Windows.Automation.AutomationProperties.SetName(b, (l.Done ? "Done: " : "To do: ") + NoteDocument.Strip(l.Text));
            int source = l.Source;
            b.Click += (s, e) => toggle(source);
            return b;
        }

        static UIElement Bullet(NoteLine l, double size)
        {
            var row = new DockPanel { Margin = new Thickness(l.Indent * 22, 2, 0, 2) };
            var dot = new Border { Width = 5, Height = 5, Background = R("Muted"), Margin = new Thickness(2, size * 0.55, 12, 0), VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(dot, Dock.Left);
            row.Children.Add(dot);
            row.Children.Add(Text(l.Text, size, false, new Thickness(0)));
            return row;
        }

        static UIElement Picture(string dir, NoteLine l, double size)
        {
            var target = Uri.UnescapeDataString(l.Target ?? "").Trim('<', '>');
            string path = System.IO.Path.IsPathRooted(target) ? target : System.IO.Path.GetFullPath(System.IO.Path.Combine(dir, target));
            if (!target.Contains("://") && System.IO.File.Exists(path))
            {
                try
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                    bmp.DecodePixelWidth = 800;
                    bmp.UriSource = new Uri(path);
                    bmp.EndInit();
                    bmp.Freeze();
                    var img = new Image { Source = bmp, Stretch = Stretch.Uniform, MaxHeight = 320, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 4), Cursor = Cursors.Hand, ToolTip = "Click to open" };
                    img.MouseLeftButtonUp += (s, e) => NoteManager.Shell(path);
                    return img;
                }
                catch (Exception ex) when (ex is System.IO.IOException || ex is NotSupportedException || ex is UriFormatException) { }
            }
            return new Border
            {
                BorderBrush = R("Line3"), BorderThickness = new Thickness(1), Padding = new Thickness(10), Margin = new Thickness(0, 4, 0, 4),
                Child = new TextBlock { Text = "Picture not found: " + target, FontFamily = F("MonoFont"), FontSize = 12, Foreground = R("Muted"), TextWrapping = TextWrapping.Wrap }
            };
        }

        static readonly Regex InlineRx = new Regex(@"\*\*(?<b>.+?)\*\*|__(?<b>.+?)__|(?<![\w*])\*(?<i>[^*\s][^*]*?)\*(?!\w)|(?<![\w_])_(?<i>[^_\s][^_]*?)_(?!\w)|`(?<c>[^`]+)`|~~(?<s>.+?)~~|\[(?<lt>[^\]]+)\]\((?<lu>[^)\s]+)\)|\[\[(?<w>[^\]|]+)\|?(?<wa>[^\]]*)\]\]|(?<url>https?://[^\s)>\]]+)|(?<tag>(?<![\w&/#])#[A-Za-z][\w/-]*)");

        static UIElement Text(string s, double size, bool heading, Thickness margin)
        {
            var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = margin, Foreground = R("Ink"), FontSize = size, LineHeight = Math.Round(size * 1.45) };
            if (heading)
            {
                tb.FontFamily = curFont ?? F("TitleFont");
                tb.FontWeight = FontWeights.SemiBold;
                tb.Text = NoteDocument.Strip(s).ToUpperInvariant();
                tb.LineHeight = Math.Round(size * 1.15);
                return tb;
            }
            int at = 0;
            foreach (Match m in InlineRx.Matches(s))
            {
                if (m.Index > at) tb.Inlines.Add(new Run(s.Substring(at, m.Index - at)));
                if (m.Groups["b"].Success) tb.Inlines.Add(new Bold(new Run(m.Groups["b"].Value)));
                else if (m.Groups["i"].Success) tb.Inlines.Add(new Italic(new Run(m.Groups["i"].Value)));
                else if (m.Groups["c"].Success) tb.Inlines.Add(new Run(m.Groups["c"].Value) { FontFamily = F("CodeFont"), FontSize = size - 1.5, Foreground = R("Highlight") });
                else if (m.Groups["s"].Success) tb.Inlines.Add(new Run(m.Groups["s"].Value) { TextDecorations = TextDecorations.Strikethrough, Foreground = R("Muted") });
                else if (m.Groups["lt"].Success) tb.Inlines.Add(Link(m.Groups["lt"].Value, m.Groups["lu"].Value));
                else if (m.Groups["w"].Success) tb.Inlines.Add(new Run(m.Groups["wa"].Value.Length > 0 ? m.Groups["wa"].Value : m.Groups["w"].Value) { Foreground = R("Highlight") });
                else if (m.Groups["url"].Success) tb.Inlines.Add(Link(m.Groups["url"].Value, m.Groups["url"].Value));
                else if (m.Groups["tag"].Success) tb.Inlines.Add(new Run(m.Groups["tag"].Value) { FontFamily = F("MonoFont"), FontSize = size - 1, Foreground = R("Muted") });
                at = m.Index + m.Length;
            }
            if (at < s.Length) tb.Inlines.Add(new Run(s.Substring(at)));
            return tb;
        }

        static Inline Link(string text, string url)
        {
            var link = new Hyperlink(new Run(text)) { Foreground = R("Highlight"), TextDecorations = TextDecorations.Underline };
            if (!url.Contains(":"))
            {
                // A file or folder beside the note, such as one added by drag and drop.
                var rel = Uri.UnescapeDataString(url).Trim('<', '>');
                string path;
                try { path = System.IO.Path.GetFullPath(System.IO.Path.Combine(curDir, rel)); } catch (ArgumentException) { return link; }
                if (System.IO.File.Exists(path) || System.IO.Directory.Exists(path)) { link.ToolTip = "Open " + System.IO.Path.GetFileName(path); link.Click += (s, e) => NoteManager.Shell(path); }
                return link;
            }
            if (Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https" || u.Scheme == "mailto" || u.Scheme == "obsidian"))
            {
                link.ToolTip = url;
                link.Click += (s, e) => NoteManager.Shell(u.AbsoluteUri);
            }
            return link;
        }
    }

    /// <summary>Colours for Markdown in the editor, built for the current accent.</summary>
    static class MarkdownHighlighting
    {
        static ICSharpCode.AvalonEdit.Highlighting.IHighlightingDefinition? cached;
        static string cachedTheme = "";

        public static ICSharpCode.AvalonEdit.Highlighting.IHighlightingDefinition For(Themes.Theme theme)
        {
            if (cached != null && cachedTheme == theme.Name) return cached;
            string ink = Themes.Hex(theme.P[6]), muted = Themes.Hex(theme.P[7]), accent = Themes.Hex(theme.AccentText), hi = Themes.Hex(theme.Highlight);
            var xshd = $@"<?xml version=""1.0""?>
<SyntaxDefinition name=""KinetikMarkdown"" xmlns=""http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008"">
  <Color name=""Heading"" foreground=""{ink}"" fontWeight=""bold""/>
  <Color name=""Task"" foreground=""{accent}"" fontWeight=""bold""/>
  <Color name=""Marker"" foreground=""{muted}""/>
  <Color name=""Bold"" fontWeight=""bold""/>
  <Color name=""Italic"" fontStyle=""italic""/>
  <Color name=""Code"" foreground=""{hi}""/>
  <Color name=""Link"" foreground=""{hi}""/>
  <Color name=""Tag"" foreground=""{muted}""/>
  <Color name=""Quote"" foreground=""{muted}"" fontStyle=""italic""/>
  <RuleSet>
    <Rule color=""Heading"">^\#{{1,6}}\s.*$</Rule>
    <Rule color=""Quote"">^\s*&gt;.*$</Rule>
    <Rule color=""Task"">^\s*[-*+]\s+\[[ xX]\]</Rule>
    <Rule color=""Marker"">^\s*([-*+]|\d+[.)])(?=\s)</Rule>
    <Span color=""Code"" multiline=""true""><Begin>^\s*```.*$</Begin><End>^\s*```\s*$</End></Span>
    <Rule color=""Code"">`[^`\n]+`</Rule>
    <Rule color=""Bold"">\*\*[^*\n]+\*\*</Rule>
    <Rule color=""Italic"">(?&lt;![\w*])\*[^*\s][^*\n]*\*</Rule>
    <Rule color=""Link"">!?\[[^\]\n]*\]\([^)\n]*\)|\[\[[^\]\n]+\]\]|https?://\S+</Rule>
    <Rule color=""Tag"">(?&lt;![\w&amp;/#])\#[A-Za-z][\w/-]*</Rule>
  </RuleSet>
</SyntaxDefinition>";
            using (var reader = System.Xml.XmlReader.Create(new System.IO.StringReader(xshd)))
                cached = ICSharpCode.AvalonEdit.Highlighting.Xshd.HighlightingLoader.Load(reader, ICSharpCode.AvalonEdit.Highlighting.HighlightingManager.Instance);
            cachedTheme = theme.Name;
            return cached;
        }
    }
}
