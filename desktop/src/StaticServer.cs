using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace AiUiTuner
{
    internal enum ProjectMode
    {
        Unknown,
        StaticDir,
        HtmlFile,
        DevServer
    }

    internal sealed class DetectedProject
    {
        public ProjectMode Mode;
        public string RootDir;
        public string EntryPath;
        public string DevScript;
        public bool HasNodeModules;
    }

    internal static class ProjectDetector
    {
        public static DetectedProject Detect(string inputPath)
        {
            DetectedProject res = new DetectedProject();
            res.Mode = ProjectMode.Unknown;
            res.EntryPath = "/";

            if (string.IsNullOrEmpty(inputPath)) return res;
            string full = Path.GetFullPath(inputPath);

            if (File.Exists(full))
            {
                string ext = Path.GetExtension(full).ToLowerInvariant();
                if (ext == ".html" || ext == ".htm")
                {
                    res.Mode = ProjectMode.HtmlFile;
                    res.RootDir = Path.GetDirectoryName(full);
                    res.EntryPath = "/" + Uri.EscapeDataString(Path.GetFileName(full));
                }
                return res;
            }

            if (!Directory.Exists(full)) return res;

            string pkgPath = Path.Combine(full, "package.json");
            string devScript = ReadDevScript(pkgPath);
            bool hasModules = Directory.Exists(Path.Combine(full, "node_modules"));

            if (!string.IsNullOrEmpty(devScript) && hasModules)
            {
                res.Mode = ProjectMode.DevServer;
                res.RootDir = full;
                res.DevScript = devScript;
                res.HasNodeModules = true;
                return res;
            }

            if (File.Exists(Path.Combine(full, "index.html")))
            {
                res.Mode = ProjectMode.StaticDir;
                res.RootDir = full;
                res.EntryPath = "/";
                return res;
            }

            string[] subCandidates = new string[] { "ui", "dist", "build", "demo", "public" };
            for (int i = 0; i < subCandidates.Length; i++)
            {
                string subDir = Path.Combine(full, subCandidates[i]);
                if (File.Exists(Path.Combine(subDir, "index.html")))
                {
                    res.Mode = ProjectMode.StaticDir;
                    res.RootDir = subDir;
                    res.EntryPath = "/";
                    return res;
                }
            }

            if (!string.IsNullOrEmpty(devScript))
            {
                res.Mode = ProjectMode.DevServer;
                res.RootDir = full;
                res.DevScript = devScript;
                res.HasNodeModules = false;
                return res;
            }

            string[] htmlFiles = Directory.GetFiles(full, "*.html", SearchOption.TopDirectoryOnly);
            if (htmlFiles.Length > 0)
            {
                Array.Sort(htmlFiles, StringComparer.OrdinalIgnoreCase);
                res.Mode = ProjectMode.HtmlFile;
                res.RootDir = full;
                res.EntryPath = "/" + Uri.EscapeDataString(Path.GetFileName(htmlFiles[0]));
                return res;
            }

            return res;
        }

        private static string ReadDevScript(string pkgPath)
        {
            if (!File.Exists(pkgPath)) return null;
            try
            {
                string json = File.ReadAllText(pkgPath, Encoding.UTF8);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> obj = ser.Deserialize<Dictionary<string, object>>(json);
                if (obj == null || !obj.ContainsKey("scripts")) return null;
                Dictionary<string, object> scripts = obj["scripts"] as Dictionary<string, object>;
                if (scripts == null) return null;
                if (scripts.ContainsKey("dev") && scripts["dev"] != null) return "dev";
                if (scripts.ContainsKey("start") && scripts["start"] != null) return "start";
            }
            catch
            {
            }
            return null;
        }
    }

    internal sealed class StaticServer : IDisposable
    {
        private static readonly Dictionary<string, string> MimeTypes = CreateMimeMap();

        private string _rootDir;
        private readonly TcpListener _listener;
        private readonly Thread _acceptThread;
        private volatile bool _running;
        public int Port { get; private set; }

        public StaticServer(string rootDir)
        {
            _rootDir = Path.GetFullPath(rootDir);
            if (!_rootDir.EndsWith(Path.DirectorySeparatorChar.ToString()))
            {
                _rootDir += Path.DirectorySeparatorChar;
            }

            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _running = true;

            _acceptThread = new Thread(AcceptLoop);
            _acceptThread.IsBackground = true;
            _acceptThread.Start();
        }

        public string BaseUrl
        {
            get { return "http://127.0.0.1:" + Port; }
        }

        public void SetRoot(string rootDir)
        {
            string full = Path.GetFullPath(rootDir);
            if (!full.EndsWith(Path.DirectorySeparatorChar.ToString()))
            {
                full += Path.DirectorySeparatorChar;
            }
            _rootDir = full;
        }

        private static Dictionary<string, string> CreateMimeMap()
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            map.Add(".html", "text/html; charset=utf-8");
            map.Add(".htm", "text/html; charset=utf-8");
            map.Add(".css", "text/css; charset=utf-8");
            map.Add(".js", "application/javascript; charset=utf-8");
            map.Add(".mjs", "application/javascript; charset=utf-8");
            map.Add(".json", "application/json; charset=utf-8");
            map.Add(".svg", "image/svg+xml");
            map.Add(".png", "image/png");
            map.Add(".jpg", "image/jpeg");
            map.Add(".jpeg", "image/jpeg");
            map.Add(".gif", "image/gif");
            map.Add(".webp", "image/webp");
            map.Add(".ico", "image/x-icon");
            map.Add(".woff", "font/woff");
            map.Add(".woff2", "font/woff2");
            map.Add(".ttf", "font/ttf");
            map.Add(".mp4", "video/mp4");
            map.Add(".webm", "video/webm");
            map.Add(".wasm", "application/wasm");
            map.Add(".txt", "text/plain; charset=utf-8");
            map.Add(".md", "text/markdown; charset=utf-8");
            return map;
        }

        private void AcceptLoop()
        {
            while (_running)
            {
                try
                {
                    TcpClient client = _listener.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(delegate { HandleClient(client); });
                }
                catch
                {
                    if (!_running) break;
                }
            }
        }

        private void HandleClient(TcpClient client)
        {
            using (client)
            {
                try
                {
                    client.ReceiveTimeout = 5000;
                    client.SendTimeout = 10000;
                    NetworkStream stream = client.GetStream();
                    StreamReader reader = new StreamReader(stream, Encoding.ASCII, false, 4096, true);

                    string requestLine = reader.ReadLine();
                    if (string.IsNullOrEmpty(requestLine)) return;

                    while (true)
                    {
                        string header = reader.ReadLine();
                        if (string.IsNullOrEmpty(header)) break;
                    }

                    string[] parts = requestLine.Split(' ');
                    if (parts.Length < 2)
                    {
                        WriteError(stream, 400, "Bad Request");
                        return;
                    }

                    string method = parts[0].ToUpperInvariant();
                    if (method != "GET" && method != "HEAD")
                    {
                        WriteError(stream, 405, "Method Not Allowed");
                        return;
                    }

                    string rawUrl = parts[1];
                    int qIdx = rawUrl.IndexOf('?');
                    if (qIdx >= 0) rawUrl = rawUrl.Substring(0, qIdx);

                    string decoded = Uri.UnescapeDataString(rawUrl);
                    if (decoded == "/" || string.IsNullOrEmpty(decoded)) decoded = "/index.html";
                    string rel = decoded.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);

                    string rootSnapshot = _rootDir;
                    string candidate = Path.GetFullPath(Path.Combine(rootSnapshot, rel));
                    if (!candidate.StartsWith(rootSnapshot, StringComparison.OrdinalIgnoreCase))
                    {
                        WriteError(stream, 403, "Forbidden");
                        return;
                    }

                    if (Directory.Exists(candidate))
                    {
                        candidate = Path.Combine(candidate, "index.html");
                    }

                    if (!File.Exists(candidate))
                    {
                        WriteError(stream, 404, "Not Found");
                        return;
                    }

                    string ext = Path.GetExtension(candidate);
                    string contentType = MimeTypes.ContainsKey(ext) ? MimeTypes[ext] : "application/octet-stream";
                    byte[] body = File.ReadAllBytes(candidate);

                    string headers = "HTTP/1.1 200 OK\r\n" +
                        "Content-Type: " + contentType + "\r\n" +
                        "Content-Length: " + body.Length + "\r\n" +
                        "Cache-Control: no-store\r\n" +
                        "Connection: close\r\n\r\n";
                    byte[] headerBytes = Encoding.ASCII.GetBytes(headers);
                    stream.Write(headerBytes, 0, headerBytes.Length);
                    if (method == "GET")
                    {
                        stream.Write(body, 0, body.Length);
                    }
                    stream.Flush();
                }
                catch
                {
                }
            }
        }

        private static void WriteError(NetworkStream stream, int code, string status)
        {
            byte[] body = Encoding.UTF8.GetBytes(code + " " + status);
            string headers = "HTTP/1.1 " + code + " " + status + "\r\n" +
                "Content-Type: text/plain; charset=utf-8\r\n" +
                "Content-Length: " + body.Length + "\r\n" +
                "Connection: close\r\n\r\n";
            byte[] hBytes = Encoding.ASCII.GetBytes(headers);
            stream.Write(hBytes, 0, hBytes.Length);
            stream.Write(body, 0, body.Length);
            stream.Flush();
        }

        public void Dispose()
        {
            _running = false;
            try { _listener.Stop(); } catch { }
        }
    }
}
