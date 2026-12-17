using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace QuickDrop
{
    public class LanDiscovery : IDisposable
    {
        public const int DiscoveryPort = 5887;
        private static readonly IPAddress MulticastAddr = IPAddress.Parse("239.255.88.88");

        private readonly string _instanceId;
        private readonly Func<string> _getDeviceName;
        private readonly Func<int> _getHttpPort;
        private readonly ConcurrentDictionary<string, DateTime> _recentUnicastReply = new ConcurrentDictionary<string, DateTime>();

        private Socket _listenSocket;
        private Thread _listenThread;
        private Timer _beaconTimer;
        private volatile bool _running;

        public event Action<string, string, string, int> PeerDiscovered; // id, name, ip, port

        public LanDiscovery(string instanceId, Func<string> getDeviceName, Func<int> getHttpPort)
        {
            _instanceId = instanceId;
            _getDeviceName = getDeviceName;
            _getHttpPort = getHttpPort;
        }

        public void Start()
        {
            if (_running) return;
            _running = true;

            try
            {
                _listenSocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                _listenSocket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _listenSocket.EnableBroadcast = true;
                _listenSocket.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));

                foreach (var ep in NetworkHelper.GetActiveLanEndpoints())
                {
                    try
                    {
                        _listenSocket.SetSocketOption(
                            SocketOptionLevel.IP,
                            SocketOptionName.AddMembership,
                            new MulticastOption(MulticastAddr, ep.Ip));
                    }
                    catch { }
                }

                _listenThread = new Thread(ListenLoop) { IsBackground = true, Name = "QD-DiscoveryListen" };
                _listenThread.Start();
            }
            catch
            {
                // Even if UDP 5887 is occupied by another instance on the same PC, outbound broadcasts & manual IP still work
            }

            _beaconTimer = new Timer(_ => SendBeacons(), null, 100, 2500);
        }

        public void BroadcastNow()
        {
            ThreadPool.QueueUserWorkItem(_ => SendBeacons());
        }

        private string BuildPacket()
        {
            string name = _getDeviceName() ?? Environment.MachineName;
            string b64Name = Convert.ToBase64String(Encoding.UTF8.GetBytes(name));
            return string.Format("QD1|{0}|{1}|{2}", _instanceId, _getHttpPort(), b64Name);
        }

        private void SendBeacons()
        {
            if (!_running) return;
            byte[] payload = Encoding.UTF8.GetBytes(BuildPacket());

            var endpoints = NetworkHelper.GetActiveLanEndpoints();
            if (endpoints.Count == 0)
            {
                try
                {
                    using (var udp = new UdpClient())
                    {
                        udp.EnableBroadcast = true;
                        udp.Send(payload, payload.Length, new IPEndPoint(IPAddress.Broadcast, DiscoveryPort));
                    }
                }
                catch { }
                return;
            }

            foreach (var ep in endpoints)
            {
                try
                {
                    using (var sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                    {
                        sock.EnableBroadcast = true;
                        sock.Bind(new IPEndPoint(ep.Ip, 0));

                        try { sock.SendTo(payload, new IPEndPoint(ep.Broadcast, DiscoveryPort)); } catch { }
                        try { sock.SendTo(payload, new IPEndPoint(MulticastAddr, DiscoveryPort)); } catch { }
                        try { sock.SendTo(payload, new IPEndPoint(IPAddress.Broadcast, DiscoveryPort)); } catch { }
                    }
                }
                catch { }
            }
        }

        private void SendUnicastReply(IPAddress targetIp)
        {
            try
            {
                byte[] payload = Encoding.UTF8.GetBytes(BuildPacket());
                using (var sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    sock.SendTo(payload, new IPEndPoint(targetIp, DiscoveryPort));
                }
            }
            catch { }
        }

        private void ListenLoop()
        {
            byte[] buffer = new byte[2048];
            while (_running && _listenSocket != null)
            {
                try
                {
                    EndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                    int read = _listenSocket.ReceiveFrom(buffer, ref remote);
                    if (read <= 0) continue;

                    string msg = Encoding.UTF8.GetString(buffer, 0, read);
                    if (!msg.StartsWith("QD1|")) continue;

                    string[] parts = msg.Split('|');
                    if (parts.Length < 4) continue;

                    string peerId = parts[1];
                    if (peerId == _instanceId) continue; // Ignore self

                    int peerPort;
                    if (!int.TryParse(parts[2], out peerPort) || peerPort <= 0 || peerPort > 65535)
                        continue;

                    string peerName;
                    try { peerName = Encoding.UTF8.GetString(Convert.FromBase64String(parts[3])); }
                    catch { peerName = "Windows PC"; }

                    var ipEp = remote as IPEndPoint;
                    if (ipEp == null) continue;
                    string ipStr = ipEp.Address.ToString();

                    var handler = PeerDiscovered;
                    if (handler != null)
                        handler(peerId, peerName, ipStr, peerPort);

                    // Reply via unicast at most once every 2 seconds per peer for instant mutual discovery
                    DateTime now = DateTime.UtcNow;
                    DateTime last;
                    if (!_recentUnicastReply.TryGetValue(peerId, out last) || (now - last).TotalSeconds > 2.0)
                    {
                        _recentUnicastReply[peerId] = now;
                        SendUnicastReply(ipEp.Address);
                    }
                }
                catch
                {
                    if (!_running) break;
                    Thread.Sleep(100);
                }
            }
        }

        public void Dispose()
        {
            _running = false;
            try { if (_beaconTimer != null) _beaconTimer.Dispose(); } catch { }
            try { if (_listenSocket != null) _listenSocket.Close(); } catch { }
        }
    }
}
