using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;

namespace SamsungTvRemote
{
    public class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        private const string MutexName = @"Local\SamsungTvRemote_SingleInstance_Mutex";
        private const string ShowEventName = @"Local\SamsungTvRemote_Show_Event";

        private static AppConfig _config;
        private static SamsungTvClient _client;
        private static RemoteWindow _window;
        private static OnboardingWindow _onboardingWindow;
        private static MediaCenterBridge _mediaBridge;
        private static System.Windows.Threading.DispatcherTimer _nowPlayingTimer;
        private static NotifyIcon _trayIcon;
        private static Icon _currentIcon;
        private static ToolStripMenuItem _statusMenuItem;
        private static ToolStripMenuItem _autoStartMenuItem;
        private static EventWaitHandle _showEvent;
        private static System.Windows.Application _wpfApp;

        [STAThread]
        public static void Main(string[] args)
        {
            // Support helper flag to generate app.ico during build
            if (args != null && args.Length == 2 && string.Equals(args[0], "--generate-icon", StringComparison.OrdinalIgnoreCase))
            {
                TrayIconHelper.SaveAppIconFile(args[1]);
                return;
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    // Signal existing instance to pop up the remote flyout
                    try
                    {
                        using (EventWaitHandle evt = EventWaitHandle.OpenExisting(ShowEventName))
                        {
                            evt.Set();
                        }
                    }
                    catch { }
                    return;
                }

                try { SetProcessDPIAware(); } catch { }

                System.Windows.Forms.Application.EnableVisualStyles();
                System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);

                _wpfApp = new System.Windows.Application();
                _wpfApp.ShutdownMode = ShutdownMode.OnExplicitShutdown;

                _config = AppConfig.Load();
                _client = new SamsungTvClient();
                _client.TokenReceived += OnTokenReceived;
                _client.StatusChanged += OnClientStatusChanged;

                _window = new RemoteWindow(_config, _client, UpdateTrayTooltipAndMenu);

                // Native Windows Control Center / SMTC media integration
                _mediaBridge = new MediaCenterBridge(_window, delegate(string keyCode)
                {
                    if (_wpfApp != null)
                    {
                        _wpfApp.Dispatcher.BeginInvoke(new Action(async delegate
                        {
                            await QuickSendKey(keyCode);
                            if (keyCode == "KEY_PLAY") _window.SetPlayStateSynced(true, false);
                            else if (keyCode == "KEY_PAUSE") _window.SetPlayStateSynced(false, true);
                            else if (keyCode == "KEY_STOP") _window.SetPlayStateSynced(false, false);
                        }));
                    }
                });

                // Keep Windows Control Center instantly synced when user toggles Play/Pause/Stop on Remote or Spacebar!
                _window.PlaybackStateChanged += delegate(bool playing, bool paused)
                {
                    if (_mediaBridge != null) _mediaBridge.SetPlaybackState(playing, paused);
                };

                SetupTrayIcon();
                StartShowSignalListener();
                StartNowPlayingPoller();

                bool startMinimized = false;
                if (args != null)
                {
                    foreach (string a in args)
                    {
                        if (string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase))
                        {
                            startMinimized = true;
                        }
                    }
                }

                // Auto-connect in background if a TV IP is already saved
                if (!string.IsNullOrWhiteSpace(_config.TvIp))
                {
                    Task.Run(async delegate
                    {
                        await _client.ConnectAsync(_config.TvIp, _config.Port, _config.AuthToken, _config.ClientName);
                    });
                }

                // Always pop up cleanly on manual launch (only Windows boot startup uses --minimized).
                // On first run, launch the Tizen-style onboarding & TV pairing tour!
                if (!startMinimized)
                {
                    if (!_config.HasCompletedOnboarding)
                    {
                        ShowOnboardingWindow();
                    }
                    else
                    {
                        ShowRemoteWindow();
                    }
                }

                _wpfApp.Run();

                Cleanup();
            }
        }

        private static void OnTokenReceived(object sender, TokenReceivedEventArgs e)
        {
            if (e == null || string.IsNullOrWhiteSpace(e.Token)) return;
            if (string.Equals(_config.TvIp, e.Ip, StringComparison.OrdinalIgnoreCase))
            {
                _config.AuthToken = e.Token;
            }
            _config.Save();
        }

        private static void OnClientStatusChanged(object sender, TvStatusEventArgs e)
        {
            if (_wpfApp == null) return;
            _wpfApp.Dispatcher.BeginInvoke(new Action(delegate
            {
                UpdateTrayIcon(e.State);
                UpdateTrayTooltipAndMenu();
            }));
        }

        private static void SetupTrayIcon()
        {
            _currentIcon = TrayIconHelper.CreateTrayIcon(ConnectionState.Disconnected);
            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = _currentIcon;
            _trayIcon.Text = "Samsung TV Remote";
            _trayIcon.Visible = true;
            _trayIcon.ContextMenuStrip = BuildContextMenu();

            _trayIcon.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                {
                    ToggleRemoteWindowFromTray();
                }
            };

            UpdateTrayTooltipAndMenu();
        }

        private static ContextMenuStrip BuildContextMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Renderer = new DarkMenuRenderer();
            menu.ShowImageMargin = false;
            menu.Font = new Font("Segoe UI", 9.5f);

            ToolStripMenuItem openItem = new ToolStripMenuItem("Open TV Remote");
            openItem.Font = new Font("Segoe UI", 9.5f, System.Drawing.FontStyle.Bold);
            openItem.Click += delegate { ShowRemoteWindow(); };
            menu.Items.Add(openItem);

            _statusMenuItem = new ToolStripMenuItem("Status: Not connected");
            _statusMenuItem.Enabled = false;
            menu.Items.Add(_statusMenuItem);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem volUp = new ToolStripMenuItem("Volume +");
            volUp.Click += async delegate { await QuickSendKey("KEY_VOLUP"); };
            menu.Items.Add(volUp);

            ToolStripMenuItem volDown = new ToolStripMenuItem("Volume −");
            volDown.Click += async delegate { await QuickSendKey("KEY_VOLDOWN"); };
            menu.Items.Add(volDown);

            ToolStripMenuItem mute = new ToolStripMenuItem("Mute / Unmute");
            mute.Click += async delegate { await QuickSendKey("KEY_MUTE"); };
            menu.Items.Add(mute);

            ToolStripMenuItem play = new ToolStripMenuItem("Play");
            play.Click += async delegate { await QuickSendKey("KEY_PLAY"); };
            menu.Items.Add(play);

            ToolStripMenuItem pause = new ToolStripMenuItem("Pause");
            pause.Click += async delegate { await QuickSendKey("KEY_PAUSE"); };
            menu.Items.Add(pause);

            ToolStripMenuItem power = new ToolStripMenuItem("Power On / Off");
            power.Click += async delegate
            {
                if (_client.IsConnected)
                {
                    await _client.SendKeyAsync("KEY_POWER");
                }
                else
                {
                    if (!string.IsNullOrWhiteSpace(_config.TvMac))
                    {
                        await SamsungTvClient.SendWakeOnLanAsync(_config.TvMac, _config.TvIp);
                    }
                    await _client.SendKeyAsync("KEY_POWER");
                }
            };
            menu.Items.Add(power);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem scanItem = new ToolStripMenuItem("Scan Wi-Fi for Samsung TVs...");
            scanItem.Click += async delegate
            {
                ShowRemoteWindow();
                await _window.TriggerScanFromTrayAsync();
            };
            menu.Items.Add(scanItem);

            ToolStripMenuItem setupItem = new ToolStripMenuItem("Settings...");
            setupItem.Click += delegate
            {
                ShowRemoteWindow();
                _window.SwitchTab(2);
            };
            menu.Items.Add(setupItem);

            ToolStripMenuItem tourItem = new ToolStripMenuItem("Setup Tour...");
            tourItem.Click += delegate { ShowOnboardingWindow(); };
            menu.Items.Add(tourItem);

            _autoStartMenuItem = new ToolStripMenuItem("Start with Windows");
            _autoStartMenuItem.Checked = AppConfig.IsAutoStartEnabled();
            _autoStartMenuItem.Click += delegate
            {
                bool desired = !_autoStartMenuItem.Checked;
                if (AppConfig.SetAutoStart(desired))
                {
                    _autoStartMenuItem.Checked = desired;
                    _config.StartWithWindows = desired;
                    _config.Save();
                    _window.SyncConfigToSetupUi();
                }
            };
            menu.Items.Add(_autoStartMenuItem);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem exitItem = new ToolStripMenuItem("Exit");
            exitItem.Click += delegate { ExitApp(); };
            menu.Items.Add(exitItem);

            return menu;
        }

        private static async Task QuickSendKey(string keyCode)
        {
            if (string.IsNullOrWhiteSpace(_config.TvIp))
            {
                ShowRemoteWindow();
                _window.SwitchTab(2);
                return;
            }
            await _client.SendKeyAsync(keyCode);
        }

        private static void UpdateTrayIcon(ConnectionState state)
        {
            if (_trayIcon == null) return;
            Icon old = _currentIcon;
            _currentIcon = TrayIconHelper.CreateTrayIcon(state);
            _trayIcon.Icon = _currentIcon;
            if (old != null) old.Dispose();
        }

        private static void UpdateTrayTooltipAndMenu()
        {
            if (_trayIcon == null) return;
            string name = string.IsNullOrWhiteSpace(_config.TvName) ? "Samsung TV" : _config.TvName;
            string stateStr;
            switch (_client.State)
            {
                case ConnectionState.Connected: stateStr = "Connected"; break;
                case ConnectionState.Connecting: stateStr = "Connecting..."; break;
                case ConnectionState.WaitingForApproval: stateStr = "Allow on TV"; break;
                case ConnectionState.Error: stateStr = "Offline"; break;
                default: stateStr = string.IsNullOrWhiteSpace(_config.TvIp) ? "Not set up" : "Standby"; break;
            }

            string tip = string.Format("Samsung TV Remote — {0} ({1})", name, stateStr);
            if (tip.Length > 63) tip = tip.Substring(0, 63);
            _trayIcon.Text = tip;

            if (_statusMenuItem != null)
            {
                _statusMenuItem.Text = string.Format("{0}: {1}", name, stateStr);
            }
            if (_autoStartMenuItem != null)
            {
                _autoStartMenuItem.Checked = AppConfig.IsAutoStartEnabled();
            }
        }

        private static void ToggleRemoteWindowFromTray()
        {
            if (_window.IsVisible)
            {
                _window.HideAllPopups();
                return;
            }

            // Avoid reopening if Deactivated just hid the window from the exact same click on the tray icon
            if ((DateTime.UtcNow - _window.LastDeactivatedUtc).TotalMilliseconds < 280)
            {
                return;
            }

            ShowRemoteWindow();
        }

        public static void ShowOnboardingWindow()
        {
            if (_onboardingWindow != null && _onboardingWindow.IsVisible)
            {
                _onboardingWindow.Activate();
                _onboardingWindow.Focus();
                return;
            }

            _onboardingWindow = new OnboardingWindow(_config, _client, delegate
            {
                _onboardingWindow = null;
                _wpfApp.Dispatcher.BeginInvoke(new Action(delegate
                {
                    _window.SyncConfigToSetupUi();
                    UpdateTrayTooltipAndMenu();
                    ShowRemoteWindow();
                }));
            });
            _onboardingWindow.Show();
            _onboardingWindow.Activate();
            _onboardingWindow.Focus();
        }

        private static void ShowRemoteWindow()
        {
            _window.PositionNearTray();
            if (!_window.IsVisible)
            {
                _window.Show();
            }
            try
            {
                System.Windows.Interop.WindowInteropHelper helper = new System.Windows.Interop.WindowInteropHelper(_window);
                if (helper.Handle != IntPtr.Zero)
                {
                    SetForegroundWindow(helper.Handle);
                }
            }
            catch { }
            _window.Activate();
            _window.Focus();
            System.Windows.Input.Keyboard.Focus(_window);
        }

        private static void StartShowSignalListener()
        {
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            Thread t = new Thread(new ThreadStart(delegate
            {
                while (_showEvent != null)
                {
                    try
                    {
                        if (_showEvent.WaitOne())
                        {
                            if (_wpfApp != null)
                            {
                                _wpfApp.Dispatcher.BeginInvoke(new Action(delegate
                                {
                                    ShowRemoteWindow();
                                }));
                            }
                        }
                    }
                    catch
                    {
                        break;
                    }
                }
            }));
            t.IsBackground = true;
            t.Start();
        }

        private static void ExitApp()
        {
            try
            {
                if (_trayIcon != null)
                {
                    _trayIcon.Visible = false;
                }
            }
            catch { }
            _wpfApp.Shutdown();
        }

        private static void StartNowPlayingPoller()
        {
            _nowPlayingTimer = new System.Windows.Threading.DispatcherTimer();
            _nowPlayingTimer.Interval = TimeSpan.FromSeconds(6);
            _nowPlayingTimer.Tick += async delegate
            {
                if (_client == null || string.IsNullOrWhiteSpace(_config.TvIp)) return;
                if (!_client.IsConnected) return;
                try
                {
                    NowPlayingInfo np = await _client.GetNowPlayingAsync();
                    _window.UpdateNowPlayingUi(np);
                    if (_mediaBridge != null) _mediaBridge.UpdateNowPlaying(np, _config.TvName);

                    bool? muted = await _client.GetMuteAsync();
                    if (muted.HasValue) _window.UpdateMuteState(muted.Value);
                }
                catch { }
            };
            _nowPlayingTimer.Start();
        }

        private static void Cleanup()
        {
            try { if (_nowPlayingTimer != null) _nowPlayingTimer.Stop(); } catch { }
            try { if (_mediaBridge != null) _mediaBridge.Dispose(); } catch { }
            try
            {
                if (_showEvent != null)
                {
                    EventWaitHandle e = _showEvent;
                    _showEvent = null;
                    e.Close();
                }
            }
            catch { }
            try
            {
                if (_trayIcon != null)
                {
                    _trayIcon.Visible = false;
                    _trayIcon.Dispose();
                    _trayIcon = null;
                }
            }
            catch { }
            try { if (_currentIcon != null) _currentIcon.Dispose(); } catch { }
            try { if (_client != null) _client.Dispose(); } catch { }
        }
    }
}
