using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace QuickDrop
{
    public class TransferEngine : IDisposable
    {
        private const int BufferSize = 1024 * 1024; // 1 MB streaming buffer for Gigabit+ speeds

        private readonly string _instanceId;
        private readonly Func<string> _getDeviceName;
        private readonly Func<string> _getSaveDirectory;
        private readonly Func<IList<SharedFileEntry>> _getSharedFiles;
        private readonly Func<IList<TransferTaskItem>> _getRecentTexts;

        private TcpListener _listener;
        private Thread _acceptThread;
        private volatile bool _running;

        public int Port { get; private set; }

        public event Action<TransferTaskItem> TaskCreated;
        public event Action<TransferTaskItem> TaskUpdated;

        public TransferEngine(
            string instanceId,
            Func<string> getDeviceName,
            Func<string> getSaveDirectory,
            Func<IList<SharedFileEntry>> getSharedFiles,
            Func<IList<TransferTaskItem>> getRecentTexts)
        {
            _instanceId = instanceId;
            _getDeviceName = getDeviceName ?? (() => Environment.MachineName);
            _getSaveDirectory = getSaveDirectory ?? (() => Path.GetTempPath());
            _getSharedFiles = getSharedFiles ?? (() => new List<SharedFileEntry>());
            _getRecentTexts = getRecentTexts ?? (() => new List<TransferTaskItem>());
        }

        public void Start(int preferredPort = 5888)
        {
            if (_running) return;
            for (int p = preferredPort; p < preferredPort + 20; p++)
            {
                try
                {
                    var listener = new TcpListener(IPAddress.Any, p);
                    listener.Server.ReceiveBufferSize = BufferSize;
                    listener.Server.SendBufferSize = BufferSize;
                    listener.Start(64);
                    _listener = listener;
                    Port = p;
                    _running = true;
                    _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "QD-HttpAccept" };
                    _acceptThread.Start();
                    return;
                }
                catch
                {
                    continue;
                }
            }
            throw new InvalidOperationException("无法绑定局域网传输端口 (5888-5907)。");
        }

        private void AcceptLoop()
        {
            while (_running && _listener != null)
            {
                try
                {
                    TcpClient client = _listener.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(_ => HandleClient(client));
                }
                catch
                {
                    if (!_running) break;
                }
            }
        }

        private void ConfigureSocket(TcpClient client)
        {
            client.NoDelay = true;
            client.ReceiveBufferSize = BufferSize;
            client.SendBufferSize = BufferSize;
            client.ReceiveTimeout = 30000;
            client.SendTimeout = 30000;
        }

        private void HandleClient(TcpClient client)
        {
            using (client)
            {
                try
                {
                    ConfigureSocket(client);
                    string remoteIp = "局域网设备";
                    try
                    {
                        var ep = client.Client.RemoteEndPoint as IPEndPoint;
                        if (ep != null) remoteIp = ep.Address.ToString();
                    }
                    catch { }

                    using (NetworkStream stream = client.GetStream())
                    {
                        ProcessHttpRequest(client, stream, remoteIp);
                        try { stream.Flush(); } catch { }
                        try { client.Client.Shutdown(SocketShutdown.Send); } catch { }
                    }
                }
                catch { }
            }
        }

        private void ProcessHttpRequest(TcpClient client, NetworkStream stream, string remoteIp)
        {
            try
            {
                {

                    // Read HTTP header up to \r\n\r\n (max 32 KB)
                    byte[] headerBuf = new byte[32768];
                    int headerLen = 0;
                    int bodyStart = -1;

                    while (headerLen < headerBuf.Length)
                    {
                        int n = stream.Read(headerBuf, headerLen, headerBuf.Length - headerLen);
                        if (n <= 0) return;
                        headerLen += n;
                        bodyStart = FindHeaderEnd(headerBuf, headerLen);
                        if (bodyStart >= 0) break;
                    }
                    if (bodyStart < 0) return;

                    string headerText = Encoding.ASCII.GetString(headerBuf, 0, bodyStart - 4);
                    string[] lines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.None);
                    if (lines.Length == 0) return;

                    string[] reqParts = lines[0].Split(' ');
                    if (reqParts.Length < 2) return;

                    string method = reqParts[0].ToUpperInvariant();
                    string rawTarget = reqParts[1];
                    string path = rawTarget;
                    string query = "";
                    int qIdx = rawTarget.IndexOf('?');
                    if (qIdx >= 0)
                    {
                        path = rawTarget.Substring(0, qIdx);
                        query = rawTarget.Substring(qIdx + 1);
                    }

                    var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 1; i < lines.Length; i++)
                    {
                        int cIdx = lines[i].IndexOf(':');
                        if (cIdx > 0)
                        {
                            headers[lines[i].Substring(0, cIdx).Trim()] = lines[i].Substring(cIdx + 1).Trim();
                        }
                    }

                    var queryParams = ParseQuery(query);
                    byte[] leftoverBody = new byte[headerLen - bodyStart];
                    if (leftoverBody.Length > 0)
                        Buffer.BlockCopy(headerBuf, bodyStart, leftoverBody, 0, leftoverBody.Length);

                    // Handle CORS preflight
                    if (method == "OPTIONS")
                    {
                        SendSimpleResponse(stream, "200 OK", "text/plain", new byte[0]);
                        return;
                    }

                    if (method == "GET" && (path == "/" || path == "/index.html"))
                    {
                        string html = WebPortalHtml.Build(_getDeviceName() ?? Environment.MachineName, Port);
                        SendSimpleResponse(stream, "200 OK", "text/html; charset=utf-8", Encoding.UTF8.GetBytes(html));
                        return;
                    }

                    if (method == "GET" && path == "/download-app")
                    {
                        string exePath = Assembly.GetExecutingAssembly().Location;
                        if (File.Exists(exePath))
                        {
                            StreamFileResponse(stream, exePath, "QuickDrop.exe");
                        }
                        else
                        {
                            SendSimpleResponse(stream, "404 Not Found", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("Not found"));
                        }
                        return;
                    }

                    if (method == "GET" && path == "/api/ping")
                    {
                        string json = string.Format(
                            "{{\"ok\":true,\"id\":\"{0}\",\"name\":\"{1}\",\"port\":{2}}}",
                            EscapeJson(_instanceId),
                            EscapeJson(_getDeviceName() ?? Environment.MachineName),
                            Port);
                        SendSimpleResponse(stream, "200 OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json));
                        return;
                    }

                    if (method == "GET" && path == "/api/shared")
                    {
                        string json = BuildSharedJson();
                        SendSimpleResponse(stream, "200 OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json));
                        return;
                    }

                    if (method == "GET" && path.StartsWith("/api/download/"))
                    {
                        string id = path.Substring("/api/download/".Length).Trim();
                        var entry = (_getSharedFiles() ?? new List<SharedFileEntry>()).FirstOrDefault(x => x.Id == id);
                        if (entry == null || !File.Exists(entry.FilePath))
                        {
                            SendSimpleResponse(stream, "404 Not Found", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("文件不存在或已取消共享"));
                            return;
                        }
                        StreamFileResponse(stream, entry.FilePath, entry.FileName);
                        return;
                    }

                    if ((method == "POST" || method == "PUT") && path == "/api/upload")
                    {
                        HandleFileUpload(client, stream, headers, queryParams, leftoverBody, remoteIp);
                        return;
                    }

                    if (method == "POST" && path == "/api/text")
                    {
                        HandleTextReceive(stream, headers, queryParams, leftoverBody, remoteIp);
                        return;
                    }

                    SendSimpleResponse(stream, "404 Not Found", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("Not Found"));
                }
            }
            catch { }
        }

        private void HandleFileUpload(
            TcpClient client,
            NetworkStream stream,
            Dictionary<string, string> headers,
            Dictionary<string, string> query,
            byte[] initialBody,
            string remoteIp)
        {
            // Disable short read timeout during large file streaming (still detects dead TCP connection)
            client.ReceiveTimeout = 120000;

            long contentLength = 0;
            string clStr;
            if (headers.TryGetValue("Content-Length", out clStr))
                long.TryParse(clStr, out contentLength);

            string expectVal;
            if (headers.TryGetValue("Expect", out expectVal) &&
                expectVal.IndexOf("100-continue", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                byte[] cont = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");
                stream.Write(cont, 0, cont.Length);
            }

            string rawName = GetMeta(headers, query, "X-File-Name", "name", "unnamed.bin");
            string rawRel = GetMeta(headers, query, "X-Rel-Path", "rel", "");
            string sender = GetMeta(headers, query, "X-Sender", "sender", remoteIp);

            string safeRel = SanitizeRelativePath(string.IsNullOrWhiteSpace(rawRel) ? rawName : rawRel);
            string fileName = Path.GetFileName(safeRel);
            if (string.IsNullOrWhiteSpace(fileName))
            {
                fileName = "received_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".bin";
                safeRel = fileName;
            }

            string saveRoot = _getSaveDirectory();
            if (!Directory.Exists(saveRoot)) Directory.CreateDirectory(saveRoot);

            string targetFullPath = GetUniqueFilePath(Path.Combine(saveRoot, safeRel));
            string targetDir = Path.GetDirectoryName(targetFullPath);
            if (!string.IsNullOrEmpty(targetDir) && !Directory.Exists(targetDir))
                Directory.CreateDirectory(targetDir);

            string tempPath = targetFullPath + ".qdpart";
            bool cancelled = false;

            var task = new TransferTaskItem
            {
                Id = Guid.NewGuid().ToString("N"),
                IsSend = false,
                IsText = false,
                FileName = Path.GetFileName(targetFullPath),
                RelativePath = safeRel.Replace('\\', '/'),
                PeerName = sender,
                TotalBytes = contentLength,
                TransferredBytes = 0,
                Status = "传输中",
                Timestamp = DateTime.Now
            };
            task.CancelAction = () =>
            {
                cancelled = true;
                try { client.Close(); } catch { }
            };

            NotifyCreated(task);

            long received = 0;
            var sw = Stopwatch.StartNew();
            long lastUiMs = 0;
            long lastBytes = 0;

            try
            {
                using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, FileOptions.SequentialScan))
                {
                    if (initialBody.Length > 0)
                    {
                        int toWrite = contentLength > 0
                            ? (int)Math.Min(initialBody.Length, contentLength)
                            : initialBody.Length;
                        fs.Write(initialBody, 0, toWrite);
                        received += toWrite;
                    }

                    byte[] buf = new byte[BufferSize];
                    while (received < contentLength)
                    {
                        if (cancelled) throw new OperationCanceledException();
                        int toRead = (int)Math.Min(buf.Length, contentLength - received);
                        int n = stream.Read(buf, 0, toRead);
                        if (n <= 0)
                            throw new IOException("连接中断，未接收完整文件");

                        fs.Write(buf, 0, n);
                        received += n;

                        long nowMs = sw.ElapsedMilliseconds;
                        if (nowMs - lastUiMs >= 100)
                        {
                            double dt = (nowMs - lastUiMs) / 1000.0;
                            task.SpeedBytesPerSec = dt > 0 ? (received - lastBytes) / dt : 0;
                            task.TransferredBytes = received;
                            lastUiMs = nowMs;
                            lastBytes = received;
                            NotifyUpdated(task);
                        }
                    }
                    fs.Flush();
                }

                // Finalize rename (only re-number if the final destination file itself appeared concurrently)
                if (File.Exists(targetFullPath))
                    targetFullPath = GetUniqueFilePath(targetFullPath, tempPath);
                File.Move(tempPath, targetFullPath);

                task.TransferredBytes = received;
                task.TotalBytes = received;
                task.SpeedBytesPerSec = 0;
                task.SavedPath = targetFullPath;
                task.FileName = Path.GetFileName(targetFullPath);
                task.Status = "已完成";
                NotifyUpdated(task);

                string okJson = "{\"ok\":true}";
                SendSimpleResponse(stream, "200 OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(okJson));
            }
            catch (Exception ex)
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                task.SpeedBytesPerSec = 0;
                if (cancelled || ex is OperationCanceledException)
                {
                    task.Status = "已取消";
                }
                else
                {
                    task.ErrorMessage = ex.Message;
                    task.Status = "失败";
                }
                NotifyUpdated(task);
            }
        }

        private void HandleTextReceive(
            NetworkStream stream,
            Dictionary<string, string> headers,
            Dictionary<string, string> query,
            byte[] initialBody,
            string remoteIp)
        {
            long contentLength = 0;
            string clStr;
            if (headers.TryGetValue("Content-Length", out clStr))
                long.TryParse(clStr, out contentLength);

            if (contentLength <= 0 || contentLength > 4 * 1024 * 1024)
            {
                SendSimpleResponse(stream, "400 Bad Request", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("Invalid text length"));
                return;
            }

            byte[] data = new byte[contentLength];
            int copied = (int)Math.Min(initialBody.Length, contentLength);
            if (copied > 0) Buffer.BlockCopy(initialBody, 0, data, 0, copied);

            while (copied < contentLength)
            {
                int n = stream.Read(data, copied, (int)contentLength - copied);
                if (n <= 0) return;
                copied += n;
            }

            string text = Encoding.UTF8.GetString(data);
            string sender = GetMeta(headers, query, "X-Sender", "sender", remoteIp);

            var task = new TransferTaskItem
            {
                Id = Guid.NewGuid().ToString("N"),
                IsSend = false,
                IsText = true,
                TextContent = text,
                FileName = "文本消息",
                PeerName = sender,
                TotalBytes = data.Length,
                TransferredBytes = data.Length,
                Status = "已完成",
                Timestamp = DateTime.Now
            };
            NotifyCreated(task);

            SendSimpleResponse(stream, "200 OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes("{\"ok\":true}"));
        }

        // ===================== OUTBOUND CLIENT METHODS =====================

        public Task<PeerDevice> ProbePeerAsync(string hostInput, int defaultPort = 5888)
        {
            return Task.Run(() =>
            {
                string input = (hostInput ?? "").Trim();
                if (input.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                    input = input.Substring(7);
                input = input.TrimEnd('/');

                string host = input;
                int port = defaultPort;
                int colon = input.LastIndexOf(':');
                if (colon > 0)
                {
                    host = input.Substring(0, colon);
                    if (!int.TryParse(input.Substring(colon + 1), out port))
                        port = defaultPort;
                }

                using (var client = new TcpClient())
                {
                    var ar = client.BeginConnect(host, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(2.5)))
                        throw new TimeoutException("连接超时，请确认对方已打开 QuickDrop 且在同一局域网");
                    client.EndConnect(ar);
                    ConfigureSocket(client);

                    NetworkStream ns = client.GetStream();
                    string req = string.Format("GET /api/ping HTTP/1.1\r\nHost: {0}:{1}\r\nConnection: close\r\n\r\n", host, port);
                    byte[] reqBytes = Encoding.ASCII.GetBytes(req);
                    ns.Write(reqBytes, 0, reqBytes.Length);

                    using (var ms = new MemoryStream())
                    {
                        byte[] buf = new byte[4096];
                        int n;
                        while ((n = ns.Read(buf, 0, buf.Length)) > 0)
                            ms.Write(buf, 0, n);

                        string resp = Encoding.UTF8.GetString(ms.ToArray());
                        int bodyIdx = resp.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                        if (bodyIdx < 0 || !resp.StartsWith("HTTP/1.1 200"))
                            throw new IOException("目标端口未运行 QuickDrop 服务");

                        string json = resp.Substring(bodyIdx + 4);
                        string id = ExtractJsonString(json, "id") ?? (host + ":" + port);
                        string name = ExtractJsonString(json, "name") ?? host;

                        return new PeerDevice
                        {
                            Id = id,
                            Name = name,
                            Ip = host,
                            Port = port,
                            LastSeen = DateTime.Now,
                            IsManual = true
                        };
                    }
                }
            });
        }

        public Task SendPathsAsync(PeerDevice peer, IEnumerable<string> paths)
        {
            return Task.Run(() =>
            {
                var itemsToSend = new List<Tuple<string, string>>(); // fullPath, relativePath
                foreach (string rawPath in paths)
                {
                    if (string.IsNullOrWhiteSpace(rawPath)) continue;
                    if (File.Exists(rawPath))
                    {
                        itemsToSend.Add(Tuple.Create(rawPath, Path.GetFileName(rawPath)));
                    }
                    else if (Directory.Exists(rawPath))
                    {
                        string trimmed = rawPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                        string folderName = Path.GetFileName(trimmed);
                        string parentDir = Path.GetDirectoryName(trimmed) ?? trimmed;
                        EnumerateDirectorySafe(trimmed, parentDir, folderName, itemsToSend);
                    }
                }

                // Pre-create queued UI items so user sees the entire batch immediately
                var queued = new List<Tuple<string, TransferTaskItem, CancellationTokenSource>>();
                foreach (var entry in itemsToSend)
                {
                    long len = 0;
                    try { len = new FileInfo(entry.Item1).Length; } catch { }
                    var cts = new CancellationTokenSource();
                    var taskItem = new TransferTaskItem
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        IsSend = true,
                        IsText = false,
                        FileName = Path.GetFileName(entry.Item1),
                        RelativePath = entry.Item2.Replace('\\', '/'),
                        PeerName = string.Format("{0} ({1})", peer.Name, peer.Ip),
                        TotalBytes = len,
                        TransferredBytes = 0,
                        SavedPath = entry.Item1,
                        Status = "等待中",
                        Timestamp = DateTime.Now
                    };
                    queued.Add(Tuple.Create(entry.Item1, taskItem, cts));
                    NotifyCreated(taskItem);
                }

                foreach (var q in queued)
                {
                    SendSingleFile(peer, q.Item1, q.Item2, q.Item3);
                }
            });
        }

        private void SendSingleFile(PeerDevice peer, string fullPath, TransferTaskItem task, CancellationTokenSource cts)
        {
            TcpClient client = null;
            task.CancelAction = () =>
            {
                cts.Cancel();
                try { if (client != null) client.Close(); } catch { }
            };

            if (cts.IsCancellationRequested)
            {
                task.Status = "已取消";
                NotifyUpdated(task);
                return;
            }

            try
            {
                var fi = new FileInfo(fullPath);
                if (!fi.Exists)
                    throw new FileNotFoundException("源文件不存在");

                long total = fi.Length;
                task.TotalBytes = total;
                task.Status = "传输中";
                NotifyUpdated(task);

                client = new TcpClient();
                var ar = client.BeginConnect(peer.Ip, peer.Port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(4)))
                    throw new TimeoutException("连接对方电脑超时");
                client.EndConnect(ar);
                ConfigureSocket(client);
                client.SendTimeout = 120000;
                client.ReceiveTimeout = 120000;

                NetworkStream ns = client.GetStream();
                string senderName = _getDeviceName() ?? Environment.MachineName;

                string reqHeader = string.Format(
                    "POST /api/upload HTTP/1.1\r\n" +
                    "Host: {0}:{1}\r\n" +
                    "Content-Type: application/octet-stream\r\n" +
                    "Content-Length: {2}\r\n" +
                    "X-File-Name: {3}\r\n" +
                    "X-Rel-Path: {4}\r\n" +
                    "X-Sender: {5}\r\n" +
                    "Connection: close\r\n\r\n",
                    peer.Ip,
                    peer.Port,
                    total,
                    Uri.EscapeDataString(task.FileName),
                    Uri.EscapeDataString(task.RelativePath),
                    Uri.EscapeDataString(senderName));

                byte[] hdrBytes = Encoding.ASCII.GetBytes(reqHeader);
                ns.Write(hdrBytes, 0, hdrBytes.Length);

                long sent = 0;
                var sw = Stopwatch.StartNew();
                long lastUiMs = 0;
                long lastBytes = 0;

                using (var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.SequentialScan))
                {
                    byte[] buf = new byte[BufferSize];
                    while (sent < total)
                    {
                        if (cts.IsCancellationRequested)
                            throw new OperationCanceledException();

                        int n = fs.Read(buf, 0, buf.Length);
                        if (n <= 0) break;

                        ns.Write(buf, 0, n);
                        sent += n;

                        long nowMs = sw.ElapsedMilliseconds;
                        if (nowMs - lastUiMs >= 100)
                        {
                            double dt = (nowMs - lastUiMs) / 1000.0;
                            task.SpeedBytesPerSec = dt > 0 ? (sent - lastBytes) / dt : 0;
                            task.TransferredBytes = sent;
                            lastUiMs = nowMs;
                            lastBytes = sent;
                            NotifyUpdated(task);
                        }
                    }
                }
                ns.Flush();

                // Read response status line
                byte[] respBuf = new byte[1024];
                int rn = ns.Read(respBuf, 0, respBuf.Length);
                string respText = rn > 0 ? Encoding.UTF8.GetString(respBuf, 0, rn) : "";
                if (!respText.StartsWith("HTTP/1.1 200"))
                    throw new IOException("对方未确认接收完成");

                task.TransferredBytes = total;
                task.SpeedBytesPerSec = 0;
                task.Status = "已完成";
                NotifyUpdated(task);
            }
            catch (Exception ex)
            {
                task.SpeedBytesPerSec = 0;
                if (cts.IsCancellationRequested || ex is OperationCanceledException)
                {
                    task.Status = "已取消";
                }
                else
                {
                    task.ErrorMessage = ex.Message;
                    task.Status = "失败";
                }
                NotifyUpdated(task);
            }
            finally
            {
                try { if (client != null) client.Close(); } catch { }
            }
        }

        public Task SendTextAsync(PeerDevice peer, string text)
        {
            return Task.Run(() =>
            {
                byte[] body = Encoding.UTF8.GetBytes(text ?? "");
                var task = new TransferTaskItem
                {
                    Id = Guid.NewGuid().ToString("N"),
                    IsSend = true,
                    IsText = true,
                    TextContent = text,
                    FileName = "文本消息",
                    PeerName = string.Format("{0} ({1})", peer.Name, peer.Ip),
                    TotalBytes = body.Length,
                    TransferredBytes = body.Length,
                    Status = "传输中",
                    Timestamp = DateTime.Now
                };
                NotifyCreated(task);

                try
                {
                    using (var client = new TcpClient())
                    {
                        var ar = client.BeginConnect(peer.Ip, peer.Port, null, null);
                        if (!ar.AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(3)))
                            throw new TimeoutException("连接超时");
                        client.EndConnect(ar);
                        ConfigureSocket(client);

                        NetworkStream ns = client.GetStream();
                        string senderName = _getDeviceName() ?? Environment.MachineName;
                        string hdr = string.Format(
                            "POST /api/text HTTP/1.1\r\n" +
                            "Host: {0}:{1}\r\n" +
                            "Content-Type: text/plain; charset=utf-8\r\n" +
                            "Content-Length: {2}\r\n" +
                            "X-Sender: {3}\r\n" +
                            "Connection: close\r\n\r\n",
                            peer.Ip, peer.Port, body.Length, Uri.EscapeDataString(senderName));

                        byte[] hdrBytes = Encoding.ASCII.GetBytes(hdr);
                        ns.Write(hdrBytes, 0, hdrBytes.Length);
                        ns.Write(body, 0, body.Length);
                        ns.Flush();

                        byte[] respBuf = new byte[512];
                        int rn = ns.Read(respBuf, 0, respBuf.Length);
                        string resp = rn > 0 ? Encoding.UTF8.GetString(respBuf, 0, rn) : "";
                        if (!resp.StartsWith("HTTP/1.1 200"))
                            throw new IOException("发送失败");

                        task.Status = "已完成";
                        NotifyUpdated(task);
                    }
                }
                catch (Exception ex)
                {
                    task.ErrorMessage = ex.Message;
                    task.Status = "失败";
                    NotifyUpdated(task);
                }
            });
        }

        // ===================== HELPERS =====================

        private static void EnumerateDirectorySafe(string dir, string baseParent, string rootFolderName, List<Tuple<string, string>> output)
        {
            try
            {
                foreach (string f in Directory.GetFiles(dir))
                {
                    string rel;
                    if (f.StartsWith(baseParent, StringComparison.OrdinalIgnoreCase))
                        rel = f.Substring(baseParent.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    else
                        rel = Path.Combine(rootFolderName, Path.GetFileName(f));
                    output.Add(Tuple.Create(f, rel));
                }
                foreach (string sub in Directory.GetDirectories(dir))
                {
                    EnumerateDirectorySafe(sub, baseParent, rootFolderName, output);
                }
            }
            catch { }
        }

        private string BuildSharedJson()
        {
            var sb = new StringBuilder();
            sb.Append("{\"files\":[");
            var files = _getSharedFiles() ?? new List<SharedFileEntry>();
            bool first = true;
            foreach (var f in files)
            {
                if (!File.Exists(f.FilePath)) continue;
                if (!first) sb.Append(",");
                first = false;
                sb.AppendFormat(
                    "{{\"id\":\"{0}\",\"name\":\"{1}\",\"size\":{2},\"sizeText\":\"{3}\"}}",
                    EscapeJson(f.Id),
                    EscapeJson(f.FileName),
                    f.SizeBytes,
                    EscapeJson(f.SizeText));
            }
            sb.Append("],\"texts\":[");
            var texts = _getRecentTexts() ?? new List<TransferTaskItem>();
            first = true;
            foreach (var t in texts.Take(10))
            {
                if (!first) sb.Append(",");
                first = false;
                sb.AppendFormat(
                    "{{\"time\":\"{0:HH:mm:ss}\",\"dir\":\"{1}\",\"text\":\"{2}\"}}",
                    t.Timestamp,
                    t.IsSend ? "发出" : "收到",
                    EscapeJson(t.TextContent ?? ""));
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static void SendSimpleResponse(NetworkStream stream, string status, string contentType, byte[] body)
        {
            string hdr = string.Format(
                "HTTP/1.1 {0}\r\n" +
                "Content-Type: {1}\r\n" +
                "Content-Length: {2}\r\n" +
                "Access-Control-Allow-Origin: *\r\n" +
                "Access-Control-Allow-Methods: GET, POST, PUT, OPTIONS\r\n" +
                "Access-Control-Allow-Headers: *\r\n" +
                "Connection: close\r\n\r\n",
                status, contentType, body.Length);
            byte[] hb = Encoding.ASCII.GetBytes(hdr);
            stream.Write(hb, 0, hb.Length);
            if (body.Length > 0) stream.Write(body, 0, body.Length);
            stream.Flush();
        }

        private static void StreamFileResponse(NetworkStream stream, string filePath, string downloadName)
        {
            var fi = new FileInfo(filePath);
            string encodedName = Uri.EscapeDataString(downloadName);
            string asciiFallback = new string(downloadName.Select(c => c < 128 && c != '"' ? c : '_').ToArray());

            string hdr = string.Format(
                "HTTP/1.1 200 OK\r\n" +
                "Content-Type: application/octet-stream\r\n" +
                "Content-Length: {0}\r\n" +
                "Content-Disposition: attachment; filename=\"{1}\"; filename*=UTF-8''{2}\r\n" +
                "Connection: close\r\n\r\n",
                fi.Length, asciiFallback, encodedName);

            byte[] hb = Encoding.ASCII.GetBytes(hdr);
            stream.Write(hb, 0, hb.Length);

            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.SequentialScan))
            {
                byte[] buf = new byte[BufferSize];
                int n;
                while ((n = fs.Read(buf, 0, buf.Length)) > 0)
                {
                    stream.Write(buf, 0, n);
                }
            }
            stream.Flush();
        }

        private static int FindHeaderEnd(byte[] buf, int len)
        {
            for (int i = 0; i <= len - 4; i++)
            {
                if (buf[i] == '\r' && buf[i + 1] == '\n' && buf[i + 2] == '\r' && buf[i + 3] == '\n')
                    return i + 4;
            }
            return -1;
        }

        private static Dictionary<string, string> ParseQuery(string query)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(query)) return dict;
            foreach (string part in query.Split('&'))
            {
                int eq = part.IndexOf('=');
                if (eq > 0)
                {
                    string k = Uri.UnescapeDataString(part.Substring(0, eq).Replace('+', ' '));
                    string v = Uri.UnescapeDataString(part.Substring(eq + 1).Replace('+', ' '));
                    dict[k] = v;
                }
            }
            return dict;
        }

        private static string GetMeta(Dictionary<string, string> headers, Dictionary<string, string> query, string hdrKey, string qKey, string fallback)
        {
            string val;
            if (headers.TryGetValue(hdrKey, out val) && !string.IsNullOrEmpty(val))
            {
                try { return Uri.UnescapeDataString(val); }
                catch { return val; }
            }
            if (query.TryGetValue(qKey, out val) && !string.IsNullOrEmpty(val))
                return val;
            return fallback;
        }

        private static string SanitizeRelativePath(string rel)
        {
            if (string.IsNullOrWhiteSpace(rel)) return "";
            string normalized = rel.Replace('/', '\\');
            string[] segments = normalized.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
            var clean = new List<string>();
            char[] invalid = Path.GetInvalidFileNameChars();
            foreach (string seg in segments)
            {
                string s = seg.Trim();
                if (s == "." || s == "..") continue;
                var sb = new StringBuilder(s.Length);
                foreach (char c in s)
                    sb.Append(invalid.Contains(c) ? '_' : c);
                string sanitized = sb.ToString().TrimEnd('.');
                if (!string.IsNullOrEmpty(sanitized))
                    clean.Add(sanitized);
            }
            return string.Join(Path.DirectorySeparatorChar.ToString(), clean);
        }

        private static string GetUniqueFilePath(string desiredPath, string ownTempPath = null)
        {
            bool tempConflict = File.Exists(desiredPath + ".qdpart") &&
                                !string.Equals(desiredPath + ".qdpart", ownTempPath, StringComparison.OrdinalIgnoreCase);
            if (!File.Exists(desiredPath) && !tempConflict)
                return desiredPath;

            string dir = Path.GetDirectoryName(desiredPath) ?? "";
            string stem = Path.GetFileNameWithoutExtension(desiredPath);
            string ext = Path.GetExtension(desiredPath);
            for (int i = 1; i < 10000; i++)
            {
                string candidate = Path.Combine(dir, string.Format("{0} ({1}){2}", stem, i, ext));
                bool candTempConflict = File.Exists(candidate + ".qdpart") &&
                                        !string.Equals(candidate + ".qdpart", ownTempPath, StringComparison.OrdinalIgnoreCase);
                if (!File.Exists(candidate) && !candTempConflict)
                    return candidate;
            }
            return Path.Combine(dir, stem + "_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ext);
        }

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\")
                    .Replace("\"", "\\\"")
                    .Replace("\r", "\\r")
                    .Replace("\n", "\\n")
                    .Replace("\t", "\\t");
        }

        private static string ExtractJsonString(string json, string key)
        {
            string pattern = "\"" + key + "\":\"";
            int idx = json.IndexOf(pattern, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return null;
            int start = idx + pattern.Length;
            var sb = new StringBuilder();
            for (int i = start; i < json.Length; i++)
            {
                char c = json[i];
                if (c == '\\' && i + 1 < json.Length)
                {
                    char next = json[++i];
                    if (next == 'n') sb.Append('\n');
                    else if (next == 'r') sb.Append('\r');
                    else if (next == 't') sb.Append('\t');
                    else sb.Append(next);
                }
                else if (c == '"')
                {
                    break;
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        private void NotifyCreated(TransferTaskItem item)
        {
            var h = TaskCreated;
            if (h != null) h(item);
        }

        private void NotifyUpdated(TransferTaskItem item)
        {
            var h = TaskUpdated;
            if (h != null) h(item);
        }

        public void Dispose()
        {
            _running = false;
            try { if (_listener != null) _listener.Stop(); } catch { }
        }
    }
}
