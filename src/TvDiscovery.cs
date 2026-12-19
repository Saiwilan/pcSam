using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SamsungTvRemote
{
    public static class TvDiscovery
    {
        public static async Task<List<TvDeviceInfo>> DiscoverAsync(IProgress<string> progress, CancellationToken ct)
        {
            HashSet<string> candidateIps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<TvDeviceInfo> found = new List<TvDeviceInfo>();

            if (progress != null) progress.Report("Searching Wi-Fi via SSDP...");
            List<string> ssdpIps = await DiscoverSsdpAsync(ct);
            foreach (string ip in ssdpIps) candidateIps.Add(ip);

            // Probe SSDP candidates first
            foreach (string ip in new List<string>(candidateIps))
            {
                if (ct.IsCancellationRequested) break;
                TvDeviceInfo info = await SamsungTvClient.FetchDeviceInfoAsync(ip, 1200);
                if (info != null)
                {
                    AddUnique(found, info);
                }
            }

            // If SSDP didn't find anything (very common on Wi-Fi routers with multicast filtering),
            // do a fast parallel TCP scan of port 8001/8002 on the local /24 subnet.
            if (found.Count == 0 && !ct.IsCancellationRequested)
            {
                if (progress != null) progress.Report("Scanning local Wi-Fi subnet...");
                List<string> subnetIps = await ScanLocalSubnetsAsync(ct);
                foreach (string ip in subnetIps)
                {
                    if (ct.IsCancellationRequested) break;
                    if (ContainsIp(found, ip)) continue;
                    TvDeviceInfo info = await SamsungTvClient.FetchDeviceInfoAsync(ip, 1500);
                    if (info != null)
                    {
                        AddUnique(found, info);
                    }
                }
            }

            return found;
        }

        private static bool ContainsIp(List<TvDeviceInfo> list, string ip)
        {
            foreach (TvDeviceInfo d in list)
            {
                if (string.Equals(d.Ip, ip, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static void AddUnique(List<TvDeviceInfo> list, TvDeviceInfo info)
        {
            if (info == null || string.IsNullOrWhiteSpace(info.Ip)) return;
            if (!ContainsIp(list, info.Ip))
            {
                list.Add(info);
            }
        }

        private static async Task<List<string>> DiscoverSsdpAsync(CancellationToken ct)
        {
            HashSet<string> ips = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            object ipsLock = new object();

            string[] searchTargets = new string[]
            {
                "urn:samsung.com:device:RemoteControlReceiver:1",
                "urn:samsung.com:service:MainTVAgent2:1",
                "urn:dial-multiscreen-org:service:dial:1",
                "ssdp:all"
            };

            List<IPAddress> localIps = GetLocalIPv4Addresses();
            if (localIps.Count == 0) localIps.Add(IPAddress.Any);

            List<Task> tasks = new List<Task>();
            foreach (IPAddress localIp in localIps)
            {
                IPAddress bindIp = localIp;
                tasks.Add(Task.Run(delegate
                {
                    Socket sock = null;
                    try
                    {
                        sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                        sock.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                        sock.Bind(new IPEndPoint(bindIp, 0));
                        sock.ReceiveTimeout = 600;

                        IPEndPoint multicast = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900);
                        foreach (string st in searchTargets)
                        {
                            string msg = string.Format(
                                "M-SEARCH * HTTP/1.1\r\n" +
                                "HOST: 239.255.255.250:1900\r\n" +
                                "MAN: \"ssdp:discover\"\r\n" +
                                "MX: 2\r\n" +
                                "ST: {0}\r\n\r\n", st);
                            byte[] data = Encoding.ASCII.GetBytes(msg);
                            try { sock.SendTo(data, multicast); } catch { }
                        }

                        DateTime deadline = DateTime.UtcNow.AddMilliseconds(2200);
                        byte[] buf = new byte[4096];
                        EndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                        while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
                        {
                            try
                            {
                                int n = sock.ReceiveFrom(buf, ref remote);
                                if (n > 0)
                                {
                                    IPEndPoint rep = remote as IPEndPoint;
                                    if (rep != null)
                                    {
                                        string text = Encoding.ASCII.GetString(buf, 0, n);
                                        if (text.IndexOf("samsung", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                            text.IndexOf("RemoteControlReceiver", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                            text.IndexOf("8001", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                            text.IndexOf("8002", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                            text.IndexOf("Tizen", StringComparison.OrdinalIgnoreCase) >= 0)
                                        {
                                            lock (ipsLock)
                                            {
                                                ips.Add(rep.Address.ToString());
                                            }
                                        }
                                    }
                                }
                            }
                            catch (SocketException)
                            {
                                // Timeout, continue until deadline
                            }
                        }
                    }
                    catch { }
                    finally
                    {
                        if (sock != null)
                        {
                            try { sock.Close(); } catch { }
                        }
                    }
                }));
            }

            await Task.WhenAll(tasks);
            return new List<string>(ips);
        }

        private static async Task<List<string>> ScanLocalSubnetsAsync(CancellationToken ct)
        {
            List<string> openIps = new List<string>();
            object openLock = new object();

            List<string> prefixes = GetLocalSubnetPrefixes();
            List<string> allTargets = new List<string>();
            foreach (string prefix in prefixes)
            {
                for (int i = 1; i <= 254; i++)
                {
                    allTargets.Add(prefix + i.ToString());
                }
            }

            SemaphoreSlim throttle = new SemaphoreSlim(64, 64);
            List<Task> tasks = new List<Task>();

            foreach (string candidate in allTargets)
            {
                string ip = candidate;
                tasks.Add(Task.Run(async delegate
                {
                    if (ct.IsCancellationRequested) return;
                    await throttle.WaitAsync();
                    try
                    {
                        if (ct.IsCancellationRequested) return;
                        bool open = await ProbePortAsync(ip, 8001, 350);
                        if (!open)
                        {
                            open = await ProbePortAsync(ip, 8002, 350);
                        }
                        if (open)
                        {
                            lock (openLock)
                            {
                                openIps.Add(ip);
                            }
                        }
                    }
                    finally
                    {
                        throttle.Release();
                    }
                }));
            }

            await Task.WhenAll(tasks);
            throttle.Dispose();
            return openIps;
        }

        private static async Task<bool> ProbePortAsync(string ip, int port, int timeoutMs)
        {
            TcpClient client = new TcpClient();
            try
            {
                Task connectTask = client.ConnectAsync(ip, port);
                Task completed = await Task.WhenAny(connectTask, Task.Delay(timeoutMs));
                if (completed == connectTask && client.Connected)
                {
                    return true;
                }
                return false;
            }
            catch
            {
                return false;
            }
            finally
            {
                try { client.Close(); } catch { }
            }
        }

        private static List<IPAddress> GetLocalIPv4Addresses()
        {
            List<IPAddress> result = new List<IPAddress>();
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;

                    string desc = (ni.Description ?? "").ToLowerInvariant();
                    if (desc.Contains("virtual") || desc.Contains("vmware") || desc.Contains("vbox") || desc.Contains("hyper-v"))
                        continue;

                    IPInterfaceProperties props = ni.GetIPProperties();
                    foreach (UnicastIPAddressInformation ua in props.UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ua.Address))
                        {
                            result.Add(ua.Address);
                        }
                    }
                }
            }
            catch { }
            return result;
        }

        private static List<string> GetLocalSubnetPrefixes()
        {
            HashSet<string> prefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (IPAddress ip in GetLocalIPv4Addresses())
            {
                byte[] bytes = ip.GetAddressBytes();
                if (bytes.Length == 4)
                {
                    // Skip APIPA 169.254.x.x
                    if (bytes[0] == 169 && bytes[1] == 254) continue;
                    prefixes.Add(string.Format("{0}.{1}.{2}.", bytes[0], bytes[1], bytes[2]));
                }
            }
            return new List<string>(prefixes);
        }
    }
}
