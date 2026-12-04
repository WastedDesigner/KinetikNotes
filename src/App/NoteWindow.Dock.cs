using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using KinetikNotes.Core;
using Forms = System.Windows.Forms;

namespace KinetikNotes
{
    /// <summary>
    /// Pinning a note to a screen edge. The note tucks away behind a tab on that edge and rolls out
    /// sideways from the left and right edges, or up and down from the top and bottom edges,
    /// when you hover over the tab. Click the tab to keep it open; drag the tab to slide it along the edge.
    /// The window stays full size; the parts it doesn't draw are see-through to the mouse.
    /// </summary>
    public partial class NoteWindow
    {
        public const double TabThickness = 38;
        public static readonly string[] Edges = { "left", "right", "top", "bottom" };

        string edge = "";
        bool expanded = true, stayOpen, menuOpen, tabDragging, tabMoved;
        Point tabStartMouse;
        double tabStartPos;
        string? dropEdge;
        readonly TranslateTransform slide = new TranslateTransform();
        DispatcherTimer? collapseTimer;

        public bool IsDocked => edge.Length > 0;
        public bool IsExpanded => expanded;
        public string Edge => edge;
        bool Sideways => edge == "left" || edge == "right";

        void InitDock()
        {
            Outer.RenderTransform = slide;
            collapseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            collapseTimer.Tick += (s, e) => { collapseTimer.Stop(); if (!IsMouseOver) Collapse(); };
            DockTab.MouseEnter += (s, e) => { if (!tabDragging) Expand(false); };
            DockTab.MouseLeftButtonDown += Tab_Down;
            DockTab.MouseMove += Tab_Move;
            DockTab.MouseLeftButtonUp += Tab_Up;
            DockTab.MouseRightButtonUp += (s, e) => { ShowMenu(); e.Handled = true; };
            MouseEnter += (s, e) => collapseTimer.Stop();
            MouseLeave += (s, e) => ScheduleCollapse();
            Deactivated += (s, e) => { stayOpen = false; ScheduleCollapse(); };
            Loaded += (s, e) =>
            {
                var saved = mgr.Place(NoteKey).Edge;
                if (Array.IndexOf(Edges, saved) >= 0) Dock(saved, save: false);
            };
            SizeChanged += (s, e) =>
            {
                if (!IsDocked) return;
                Reposition();
                if (!expanded) SetSlide(CollapsedOffset(), false);
            };
        }

        // ------------------------------------------------------------------ pin and unpin

        /// <summary>Pins the note to an edge of the screen it's on, tucked away behind its tab.</summary>
        public void Dock(string where, bool save = true)
        {
            if (Array.IndexOf(Edges, where) < 0) return;
            if (editing) EndEdit();
            var place = mgr.Place(NoteKey);
            place.Rolled = false;
            edge = where;
            place.Edge = where;

            Outer.ColumnDefinitions.Clear();
            Outer.RowDefinitions.Clear();
            int card = edge == "left" || edge == "top" ? 0 : 1, tab = 1 - card;
            if (Sideways)
            {
                Outer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Outer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(Root, card); Grid.SetColumn(DockTab, tab);
                Grid.SetRow(Root, 0); Grid.SetRow(DockTab, 0);
                Root.Margin = new Thickness(0, Inset, 0, Inset);
                DockTab.Width = TabThickness; DockTab.MaxHeight = double.PositiveInfinity; DockTab.MaxWidth = double.PositiveInfinity;
                DockTab.VerticalAlignment = VerticalAlignment.Top; DockTab.HorizontalAlignment = HorizontalAlignment.Stretch;
                DockTab.Margin = new Thickness(0, Inset, 0, 0);
                DockPanel.SetDock(DockTabRule, System.Windows.Controls.Dock.Top); DockTabRule.Height = 3; DockTabRule.Width = double.NaN;
                DockTabContent.Orientation = Orientation.Vertical; DockTabContent.Margin = new Thickness(0, 8, 0, 8);
                DockTabTitle.LayoutTransform = new RotateTransform(edge == "left" ? 270 : 90);
                DockTabTitle.Margin = new Thickness(0, 10, 0, 0);
            }
            else
            {
                Outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetRow(Root, card); Grid.SetRow(DockTab, tab);
                Grid.SetColumn(Root, 0); Grid.SetColumn(DockTab, 0);
                Root.Margin = new Thickness(Inset, 0, Inset, 0);
                DockTab.Height = TabThickness; DockTab.MaxWidth = double.PositiveInfinity; DockTab.MaxHeight = double.PositiveInfinity;
                DockTab.HorizontalAlignment = HorizontalAlignment.Left; DockTab.VerticalAlignment = VerticalAlignment.Stretch;
                DockTab.Margin = new Thickness(Inset, 0, 0, 0);
                DockPanel.SetDock(DockTabRule, System.Windows.Controls.Dock.Left); DockTabRule.Width = 3; DockTabRule.Height = double.NaN;
                DockTabContent.Orientation = Orientation.Horizontal; DockTabContent.Margin = new Thickness(10, 0, 12, 0);
                DockTabTitle.LayoutTransform = Transform.Identity;
                DockTabTitle.Margin = new Thickness(10, 0, 0, 0);
                DockTabIndex.VerticalAlignment = DockTabTitle.VerticalAlignment = VerticalAlignment.Center;
            }
            DockTab.Visibility = Visibility.Visible;
            Root.Width = Math.Max(MinCardWidth, place.W);
            Root.Height = place.H > 0 ? place.H : double.NaN;
            Root.MaxHeight = 740;
            SizeToContent = SizeToContent.WidthAndHeight;
            RollButton.Visibility = Visibility.Collapsed;
            Topmost = true;
            RefreshChrome();
            UpdateLayout();
            Reposition();
            expanded = false; stayOpen = false;
            SetSlide(CollapsedOffset(), false);
            if (save) mgr.SaveLayoutSoon();
        }

        /// <summary>Unpins the note where it currently shows, as an ordinary floating note.</summary>
        public void Undock(bool save = true)
        {
            if (!IsDocked) return;
            var place = mgr.Place(NoteKey);
            // Where the card is on screen right now (rolled out), so it doesn't jump.
            double cardX = Left + (edge == "right" ? TabThickness : edge == "left" ? 0 : Inset);
            double cardY = Top + (edge == "bottom" ? TabThickness : edge == "top" ? 0 : Inset);
            if (!expanded)
            {
                // Tucked away: come out just inside the edge.
                if (edge == "left") cardX = Left + TabThickness + 8;
                else if (edge == "right") cardX = Left + ActualWidth - TabThickness - 8 - Root.ActualWidth;
                else if (edge == "top") cardY = Top + TabThickness + 8;
                else cardY = Top + ActualHeight - TabThickness - 8 - Root.ActualHeight;
            }
            edge = "";
            place.Edge = "";
            collapseTimer?.Stop();
            slide.BeginAnimation(TranslateTransform.XProperty, null);
            slide.BeginAnimation(TranslateTransform.YProperty, null);
            slide.X = slide.Y = 0;
            expanded = true; stayOpen = false;
            Outer.ColumnDefinitions.Clear();
            Outer.RowDefinitions.Clear();
            Grid.SetColumn(Root, 0); Grid.SetRow(Root, 0);
            DockTab.Visibility = Visibility.Collapsed;
            Root.Margin = new Thickness(Inset);
            Root.Width = double.NaN; Root.Height = double.NaN; Root.MaxHeight = double.PositiveInfinity;
            Width = Math.Max(MinCardWidth, place.W) + Inset2;
            if (place.H > 0) { SizeToContent = SizeToContent.Manual; Height = place.H + Inset2; }
            else SizeToContent = SizeToContent.Height;
            Left = cardX - Inset; Top = cardY - Inset;
            place.X = cardX; place.Y = cardY;
            RollButton.Visibility = Visibility.Visible;
            RefreshChrome();
            if (save) mgr.SaveLayoutSoon();
        }

        /// <summary>The edge nearest the note's middle, on the screen it's on.</summary>
        public string NearestEdge()
        {
            var c = CardBox;
            var wa = WorkAreaAt(new Point(c.X + c.W / 2, c.Y + c.H / 2));
            double cx = c.X + c.W / 2, cy = c.Y + c.H / 2;
            var d = new[] { cx - wa.X, wa.Right - cx, cy - wa.Y, wa.Bottom - cy };
            int best = 0;
            for (int i = 1; i < 4; i++) if (d[i] < d[best]) best = i;
            return Edges[best];
        }

        // ------------------------------------------------------------------ position on the edge

        Box WorkAreaAt(Point dip)
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            var wa = Forms.Screen.FromPoint(new System.Drawing.Point((int)(dip.X * dpi.DpiScaleX), (int)(dip.Y * dpi.DpiScaleY))).WorkingArea;
            return new Box(wa.X / dpi.DpiScaleX, wa.Y / dpi.DpiScaleY, wa.Width / dpi.DpiScaleX, wa.Height / dpi.DpiScaleY);
        }

        static double Clamp(double v, double lo, double hi) => hi < lo ? lo : Math.Max(lo, Math.Min(hi, v));

        /// <summary>Puts the window flush with its edge, at the saved spot along it (kept on screen).</summary>
        void Reposition()
        {
            var place = mgr.Place(NoteKey);
            double px = double.IsNaN(place.X) ? SystemParameters.WorkArea.X + 40 : place.X, py = double.IsNaN(place.Y) ? SystemParameters.WorkArea.Y + 40 : place.Y;
            var probe = new Point(edge == "right" ? px - 1 : px + 1, edge == "bottom" ? py - 1 : py + 1);
            var wa = WorkAreaAt(probe);
            double w = ActualWidth, h = ActualHeight;
            switch (edge)
            {
                case "left": Left = wa.X; Top = Clamp(py - Inset, wa.Y, wa.Bottom - h); place.X = wa.X; place.Y = Top + Inset; break;
                case "right": Left = wa.Right - w; Top = Clamp(py - Inset, wa.Y, wa.Bottom - h); place.X = wa.Right; place.Y = Top + Inset; break;
                case "top": Top = wa.Y; Left = Clamp(px - Inset, wa.X, wa.Right - w); place.Y = wa.Y; place.X = Left + Inset; break;
                case "bottom": Top = wa.Bottom - h; Left = Clamp(px - Inset, wa.X, wa.Right - w); place.Y = wa.Bottom; place.X = Left + Inset; break;
            }
        }

        double CollapsedOffset() => edge switch
        {
            "left" => -Root.ActualWidth,
            "right" => Root.ActualWidth,
            "top" => -Root.ActualHeight,
            "bottom" => Root.ActualHeight,
            _ => 0,
        };

        void SetSlide(double offset, bool animate)
        {
            var prop = Sideways ? TranslateTransform.XProperty : TranslateTransform.YProperty;
            var other = Sideways ? TranslateTransform.YProperty : TranslateTransform.XProperty;
            slide.BeginAnimation(other, null);
            slide.SetValue(other, 0.0);
            bool reduced = !SystemParameters.ClientAreaAnimation;
            if (!animate || reduced) { slide.BeginAnimation(prop, null); slide.SetValue(prop, offset); return; }
            var anim = new DoubleAnimation(offset, TimeSpan.FromMilliseconds(190)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            slide.BeginAnimation(prop, anim);
        }

        // ------------------------------------------------------------------ rolling out and back

        /// <summary>Rolls the note out from its edge. With <paramref name="stay"/> it stays out until clicked again or you click elsewhere.</summary>
        public void Expand(bool stay)
        {
            if (!IsDocked) return;
            collapseTimer?.Stop();
            if (stay) stayOpen = true;
            if (expanded) return;
            expanded = true;
            SetSlide(0, true);
        }

        public void Collapse()
        {
            if (!IsDocked || !expanded || stayOpen || editing || menuOpen || tabDragging || dragging || mgr.IsDue(NoteKey)) return;
            expanded = false;
            SetSlide(CollapsedOffset(), true);
        }

        void ScheduleCollapse()
        {
            if (!IsDocked || stayOpen || collapseTimer == null) return;
            collapseTimer.Stop();
            collapseTimer.Start();
        }

        /// <summary>Shows the note: rolls it out when pinned to an edge.</summary>
        public void Reveal()
        {
            if (IsDocked) Expand(true);
        }

        // ------------------------------------------------------------------ the tab

        void Tab_Down(object sender, MouseButtonEventArgs e)
        {
            tabDragging = true;
            tabMoved = false;
            tabStartMouse = CursorDip();
            tabStartPos = Sideways ? Top : Left;
            DockTab.CaptureMouse();
            e.Handled = true;
        }

        void Tab_Move(object sender, MouseEventArgs e)
        {
            if (!tabDragging) return;
            var now = CursorDip();
            double delta = Sideways ? now.Y - tabStartMouse.Y : now.X - tabStartMouse.X;
            if (!tabMoved && Math.Abs(delta) < 4) return;
            tabMoved = true;
            var place = mgr.Place(NoteKey);
            if (Sideways) place.Y = tabStartPos + delta + Inset; else place.X = tabStartPos + delta + Inset;
            Reposition();
        }

        void Tab_Up(object sender, MouseButtonEventArgs e)
        {
            if (!tabDragging) return;
            tabDragging = false;
            DockTab.ReleaseMouseCapture();
            if (tabMoved) { mgr.SaveLayoutSoon(); return; }
            if (expanded && stayOpen) { stayOpen = false; Collapse(); }
            else { Expand(true); Activate(); }
        }

        // ------------------------------------------------------------------ pinning by dragging to the edge

        /// <summary>While dragging a floating note: the screen edge the pointer is pushed against, if any.</summary>
        string? EdgeUnderCursor()
        {
            var p = Forms.Control.MousePosition;
            var b = Forms.Screen.FromPoint(p).Bounds;
            if (p.X <= b.Left + 1) return "left";
            if (p.X >= b.Right - 2) return "right";
            if (p.Y <= b.Top + 1) return "top";
            if (p.Y >= b.Bottom - 2) return "bottom";
            return null;
        }

        void TrackDropEdge()
        {
            var e = EdgeUnderCursor();
            if (e == dropEdge) return;
            dropEdge = e;
            // Fades while it would pin, so you can tell before letting go.
            Opacity = dropEdge != null ? 0.55 : mgr.Settings.Opacity / 100.0;
        }

        bool DropOnEdge()
        {
            var e = dropEdge;
            dropEdge = null;
            Opacity = mgr.Settings.Opacity / 100.0;
            if (e == null) return false;
            Dock(e);
            return true;
        }

        void RefreshDockTab()
        {
            if (!IsDocked) return;
            var d = note.Doc;
            bool due = mgr.IsDue(NoteKey);
            DockTabIndex.Text = "N°" + mgr.Place(NoteKey).Number.ToString("00");
            DockTabTitle.Text = d.Title.ToUpperInvariant();
            DockTabRule.Background = Palette.Brush(d.Color);
            SizeTab();
            DockTab.Background = due ? (Brush)FindResource("Accent") : Palette.Fill(d, "Panel");
            DockTabTitle.Foreground = due ? (Brush)FindResource("OnAccent") : (Brush)FindResource("Ink");
            DockTabIndex.Foreground = due ? (Brush)FindResource("OnAccent") : (Brush)FindResource("Muted");
            if (due) Expand(true);
        }

        /// <summary>A tab long enough to read the whole title: as long as the title, between 160 and 420 px.</summary>
        void SizeTab()
        {
            DockTabTitle.FontSize = 17;
            var face = new Typeface(DockTabTitle.FontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            double Measure(string t) => new FormattedText(t, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, 17, Brushes.Black, dpi).Width;
            string title = DockTabTitle.Text;
            double length = Math.Min(420, Math.Max(160, Measure(title) + 80)); // 80: the number above or beside the title, and padding
            double room = length - 80;
            // Shorten by hand: WPF's own trimming cut the title to one character here when it began with an emoji.
            if (Measure(title) > room)
            {
                while (title.Length > 1 && Measure(title + "…") > room) title = title.Substring(0, title.Length - (char.IsLowSurrogate(title[title.Length - 1]) ? 2 : 1));
                title = title.TrimEnd() + "…";
            }
            DockTabTitle.TextTrimming = TextTrimming.None;
            DockTabTitle.MaxWidth = double.PositiveInfinity;
            DockTabTitle.Text = title;
            if (Sideways) { DockTab.Height = length; DockTab.Width = TabThickness; }
            else { DockTab.Width = length; DockTab.Height = TabThickness; }
        }

        MenuItem EdgeMenu()
        {
            if (IsDocked)
            {
                var un = new MenuItem { Header = "Unpin from " + edge + " edge" };
                un.Click += (s, e) => Undock();
                return un;
            }
            var m = new MenuItem { Header = "Pin to screen edge" };
            m.Items.Add(Menus.Item("Nearest edge", () => Dock(NearestEdge())));
            m.Items.Add(new Separator());
            foreach (var e in Edges)
            {
                var where = e;
                m.Items.Add(Menus.Item(char.ToUpper(e[0]) + e.Substring(1), () => Dock(where)));
            }
            return m;
        }
    }
}
