using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace SamsungTvRemote
{
    public class RemoteWindow : Window
    {
        private const double BaseWidth = 250;
        private const double BaseHeight = 708;

        private readonly AppConfig _config;
        private readonly SamsungTvClient _client;
        private readonly Action _onConfigChanged;
        private readonly VolumePopupWindow _volumePopup;

        private RemoteTheme _theme;
        private Border _outerShell;
        private FrameworkElement _volRockerAnchor;

        // UI Elements
        private Ellipse _statusDot;
        private TextBlock _statusSubText;
        private Button _pinButton;
        private Button _muteTopBtn;
        private TextBlock _toastText;
        private Border _toastBar;
        private DispatcherTimer _toastTimer;

        // Bottom editable TV name
        private TextBlock _tvNameLabel;
        private TextBox _tvNameEditBox;

        // Play/Pause morphing button & Mute state
        private Button _playPauseBtn;
        private bool _isPlaying = false;
        private bool _isMuted = false;

        // Now Playing on Keys tab
        private Border _nowPlayingThumbBox;
        private TextBlock _nowPlayingTitle;
        private TextBlock _nowPlayingSub;
        private Ellipse _nowPlayingDot;
        private string _lastNpThumbUrl = "";
        private string _lastNpAppName = "";

        // Pinned quick apps bar on Remote tab
        private Grid _pinnedAppsRow;

        public event Action<bool, bool> PlaybackStateChanged; // (isPlaying, isPaused)

        // Installed TV Apps grid on Keys tab
        private UniformGrid _installedAppsGrid;
        private TextBlock _appsCountText;

        // Tabs
        private Border _tabRemote;
        private Border _tabKeys;
        private Border _tabSettings;
        private Button _tabBtnRemote;
        private Button _tabBtnKeys;
        private Button _tabBtnSettings;
        private int _activeTabIndex = 0;

        // Settings tab controls
        private TextBox _ipBox;
        private TextBox _nameBox;
        private TextBox _macBox;
        private ComboBox _portCombo;
        private Button _scanBtn;
        private TextBlock _scanStatusText;
        private StackPanel _discoveredPanel;
        private StackPanel _savedTvsPanel;
        private CheckBox _autoStartCheck;
        private Button _connectBtn;
        private TextBlock _scaleReadoutText;
        private Slider _scaleSlider;
        private CancellationTokenSource _scanCts;

        // Send text box on Keys tab
        private TextBox _sendTextBox;

        // Keyboard visual flash map
        private readonly Dictionary<string, Button> _keyButtonMap = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);

        // Repeat timer for Volume / Channel / D-pad hold
        private DispatcherTimer _repeatTimer;
        private string _repeatKeyCode;
        private string _repeatLabel;
        private int _repeatTickCount;

        // Deactivation tracking for clean tray icon click toggle
        public DateTime LastDeactivatedUtc { get; private set; }

        public RemoteWindow(AppConfig config, SamsungTvClient client, Action onConfigChanged)
        {
            _config = config;
            _client = client;
            _onConfigChanged = onConfigChanged;
            _theme = ThemeCatalog.GetByName(_config.ThemeName);
            _volumePopup = new VolumePopupWindow(_client, _theme);
            LastDeactivatedUtc = DateTime.MinValue;

            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Focusable = true;
            FontFamily = new FontFamily("Segoe UI");

            if (_config.ScalePercent < 75 || _config.ScalePercent > 150) _config.ScalePercent = 100;

            BuildUi();
            ApplyScale(_config.ScalePercent, false);
            WireEvents();
            SyncConfigToSetupUi();
            UpdateConnectionStatus(_client.State, _client.StatusMessage);
            PopulatePinnedAppsRow();
            PopulateInstalledAppsGrid(_client.GetCachedInstalledApps());

            if (string.IsNullOrWhiteSpace(_config.TvIp))
            {
                SwitchTab(2);
            }
            else
            {
                SwitchTab(0);
            }
        }

        private void WireEvents()
        {
            Deactivated += delegate
            {
                LastDeactivatedUtc = DateTime.UtcNow;
                StopKeyRepeat();
                CommitTvNameEdit();
                if (!_config.PinOnTop)
                {
                    if (_volumePopup != null && _volumePopup.IsMouseOver) return;
                    HideAllPopups();
                }
            };

            LocationChanged += delegate
            {
                if (_volumePopup != null && _volumePopup.IsVisible)
                {
                    _volumePopup.PositionOutsideRemote(this, _volRockerAnchor);
                }
            };

            PreviewKeyDown += OnRemoteKeyDown;

            PreviewMouseWheel += delegate(object sender, MouseWheelEventArgs e)
            {
                if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
                {
                    e.Handled = true;
                    int delta = e.Delta > 0 ? 5 : -5;
                    int next = Math.Max(75, Math.Min(150, _config.ScalePercent + delta));
                    if (next != _config.ScalePercent)
                    {
                        _config.ScalePercent = next;
                        _config.Save();
                        ApplyScale(next, true);
                        if (_scaleSlider != null) _scaleSlider.Value = next;
                        if (_scaleReadoutText != null) _scaleReadoutText.Text = next + "%";
                        ShowToast("Scale " + next + "%");
                    }
                }
            };

            _client.StatusChanged += delegate(object sender, TvStatusEventArgs e)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    UpdateConnectionStatus(e.State, e.Message);
                }));
            };

            _client.InstalledAppsUpdated += delegate(object sender, List<InstalledApp> apps)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    PopulateInstalledAppsGrid(apps);
                }));
            };

            _client.DeviceInfoUpdated += delegate(object sender, TvDeviceInfo info)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (info == null) return;
                    bool changed = false;
                    // Only overwrite TV name automatically if user hasn't customized it from default
                    if (!string.IsNullOrWhiteSpace(info.Name) &&
                        string.Equals(_config.TvIp, info.Ip, StringComparison.OrdinalIgnoreCase) &&
                        (string.IsNullOrWhiteSpace(_config.TvName) || string.Equals(_config.TvName, "Samsung TV", StringComparison.OrdinalIgnoreCase)))
                    {
                        _config.TvName = info.Name;
                        changed = true;
                    }
                    if (!string.IsNullOrWhiteSpace(info.ModelName) && string.Equals(_config.TvIp, info.Ip, StringComparison.OrdinalIgnoreCase))
                    {
                        if (_config.TvModel != info.ModelName) { _config.TvModel = info.ModelName; changed = true; }
                    }
                    if (!string.IsNullOrWhiteSpace(info.WifiMac) && string.Equals(_config.TvIp, info.Ip, StringComparison.OrdinalIgnoreCase))
                    {
                        if (_config.TvMac != info.WifiMac) { _config.TvMac = info.WifiMac; changed = true; }
                    }
                    if (changed)
                    {
                        _config.Save();
                        SyncConfigToSetupUi();
                        if (_onConfigChanged != null) _onConfigChanged();
                    }
                }));
            };

            _toastTimer = new DispatcherTimer();
            _toastTimer.Interval = TimeSpan.FromMilliseconds(1800);
            _toastTimer.Tick += delegate
            {
                _toastTimer.Stop();
                if (_toastBar != null) _toastBar.Visibility = Visibility.Collapsed;
            };

            _repeatTimer = new DispatcherTimer();
            _repeatTimer.Tick += async delegate
            {
                if (string.IsNullOrEmpty(_repeatKeyCode))
                {
                    _repeatTimer.Stop();
                    return;
                }
                _repeatTickCount++;
                if (_repeatTickCount == 1)
                {
                    _repeatTimer.Interval = TimeSpan.FromMilliseconds(145);
                }
                await SendKeyWithFeedbackAsync(_repeatKeyCode, _repeatLabel);
            };
        }

        public void HideAllPopups()
        {
            if (_volumePopup != null) _volumePopup.HideImmediately();
            Hide();
        }

        public void UpdateNowPlayingUi(NowPlayingInfo info)
        {
            if (info == null) return;
            if (info.HasKnownPlaybackState)
            {
                _isPlaying = info.IsPlaying;
                UpdatePlayPauseVisual();
            }

            if (_nowPlayingTitle == null || _nowPlayingSub == null || _nowPlayingDot == null) return;
            if (info.HasContent)
            {
                _nowPlayingTitle.Text = !string.IsNullOrWhiteSpace(info.Title) ? info.Title : info.AppName;
                string sub = "";
                if (!string.IsNullOrWhiteSpace(info.Artist)) sub = info.Artist;
                else if (!string.IsNullOrWhiteSpace(info.AppName) && !string.Equals(_nowPlayingTitle.Text, info.AppName, StringComparison.OrdinalIgnoreCase)) sub = info.AppName;
                else if (info.HasKnownPlaybackState) sub = info.IsPlaying ? "Playing on TV" : "Paused on TV";
                else sub = (_isPlaying ? "Playing" : "Paused") + " • app blocks title";
                _nowPlayingSub.Text = sub;
                _nowPlayingDot.Fill = _isPlaying ? _theme.B(_theme.AccentBg) : _theme.B(_theme.SecondaryText);
                UpdateNowPlayingThumbnail(info.ThumbnailUrl, info.AppName);
            }
            else
            {
                _nowPlayingTitle.Text = "Nothing detected";
                _nowPlayingSub.Text = _client.IsConnected ? "No active media / app" : "Connect TV to sync";
                _nowPlayingDot.Fill = _theme.B(_theme.MutedText);
                UpdateNowPlayingThumbnail("", "");
            }
        }

        private void UpdateNowPlayingThumbnail(string thumbUrl, string appName)
        {
            if (_nowPlayingThumbBox == null) return;
            string t = thumbUrl ?? "";
            string a = appName ?? "";
            if (t == _lastNpThumbUrl && a == _lastNpAppName && _nowPlayingThumbBox.Child != null) return;
            _lastNpThumbUrl = t;
            _lastNpAppName = a;

            if (!string.IsNullOrWhiteSpace(t))
            {
                try
                {
                    Uri artUri;
                    if (Uri.TryCreate(t, UriKind.Absolute, out artUri) &&
                        (artUri.Scheme == Uri.UriSchemeHttp || artUri.Scheme == Uri.UriSchemeHttps))
                    {
                        System.Windows.Media.Imaging.BitmapImage bmp = new System.Windows.Media.Imaging.BitmapImage();
                        bmp.BeginInit();
                        bmp.UriSource = artUri;
                        bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                        bmp.EndInit();
                        _nowPlayingThumbBox.Child = new Image { Source = bmp, Stretch = Stretch.UniformToFill };
                        return;
                    }
                }
                catch { }
            }

            if (!string.IsNullOrWhiteSpace(a))
            {
                _nowPlayingThumbBox.Child = AppIcons.CreateAppIcon(a, 24, _theme.IsLight);
            }
            else
            {
                _nowPlayingThumbBox.Child = CreateIconPath("M2,4 L20,4 L20,16 L2,16 Z M8,20 L14,20", _theme.B(_theme.MutedText), 15, 15, 1.7, false);
            }
        }

        private void NotifyPlaybackStateChanged(bool playing, bool paused)
        {
            Action<bool, bool> h = PlaybackStateChanged;
            if (h != null) h(playing, paused);
        }

        public void UpdateMuteState(bool muted)
        {
            if (_isMuted == muted) return;
            _isMuted = muted;
            UpdateMuteButtonVisual();
        }

        public void ApplyTheme(string themeName)
        {
            RemoteTheme next = ThemeCatalog.GetByName(themeName);
            _theme = next;
            _config.ThemeName = next.Name;
            _config.Save();

            int savedTab = _activeTabIndex;
            string savedIp = _ipBox != null ? _ipBox.Text : _config.TvIp;
            string savedName = _nameBox != null ? _nameBox.Text : _config.TvName;
            string savedMac = _macBox != null ? _macBox.Text : _config.TvMac;
            string savedText = _sendTextBox != null ? _sendTextBox.Text : "";
            string savedNpTitle = _nowPlayingTitle != null ? _nowPlayingTitle.Text : "Nothing detected";
            string savedNpSub = _nowPlayingSub != null ? _nowPlayingSub.Text : "Connect TV to sync";

            _keyButtonMap.Clear();
            BuildUi();
            ApplyScale(_config.ScalePercent, false);
            _volumePopup.ApplyTheme(next);

            _ipBox.Text = savedIp ?? "";
            _nameBox.Text = savedName ?? "Samsung TV";
            _macBox.Text = savedMac ?? "";
            _sendTextBox.Text = savedText ?? "";
            _nowPlayingTitle.Text = savedNpTitle;
            _nowPlayingSub.Text = savedNpSub;
            if (_config.Port == 8002) _portCombo.SelectedIndex = 1;
            else if (_config.Port == 8001) _portCombo.SelectedIndex = 2;
            else _portCombo.SelectedIndex = 0;
            _autoStartCheck.IsChecked = AppConfig.IsAutoStartEnabled();
            _tvNameLabel.Text = string.IsNullOrWhiteSpace(_config.TvName) ? "Samsung TV" : _config.TvName;
            UpdatePinButtonVisual();
            UpdateMuteButtonVisual();
            UpdatePlayPauseVisual();
            UpdateConnectionStatus(_client.State, _client.StatusMessage);
            PopulatePinnedAppsRow();
            PopulateInstalledAppsGrid(_client.GetCachedInstalledApps());
            SwitchTab(savedTab);
            ShowToast("Theme: " + next.Name);
        }

        public void ApplyScale(int percent, bool keepAnchored)
        {
            if (percent < 75) percent = 75;
            if (percent > 150) percent = 150;
            double scale = percent / 100.0;

            double oldRight = Left + Width;
            double oldBottom = Top + Height;

            if (_outerShell != null)
            {
                _outerShell.LayoutTransform = new ScaleTransform(scale, scale);
            }
            Width = Math.Ceiling(BaseWidth * scale);
            Height = Math.Ceiling(BaseHeight * scale);

            if (_volumePopup != null)
            {
                _volumePopup.ApplyScale(scale);
            }

            if (keepAnchored && IsVisible)
            {
                Rect wa = SystemParameters.WorkArea;
                double newLeft = oldRight - Width;
                double newTop = oldBottom - Height;
                if (newLeft < wa.Left + 6) newLeft = wa.Left + 6;
                if (newLeft + Width > wa.Right - 6) newLeft = wa.Right - Width - 6;
                if (newTop < wa.Top + 6) newTop = wa.Top + 6;
                if (newTop + Height > wa.Bottom - 6) newTop = wa.Bottom - Height - 6;
                Left = newLeft;
                Top = newTop;
                if (_volumePopup != null && _volumePopup.IsVisible)
                {
                    _volumePopup.PositionOutsideRemote(this, _volRockerAnchor);
                }
            }
        }

        public void ReturnKeyboardFocus()
        {
            Focus();
            Keyboard.Focus(this);
        }

        public void SetPlayStateForTest(bool playing)
        {
            _isPlaying = playing;
            UpdatePlayPauseVisual();
        }

        public void SetPlayStateSynced(bool playing, bool paused)
        {
            _isPlaying = playing;
            UpdatePlayPauseVisual();
            if (_nowPlayingDot != null)
            {
                _nowPlayingDot.Fill = playing ? _theme.B(_theme.AccentBg) : _theme.B(_theme.SecondaryText);
            }
        }

        public void SetMuteStateForTest(bool muted)
        {
            _isMuted = muted;
            UpdateMuteButtonVisual();
        }

        private void BuildUi()
        {
            Resources.Remove(typeof(ToolTip));
            Resources.Add(typeof(ToolTip), CreateThemedToolTipStyle());

            _outerShell = new Border();
            _outerShell.Width = BaseWidth - 24;
            _outerShell.Height = BaseHeight - 24;
            _outerShell.Margin = new Thickness(12);
            _outerShell.CornerRadius = new CornerRadius(38);
            _outerShell.Background = _theme.BodyGradient;
            _outerShell.BorderBrush = _theme.B(_theme.RimBorder);
            _outerShell.BorderThickness = new Thickness(1.25);
            _outerShell.Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 24,
                ShadowDepth = 6,
                Opacity = _theme.IsLight ? 0.35 : 0.78
            };
            KeyboardNavigation.SetDirectionalNavigation(_outerShell, KeyboardNavigationMode.None);
            KeyboardNavigation.SetTabNavigation(_outerShell, KeyboardNavigationMode.None);

            _outerShell.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (!(e.OriginalSource is TextBox) && !(e.OriginalSource is ComboBox))
                {
                    CommitTvNameEdit();
                    ReturnKeyboardFocus();
                }
                if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource == _outerShell)
                {
                    try { DragMove(); } catch { }
                }
            };

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Minimal top bezel
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Icon-only tabs
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Content
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Editable TV name + hints/toast

            Border header = BuildHeader();
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            Border tabBar = BuildTabBar();
            Grid.SetRow(tabBar, 1);
            root.Children.Add(tabBar);

            Grid contentHost = new Grid();
            contentHost.Margin = new Thickness(14, 10, 14, 4);

            _tabRemote = BuildRemoteTab();
            _tabKeys = BuildKeysAndAppsTab();
            _tabSettings = BuildSettingsTab();

            contentHost.Children.Add(_tabRemote);
            contentHost.Children.Add(_tabKeys);
            contentHost.Children.Add(_tabSettings);

            Grid.SetRow(contentHost, 2);
            root.Children.Add(contentHost);

            Border footer = BuildBottomBezel();
            Grid.SetRow(footer, 3);
            root.Children.Add(footer);

            _outerShell.Child = root;
            Content = _outerShell;
        }

        private Border BuildHeader()
        {
            Border header = new Border();
            header.Padding = new Thickness(18, 9, 14, 4);
            header.Background = Brushes.Transparent;
            header.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed)
                {
                    try { DragMove(); } catch { }
                }
            };

            StackPanel outer = new StackPanel();

            Border irNotch = new Border();
            irNotch.Width = 34;
            irNotch.Height = 3.5;
            irNotch.CornerRadius = new CornerRadius(2);
            irNotch.Background = _theme.B(_theme.NotchColor);
            irNotch.HorizontalAlignment = HorizontalAlignment.Center;
            irNotch.Margin = new Thickness(0, 0, 0, 7);
            outer.Children.Add(irNotch);

            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Clean status indicator ONLY (TV name moved to bottom!)
            StackPanel statusLine = new StackPanel();
            statusLine.Orientation = Orientation.Horizontal;
            statusLine.VerticalAlignment = VerticalAlignment.Center;

            _statusDot = new Ellipse();
            _statusDot.Width = 6.5;
            _statusDot.Height = 6.5;
            _statusDot.Fill = Brushes.Transparent;
            _statusDot.Stroke = _theme.B(_theme.MutedText);
            _statusDot.StrokeThickness = 1.4;
            _statusDot.Margin = new Thickness(0, 0, 5, 0);
            _statusDot.VerticalAlignment = VerticalAlignment.Center;
            statusLine.Children.Add(_statusDot);

            _statusSubText = new TextBlock();
            _statusSubText.Text = "Standby";
            _statusSubText.FontSize = 9.6;
            _statusSubText.Foreground = _theme.B(_theme.SecondaryText);
            _statusSubText.TextTrimming = TextTrimming.CharacterEllipsis;
            _statusSubText.MaxWidth = 128;
            statusLine.Children.Add(_statusSubText);

            Grid.SetColumn(statusLine, 0);
            grid.Children.Add(statusLine);

            // Right icons: Pin & Close ONLY (quick theme toggle removed!)
            StackPanel rightBtns = new StackPanel();
            rightBtns.Orientation = Orientation.Horizontal;
            rightBtns.VerticalAlignment = VerticalAlignment.Center;

            _pinButton = CreateHeaderIconButton(
                "M12,2 L12,10 M8,4 L16,4 L15,10 L17,12 L7,12 L9,10 Z M12,12 L12,20",
                _config.PinOnTop ? "Unpin remote" : "Pin remote open",
                _config.PinOnTop);
            _pinButton.Click += delegate
            {
                _config.PinOnTop = !_config.PinOnTop;
                _config.Save();
                UpdatePinButtonVisual();
                ShowToast(_config.PinOnTop ? "Pinned open" : "Auto-hide enabled");
            };
            rightBtns.Children.Add(_pinButton);

            Button hideBtn = CreateHeaderIconButton("M6,6 L18,18 M18,6 L6,18", "Hide to taskbar tray", false);
            hideBtn.Margin = new Thickness(2, 0, 0, 0);
            hideBtn.Click += delegate { HideAllPopups(); };
            rightBtns.Children.Add(hideBtn);

            Grid.SetColumn(rightBtns, 1);
            grid.Children.Add(rightBtns);

            outer.Children.Add(grid);
            header.Child = outer;
            return header;
        }

        private Border BuildBottomBezel()
        {
            Border footer = new Border();
            footer.Margin = new Thickness(16, 8, 16, 14);
            StackPanel sp = new StackPanel();

            // Editable TV Name right above the keyboard hints!
            Grid nameHost = new Grid();
            nameHost.Margin = new Thickness(0, 0, 0, 3);
            nameHost.HorizontalAlignment = HorizontalAlignment.Center;

            _tvNameLabel = new TextBlock();
            _tvNameLabel.Text = string.IsNullOrWhiteSpace(_config.TvName) ? "Samsung TV" : _config.TvName;
            _tvNameLabel.FontSize = 10.6;
            _tvNameLabel.FontWeight = FontWeights.SemiBold;
            _tvNameLabel.Foreground = _theme.B(_theme.SecondaryText);
            _tvNameLabel.HorizontalAlignment = HorizontalAlignment.Center;
            _tvNameLabel.TextTrimming = TextTrimming.CharacterEllipsis;
            _tvNameLabel.MaxWidth = 175;
            _tvNameLabel.Cursor = Cursors.IBeam;
            _tvNameLabel.ToolTip = "Click to rename TV";
            _tvNameLabel.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                StartTvNameEdit();
            };
            nameHost.Children.Add(_tvNameLabel);

            _tvNameEditBox = new TextBox();
            _tvNameEditBox.Visibility = Visibility.Collapsed;
            _tvNameEditBox.Width = 158;
            _tvNameEditBox.Height = 20;
            _tvNameEditBox.FontSize = 10.2;
            _tvNameEditBox.Padding = new Thickness(4, 0, 4, 0);
            _tvNameEditBox.TextAlignment = TextAlignment.Center;
            _tvNameEditBox.VerticalContentAlignment = VerticalAlignment.Center;
            _tvNameEditBox.Background = _theme.B(_theme.InputBg);
            _tvNameEditBox.Foreground = _theme.B(_theme.PrimaryText);
            _tvNameEditBox.CaretBrush = _theme.B(_theme.AccentBg);
            _tvNameEditBox.BorderBrush = _theme.B(_theme.AccentBg);
            _tvNameEditBox.BorderThickness = new Thickness(1);
            _tvNameEditBox.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    CommitTvNameEdit();
                    ReturnKeyboardFocus();
                }
                else if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    CancelTvNameEdit();
                    ReturnKeyboardFocus();
                }
            };
            _tvNameEditBox.LostFocus += delegate { CommitTvNameEdit(); };
            nameHost.Children.Add(_tvNameEditBox);
            sp.Children.Add(nameHost);

            // Hints / Toast overlay
            Grid hintHost = new Grid();
            hintHost.MinHeight = 18;

            TextBlock hintText = new TextBlock();
            hintText.Text = "↑↓←→  ·  Enter  ·  Esc  ·  Space";
            hintText.FontSize = 8.9;
            hintText.Foreground = _theme.B(_theme.MutedText);
            hintText.HorizontalAlignment = HorizontalAlignment.Center;
            hintText.VerticalAlignment = VerticalAlignment.Center;
            hintHost.Children.Add(hintText);

            _toastBar = new Border();
            _toastBar.Background = _theme.B(_theme.AccentBg);
            _toastBar.CornerRadius = new CornerRadius(9);
            _toastBar.Padding = new Thickness(8, 2, 8, 2);
            _toastBar.Visibility = Visibility.Collapsed;
            _toastBar.HorizontalAlignment = HorizontalAlignment.Stretch;

            _toastText = new TextBlock();
            _toastText.FontSize = 9.4;
            _toastText.FontWeight = FontWeights.SemiBold;
            _toastText.Foreground = _theme.B(_theme.AccentText);
            _toastText.HorizontalAlignment = HorizontalAlignment.Center;
            _toastText.TextTrimming = TextTrimming.CharacterEllipsis;
            _toastBar.Child = _toastText;
            hintHost.Children.Add(_toastBar);

            sp.Children.Add(hintHost);
            footer.Child = sp;
            return footer;
        }

        private void StartTvNameEdit()
        {
            if (_tvNameEditBox == null || _tvNameLabel == null) return;
            _tvNameEditBox.Text = _config.TvName ?? "Samsung TV";
            _tvNameLabel.Visibility = Visibility.Collapsed;
            _tvNameEditBox.Visibility = Visibility.Visible;
            _tvNameEditBox.Focus();
            _tvNameEditBox.SelectAll();
        }

        private void CommitTvNameEdit()
        {
            if (_tvNameEditBox == null || _tvNameEditBox.Visibility != Visibility.Visible) return;
            string next = (_tvNameEditBox.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(next)) next = "Samsung TV";
            _config.TvName = next;
            _config.Save();
            _tvNameLabel.Text = next;
            if (_nameBox != null) _nameBox.Text = next;
            _tvNameEditBox.Visibility = Visibility.Collapsed;
            _tvNameLabel.Visibility = Visibility.Visible;
            if (_onConfigChanged != null) _onConfigChanged();
        }

        private void CancelTvNameEdit()
        {
            if (_tvNameEditBox == null) return;
            _tvNameEditBox.Visibility = Visibility.Collapsed;
            _tvNameLabel.Visibility = Visibility.Visible;
        }

        private void UpdatePinButtonVisual()
        {
            SetFastToolTip(_pinButton, _config.PinOnTop ? "Unpin remote" : "Pin remote open");
            _pinButton.Background = _config.PinOnTop ? _theme.B(_theme.AccentBg) : Brushes.Transparent;
            _pinButton.BorderBrush = _config.PinOnTop ? _theme.B(_theme.AccentBg) : Brushes.Transparent;
            _pinButton.Content = CreateIconPath(
                "M12,2 L12,10 M8,4 L16,4 L15,10 L17,12 L7,12 L9,10 Z M12,12 L12,20",
                _config.PinOnTop ? _theme.B(_theme.AccentText) : _theme.B(_theme.SecondaryText),
                10.5, 10.5, 2.0, false);
        }

        private Button CreateHeaderIconButton(string pathData, string tooltip, bool active)
        {
            Button btn = new Button();
            btn.Width = 22;
            btn.Height = 22;
            btn.IsTabStop = false;
            btn.Focusable = false;
            SetFastToolTip(btn, tooltip);
            btn.Cursor = Cursors.Hand;
            btn.Background = active ? _theme.B(_theme.AccentBg) : Brushes.Transparent;
            btn.BorderBrush = active ? _theme.B(_theme.AccentBg) : Brushes.Transparent;
            btn.BorderThickness = new Thickness(1);
            btn.Content = CreateIconPath(pathData, active ? _theme.B(_theme.AccentText) : _theme.B(_theme.SecondaryText), 10.5, 10.5, 2.0, false);
            btn.Template = CreateRoundedButtonTemplate(11, _theme.B(_theme.KeyHover), _theme.B(_theme.KeyPress));
            return btn;
        }

        // ICON-ONLY TABS: Remote | Keys | Settings
        private Border BuildTabBar()
        {
            Border bar = new Border();
            bar.Margin = new Thickness(20, 2, 20, 0);
            bar.Padding = new Thickness(3);
            bar.CornerRadius = new CornerRadius(15);
            bar.Background = _theme.B(_theme.WellBg);
            bar.BorderBrush = _theme.B(_theme.WellBorder);
            bar.BorderThickness = new Thickness(1);

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Remote icon (minimal remote body)
            _tabBtnRemote = CreateIconTabButton("M8,2 L16,2 A2,2 0 0,1 18,4 L18,20 A2,2 0 0,1 16,22 L8,22 A2,2 0 0,1 6,20 L6,4 A2,2 0 0,1 8,2 Z M12,7 L12,7.1 M10,12 A2,2 0 1,0 14,12 A2,2 0 1,0 10,12 M10,17 L14,17", "Remote", 0);
            // Keys icon (3x3 keypad dots)
            _tabBtnKeys = CreateIconTabButton("M4,4 L8,4 L8,8 L4,8 Z M10,4 L14,4 L14,8 L10,8 Z M16,4 L20,4 L20,8 L16,8 Z M4,10 L8,10 L8,14 L4,14 Z M10,10 L14,10 L14,14 L10,14 Z M16,10 L20,10 L20,14 L16,14 Z M4,16 L8,16 L8,20 L4,20 Z M10,16 L14,16 L14,20 L10,20 Z M16,16 L20,16 L20,20 L16,20 Z", "Keys & Apps", 1);
            // Settings icon (gear)
            _tabBtnSettings = CreateIconTabButton(GearPath, "Settings", 2);

            Grid.SetColumn(_tabBtnRemote, 0);
            Grid.SetColumn(_tabBtnKeys, 1);
            Grid.SetColumn(_tabBtnSettings, 2);

            g.Children.Add(_tabBtnRemote);
            g.Children.Add(_tabBtnKeys);
            g.Children.Add(_tabBtnSettings);

            bar.Child = g;
            return bar;
        }

        private const string GearPath = "M12,8.5 A3.5,3.5 0 1,0 12,15.5 A3.5,3.5 0 1,0 12,8.5 M19.4,15 A1.7,1.7 0 0,0 19.7,16.8 L19.8,16.9 A2,2 0 1,1 17,19.7 L16.9,19.6 A1.7,1.7 0 0,0 15.1,19.3 A1.7,1.7 0 0,0 14,20.8 L14,21 A2,2 0 1,1 10,21 L10,20.9 A1.7,1.7 0 0,0 8.9,19.4 A1.7,1.7 0 0,0 7.1,19.7 L7,19.8 A2,2 0 1,1 4.2,17 L4.3,16.9 A1.7,1.7 0 0,0 4.6,15.1 A1.7,1.7 0 0,0 3.1,14 L3,14 A2,2 0 1,1 3,10 L3.1,10 A1.7,1.7 0 0,0 4.6,8.9 A1.7,1.7 0 0,0 4.3,7.1 L4.2,7 A2,2 0 1,1 7,4.2 L7.1,4.3 A1.7,1.7 0 0,0 8.9,4.6 A1.7,1.7 0 0,0 10,3.1 L10,3 A2,2 0 1,1 14,3 L14,3.1 A1.7,1.7 0 0,0 15.1,4.6 A1.7,1.7 0 0,0 16.9,4.3 L17,4.2 A2,2 0 1,1 19.8,7 L19.7,7.1 A1.7,1.7 0 0,0 19.4,8.9 A1.7,1.7 0 0,0 20.9,10 L21,10 A2,2 0 1,1 21,14 L20.9,14 A1.7,1.7 0 0,0 19.4,15 Z";

        private Button CreateIconTabButton(string pathData, string tooltip, int index)
        {
            Button btn = new Button();
            btn.Height = 25;
            btn.Tag = pathData;
            SetFastToolTip(btn, tooltip);
            btn.IsTabStop = false;
            btn.Focusable = false;
            btn.Cursor = Cursors.Hand;
            btn.BorderThickness = new Thickness(0);
            btn.Template = CreateRoundedButtonTemplate(12, _theme.B(_theme.KeyHover), _theme.B(_theme.KeyPress));
            btn.Click += delegate
            {
                SwitchTab(index);
                if (index == 0 || index == 1) ReturnKeyboardFocus();
            };
            return btn;
        }

        public void SwitchTab(int index)
        {
            _activeTabIndex = index;
            _tabRemote.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
            _tabKeys.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
            _tabSettings.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;

            StyleIconTabButton(_tabBtnRemote, index == 0);
            StyleIconTabButton(_tabBtnKeys, index == 1);
            StyleIconTabButton(_tabBtnSettings, index == 2);

            if (index == 2) RefreshSavedTvsList();
        }

        private void StyleIconTabButton(Button btn, bool active)
        {
            btn.Background = active ? _theme.B(_theme.AccentBg) : Brushes.Transparent;
            Brush ink = active ? _theme.B(_theme.AccentText) : _theme.B(_theme.SecondaryText);
            btn.Content = CreateIconPath((string)btn.Tag, ink, 13.5, 13.5, 1.8, false);
        }

        // ==================== TAB 1: CLEAN PHYSICAL REMOTE ====================
        private Border BuildRemoteTab()
        {
            Border container = new Border();
            StackPanel stack = new StackPanel();

            // Row 1: Icons ONLY — Red POWER • SOURCE • State-Changing MUTE
            Grid topRow = new Grid();
            topRow.Margin = new Thickness(6, 4, 6, 11);
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Button powerBtn = CreateRoundTopButton(
                "M12,3 L12,11 M7.5,5.8 A7,7 0 1,0 16.5,5.8",
                Brushes.White,
                BrushFromHex("#DC2626"),
                BrushFromHex("#EF4444"),
                BrushFromHex("#EF4444"),
                BrushFromHex("#B91C1C"),
                46,
                "Power On / Standby (P)");
            powerBtn.Click += async delegate { await HandlePowerAsync(); };
            RegisterKeyButton("KEY_POWER", powerBtn);
            Grid.SetColumn(powerBtn, 0);
            topRow.Children.Add(powerBtn);

            Button sourceBtn = CreateRoundTopButton(
                "M3,6 L14,6 L14,16 L3,16 Z M10,11 L21,11 M18,8 L21,11 L18,14",
                _theme.B(_theme.PrimaryText),
                _theme.B(_theme.KeyBg),
                _theme.B(_theme.KeyBorder),
                _theme.B(_theme.KeyHover),
                _theme.B(_theme.KeyPress),
                44,
                "Source (S)");
            AttachKeyClick(sourceBtn, "KEY_SOURCE", "Source");
            Grid.SetColumn(sourceBtn, 1);
            topRow.Children.Add(sourceBtn);

            _muteTopBtn = new Button();
            _muteTopBtn.Width = 44;
            _muteTopBtn.Height = 44;
            _muteTopBtn.IsTabStop = false;
            _muteTopBtn.Focusable = false;
            _muteTopBtn.HorizontalAlignment = HorizontalAlignment.Center;
            _muteTopBtn.VerticalAlignment = VerticalAlignment.Center;
            _muteTopBtn.BorderThickness = new Thickness(1.3);
            _muteTopBtn.Cursor = Cursors.Hand;
            _muteTopBtn.Click += async delegate
            {
                _isMuted = !_isMuted;
                UpdateMuteButtonVisual();
                await SendKeyWithFeedbackAsync("KEY_MUTE", _isMuted ? "Muted" : "Unmuted");
                ReturnKeyboardFocus();
            };
            RegisterKeyButton("KEY_MUTE", _muteTopBtn);
            UpdateMuteButtonVisual();
            Grid.SetColumn(_muteTopBtn, 2);
            topRow.Children.Add(_muteTopBtn);

            stack.Children.Add(topRow);

            // Row 2: Sculpted Circular D-Pad Wheel
            Grid dpad = new Grid();
            dpad.Width = 152;
            dpad.Height = 152;
            dpad.HorizontalAlignment = HorizontalAlignment.Center;
            dpad.Margin = new Thickness(0, 0, 0, 12);

            Ellipse ringBg = new Ellipse();
            ringBg.Width = 150;
            ringBg.Height = 150;
            ringBg.Fill = _theme.WheelGradient;
            ringBg.Stroke = _theme.B(_theme.WheelBorder);
            ringBg.StrokeThickness = 1.4;
            dpad.Children.Add(ringBg);

            Button upBtn = CreateDpadArrowButton("M6,14 L12,8 L18,14", "Up (Arrow Up)");
            upBtn.VerticalAlignment = VerticalAlignment.Top;
            upBtn.HorizontalAlignment = HorizontalAlignment.Center;
            upBtn.Margin = new Thickness(0, 6, 0, 0);
            AttachRepeatableKey(upBtn, "KEY_UP", "Up");
            dpad.Children.Add(upBtn);

            Button downBtn = CreateDpadArrowButton("M6,10 L12,16 L18,10", "Down (Arrow Down)");
            downBtn.VerticalAlignment = VerticalAlignment.Bottom;
            downBtn.HorizontalAlignment = HorizontalAlignment.Center;
            downBtn.Margin = new Thickness(0, 0, 0, 6);
            AttachRepeatableKey(downBtn, "KEY_DOWN", "Down");
            dpad.Children.Add(downBtn);

            Button leftBtn = CreateDpadArrowButton("M14,6 L8,12 L14,18", "Left (Arrow Left)");
            leftBtn.VerticalAlignment = VerticalAlignment.Center;
            leftBtn.HorizontalAlignment = HorizontalAlignment.Left;
            leftBtn.Margin = new Thickness(6, 0, 0, 0);
            AttachRepeatableKey(leftBtn, "KEY_LEFT", "Left");
            dpad.Children.Add(leftBtn);

            Button rightBtn = CreateDpadArrowButton("M10,6 L16,12 L10,18", "Right (Arrow Right)");
            rightBtn.VerticalAlignment = VerticalAlignment.Center;
            rightBtn.HorizontalAlignment = HorizontalAlignment.Right;
            rightBtn.Margin = new Thickness(0, 0, 6, 0);
            AttachRepeatableKey(rightBtn, "KEY_RIGHT", "Right");
            dpad.Children.Add(rightBtn);

            Button okBtn = new Button();
            okBtn.Width = 60;
            okBtn.Height = 60;
            okBtn.IsTabStop = false;
            okBtn.Focusable = false;
            okBtn.Content = "OK";
            okBtn.FontSize = 13;
            okBtn.FontWeight = FontWeights.Bold;
            okBtn.Foreground = _theme.B(_theme.AccentText);
            okBtn.Background = _theme.B(_theme.AccentBg);
            okBtn.BorderBrush = _theme.B(_theme.AccentHover);
            okBtn.BorderThickness = new Thickness(1);
            okBtn.Cursor = Cursors.Hand;
            okBtn.ToolTip = "Select / OK (Enter)";
            okBtn.Template = CreateRoundedButtonTemplate(30, _theme.B(_theme.AccentHover), _theme.B(_theme.AccentPress));
            AttachKeyClick(okBtn, "KEY_ENTER", "OK");
            dpad.Children.Add(okBtn);

            stack.Children.Add(dpad);

            // Row 3: 3 ICON-ONLY Nav Buttons — Back • Home • Settings (no Exit, no text!)
            Grid navRow = new Grid();
            navRow.Margin = new Thickness(10, 0, 10, 12);
            for (int i = 0; i < 3; i++)
                navRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Button backBtn = CreateNavIconButton("M19,12 L5,12 M11,6 L5,12 L11,18", "KEY_RETURN", "Back (Esc / Backspace)");
            Grid.SetColumn(backBtn, 0);
            navRow.Children.Add(backBtn);

            Button homeBtn = CreateNavIconButton("M3,11 L12,3 L21,11 M6,10 L6,20 L18,20 L18,10", "KEY_HOME", "Home (H)");
            Grid.SetColumn(homeBtn, 1);
            navRow.Children.Add(homeBtn);

            Button settingsNavBtn = CreateNavIconButton(GearPath, "KEY_MENU", "Settings");
            Grid.SetColumn(settingsNavBtn, 2);
            navRow.Children.Add(settingsNavBtn);

            stack.Children.Add(navRow);

            // Row 4: Clean Symmetrical Twin Vertical Rocker Pills (VOL • CH)
            Grid rockerRow = new Grid();
            rockerRow.Margin = new Thickness(18, 0, 18, 12);
            rockerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(66) });
            rockerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rockerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(66) });

            Border volRocker = BuildRockerPill("VOL", "KEY_VOLUP", "Volume +", "KEY_VOLDOWN", "Volume -");
            _volRockerAnchor = volRocker;
            Grid.SetColumn(volRocker, 0);
            rockerRow.Children.Add(volRocker);

            Border chRocker = BuildRockerPill("CH", "KEY_CHUP", "Channel +", "KEY_CHDOWN", "Channel -");
            Grid.SetColumn(chRocker, 2);
            rockerRow.Children.Add(chRocker);

            stack.Children.Add(rockerRow);

            // Row 5: Media Playback Deck with MORPHING Play/Pause Toggle
            Border mediaCard = new Border();
            mediaCard.Background = _theme.B(_theme.WellBg);
            mediaCard.BorderBrush = _theme.B(_theme.WellBorder);
            mediaCard.BorderThickness = new Thickness(1);
            mediaCard.CornerRadius = new CornerRadius(24);
            mediaCard.Padding = new Thickness(6, 5, 6, 5);
            mediaCard.Margin = new Thickness(0, 0, 0, 11);

            Grid transportRow = new Grid();
            transportRow.Height = 42;
            transportRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            transportRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(50) });
            transportRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            transportRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Button rewBtn = CreateMediaButton("M11,6 L5,12 L11,18 Z M19,6 L13,12 L19,18 Z", "Rewind", 34);
            AttachKeyClick(rewBtn, "KEY_REWIND", "Rewind");
            Grid.SetColumn(rewBtn, 0);
            transportRow.Children.Add(rewBtn);

            _playPauseBtn = new Button();
            _playPauseBtn.IsTabStop = false;
            _playPauseBtn.Focusable = false;
            _playPauseBtn.Cursor = Cursors.Hand;
            _playPauseBtn.HorizontalAlignment = HorizontalAlignment.Center;
            _playPauseBtn.VerticalAlignment = VerticalAlignment.Center;
            _playPauseBtn.Click += async delegate { await TogglePlayPauseAsync(); };
            UpdatePlayPauseVisual();
            Grid.SetColumn(_playPauseBtn, 1);
            transportRow.Children.Add(_playPauseBtn);

            Button stopBtn = CreateMediaButton("M6,6 L18,6 L18,18 L6,18 Z", "Stop", 32);
            stopBtn.Click += delegate
            {
                _isPlaying = false;
                UpdatePlayPauseVisual();
                NotifyPlaybackStateChanged(false, false);
            };
            AttachKeyClick(stopBtn, "KEY_STOP", "Stop");
            Grid.SetColumn(stopBtn, 2);
            transportRow.Children.Add(stopBtn);

            Button ffBtn = CreateMediaButton("M5,6 L11,12 L5,18 Z M13,6 L19,12 L13,18 Z", "Fast Forward", 34);
            AttachKeyClick(ffBtn, "KEY_FF", "Fast Forward");
            Grid.SetColumn(ffBtn, 3);
            transportRow.Children.Add(ffBtn);

            mediaCard.Child = transportRow;
            stack.Children.Add(mediaCard);

            // Row 6: Customizable Pinned Apps Row (right-click to move or unpin!)
            _pinnedAppsRow = new Grid();
            _pinnedAppsRow.Margin = new Thickness(0, 0, 0, 6);
            stack.Children.Add(_pinnedAppsRow);

            container.Child = stack;
            return container;
        }

        private void PopulatePinnedAppsRow()
        {
            if (_pinnedAppsRow == null) return;
            _pinnedAppsRow.Children.Clear();
            _pinnedAppsRow.ColumnDefinitions.Clear();

            if (_config.PinnedApps == null) _config.PinnedApps = AppConfig.GetDefaultPinnedApps();
            int slots = 4;
            for (int i = 0; i < slots; i++)
                _pinnedAppsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            int count = Math.Min(slots, _config.PinnedApps.Count);
            for (int i = 0; i < count; i++)
            {
                int idx = i;
                PinnedApp app = _config.PinnedApps[i];
                Button btn = CreateAppIconButton(app.Name, app.AppId, null, app.AppType, 38, 22);
                btn.ContextMenu = BuildPinnedAppContextMenu(idx);
                Grid.SetColumn(btn, i);
                _pinnedAppsRow.Children.Add(btn);
            }

            if (count < slots)
            {
                Button addBtn = new Button
                {
                    Height = 38,
                    Margin = new Thickness(2.5, 0, 2.5, 0),
                    IsTabStop = false,
                    Focusable = false,
                    Background = Brushes.Transparent,
                    BorderBrush = _theme.B(_theme.KeyBorder),
                    BorderThickness = new Thickness(1),
                    Cursor = Cursors.Hand,
                    Content = new TextBlock { Text = "+", FontSize = 15, Foreground = _theme.B(_theme.MutedText), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                    Template = CreateRoundedButtonTemplate(12, _theme.B(_theme.KeyHover), _theme.B(_theme.KeyPress))
                };
                SetFastToolTip(addBtn, "Pin an app from Keys");
                addBtn.Click += delegate { SwitchTab(1); ReturnKeyboardFocus(); };
                Grid.SetColumn(addBtn, count);
                _pinnedAppsRow.Children.Add(addBtn);
            }
        }

        private ContextMenu BuildPinnedAppContextMenu(int index)
        {
            ContextMenu menu = CreateThemedContextMenu();
            if (index > 0)
            {
                MenuItem leftItem = CreateThemedMenuItem("←  Move Left");
                leftItem.Click += delegate
                {
                    PinnedApp tmp = _config.PinnedApps[index];
                    _config.PinnedApps[index] = _config.PinnedApps[index - 1];
                    _config.PinnedApps[index - 1] = tmp;
                    _config.Save();
                    PopulatePinnedAppsRow();
                };
                menu.Items.Add(leftItem);
            }
            if (index < _config.PinnedApps.Count - 1)
            {
                MenuItem rightItem = CreateThemedMenuItem("→  Move Right");
                rightItem.Click += delegate
                {
                    PinnedApp tmp = _config.PinnedApps[index];
                    _config.PinnedApps[index] = _config.PinnedApps[index + 1];
                    _config.PinnedApps[index + 1] = tmp;
                    _config.Save();
                    PopulatePinnedAppsRow();
                };
                menu.Items.Add(rightItem);
            }
            if (menu.Items.Count > 0) menu.Items.Add(new Separator { Background = _theme.B(_theme.WellBorder) });
            MenuItem unpinItem = CreateThemedMenuItem("Unpin App");
            unpinItem.Click += delegate
            {
                string nm = _config.PinnedApps[index].Name;
                _config.PinnedApps.RemoveAt(index);
                _config.Save();
                PopulatePinnedAppsRow();
                PopulateInstalledAppsGrid(_client.GetCachedInstalledApps());
                ShowToast("Unpinned " + nm);
            };
            menu.Items.Add(unpinItem);
            return menu;
        }

        private void UpdateMuteButtonVisual()
        {
            if (_muteTopBtn == null) return;
            if (_isMuted)
            {
                _muteTopBtn.Background = _theme.B(_theme.AccentBg);
                _muteTopBtn.BorderBrush = _theme.B(_theme.AccentBg);
                SetFastToolTip(_muteTopBtn, "Unmute (M)");
                _muteTopBtn.Content = CreateIconPath("M3,9 L7,9 L12,4 L12,20 L7,15 L3,15 Z M16,9 L22,15 M22,9 L16,15", _theme.B(_theme.AccentText), 15, 15, 2.1, false);
                _muteTopBtn.Template = CreateRoundedButtonTemplate(22, _theme.B(_theme.AccentHover), _theme.B(_theme.AccentPress));
            }
            else
            {
                _muteTopBtn.Background = _theme.B(_theme.KeyBg);
                _muteTopBtn.BorderBrush = _theme.B(_theme.KeyBorder);
                SetFastToolTip(_muteTopBtn, "Mute (M)");
                _muteTopBtn.Content = CreateIconPath("M3,9 L7,9 L12,4 L12,20 L7,15 L3,15 Z M15.5,8.5 A5,5 0 0,1 15.5,15.5 M18.5,5.5 A9,9 0 0,1 18.5,18.5", _theme.B(_theme.PrimaryText), 15, 15, 2.0, false);
                _muteTopBtn.Template = CreateRoundedButtonTemplate(22, _theme.B(_theme.KeyHover), _theme.B(_theme.KeyPress));
            }
        }

        private void UpdatePlayPauseVisual()
        {
            if (_playPauseBtn == null) return;
            if (_isPlaying)
            {
                // Playing state -> compact CIRCLE with Pause bars
                _playPauseBtn.Width = 36;
                _playPauseBtn.Height = 36;
                _playPauseBtn.Background = _theme.B(_theme.KeyBg);
                _playPauseBtn.BorderBrush = _theme.B(_theme.AccentBg);
                _playPauseBtn.BorderThickness = new Thickness(1.6);
                SetFastToolTip(_playPauseBtn, "Pause (Space)");
                _playPauseBtn.Content = CreateIconPath("M7,5 L10,5 L10,19 L7,19 Z M14,5 L17,5 L17,19 L14,19 Z", _theme.B(_theme.AccentBg), 13, 13, 1.2, true);
                _playPauseBtn.Template = CreateRoundedButtonTemplate(18, _theme.B(_theme.KeyHover), _theme.B(_theme.KeyPress));
            }
            else
            {
                // Paused state -> bold SQUIRCLE with Play triangle
                _playPauseBtn.Width = 46;
                _playPauseBtn.Height = 38;
                _playPauseBtn.Background = _theme.B(_theme.AccentBg);
                _playPauseBtn.BorderBrush = _theme.B(_theme.AccentBg);
                _playPauseBtn.BorderThickness = new Thickness(1);
                SetFastToolTip(_playPauseBtn, "Play (Space)");
                Path playPath = CreateIconPath("M7,5 L19,12 L7,19 Z", _theme.B(_theme.AccentText), 14, 14, 1.2, true);
                playPath.Margin = new Thickness(2, 0, 0, 0);
                _playPauseBtn.Content = playPath;
                _playPauseBtn.Template = CreateRoundedButtonTemplate(11, _theme.B(_theme.AccentHover), _theme.B(_theme.AccentPress));
            }
        }

        private async Task TogglePlayPauseAsync()
        {
            _isPlaying = !_isPlaying;
            UpdatePlayPauseVisual();
            NotifyPlaybackStateChanged(_isPlaying, !_isPlaying);
            string key = _isPlaying ? "KEY_PLAY" : "KEY_PAUSE";
            string label = _isPlaying ? "Play" : "Pause";
            await SendKeyWithFeedbackAsync(key, label);
        }

        private Border BuildRockerPill(string label, string upKey, string upLabel, string downKey, string downLabel)
        {
            Border card = new Border();
            card.Background = _theme.B(_theme.KeyBg);
            card.BorderBrush = _theme.B(_theme.KeyBorder);
            card.BorderThickness = new Thickness(1);
            card.CornerRadius = new CornerRadius(30);
            card.Padding = new Thickness(3);

            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(43) });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(20) });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(43) });

            Button upBtn = new Button();
            upBtn.Content = "+";
            upBtn.FontSize = 19;
            upBtn.FontWeight = FontWeights.Medium;
            upBtn.Foreground = _theme.B(_theme.PrimaryText);
            upBtn.Background = Brushes.Transparent;
            upBtn.BorderThickness = new Thickness(0);
            upBtn.IsTabStop = false;
            upBtn.Focusable = false;
            upBtn.Cursor = Cursors.Hand;
            upBtn.ToolTip = upLabel + " (hold to repeat)";
            upBtn.Template = CreateRoundedButtonTemplate(24, _theme.B(_theme.KeyHover), _theme.B(_theme.KeyPress));
            AttachRepeatableKey(upBtn, upKey, upLabel);
            Grid.SetRow(upBtn, 0);
            g.Children.Add(upBtn);

            TextBlock mid = new TextBlock();
            mid.Text = label;
            mid.FontSize = 9.5;
            mid.FontWeight = FontWeights.Bold;
            mid.Foreground = _theme.B(_theme.SecondaryText);
            mid.HorizontalAlignment = HorizontalAlignment.Center;
            mid.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(mid, 1);
            g.Children.Add(mid);

            Button downBtn = new Button();
            downBtn.Content = "−";
            downBtn.FontSize = 19;
            downBtn.FontWeight = FontWeights.Medium;
            downBtn.Foreground = _theme.B(_theme.PrimaryText);
            downBtn.Background = Brushes.Transparent;
            downBtn.BorderThickness = new Thickness(0);
            downBtn.IsTabStop = false;
            downBtn.Focusable = false;
            downBtn.Cursor = Cursors.Hand;
            downBtn.ToolTip = downLabel + " (hold to repeat)";
            downBtn.Template = CreateRoundedButtonTemplate(24, _theme.B(_theme.KeyHover), _theme.B(_theme.KeyPress));
            AttachRepeatableKey(downBtn, downKey, downLabel);
            Grid.SetRow(downBtn, 2);
            g.Children.Add(downBtn);

            card.Child = g;
            return card;
        }

        // ==================== TAB 2: KEYS, NOW PLAYING, EXTRA & ALL APPS ====================
        private Border BuildKeysAndAppsTab()
        {
            Border container = new Border();
            ScrollViewer scroll = new ScrollViewer();
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scroll.Resources.Add(typeof(ScrollBar), CreateSlimScrollBarStyle());

            StackPanel stack = new StackPanel();
            stack.Margin = new Thickness(0, 1, 3, 4);

            // 1. Now Playing Card (thumbnail / app logo + live play state!)
            Border npCard = new Border();
            npCard.Background = _theme.B(_theme.WellBg);
            npCard.BorderBrush = _theme.B(_theme.WellBorder);
            npCard.BorderThickness = new Thickness(1);
            npCard.CornerRadius = new CornerRadius(14);
            npCard.Padding = new Thickness(8, 7, 9, 7);
            npCard.Margin = new Thickness(0, 0, 0, 8);

            Grid npGrid = new Grid();
            npGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            npGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            npGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _nowPlayingThumbBox = new Border
            {
                Width = 34,
                Height = 34,
                CornerRadius = new CornerRadius(9),
                Background = _theme.B(_theme.KeyBg),
                BorderBrush = _theme.B(_theme.KeyBorder),
                BorderThickness = new Thickness(1),
                ClipToBounds = true,
                Margin = new Thickness(0, 0, 8, 0),
                Child = CreateIconPath("M2,4 L20,4 L20,16 L2,16 Z M8,20 L14,20", _theme.B(_theme.MutedText), 15, 15, 1.7, false)
            };
            Grid.SetColumn(_nowPlayingThumbBox, 0);
            npGrid.Children.Add(_nowPlayingThumbBox);

            StackPanel npText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            _nowPlayingTitle = new TextBlock
            {
                Text = "Nothing detected",
                FontSize = 10.4,
                FontWeight = FontWeights.SemiBold,
                Foreground = _theme.B(_theme.PrimaryText),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _nowPlayingSub = new TextBlock
            {
                Text = "Connect TV to sync",
                FontSize = 8.4,
                Foreground = _theme.B(_theme.SecondaryText),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            npText.Children.Add(_nowPlayingTitle);
            npText.Children.Add(_nowPlayingSub);
            Grid.SetColumn(npText, 1);
            npGrid.Children.Add(npText);

            _nowPlayingDot = new Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = _theme.B(_theme.MutedText),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0)
            };
            Grid.SetColumn(_nowPlayingDot, 2);
            npGrid.Children.Add(_nowPlayingDot);

            npCard.Child = npGrid;
            stack.Children.Add(npCard);

            // 2. Type to TV card — SINGLE sleek Send button!
            Border textCard = new Border();
            textCard.Background = _theme.B(_theme.WellBg);
            textCard.BorderBrush = _theme.B(_theme.WellBorder);
            textCard.BorderThickness = new Thickness(1);
            textCard.CornerRadius = new CornerRadius(14);
            textCard.Padding = new Thickness(7, 7, 7, 7);
            textCard.Margin = new Thickness(0, 0, 0, 8);

            Grid sendRow = new Grid();
            sendRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            sendRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _sendTextBox = CreateStyledTextBox("Type text for TV search bar...");
            _sendTextBox.Margin = new Thickness(0, 0, 5, 0);
            _sendTextBox.PreviewKeyDown += async delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    await SendTypedTextAsync(true);
                    ReturnKeyboardFocus();
                }
                else if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    ReturnKeyboardFocus();
                    ShowToast("TV keys active");
                }
            };
            Grid.SetColumn(_sendTextBox, 0);
            sendRow.Children.Add(_sendTextBox);

            Button sendBtn = CreatePrimaryAccentButton("Send", 26);
            sendBtn.Width = 50;
            SetFastToolTip(sendBtn, "Send text to TV");
            sendBtn.Click += async delegate { await SendTypedTextAsync(false); ReturnKeyboardFocus(); };
            Grid.SetColumn(sendBtn, 1);
            sendRow.Children.Add(sendBtn);

            textCard.Child = sendRow;
            stack.Children.Add(textCard);

            // 3. SOLID SINGLE-COLOR A / B / C / D PILLS!
            Grid colorRow = new Grid();
            colorRow.Margin = new Thickness(0, 0, 0, 8);
            for (int i = 0; i < 4; i++) colorRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            string[] cLabels = new string[] { "A", "B", "C", "D" };
            string[] cKeys = new string[] { "KEY_RED", "KEY_GREEN", "KEY_YELLOW", "KEY_BLUE" };
            string[] cFill = new string[] { "#DC2626", "#16A34A", "#EAB308", "#2563EB" };
            string[] cHover = new string[] { "#EF4444", "#22C55E", "#FACC15", "#3B82F6" };
            string[] cPress = new string[] { "#B91C1C", "#15803D", "#CA8A04", "#1D4ED8" };
            string[] cText = new string[] { "#FFFFFF", "#FFFFFF", "#111111", "#FFFFFF" };
            string[] cTip = new string[] { "Red (A)", "Green (B)", "Yellow (C)", "Blue (D)" };

            for (int i = 0; i < 4; i++)
            {
                Button cb = new Button();
                cb.Height = 28;
                cb.IsTabStop = false;
                cb.Focusable = false;
                cb.Content = cLabels[i];
                cb.FontSize = 11.5;
                cb.FontWeight = FontWeights.Bold;
                cb.Foreground = BrushFromHex(cText[i]);
                cb.Background = BrushFromHex(cFill[i]);
                cb.BorderThickness = new Thickness(0);
                cb.ToolTip = cTip[i];
                cb.Margin = new Thickness(i == 0 ? 0 : 2.5, 0, i == 3 ? 0 : 2.5, 0);
                cb.Cursor = Cursors.Hand;
                cb.Template = CreateRoundedButtonTemplate(14, BrushFromHex(cHover[i]), BrushFromHex(cPress[i]));
                AttachKeyClick(cb, cKeys[i], cTip[i]);
                Grid.SetColumn(cb, i);
                colorRow.Children.Add(cb);
            }
            stack.Children.Add(colorRow);

            // 4. Numpad
            Border numCard = new Border();
            numCard.Background = _theme.B(_theme.WellBg);
            numCard.BorderBrush = _theme.B(_theme.WellBorder);
            numCard.BorderThickness = new Thickness(1);
            numCard.CornerRadius = new CornerRadius(14);
            numCard.Padding = new Thickness(5);
            numCard.Margin = new Thickness(0, 0, 0, 8);

            Grid numGrid = new Grid();
            for (int r = 0; r < 4; r++) numGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });
            for (int c = 0; c < 3; c++) numGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            string[] nums = new string[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "PRE", "0", "CC" };
            string[] keys = new string[] { "KEY_1", "KEY_2", "KEY_3", "KEY_4", "KEY_5", "KEY_6", "KEY_7", "KEY_8", "KEY_9", "KEY_PRECH", "KEY_0", "KEY_CAPTION" };

            for (int i = 0; i < 12; i++)
            {
                Button nb = new Button();
                nb.Content = nums[i];
                nb.FontSize = nums[i].Length > 1 ? 9.0 : 12.5;
                nb.FontWeight = FontWeights.SemiBold;
                nb.Foreground = nums[i].Length > 1 ? _theme.B(_theme.SecondaryText) : _theme.B(_theme.PrimaryText);
                nb.Background = _theme.B(_theme.KeyBg);
                nb.BorderBrush = _theme.B(_theme.KeyBorder);
                nb.BorderThickness = new Thickness(1);
                nb.Margin = new Thickness(2);
                nb.IsTabStop = false;
                nb.Focusable = false;
                nb.Cursor = Cursors.Hand;
                nb.Template = CreateRoundedButtonTemplate(11, _theme.B(_theme.KeyHover), _theme.B(_theme.KeyPress));
                AttachKeyClick(nb, keys[i], nums[i]);
                Grid.SetRow(nb, i / 3);
                Grid.SetColumn(nb, i % 3);
                numGrid.Children.Add(nb);
            }
            numCard.Child = numGrid;
            stack.Children.Add(numCard);

            // 5. EXTRA buttons (INFO, GUIDE, TOOLS moved here from main Remote!)
            Border extraCard = new Border();
            extraCard.Background = _theme.B(_theme.WellBg);
            extraCard.BorderBrush = _theme.B(_theme.WellBorder);
            extraCard.BorderThickness = new Thickness(1);
            extraCard.CornerRadius = new CornerRadius(14);
            extraCard.Padding = new Thickness(7, 6, 7, 7);
            extraCard.Margin = new Thickness(0, 0, 0, 8);

            StackPanel extraStack = new StackPanel();
            extraStack.Children.Add(new TextBlock
            {
                Text = "EXTRA",
                FontSize = 8.4,
                FontWeight = FontWeights.Bold,
                Foreground = _theme.B(_theme.SecondaryText),
                Margin = new Thickness(2, 0, 0, 5)
            });

            Grid extraRow = new Grid();
            for (int i = 0; i < 3; i++) extraRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Button infoBtn = CreateMicroPill("INFO", "KEY_INFO", "Program Info");
            infoBtn.Margin = new Thickness(0, 0, 2.5, 0);
            Grid.SetColumn(infoBtn, 0);
            extraRow.Children.Add(infoBtn);

            Button guideBtn = CreateMicroPill("GUIDE", "KEY_GUIDE", "Channel Guide");
            guideBtn.Margin = new Thickness(1.5, 0, 1.5, 0);
            Grid.SetColumn(guideBtn, 1);
            extraRow.Children.Add(guideBtn);

            Button toolsBtn = CreateMicroPill("TOOLS", "KEY_TOOLS", "Tools");
            toolsBtn.Margin = new Thickness(2.5, 0, 0, 0);
            Grid.SetColumn(toolsBtn, 2);
            extraRow.Children.Add(toolsBtn);

            extraStack.Children.Add(extraRow);
            extraCard.Child = extraStack;
            stack.Children.Add(extraCard);

            // 6. ALL INSTALLED TV APPS
            Border appsCard = new Border();
            appsCard.Background = _theme.B(_theme.WellBg);
            appsCard.BorderBrush = _theme.B(_theme.WellBorder);
            appsCard.BorderThickness = new Thickness(1);
            appsCard.CornerRadius = new CornerRadius(14);
            appsCard.Padding = new Thickness(7, 7, 7, 7);

            StackPanel appsOuter = new StackPanel();
            Grid appsHdr = new Grid();
            appsHdr.Margin = new Thickness(2, 0, 2, 5);
            _appsCountText = new TextBlock
            {
                Text = "TV APPS",
                FontSize = 8.4,
                FontWeight = FontWeights.Bold,
                Foreground = _theme.B(_theme.SecondaryText),
                VerticalAlignment = VerticalAlignment.Center
            };
            appsHdr.Children.Add(_appsCountText);

            Button refreshAppsBtn = new Button();
            refreshAppsBtn.Width = 20;
            refreshAppsBtn.Height = 20;
            refreshAppsBtn.HorizontalAlignment = HorizontalAlignment.Right;
            refreshAppsBtn.IsTabStop = false;
            refreshAppsBtn.Focusable = false;
            refreshAppsBtn.Cursor = Cursors.Hand;
            refreshAppsBtn.Background = Brushes.Transparent;
            refreshAppsBtn.BorderThickness = new Thickness(0);
            refreshAppsBtn.ToolTip = "Refresh installed TV apps";
            refreshAppsBtn.Content = CreateIconPath("M20,12 A8,8 0 1,1 17.6,6.3 M20,4 L20,8 L16,8", _theme.B(_theme.SecondaryText), 11, 11, 1.8, false);
            refreshAppsBtn.Template = CreateRoundedButtonTemplate(10, _theme.B(_theme.KeyHover), _theme.B(_theme.KeyPress));
            refreshAppsBtn.Click += async delegate
            {
                ShowToast("Fetching TV apps...");
                bool ok = await _client.RequestInstalledAppsAsync();
                if (!ok) ShowToast("Connect TV first");
                ReturnKeyboardFocus();
            };
            appsHdr.Children.Add(refreshAppsBtn);
            appsOuter.Children.Add(appsHdr);

            _installedAppsGrid = new UniformGrid();
            _installedAppsGrid.Columns = 4;
            appsOuter.Children.Add(_installedAppsGrid);

            appsCard.Child = appsOuter;
            stack.Children.Add(appsCard);

            scroll.Content = stack;
            container.Child = scroll;
            return container;
        }

        private void PopulateInstalledAppsGrid(List<InstalledApp> installed)
        {
            if (_installedAppsGrid == null) return;
            _installedAppsGrid.Children.Clear();

            List<InstalledApp> source = installed;
            bool isLive = source != null && source.Count > 0;
            if (!isLive)
            {
                source = new List<InstalledApp>
                {
                    new InstalledApp { Name = "YouTube", AppId = "111299001912", AppType = 2 },
                    new InstalledApp { Name = "Netflix", AppId = "3201907018807", AppType = 2 },
                    new InstalledApp { Name = "Prime Video", AppId = "3201910019365", AppType = 2 },
                    new InstalledApp { Name = "Disney+", AppId = "3201901017640", AppType = 2 },
                    new InstalledApp { Name = "Spotify", AppId = "3201606009684", AppType = 2 },
                    new InstalledApp { Name = "Apple TV", AppId = "3201807016597", AppType = 2 },
                    new InstalledApp { Name = "Browser", AppId = "org.tizen.browser", AppType = 4 },
                    new InstalledApp { Name = "TV Plus", AppId = "3201710014981", AppType = 2 }
                };
            }

            if (_appsCountText != null)
            {
                _appsCountText.Text = isLive ? string.Format("TV APPS ({0})", source.Count) : "TV APPS (DEFAULT)";
            }

            foreach (InstalledApp app in source)
            {
                InstalledApp captured = app;
                bool isPinned = IsAppPinned(captured.AppId, captured.Name);
                Button ab = CreateAppIconButton(captured.Name, captured.AppId, null, captured.AppType, 39, 23);
                ab.Margin = new Thickness(2);
                if (isPinned)
                {
                    ab.BorderBrush = _theme.B(_theme.AccentBg);
                    ab.BorderThickness = new Thickness(1.2);
                }
                ab.ContextMenu = BuildInstalledAppContextMenu(captured, isPinned);
                _installedAppsGrid.Children.Add(ab);
            }
        }

        private bool IsAppPinned(string appId, string name)
        {
            if (_config.PinnedApps == null) return false;
            foreach (PinnedApp p in _config.PinnedApps)
            {
                if (string.Equals(p.AppId, appId, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private ContextMenu BuildInstalledAppContextMenu(InstalledApp app, bool isPinned)
        {
            ContextMenu menu = CreateThemedContextMenu();
            MenuItem launchItem = CreateThemedMenuItem("Launch " + app.Name);
            launchItem.Click += async delegate
            {
                if (string.IsNullOrWhiteSpace(_config.TvIp)) { SwitchTab(2); return; }
                bool ok = await _client.LaunchAppAsync(app.AppId, null, app.AppType);
                ShowToast(ok ? "Launching " + app.Name : "Launch failed");
            };
            menu.Items.Add(launchItem);

            menu.Items.Add(new Separator { Background = _theme.B(_theme.WellBorder) });
            if (isPinned)
            {
                MenuItem unpin = CreateThemedMenuItem("Unpin from Remote");
                unpin.Click += delegate
                {
                    _config.PinnedApps.RemoveAll(delegate(PinnedApp p)
                    {
                        return string.Equals(p.AppId, app.AppId, StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(p.Name, app.Name, StringComparison.OrdinalIgnoreCase);
                    });
                    _config.Save();
                    PopulatePinnedAppsRow();
                    PopulateInstalledAppsGrid(_client.GetCachedInstalledApps());
                    ShowToast("Unpinned " + app.Name);
                };
                menu.Items.Add(unpin);
            }
            else
            {
                MenuItem pin = CreateThemedMenuItem("Pin to Remote");
                pin.Click += delegate
                {
                    if (_config.PinnedApps == null) _config.PinnedApps = new List<PinnedApp>();
                    if (_config.PinnedApps.Count >= 4)
                    {
                        _config.PinnedApps.RemoveAt(3);
                    }
                    _config.PinnedApps.Add(new PinnedApp { Name = app.Name, AppId = app.AppId, AppType = app.AppType });
                    _config.Save();
                    PopulatePinnedAppsRow();
                    PopulateInstalledAppsGrid(_client.GetCachedInstalledApps());
                    ShowToast("Pinned " + app.Name);
                };
                menu.Items.Add(pin);
            }
            return menu;
        }

        // ==================== TAB 3: SETTINGS (THEMES, SCALE & CONNECTION) ====================
        private Border BuildSettingsTab()
        {
            Border container = new Border();
            ScrollViewer scroll = new ScrollViewer();
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scroll.Resources.Add(typeof(ScrollBar), CreateSlimScrollBarStyle());

            StackPanel stack = new StackPanel();
            stack.Margin = new Thickness(0, 2, 4, 6);

            // Theme Picker Card
            Border themeCard = new Border();
            themeCard.Background = _theme.B(_theme.WellBg);
            themeCard.BorderBrush = _theme.B(_theme.WellBorder);
            themeCard.BorderThickness = new Thickness(1);
            themeCard.CornerRadius = new CornerRadius(14);
            themeCard.Padding = new Thickness(9, 8, 9, 8);
            themeCard.Margin = new Thickness(0, 0, 0, 8);

            StackPanel themeStack = new StackPanel();
            themeStack.Children.Add(new TextBlock
            {
                Text = "THEME",
                FontSize = 8.6,
                FontWeight = FontWeights.Bold,
                Foreground = _theme.B(_theme.SecondaryText),
                Margin = new Thickness(0, 0, 0, 6)
            });

            Grid themeGrid = new Grid();
            for (int r = 0; r < 2; r++) themeGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
            for (int c = 0; c < 3; c++) themeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            List<RemoteTheme> allThemes = ThemeCatalog.All;
            for (int i = 0; i < allThemes.Count; i++)
            {
                RemoteTheme t = allThemes[i];
                bool selected = string.Equals(t.Name, _theme.Name, StringComparison.OrdinalIgnoreCase);
                Button tb = new Button();
                tb.Margin = new Thickness(2);
                tb.IsTabStop = false;
                tb.Focusable = false;
                tb.Cursor = Cursors.Hand;
                tb.Background = selected ? _theme.B(_theme.AccentBg) : _theme.B(_theme.KeyBg);
                tb.BorderBrush = selected ? _theme.B(_theme.AccentBg) : _theme.B(_theme.KeyBorder);
                tb.BorderThickness = new Thickness(1);

                StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
                sp.Children.Add(new Ellipse
                {
                    Width = 8.5,
                    Height = 8.5,
                    Fill = BrushFromHex(t.SwatchHex),
                    Stroke = BrushFromHex(t.SwatchBorder),
                    StrokeThickness = 1,
                    Margin = new Thickness(0, 0, 4, 0)
                });
                sp.Children.Add(new TextBlock
                {
                    Text = t.Name,
                    FontSize = 8.5,
                    FontWeight = selected ? FontWeights.Bold : FontWeights.SemiBold,
                    Foreground = selected ? _theme.B(_theme.AccentText) : _theme.B(_theme.PrimaryText)
                });
                tb.Content = sp;
                tb.Template = CreateRoundedButtonTemplate(9, _theme.B(_theme.KeyHover), _theme.B(_theme.KeyPress));
                tb.Click += delegate { ApplyTheme(t.Name); };
                Grid.SetRow(tb, i / 3);
                Grid.SetColumn(tb, i % 3);
                themeGrid.Children.Add(tb);
            }
            themeStack.Children.Add(themeGrid);
            themeCard.Child = themeStack;
            stack.Children.Add(themeCard);

            // Resize / Scale Card
            Border scaleCard = new Border();
            scaleCard.Background = _theme.B(_theme.WellBg);
            scaleCard.BorderBrush = _theme.B(_theme.WellBorder);
            scaleCard.BorderThickness = new Thickness(1);
            scaleCard.CornerRadius = new CornerRadius(14);
            scaleCard.Padding = new Thickness(9, 8, 9, 8);
            scaleCard.Margin = new Thickness(0, 0, 0, 8);

            StackPanel scaleStack = new StackPanel();
            Grid scaleHdr = new Grid();
            scaleHdr.Margin = new Thickness(0, 0, 0, 4);
            scaleHdr.Children.Add(new TextBlock
            {
                Text = "SIZE / SCALE",
                FontSize = 8.6,
                FontWeight = FontWeights.Bold,
                Foreground = _theme.B(_theme.SecondaryText)
            });
            _scaleReadoutText = new TextBlock
            {
                Text = _config.ScalePercent + "%",
                FontSize = 9.5,
                FontWeight = FontWeights.Bold,
                Foreground = _theme.B(_theme.PrimaryText),
                HorizontalAlignment = HorizontalAlignment.Right
            };
            scaleHdr.Children.Add(_scaleReadoutText);
            scaleStack.Children.Add(scaleHdr);

            Grid sliderRow = new Grid();
            sliderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            sliderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _scaleSlider = new Slider();
            _scaleSlider.Minimum = 75;
            _scaleSlider.Maximum = 150;
            _scaleSlider.SmallChange = 5;
            _scaleSlider.LargeChange = 10;
            _scaleSlider.TickFrequency = 5;
            _scaleSlider.IsSnapToTickEnabled = true;
            _scaleSlider.Value = _config.ScalePercent;
            _scaleSlider.VerticalAlignment = VerticalAlignment.Center;
            _scaleSlider.Margin = new Thickness(0, 0, 6, 0);
            _scaleSlider.ValueChanged += delegate
            {
                int val = (int)Math.Round(_scaleSlider.Value);
                if (val == _config.ScalePercent) return;
                _config.ScalePercent = val;
                _config.Save();
                if (_scaleReadoutText != null) _scaleReadoutText.Text = val + "%";
                ApplyScale(val, true);
            };
            Grid.SetColumn(_scaleSlider, 0);
            sliderRow.Children.Add(_scaleSlider);

            Button resetScaleBtn = CreateSecondaryKeyButton("100%", 20);
            resetScaleBtn.Width = 38;
            resetScaleBtn.FontSize = 8.6;
            resetScaleBtn.Click += delegate { _scaleSlider.Value = 100; };
            Grid.SetColumn(resetScaleBtn, 1);
            sliderRow.Children.Add(resetScaleBtn);

            scaleStack.Children.Add(sliderRow);
            scaleStack.Children.Add(new TextBlock
            {
                Text = "Ctrl + Mouse Wheel scales anytime.",
                FontSize = 8.4,
                Foreground = _theme.B(_theme.MutedText),
                Margin = new Thickness(0, 3, 0, 0)
            });
            scaleCard.Child = scaleStack;
            stack.Children.Add(scaleCard);

            // Scan Card
            Border scanCard = new Border();
            scanCard.Background = _theme.B(_theme.WellBg);
            scanCard.BorderBrush = _theme.B(_theme.WellBorder);
            scanCard.BorderThickness = new Thickness(1);
            scanCard.CornerRadius = new CornerRadius(14);
            scanCard.Padding = new Thickness(9, 8, 9, 8);
            scanCard.Margin = new Thickness(0, 0, 0, 8);

            StackPanel scanStack = new StackPanel();
            scanStack.Children.Add(new TextBlock
            {
                Text = "DISCOVER TV",
                FontSize = 8.6,
                FontWeight = FontWeights.Bold,
                Foreground = _theme.B(_theme.SecondaryText),
                Margin = new Thickness(0, 0, 0, 6)
            });

            _scanBtn = CreatePrimaryAccentButton("Scan Wi-Fi", 28);
            _scanBtn.Click += async delegate { await RunDiscoveryScanAsync(); };
            scanStack.Children.Add(_scanBtn);

            _scanStatusText = new TextBlock
            {
                Text = "Auto-detect Samsung TV on local Wi-Fi.",
                FontSize = 9.2,
                Foreground = _theme.B(_theme.SecondaryText),
                Margin = new Thickness(0, 5, 0, 0),
                TextWrapping = TextWrapping.Wrap
            };
            scanStack.Children.Add(_scanStatusText);

            _discoveredPanel = new StackPanel { Margin = new Thickness(0, 5, 0, 0) };
            scanStack.Children.Add(_discoveredPanel);

            scanCard.Child = scanStack;
            stack.Children.Add(scanCard);

            // Manual Connection Card
            Border connCard = new Border();
            connCard.Background = _theme.B(_theme.WellBg);
            connCard.BorderBrush = _theme.B(_theme.WellBorder);
            connCard.BorderThickness = new Thickness(1);
            connCard.CornerRadius = new CornerRadius(14);
            connCard.Padding = new Thickness(9, 8, 9, 8);
            connCard.Margin = new Thickness(0, 0, 0, 8);

            StackPanel form = new StackPanel();
            form.Children.Add(new TextBlock
            {
                Text = "CONNECTION",
                FontSize = 8.6,
                FontWeight = FontWeights.Bold,
                Foreground = _theme.B(_theme.SecondaryText),
                Margin = new Thickness(0, 0, 0, 5)
            });

            form.Children.Add(CreateFieldLabel("TV IP Address"));
            _ipBox = CreateStyledTextBox("192.168.1.50");
            form.Children.Add(_ipBox);

            form.Children.Add(CreateFieldLabel("TV Name"));
            _nameBox = CreateStyledTextBox("Samsung TV");
            form.Children.Add(_nameBox);

            form.Children.Add(CreateFieldLabel("MAC (optional, Wake-on-LAN)"));
            _macBox = CreateStyledTextBox("AA:BB:CC:DD:EE:FF");
            form.Children.Add(_macBox);

            form.Children.Add(CreateFieldLabel("Protocol"));
            _portCombo = new ComboBox
            {
                Height = 26,
                FontSize = 10.2,
                Margin = new Thickness(0, 0, 0, 8),
                Style = CreateThemedComboBoxStyle()
            };
            _portCombo.Items.Add("Auto (8002 / 8001)");
            _portCombo.Items.Add("WSS Secure (8002)");
            _portCombo.Items.Add("WS Standard (8001)");
            _portCombo.SelectedIndex = 0;
            form.Children.Add(_portCombo);

            Grid btnRow = new Grid();
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _connectBtn = CreatePrimaryAccentButton("Connect", 28);
            _connectBtn.Margin = new Thickness(0, 0, 3, 0);
            _connectBtn.Click += async delegate { await SaveAndConnectAsync(); };
            Grid.SetColumn(_connectBtn, 0);
            btnRow.Children.Add(_connectBtn);

            Button forgetBtn = CreateSecondaryKeyButton("Reset", 28);
            forgetBtn.Margin = new Thickness(3, 0, 0, 0);
            forgetBtn.ToolTip = "Clear saved pairing token";
            forgetBtn.Click += delegate
            {
                _config.AuthToken = "";
                _config.Save();
                ShowToast("Token cleared — Connect to re-pair");
            };
            Grid.SetColumn(forgetBtn, 1);
            btnRow.Children.Add(forgetBtn);

            form.Children.Add(btnRow);
            connCard.Child = form;
            stack.Children.Add(connCard);

            _savedTvsPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            stack.Children.Add(_savedTvsPanel);

            // Startup + Diagnostics Card
            Border tipCard = new Border();
            tipCard.Background = _theme.B(_theme.WellBg);
            tipCard.BorderBrush = _theme.B(_theme.WellBorder);
            tipCard.BorderThickness = new Thickness(1);
            tipCard.CornerRadius = new CornerRadius(14);
            tipCard.Padding = new Thickness(9, 8, 9, 8);

            StackPanel tipStack = new StackPanel();
            _autoStartCheck = new CheckBox
            {
                Content = "Start with Windows",
                FontSize = 10.2,
                Margin = new Thickness(0, 0, 0, 6),
                Style = CreateThemedCheckBoxStyle(),
                IsChecked = AppConfig.IsAutoStartEnabled()
            };
            _autoStartCheck.Click += delegate
            {
                bool desired = _autoStartCheck.IsChecked == true;
                bool ok = AppConfig.SetAutoStart(desired);
                if (ok)
                {
                    _config.StartWithWindows = desired;
                    _config.Save();
                    ShowToast(desired ? "Starts in tray on boot" : "Removed from startup");
                }
                else
                {
                    _autoStartCheck.IsChecked = !desired;
                    ShowToast("Could not update startup");
                }
            };
            tipStack.Children.Add(_autoStartCheck);

            tipStack.Children.Add(new TextBlock
            {
                Text = "TV: Settings → General → Network → Expert → IP Remote → On.",
                FontSize = 9.0,
                Foreground = _theme.B(_theme.MutedText),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 13
            });

            Button copyLogBtn = CreateSecondaryKeyButton("Copy Diagnostic Log", 24);
            copyLogBtn.FontSize = 9.6;
            copyLogBtn.Margin = new Thickness(0, 7, 0, 0);
            copyLogBtn.Click += delegate
            {
                try
                {
                    string log = _client.GetDiagnosticLog();
                    if (string.IsNullOrWhiteSpace(log))
                    {
                        log = "No events logged. IP=" + (_config.TvIp ?? "") + " Port=" + _config.Port + " State=" + _client.State + " Msg=" + _client.StatusMessage;
                    }
                    Clipboard.SetText(log);
                    ShowToast("Log copied");
                }
                catch { ShowToast("Could not copy log"); }
            };
            tipStack.Children.Add(copyLogBtn);

            Button replayTourBtn = CreateSecondaryKeyButton("Replay Setup Tour", 24);
            replayTourBtn.FontSize = 9.6;
            replayTourBtn.Margin = new Thickness(0, 5, 0, 0);
            replayTourBtn.Click += delegate
            {
                HideAllPopups();
                Program.ShowOnboardingWindow();
            };
            tipStack.Children.Add(replayTourBtn);

            tipCard.Child = tipStack;
            stack.Children.Add(tipCard);

            scroll.Content = stack;
            container.Child = scroll;
            return container;
        }

        private void RefreshSavedTvsList()
        {
            _savedTvsPanel.Children.Clear();
            if (_config.SavedTvs == null || _config.SavedTvs.Count <= 1) return;

            Border card = new Border
            {
                Background = _theme.B(_theme.WellBg),
                BorderBrush = _theme.B(_theme.WellBorder),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(8)
            };

            StackPanel sp = new StackPanel();
            sp.Children.Add(new TextBlock
            {
                Text = "SAVED TVS",
                FontSize = 8.6,
                FontWeight = FontWeights.Bold,
                Foreground = _theme.B(_theme.SecondaryText),
                Margin = new Thickness(2, 0, 0, 5)
            });

            foreach (SavedTv tv in _config.SavedTvs)
            {
                SavedTv captured = tv;
                bool active = string.Equals(tv.Ip, _config.TvIp, StringComparison.OrdinalIgnoreCase);
                Button b = new Button
                {
                    Content = string.Format("{0} ({1})", string.IsNullOrWhiteSpace(tv.Name) ? "Samsung TV" : tv.Name, tv.Ip),
                    Height = 25,
                    Margin = new Thickness(0, 0, 0, 4),
                    FontSize = 9.8,
                    Foreground = active ? _theme.B(_theme.AccentText) : _theme.B(_theme.PrimaryText),
                    Background = active ? _theme.B(_theme.AccentBg) : _theme.B(_theme.KeyBg),
                    BorderThickness = new Thickness(0),
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Padding = new Thickness(8, 0, 8, 0),
                    Cursor = Cursors.Hand,
                    Template = CreateRoundedButtonTemplate(9, active ? _theme.B(_theme.AccentHover) : _theme.B(_theme.KeyHover), _theme.B(_theme.KeyPress))
                };
                b.Click += async delegate
                {
                    _config.TvIp = captured.Ip;
                    _config.TvName = captured.Name;
                    _config.TvMac = captured.Mac;
                    _config.TvModel = captured.Model;
                    _config.Port = captured.Port;
                    _config.AuthToken = captured.AuthToken ?? "";
                    _config.Save();
                    SyncConfigToSetupUi();
                    if (_onConfigChanged != null) _onConfigChanged();
                    await _client.ConnectAsync(_config.TvIp, _config.Port, _config.AuthToken, _config.ClientName);
                };
                sp.Children.Add(b);
            }

            card.Child = sp;
            _savedTvsPanel.Children.Add(card);
        }

        private TextBlock CreateFieldLabel(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 9.2,
                Foreground = _theme.B(_theme.SecondaryText),
                Margin = new Thickness(1, 0, 0, 2.5)
            };
        }

        private TextBox CreateStyledTextBox(string tooltip)
        {
            return new TextBox
            {
                Height = 26,
                FontSize = 10.8,
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(0, 0, 0, 5),
                Background = _theme.B(_theme.InputBg),
                Foreground = _theme.B(_theme.PrimaryText),
                CaretBrush = _theme.B(_theme.AccentBg),
                SelectionBrush = _theme.B(_theme.KeyPress),
                BorderBrush = _theme.B(_theme.InputBorder),
                BorderThickness = new Thickness(1),
                VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = tooltip
            };
        }

        // ==================== ACTIONS ====================
        public void SyncConfigToSetupUi()
        {
            _ipBox.Text = _config.TvIp ?? "";
            _nameBox.Text = _config.TvName ?? "Samsung TV";
            _macBox.Text = _config.TvMac ?? "";
            if (_config.Port == 8002) _portCombo.SelectedIndex = 1;
            else if (_config.Port == 8001) _portCombo.SelectedIndex = 2;
            else _portCombo.SelectedIndex = 0;
            _autoStartCheck.IsChecked = AppConfig.IsAutoStartEnabled();
            _tvNameLabel.Text = string.IsNullOrWhiteSpace(_config.TvName) ? "Samsung TV" : _config.TvName;
            if (_scaleSlider != null) _scaleSlider.Value = _config.ScalePercent;
            if (_scaleReadoutText != null) _scaleReadoutText.Text = _config.ScalePercent + "%";
            UpdatePinButtonVisual();
        }

        private async Task SaveAndConnectAsync()
        {
            string ip = (_ipBox.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(ip))
            {
                ShowToast("Enter or scan TV IP first");
                return;
            }

            string prevIp = _config.TvIp;
            _config.TvIp = ip;
            _config.TvName = string.IsNullOrWhiteSpace(_nameBox.Text) ? "Samsung TV" : _nameBox.Text.Trim();
            _config.TvMac = SamsungTvClient.NormalizeMac(_macBox.Text ?? "");
            if (_portCombo.SelectedIndex == 1) _config.Port = 8002;
            else if (_portCombo.SelectedIndex == 2) _config.Port = 8001;
            else _config.Port = 0;

            if (!string.Equals(prevIp, ip, StringComparison.OrdinalIgnoreCase))
            {
                _config.AuthToken = AppConfig.GetTokenForIp(_config, ip);
            }

            _config.Save();
            _tvNameLabel.Text = _config.TvName;
            if (_onConfigChanged != null) _onConfigChanged();

            _connectBtn.IsEnabled = false;
            ShowToast("Check TV for Allow prompt");
            bool ok = await _client.ConnectAsync(_config.TvIp, _config.Port, _config.AuthToken, _config.ClientName);
            _connectBtn.IsEnabled = true;

            if (ok)
            {
                ShowToast("Connected");
                SwitchTab(0);
                ReturnKeyboardFocus();
            }
            else
            {
                ShowToast(_client.StatusMessage);
            }
        }

        public async Task TriggerScanFromTrayAsync()
        {
            SwitchTab(2);
            await RunDiscoveryScanAsync();
        }

        private async Task RunDiscoveryScanAsync()
        {
            if (_scanCts != null) { try { _scanCts.Cancel(); } catch { } try { _scanCts.Dispose(); } catch { } }
            _scanCts = new CancellationTokenSource();

            _scanBtn.IsEnabled = false;
            _scanBtn.Content = "Scanning...";
            _discoveredPanel.Children.Clear();
            _scanStatusText.Text = "Searching Wi-Fi for Samsung TVs...";

            Progress<string> prog = new Progress<string>(delegate(string msg) { _scanStatusText.Text = msg; });
            List<TvDeviceInfo> devices = new List<TvDeviceInfo>();
            try { devices = await TvDiscovery.DiscoverAsync(prog, _scanCts.Token); } catch { }

            _scanBtn.IsEnabled = true;
            _scanBtn.Content = "Scan Wi-Fi";

            if (devices.Count == 0)
            {
                _scanStatusText.Text = "No TVs found. Check IP Remote is ON or enter IP manually.";
                return;
            }

            _scanStatusText.Text = string.Format("Found {0} TV(s). Tap to connect:", devices.Count);
            foreach (TvDeviceInfo tv in devices)
            {
                TvDeviceInfo captured = tv;
                Button pick = new Button
                {
                    Margin = new Thickness(0, 0, 0, 4),
                    Padding = new Thickness(8, 6, 8, 6),
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Background = _theme.B(_theme.KeyBg),
                    BorderBrush = _theme.B(_theme.AccentBg),
                    BorderThickness = new Thickness(1),
                    Cursor = Cursors.Hand,
                    Template = CreateRoundedButtonTemplate(10, _theme.B(_theme.KeyHover), _theme.B(_theme.KeyPress))
                };
                StackPanel sp = new StackPanel();
                sp.Children.Add(new TextBlock { Text = captured.Name, FontSize = 10.8, FontWeight = FontWeights.SemiBold, Foreground = _theme.B(_theme.PrimaryText), TextTrimming = TextTrimming.CharacterEllipsis });
                sp.Children.Add(new TextBlock { Text = captured.Ip, FontSize = 9.2, Foreground = _theme.B(_theme.SecondaryText) });
                pick.Content = sp;
                pick.Click += async delegate
                {
                    _ipBox.Text = captured.Ip;
                    _nameBox.Text = captured.Name;
                    _macBox.Text = captured.WifiMac ?? "";
                    _config.TvModel = captured.ModelName ?? "";
                    _portCombo.SelectedIndex = 0;
                    await SaveAndConnectAsync();
                };
                _discoveredPanel.Children.Add(pick);
            }
        }

        private async Task HandlePowerAsync()
        {
            if (string.IsNullOrWhiteSpace(_config.TvIp))
            {
                ShowToast("Set up TV first");
                SwitchTab(2);
                return;
            }
            if (_client.IsConnected)
            {
                bool ok = await _client.SendKeyAsync("KEY_POWER");
                ShowToast(ok ? "Power toggled" : "Power failed");
                return;
            }
            bool sentWol = false;
            if (!string.IsNullOrWhiteSpace(_config.TvMac))
            {
                sentWol = await SamsungTvClient.SendWakeOnLanAsync(_config.TvMac, _config.TvIp);
                if (sentWol) ShowToast("Wake-on-LAN sent");
            }
            bool ok2 = await _client.SendKeyAsync("KEY_POWER");
            if (ok2) ShowToast("Power toggled");
            else if (!sentWol) ShowToast("TV offline (add MAC for WoL)");
        }

        private async Task SendKeyWithFeedbackAsync(string keyCode, string label)
        {
            FlashKeyButton(keyCode);

            if (string.Equals(keyCode, "KEY_VOLUP", StringComparison.OrdinalIgnoreCase))
            {
                _isMuted = false;
                UpdateMuteButtonVisual();
                _volumePopup.ShowNearRemote(this, _volRockerAnchor, 1, false);
            }
            else if (string.Equals(keyCode, "KEY_VOLDOWN", StringComparison.OrdinalIgnoreCase))
            {
                _isMuted = false;
                UpdateMuteButtonVisual();
                _volumePopup.ShowNearRemote(this, _volRockerAnchor, -1, false);
            }
            else if (string.Equals(keyCode, "KEY_MUTE", StringComparison.OrdinalIgnoreCase))
            {
                _volumePopup.ShowNearRemote(this, _volRockerAnchor, 0, true);
            }

            if (string.IsNullOrWhiteSpace(_config.TvIp))
            {
                ShowToast("Set up TV first");
                SwitchTab(2);
                return;
            }

            bool ok = await _client.SendKeyAsync(keyCode);
            ShowToast(ok ? label : (string.IsNullOrWhiteSpace(_client.StatusMessage) ? "Failed: " + label : _client.StatusMessage));
        }

        private async Task SendTypedTextAsync(bool pressEnter)
        {
            string text = _sendTextBox.Text;
            if (string.IsNullOrEmpty(text)) return;
            if (string.IsNullOrWhiteSpace(_config.TvIp))
            {
                ShowToast("Set up TV first");
                SwitchTab(2);
                return;
            }
            bool ok = await _client.SendTextAsync(text, pressEnter);
            if (ok)
            {
                ShowToast(pressEnter ? "Sent & submitted" : "Text sent");
                _sendTextBox.Text = "";
            }
            else ShowToast("Failed to send text");
        }

        private async void OnRemoteKeyDown(object sender, KeyEventArgs e)
        {
            if (Keyboard.FocusedElement is TextBox || Keyboard.FocusedElement is ComboBox || Keyboard.FocusedElement is ComboBoxItem) return;
            if (_activeTabIndex == 2) return;

            string keyCode = null;
            string label = null;
            switch (e.Key)
            {
                case Key.Up: keyCode = "KEY_UP"; label = "Up"; break;
                case Key.Down: keyCode = "KEY_DOWN"; label = "Down"; break;
                case Key.Left: keyCode = "KEY_LEFT"; label = "Left"; break;
                case Key.Right: keyCode = "KEY_RIGHT"; label = "Right"; break;
                case Key.Enter: keyCode = "KEY_ENTER"; label = "OK"; break;
                case Key.Escape:
                case Key.Back:
                case Key.Delete: keyCode = "KEY_RETURN"; label = "Back"; break;
                case Key.Home:
                case Key.H: keyCode = "KEY_HOME"; label = "Home"; break;
                case Key.M:
                    e.Handled = true;
                    _isMuted = !_isMuted;
                    UpdateMuteButtonVisual();
                    await SendKeyWithFeedbackAsync("KEY_MUTE", _isMuted ? "Muted" : "Unmuted");
                    return;
                case Key.P:
                    e.Handled = true;
                    FlashKeyButton("KEY_POWER");
                    await HandlePowerAsync();
                    return;
                case Key.OemPlus:
                case Key.Add:
                case Key.OemCloseBrackets: keyCode = "KEY_VOLUP"; label = "Vol +"; break;
                case Key.OemMinus:
                case Key.Subtract:
                case Key.OemOpenBrackets: keyCode = "KEY_VOLDOWN"; label = "Vol −"; break;
                case Key.PageUp: keyCode = "KEY_CHUP"; label = "Ch +"; break;
                case Key.PageDown: keyCode = "KEY_CHDOWN"; label = "Ch −"; break;
                case Key.S: keyCode = "KEY_SOURCE"; label = "Source"; break;
                case Key.Space:
                    e.Handled = true;
                    await TogglePlayPauseAsync();
                    return;
                case Key.D0: case Key.NumPad0: keyCode = "KEY_0"; label = "0"; break;
                case Key.D1: case Key.NumPad1: keyCode = "KEY_1"; label = "1"; break;
                case Key.D2: case Key.NumPad2: keyCode = "KEY_2"; label = "2"; break;
                case Key.D3: case Key.NumPad3: keyCode = "KEY_3"; label = "3"; break;
                case Key.D4: case Key.NumPad4: keyCode = "KEY_4"; label = "4"; break;
                case Key.D5: case Key.NumPad5: keyCode = "KEY_5"; label = "5"; break;
                case Key.D6: case Key.NumPad6: keyCode = "KEY_6"; label = "6"; break;
                case Key.D7: case Key.NumPad7: keyCode = "KEY_7"; label = "7"; break;
                case Key.D8: case Key.NumPad8: keyCode = "KEY_8"; label = "8"; break;
                case Key.D9: case Key.NumPad9: keyCode = "KEY_9"; label = "9"; break;
            }
            if (keyCode != null)
            {
                e.Handled = true;
                await SendKeyWithFeedbackAsync(keyCode, label);
            }
        }

        private void RegisterKeyButton(string keyCode, Button btn)
        {
            if (string.IsNullOrWhiteSpace(keyCode) || btn == null) return;
            _keyButtonMap[keyCode] = btn;
        }

        private void FlashKeyButton(string keyCode)
        {
            Button btn;
            if (!_keyButtonMap.TryGetValue(keyCode, out btn) || btn == null) return;
            Brush origBg = btn.Background;
            btn.Background = _theme.B(_theme.KeyPress);
            DispatcherTimer dt = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            dt.Tick += delegate { dt.Stop(); btn.Background = origBg; };
            dt.Start();
        }

        private void UpdateConnectionStatus(ConnectionState state, string message)
        {
            switch (state)
            {
                case ConnectionState.Connected:
                    _statusDot.Fill = _theme.B(_theme.AccentBg);
                    _statusDot.Stroke = _theme.B(_theme.AccentBg);
                    _statusSubText.Text = "Connected";
                    _statusSubText.ToolTip = "Connected to " + (_config.TvIp ?? "");
                    break;
                case ConnectionState.Connecting:
                    _statusDot.Fill = _theme.B(_theme.SecondaryText);
                    _statusDot.Stroke = _theme.B(_theme.PrimaryText);
                    _statusSubText.Text = "Connecting...";
                    _statusSubText.ToolTip = message;
                    break;
                case ConnectionState.WaitingForApproval:
                    _statusDot.Fill = _theme.B(_theme.SecondaryText);
                    _statusDot.Stroke = _theme.B(_theme.PrimaryText);
                    _statusSubText.Text = "Allow on TV";
                    _statusSubText.ToolTip = message;
                    break;
                case ConnectionState.Error:
                    _statusDot.Fill = Brushes.Transparent;
                    _statusDot.Stroke = BrushFromHex("#EF4444");
                    _statusSubText.Text = "Offline";
                    _statusSubText.ToolTip = message;
                    break;
                default:
                    _statusDot.Fill = Brushes.Transparent;
                    _statusDot.Stroke = _theme.B(_theme.MutedText);
                    _statusSubText.Text = string.IsNullOrWhiteSpace(_config.TvIp) ? "Not set up" : "Standby";
                    _statusSubText.ToolTip = message;
                    break;
            }
        }

        public void ShowToast(string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            _toastText.Text = message;
            _toastBar.Visibility = Visibility.Visible;
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        public void PositionNearTray()
        {
            double dpiX = 1.0, dpiY = 1.0;
            PresentationSource source = PresentationSource.FromVisual(this);
            if (source != null && source.CompositionTarget != null)
            {
                dpiX = source.CompositionTarget.TransformToDevice.M11;
                dpiY = source.CompositionTarget.TransformToDevice.M22;
            }
            Rect workArea = SystemParameters.WorkArea;
            System.Drawing.Point cursor = System.Windows.Forms.Control.MousePosition;
            double cursorX = cursor.X / dpiX, cursorY = cursor.Y / dpiY;

            double targetLeft = workArea.Right - Width - 10;
            double targetTop = workArea.Bottom - Height - 8;
            if (cursorX >= workArea.Left && cursorX <= workArea.Right + 200) targetLeft = cursorX - (Width / 2.0);
            if (cursorY < workArea.Top + 120) targetTop = workArea.Top + 6;
            if (targetLeft < workArea.Left + 6) targetLeft = workArea.Left + 6;
            if (targetLeft + Width > workArea.Right - 6) targetLeft = workArea.Right - Width - 6;
            if (targetTop < workArea.Top + 6) targetTop = workArea.Top + 6;
            if (targetTop + Height > workArea.Bottom - 6) targetTop = workArea.Bottom - Height - 6;
            Left = targetLeft;
            Top = targetTop;
        }

        // ==================== UI FACTORIES ====================
        private void AttachKeyClick(Button btn, string keyCode, string label)
        {
            RegisterKeyButton(keyCode, btn);
            btn.Click += async delegate { await SendKeyWithFeedbackAsync(keyCode, label); ReturnKeyboardFocus(); };
        }

        private void AttachRepeatableKey(Button btn, string keyCode, string label)
        {
            RegisterKeyButton(keyCode, btn);
            btn.PreviewMouseLeftButtonDown += async delegate
            {
                _repeatKeyCode = keyCode;
                _repeatLabel = label;
                _repeatTickCount = 0;
                _repeatTimer.Interval = TimeSpan.FromMilliseconds(380);
                _repeatTimer.Start();
                await SendKeyWithFeedbackAsync(keyCode, label);
            };
            btn.PreviewMouseLeftButtonUp += delegate { StopKeyRepeat(); ReturnKeyboardFocus(); };
            btn.MouseLeave += delegate { StopKeyRepeat(); };
        }

        private void StopKeyRepeat()
        {
            _repeatKeyCode = null;
            _repeatTimer.Stop();
        }

        private Button CreateRoundTopButton(string iconPath, Brush fg, Brush bg, Brush border, Brush hoverBg, Brush pressBg, double size, string tooltip)
        {
            Button btn = new Button
            {
                Width = size, Height = size, IsTabStop = false, Focusable = false,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Background = bg, BorderBrush = border, BorderThickness = new Thickness(1.2),
                Cursor = Cursors.Hand,
                Content = CreateIconPath(iconPath, fg, 15.5, 15.5, 2.1, false),
                Template = CreateRoundedButtonTemplate(size / 2.0, hoverBg, pressBg)
            };
            SetFastToolTip(btn, tooltip);
            return btn;
        }

        private Button CreateDpadArrowButton(string pathData, string tooltip)
        {
            Button btn = new Button
            {
                Width = 40, Height = 40, IsTabStop = false, Focusable = false,
                Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Content = CreateIconPath(pathData, _theme.B(_theme.PrimaryText), 17, 17, 2.4, false),
                Template = CreateRoundedButtonTemplate(20, _theme.B(_theme.KeyHover), _theme.B(_theme.KeyPress))
            };
            SetFastToolTip(btn, tooltip);
            return btn;
        }

        private Button CreateNavIconButton(string pathData, string keyCode, string tooltip)
        {
            Button btn = new Button
            {
                Height = 40, Margin = new Thickness(4, 0, 4, 0), IsTabStop = false, Focusable = false,
                Background = _theme.B(_theme.KeyBg), BorderBrush = _theme.B(_theme.KeyBorder), BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Content = CreateIconPath(pathData, _theme.B(_theme.PrimaryText), 15, 15, 1.9, false),
                Template = CreateRoundedButtonTemplate(16, _theme.B(_theme.KeyHover), _theme.B(_theme.KeyPress))
            };
            SetFastToolTip(btn, tooltip);
            AttachKeyClick(btn, keyCode, tooltip.Split('(')[0].Trim());
            return btn;
        }

        private Button CreateMicroPill(string label, string keyCode, string tooltip)
        {
            Button btn = new Button
            {
                Content = label, Height = 26, IsTabStop = false, Focusable = false,
                FontSize = 8.6, FontWeight = FontWeights.Bold,
                Foreground = _theme.B(_theme.PrimaryText), Background = _theme.B(_theme.KeyBg),
                BorderBrush = _theme.B(_theme.KeyBorder), BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Template = CreateRoundedButtonTemplate(13, _theme.B(_theme.KeyHover), _theme.B(_theme.KeyPress))
            };
            SetFastToolTip(btn, tooltip);
            AttachKeyClick(btn, keyCode, label);
            return btn;
        }

        private Button CreateMediaButton(string pathData, string tooltip, double size)
        {
            Button btn = new Button
            {
                Width = size, Height = size, IsTabStop = false, Focusable = false,
                Background = _theme.B(_theme.KeyBg), BorderBrush = _theme.B(_theme.KeyBorder), BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Content = CreateIconPath(pathData, _theme.B(_theme.PrimaryText), 12, 12, 1.3, true),
                Template = CreateRoundedButtonTemplate(size / 2.0, _theme.B(_theme.KeyHover), _theme.B(_theme.KeyPress))
            };
            SetFastToolTip(btn, tooltip);
            return btn;
        }

        private Button CreateAppIconButton(string name, string appId, string fallbackAppId, int appType, double height, double iconSize)
        {
            Button btn = new Button
            {
                Height = height, Margin = new Thickness(2.5, 0, 2.5, 0), IsTabStop = false, Focusable = false,
                Background = _theme.B(_theme.KeyBg), BorderBrush = _theme.B(_theme.KeyBorder), BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Content = AppIcons.CreateAppIcon(name, iconSize, _theme.IsLight),
                Template = CreateRoundedButtonTemplate(12, _theme.B(_theme.KeyHover), _theme.B(_theme.KeyPress))
            };
            SetFastToolTip(btn, name);
            btn.Click += async delegate
            {
                if (string.IsNullOrWhiteSpace(_config.TvIp))
                {
                    ShowToast("Set up TV first");
                    SwitchTab(2);
                    return;
                }
                string resolvedId = _client.ResolveInstalledAppId(name, appId, fallbackAppId);
                bool ok = await _client.LaunchAppAsync(resolvedId, fallbackAppId, appType);
                ShowToast(ok ? "Launching " + name : "Launch failed");
                ReturnKeyboardFocus();
            };
            return btn;
        }

        private static void SetFastToolTip(FrameworkElement el, string text)
        {
            if (el == null || string.IsNullOrWhiteSpace(text)) return;
            el.ToolTip = text;
            ToolTipService.SetInitialShowDelay(el, 160);
            ToolTipService.SetShowDuration(el, 2200);
            ToolTipService.SetBetweenShowDelay(el, 80);
        }

        private Style CreateThemedToolTipStyle()
        {
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ToolTip'>" +
                "<Setter Property='Placement' Value='Top'/>" +
                "<Setter Property='VerticalOffset' Value='-4'/>" +
                "<Setter Property='Background' Value='" + _theme.WellBg + "'/>" +
                "<Setter Property='Foreground' Value='" + _theme.PrimaryText + "'/>" +
                "<Setter Property='BorderBrush' Value='" + _theme.RimBorder + "'/>" +
                "<Setter Property='BorderThickness' Value='1'/>" +
                "<Setter Property='FontSize' Value='9.5'/>" +
                "<Setter Property='FontWeight' Value='SemiBold'/>" +
                "<Setter Property='Padding' Value='7,3'/>" +
                "<Setter Property='HasDropShadow' Value='True'/>" +
                "<Setter Property='Template'><Setter.Value>" +
                "<ControlTemplate TargetType='ToolTip'>" +
                "<Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='7' Padding='{TemplateBinding Padding}'>" +
                "<ContentPresenter/></Border></ControlTemplate></Setter.Value></Setter></Style>";
            return (Style)XamlReader.Parse(xaml);
        }

        private ContextMenu CreateThemedContextMenu()
        {
            return new ContextMenu
            {
                Background = _theme.B(_theme.WellBg),
                Foreground = _theme.B(_theme.PrimaryText),
                BorderBrush = _theme.B(_theme.RimBorder),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(3)
            };
        }

        private MenuItem CreateThemedMenuItem(string header)
        {
            return new MenuItem
            {
                Header = header,
                Foreground = _theme.B(_theme.PrimaryText),
                Background = _theme.B(_theme.WellBg),
                FontSize = 10.2,
                Padding = new Thickness(6, 3, 8, 3)
            };
        }

        private Button CreatePrimaryAccentButton(string label, double height)
        {
            return new Button
            {
                Content = label, Height = height, FontSize = 10.6, FontWeight = FontWeights.Bold,
                Foreground = _theme.B(_theme.AccentText), Background = _theme.B(_theme.AccentBg),
                BorderThickness = new Thickness(0), IsTabStop = false, Focusable = false, Cursor = Cursors.Hand,
                Template = CreateRoundedButtonTemplate(height / 2.0, _theme.B(_theme.AccentHover), _theme.B(_theme.AccentPress))
            };
        }

        private Button CreateSecondaryKeyButton(string label, double height)
        {
            return new Button
            {
                Content = label, Height = height, FontSize = 10.2, FontWeight = FontWeights.SemiBold,
                Foreground = _theme.B(_theme.PrimaryText), Background = _theme.B(_theme.KeyBg),
                BorderBrush = _theme.B(_theme.KeyBorder), BorderThickness = new Thickness(1),
                IsTabStop = false, Focusable = false, Cursor = Cursors.Hand,
                Template = CreateRoundedButtonTemplate(height / 2.0, _theme.B(_theme.KeyHover), _theme.B(_theme.KeyPress))
            };
        }

        private static Path CreateIconPath(string data, Brush strokeOrFill, double width, double height, double strokeThickness, bool filled)
        {
            Path path = new Path
            {
                Data = Geometry.Parse(data), Width = width, Height = height, Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            if (filled) path.Fill = strokeOrFill;
            else
            {
                path.Stroke = strokeOrFill;
                path.StrokeThickness = strokeThickness;
                path.StrokeStartLineCap = PenLineCap.Round;
                path.StrokeEndLineCap = PenLineCap.Round;
                path.StrokeLineJoin = PenLineJoin.Round;
            }
            return path;
        }

        private static ControlTemplate CreateRoundedButtonTemplate(double radius, Brush hoverBg, Brush pressBg)
        {
            ControlTemplate template = new ControlTemplate(typeof(Button));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.Name = "bd";
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));

            FrameworkElementFactory presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, new TemplateBindingExtension(Button.HorizontalContentAlignmentProperty));
            presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, new TemplateBindingExtension(Button.VerticalContentAlignmentProperty));
            border.AppendChild(presenter);
            template.VisualTree = border;

            Trigger hoverTrigger = new Trigger { Property = Button.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, hoverBg, "bd"));
            template.Triggers.Add(hoverTrigger);

            Trigger pressTrigger = new Trigger { Property = Button.IsPressedProperty, Value = true };
            pressTrigger.Setters.Add(new Setter(Border.BackgroundProperty, pressBg, "bd"));
            template.Triggers.Add(pressTrigger);

            Trigger disabledTrigger = new Trigger { Property = Button.IsEnabledProperty, Value = false };
            disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.5, "bd"));
            template.Triggers.Add(disabledTrigger);
            return template;
        }

        private Style CreateSlimScrollBarStyle()
        {
            string thumbHex = _theme.IsLight ? "#B5B0A4" : "#3E3E3E";
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>" +
                "<Setter Property='Width' Value='4'/>" +
                "<Setter Property='MinWidth' Value='4'/>" +
                "<Setter Property='Background' Value='Transparent'/>" +
                "<Setter Property='Template'><Setter.Value>" +
                "<ControlTemplate TargetType='ScrollBar'>" +
                "<Grid Background='Transparent'>" +
                "<Track x:Name='PART_Track' IsDirectionReversed='True'>" +
                "<Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.PageUpCommand' Opacity='0'/></Track.DecreaseRepeatButton>" +
                "<Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'>" +
                "<Border CornerRadius='2' Background='" + thumbHex + "'/>" +
                "</ControlTemplate></Thumb.Template></Thumb></Track.Thumb>" +
                "<Track.IncreaseRepeatButton><RepeatButton Command='ScrollBar.PageDownCommand' Opacity='0'/></Track.IncreaseRepeatButton>" +
                "</Track></Grid></ControlTemplate></Setter.Value></Setter></Style>";
            return (Style)XamlReader.Parse(xaml);
        }

        private Style CreateThemedComboBoxStyle()
        {
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ComboBox'>" +
                "<Setter Property='Foreground' Value='" + _theme.PrimaryText + "'/>" +
                "<Setter Property='Background' Value='" + _theme.InputBg + "'/>" +
                "<Setter Property='BorderBrush' Value='" + _theme.InputBorder + "'/>" +
                "<Setter Property='BorderThickness' Value='1'/>" +
                "<Setter Property='ItemContainerStyle'><Setter.Value>" +
                "<Style TargetType='ComboBoxItem'>" +
                "<Setter Property='Background' Value='" + _theme.WellBg + "'/>" +
                "<Setter Property='Foreground' Value='" + _theme.PrimaryText + "'/>" +
                "<Setter Property='Padding' Value='8,5'/>" +
                "<Setter Property='Template'><Setter.Value>" +
                "<ControlTemplate TargetType='ComboBoxItem'>" +
                "<Border x:Name='ib' Background='{TemplateBinding Background}' Padding='{TemplateBinding Padding}'>" +
                "<ContentPresenter/></Border>" +
                "<ControlTemplate.Triggers>" +
                "<Trigger Property='IsHighlighted' Value='True'><Setter TargetName='ib' Property='Background' Value='" + _theme.KeyHover + "'/></Trigger>" +
                "</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style></Setter.Value></Setter>" +
                "<Setter Property='Template'><Setter.Value>" +
                "<ControlTemplate TargetType='ComboBox'>" +
                "<Grid><ToggleButton x:Name='Toggle' Focusable='False' ClickMode='Press' IsChecked='{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'>" +
                "<ToggleButton.Template><ControlTemplate TargetType='ToggleButton'>" +
                "<Border x:Name='tb' Background='" + _theme.InputBg + "' BorderBrush='" + _theme.InputBorder + "' BorderThickness='1' CornerRadius='5'>" +
                "<Path Data='M4,7 L8,11 L12,7' Stroke='" + _theme.SecondaryText + "' StrokeThickness='1.6' HorizontalAlignment='Right' VerticalAlignment='Center' Margin='0,0,8,0' Width='10' Height='10' Stretch='Uniform'/>" +
                "</Border></ControlTemplate></ToggleButton.Template></ToggleButton>" +
                "<ContentPresenter IsHitTestVisible='False' Margin='8,0,22,0' VerticalAlignment='Center' Content='{TemplateBinding SelectionBoxItem}'/>" +
                "<Popup x:Name='Popup' Placement='Bottom' IsOpen='{TemplateBinding IsDropDownOpen}' AllowsTransparency='True' Focusable='False' PopupAnimation='Fade'>" +
                "<Border Background='" + _theme.WellBg + "' BorderBrush='" + _theme.RimBorder + "' BorderThickness='1' CornerRadius='6' MinWidth='{TemplateBinding ActualWidth}' Margin='0,2,0,0'>" +
                "<StackPanel IsItemsHost='True'/></Border></Popup></Grid></ControlTemplate></Setter.Value></Setter></Style>";
            return (Style)XamlReader.Parse(xaml);
        }

        private Style CreateThemedCheckBoxStyle()
        {
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='CheckBox'>" +
                "<Setter Property='Foreground' Value='" + _theme.PrimaryText + "'/>" +
                "<Setter Property='Cursor' Value='Hand'/>" +
                "<Setter Property='Template'><Setter.Value>" +
                "<ControlTemplate TargetType='CheckBox'>" +
                "<StackPanel Orientation='Horizontal' VerticalAlignment='Center'>" +
                "<Border x:Name='box' Width='14' Height='14' CornerRadius='4' Background='" + _theme.InputBg + "' BorderBrush='" + _theme.MutedText + "' BorderThickness='1.2' Margin='0,0,7,0'>" +
                "<Path x:Name='chk' Data='M2,7 L5.5,10.5 L12,3.5' Stroke='" + _theme.AccentText + "' StrokeThickness='2' Width='9' Height='9' Stretch='Uniform' Visibility='Collapsed'/>" +
                "</Border><ContentPresenter VerticalAlignment='Center'/></StackPanel>" +
                "<ControlTemplate.Triggers>" +
                "<Trigger Property='IsChecked' Value='True'>" +
                "<Setter TargetName='box' Property='Background' Value='" + _theme.AccentBg + "'/>" +
                "<Setter TargetName='box' Property='BorderBrush' Value='" + _theme.AccentBg + "'/>" +
                "<Setter TargetName='chk' Property='Visibility' Value='Visible'/>" +
                "</Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>";
            return (Style)XamlReader.Parse(xaml);
        }

        private static Brush BrushFromHex(string hex)
        {
            return (Brush)new BrushConverter().ConvertFromString(hex);
        }
    }
}
