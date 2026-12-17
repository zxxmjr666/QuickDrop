using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows.Media;

namespace QuickDrop
{
    public class LocalEndpointInfo
    {
        public string InterfaceName { get; set; }
        public IPAddress Ip { get; set; }
        public IPAddress Mask { get; set; }
        public IPAddress Broadcast { get; set; }
        public int Score { get; set; }

        public override string ToString()
        {
            return string.Format("{0} ({1})", Ip, InterfaceName);
        }
    }

    public static class NetworkHelper
    {
        private static readonly string[] VirtualKeywords = new[]
        {
            "meta", "clash", "mihomo", "wintun", "wireguard", "tap", "tun",
            "vmware", "virtualbox", "vbox", "vethernet", "hyper-v", "wsl",
            "docker", "tailscale", "zerotier", "radmin", "hamachi", "loopback", "bluetooth", "蓝牙"
        };

        public static List<LocalEndpointInfo> GetActiveLanEndpoints()
        {
            var list = new List<LocalEndpointInfo>();
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;

                    string nameLower = ((nic.Name ?? "") + " " + (nic.Description ?? "")).ToLowerInvariant();
                    bool isVirtual = VirtualKeywords.Any(k => nameLower.Contains(k));

                    IPInterfaceProperties props;
                    try { props = nic.GetIPProperties(); }
                    catch { continue; }

                    bool hasGateway = false;
                    try
                    {
                        hasGateway = props.GatewayAddresses.Any(g =>
                            g != null && g.Address != null &&
                            g.Address.AddressFamily == AddressFamily.InterNetwork &&
                            !g.Address.Equals(IPAddress.Any));
                    }
                    catch { }

                    foreach (var uni in props.UnicastAddresses)
                    {
                        if (uni.Address == null || uni.Address.AddressFamily != AddressFamily.InterNetwork)
                            continue;

                        byte[] b = uni.Address.GetAddressBytes();
                        if (b[0] == 127) continue; // Loopback
                        // 198.18.0.0/15 is often used by Clash/Mihomo fake-ip / TUN
                        if (b[0] == 198 && (b[1] == 18 || b[1] == 19)) continue;

                        bool isApipa = (b[0] == 169 && b[1] == 254);
                        if (isApipa && isVirtual) continue;

                        IPAddress mask = uni.IPv4Mask ?? IPAddress.Parse("255.255.255.0");
                        IPAddress broadcast = ComputeBroadcast(uni.Address, mask);

                        int score = 0;
                        if (!isVirtual) score += 100;
                        if (hasGateway) score += 50;
                        if (IsPrivateLanIp(b)) score += 40;
                        if (nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet) score += 20;
                        if (nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) score += 18;
                        if (isApipa) score -= 60; // Only fallback for direct Ethernet cable without router

                        list.Add(new LocalEndpointInfo
                        {
                            InterfaceName = nic.Name,
                            Ip = uni.Address,
                            Mask = mask,
                            Broadcast = broadcast,
                            Score = score
                        });
                    }
                }
            }
            catch { }

            return list.OrderByDescending(x => x.Score).ToList();
        }

        private static bool IsPrivateLanIp(byte[] b)
        {
            if (b[0] == 10) return true;
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
            if (b[0] == 192 && b[1] == 168) return true;
            return false;
        }

        private static IPAddress ComputeBroadcast(IPAddress ip, IPAddress mask)
        {
            try
            {
                byte[] ipBytes = ip.GetAddressBytes();
                byte[] maskBytes = mask.GetAddressBytes();
                if (maskBytes.All(x => x == 0)) maskBytes = new byte[] { 255, 255, 255, 0 };
                byte[] bc = new byte[4];
                for (int i = 0; i < 4; i++)
                {
                    bc[i] = (byte)(ipBytes[i] | (~maskBytes[i] & 0xFF));
                }
                return new IPAddress(bc);
            }
            catch
            {
                return IPAddress.Broadcast;
            }
        }

        public static string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            double kb = bytes / 1024.0;
            if (kb < 1024) return kb.ToString("0.0") + " KB";
            double mb = kb / 1024.0;
            if (mb < 1024) return mb.ToString("0.00") + " MB";
            double gb = mb / 1024.0;
            return gb.ToString("0.00") + " GB";
        }
    }

    public class PeerDevice : INotifyPropertyChanged
    {
        private string _name;
        private string _ip;
        private int _port;
        private DateTime _lastSeen;
        private bool _isManual;
        private bool _isSelected;

        public string Id { get; set; }

        public string Name
        {
            get { return _name; }
            set { _name = value; OnProp("Name"); OnProp("Subtitle"); }
        }

        public string Ip
        {
            get { return _ip; }
            set { _ip = value; OnProp("Ip"); OnProp("Subtitle"); }
        }

        public int Port
        {
            get { return _port; }
            set { _port = value; OnProp("Port"); OnProp("Subtitle"); }
        }

        public DateTime LastSeen
        {
            get { return _lastSeen; }
            set { _lastSeen = value; OnProp("LastSeen"); }
        }

        public bool IsManual
        {
            get { return _isManual; }
            set { _isManual = value; OnProp("IsManual"); OnProp("TagText"); }
        }

        public bool IsSelected
        {
            get { return _isSelected; }
            set { _isSelected = value; OnProp("IsSelected"); }
        }

        public string Subtitle
        {
            get { return string.Format("{0}:{1}", Ip, Port); }
        }

        public string TagText
        {
            get { return IsManual ? "手动连接" : "自动发现"; }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnProp(string p)
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(p));
        }
    }

    public class TransferTaskItem : INotifyPropertyChanged
    {
        private long _transferredBytes;
        private double _speedBytesPerSec;
        private string _status;
        private string _savedPath;
        private string _errorMessage;

        public string Id { get; set; }
        public bool IsSend { get; set; }
        public bool IsText { get; set; }
        public string TextContent { get; set; }
        public string FileName { get; set; }
        public string RelativePath { get; set; }
        public string PeerName { get; set; }
        public long TotalBytes { get; set; }
        public DateTime Timestamp { get; set; }
        public Action CancelAction { get; set; }

        public long TransferredBytes
        {
            get { return _transferredBytes; }
            set
            {
                _transferredBytes = value;
                OnProp("TransferredBytes");
                OnProp("ProgressPercent");
                OnProp("ProgressDetailText");
            }
        }

        public double SpeedBytesPerSec
        {
            get { return _speedBytesPerSec; }
            set
            {
                _speedBytesPerSec = value;
                OnProp("SpeedBytesPerSec");
                OnProp("SpeedText");
                OnProp("ProgressDetailText");
            }
        }

        public string Status
        {
            get { return _status; }
            set
            {
                _status = value;
                OnProp("Status");
                OnProp("StatusColor");
                OnProp("IsRunning");
                OnProp("CanOpenFile");
                OnProp("ProgressDetailText");
            }
        }

        public string SavedPath
        {
            get { return _savedPath; }
            set
            {
                _savedPath = value;
                OnProp("SavedPath");
                OnProp("CanOpenFile");
            }
        }

        public string ErrorMessage
        {
            get { return _errorMessage; }
            set
            {
                _errorMessage = value;
                OnProp("ErrorMessage");
                OnProp("ProgressDetailText");
            }
        }

        public string DirectionBadge
        {
            get
            {
                if (IsText) return IsSend ? "↑ 发送文字" : "↓ 收到文字";
                return IsSend ? "↑ 发送" : "↓ 接收";
            }
        }

        private static SolidColorBrush FrozenBrush(byte r, byte g, byte b)
        {
            var br = new SolidColorBrush(Color.FromRgb(r, g, b));
            br.Freeze();
            return br;
        }

        private static readonly Brush BrTextBg = FrozenBrush(243, 232, 255);
        private static readonly Brush BrSendBg = FrozenBrush(219, 234, 254);
        private static readonly Brush BrRecvBg = FrozenBrush(209, 250, 229);
        private static readonly Brush BrTextFg = FrozenBrush(126, 34, 206);
        private static readonly Brush BrSendFg = FrozenBrush(29, 78, 216);
        private static readonly Brush BrRecvFg = FrozenBrush(4, 120, 87);
        private static readonly Brush BrDone = FrozenBrush(5, 150, 105);
        private static readonly Brush BrActive = FrozenBrush(37, 99, 235);
        private static readonly Brush BrErr = FrozenBrush(220, 38, 38);
        private static readonly Brush BrMuted = FrozenBrush(107, 114, 128);

        public Brush BadgeBackground
        {
            get
            {
                if (IsText) return BrTextBg;
                return IsSend ? BrSendBg : BrRecvBg;
            }
        }

        public Brush BadgeForeground
        {
            get
            {
                if (IsText) return BrTextFg;
                return IsSend ? BrSendFg : BrRecvFg;
            }
        }

        public Brush StatusColor
        {
            get
            {
                if (_status == "已完成") return BrDone;
                if (_status == "传输中") return BrActive;
                if (_status == "失败" || _status == "已取消") return BrErr;
                return BrMuted;
            }
        }

        public double ProgressPercent
        {
            get
            {
                if (IsText) return 100.0;
                if (TotalBytes <= 0) return _status == "已完成" ? 100.0 : 0.0;
                double pct = (_transferredBytes * 100.0) / TotalBytes;
                if (pct < 0) pct = 0;
                if (pct > 100) pct = 100;
                return pct;
            }
        }

        public string SpeedText
        {
            get
            {
                if (_status != "传输中" || _speedBytesPerSec <= 0) return "";
                return NetworkHelper.FormatSize((long)_speedBytesPerSec) + "/s";
            }
        }

        public string TitleText
        {
            get
            {
                if (IsText)
                {
                    string preview = (TextContent ?? "").Replace("\r", " ").Replace("\n", " ");
                    if (preview.Length > 60) preview = preview.Substring(0, 60) + "...";
                    return preview;
                }
                return !string.IsNullOrEmpty(RelativePath) ? RelativePath : FileName;
            }
        }

        public string ProgressDetailText
        {
            get
            {
                string peerInfo = (IsSend ? "目标: " : "来自: ") + (PeerName ?? "局域网设备");
                if (IsText)
                {
                    return string.Format("{0}  ·  {1} 字符  ·  {2:HH:mm:ss}", peerInfo, (TextContent ?? "").Length, Timestamp);
                }
                if (_status == "传输中")
                {
                    string spd = SpeedText;
                    string eta = "";
                    if (_speedBytesPerSec > 1024 && TotalBytes > _transferredBytes)
                    {
                        long remSec = (long)((TotalBytes - _transferredBytes) / _speedBytesPerSec);
                        eta = remSec < 60 ? string.Format(" · 剩余 {0}s", remSec) : string.Format(" · 剩余 {0}m{1}s", remSec / 60, remSec % 60);
                    }
                    return string.Format("{0}  ·  {1} / {2} ({3:0.0}%)  ·  {4}{5}",
                        peerInfo,
                        NetworkHelper.FormatSize(_transferredBytes),
                        NetworkHelper.FormatSize(TotalBytes),
                        ProgressPercent,
                        spd,
                        eta);
                }
                if (_status == "失败" || _status == "已取消")
                {
                    return string.Format("{0}  ·  {1}{2}",
                        peerInfo,
                        _status,
                        string.IsNullOrEmpty(_errorMessage) ? "" : (" (" + _errorMessage + ")"));
                }
                return string.Format("{0}  ·  {1}  ·  {2:HH:mm:ss}", peerInfo, NetworkHelper.FormatSize(TotalBytes), Timestamp);
            }
        }

        public bool IsRunning
        {
            get { return _status == "传输中" || _status == "等待中"; }
        }

        public bool CanOpenFile
        {
            get { return !IsText && _status == "已完成" && !string.IsNullOrEmpty(_savedPath) && File.Exists(_savedPath); }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        public void NotifyAll()
        {
            OnProp("TransferredBytes");
            OnProp("ProgressPercent");
            OnProp("SpeedText");
            OnProp("Status");
            OnProp("StatusColor");
            OnProp("IsRunning");
            OnProp("CanOpenFile");
            OnProp("ProgressDetailText");
        }

        private void OnProp(string p)
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(p));
        }
    }

    public class SharedFileEntry
    {
        public string Id { get; set; }
        public string FilePath { get; set; }
        public string FileName { get; set; }
        public long SizeBytes { get; set; }
        public string SizeText { get { return NetworkHelper.FormatSize(SizeBytes); } }
    }

    public class AppConfig
    {
        public string DeviceName { get; set; }
        public string SaveDirectory { get; set; }
        public string LastManualIp { get; set; }

        private static string ConfigPath
        {
            get
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QuickDrop");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return Path.Combine(dir, "settings.txt");
            }
        }

        public static AppConfig Load()
        {
            string defaultDownloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "QuickDrop");
            var cfg = new AppConfig
            {
                DeviceName = Environment.MachineName,
                SaveDirectory = defaultDownloads,
                LastManualIp = ""
            };
            try
            {
                if (File.Exists(ConfigPath))
                {
                    foreach (var line in File.ReadAllLines(ConfigPath))
                    {
                        int idx = line.IndexOf('=');
                        if (idx <= 0) continue;
                        string k = line.Substring(0, idx).Trim();
                        string v = line.Substring(idx + 1).Trim();
                        if (k == "DeviceName" && !string.IsNullOrEmpty(v)) cfg.DeviceName = v;
                        if (k == "SaveDirectory" && !string.IsNullOrEmpty(v)) cfg.SaveDirectory = v;
                        if (k == "LastManualIp") cfg.LastManualIp = v;
                    }
                }
            }
            catch { }

            try
            {
                if (!Directory.Exists(cfg.SaveDirectory))
                    Directory.CreateDirectory(cfg.SaveDirectory);
            }
            catch
            {
                cfg.SaveDirectory = defaultDownloads;
                try { Directory.CreateDirectory(cfg.SaveDirectory); } catch { }
            }
            return cfg;
        }

        public void Save()
        {
            try
            {
                File.WriteAllLines(ConfigPath, new[]
                {
                    "DeviceName=" + (DeviceName ?? Environment.MachineName),
                    "SaveDirectory=" + (SaveDirectory ?? ""),
                    "LastManualIp=" + (LastManualIp ?? "")
                });
            }
            catch { }
        }
    }
}
