using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using KinetikNotes.Core;

namespace KinetikNotes
{
    /// <summary>The notes library: every note in the folder, with filters, search and each note's settings.</summary>
    public partial class LibraryWindow : Window
    {
        readonly NoteManager mgr;
        string filter = "all";          // all, desktop, hidden, ontop, reminders, attached, pinned, folder:x, tag:x
        string? selected;
        bool settingsShown;

        static readonly (string Id, string Name)[] Filters =
        {
            ("all", "All notes"), ("desktop", "On desktop"), ("hidden", "Hidden"), ("ontop", "Always on top"),
            ("reminders", "Reminders"), ("attached", "Attached"), ("pinned", "Pinned"),
        };

        public LibraryWindow(NoteManager manager)
        {
            InitializeComponent();
            mgr = manager;
            VersionText.Text = "v" + App.Version;
            mgr.NotesChanged += OnNotesChanged;
            Closed += (s, e) => mgr.NotesChanged -= OnNotesChanged;
            StateChanged += (s, e) => Shell.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
            SizeChanged += (s, e) => DetailColumn.Width = new GridLength(ActualWidth < 900 ? 0 : 320);
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.F && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { ShowList(); SearchBox.Focus(); e.Handled = true; }
                else if (e.Key == Key.N && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { NewNote_Click(this, new RoutedEventArgs()); e.Handled = true; }
                else if (e.Key == Key.Escape && SearchBox.Text.Length > 0) { SearchBox.Text = ""; e.Handled = true; }
            };
            Refresh();
        }

        void OnNotesChanged() => Dispatcher.BeginInvoke(new Action(Refresh));

        Brush R(string key) => (Brush)FindResource(key);

        // ------------------------------------------------------------------ list

        bool Passes(NoteFile n)
        {
            var d = n.Doc;
            var place = mgr.Place(n.Key);
            bool ok = filter switch
            {
                "desktop" => place.Visible,
                "hidden" => !place.Visible,
                "ontop" => d.OnTop,
                "reminders" => d.Remind.HasValue || mgr.IsDue(n.Key),
                "attached" => d.Attach.Length > 0,
                "pinned" => d.Pinned,
                _ when filter.StartsWith("folder:") => n.Folder.Equals(filter.Substring(7), StringComparison.OrdinalIgnoreCase) || n.Folder.StartsWith(filter.Substring(7) + "/", StringComparison.OrdinalIgnoreCase),
                _ when filter.StartsWith("tag:") => d.Tags.Contains(filter.Substring(4)),
                _ => true,
            };
            return ok && Search.Matches(d, n.Key, SearchBox.Text);
        }

        int Count(string id) => mgr.Notes.Count(n =>
        {
            var d = n.Doc; var p = mgr.Place(n.Key);
            return id switch
            {
                "desktop" => p.Visible, "hidden" => !p.Visible, "ontop" => d.OnTop, "reminders" => d.Remind.HasValue || mgr.IsDue(n.Key),
                "attached" => d.Attach.Length > 0, "pinned" => d.Pinned, _ => true,
            };
        });

        public void Refresh()
        {
            BuildNav();
            if (settingsShown) return;
            var list = mgr.Notes.Where(Passes)
                .OrderByDescending(n => mgr.IsDue(n.Key)).ThenByDescending(n => n.Doc.Pinned).ThenByDescending(n => n.Modified).ToList();
            CountText.Text = list.Count.ToString();
            PageTitle.Text = (filter.StartsWith("folder:") ? filter.Substring(7) : filter.StartsWith("tag:") ? "#" + filter.Substring(4) : Filters.First(f => f.Id == filter).Name).ToUpperInvariant();
            if (selected != null && mgr.Get(selected) == null) selected = null;
            if (selected == null && list.Count > 0) selected = list[0].Key;
            Rows.Children.Clear();
            foreach (var n in list) Rows.Children.Add(Row(n));
            EmptyText.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyText.Text = mgr.Notes.Count == 0 ? "No notes yet. Press “+ New note”, or Ctrl+Alt+Space from anywhere." : "No notes match.";
            ShowDetail();
        }

        void BuildNav()
        {
            LibraryNav.Children.Clear();
            foreach (var f in Filters)
            {
                if (f.Id == "pinned" && Count("pinned") == 0) continue;
                LibraryNav.Children.Add(NavButton(f.Name, Count(f.Id).ToString(), f.Id));
            }
            FolderNav.Children.Clear();
            var folders = mgr.Notes.Where(n => n.Folder.Length > 0).GroupBy(n => n.Folder.Split('/')[0], StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key).ToList();
            foreach (var g in folders) FolderNav.Children.Add(NavButton(g.Key, g.Count().ToString(), "folder:" + g.Key));
            FoldersLabel.Visibility = folders.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            TagNav.Children.Clear();
            var tags = mgr.Notes.SelectMany(n => n.Doc.Tags).GroupBy(t => t, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Take(30).ToList();
            foreach (var t in tags)
            {
                var id = "tag:" + t.Key;
                var b = new Button
                {
                    Style = (Style)FindResource("RowButton"), Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(7, 4, 7, 4),
                    BorderThickness = new Thickness(1), BorderBrush = filter == id ? R("AccentText") : R("Line3"),
                    Content = new TextBlock { Text = "#" + t.Key, Style = (Style)FindResource("Mono"), Foreground = filter == id ? R("AccentText") : R("Ink2") },
                };
                b.Click += (s, e) => SetFilter(id);
                TagNav.Children.Add(b);
            }
            TagsLabel.Visibility = tags.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            SettingsNav.Background = settingsShown ? R("Accent") : Brushes.Transparent;
            SettingsNav.Foreground = settingsShown ? R("OnAccent") : R("Ink2");
        }

        // The active item is a solid block of the theme colour, as in Kinetik Stats.
        Button NavButton(string name, string count, string id)
        {
            bool on = !settingsShown && filter == id;
            var fg = on ? R("OnAccent") : R("Ink2");
            var g = new Grid();
            g.Children.Add(new TextBlock { Text = name, Foreground = fg, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 30, 0) });
            g.Children.Add(new TextBlock { Text = count, Style = (Style)FindResource("Mono"), Foreground = on ? R("OnAccent") : R("Muted"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center });
            var b = new Button
            {
                Content = g, Style = (Style)FindResource("RowButton"), Padding = new Thickness(10, 8, 10, 8),
                Background = on ? R("Accent") : Brushes.Transparent,
            };
            b.Click += (s, e) => SetFilter(id);
            return b;
        }

        void SetFilter(string id)
        {
            filter = id;
            ShowList();
            Refresh();
        }

        UIElement Row(NoteFile n)
        {
            var d = n.Doc;
            var place = mgr.Place(n.Key);
            bool sel = n.Key.Equals(selected, StringComparison.OrdinalIgnoreCase);
            var g = new Grid { MinHeight = 56 };
            foreach (var w in new[] { 44.0, -1, 140, 72 })
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = w < 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });

            var idx = new TextBlock { Text = place.Number.ToString("00"), Style = (Style)FindResource("Mono"), Foreground = sel ? R("AccentText") : R("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            g.Children.Add(idx);

            var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 8, 16, 8) };
            var tl = new DockPanel();
            var dot = new Border { Width = 8, Height = 8, Background = Palette.Brush(d.Color), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(dot, Dock.Left);
            tl.Children.Add(dot);
            tl.Children.Add(new TextBlock { Text = d.Title, FontWeight = FontWeights.SemiBold, Foreground = R("Ink"), TextTrimming = TextTrimming.CharacterEllipsis });
            title.Children.Add(tl);
            var preview = d.Tasks > 0 ? $"{d.DoneTasks} of {d.Tasks} done" + (d.Preview(60).Length > 0 ? " · " + d.Preview(60) : "") : d.Preview(90);
            if (n.Folder.Length > 0) preview = n.Folder + (preview.Length > 0 ? " · " + preview : "");
            if (preview.Length > 0) title.Children.Add(new TextBlock { Text = preview, Foreground = R("Muted"), FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
            Grid.SetColumn(title, 1);
            g.Children.Add(title);

            var chip = Chip(n);
            Grid.SetColumn(chip, 2);
            g.Children.Add(chip);

            var edited = new TextBlock { Text = Edited(n.Modified), Style = (Style)FindResource("Mono"), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(edited, 3);
            g.Children.Add(edited);

            var b = new Button
            {
                Content = g, Style = (Style)FindResource("RowButton"), BorderBrush = R("Line"), BorderThickness = new Thickness(0, 0, 0, 1),
                Background = sel ? R("Panel2") : Brushes.Transparent, Foreground = R("Ink"),
            };
            System.Windows.Automation.AutomationProperties.SetName(b, d.Title);
            b.Click += (s, e) => { selected = n.Key; Refresh(); };
            b.MouseDoubleClick += (s, e) => mgr.Focus(n.Key);
            return b;
        }

        FrameworkElement Chip(NoteFile n)
        {
            var d = n.Doc;
            string text; bool solid = false;
            if (mgr.IsDue(n.Key)) { text = "Due now"; solid = true; }
            else if (d.Remind.HasValue) text = "Remind " + Reminders.Describe(d.Remind.Value, DateTime.Now);
            else if (d.Attach.Length > 0) text = "Attached";
            else if (mgr.GroupSize(n.Key) > 1) text = "Group · " + mgr.GroupSize(n.Key);
            else if (mgr.Place(n.Key).Visible && mgr.Place(n.Key).Edge.Length > 0) text = "On " + mgr.Place(n.Key).Edge + " edge";
            else if (mgr.Place(n.Key).Visible) text = mgr.Place(n.Key).Rolled ? "Rolled up" : "On desktop";
            else text = "In library";
            return new Border
            {
                BorderThickness = new Thickness(1), BorderBrush = solid ? R("Accent") : R("Line3"), Background = solid ? R("Accent") : Brushes.Transparent,
                Padding = new Thickness(7, 4, 7, 4), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = text, Style = (Style)FindResource("Mono"), Foreground = solid ? R("OnAccent") : R("Ink2") },
            };
        }

        static string Edited(DateTime t)
        {
            var now = DateTime.Now;
            if (t.Date == now.Date) return t.ToString("HH:mm");
            if (t.Date == now.Date.AddDays(-1)) return "Yesterday";
            if (t > now.AddDays(-6)) return t.ToString("ddd");
            return t.ToString("d MMM");
        }

        public void Select(string key)
        {
            filter = "all";
            SearchBox.Text = "";
            selected = key;
            ShowList();
            Refresh();
        }

        // ------------------------------------------------------------------ the selected note

        void ShowDetail()
        {
            Detail.Children.Clear();
            var n = selected != null ? mgr.Get(selected) : null;
            if (n == null)
            {
                Detail.Children.Add(new TextBlock { Text = "Select a note to see its settings.", Foreground = R("Muted"), TextWrapping = TextWrapping.Wrap });
                return;
            }
            var d = n.Doc;
            var place = mgr.Place(n.Key);
            var key = n.Key;

            // Preview card
            var card = new Border { Background = Palette.Fill(d, "Panel"), BorderBrush = R("Line2"), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 20) };
            var cs = new StackPanel();
            cs.Children.Add(new Border { Height = 3, Background = Palette.Brush(d.Color) });
            var inner = new StackPanel { Margin = new Thickness(14) };
            inner.Children.Add(new TextBlock { Text = "N°" + place.Number.ToString("00") + (n.Folder.Length > 0 ? " · " + n.Folder : ""), Style = (Style)FindResource("Mono"), Margin = new Thickness(0, 0, 0, 6) });
            inner.Children.Add(new TextBlock { Text = d.Title.ToUpperInvariant(), Style = (Style)FindResource("Condensed"), FontSize = 22, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
            var lines = d.Plain.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0 && x != d.Title).Take(6);
            inner.Children.Add(new TextBlock { Text = string.Join("\n", lines), Foreground = R("Ink2"), FontSize = 14, TextWrapping = TextWrapping.Wrap, FontFamily = NoteStyle.Family(d.Font) ?? (FontFamily)FindResource("BodyFont") });
            cs.Children.Add(inner);
            card.Child = cs;
            Detail.Children.Add(card);

            // Colour
            Detail.Children.Add(Label("Colour"));
            var swatches = new WrapPanel { Margin = new Thickness(0, 4, 0, 12) };
            foreach (var c in NoteDocument.Colours)
            {
                var name = c;
                bool on = (d.Color ?? "white") == c;
                var sw = new Button
                {
                    Width = 26, Height = 26, Margin = new Thickness(0, 0, 8, 0), Background = Palette.Brush(c), BorderThickness = new Thickness(on ? 2 : 1),
                    BorderBrush = on ? R("AccentText") : R("Line3"), Style = (Style)FindResource("KButton"), Padding = new Thickness(0), MinHeight = 0, ToolTip = Palette.Label(c),
                };
                System.Windows.Automation.AutomationProperties.SetName(sw, c + " colour");
                sw.Click += (s, e) => mgr.SetMeta(key, "color", name == "white" ? null : name);
                swatches.Children.Add(sw);
            }
            Detail.Children.Add(swatches);
            var style = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
            foreach (var (title, items) in new[] { ("Background…", NoteStyle.ColourItems(mgr, key, d, true)), ("Typeface…", NoteStyle.FontItems(mgr, key, d)) })
            {
                var list = items;
                var btn = SmallButton(title, () => { });
                btn.Click += (s, e) =>
                {
                    var cm = new ContextMenu { PlacementTarget = btn, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
                    foreach (var i in list) cm.Items.Add(i);
                    cm.IsOpen = true;
                };
                style.Children.Add(btn);
            }
            Detail.Children.Add(style);

            Detail.Children.Add(Toggle("Show on desktop", place.Visible, v => mgr.SetVisible(key, v)));
            Detail.Children.Add(Toggle("Always on top", d.OnTop, v => mgr.SetMeta(key, "ontop", v ? "true" : null)));
            Detail.Children.Add(Toggle("Lock (no moving or editing)", d.Locked, v => mgr.SetMeta(key, "locked", v ? "true" : null)));
            Detail.Children.Add(Toggle("Pinned to the top of lists", d.Pinned, v => mgr.SetMeta(key, "pinned", v ? "true" : null)));

            Detail.Children.Add(ActionRow("Reminder", d.Remind.HasValue ? Reminders.Describe(d.Remind.Value, DateTime.Now) + (d.Repeat.Length > 0 ? " · " + d.Repeat : "") : "None",
                () => new ReminderDialog(mgr, key) { Owner = this }.ShowDialog()));
            Detail.Children.Add(ActionRow("Attached to", d.Attach.Length > 0 ? AttachRule.Describe(d.Attach) : "Nothing",
                () => new AttachDialog(mgr, key) { Owner = this }.ShowDialog()));
            if (d.Tags.Count > 0) Detail.Children.Add(InfoRow("Tags", string.Join("  ", d.Tags.Select(t => "#" + t))));
            Detail.Children.Add(new TextBlock { Text = "Saved as Markdown · " + n.Path, Style = (Style)FindResource("Mono"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 16, 0, 16) });

            var buttons = new WrapPanel();
            buttons.Children.Add(SmallButton("Show it", () => mgr.Focus(key), "AccentButton"));
            buttons.Children.Add(SmallButton("Open in editor", () => mgr.OpenExternally(key)));
            buttons.Children.Add(SmallButton("Show in Explorer", () => mgr.ShowInExplorer(key)));
            buttons.Children.Add(SmallButton("Delete…", () =>
            {
                if (MessageBox.Show(this, "Delete “" + d.Title + "”?\n\nThe file is moved to the .kinetik-recovery folder beside it.", "Kinetik Notes", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
                    mgr.Delete(key);
            }));
            Detail.Children.Add(buttons);
        }

        TextBlock Label(string text) => new TextBlock { Text = text, Style = (Style)FindResource("Mono"), Margin = new Thickness(0, 6, 0, 4) };

        UIElement Toggle(string text, bool value, Action<bool> set)
        {
            var cb = new CheckBox { Content = text, IsChecked = value, Style = (Style)FindResource("KCheck"), Margin = new Thickness(0, 0, 0, 0), Padding = new Thickness(0) };
            cb.Click += (s, e) => set(cb.IsChecked == true);
            return new Border { BorderBrush = R("Line"), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 10, 0, 10), Child = cb };
        }

        UIElement ActionRow(string label, string value, Action change)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new TextBlock { Text = label, Foreground = R("Ink") });
            sp.Children.Add(new TextBlock { Text = value, Style = (Style)FindResource("Mono"), Foreground = R("AccentText"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 8, 0) });
            g.Children.Add(sp);
            var b = SmallButton("Change…", change);
            b.Margin = new Thickness(0);
            Grid.SetColumn(b, 1);
            g.Children.Add(b);
            return new Border { BorderBrush = R("Line"), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 10, 0, 10), Child = g };
        }

        UIElement InfoRow(string label, string value)
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = label, Foreground = R("Ink") });
            sp.Children.Add(new TextBlock { Text = value, Style = (Style)FindResource("Mono"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
            return new Border { BorderBrush = R("Line"), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 10, 0, 10), Child = sp };
        }

        Button SmallButton(string text, Action click, string style = "KButton")
        {
            var b = new Button { Content = text, Style = (Style)FindResource(style), Margin = new Thickness(0, 0, 8, 8), MinHeight = 32 };
            b.Click += (s, e) => click();
            return b;
        }

        // ------------------------------------------------------------------ pages

        void ShowList()
        {
            settingsShown = false;
            SettingsPage.Visibility = Visibility.Collapsed;
            ListPage.Visibility = Visibility.Visible;
            DetailPane.Visibility = Visibility.Visible;
        }

        public void ShowSettings()
        {
            settingsShown = true;
            ListPage.Visibility = Visibility.Collapsed;
            DetailPane.Visibility = Visibility.Collapsed;
            SettingsPage.Visibility = Visibility.Visible;
            SettingsView.Build(SettingsPanel, mgr, this);
            BuildNav();
        }

        void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (IsLoaded) Refresh();
        }

        void NewNote_Click(object sender, RoutedEventArgs e)
        {
            var folder = filter.StartsWith("folder:") ? filter.Substring(7) : null;
            var key = mgr.NewNote(folder: folder);
            if (key != null) { selected = key; Refresh(); }
        }

        void SettingsNav_Click(object sender, RoutedEventArgs e) => ShowSettings();
        void OpenFolder_Click(object sender, RoutedEventArgs e) => NoteManager.Shell(mgr.Root);
        void Min_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        void Max_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
