using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SamsungTvRemote
{
    public static class AppIcons
    {
        public static UIElement CreateAppIcon(string appKey, double size, bool isLightTheme)
        {
            Grid host = new Grid();
            host.Width = size;
            host.Height = size;
            host.HorizontalAlignment = HorizontalAlignment.Center;
            host.VerticalAlignment = VerticalAlignment.Center;

            string key = (appKey ?? "").ToLowerInvariant();
            switch (key)
            {
                case "youtube":
                    {
                        Border pill = new Border
                        {
                            Width = size,
                            Height = size * 0.72,
                            CornerRadius = new CornerRadius(size * 0.22),
                            Background = B("#FF0000"),
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        Path play = new Path
                        {
                            Data = Geometry.Parse("M0,0 L7,4 L0,8 Z"),
                            Fill = Brushes.White,
                            Width = size * 0.34,
                            Height = size * 0.34,
                            Stretch = Stretch.Uniform,
                            Margin = new Thickness(size * 0.06, 0, 0, 0),
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        pill.Child = play;
                        host.Children.Add(pill);
                        break;
                    }
                case "netflix":
                    {
                        // Iconic Netflix N ribbon on dark square
                        Border bg = new Border
                        {
                            Width = size * 0.88,
                            Height = size * 0.88,
                            CornerRadius = new CornerRadius(size * 0.2),
                            Background = B("#111111"),
                            BorderBrush = B("#2E2E2E"),
                            BorderThickness = new Thickness(0.8)
                        };
                        Path n = new Path
                        {
                            Data = Geometry.Parse("M2,1 L5,1 L10,13 L10,1 L13,1 L13,15 L10,15 L5,3 L5,15 L2,15 Z"),
                            Fill = B("#E50914"),
                            Width = size * 0.56,
                            Height = size * 0.62,
                            Stretch = Stretch.Uniform,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        bg.Child = n;
                        host.Children.Add(bg);
                        break;
                    }
                case "prime":
                case "prime video":
                    {
                        // Prime Video cyan smile arrow badge
                        Border bg = new Border
                        {
                            Width = size * 0.96,
                            Height = size * 0.82,
                            CornerRadius = new CornerRadius(size * 0.22),
                            Background = B("#00A8E1")
                        };
                        StackPanel sp = new StackPanel
                        {
                            VerticalAlignment = VerticalAlignment.Center,
                            HorizontalAlignment = HorizontalAlignment.Center
                        };
                        sp.Children.Add(new TextBlock
                        {
                            Text = "prime",
                            FontSize = size * 0.28,
                            FontWeight = FontWeights.Bold,
                            Foreground = Brushes.White,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            Margin = new Thickness(0, -1, 0, -2)
                        });
                        sp.Children.Add(new Path
                        {
                            Data = Geometry.Parse("M1,1 Q8,5.5 15,1 M12.5,0.5 L15.5,1 L14,3.8"),
                            Stroke = Brushes.White,
                            StrokeThickness = 1.4,
                            Width = size * 0.62,
                            Height = size * 0.22,
                            Stretch = Stretch.Uniform,
                            StrokeStartLineCap = PenLineCap.Round,
                            StrokeEndLineCap = PenLineCap.Round
                        });
                        bg.Child = sp;
                        host.Children.Add(bg);
                        break;
                    }
                case "disney+":
                    {
                        Border bg = new Border
                        {
                            Width = size * 0.94,
                            Height = size * 0.84,
                            CornerRadius = new CornerRadius(size * 0.24),
                            Background = B("#113CCF")
                        };
                        StackPanel sp = new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        sp.Children.Add(new TextBlock
                        {
                            Text = "D",
                            FontSize = size * 0.48,
                            FontWeight = FontWeights.Bold,
                            FontFamily = new FontFamily("Georgia"),
                            Foreground = Brushes.White,
                            VerticalAlignment = VerticalAlignment.Center
                        });
                        sp.Children.Add(new TextBlock
                        {
                            Text = "+",
                            FontSize = size * 0.40,
                            FontWeight = FontWeights.Bold,
                            Foreground = B("#93C5FD"),
                            Margin = new Thickness(0, -2, 0, 0),
                            VerticalAlignment = VerticalAlignment.Center
                        });
                        bg.Child = sp;
                        host.Children.Add(bg);
                        break;
                    }
                case "spotify":
                    {
                        Ellipse circle = new Ellipse
                        {
                            Width = size * 0.9,
                            Height = size * 0.9,
                            Fill = B("#1DB954")
                        };
                        host.Children.Add(circle);
                        Path waves = new Path
                        {
                            Data = Geometry.Parse("M3,6 Q10,3 17,6.5 M4.5,10 Q10,7.5 15.5,10.5 M5.8,13.8 Q10,12 14.2,14.2"),
                            Stroke = B("#0A0A0A"),
                            StrokeThickness = 1.9,
                            StrokeStartLineCap = PenLineCap.Round,
                            StrokeEndLineCap = PenLineCap.Round,
                            Width = size * 0.62,
                            Height = size * 0.62,
                            Stretch = Stretch.Uniform,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        host.Children.Add(waves);
                        break;
                    }
                case "apple tv":
                    {
                        Border bg = new Border
                        {
                            Width = size * 0.96,
                            Height = size * 0.80,
                            CornerRadius = new CornerRadius(size * 0.22),
                            Background = isLightTheme ? B("#1A1A1A") : B("#F5F5F7")
                        };
                        bg.Child = new TextBlock
                        {
                            Text = "tv",
                            FontSize = size * 0.46,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = isLightTheme ? Brushes.White : B("#0A0A0A"),
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center,
                            Margin = new Thickness(0, -2, 0, 0)
                        };
                        host.Children.Add(bg);
                        break;
                    }
                case "browser":
                    {
                        Ellipse globe = new Ellipse
                        {
                            Width = size * 0.88,
                            Height = size * 0.88,
                            Fill = B("#2563EB")
                        };
                        host.Children.Add(globe);
                        Path grid = new Path
                        {
                            Data = Geometry.Parse("M2,12 L22,12 M12,2 A10,10 0 0,0 12,22 M12,2 A10,10 0 0,1 12,22 M4.5,7 L19.5,7 M4.5,17 L19.5,17"),
                            Stroke = Brushes.White,
                            StrokeThickness = 1.4,
                            Width = size * 0.72,
                            Height = size * 0.72,
                            Stretch = Stretch.Uniform,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        host.Children.Add(grid);
                        break;
                    }
                case "tv plus":
                case "samsung tv plus":
                    {
                        Border bg = new Border
                        {
                            Width = size * 0.96,
                            Height = size * 0.82,
                            CornerRadius = new CornerRadius(size * 0.22),
                            Background = B("#0EA5E9")
                        };
                        bg.Child = new TextBlock
                        {
                            Text = "TV+",
                            FontSize = size * 0.34,
                            FontWeight = FontWeights.Bold,
                            Foreground = Brushes.White,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        host.Children.Add(bg);
                        break;
                    }
                default:
                    {
                        // Match substrings for common Samsung TV installed app names
                        if (key.Contains("youtube music") || key.Contains("yt music"))
                        {
                            Ellipse c = new Ellipse { Width = size * 0.9, Height = size * 0.9, Fill = B("#FF0000") };
                            host.Children.Add(c);
                            Ellipse inner = new Ellipse { Width = size * 0.56, Height = size * 0.56, Stroke = Brushes.White, StrokeThickness = 1.2 };
                            host.Children.Add(inner);
                            host.Children.Add(new Path { Data = Geometry.Parse("M0,0 L6,3.5 L0,7 Z"), Fill = Brushes.White, Width = size * 0.24, Height = size * 0.24, Stretch = Stretch.Uniform, Margin = new Thickness(size * 0.04, 0, 0, 0) });
                        }
                        else if (key.Contains("youtube"))
                        {
                            host.Children.Add(CreateAppIcon("youtube", size, isLightTheme));
                        }
                        else if (key.Contains("netflix"))
                        {
                            host.Children.Add(CreateAppIcon("netflix", size, isLightTheme));
                        }
                        else if (key.Contains("prime"))
                        {
                            host.Children.Add(CreateAppIcon("prime", size, isLightTheme));
                        }
                        else if (key.Contains("disney"))
                        {
                            host.Children.Add(CreateAppIcon("disney+", size, isLightTheme));
                        }
                        else if (key.Contains("spotify"))
                        {
                            host.Children.Add(CreateAppIcon("spotify", size, isLightTheme));
                        }
                        else if (key.Contains("apple"))
                        {
                            host.Children.Add(CreateAppIcon("apple tv", size, isLightTheme));
                        }
                        else if (key.Contains("browser") || key.Contains("internet"))
                        {
                            host.Children.Add(CreateAppIcon("browser", size, isLightTheme));
                        }
                        else if (key.Contains("tv plus") || key.Contains("tv+"))
                        {
                            host.Children.Add(CreateAppIcon("tv plus", size, isLightTheme));
                        }
                        else
                        {
                            // Sleek stylized monogram badge for any other installed TV app
                            string[] palette = new string[] { "#6366F1", "#EC4899", "#0891B2", "#D97706", "#059669", "#7C3AED", "#E11D48", "#2563EB", "#475569" };
                            int hash = 0;
                            for (int i = 0; i < key.Length; i++) hash = ((hash * 31) + key[i]) & 0x7FFFFFFF;
                            string bgHex = palette[hash % palette.Length];

                            string label = BuildInitials(appKey);
                            Border bg = new Border
                            {
                                Width = size * 0.92,
                                Height = size * 0.88,
                                CornerRadius = new CornerRadius(size * 0.24),
                                Background = B(bgHex)
                            };
                            bg.Child = new TextBlock
                            {
                                Text = label,
                                FontSize = size * (label.Length > 1 ? 0.34 : 0.44),
                                FontWeight = FontWeights.Bold,
                                Foreground = Brushes.White,
                                HorizontalAlignment = HorizontalAlignment.Center,
                                VerticalAlignment = VerticalAlignment.Center
                            };
                            host.Children.Add(bg);
                        }
                        break;
                    }
            }

            return host;
        }

        private static string BuildInitials(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "?";
            string[] parts = name.Trim().Split(new char[] { ' ', '-', '_', '.' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
            {
                return (parts[0].Substring(0, 1) + parts[1].Substring(0, 1)).ToUpperInvariant();
            }
            string s = parts[0];
            if (s.Length >= 2) return s.Substring(0, 2).ToUpperInvariant();
            return s.Substring(0, 1).ToUpperInvariant();
        }

        private static Brush B(string hex)
        {
            return (Brush)new BrushConverter().ConvertFromString(hex);
        }
    }
}
