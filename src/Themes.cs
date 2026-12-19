using System;
using System.Collections.Generic;
using System.Windows.Media;

namespace SamsungTvRemote
{
    public class RemoteTheme
    {
        public string Name { get; set; }
        public bool IsLight { get; set; }
        public string BodyTop { get; set; }
        public string BodyMid { get; set; }
        public string BodyBottom { get; set; }
        public string RimBorder { get; set; }
        public string WellBg { get; set; }
        public string WellBorder { get; set; }
        public string KeyBg { get; set; }
        public string KeyHover { get; set; }
        public string KeyPress { get; set; }
        public string KeyBorder { get; set; }
        public string WheelTop { get; set; }
        public string WheelBottom { get; set; }
        public string WheelBorder { get; set; }
        public string AccentBg { get; set; }
        public string AccentHover { get; set; }
        public string AccentPress { get; set; }
        public string AccentText { get; set; }
        public string PrimaryText { get; set; }
        public string SecondaryText { get; set; }
        public string MutedText { get; set; }
        public string InputBg { get; set; }
        public string InputBorder { get; set; }
        public string NotchColor { get; set; }
        public string SwatchHex { get; set; }
        public string SwatchBorder { get; set; }
        public string SecondaryHighlight { get; set; }

        public Brush B(string hex)
        {
            return (Brush)new BrushConverter().ConvertFromString(hex);
        }

        public Color C(string hex)
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }

        public Brush BodyGradient
        {
            get
            {
                LinearGradientBrush g = new LinearGradientBrush();
                g.StartPoint = new System.Windows.Point(0, 0);
                g.EndPoint = new System.Windows.Point(0, 1);
                g.GradientStops.Add(new GradientStop(C(BodyTop), 0.0));
                g.GradientStops.Add(new GradientStop(C(BodyMid), 0.4));
                g.GradientStops.Add(new GradientStop(C(BodyBottom), 1.0));
                return g;
            }
        }

        public Brush WheelGradient
        {
            get
            {
                LinearGradientBrush g = new LinearGradientBrush();
                g.StartPoint = new System.Windows.Point(0, 0);
                g.EndPoint = new System.Windows.Point(0, 1);
                g.GradientStops.Add(new GradientStop(C(WheelTop), 0.0));
                g.GradientStops.Add(new GradientStop(C(WheelBottom), 1.0));
                return g;
            }
        }
    }

    public static class ThemeCatalog
    {
        private static readonly List<RemoteTheme> _themes = new List<RemoteTheme>
        {
            new RemoteTheme
            {
                Name = "Obsidian",
                IsLight = false,
                BodyTop = "#1C1C1C",
                BodyMid = "#0D0D0D",
                BodyBottom = "#060606",
                RimBorder = "#333333",
                WellBg = "#121212",
                WellBorder = "#262626",
                KeyBg = "#1D1D1D",
                KeyHover = "#2D2D2D",
                KeyPress = "#424242",
                KeyBorder = "#2F2F2F",
                WheelTop = "#222222",
                WheelBottom = "#111111",
                WheelBorder = "#363636",
                AccentBg = "#FFFFFF",
                AccentHover = "#E5E5E5",
                AccentPress = "#C7C7C7",
                AccentText = "#0A0A0A",
                PrimaryText = "#FFFFFF",
                SecondaryText = "#9E9E9E",
                MutedText = "#626262",
                InputBg = "#0A0A0A",
                InputBorder = "#323232",
                NotchColor = "#333333",
                SwatchHex = "#171717",
                SwatchBorder = "#FFFFFF",
                SecondaryHighlight = "#FFFFFF"
            },
            new RemoteTheme
            {
                Name = "Midnight",
                IsLight = false,
                BodyTop = "#152038",
                BodyMid = "#0B1120",
                BodyBottom = "#060A14",
                RimBorder = "#2D426B",
                WellBg = "#0E1629",
                WellBorder = "#203052",
                KeyBg = "#16223B",
                KeyHover = "#213256",
                KeyPress = "#2D4473",
                KeyBorder = "#283B63",
                WheelTop = "#1D2C4D",
                WheelBottom = "#0E172B",
                WheelBorder = "#355084",
                AccentBg = "#60A5FA",
                AccentHover = "#3B82F6",
                AccentPress = "#2563EB",
                AccentText = "#07101F",
                PrimaryText = "#F1F5F9",
                SecondaryText = "#94A3B8",
                MutedText = "#526582",
                InputBg = "#080D1A",
                InputBorder = "#283B63",
                NotchColor = "#355084",
                SwatchHex = "#1D4ED8",
                SwatchBorder = "#93C5FD",
                SecondaryHighlight = "#60A5FA"
            },
            new RemoteTheme
            {
                Name = "Matcha",
                IsLight = false,
                BodyTop = "#1B2922",
                BodyMid = "#101914",
                BodyBottom = "#080E0B",
                RimBorder = "#314B3C",
                WellBg = "#131F19",
                WellBorder = "#263D30",
                KeyBg = "#1C2E25",
                KeyHover = "#273F33",
                KeyPress = "#345444",
                KeyBorder = "#2F4A3C",
                WheelTop = "#22382D",
                WheelBottom = "#111E17",
                WheelBorder = "#3E624E",
                AccentBg = "#86EFAC",
                AccentHover = "#4ADE80",
                AccentPress = "#22C55E",
                AccentText = "#071A0F",
                PrimaryText = "#ECFDF5",
                SecondaryText = "#8FAEA0",
                MutedText = "#517061",
                InputBg = "#0A120E",
                InputBorder = "#2F4A3C",
                NotchColor = "#3E624E",
                SwatchHex = "#16A34A",
                SwatchBorder = "#86EFAC",
                SecondaryHighlight = "#86EFAC"
            },
            new RemoteTheme
            {
                Name = "Neon",
                IsLight = false,
                BodyTop = "#231433",
                BodyMid = "#130B1D",
                BodyBottom = "#09050F",
                RimBorder = "#4A2766",
                WellBg = "#170E24",
                WellBorder = "#361E4D",
                KeyBg = "#241636",
                KeyHover = "#33204D",
                KeyPress = "#472B6B",
                KeyBorder = "#412761",
                WheelTop = "#2E1C47",
                WheelBottom = "#160C24",
                WheelBorder = "#61368A",
                AccentBg = "#F472B6",
                AccentHover = "#EC4899",
                AccentPress = "#DB2777",
                AccentText = "#140511",
                PrimaryText = "#FDF2F8",
                SecondaryText = "#B79AC9",
                MutedText = "#6F5085",
                InputBg = "#0E0717",
                InputBorder = "#472B6B",
                NotchColor = "#22D3EE",
                SwatchHex = "#EC4899",
                SwatchBorder = "#22D3EE",
                SecondaryHighlight = "#22D3EE"
            },
            new RemoteTheme
            {
                Name = "Sunset",
                IsLight = false,
                BodyTop = "#291A14",
                BodyMid = "#180F0C",
                BodyBottom = "#0D0705",
                RimBorder = "#523326",
                WellBg = "#1D130E",
                WellBorder = "#3D261C",
                KeyBg = "#2B1C15",
                KeyHover = "#3B271D",
                KeyPress = "#4E3427",
                KeyBorder = "#472D21",
                WheelTop = "#362219",
                WheelBottom = "#1B110C",
                WheelBorder = "#66402F",
                AccentBg = "#FB923C",
                AccentHover = "#F97316",
                AccentPress = "#EA580C",
                AccentText = "#170A03",
                PrimaryText = "#FFF7ED",
                SecondaryText = "#BA9F8F",
                MutedText = "#735A4C",
                InputBg = "#120A07",
                InputBorder = "#472D21",
                NotchColor = "#FB923C",
                SwatchHex = "#EA580C",
                SwatchBorder = "#FDBA74",
                SecondaryHighlight = "#FBBF24"
            },
            new RemoteTheme
            {
                Name = "Paper",
                IsLight = true,
                BodyTop = "#F7F5F0",
                BodyMid = "#ECE9E2",
                BodyBottom = "#E0DCD2",
                RimBorder = "#C4BFB3",
                WellBg = "#E2DFD7",
                WellBorder = "#CBC6B9",
                KeyBg = "#FFFFFF",
                KeyHover = "#EFECE6",
                KeyPress = "#DBD7CE",
                KeyBorder = "#CBC6B9",
                WheelTop = "#FFFFFF",
                WheelBottom = "#E4E0D7",
                WheelBorder = "#BFB9AC",
                AccentBg = "#141414",
                AccentHover = "#2B2B2B",
                AccentPress = "#404040",
                AccentText = "#FFFFFF",
                PrimaryText = "#141414",
                SecondaryText = "#5C5952",
                MutedText = "#8A857A",
                InputBg = "#FFFFFF",
                InputBorder = "#C2BCB0",
                NotchColor = "#B8B2A5",
                SwatchHex = "#F2EFE9",
                SwatchBorder = "#141414",
                SecondaryHighlight = "#141414"
            }
        };

        public static List<RemoteTheme> All { get { return _themes; } }

        public static RemoteTheme GetByName(string name)
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                foreach (RemoteTheme t in _themes)
                {
                    if (string.Equals(t.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        return t;
                    }
                }
            }
            return _themes[0];
        }

        public static RemoteTheme GetNext(string currentName)
        {
            for (int i = 0; i < _themes.Count; i++)
            {
                if (string.Equals(_themes[i].Name, currentName, StringComparison.OrdinalIgnoreCase))
                {
                    return _themes[(i + 1) % _themes.Count];
                }
            }
            return _themes[0];
        }
    }
}
