using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace SamsungTvRemote
{
    public class VolumePopupWindow : Window
    {
        private const double BaseWidth = 64;
        private const double BaseHeight = 178;
        private const double TrackHeight = 96;

        private readonly SamsungTvClient _client;
        private RemoteTheme _theme;
        private double _scale = 1.0;

        private Border _shell;
        private Button _muteBtn;
        private Path _speakerPath;
        private Border _trackBg;
        private Border _trackFill;
        private Ellipse _thumb;
        private TextBlock _valueText;
        private DispatcherTimer _hideTimer;

        private int _volume = 25;
        private bool _isMuted = false;
        private bool _dragging = false;
        private bool _upnpSupported = true;
        private DateTime _lastSetUtc = DateTime.MinValue;

        public VolumePopupWindow(SamsungTvClient client, RemoteTheme theme)
        {
            _client = client;
            _theme = theme;

            Width = BaseWidth;
            Height = BaseHeight;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            Focusable = false;
            FontFamily = new FontFamily("Segoe UI");

            BuildUi();
            ApplyTheme(theme);

            _hideTimer = new DispatcherTimer();
            _hideTimer.Interval = TimeSpan.FromMilliseconds(2400);
            _hideTimer.Tick += delegate
            {
                if (!IsMouseOver && !_dragging)
                {
                    _hideTimer.Stop();
                    Hide();
                }
            };

            MouseEnter += delegate { _hideTimer.Stop(); };
            MouseLeave += delegate
            {
                if (!_dragging)
                {
                    _hideTimer.Stop();
                    _hideTimer.Start();
                }
            };
        }

        private void BuildUi()
        {
            _shell = new Border();
            _shell.Margin = new Thickness(8);
            _shell.CornerRadius = new CornerRadius(24);
            _shell.BorderThickness = new Thickness(1.2);
            _shell.Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 16,
                ShadowDepth = 3,
                Opacity = 0.65
            };

            Grid g = new Grid();
            g.Margin = new Thickness(0, 10, 0, 9);
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Speaker/mute btn
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Vertical slider
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Numeric level

            _muteBtn = new Button();
            _muteBtn.Width = 26;
            _muteBtn.Height = 26;
            _muteBtn.Cursor = Cursors.Hand;
            _muteBtn.Background = Brushes.Transparent;
            _muteBtn.BorderThickness = new Thickness(0);
            _muteBtn.Focusable = false;
            _muteBtn.ToolTip = "Mute / Unmute";
            _speakerPath = new Path
            {
                Width = 14,
                Height = 14,
                Stretch = Stretch.Uniform,
                StrokeThickness = 1.9,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round
            };
            _muteBtn.Content = _speakerPath;
            _muteBtn.Template = CreateSimpleRoundTemplate(13);
            _muteBtn.Click += async delegate
            {
                _isMuted = !_isMuted;
                UpdateVisuals();
                RestartHideTimer();
                await _client.SendKeyAsync("KEY_MUTE");
            };
            Grid.SetRow(_muteBtn, 0);
            g.Children.Add(_muteBtn);

            // Interactive vertical slider canvas
            Grid sliderHost = new Grid();
            sliderHost.Width = 30;
            sliderHost.Height = TrackHeight + 12;
            sliderHost.Cursor = Cursors.Hand;
            sliderHost.Background = Brushes.Transparent;
            sliderHost.VerticalAlignment = VerticalAlignment.Center;
            sliderHost.HorizontalAlignment = HorizontalAlignment.Center;

            _trackBg = new Border();
            _trackBg.Width = 8;
            _trackBg.Height = TrackHeight;
            _trackBg.CornerRadius = new CornerRadius(4);
            _trackBg.VerticalAlignment = VerticalAlignment.Center;
            _trackBg.HorizontalAlignment = HorizontalAlignment.Center;
            sliderHost.Children.Add(_trackBg);

            _trackFill = new Border();
            _trackFill.Width = 8;
            _trackFill.Height = TrackHeight * 0.25;
            _trackFill.CornerRadius = new CornerRadius(4);
            _trackFill.VerticalAlignment = VerticalAlignment.Bottom;
            _trackFill.HorizontalAlignment = HorizontalAlignment.Center;
            _trackFill.Margin = new Thickness(0, 0, 0, 6);
            sliderHost.Children.Add(_trackFill);

            _thumb = new Ellipse();
            _thumb.Width = 14;
            _thumb.Height = 14;
            _thumb.HorizontalAlignment = HorizontalAlignment.Center;
            _thumb.VerticalAlignment = VerticalAlignment.Bottom;
            _thumb.StrokeThickness = 1.5;
            sliderHost.Children.Add(_thumb);

            sliderHost.MouseLeftButtonDown += async delegate(object s, MouseButtonEventArgs e)
            {
                _dragging = true;
                sliderHost.CaptureMouse();
                await ApplySliderPositionAsync(e.GetPosition(sliderHost).Y, true);
            };
            sliderHost.MouseMove += async delegate(object s, MouseEventArgs e)
            {
                if (_dragging)
                {
                    await ApplySliderPositionAsync(e.GetPosition(sliderHost).Y, false);
                }
            };
            sliderHost.MouseLeftButtonUp += async delegate(object s, MouseButtonEventArgs e)
            {
                if (_dragging)
                {
                    _dragging = false;
                    sliderHost.ReleaseMouseCapture();
                    await ApplySliderPositionAsync(e.GetPosition(sliderHost).Y, true);
                    RestartHideTimer();
                }
            };

            Grid.SetRow(sliderHost, 1);
            g.Children.Add(sliderHost);

            _valueText = new TextBlock();
            _valueText.Text = "25";
            _valueText.FontSize = 11.5;
            _valueText.FontWeight = FontWeights.Bold;
            _valueText.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetRow(_valueText, 2);
            g.Children.Add(_valueText);

            _shell.Child = g;
            Content = _shell;
            UpdateVisuals();
        }

        private async Task ApplySliderPositionAsync(double y, bool commit)
        {
            double clampedY = Math.Max(6, Math.Min(TrackHeight + 6, y));
            double ratio = 1.0 - ((clampedY - 6) / TrackHeight);
            int targetVol = (int)Math.Round(ratio * 100.0);
            if (targetVol < 0) targetVol = 0;
            if (targetVol > 100) targetVol = 100;

            int delta = targetVol - _volume;
            _volume = targetVol;
            _isMuted = (_volume == 0);
            UpdateVisuals();
            RestartHideTimer();

            if (!commit && (DateTime.UtcNow - _lastSetUtc).TotalMilliseconds < 95) return;
            _lastSetUtc = DateTime.UtcNow;

            bool ok = await _client.SetVolumeAsync(_volume);
            _upnpSupported = ok;
            if (!ok && commit && Math.Abs(delta) > 0)
            {
                // Graceful fallback: send limited key steps if TV doesn't expose UPnP 9197/7676
                string key = delta > 0 ? "KEY_VOLUP" : "KEY_VOLDOWN";
                int steps = Math.Min(Math.Abs(delta), 5);
                for (int i = 0; i < steps; i++)
                {
                    await _client.SendKeyAsync(key);
                }
            }
        }

        public void ApplyTheme(RemoteTheme theme)
        {
            _theme = theme;
            _shell.Background = theme.BodyGradient;
            _shell.BorderBrush = theme.B(theme.RimBorder);
            _trackBg.Background = theme.B(theme.KeyBg);
            _trackFill.Background = theme.B(theme.AccentBg);
            _thumb.Fill = theme.B(theme.AccentBg);
            _thumb.Stroke = theme.B(theme.BodyMid);
            _valueText.Foreground = theme.B(theme.PrimaryText);
            UpdateVisuals();
        }

        public void ApplyScale(double scale)
        {
            _scale = Math.Max(0.75, Math.Min(1.5, scale));
            _shell.LayoutTransform = new ScaleTransform(_scale, _scale);
            Width = Math.Ceiling(BaseWidth * _scale);
            Height = Math.Ceiling(BaseHeight * _scale);
        }

        public async void ShowNearRemote(Window remote, FrameworkElement volAnchor, int deltaHint, bool muteToggled)
        {
            PositionOutsideRemote(remote, volAnchor);
            if (!IsVisible)
            {
                Show();
            }

            if (muteToggled)
            {
                _isMuted = !_isMuted;
            }
            else if (deltaHint != 0)
            {
                _isMuted = false;
                _volume = Math.Max(0, Math.Min(100, _volume + deltaHint));
            }
            UpdateVisuals();
            RestartHideTimer();

            // Sync real TV volume over UPnP in background (wait briefly for TV to apply click)
            if (_client != null && !string.IsNullOrWhiteSpace(_client.ActiveIp))
            {
                await Task.Delay(130);
                int? realVol = await _client.GetVolumeAsync();
                if (realVol.HasValue)
                {
                    _upnpSupported = true;
                    _volume = realVol.Value;
                }
                else
                {
                    _upnpSupported = false;
                }
                bool? realMute = await _client.GetMuteAsync();
                if (realMute.HasValue)
                {
                    _isMuted = realMute.Value;
                }
                UpdateVisuals();
            }
        }

        public void PositionOutsideRemote(Window remote, FrameworkElement volAnchor)
        {
            if (remote == null) return;
            double gap = 6 * _scale;
            double left = remote.Left - Width - gap;
            Rect workArea = SystemParameters.WorkArea;

            // Flip to right side of remote if not enough space on the left
            if (left < workArea.Left + 4)
            {
                left = remote.Left + remote.Width + gap;
            }

            // Align vertically with the VOL rocker
            double top = remote.Top + (remote.Height * 0.48) - (Height / 2.0);
            if (volAnchor != null && volAnchor.IsVisible && remote.IsVisible)
            {
                try
                {
                    Point pt = volAnchor.TranslatePoint(new Point(0, volAnchor.ActualHeight / 2.0), remote);
                    top = remote.Top + pt.Y - (Height / 2.0);
                }
                catch { }
            }

            if (top < workArea.Top + 6) top = workArea.Top + 6;
            if (top + Height > workArea.Bottom - 6) top = workArea.Bottom - Height - 6;

            Left = left;
            Top = top;
        }

        public void HideImmediately()
        {
            _hideTimer.Stop();
            if (IsVisible) Hide();
        }

        private void RestartHideTimer()
        {
            _hideTimer.Stop();
            _hideTimer.Start();
        }

        private void UpdateVisuals()
        {
            double displayVol = _isMuted ? 0 : _volume;
            double fillH = (displayVol / 100.0) * TrackHeight;
            _trackFill.Height = Math.Max(fillH > 0 ? 6 : 0, fillH);
            _thumb.Margin = new Thickness(0, 0, 0, Math.Max(0, Math.Min(TrackHeight - 6, fillH)) - 1);

            if (_isMuted || _volume == 0)
            {
                _speakerPath.Data = Geometry.Parse("M3,9 L7,9 L12,4 L12,20 L7,15 L3,15 Z M16,9 L22,15 M22,9 L16,15");
                _speakerPath.Stroke = _theme.B(_theme.MutedText);
                _valueText.Text = _isMuted ? "MUTE" : "0";
                _valueText.FontSize = _isMuted ? 9.5 : 11.5;
            }
            else
            {
                _speakerPath.Data = Geometry.Parse("M3,9 L7,9 L12,4 L12,20 L7,15 L3,15 Z M15.5,8.5 A5,5 0 0,1 15.5,15.5 M18.5,5.5 A9,9 0 0,1 18.5,18.5");
                _speakerPath.Stroke = _theme.B(_theme.PrimaryText);
                _valueText.Text = _volume.ToString();
                _valueText.FontSize = 11.5;
            }
        }

        private static ControlTemplate CreateSimpleRoundTemplate(double radius)
        {
            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;
            return tpl;
        }
    }
}
