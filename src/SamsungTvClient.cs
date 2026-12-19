using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace SamsungTvRemote
{
    public enum ConnectionState
    {
        Disconnected,
        Connecting,
        WaitingForApproval,
        Connected,
        Error
    }

    public class TvDeviceInfo
    {
        public string Ip { get; set; }
        public string Name { get; set; }
        public string ModelName { get; set; }
        public string WifiMac { get; set; }
        public string Os { get; set; }
        public bool TokenAuthSupport { get; set; }
        public bool SupportsSsl { get; set; }

        public TvDeviceInfo()
        {
            Ip = "";
            Name = "Samsung TV";
            ModelName = "";
            WifiMac = "";
            Os = "";
            TokenAuthSupport = true;
            SupportsSsl = true;
        }
    }

    public class InstalledApp
    {
        public string AppId { get; set; }
        public string Name { get; set; }
        public int AppType { get; set; }

        public InstalledApp()
        {
            AppId = "";
            Name = "";
            AppType = 2;
        }
    }

    public class NowPlayingInfo
    {
        public string Title { get; set; }
        public string Artist { get; set; }
        public string AppName { get; set; }
        public string ThumbnailUrl { get; set; }
        public bool IsPlaying { get; set; }
        public bool IsPaused { get; set; }
        public bool HasKnownPlaybackState { get; set; }
        public bool HasContent { get { return !string.IsNullOrWhiteSpace(Title) || !string.IsNullOrWhiteSpace(AppName); } }

        public NowPlayingInfo()
        {
            Title = "";
            Artist = "";
            AppName = "";
            ThumbnailUrl = "";
            IsPlaying = false;
            IsPaused = false;
            HasKnownPlaybackState = false;
        }
    }

    public class TvStatusEventArgs : EventArgs
    {
        public ConnectionState State { get; set; }
        public string Message { get; set; }

        public TvStatusEventArgs(ConnectionState state, string message)
        {
            State = state;
            Message = message;
        }
    }

    public class TokenReceivedEventArgs : EventArgs
    {
        public string Ip { get; set; }
        public string Token { get; set; }

        public TokenReceivedEventArgs(string ip, string token)
        {
            Ip = ip;
            Token = token;
        }
    }

    public class SamsungTvClient : IDisposable
    {
        private static readonly object TlsLock = new object();
        private static readonly HashSet<string> AllowedSelfSignedHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static bool TlsInitialized = false;

        private ClientWebSocket _ws;
        private CancellationTokenSource _rxCts;
        private readonly SemaphoreSlim _sendLock = new SemaphoreSlim(1, 1);
        private readonly SemaphoreSlim _connectLock = new SemaphoreSlim(1, 1);
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();

        private string _activeIp = "";
        private int _activePort = 8002;
        private bool _activeSsl = true;
        private string _token = "";
        private string _clientName = "SamsungPCRemote";
        private int _preferredPort = 0; // 0 = auto
        private int _upnpPort = 9197;
        private ConnectionState _state = ConnectionState.Disconnected;
        private string _statusMessage = "Not connected";
        private bool _disposed = false;
        private bool _explicitAuthFailure = false;
        private DateTime _lastFailedConnectUtc = DateTime.MinValue;
        private readonly object _logLock = new object();
        private readonly List<string> _recentLogs = new List<string>();
        private readonly object _appsLock = new object();
        private List<InstalledApp> _installedApps = new List<InstalledApp>();

        public event EventHandler<TvStatusEventArgs> StatusChanged;
        public event EventHandler<TokenReceivedEventArgs> TokenReceived;
        public event EventHandler<TvDeviceInfo> DeviceInfoUpdated;
        public event EventHandler<List<InstalledApp>> InstalledAppsUpdated;

        public ConnectionState State { get { return _state; } }
        public string StatusMessage { get { return _statusMessage; } }
        public string ActiveIp { get { return _activeIp; } }
        public int ActivePort { get { return _activePort; } }
        public bool IsConnected { get { return _state == ConnectionState.Connected && _ws != null && _ws.State == WebSocketState.Open; } }

        public List<InstalledApp> GetCachedInstalledApps()
        {
            lock (_appsLock)
            {
                return new List<InstalledApp>(_installedApps);
            }
        }

        public SamsungTvClient()
        {
            _json.MaxJsonLength = 4 * 1024 * 1024;
            EnsureTlsHandler();
        }

        public string GetDiagnosticLog()
        {
            lock (_logLock)
            {
                return string.Join(Environment.NewLine, _recentLogs.ToArray());
            }
        }

        private void Log(string msg)
        {
            string line = string.Format("[{0:HH:mm:ss}] {1}", DateTime.Now, msg);
            lock (_logLock)
            {
                _recentLogs.Add(line);
                if (_recentLogs.Count > 80) _recentLogs.RemoveAt(0);
            }
            try
            {
                string dir = AppConfig.ConfigDir;
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "debug.log");
                if (File.Exists(path) && new FileInfo(path).Length > 262144)
                {
                    File.WriteAllText(path, line + Environment.NewLine);
                }
                else
                {
                    File.AppendAllText(path, line + Environment.NewLine);
                }
            }
            catch { }
        }

        public static void EnsureTlsHandler()
        {
            lock (TlsLock)
            {
                if (TlsInitialized) return;
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
                ServicePointManager.Expect100Continue = false;
                ServicePointManager.ServerCertificateValidationCallback = ValidateServerCertificate;
                TlsInitialized = true;
            }
        }

        public static void AllowTvHost(string ip)
        {
            if (string.IsNullOrWhiteSpace(ip)) return;
            lock (TlsLock)
            {
                AllowedSelfSignedHosts.Add(ip.Trim());
            }
        }

        private static bool IsLocalLanHost(string host)
        {
            IPAddress ip;
            if (!IPAddress.TryParse((host ?? "").Trim('[', ']'), out ip)) return false;
            if (IPAddress.IsLoopback(ip)) return true;
            if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
            byte[] b = ip.GetAddressBytes();
            if (b[0] == 10) return true;
            if (b[0] == 192 && b[1] == 168) return true;
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
            if (b[0] == 169 && b[1] == 254) return true;
            return false;
        }

        private static bool ValidateServerCertificate(object sender, X509Certificate certificate, X509Chain chain, SslPolicyErrors sslPolicyErrors)
        {
            if (sslPolicyErrors == SslPolicyErrors.None) return true;

            HttpWebRequest req = sender as HttpWebRequest;
            if (req != null)
            {
                Uri uri = req.RequestUri ?? req.Address;
                if (uri != null && uri.Port == 8002)
                {
                    string host = (uri.Host ?? "").Trim('[', ']');
                    lock (TlsLock)
                    {
                        if (AllowedSelfSignedHosts.Contains(host) && IsLocalLanHost(host))
                        {
                            return true;
                        }
                    }
                    // Fallback: trust Samsung's own SmartView / Tizen self-signed cert only on local LAN port 8002
                    if (IsLocalLanHost(host) && certificate != null)
                    {
                        string subj = certificate.Subject ?? "";
                        string issuer = certificate.Issuer ?? "";
                        if (subj.IndexOf("SmartView", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            subj.IndexOf("Samsung", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            issuer.IndexOf("SmartView", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            issuer.IndexOf("Samsung", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        private void SetState(ConnectionState state, string message)
        {
            _state = state;
            _statusMessage = message ?? "";
            EventHandler<TvStatusEventArgs> handler = StatusChanged;
            if (handler != null)
            {
                handler(this, new TvStatusEventArgs(state, _statusMessage));
            }
        }

        public static async Task<TvDeviceInfo> FetchDeviceInfoAsync(string ip, int timeoutMs)
        {
            if (string.IsNullOrWhiteSpace(ip)) return null;
            ip = ip.Trim();
            EnsureTlsHandler();
            AllowTvHost(ip);

            TvDeviceInfo info = await TryFetchInfoUrlAsync(string.Format("http://{0}:8001/api/v2/", ip), ip, timeoutMs);
            if (info == null)
            {
                info = await TryFetchInfoUrlAsync(string.Format("https://{0}:8002/api/v2/", ip), ip, timeoutMs);
                if (info != null) info.SupportsSsl = true;
            }
            return info;
        }

        private static async Task<TvDeviceInfo> TryFetchInfoUrlAsync(string url, string ip, int timeoutMs)
        {
            return await Task.Run(delegate
            {
                try
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                    req.Method = "GET";
                    req.Timeout = timeoutMs;
                    req.ReadWriteTimeout = timeoutMs;
                    req.KeepAlive = false;

                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    using (Stream stream = resp.GetResponseStream())
                    using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                    {
                        string body = reader.ReadToEnd();
                        if (string.IsNullOrWhiteSpace(body)) return null;

                        JavaScriptSerializer ser = new JavaScriptSerializer();
                        Dictionary<string, object> root = ser.Deserialize<Dictionary<string, object>>(body);
                        if (root == null) return null;

                        TvDeviceInfo info = new TvDeviceInfo();
                        info.Ip = ip;

                        string rootName = GetDictString(root, "name");
                        if (!string.IsNullOrWhiteSpace(rootName)) info.Name = DecodeHtmlName(rootName);

                        Dictionary<string, object> device = GetDictObject(root, "device");
                        if (device != null)
                        {
                            string dName = GetDictString(device, "name");
                            if (!string.IsNullOrWhiteSpace(dName)) info.Name = DecodeHtmlName(dName);

                            info.ModelName = GetDictString(device, "modelName");
                            info.WifiMac = NormalizeMac(GetDictString(device, "wifiMac"));
                            info.Os = GetDictString(device, "OS");

                            string tokenSupport = GetDictString(device, "TokenAuthSupport");
                            if (!string.IsNullOrWhiteSpace(tokenSupport))
                            {
                                info.TokenAuthSupport = string.Equals(tokenSupport, "true", StringComparison.OrdinalIgnoreCase);
                            }
                            else
                            {
                                info.TokenAuthSupport = true;
                            }
                        }
                        else if (!root.ContainsKey("type") && !root.ContainsKey("id"))
                        {
                            return null;
                        }

                        string typeStr = GetDictString(root, "type");
                        if (!string.IsNullOrWhiteSpace(typeStr) &&
                            typeStr.IndexOf("Samsung", StringComparison.OrdinalIgnoreCase) < 0 &&
                            device == null)
                        {
                            return null;
                        }

                        if (string.IsNullOrWhiteSpace(info.Name)) info.Name = "Samsung TV (" + ip + ")";
                        return info;
                    }
                }
                catch
                {
                    return null;
                }
            });
        }

        private static string DecodeHtmlName(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            return WebUtility.HtmlDecode(value).Trim();
        }

        public async Task<bool> ConnectAsync(string ip, int preferredPort, string token, string clientName)
        {
            if (string.IsNullOrWhiteSpace(ip))
            {
                SetState(ConnectionState.Error, "Enter your Samsung TV IP address first");
                return false;
            }

            if (!await _connectLock.WaitAsync(0))
            {
                Log("ConnectAsync skipped (connection already in progress)");
                return IsConnected;
            }
            try
            {
                await DisconnectInternalAsync();
                _explicitAuthFailure = false;

                _activeIp = ip.Trim();
                _preferredPort = preferredPort;
                _token = token ?? "";
                _clientName = string.IsNullOrWhiteSpace(clientName) ? "SamsungPCRemote" : clientName.Trim();

                AllowTvHost(_activeIp);
                Log(string.Format("ConnectAsync start ip={0} prefPort={1} hasToken={2} client={3}",
                    _activeIp, _preferredPort, !string.IsNullOrWhiteSpace(_token), _clientName));
                SetState(ConnectionState.Connecting, "Connecting...");

                TvDeviceInfo info = await FetchDeviceInfoAsync(_activeIp, 2000);
                if (info != null)
                {
                    Log(string.Format("DeviceInfo name={0} model={1} os={2} tokenAuth={3} mac={4}",
                        info.Name, info.ModelName, info.Os, info.TokenAuthSupport, info.WifiMac));
                    EventHandler<TvDeviceInfo> infoHandler = DeviceInfoUpdated;
                    if (infoHandler != null) infoHandler(this, info);
                }

                List<KeyValuePair<int, bool>> attempts = new List<KeyValuePair<int, bool>>();
                if (_preferredPort == 8002)
                {
                    attempts.Add(new KeyValuePair<int, bool>(8002, true));
                }
                else if (_preferredPort == 8001)
                {
                    attempts.Add(new KeyValuePair<int, bool>(8001, false));
                }
                else
                {
                    if (info != null && !info.TokenAuthSupport)
                    {
                        attempts.Add(new KeyValuePair<int, bool>(8001, false));
                        attempts.Add(new KeyValuePair<int, bool>(8002, true));
                    }
                    else
                    {
                        attempts.Add(new KeyValuePair<int, bool>(8002, true));
                        attempts.Add(new KeyValuePair<int, bool>(8001, false));
                    }
                }

                Exception lastEx = null;
                foreach (KeyValuePair<int, bool> attempt in attempts)
                {
                    int port = attempt.Key;
                    bool useSsl = attempt.Value;
                    try
                    {
                        bool ok = await TryConnectWebSocketAsync(_activeIp, port, useSsl, _token, _clientName);
                        if (ok)
                        {
                            _activePort = port;
                            _activeSsl = useSsl;
                            _lastFailedConnectUtc = DateTime.MinValue;
                            // Fetch installed TV apps shortly after connecting
                            Task _ = Task.Run(async delegate
                            {
                                await Task.Delay(350);
                                await RequestInstalledAppsAsync();
                            });
                            return true;
                        }

                        if (_explicitAuthFailure)
                        {
                            Log(string.Format("Port {0} returned explicit auth failure/timeout; not falling back", port));
                            _lastFailedConnectUtc = DateTime.UtcNow;
                            return false;
                        }
                    }
                    catch (Exception ex)
                    {
                        lastEx = ex;
                        Log(string.Format("Port {0} ({1}) error: {2}", port, useSsl ? "wss" : "ws", FlattenException(ex)));
                    }
                }

                _lastFailedConnectUtc = DateTime.UtcNow;
                string errMsg = "Could not reach TV on " + _activeIp;
                if (lastEx != null)
                {
                    string shortErr = FlattenException(lastEx);
                    if (!string.IsNullOrWhiteSpace(shortErr))
                    {
                        if (shortErr.Length > 120) shortErr = shortErr.Substring(0, 117) + "...";
                        errMsg = shortErr;
                    }
                }
                SetState(ConnectionState.Error, errMsg);
                return false;
            }
            finally
            {
                _connectLock.Release();
            }
        }

        private static string FlattenException(Exception ex)
        {
            if (ex == null) return "";
            StringBuilder sb = new StringBuilder();
            Exception cur = ex;
            int depth = 0;
            while (cur != null && depth < 4)
            {
                if (!string.IsNullOrWhiteSpace(cur.Message))
                {
                    if (sb.Length > 0) sb.Append(" -> ");
                    sb.Append(cur.Message.Replace("\r", " ").Replace("\n", " ").Trim());
                }
                cur = cur.InnerException;
                depth++;
            }
            return sb.ToString();
        }

        private async Task<bool> TryConnectWebSocketAsync(string ip, int port, bool useSsl, string token, string clientName)
        {
            string encodedName = Convert.ToBase64String(Encoding.UTF8.GetBytes(clientName));
            string safeName = encodedName.Replace("+", "%2B").Replace("/", "%2F");
            string scheme = useSsl ? "wss" : "ws";
            string url = string.Format(
                "{0}://{1}:{2}/api/v2/channels/samsung.remote.control?name={3}",
                scheme, ip, port, safeName);

            if (useSsl && !string.IsNullOrWhiteSpace(token))
            {
                url += "&token=" + Uri.EscapeDataString(token);
            }

            string safeLogUrl = System.Text.RegularExpressions.Regex.Replace(url, @"([?&]token=)[^&]+", "$1***", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            Log("Opening WS: " + safeLogUrl);
            ClientWebSocket ws = new ClientWebSocket();
            ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(25);

            CancellationTokenSource connectCts = new CancellationTokenSource(6500);
            try
            {
                await ws.ConnectAsync(new Uri(url), connectCts.Token);
            }
            catch
            {
                ws.Dispose();
                connectCts.Dispose();
                throw;
            }
            connectCts.Dispose();

            Log(string.Format("WS transport opened on {0}:{1}", ip, port));
            _ws = ws;
            _rxCts = new CancellationTokenSource();

            TaskCompletionSource<bool> handshakeTcs = new TaskCompletionSource<bool>();
            bool needsApproval = useSsl && string.IsNullOrWhiteSpace(token);
            if (needsApproval)
            {
                SetState(ConnectionState.WaitingForApproval, "Allow on TV");
            }

            Task rxTask = Task.Run(async delegate { await ReceiveLoopAsync(ws, _rxCts.Token, handshakeTcs, ip); });

            int waitMs = needsApproval ? 35000 : 4000;
            Task completed = await Task.WhenAny(handshakeTcs.Task, Task.Delay(waitMs));
            if (completed == handshakeTcs.Task)
            {
                return handshakeTcs.Task.Result;
            }

            if (ws.State == WebSocketState.Open)
            {
                if (needsApproval)
                {
                    SetState(ConnectionState.WaitingForApproval, "Allow on TV");
                    return true;
                }
                SetState(ConnectionState.Connected, "Connected");
                return true;
            }
            return false;
        }

        private async Task ReceiveLoopAsync(ClientWebSocket ws, CancellationToken ct, TaskCompletionSource<bool> handshakeTcs, string ip)
        {
            byte[] buffer = new byte[16384];
            StringBuilder msgBuilder = new StringBuilder();

            try
            {
                while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
                {
                    msgBuilder.Clear();
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            Log(string.Format("TV closed WS: status={0} desc={1}", result.CloseStatus, result.CloseStatusDescription));
                            handshakeTcs.TrySetResult(false);
                            if (_ws == ws) SetState(ConnectionState.Disconnected, "Disconnected");
                            return;
                        }
                        msgBuilder.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                    } while (!result.EndOfMessage);

                    HandleIncomingMessage(msgBuilder.ToString(), ip, handshakeTcs);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Log("ReceiveLoop error: " + FlattenException(ex));
                handshakeTcs.TrySetResult(false);
                if (_ws == ws && !ct.IsCancellationRequested)
                {
                    SetState(ConnectionState.Disconnected, "Connection lost");
                }
            }
        }

        private void HandleIncomingMessage(string jsonText, string ip, TaskCompletionSource<bool> handshakeTcs)
        {
            if (string.IsNullOrWhiteSpace(jsonText)) return;
            try
            {
                Dictionary<string, object> msg = _json.Deserialize<Dictionary<string, object>>(jsonText);
                if (msg == null) return;

                string evt = GetDictString(msg, "event");
                if (string.Equals(evt, "ed.installedApp.get", StringComparison.OrdinalIgnoreCase))
                {
                    List<InstalledApp> parsed = ParseInstalledApps(msg);
                    Log("Parsed installed TV apps: " + parsed.Count);
                    if (parsed.Count > 0)
                    {
                        lock (_appsLock)
                        {
                            _installedApps = parsed;
                        }
                        EventHandler<List<InstalledApp>> appsHandler = InstalledAppsUpdated;
                        if (appsHandler != null) appsHandler(this, parsed);
                    }
                    return;
                }

                string redactedRx = System.Text.RegularExpressions.Regex.Replace(jsonText, "\"token\"\\s*:\\s*\"[^\"]+\"", "\"token\":\"***\"", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                Log("RX: " + (redactedRx.Length > 260 ? redactedRx.Substring(0, 260) + "..." : redactedRx));

                if (string.Equals(evt, "ms.channel.connect", StringComparison.OrdinalIgnoreCase))
                {
                    string newToken = ExtractTokenFromConnectEvent(msg);
                    if (!string.IsNullOrWhiteSpace(newToken))
                    {
                        Log("Captured auth token (len=" + newToken.Length + ")");
                        _token = newToken;
                        EventHandler<TokenReceivedEventArgs> tokHandler = TokenReceived;
                        if (tokHandler != null) tokHandler(this, new TokenReceivedEventArgs(ip, newToken));
                    }
                    SetState(ConnectionState.Connected, "Connected");
                    handshakeTcs.TrySetResult(true);
                }
                else if (string.Equals(evt, "ms.channel.unauthorized", StringComparison.OrdinalIgnoreCase))
                {
                    _explicitAuthFailure = true;
                    SetState(ConnectionState.Error, "Denied on TV");
                    handshakeTcs.TrySetResult(false);
                }
                else if (string.Equals(evt, "ms.channel.timeOut", StringComparison.OrdinalIgnoreCase))
                {
                    _explicitAuthFailure = true;
                    SetState(ConnectionState.Error, "Pairing timed out");
                    handshakeTcs.TrySetResult(false);
                }
                else if (string.Equals(evt, "ms.error", StringComparison.OrdinalIgnoreCase))
                {
                    Dictionary<string, object> data = GetDictObject(msg, "data");
                    string err = data != null ? GetDictString(data, "message") : "TV error";
                    Log("TV ms.error: " + err);
                }
            }
            catch (Exception ex)
            {
                Log("HandleIncomingMessage error: " + ex.Message);
            }
        }

        private static List<InstalledApp> ParseInstalledApps(Dictionary<string, object> msg)
        {
            List<InstalledApp> list = new List<InstalledApp>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            Dictionary<string, object> dataObj = GetDictObject(msg, "data");
            object rawArr = null;
            if (dataObj != null) dataObj.TryGetValue("data", out rawArr);
            if (rawArr == null) msg.TryGetValue("data", out rawArr);

            System.Collections.ArrayList arr = rawArr as System.Collections.ArrayList;
            if (arr == null) return list;

            foreach (object item in arr)
            {
                Dictionary<string, object> a = item as Dictionary<string, object>;
                if (a == null) continue;
                string id = GetDictString(a, "appId");
                string name = GetDictString(a, "name");
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name)) continue;
                if (seen.Contains(id)) continue;
                seen.Add(id);

                int appType = 2;
                object typeVal;
                if (a.TryGetValue("app_type", out typeVal) && typeVal != null)
                {
                    int.TryParse(typeVal.ToString(), out appType);
                }

                list.Add(new InstalledApp
                {
                    AppId = id.Trim(),
                    Name = DecodeHtmlName(name),
                    AppType = appType
                });
            }

            list.Sort(delegate(InstalledApp x, InstalledApp y)
            {
                return string.Compare(x.Name, y.Name, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        private static string ExtractTokenFromConnectEvent(Dictionary<string, object> msg)
        {
            Dictionary<string, object> data = GetDictObject(msg, "data");
            if (data == null) return "";

            string direct = GetDictString(data, "token");
            if (!string.IsNullOrWhiteSpace(direct)) return direct;

            object clientsObj;
            if (data.TryGetValue("clients", out clientsObj))
            {
                System.Collections.ArrayList arr = clientsObj as System.Collections.ArrayList;
                if (arr != null)
                {
                    foreach (object item in arr)
                    {
                        Dictionary<string, object> client = item as Dictionary<string, object>;
                        if (client == null) continue;
                        Dictionary<string, object> attrs = GetDictObject(client, "attributes");
                        if (attrs != null)
                        {
                            string tok = GetDictString(attrs, "token");
                            if (!string.IsNullOrWhiteSpace(tok)) return tok;
                        }
                        string cTok = GetDictString(client, "token");
                        if (!string.IsNullOrWhiteSpace(cTok)) return cTok;
                    }
                }
            }
            return "";
        }

        public async Task<bool> RequestInstalledAppsAsync()
        {
            if (!IsConnected) return false;
            Log("TX ed.installedApp.get");
            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["method"] = "ms.channel.emit";
            Dictionary<string, object> prms = new Dictionary<string, object>();
            prms["event"] = "ed.installedApp.get";
            prms["to"] = "host";
            payload["params"] = prms;
            return await SendJsonAsync(payload);
        }

        public async Task DisconnectAsync()
        {
            await _connectLock.WaitAsync();
            try
            {
                await DisconnectInternalAsync();
                SetState(ConnectionState.Disconnected, "Disconnected");
            }
            finally
            {
                _connectLock.Release();
            }
        }

        private async Task DisconnectInternalAsync()
        {
            CancellationTokenSource oldCts = _rxCts;
            _rxCts = null;
            if (oldCts != null) { try { oldCts.Cancel(); } catch { } }

            ClientWebSocket oldWs = _ws;
            _ws = null;
            if (oldWs != null)
            {
                try
                {
                    if (oldWs.State == WebSocketState.Open || oldWs.State == WebSocketState.CloseReceived)
                    {
                        CancellationTokenSource closeCts = new CancellationTokenSource(800);
                        await oldWs.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", closeCts.Token);
                        closeCts.Dispose();
                    }
                }
                catch { }
                try { oldWs.Dispose(); } catch { }
            }
            if (oldCts != null) { try { oldCts.Dispose(); } catch { } }
        }

        private async Task<bool> EnsureConnectedForSendAsync()
        {
            if (IsConnected) return true;
            if (string.IsNullOrWhiteSpace(_activeIp)) return false;
            if (_state == ConnectionState.Connecting || _state == ConnectionState.WaitingForApproval) return false;
            if (_explicitAuthFailure) return false;
            if ((DateTime.UtcNow - _lastFailedConnectUtc).TotalSeconds < 4.0) return false;

            bool reconnected = await ConnectAsync(_activeIp, _preferredPort, _token, _clientName);
            return reconnected && IsConnected;
        }

        public async Task<bool> SendKeyAsync(string keyCode)
        {
            if (string.IsNullOrWhiteSpace(keyCode)) return false;
            if (!await EnsureConnectedForSendAsync()) return false;

            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["method"] = "ms.remote.control";
            Dictionary<string, object> prms = new Dictionary<string, object>();
            prms["Cmd"] = "Click";
            prms["DataOfCmd"] = keyCode;
            prms["Option"] = "false";
            prms["TypeOfRemote"] = "SendRemoteKey";
            payload["params"] = prms;

            return await SendJsonAsync(payload);
        }

        public async Task<bool> SendTextAsync(string text, bool pressEnter)
        {
            if (text == null || text.Length == 0) return false;
            if (!await EnsureConnectedForSendAsync()) return false;

            string b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["method"] = "ms.remote.control";
            Dictionary<string, object> prms = new Dictionary<string, object>();
            prms["Cmd"] = b64;
            prms["DataOfCmd"] = "base64";
            prms["TypeOfRemote"] = "SendInputString";
            payload["params"] = prms;

            Log("TX SendInputString len=" + text.Length);
            bool ok = await SendJsonAsync(payload);

            if (ok)
            {
                await Task.Delay(90);
                Dictionary<string, object> endPayload = new Dictionary<string, object>();
                endPayload["method"] = "ms.remote.control";
                Dictionary<string, object> endParams = new Dictionary<string, object>();
                endParams["TypeOfRemote"] = "SendInputEnd";
                endPayload["params"] = endParams;
                Log("TX SendInputEnd");
                await SendJsonAsync(endPayload);
            }

            if (ok && pressEnter)
            {
                await Task.Delay(120);
                await SendKeyAsync("KEY_ENTER");
            }
            return ok;
        }

        public string ResolveInstalledAppId(string appName, string defaultAppId, string fallbackAppId)
        {
            List<InstalledApp> apps = GetCachedInstalledApps();
            if (apps.Count > 0 && !string.IsNullOrWhiteSpace(appName))
            {
                // Exact match first
                foreach (InstalledApp a in apps)
                {
                    if (string.Equals(a.Name, appName, StringComparison.OrdinalIgnoreCase)) return a.AppId;
                }
                // Contains match next
                foreach (InstalledApp a in apps)
                {
                    if (a.Name.IndexOf(appName, StringComparison.OrdinalIgnoreCase) >= 0) return a.AppId;
                }
            }
            return !string.IsNullOrWhiteSpace(defaultAppId) ? defaultAppId : fallbackAppId;
        }

        public async Task<bool> LaunchAppAsync(string appId, string fallbackAppId, int appType = 2)
        {
            if (string.IsNullOrWhiteSpace(appId)) return false;

            Log(string.Format("LaunchAppAsync id={0} alt={1} type={2}", appId, fallbackAppId ?? "", appType));

            // 1. Try REST POST /api/v2/applications/<appId> (most reliable on Tizen 2018-2026)
            bool restOk = false;
            if (!string.IsNullOrWhiteSpace(_activeIp))
            {
                restOk = await TryRestLaunchAppAsync(_activeIp, appId);
                if (!restOk && !string.IsNullOrWhiteSpace(fallbackAppId))
                {
                    restOk = await TryRestLaunchAppAsync(_activeIp, fallbackAppId);
                }
                if (restOk)
                {
                    Log("REST app launch succeeded for " + appId);
                    return true;
                }
            }

            // 2. Fallback: WebSocket ed.apps.launch (try DEEP_LINK for web apps & NATIVE_LAUNCH)
            if (!await EnsureConnectedForSendAsync()) return false;
            string primaryAction = (appType == 2 && !appId.StartsWith("org.")) ? "DEEP_LINK" : "NATIVE_LAUNCH";
            string altAction = primaryAction == "DEEP_LINK" ? "NATIVE_LAUNCH" : "DEEP_LINK";

            bool wsOk = await SendAppLaunchFrameAsync(appId, primaryAction);
            await Task.Delay(120);
            await SendAppLaunchFrameAsync(appId, altAction);

            if (!string.IsNullOrWhiteSpace(fallbackAppId) && !string.Equals(fallbackAppId, appId, StringComparison.OrdinalIgnoreCase))
            {
                await Task.Delay(120);
                await SendAppLaunchFrameAsync(fallbackAppId, primaryAction);
            }
            return wsOk;
        }

        private async Task<bool> TryRestLaunchAppAsync(string ip, string appId)
        {
            return await Task.Run(delegate
            {
                try
                {
                    string url = string.Format("http://{0}:8001/api/v2/applications/{1}", ip, Uri.EscapeDataString(appId));
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                    req.Method = "POST";
                    req.ContentLength = 0;
                    req.Timeout = 1800;
                    req.ReadWriteTimeout = 1800;
                    req.KeepAlive = false;
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    {
                        int code = (int)resp.StatusCode;
                        Log("REST POST " + appId + " -> HTTP " + code);
                        return code >= 200 && code < 300;
                    }
                }
                catch (Exception ex)
                {
                    Log("REST POST " + appId + " failed: " + ex.Message);
                    return false;
                }
            });
        }

        private async Task<bool> SendAppLaunchFrameAsync(string appId, string actionType)
        {
            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["method"] = "ms.channel.emit";
            Dictionary<string, object> prms = new Dictionary<string, object>();
            prms["event"] = "ed.apps.launch";
            prms["to"] = "host";
            Dictionary<string, object> data = new Dictionary<string, object>();
            data["appId"] = appId;
            data["action_type"] = actionType;
            prms["data"] = data;
            payload["params"] = prms;
            return await SendJsonAsync(payload);
        }

        private async Task<bool> SendJsonAsync(Dictionary<string, object> payload)
        {
            string json = _json.Serialize(payload);
            byte[] bytes = Encoding.UTF8.GetBytes(json);

            await _sendLock.WaitAsync();
            try
            {
                ClientWebSocket ws = _ws;
                if (ws == null || ws.State != WebSocketState.Open) return false;
                CancellationTokenSource cts = new CancellationTokenSource(3000);
                try
                {
                    await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, cts.Token);
                    return true;
                }
                finally
                {
                    cts.Dispose();
                }
            }
            catch
            {
                SetState(ConnectionState.Disconnected, "Connection lost");
                return false;
            }
            finally
            {
                _sendLock.Release();
            }
        }

        // ==================== UPnP VOLUME & NOW PLAYING ====================
        public async Task<int?> GetVolumeAsync()
        {
            if (string.IsNullOrWhiteSpace(_activeIp)) return null;
            int[] ports = new int[] { _upnpPort, _upnpPort == 9197 ? 7676 : 9197 };
            foreach (int p in ports)
            {
                string resp = await SendUpnpSoapAsync(
                    _activeIp, p, "RenderingControl1", "RenderingControl:1", "GetVolume",
                    "<u:GetVolume xmlns:u=\"urn:schemas-upnp-org:service:RenderingControl:1\"><InstanceID>0</InstanceID><Channel>Master</Channel></u:GetVolume>",
                    1100);
                if (!string.IsNullOrEmpty(resp))
                {
                    int val;
                    if (TryExtractXmlInt(resp, "CurrentVolume", out val))
                    {
                        _upnpPort = p;
                        return Math.Max(0, Math.Min(100, val));
                    }
                }
            }
            return null;
        }

        public async Task<bool> SetVolumeAsync(int volume)
        {
            if (string.IsNullOrWhiteSpace(_activeIp)) return false;
            volume = Math.Max(0, Math.Min(100, volume));
            string body = string.Format(
                "<u:SetVolume xmlns:u=\"urn:schemas-upnp-org:service:RenderingControl:1\"><InstanceID>0</InstanceID><Channel>Master</Channel><DesiredVolume>{0}</DesiredVolume></u:SetVolume>",
                volume);
            string resp = await SendUpnpSoapAsync(_activeIp, _upnpPort, "RenderingControl1", "RenderingControl:1", "SetVolume", body, 1100);
            if (!string.IsNullOrEmpty(resp)) return true;

            int altPort = _upnpPort == 9197 ? 7676 : 9197;
            resp = await SendUpnpSoapAsync(_activeIp, altPort, "RenderingControl1", "RenderingControl:1", "SetVolume", body, 1100);
            if (!string.IsNullOrEmpty(resp))
            {
                _upnpPort = altPort;
                return true;
            }
            return false;
        }

        public async Task<bool?> GetMuteAsync()
        {
            if (string.IsNullOrWhiteSpace(_activeIp)) return null;
            string resp = await SendUpnpSoapAsync(
                _activeIp, _upnpPort, "RenderingControl1", "RenderingControl:1", "GetMute",
                "<u:GetMute xmlns:u=\"urn:schemas-upnp-org:service:RenderingControl:1\"><InstanceID>0</InstanceID><Channel>Master</Channel></u:GetMute>",
                900);
            if (!string.IsNullOrEmpty(resp))
            {
                int val;
                if (TryExtractXmlInt(resp, "CurrentMute", out val)) return val != 0;
                if (resp.IndexOf("<CurrentMute>true</CurrentMute>", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (resp.IndexOf("<CurrentMute>false</CurrentMute>", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            }
            return null;
        }

        public async Task<NowPlayingInfo> GetNowPlayingAsync()
        {
            NowPlayingInfo info = new NowPlayingInfo();
            if (string.IsNullOrWhiteSpace(_activeIp)) return info;

            // 1. Check UPnP AVTransport1 (real media title & playback state for DLNA/cast/media playback)
            string transportResp = await SendUpnpSoapAsync(
                _activeIp, _upnpPort, "AVTransport1", "AVTransport:1", "GetTransportInfo",
                "<u:GetTransportInfo xmlns:u=\"urn:schemas-upnp-org:service:AVTransport:1\"><InstanceID>0</InstanceID></u:GetTransportInfo>",
                900);
            if (!string.IsNullOrEmpty(transportResp))
            {
                string state = ExtractXmlTag(transportResp, "CurrentTransportState");
                if (string.Equals(state, "PLAYING", StringComparison.OrdinalIgnoreCase))
                {
                    info.IsPlaying = true;
                    info.HasKnownPlaybackState = true;
                }
                else if (string.Equals(state, "PAUSED_PLAYBACK", StringComparison.OrdinalIgnoreCase))
                {
                    info.IsPaused = true;
                    info.HasKnownPlaybackState = true;
                }
            }

            string posResp = await SendUpnpSoapAsync(
                _activeIp, _upnpPort, "AVTransport1", "AVTransport:1", "GetPositionInfo",
                "<u:GetPositionInfo xmlns:u=\"urn:schemas-upnp-org:service:AVTransport:1\"><InstanceID>0</InstanceID></u:GetPositionInfo>",
                900);
            if (!string.IsNullOrEmpty(posResp))
            {
                string metaEscaped = ExtractXmlTag(posResp, "TrackMetaData");
                if (!string.IsNullOrEmpty(metaEscaped) && metaEscaped != "NOT_IMPLEMENTED")
                {
                    string meta = WebUtility.HtmlDecode(metaEscaped);
                    string title = ExtractXmlTag(meta, "dc:title");
                    string artist = ExtractXmlTag(meta, "upnp:artist");
                    if (string.IsNullOrWhiteSpace(artist)) artist = ExtractXmlTag(meta, "dc:creator");
                    string artUrl = ExtractXmlTag(meta, "upnp:albumArtURI");
                    if (!string.IsNullOrWhiteSpace(title)) info.Title = title.Trim();
                    if (!string.IsNullOrWhiteSpace(artist)) info.Artist = artist.Trim();
                    Uri parsedArt;
                    if (!string.IsNullOrWhiteSpace(artUrl) &&
                        Uri.TryCreate(artUrl.Trim(), UriKind.Absolute, out parsedArt) &&
                        (parsedArt.Scheme == Uri.UriSchemeHttp || parsedArt.Scheme == Uri.UriSchemeHttps))
                    {
                        info.ThumbnailUrl = parsedArt.AbsoluteUri;
                    }
                }
            }

            // 2. Probe visible running app via REST GET /api/v2/applications/<appId>
            string visibleApp = await DetectVisibleAppAsync(_activeIp);
            if (!string.IsNullOrWhiteSpace(visibleApp))
            {
                info.AppName = visibleApp;
                if (string.IsNullOrWhiteSpace(info.Title))
                {
                    info.Title = visibleApp;
                }
            }

            return info;
        }

        private async Task<string> DetectVisibleAppAsync(string ip)
        {
            List<InstalledApp> candidates = new List<InstalledApp>();
            List<InstalledApp> cached = GetCachedInstalledApps();

            string[] commonIds = new string[]
            {
                "111299001912", "3201907018807", "11101200001", "3201910019365",
                "3201512006785", "3201901017640", "3201606009684", "3201807016597",
                "org.tizen.browser", "3201710014981"
            };
            string[] commonNames = new string[]
            {
                "YouTube", "Netflix", "Netflix", "Prime Video",
                "Prime Video", "Disney+", "Spotify", "Apple TV",
                "Web Browser", "Samsung TV Plus"
            };

            HashSet<string> added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < commonIds.Length; i++)
            {
                candidates.Add(new InstalledApp { AppId = commonIds[i], Name = commonNames[i] });
                added.Add(commonIds[i]);
            }
            // Add up to 12 more installed apps
            foreach (InstalledApp a in cached)
            {
                if (candidates.Count >= 22) break;
                if (added.Add(a.AppId)) candidates.Add(a);
            }

            Task<string>[] tasks = new Task<string>[candidates.Count];
            for (int i = 0; i < candidates.Count; i++)
            {
                InstalledApp app = candidates[i];
                tasks[i] = Task.Run(delegate
                {
                    try
                    {
                        string url = string.Format("http://{0}:8001/api/v2/applications/{1}", ip, Uri.EscapeDataString(app.AppId));
                        HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                        req.Method = "GET";
                        req.Timeout = 450;
                        req.ReadWriteTimeout = 450;
                        req.KeepAlive = false;
                        using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                        using (Stream s = resp.GetResponseStream())
                        using (StreamReader sr = new StreamReader(s, Encoding.UTF8))
                        {
                            string body = sr.ReadToEnd();
                            if (body.IndexOf("\"visible\":true", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                body.IndexOf("\"visible\": true", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                return app.Name;
                            }
                        }
                    }
                    catch { }
                    return null;
                });
            }

            string[] results = await Task.WhenAll(tasks);
            foreach (string r in results)
            {
                if (!string.IsNullOrWhiteSpace(r)) return r;
            }
            return null;
        }

        private static async Task<string> SendUpnpSoapAsync(string ip, int port, string controlPath, string serviceType, string action, string innerXml, int timeoutMs)
        {
            return await Task.Run(delegate
            {
                try
                {
                    string url = string.Format("http://{0}:{1}/upnp/control/{2}", ip, port, controlPath);
                    string envelope =
                        "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
                        "<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\">" +
                        "<s:Body>" + innerXml + "</s:Body></s:Envelope>";
                    byte[] data = Encoding.UTF8.GetBytes(envelope);

                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                    req.Method = "POST";
                    req.ContentType = "text/xml; charset=\"utf-8\"";
                    req.Headers.Add("SOAPAction", string.Format("\"urn:schemas-upnp-org:service:{0}#{1}\"", serviceType, action));
                    req.Timeout = timeoutMs;
                    req.ReadWriteTimeout = timeoutMs;
                    req.KeepAlive = false;
                    req.ContentLength = data.Length;

                    using (Stream reqStream = req.GetRequestStream()) reqStream.Write(data, 0, data.Length);
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    using (Stream respStream = resp.GetResponseStream())
                    using (StreamReader sr = new StreamReader(respStream, Encoding.UTF8))
                    {
                        return sr.ReadToEnd();
                    }
                }
                catch
                {
                    return null;
                }
            });
        }

        private static string ExtractXmlTag(string xml, string tagName)
        {
            if (string.IsNullOrEmpty(xml)) return "";
            string open = "<" + tagName;
            int idx = xml.IndexOf(open, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return "";
            int gt = xml.IndexOf('>', idx);
            if (gt < 0) return "";
            int start = gt + 1;
            string close = "</" + tagName + ">";
            int end = xml.IndexOf(close, start, StringComparison.OrdinalIgnoreCase);
            if (end < 0) return "";
            return xml.Substring(start, end - start).Trim();
        }

        private static bool TryExtractXmlInt(string xml, string tagName, out int value)
        {
            value = 0;
            string text = ExtractXmlTag(xml, tagName);
            return int.TryParse(text, out value);
        }

        public static async Task<bool> SendWakeOnLanAsync(string macAddress, string tvIp)
        {
            byte[] macBytes = ParseMac(macAddress);
            if (macBytes == null) return false;

            return await Task.Run(delegate
            {
                try
                {
                    byte[] packet = new byte[102];
                    for (int i = 0; i < 6; i++) packet[i] = 0xFF;
                    for (int r = 1; r <= 16; r++) Buffer.BlockCopy(macBytes, 0, packet, r * 6, 6);

                    using (UdpClient udp = new UdpClient())
                    {
                        udp.EnableBroadcast = true;
                        int[] ports = new int[] { 9, 7 };
                        List<IPAddress> targets = new List<IPAddress> { IPAddress.Broadcast };
                        IPAddress parsedTv;
                        if (!string.IsNullOrWhiteSpace(tvIp) && IPAddress.TryParse(tvIp.Trim(), out parsedTv))
                        {
                            byte[] ipBytes = parsedTv.GetAddressBytes();
                            if (ipBytes.Length == 4) targets.Add(new IPAddress(new byte[] { ipBytes[0], ipBytes[1], ipBytes[2], 255 }));
                        }
                        foreach (IPAddress target in targets)
                        {
                            foreach (int port in ports)
                            {
                                try { udp.Send(packet, packet.Length, new IPEndPoint(target, port)); } catch { }
                            }
                        }
                    }
                    return true;
                }
                catch { return false; }
            });
        }

        public static string NormalizeMac(string mac)
        {
            if (string.IsNullOrWhiteSpace(mac)) return "";
            string clean = mac.Replace("-", "").Replace(":", "").Replace(".", "").Trim().ToUpperInvariant();
            if (clean.Length != 12) return mac.Trim();
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < 12; i += 2)
            {
                if (i > 0) sb.Append(':');
                sb.Append(clean.Substring(i, 2));
            }
            return sb.ToString();
        }

        private static byte[] ParseMac(string mac)
        {
            if (string.IsNullOrWhiteSpace(mac)) return null;
            string clean = mac.Replace("-", "").Replace(":", "").Replace(".", "").Replace(" ", "").Trim();
            if (clean.Length != 12) return null;
            try
            {
                byte[] bytes = new byte[6];
                for (int i = 0; i < 6; i++) bytes[i] = Convert.ToByte(clean.Substring(i * 2, 2), 16);
                return bytes;
            }
            catch { return null; }
        }

        private static string GetDictString(Dictionary<string, object> dict, string key)
        {
            object val;
            return (dict != null && dict.TryGetValue(key, out val) && val != null) ? val.ToString() : "";
        }

        private static Dictionary<string, object> GetDictObject(Dictionary<string, object> dict, string key)
        {
            object val;
            return (dict != null && dict.TryGetValue(key, out val)) ? val as Dictionary<string, object> : null;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { if (_rxCts != null) _rxCts.Cancel(); } catch { }
            try { if (_ws != null) _ws.Dispose(); } catch { }
            try { if (_rxCts != null) _rxCts.Dispose(); } catch { }
            _sendLock.Dispose();
            _connectLock.Dispose();
        }
    }
}
