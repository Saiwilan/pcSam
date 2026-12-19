using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Interop;
using Windows.Media;

namespace SamsungTvRemote
{
    [ComImport]
    [Guid("ddb0472d-c911-4a1f-86d9-dc3d71a95f5a")]
    [InterfaceType(ComInterfaceType.InterfaceIsIInspectable)]
    public interface ISystemMediaTransportControlsInterop
    {
        SystemMediaTransportControls GetForWindow([In] IntPtr appWindow, [In] ref Guid riid);
    }

    public class MediaCenterBridge : IDisposable
    {
        private static readonly Guid SmtcInterfaceGuid = new Guid("99fa3ff4-1742-42a6-902e-087d41f965ec");
        private static readonly Guid SmtcInteropGuid = new Guid("ddb0472d-c911-4a1f-86d9-dc3d71a95f5a");

        [DllImport("combase.dll", PreserveSig = false)]
        private static extern void RoGetActivationFactory(IntPtr activatableClassId, [In] ref Guid iid, out IntPtr factory);

        [DllImport("combase.dll", PreserveSig = false)]
        private static extern void WindowsCreateString([MarshalAs(UnmanagedType.LPWStr)] string sourceString, int length, out IntPtr hstring);

        [DllImport("combase.dll", PreserveSig = false)]
        private static extern void WindowsDeleteString(IntPtr hstring);

        private Windows.Media.Playback.MediaPlayer _mediaPlayer;
        private SystemMediaTransportControls _smtc;
        private readonly Action<string> _onMediaCommand;
        private string _lastTitle = "";
        private string _lastArtist = "";
        private string _lastThumb = "";
        private bool _disposed = false;

        public bool IsAvailable { get { return _smtc != null; } }
        public string InitError { get; private set; }

        public MediaCenterBridge(Window ownerWindow, Action<string> onMediaCommand)
        {
            _onMediaCommand = onMediaCommand;
            InitError = "";

            // Primary: Bind SMTC directly to our window handle using true WinRT IID
            try
            {
                IntPtr hwnd = new WindowInteropHelper(ownerWindow).EnsureHandle();
                IntPtr hClass = IntPtr.Zero;
                IntPtr pFactory = IntPtr.Zero;
                try
                {
                    string className = "Windows.Media.SystemMediaTransportControls";
                    WindowsCreateString(className, className.Length, out hClass);
                    Guid interopIid = SmtcInteropGuid;
                    RoGetActivationFactory(hClass, ref interopIid, out pFactory);
                    ISystemMediaTransportControlsInterop interop = (ISystemMediaTransportControlsInterop)Marshal.GetObjectForIUnknown(pFactory);
                    Guid smtcIid = SmtcInterfaceGuid;
                    _smtc = interop.GetForWindow(hwnd, ref smtcIid);
                }
                finally
                {
                    if (pFactory != IntPtr.Zero) Marshal.Release(pFactory);
                    if (hClass != IntPtr.Zero) WindowsDeleteString(hClass);
                }
            }
            catch (Exception ex)
            {
                InitError = ex.Message;
                _smtc = null;
            }

            // Fallback: Use Windows.Media.Playback.MediaPlayer SMTC (requires zero COM interop GUIDs)
            if (_smtc == null)
            {
                try
                {
                    _mediaPlayer = new Windows.Media.Playback.MediaPlayer();
                    _mediaPlayer.CommandManager.IsEnabled = false;
                    _smtc = _mediaPlayer.SystemMediaTransportControls;
                    InitError = "";
                }
                catch (Exception ex2)
                {
                    InitError = InitError + " | Fallback: " + ex2.Message;
                    _smtc = null;
                }
            }

            if (_smtc != null)
            {
                try
                {
                    _smtc.IsEnabled = true;
                    _smtc.IsPlayEnabled = true;
                    _smtc.IsPauseEnabled = true;
                    _smtc.IsStopEnabled = true;
                    _smtc.IsPreviousEnabled = true;
                    _smtc.IsNextEnabled = true;
                    _smtc.IsRewindEnabled = true;
                    _smtc.IsFastForwardEnabled = true;
                    _smtc.PlaybackStatus = MediaPlaybackStatus.Stopped;
                    _smtc.ButtonPressed += OnButtonPressed;
                }
                catch (Exception ex3)
                {
                    InitError = ex3.Message;
                }
            }
        }

        private void OnButtonPressed(SystemMediaTransportControls sender, SystemMediaTransportControlsButtonPressedEventArgs args)
        {
            if (_onMediaCommand == null) return;
            switch (args.Button)
            {
                case SystemMediaTransportControlsButton.Play:
                    _onMediaCommand("KEY_PLAY");
                    SetPlaybackState(true, false);
                    break;
                case SystemMediaTransportControlsButton.Pause:
                    _onMediaCommand("KEY_PAUSE");
                    SetPlaybackState(false, true);
                    break;
                case SystemMediaTransportControlsButton.Stop:
                    _onMediaCommand("KEY_STOP");
                    SetPlaybackState(false, false);
                    break;
                case SystemMediaTransportControlsButton.Rewind:
                case SystemMediaTransportControlsButton.Previous:
                    _onMediaCommand("KEY_REWIND");
                    break;
                case SystemMediaTransportControlsButton.FastForward:
                case SystemMediaTransportControlsButton.Next:
                    _onMediaCommand("KEY_FF");
                    break;
            }
        }

        public void UpdateNowPlaying(NowPlayingInfo info, string tvName)
        {
            if (_smtc == null || _disposed) return;
            try
            {
                string title = "";
                string artist = string.IsNullOrWhiteSpace(tvName) ? "Samsung TV" : tvName;

                if (info != null && info.HasContent)
                {
                    title = !string.IsNullOrWhiteSpace(info.Title) ? info.Title : info.AppName;
                    if (!string.IsNullOrWhiteSpace(info.Artist))
                    {
                        artist = info.Artist + " • " + artist;
                    }
                    else if (!string.IsNullOrWhiteSpace(info.AppName) && !string.Equals(title, info.AppName, StringComparison.OrdinalIgnoreCase))
                    {
                        artist = info.AppName + " • " + artist;
                    }
                }
                else
                {
                    title = "Ready to control";
                }

                string thumb = (info != null && !string.IsNullOrWhiteSpace(info.ThumbnailUrl)) ? info.ThumbnailUrl : "";
                if (title != _lastTitle || artist != _lastArtist || thumb != _lastThumb)
                {
                    _lastTitle = title;
                    _lastArtist = artist;
                    _lastThumb = thumb;
                    SystemMediaTransportControlsDisplayUpdater updater = _smtc.DisplayUpdater;
                    updater.Type = MediaPlaybackType.Video;
                    updater.VideoProperties.Title = title;
                    updater.VideoProperties.Subtitle = artist;
                    if (!string.IsNullOrWhiteSpace(thumb))
                    {
                        try
                        {
                            Uri thumbUri;
                            if (Uri.TryCreate(thumb, UriKind.Absolute, out thumbUri) &&
                                (thumbUri.Scheme == Uri.UriSchemeHttp || thumbUri.Scheme == Uri.UriSchemeHttps))
                            {
                                updater.Thumbnail = Windows.Storage.Streams.RandomAccessStreamReference.CreateFromUri(thumbUri);
                            }
                            else
                            {
                                updater.Thumbnail = null;
                            }
                        }
                        catch { updater.Thumbnail = null; }
                    }
                    else
                    {
                        updater.Thumbnail = null;
                    }
                    updater.Update();
                }

                // Only overwrite playback status when UPnP actually knows PLAYING/PAUSED.
                // Never reset to Stopped every poll cycle when watching YouTube/Netflix!
                if (info != null && info.HasKnownPlaybackState)
                {
                    SetPlaybackState(info.IsPlaying, info.IsPaused);
                }
            }
            catch { }
        }

        public void SetPlaybackState(bool playing, bool paused)
        {
            if (_smtc == null || _disposed) return;
            try
            {
                if (playing) _smtc.PlaybackStatus = MediaPlaybackStatus.Playing;
                else if (paused) _smtc.PlaybackStatus = MediaPlaybackStatus.Paused;
                else _smtc.PlaybackStatus = MediaPlaybackStatus.Stopped;
            }
            catch { }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                if (_smtc != null)
                {
                    _smtc.ButtonPressed -= OnButtonPressed;
                    _smtc.IsEnabled = false;
                }
                if (_mediaPlayer != null)
                {
                    _mediaPlayer.Dispose();
                    _mediaPlayer = null;
                }
            }
            catch { }
        }
    }
}
