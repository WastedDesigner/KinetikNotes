using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using KinetikNotes.Core;

namespace KinetikNotes
{
    /// <summary>Small helpers for building Kinetik-styled panels in code.</summary>
    static class Ui
    {
        public static Brush R(string key) => (Brush)Application.Current.FindResource(key);
        public static Style S(string key) => (Style)Application.Current.FindResource(key);

        public static TextBlock Mono(string text, Brush? fg = null) { var t = new TextBlock { Text = text, Style = S("Mono") }; if (fg != null) t.Foreground = fg; return t; }

        public static TextBlock Heading(string text, double size = 16) => new TextBlock { Text = text.ToUpperInvariant(), Style = S("Condensed"), FontSize = size, VerticalAlignment = VerticalAlignment.Center };

        public static Button Button(string text, Action click, string style = "KButton", double minWidth = 0)
        {
            var b = new Button { Content = text, Style = S(style), MinWidth = minWidth };
            b.Click += (s, e) => click();
            return b;
        }

        public static TextBox Text(string value, bool multiline = false)
        {
            var t = new TextBox { Text = value, Style = S("KText") };
            if (multiline) { t.AcceptsReturn = true; t.TextWrapping = TextWrapping.Wrap; t.VerticalContentAlignment = VerticalAlignment.Top; t.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; }
            return t;
        }

        public static CheckBox Check(string text, bool value, Action<bool>? changed = null)
        {
            var c = new CheckBox { Content = text, IsChecked = value, Style = S("KCheck") };
            if (changed != null) c.Click += (s, e) => changed(c.IsChecked == true);
            return c;
        }

        /// <summary>A row of choices where one is selected, drawn as outlined buttons (accent when chosen).</summary>
        public static WrapPanel Choices(IEnumerable<(string Value, string Label)> items, string current, Action<string> pick)
        {
            var wp = new WrapPanel();
            var buttons = new List<(Button B, string V)>();
            foreach (var (value, label) in items)
            {
                var b = new Button { Content = label, Style = S("KButton"), Margin = new Thickness(0, 0, 6, 6), MinHeight = 30 };
                buttons.Add((b, value));
                b.Click += (s, e) =>
                {
                    foreach (var (bb, vv) in buttons) Mark(bb, vv == value);
                    pick(value);
                };
                Mark(b, value == current);
                wp.Children.Add(b);
            }
            return wp;
        }

        static void Mark(Button b, bool on)
        {
            b.BorderBrush = on ? R("AccentText") : R("Line3");
            b.Foreground = on ? R("AccentText") : R("Ink");
        }

        public static Path Bracket(bool topLeft) => new Path
        {
            Data = Geometry.Parse(topLeft ? "M0,12 L0,0 L12,0" : "M12,0 L12,12 L0,12"),
            Stroke = R("AccentText"), StrokeThickness = 2, IsHitTestVisible = false,
            HorizontalAlignment = topLeft ? HorizontalAlignment.Left : HorizontalAlignment.Right,
            VerticalAlignment = topLeft ? VerticalAlignment.Top : VerticalAlignment.Bottom,
            Margin = topLeft ? new Thickness(-5, -7, 0, 0) : new Thickness(0, 0, -5, -7),
        };
    }

    /// <summary>
    /// A borderless Kinetik panel window: a dark card with a title strip, drag to move, Esc to close.
    /// Used for quick capture, reminders and dialogs.
    /// </summary>
    class KinetikPanel : Window
    {
        protected readonly Border HeaderBar;
        protected readonly StackPanel HeaderContent;
        protected readonly ContentControl Body;
        protected readonly Grid Frame;

        public KinetikPanel(string title, double width)
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.Height;
            Width = width + 20;
            ShowInTaskbar = false;
            UseLayoutRounding = true;
            FontFamily = (FontFamily)Application.Current.FindResource("BodyFont");
            FontSize = 14;
            Foreground = Ui.R("Ink");
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            HeaderContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 14, 0) };
            HeaderContent.Children.Add(Ui.Heading(title));
            HeaderBar = new Border { Height = 40, BorderBrush = Ui.R("Line"), BorderThickness = new Thickness(0, 0, 0, 1), Background = Brushes.Transparent, Child = HeaderContent };
            HeaderBar.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
            Body = new ContentControl();
            var dock = new DockPanel();
            DockPanel.SetDock(HeaderBar, Dock.Top);
            dock.Children.Add(HeaderBar);
            dock.Children.Add(Body);
            var card = new Border
            {
                Background = Ui.R("Panel"), BorderBrush = Ui.R("Line2"), BorderThickness = new Thickness(1), Child = dock,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 8, Direction = 270, Opacity = 0.55, Color = Colors.Black },
            };
            Frame = new Grid { Margin = new Thickness(10) };
            Frame.Children.Add(card);
            Frame.Children.Add(Ui.Bracket(true));
            Content = Frame;
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape && CloseOnEscape && !IsClosing) { Close(); e.Handled = true; } };
            SourceInitialized += (s, e) => Native.MakeToolWindow(this);
            Closing += (s, e) => IsClosing = true;
        }

        /// <summary>True from the moment the window starts closing; Close() must not be called again then.</summary>
        protected bool IsClosing { get; private set; }
        protected virtual bool CloseOnEscape => true;

        public void SafeClose() { if (!IsClosing) Close(); }
    }

    // ---------------------------------------------------------------------------------------------- quick note

    sealed class QuickCaptureWindow : KinetikPanel
    {
        readonly NoteManager mgr;
        readonly TextBox text;
        string colour;
        string? folder;
        readonly CheckBox pin;

        public QuickCaptureWindow(NoteManager manager) : base("Quick note", 600)
        {
            mgr = manager;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            colour = mgr.Settings.DefaultColour;
            if (mgr.Settings.QuickNoteHotkey)
            {
                var keys = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 0, 0, 0) };
                foreach (var k in new[] { "Ctrl", "Alt", "Space" })
                    keys.Children.Add(new Border { BorderBrush = Ui.R("Line3"), BorderThickness = new Thickness(1), Padding = new Thickness(5, 3, 5, 3), Margin = new Thickness(0, 0, 4, 0), Child = Ui.Mono(k, Ui.R("Ink2")) });
                HeaderContent.Children.Add(keys);
            }

            var sp = new StackPanel();
            text = new TextBox
            {
                Style = Ui.S("KText"), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 140, BorderThickness = new Thickness(0, 0, 0, 1),
                VerticalContentAlignment = VerticalAlignment.Top, Padding = new Thickness(10, 10, 10, 10), FontSize = 16, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            System.Windows.Automation.AutomationProperties.SetName(text, "Note text");
            sp.Children.Add(text);

            var options = new WrapPanel { Margin = new Thickness(14, 10, 14, 4) };
            options.Children.Add(new TextBlock { Text = "Colour", Style = Ui.S("Mono"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 6) });
            var swatchButtons = new List<(Button, string)>();
            foreach (var c in NoteDocument.Colours)
            {
                var name = c;
                var b = new Button { Width = 20, Height = 20, MinHeight = 0, Padding = new Thickness(0), Margin = new Thickness(0, 0, 8, 6), Background = Palette.Brush(c), Style = Ui.S("KButton"), ToolTip = Palette.Label(c) };
                System.Windows.Automation.AutomationProperties.SetName(b, c + " colour");
                swatchButtons.Add((b, c));
                b.Click += (s, e) => { colour = name; foreach (var (bb, cc) in swatchButtons) { bb.BorderBrush = cc == colour ? Ui.R("AccentText") : Ui.R("Line3"); bb.BorderThickness = new Thickness(cc == colour ? 2 : 1); } };
                b.BorderBrush = c == colour ? Ui.R("AccentText") : Ui.R("Line3");
                b.BorderThickness = new Thickness(c == colour ? 2 : 1);
                options.Children.Add(b);
            }
            var folders = mgr.Folders.ToList();
            if (folders.Count > 0)
            {
                options.Children.Add(new TextBlock { Text = "Folder", Style = Ui.S("Mono"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 6) });
                var choices = Ui.Choices(new[] { ("", "Top") }.Concat(folders.Select(f => (f, f))), "", v => folder = v.Length == 0 ? null : v);
                options.Children.Add(choices);
            }
            pin = Ui.Check("Pin to desktop", true);
            pin.Margin = new Thickness(16, 0, 0, 6);
            pin.FontSize = 13;
            options.Children.Add(pin);
            sp.Children.Add(options);

            var footer = new DockPanel { Margin = new Thickness(14, 6, 14, 12), LastChildFill = true };
            var save = Ui.Button("Save  ↵", Save, "AccentButton");
            DockPanel.SetDock(save, Dock.Right);
            footer.Children.Add(save);
            footer.Children.Add(new TextBlock { Text = "First line is the title · Markdown · paste text · @14:30 or @tomorrow sets a reminder · Ctrl+Enter saves", Style = Ui.S("Mono"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
            sp.Children.Add(footer);
            Body.Content = sp;

            text.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { Save(); e.Handled = true; }
            };
            Loaded += (s, e) =>
            {
                var wa = SystemParameters.WorkArea;
                Left = wa.Left + (wa.Width - ActualWidth) / 2;
                Top = wa.Top + wa.Height * 0.18;
            };
            Deactivated += (s, e) => { if (text.Text.Trim().Length == 0 && IsLoaded && !IsClosing) Close(); };
        }

        public void FocusText() { text.Focus(); Keyboard.Focus(text); }

        void Save()
        {
            if (IsClosing) return;
            if (text.Text.Trim().Length == 0) { Close(); return; }
            var typed = text.Text;
            text.Text = "";
            Close();
            mgr.SaveCapture(typed, colour == "white" ? null : colour, folder, pin.IsChecked == true);
        }
    }

    // ---------------------------------------------------------------------------------------------- reminder toast

    sealed class ReminderToast : KinetikPanel
    {
        public ReminderToast(NoteManager mgr, string key, string title, string preview, DateTime when) : base("Due now · " + when.ToString("HH:mm"), 330)
        {
            Topmost = true;
            ShowActivated = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            // Solid accent = live alert.
            HeaderBar.Background = Ui.R("Accent");
            foreach (var t in HeaderContent.Children.OfType<TextBlock>()) t.Foreground = Ui.R("OnAccent");
            HeaderContent.Children.Insert(0, new Path
            {
                Data = Geometry.Parse("M6,8 A6,6 0 1 1 18,8 C18,15 21,16 21,16 L3,16 C3,16 6,15 6,8 M10,20 A2,2 0 0 0 14,20"),
                Stroke = Ui.R("OnAccent"), StrokeThickness = 2, Width = 15, Height = 15, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 10, 0),
            });
            HeaderBar.BorderThickness = new Thickness(0);

            var sp = new StackPanel { Margin = new Thickness(14) };
            sp.Children.Add(new TextBlock { Text = title.ToUpperInvariant(), Style = Ui.S("Condensed"), FontSize = 22, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
            if (preview.Length > 0) sp.Children.Add(new TextBlock { Text = preview, Foreground = Ui.R("Ink2"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
            var snooze = new UniformGrid { Rows = 1, Columns = 3, Margin = new Thickness(0, 0, 0, 6) };
            snooze.Children.Add(Spaced(Ui.Button("10 min", () => mgr.Snooze(key, DateTime.Now.AddMinutes(10)))));
            snooze.Children.Add(Spaced(Ui.Button("1 hour", () => mgr.Snooze(key, DateTime.Now.AddHours(1)))));
            snooze.Children.Add(Ui.Button("Tomorrow", () => mgr.Snooze(key, DateTime.Today.AddDays(1).AddHours(9))));
            sp.Children.Add(snooze);
            var act = new UniformGrid { Rows = 1, Columns = 2 };
            act.Children.Add(Spaced(Ui.Button("Open note", () => mgr.Focus(key))));
            act.Children.Add(Ui.Button("Done", () => mgr.CompleteReminder(key), "SolidButton"));
            sp.Children.Add(act);
            Body.Content = sp;
        }

        protected override bool CloseOnEscape => false; // Esc must not lose the reminder

        static Button Spaced(Button b) { b.Margin = new Thickness(0, 0, 6, 0); return b; }
    }

    // ---------------------------------------------------------------------------------------------- reminder settings

    sealed class ReminderDialog : KinetikPanel
    {
        public ReminderDialog(NoteManager mgr, string key) : base("Reminder", 380)
        {
            var n = mgr.Get(key);
            var d = n?.Doc;
            var when = d?.Remind ?? DateTime.Today.AddDays(DateTime.Now.Hour >= 17 ? 1 : 0).AddHours(DateTime.Now.Hour >= 17 ? 9 : Math.Min(DateTime.Now.Hour + 1, 23));
            string repeat = d?.Repeat ?? "";
            var sp = new StackPanel { Margin = new Thickness(14) };

            var quick = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            var date = Ui.Text(when.ToString("yyyy-MM-dd"));
            var time = Ui.Text(when.ToString("HH:mm"));
            void SetWhen(DateTime w) { date.Text = w.ToString("yyyy-MM-dd"); time.Text = w.ToString("HH:mm"); }
            foreach (var (label, f) in new (string, Func<DateTime>)[]
            {
                ("In 1 hour", () => DateTime.Now.AddHours(1)),
                ("This evening", () => DateTime.Today.AddHours(18)),
                ("Tomorrow 9:00", () => DateTime.Today.AddDays(1).AddHours(9)),
                ("Next Monday", () => { var t = DateTime.Today.AddDays(1); while (t.DayOfWeek != DayOfWeek.Monday) t = t.AddDays(1); return t.AddHours(9); }),
            })
            {
                var b = Ui.Button(label, () => SetWhen(f()));
                b.Margin = new Thickness(0, 0, 6, 6); b.MinHeight = 30;
                quick.Children.Add(b);
            }
            sp.Children.Add(quick);

            var grid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var dl = new StackPanel(); dl.Children.Add(Ui.Mono("Date (yyyy-mm-dd)")); date.Margin = new Thickness(0, 4, 0, 0); dl.Children.Add(date);
            var tl = new StackPanel(); tl.Children.Add(Ui.Mono("Time (24 h)")); time.Margin = new Thickness(0, 4, 0, 0); tl.Children.Add(time);
            Grid.SetColumn(tl, 2);
            grid.Children.Add(dl); grid.Children.Add(tl);
            sp.Children.Add(grid);

            sp.Children.Add(Ui.Mono("Repeat"));
            var rep = Ui.Choices(new[] { ("", "Once"), ("daily", "Daily"), ("weekdays", "Weekdays"), ("weekly", "Weekly"), ("monthly", "Monthly") }, repeat, v => repeat = v);
            rep.Margin = new Thickness(0, 4, 0, 8);
            sp.Children.Add(rep);
            var hide = Ui.Check("Hide the note until then", d?.HideUntilReminder ?? false);
            hide.FontSize = 13;
            hide.Margin = new Thickness(0, 0, 0, 14);
            sp.Children.Add(hide);
            var error = new TextBlock { Foreground = Palette.Brush("orange"), Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap };
            sp.Children.Add(error);

            var buttons = new DockPanel();
            if (d?.Remind != null)
            {
                var remove = Ui.Button("Remove", () => { mgr.SetReminder(key, null, "", false); Close(); });
                buttons.Children.Add(remove);
            }
            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = Ui.Button("Cancel", Close); cancel.Margin = new Thickness(0, 0, 8, 0);
            right.Children.Add(cancel);
            right.Children.Add(Ui.Button("Save", () =>
            {
                if (!DateTime.TryParseExact(date.Text.Trim() + " " + time.Text.Trim(), new[] { "yyyy-MM-dd HH:mm", "yyyy-MM-dd H:mm" }, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var w))
                {
                    error.Text = "Use a date like 2026-12-11 and a time like 14:30.";
                    error.Visibility = Visibility.Visible;
                    return;
                }
                mgr.SetReminder(key, w, repeat, hide.IsChecked == true);
                Close();
            }, "SolidButton"));
            buttons.Children.Add(right);
            sp.Children.Add(buttons);
            Body.Content = sp;
        }
    }

    // ---------------------------------------------------------------------------------------------- attach

    sealed class AttachDialog : KinetikPanel
    {
        public AttachDialog(NoteManager mgr, string key) : base("Attach note to…", 460)
        {
            var n = mgr.Get(key);
            var sp = new StackPanel { Margin = new Thickness(14) };
            sp.Children.Add(new TextBlock
            {
                Text = "The note shows only while that app or page is in front, and hides when you switch away.",
                Foreground = Ui.R("Ink2"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12),
            });

            var windows = Native.OpenWindows().Take(14).ToList();
            var rule = Ui.Text(n?.Doc.Attach ?? "");
            sp.Children.Add(Ui.Mono("Open windows: pick one"));
            var list = new StackPanel { Margin = new Thickness(0, 4, 0, 12) };
            foreach (var w in windows)
            {
                var appRule = w.Process;
                var titleRule = "title:*" + ShortTitle(w.Title) + "*";
                var row = new Grid { Margin = new Thickness(0, 0, 0, 4) };
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
                label.Children.Add(new TextBlock { Text = w.Title, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13 });
                label.Children.Add(Ui.Mono(w.Process + ".exe"));
                row.Children.Add(label);
                var appB = Ui.Button("App", () => rule.Text = appRule); appB.MinHeight = 28; appB.Margin = new Thickness(0, 0, 4, 0); appB.ToolTip = "Any window of " + w.Process;
                var titleB = Ui.Button("This page", () => rule.Text = titleRule); titleB.MinHeight = 28; titleB.ToolTip = "Windows whose title contains “" + ShortTitle(w.Title) + "”";
                Grid.SetColumn(appB, 1); Grid.SetColumn(titleB, 2);
                row.Children.Add(appB); row.Children.Add(titleB);
                list.Children.Add(row);
            }
            if (windows.Count == 0) list.Children.Add(new TextBlock { Text = "No other windows are open.", Foreground = Ui.R("Muted") });
            sp.Children.Add(new ScrollViewer { Content = list, MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

            sp.Children.Add(Ui.Mono("Rule"));
            rule.Margin = new Thickness(0, 4, 0, 4);
            sp.Children.Add(rule);
            sp.Children.Add(new TextBlock
            {
                Text = "figma = the Figma app · title:*DVC262* = any window whose title contains DVC262 (browsers put the page title there) · join rules with |",
                Style = Ui.S("Mono"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14),
            });

            var buttons = new DockPanel();
            if ((n?.Doc.Attach ?? "").Length > 0) buttons.Children.Add(Ui.Button("Detach", () => { mgr.Attach(key, null); Close(); }));
            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = Ui.Button("Cancel", Close); cancel.Margin = new Thickness(0, 0, 8, 0);
            right.Children.Add(cancel);
            right.Children.Add(Ui.Button("Attach", () => { mgr.Attach(key, rule.Text); Close(); }, "SolidButton"));
            buttons.Children.Add(right);
            sp.Children.Add(buttons);
            Body.Content = sp;
        }

        // "DVC262 wireframes – Figma" → "DVC262 wireframes": the part before the app name, without wildcard characters.
        static string ShortTitle(string title)
        {
            var t = title;
            foreach (var sep in new[] { " - ", " — ", " – ", " | " })
            {
                int i = t.LastIndexOf(sep, StringComparison.Ordinal);
                if (i > 0) { t = t.Substring(0, i); break; }
            }
            t = t.Replace("*", "").Replace("?", "").Replace("|", "").Trim();
            return t.Length > 60 ? t.Substring(0, 60) : t;
        }
    }
}
