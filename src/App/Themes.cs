using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace KinetikNotes
{
    /// <summary>
    /// The Signal and Runner themes, matching Kinetik Stats 6 (KinetikSuite.Look palettes and accents).
    /// Accent is the theme's block colour, used only for solid fills ("due now", the active item, ticked boxes).
    /// AccentText is the same idea for text, outlines and brackets, darker on light themes so it stays readable.
    /// </summary>
    static class Themes
    {
        public sealed class Theme
        {
            public string Name = "";
            public bool Light;
            // page, sidebar, card, hover, field, border, text, secondary text (same order as Kinetik Stats)
            public Color[] P = new Color[8];
            public Color Accent, AccentText, Highlight;
            public string Display = "", Title = "", Body = "", Label = "";
        }

        static Color C(int r, int g, int b) => Color.FromRgb((byte)r, (byte)g, (byte)b);
        static Color[] P(params Color[] c) => c;

        const string SignalDisplay = "Impact, Arial Narrow, Arial", SignalTitle = "Arial Narrow, Bahnschrift SemiBold Condensed, Arial", SignalBody = "Arial", SignalLabel = "Arial Narrow, Bahnschrift Condensed, Arial";
        const string RunnerDisplay = "Bahnschrift Bold Condensed, Bahnschrift", RunnerTitle = "Bahnschrift SemiBold Condensed, Bahnschrift", RunnerBody = "Bahnschrift, Segoe UI", RunnerLabel = "Bahnschrift Condensed, Bahnschrift";

        public static readonly Theme[] All =
        {
            new Theme { Name = "Runner dark", P = P(C(18,22,24), C(12,17,19), C(27,32,34), C(40,47,49), C(31,37,39), C(75,88,91), C(247,247,242), C(176,190,192)),
                Accent = C(255,242,0), AccentText = C(255,242,0), Highlight = C(0,235,230), Display = RunnerDisplay, Title = RunnerTitle, Body = RunnerBody, Label = RunnerLabel },
            new Theme { Name = "Runner light", Light = true, P = P(C(244,244,242), C(244,244,242), C(255,255,255), C(225,227,225), C(235,237,235), C(145,152,151), C(10,10,10), C(76,85,85)),
                Accent = C(255,242,0), AccentText = C(0,112,119), Highlight = C(0,112,119), Display = RunnerDisplay, Title = RunnerTitle, Body = RunnerBody, Label = RunnerLabel },
            new Theme { Name = "Runner cyan", P = P(C(10,29,44), C(10,25,39), C(15,41,56), C(22,56,69), C(18,45,59), C(48,106,119), C(233,249,250), C(157,198,208)),
                Accent = C(0,235,230), AccentText = C(0,235,230), Highlight = C(255,242,0), Display = RunnerDisplay, Title = RunnerTitle, Body = RunnerBody, Label = RunnerLabel },
            new Theme { Name = "Signal dark", P = P(C(18,18,18), C(18,18,18), C(24,24,24), C(40,40,40), C(36,36,36), C(85,85,85), C(242,240,234), C(170,170,170)),
                Accent = C(255,90,0), AccentText = C(255,90,0), Highlight = C(255,138,61), Display = SignalDisplay, Title = SignalTitle, Body = SignalBody, Label = SignalLabel },
            new Theme { Name = "Signal light", Light = true, P = P(C(242,240,234), C(242,240,234), C(248,246,240), C(228,225,218), C(255,253,248), C(145,142,136), C(18,18,18), C(86,84,80)),
                Accent = C(255,90,0), AccentText = C(189,64,0), Highlight = C(189,64,0), Display = SignalDisplay, Title = SignalTitle, Body = SignalBody, Label = SignalLabel },
        };

        public const string Default = "Runner dark";
        public static Theme Current { get; private set; } = All[0];

        public static Theme Get(string? name)
        {
            foreach (var t in All) if (string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)) return t;
            return All[0];
        }

        static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

        static SolidColorBrush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

        public static void Apply(string? name)
        {
            var t = Get(name);
            Current = t;
            var r = Application.Current.Resources;
            Color page = t.P[0], sidebar = t.P[1], card = t.P[2], hover = t.P[3], field = t.P[4], border = t.P[5], text = t.P[6], sub = t.P[7];
            r["Bg"] = B(page);
            r["Sidebar"] = B(sidebar);
            r["Panel"] = B(card);
            r["Panel2"] = B(hover);
            r["Well"] = B(field);
            r["Line"] = B(Mix(card, border, 0.45));
            r["Line2"] = B(Mix(card, border, 0.7));
            r["Line3"] = B(border);
            r["Ink"] = B(text);
            r["Ink2"] = B(Mix(text, sub, 0.45));
            r["Muted"] = B(sub);
            r["Accent"] = B(t.Accent);
            r["AccentText"] = B(t.AccentText);
            r["Brand"] = B(t.Accent);
            r["Highlight"] = B(t.Highlight);
            double lum = (0.2126 * t.Accent.R + 0.7152 * t.Accent.G + 0.0722 * t.Accent.B) / 255;
            r["OnAccent"] = B(lum > 0.5 ? C(11, 11, 10) : C(242, 240, 234));
            r["Selection"] = B(Color.FromArgb(0x60, t.Accent.R, t.Accent.G, t.Accent.B));
            r["Desktop"] = B(t.Light ? Mix(page, C(0, 0, 0), 0.12) : Mix(page, C(255, 255, 255), 0.04));
            r["DisplayFont"] = new FontFamily(t.Display);
            r["TitleFont"] = new FontFamily(t.Title);
            r["BodyFont"] = new FontFamily(t.Body);
            r["MonoFont"] = new FontFamily(t.Label);
        }

        public static string Hex(Color c) => "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
    }
}
