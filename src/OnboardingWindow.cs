using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace SamsungTvRemote
{
    public class OnboardingWindow : Window
    {
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        // Samsung Tizen / One UI TV palette
        private static readonly Brush TizenText = B("#F8FAFC");
        private static readonly Brush TizenSub = B("#94A3B8");
        private static readonly Brush TizenMuted = B("#64748B");
        private static readonly Brush TizenBlue = B("#1F7AFF");
        private static readonly Brush TizenBlueHover = B("#3B8EFF");
        private static readonly Brush TizenBlueSoft = B("#162849");
        private static readonly Brush TizenTileBg = B("#101A2E");
        private static readonly Brush TizenTileBorder = B("#243656");
        private static readonly Brush TizenFocusBorder = B("#E2E8F0");
        private static readonly Brush TizenGreen = B("#22C55E");
        private static readonly Brush TizenAmber = B("#F59E0B");
        private static readonly Brush TizenRed = B("#EF4444");

        private const int TotalSteps = 5;
        private readonly AppConfig _config;
        private readonly SamsungTvClient _client;
        private readonly Action _onCompleted;

        private int _stepIndex = 0;
        private Grid _slideHost;
        private readonly Border[] _stepSlides = new Border[TotalSteps];
        private readonly Border[] _stepDots = new Border[TotalSteps];
        private Button _backBtn;
        private Button _nextBtn;
        private Button _skipBtn;
        private TextBlock _stepCounterText;

        // Step 4: Live TV Discovery & Pairing controls
        private Button _scanBtn;
        private TextBlock _scanStatus;
        private StackPanel _tvListPanel;
        private TextBox _ipBox;
        private Button _pairBtn;
        private Border _pairStatusBadge;
        private Ellipse _pairDot;
        private TextBlock _pairStatusText;
        private CancellationTokenSource _scanCts;

        // Step 5: Completion controls
        private TextBlock _summaryTvText;
        private CheckBox _startupCheck;

        private bool _completedFired = false;

        public OnboardingWindow(AppConfig config, SamsungTvClient client, Action onCompleted)
        {
            _config = config;
            _client = client;
            _onCompleted = onCompleted;

            Title = "Welcome to pcSam";
            Width = 804;
            Height = 548;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = true;
            Topmost = true;
            FontFamily = new FontFamily("Segoe UI");

            BuildUi();
            WireEvents();
            GoToStep(0);
        }

        private void WireEvents()
        {
            Loaded += delegate
            {
                try
                {
                    IntPtr hwnd = new WindowInteropHelper(this).Handle;
                    if (hwnd != IntPtr.Zero) SetForegroundWindow(hwnd);
                }
                catch { }
                Activate();
                Focus();
            };

            PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (Keyboard.FocusedElement is TextBox) return;
                if (e.Key == Key.Right && _stepIndex < TotalSteps - 1)
                {
                    e.Handled = true;
                    GoToStep(_stepIndex + 1);
                }
                else if (e.Key == Key.Left && _stepIndex > 0)
                {
                    e.Handled = true;
                    GoToStep(_stepIndex - 1);
                }
                else if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    FinishOnboarding();
                }
            };

            _client.StatusChanged += OnClientStatusChanged;
            Closed += delegate
            {
                _client.StatusChanged -= OnClientStatusChanged;
                if (_scanCts != null) { try { _scanCts.Cancel(); _scanCts.Dispose(); } catch { } _scanCts = null; }
            };
        }

        private void OnClientStatusChanged(object sender, TvStatusEventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                UpdatePairStatus(e.State, e.Message);
            }));
        }

        private void BuildUi()
        {
            // Deep Tizen Smart Hub gradient backdrop with ambient glow
            LinearGradientBrush bgGrad = new LinearGradientBrush();
            bgGrad.StartPoint = new Point(0, 0);
            bgGrad.EndPoint = new Point(1, 1);
            bgGrad.GradientStops.Add(new GradientStop(Color.FromRgb(8, 13, 26), 0.0));
            bgGrad.GradientStops.Add(new GradientStop(Color.FromRgb(12, 22, 43), 0.55));
            bgGrad.GradientStops.Add(new GradientStop(Color.FromRgb(8, 12, 24), 1.0));

            Border shell = new Border();
            shell.Margin = new Thickness(14);
            shell.CornerRadius = new CornerRadius(24);
            shell.Background = bgGrad;
            shell.BorderBrush = B("#2B3F66");
            shell.BorderThickness = new Thickness(1.2);
            shell.ClipToBounds = true;
            shell.Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 28,
                ShadowDepth = 6,
                Opacity = 0.72
            };

            Grid shellLayer = new Grid();

            // Subtle ambient radial blue glow (signature Tizen TV atmosphere)
            Ellipse glow1 = new Ellipse
            {
                Width = 420,
                Height = 420,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -190, -140, 0),
                IsHitTestVisible = false,
                Fill = new RadialGradientBrush(
                    Color.FromArgb(62, 31, 122, 255),
                    Color.FromArgb(0, 31, 122, 255))
            };
            shellLayer.Children.Add(glow1);

            Ellipse glow2 = new Ellipse
            {
                Width = 360,
                Height = 360,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(-140, 0, 0, -170),
                IsHitTestVisible = false,
                Fill = new RadialGradientBrush(
                    Color.FromArgb(40, 56, 189, 248),
                    Color.FromArgb(0, 56, 189, 248))
            };
            shellLayer.Children.Add(glow2);

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header bar
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Slides
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Footer nav

            // 1. TOP BAR (Tizen Hub header style)
            Border topBar = new Border
            {
                Padding = new Thickness(26, 16, 20, 8),
                Background = Brushes.Transparent
            };
            topBar.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed) { try { DragMove(); } catch { } }
            };

            Grid topGrid = new Grid();
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Brand pill
            StackPanel brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Border logoBadge = new Border
            {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(9),
                Background = TizenBlue,
                Margin = new Thickness(0, 0, 10, 0),
                Child = CreateIconPath("M8,3 L16,3 A2,2 0 0,1 18,5 L18,19 A2,2 0 0,1 16,21 L8,21 A2,2 0 0,1 6,19 L6,5 A2,2 0 0,1 8,3 Z M12,7.5 L12,7.6 M10,12.5 A2,2 0 1,0 14,12.5 A2,2 0 1,0 10,12.5", Brushes.White, 15, 15, 1.8)
            };
            brand.Children.Add(logoBadge);
            brand.Children.Add(new TextBlock { Text = "pcSam", FontSize = 15, FontWeight = FontWeights.Bold, Foreground = TizenText, VerticalAlignment = VerticalAlignment.Center });
            brand.Children.Add(new TextBlock { Text = "  ·  Setup Tour", FontSize = 12.5, Foreground = TizenSub, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(brand, 0);
            topGrid.Children.Add(brand);

            // Step pill dots centered
            StackPanel dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            for (int i = 0; i < TotalSteps; i++)
            {
                int idx = i;
                Border dot = new Border
                {
                    Height = 6,
                    Width = i == 0 ? 22 : 8,
                    CornerRadius = new CornerRadius(3),
                    Background = i == 0 ? TizenText : B("#334155"),
                    Margin = new Thickness(3, 0, 3, 0),
                    Cursor = Cursors.Hand
                };
                dot.MouseLeftButtonDown += delegate { GoToStep(idx); };
                _stepDots[i] = dot;
                dots.Children.Add(dot);
            }
            Grid.SetColumn(dots, 1);
            topGrid.Children.Add(dots);

            // Top right: step count + close button
            StackPanel topRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _stepCounterText = new TextBlock { Text = "1 / 5", FontSize = 11.5, Foreground = TizenSub, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            topRight.Children.Add(_stepCounterText);

            Button closeBtn = new Button
            {
                Width = 28,
                Height = 28,
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                ToolTip = "Close tour & open remote",
                Content = CreateIconPath("M6,6 L18,18 M18,6 L6,18", TizenSub, 12, 12, 2.0),
                Template = CreatePillTemplate(14, B("#1E293B"), B("#334155"))
            };
            closeBtn.Click += delegate { FinishOnboarding(); };
            topRight.Children.Add(closeBtn);
            Grid.SetColumn(topRight, 2);
            topGrid.Children.Add(topRight);

            topBar.Child = topGrid;
            Grid.SetRow(topBar, 0);
            root.Children.Add(topBar);

            // 2. SLIDE CONTENT HOST
            _slideHost = new Grid { Margin = new Thickness(26, 8, 26, 8) };
            _stepSlides[0] = BuildWelcomeSlide();
            _stepSlides[1] = BuildTourRemoteSlide();
            _stepSlides[2] = BuildTourKeysThemesSlide();
            _stepSlides[3] = BuildConnectTvSlide();
            _stepSlides[4] = BuildReadySlide();

            for (int i = 0; i < TotalSteps; i++)
            {
                _stepSlides[i].Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
                _slideHost.Children.Add(_stepSlides[i]);
            }
            Grid.SetRow(_slideHost, 1);
            root.Children.Add(_slideHost);

            // 3. FOOTER NAVIGATION (Tizen pill buttons)
            Border footer = new Border { Padding = new Thickness(26, 10, 26, 18), Background = Brushes.Transparent };
            Grid fg = new Grid();
            fg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            fg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            fg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _skipBtn = new Button
            {
                Content = "Skip Tour",
                Height = 34,
                Padding = new Thickness(14, 0, 14, 0),
                FontSize = 12,
                Foreground = TizenSub,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Template = CreatePillTemplate(17, B("#18253E"), B("#223456"))
            };
            _skipBtn.Click += delegate { FinishOnboarding(); };
            Grid.SetColumn(_skipBtn, 0);
            fg.Children.Add(_skipBtn);

            StackPanel rightNav = new StackPanel { Orientation = Orientation.Horizontal };
            _backBtn = new Button
            {
                Content = "←  Back",
                Height = 36,
                Padding = new Thickness(18, 0, 18, 0),
                Margin = new Thickness(0, 0, 10, 0),
                FontSize = 12.2,
                FontWeight = FontWeights.SemiBold,
                Foreground = TizenText,
                Background = B("#16233B"),
                BorderBrush = TizenTileBorder,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Template = CreatePillTemplate(18, B("#213354"), B("#2C436E"))
            };
            _backBtn.Click += delegate { if (_stepIndex > 0) GoToStep(_stepIndex - 1); };
            rightNav.Children.Add(_backBtn);

            _nextBtn = new Button
            {
                Content = "Get Started  →",
                Height = 36,
                Padding = new Thickness(24, 0, 24, 0),
                FontSize = 12.5,
                FontWeight = FontWeights.Bold,
                Foreground = B("#07101F"),
                Background = TizenText,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Template = CreatePillTemplate(18, B("#E2E8F0"), B("#CBD5E1"))
            };
            _nextBtn.Click += delegate
            {
                if (_stepIndex < TotalSteps - 1) GoToStep(_stepIndex + 1);
                else FinishOnboarding();
            };
            rightNav.Children.Add(_nextBtn);

            Grid.SetColumn(rightNav, 2);
            fg.Children.Add(rightNav);

            footer.Child = fg;
            Grid.SetRow(footer, 2);
            root.Children.Add(footer);

            shellLayer.Children.Add(root);
            shell.Child = shellLayer;
            Content = shell;
        }

        // ==================== SLIDE 1: WELCOME ====================
        private Border BuildWelcomeSlide()
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.05, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });

            StackPanel left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 22, 0) };
            left.Children.Add(CreateTagPill("SAMSUNG IP REMOTE  •  WINDOWS"));
            left.Children.Add(new TextBlock
            {
                Text = "Control your TV\nright from your PC.",
                FontSize = 31,
                FontWeight = FontWeights.SemiBold,
                Foreground = TizenText,
                LineHeight = 38,
                Margin = new Thickness(0, 12, 0, 10)
            });
            left.Children.Add(new TextBlock
            {
                Text = "A native 238 KB tray remote styled like a real TV controller — with floating volume control, Windows media sync, installed TV apps, and 6 themes.",
                FontSize = 12.5,
                Foreground = TizenSub,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 19,
                Margin = new Thickness(0, 0, 0, 18)
            });

            // 3 compact Tizen Smart Hub highlight tiles
            Grid pills = new Grid();
            pills.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            pills.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            pills.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            UIElement t1 = CreateMiniFeatureTile("Tray Icon", "Always 1 click away");
            Grid.SetColumn(t1, 0); pills.Children.Add(t1);
            UIElement t2 = CreateMiniFeatureTile("100% Local", "Direct Wi-Fi control");
            ((FrameworkElement)t2).Margin = new Thickness(6, 0, 6, 0);
            Grid.SetColumn(t2, 1); pills.Children.Add(t2);
            UIElement t3 = CreateMiniFeatureTile("Zero Bloat", "Single native .exe");
            Grid.SetColumn(t3, 2); pills.Children.Add(t3);
            left.Children.Add(pills);

            Grid.SetColumn(left, 0);
            g.Children.Add(left);

            // Right hero preview card with embedded hero-mockup.png
            Border heroCard = new Border
            {
                CornerRadius = new CornerRadius(18),
                Background = B("#0B1324"),
                BorderBrush = TizenTileBorder,
                BorderThickness = new Thickness(1.2),
                Padding = new Thickness(8),
                VerticalAlignment = VerticalAlignment.Center
            };
            heroCard.Child = LoadTourImage("hero-mockup.png", 360, 250);
            Grid.SetColumn(heroCard, 1);
            g.Children.Add(heroCard);

            return new Border { Child = g };
        }

        // ==================== SLIDE 2: REMOTE & VOLUME TOUR ====================
        private Border BuildTourRemoteSlide()
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.75, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });

            Border imgCard = new Border
            {
                CornerRadius = new CornerRadius(18),
                Background = B("#0A1020"),
                BorderBrush = TizenTileBorder,
                BorderThickness = new Thickness(1.2),
                Padding = new Thickness(12),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            imgCard.Child = LoadTourImage("remote-obsidian.png", 170, 322);
            Grid.SetColumn(imgCard, 0);
            g.Children.Add(imgCard);

            StackPanel right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 0, 0) };
            right.Children.Add(CreateTagPill("TOUR  •  1 OF 2"));
            right.Children.Add(new TextBlock
            {
                Text = "Everything you reach for first.",
                FontSize = 21.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = TizenText,
                Margin = new Thickness(0, 7, 0, 10)
            });

            right.Children.Add(CreateTizenInfoCard("Taskbar Hidden Icons (^)", "pcSam lives cleanly in your system tray with a live status dot. Left-click to pop it open; right-click for quick Volume, Play/Pause, or Power."));
            right.Children.Add(CreateTizenInfoCard("Floating Volume Slider", "Tap VOL+, VOL−, or Mute and a sleek external slider pops out beside the rocker — drag to set real TV volume via UPnP."));
            right.Children.Add(CreateTizenInfoCard("Morphing Play / Pause & Mute", "Play switches from a bold squircle to a compact circle while playing. Mute inverts clearly so you always know the state."));
            right.Children.Add(CreateTizenInfoCard("Full Keyboard Control", "Use Arrows, Enter, Esc/Back, Space (Play/Pause), +/− (Vol), PageUp/Down (Ch), M (Mute), H (Home), and 0–9."));

            Grid.SetColumn(right, 1);
            g.Children.Add(right);

            return new Border { Child = g };
        }

        // ==================== SLIDE 3: KEYS, APPS & THEMES TOUR ====================
        private Border BuildTourKeysThemesSlide()
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.18, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.82, GridUnitType.Star) });

            StackPanel left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
            left.Children.Add(CreateTagPill("TOUR  •  2 OF 2"));
            left.Children.Add(new TextBlock
            {
                Text = "Apps, Media Center & Themes.",
                FontSize = 23,
                FontWeight = FontWeights.SemiBold,
                Foreground = TizenText,
                Margin = new Thickness(0, 8, 0, 12)
            });

            left.Children.Add(CreateTizenInfoCard("Installed TV Apps & Custom Pins", "Every app on your TV appears in the Keys tab. Right-click any app to Pin/Unpin, and right-click pinned icons on Remote to reorder."));
            left.Children.Add(CreateTizenInfoCard("Now Playing & Windows Control Center", "See active TV media/apps on the Keys tab and control playback straight from Windows Quick Settings (Win + A) or media keys."));

            // Mini embedded themes-showcase preview
            Border themesCard = new Border
            {
                CornerRadius = new CornerRadius(14),
                Background = B("#0A1020"),
                BorderBrush = TizenTileBorder,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6),
                Margin = new Thickness(0, 4, 0, 0)
            };
            themesCard.Child = LoadTourImage("themes-showcase.png", 386, 152);
            left.Children.Add(themesCard);

            Grid.SetColumn(left, 0);
            g.Children.Add(left);

            Border keysCard = new Border
            {
                CornerRadius = new CornerRadius(18),
                Background = B("#0A1020"),
                BorderBrush = TizenTileBorder,
                BorderThickness = new Thickness(1.2),
                Padding = new Thickness(10),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            keysCard.Child = LoadTourImage("keys-apps.png", 170, 322);
            Grid.SetColumn(keysCard, 1);
            g.Children.Add(keysCard);

            return new Border { Child = g };
        }

        // ==================== SLIDE 4: CONNECT SAMSUNG TV ====================
        private Border BuildConnectTvSlide()
        {
            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Top heading + 3-step Tizen TV instruction strip
            StackPanel header = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            header.Children.Add(CreateTagPill("CONNECT YOUR TV"));
            header.Children.Add(new TextBlock
            {
                Text = "Enable IP Remote & Pair",
                FontSize = 23,
                FontWeight = FontWeights.SemiBold,
                Foreground = TizenText,
                Margin = new Thickness(0, 6, 0, 8)
            });

            Grid stepsRow = new Grid();
            stepsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            stepsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            stepsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            UIElement s1 = CreateStepTile("1", "TV Settings", "General → Network");
            UIElement s2 = CreateStepTile("2", "Expert Settings", "Turn IP Remote → On");
            ((FrameworkElement)s2).Margin = new Thickness(8, 0, 8, 0);
            UIElement s3 = CreateStepTile("3", "Pair PC", "Tap Allow on TV screen");
            Grid.SetColumn(s1, 0); Grid.SetColumn(s2, 1); Grid.SetColumn(s3, 2);
            stepsRow.Children.Add(s1); stepsRow.Children.Add(s2); stepsRow.Children.Add(s3);
            header.Children.Add(stepsRow);
            Grid.SetRow(header, 0);
            g.Children.Add(header);

            // Split: Left = Scan & discovered list | Right = Manual IP + Pair status
            Grid body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.95, GridUnitType.Star) });

            Border scanTile = new Border
            {
                CornerRadius = new CornerRadius(16),
                Background = TizenTileBg,
                BorderBrush = TizenTileBorder,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(14),
                Margin = new Thickness(0, 0, 10, 0)
            };
            StackPanel sp = new StackPanel();
            Grid scanHdr = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            scanHdr.Children.Add(new TextBlock { Text = "AUTO-DISCOVER ON WI-FI", FontSize = 10, FontWeight = FontWeights.Bold, Foreground = TizenSub, VerticalAlignment = VerticalAlignment.Center });
            _scanBtn = new Button
            {
                Content = "Scan Wi-Fi",
                Height = 28,
                Padding = new Thickness(14, 0, 14, 0),
                HorizontalAlignment = HorizontalAlignment.Right,
                FontSize = 11.2,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                Background = TizenBlue,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Template = CreatePillTemplate(14, TizenBlueHover, B("#155ED1"))
            };
            _scanBtn.Click += async delegate { await RunScanAsync(); };
            scanHdr.Children.Add(_scanBtn);
            sp.Children.Add(scanHdr);

            _scanStatus = new TextBlock
            {
                Text = "Click Scan Wi-Fi to find your Samsung TV automatically.",
                FontSize = 11,
                Foreground = TizenSub,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            };
            sp.Children.Add(_scanStatus);

            ScrollViewer sv = new ScrollViewer { MaxHeight = 128, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _tvListPanel = new StackPanel();
            sv.Content = _tvListPanel;
            sp.Children.Add(sv);
            scanTile.Child = sp;
            Grid.SetColumn(scanTile, 0);
            body.Children.Add(scanTile);

            Border manualTile = new Border
            {
                CornerRadius = new CornerRadius(16),
                Background = TizenTileBg,
                BorderBrush = TizenTileBorder,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(14)
            };
            StackPanel mp = new StackPanel();
            mp.Children.Add(new TextBlock { Text = "OR ENTER TV IP MANUALLY", FontSize = 10, FontWeight = FontWeights.Bold, Foreground = TizenSub, Margin = new Thickness(0, 0, 0, 8) });
            _ipBox = new TextBox
            {
                Text = _config.TvIp ?? "",
                Height = 34,
                FontSize = 13,
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 0, 0, 10),
                Background = B("#080E1C"),
                Foreground = TizenText,
                CaretBrush = TizenBlue,
                BorderBrush = TizenTileBorder,
                BorderThickness = new Thickness(1),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            mp.Children.Add(_ipBox);

            _pairBtn = new Button
            {
                Content = "Connect & Pair",
                Height = 36,
                FontSize = 12.2,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                Background = TizenBlue,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Template = CreatePillTemplate(18, TizenBlueHover, B("#155ED1"))
            };
            _pairBtn.Click += async delegate { await ConnectEnteredIpAsync(); };
            mp.Children.Add(_pairBtn);

            _pairStatusBadge = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = B("#0B1426"),
                BorderBrush = TizenTileBorder,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 10, 0, 0)
            };
            StackPanel ps = new StackPanel { Orientation = Orientation.Horizontal };
            _pairDot = new Ellipse { Width = 8, Height = 8, Fill = TizenMuted, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            _pairStatusText = new TextBlock { Text = "Not connected yet (you can skip too)", FontSize = 10.6, Foreground = TizenSub, TextWrapping = TextWrapping.Wrap, MaxWidth = 220 };
            ps.Children.Add(_pairDot);
            ps.Children.Add(_pairStatusText);
            _pairStatusBadge.Child = ps;
            mp.Children.Add(_pairStatusBadge);

            manualTile.Child = mp;
            Grid.SetColumn(manualTile, 1);
            body.Children.Add(manualTile);

            Grid.SetRow(body, 1);
            g.Children.Add(body);

            return new Border { Child = g };
        }

        // ==================== SLIDE 5: ALL SET ====================
        private Border BuildReadySlide()
        {
            StackPanel sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 540 };
            Border badge = new Border
            {
                Width = 62,
                Height = 62,
                CornerRadius = new CornerRadius(31),
                Background = TizenBlueSoft,
                BorderBrush = TizenBlue,
                BorderThickness = new Thickness(2),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 14),
                Child = CreateIconPath("M4,12 L10,18 L20,6", Brushes.White, 28, 28, 2.8)
            };
            sp.Children.Add(badge);

            sp.Children.Add(new TextBlock
            {
                Text = "You're all set!",
                FontSize = 30,
                FontWeight = FontWeights.SemiBold,
                Foreground = TizenText,
                HorizontalAlignment = HorizontalAlignment.Center
            });

            _summaryTvText = new TextBlock
            {
                Text = "pcSam is ready in your taskbar tray.",
                FontSize = 13,
                Foreground = TizenSub,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 20)
            };
            sp.Children.Add(_summaryTvText);

            Border infoTile = new Border
            {
                CornerRadius = new CornerRadius(16),
                Background = TizenTileBg,
                BorderBrush = TizenTileBorder,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(20, 14, 20, 14),
                Margin = new Thickness(0, 0, 0, 16)
            };
            StackPanel tileStack = new StackPanel();
            tileStack.Children.Add(new TextBlock
            {
                Text = "Where to find pcSam later",
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = TizenText,
                Margin = new Thickness(0, 0, 0, 4)
            });
            tileStack.Children.Add(new TextBlock
            {
                Text = "After closing the remote, it stays in the taskbar hidden icons area (^). Left-click the remote icon anytime to open it — or replay this tour from Settings.",
                FontSize = 11.2,
                Foreground = TizenSub,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 16.5,
                Margin = new Thickness(0, 0, 0, 12)
            });

            _startupCheck = new CheckBox
            {
                Content = "Start pcSam automatically with Windows",
                FontSize = 11.8,
                Foreground = TizenText,
                IsChecked = AppConfig.IsAutoStartEnabled(),
                Cursor = Cursors.Hand
            };
            _startupCheck.Click += delegate
            {
                bool desired = _startupCheck.IsChecked == true;
                if (AppConfig.SetAutoStart(desired))
                {
                    _config.StartWithWindows = desired;
                    _config.Save();
                }
                else
                {
                    _startupCheck.IsChecked = !desired;
                }
            };
            tileStack.Children.Add(_startupCheck);
            infoTile.Child = tileStack;
            sp.Children.Add(infoTile);

            return new Border { Child = sp };
        }

        // ==================== ACTIONS ====================
        public void GoToStep(int index)
        {
            if (index < 0) index = 0;
            if (index >= TotalSteps) index = TotalSteps - 1;
            _stepIndex = index;

            for (int i = 0; i < TotalSteps; i++)
            {
                _stepSlides[i].Visibility = (i == index) ? Visibility.Visible : Visibility.Collapsed;
                _stepDots[i].Width = (i == index) ? 24 : 8;
                _stepDots[i].Background = (i == index) ? TizenText : B("#334155");
            }

            _stepCounterText.Text = string.Format("{0} / {1}", index + 1, TotalSteps);
            _backBtn.Visibility = (index > 0) ? Visibility.Visible : Visibility.Collapsed;
            _skipBtn.Visibility = (index < TotalSteps - 1) ? Visibility.Visible : Visibility.Collapsed;

            if (index == 0) _nextBtn.Content = "Get Started  →";
            else if (index == TotalSteps - 1) _nextBtn.Content = "Open pcSam Remote  →";
            else if (index == 3) _nextBtn.Content = _client.IsConnected ? "Continue  →" : "Skip / Next  →";
            else _nextBtn.Content = "Next  →";

            if (index == 3)
            {
                UpdatePairStatus(_client.State, _client.StatusMessage);
            }
            if (index == 4)
            {
                if (_client.IsConnected)
                {
                    _summaryTvText.Text = string.Format("Connected to {0} ({1}). Click below to open your remote.",
                        string.IsNullOrWhiteSpace(_config.TvName) ? "Samsung TV" : _config.TvName, _config.TvIp);
                }
                else
                {
                    _summaryTvText.Text = "You can connect your Samsung TV anytime from the Settings tab inside the remote.";
                }
            }
        }

        private async Task RunScanAsync()
        {
            if (_scanCts != null) { try { _scanCts.Cancel(); _scanCts.Dispose(); } catch { } }
            _scanCts = new CancellationTokenSource();

            _scanBtn.IsEnabled = false;
            _scanBtn.Content = "Scanning...";
            _tvListPanel.Children.Clear();
            _scanStatus.Text = "Searching local Wi-Fi for Samsung TVs...";

            Progress<string> prog = new Progress<string>(delegate(string m) { _scanStatus.Text = m; });
            List<TvDeviceInfo> devices = new List<TvDeviceInfo>();
            try { devices = await TvDiscovery.DiscoverAsync(prog, _scanCts.Token); } catch { }

            _scanBtn.IsEnabled = true;
            _scanBtn.Content = "Scan Wi-Fi";

            if (devices.Count == 0)
            {
                _scanStatus.Text = "No TVs found automatically. Make sure TV is ON with IP Remote enabled, or enter its IP on the right.";
                return;
            }

            _scanStatus.Text = string.Format("Found {0} Samsung TV(s). Click one to pair:", devices.Count);
            foreach (TvDeviceInfo tv in devices)
            {
                TvDeviceInfo cap = tv;
                Button card = new Button
                {
                    Margin = new Thickness(0, 0, 0, 6),
                    Padding = new Thickness(12, 8, 12, 8),
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Background = TizenBlueSoft,
                    BorderBrush = TizenBlue,
                    BorderThickness = new Thickness(1.2),
                    Cursor = Cursors.Hand,
                    Template = CreatePillTemplate(12, B("#1E3A6E"), B("#172D56"))
                };
                StackPanel sp = new StackPanel();
                sp.Children.Add(new TextBlock { Text = cap.Name, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = TizenText });
                sp.Children.Add(new TextBlock { Text = cap.Ip + (string.IsNullOrWhiteSpace(cap.ModelName) ? "" : "  ·  " + cap.ModelName), FontSize = 10, Foreground = TizenSub });
                card.Content = sp;
                card.Click += async delegate
                {
                    _ipBox.Text = cap.Ip;
                    _config.TvName = cap.Name;
                    _config.TvMac = cap.WifiMac ?? "";
                    _config.TvModel = cap.ModelName ?? "";
                    await ConnectEnteredIpAsync();
                };
                _tvListPanel.Children.Add(card);
            }
        }

        private async Task ConnectEnteredIpAsync()
        {
            string ip = (_ipBox.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(ip))
            {
                UpdatePairStatus(ConnectionState.Error, "Enter a TV IP address or click Scan Wi-Fi.");
                return;
            }

            string prev = _config.TvIp;
            _config.TvIp = ip;
            if (!string.Equals(prev, ip, StringComparison.OrdinalIgnoreCase))
            {
                _config.AuthToken = AppConfig.GetTokenForIp(_config, ip);
            }
            _config.Save();

            _pairBtn.IsEnabled = false;
            UpdatePairStatus(ConnectionState.WaitingForApproval, "Connecting — tap Allow on your TV screen...");
            bool ok = await _client.ConnectAsync(_config.TvIp, _config.Port, _config.AuthToken, _config.ClientName);
            _pairBtn.IsEnabled = true;

            if (ok)
            {
                UpdatePairStatus(ConnectionState.Connected, "Connected! Click Continue.");
                if (_stepIndex == 3) _nextBtn.Content = "Continue  →";
            }
            else
            {
                UpdatePairStatus(ConnectionState.Error, _client.StatusMessage);
            }
        }

        private void UpdatePairStatus(ConnectionState state, string msg)
        {
            if (_pairDot == null || _pairStatusText == null) return;
            switch (state)
            {
                case ConnectionState.Connected:
                    _pairDot.Fill = TizenGreen;
                    _pairStatusBadge.BorderBrush = TizenGreen;
                    _pairStatusText.Text = "Connected to " + (_config.TvIp ?? "TV") + "!";
                    _pairStatusText.Foreground = TizenText;
                    if (_stepIndex == 3 && _nextBtn != null) _nextBtn.Content = "Continue  →";
                    break;
                case ConnectionState.Connecting:
                case ConnectionState.WaitingForApproval:
                    _pairDot.Fill = TizenAmber;
                    _pairStatusBadge.BorderBrush = TizenAmber;
                    _pairStatusText.Text = string.IsNullOrWhiteSpace(msg) ? "Press Allow on your TV screen..." : msg;
                    _pairStatusText.Foreground = TizenText;
                    break;
                case ConnectionState.Error:
                    _pairDot.Fill = TizenRed;
                    _pairStatusBadge.BorderBrush = TizenRed;
                    _pairStatusText.Text = string.IsNullOrWhiteSpace(msg) ? "Could not connect." : msg;
                    _pairStatusText.Foreground = TizenText;
                    break;
                default:
                    _pairDot.Fill = TizenMuted;
                    _pairStatusBadge.BorderBrush = TizenTileBorder;
                    _pairStatusText.Text = "Not connected yet (you can skip too)";
                    _pairStatusText.Foreground = TizenSub;
                    break;
            }
        }

        private void FinishOnboarding()
        {
            if (_completedFired) return;
            _completedFired = true;
            _config.HasCompletedOnboarding = true;
            _config.HasShownWelcome = true;
            _config.Save();
            try { Hide(); } catch { }
            try { Close(); } catch { }
            if (_onCompleted != null) _onCompleted();
        }

        // ==================== UI HELPERS ====================
        private static UIElement CreateTagPill(string text)
        {
            return new Border
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                CornerRadius = new CornerRadius(10),
                Background = TizenBlueSoft,
                BorderBrush = B("#2C4F8A"),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 3, 10, 3),
                Child = new TextBlock { Text = text, FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = B("#93C5FD") }
            };
        }

        private static UIElement CreateMiniFeatureTile(string title, string sub)
        {
            return new Border
            {
                CornerRadius = new CornerRadius(12),
                Background = TizenTileBg,
                BorderBrush = TizenTileBorder,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 8, 10, 8),
                Child = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = title, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = TizenText },
                        new TextBlock { Text = sub, FontSize = 9.3, Foreground = TizenSub, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) }
                    }
                }
            };
        }

        private static UIElement CreateTizenInfoCard(string title, string body)
        {
            return new Border
            {
                CornerRadius = new CornerRadius(14),
                Background = TizenTileBg,
                BorderBrush = TizenTileBorder,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(14, 7.5, 14, 7.5),
                Margin = new Thickness(0, 0, 0, 6.5),
                Child = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = TizenText },
                        new TextBlock { Text = body, FontSize = 10.6, Foreground = TizenSub, TextWrapping = TextWrapping.Wrap, LineHeight = 15, Margin = new Thickness(0, 2, 0, 0) }
                    }
                }
            };
        }

        private static UIElement CreateStepTile(string num, string title, string sub)
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Border badge = new Border
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(13),
                Background = TizenBlue,
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = num, FontSize = 12, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            Grid.SetColumn(badge, 0);
            g.Children.Add(badge);

            StackPanel sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new TextBlock { Text = title, FontSize = 11.2, FontWeight = FontWeights.SemiBold, Foreground = TizenText });
            sp.Children.Add(new TextBlock { Text = sub, FontSize = 9.8, Foreground = TizenSub });
            Grid.SetColumn(sp, 1);
            g.Children.Add(sp);

            return new Border
            {
                CornerRadius = new CornerRadius(12),
                Background = TizenTileBg,
                BorderBrush = TizenTileBorder,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 8, 10, 8),
                Child = g
            };
        }

        private static UIElement LoadTourImage(string resourceFileName, double maxWidth, double maxHeight)
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream(resourceFileName))
                {
                    if (s != null)
                    {
                        BitmapImage bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.StreamSource = s;
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.EndInit();
                        bmp.Freeze();

                        Image img = new Image
                        {
                            Source = bmp,
                            MaxWidth = maxWidth,
                            MaxHeight = maxHeight,
                            Stretch = Stretch.Uniform
                        };
                        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                        return img;
                    }
                }
            }
            catch { }

            return new TextBlock
            {
                Text = resourceFileName,
                Foreground = TizenMuted,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private static System.Windows.Shapes.Path CreateIconPath(string data, Brush stroke, double w, double h, double thickness)
        {
            return new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(data),
                Stroke = stroke,
                StrokeThickness = thickness,
                Width = w,
                Height = h,
                Stretch = Stretch.Uniform,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private static ControlTemplate CreatePillTemplate(double radius, Brush hoverBg, Brush pressBg)
        {
            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bd";
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, new TemplateBindingExtension(Button.HorizontalContentAlignmentProperty));
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, new TemplateBindingExtension(Button.VerticalContentAlignmentProperty));
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            Trigger hover = new Trigger { Property = Button.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, hoverBg, "bd"));
            tpl.Triggers.Add(hover);

            Trigger press = new Trigger { Property = Button.IsPressedProperty, Value = true };
            press.Setters.Add(new Setter(Border.BackgroundProperty, pressBg, "bd"));
            tpl.Triggers.Add(press);

            Trigger dis = new Trigger { Property = Button.IsEnabledProperty, Value = false };
            dis.Setters.Add(new Setter(UIElement.OpacityProperty, 0.55, "bd"));
            tpl.Triggers.Add(dis);

            return tpl;
        }

        private static Brush B(string hex)
        {
            return (Brush)new BrushConverter().ConvertFromString(hex);
        }
    }
}
