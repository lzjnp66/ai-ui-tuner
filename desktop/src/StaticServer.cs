using System;
using System.Collections.Generic;
using System.Globalization;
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
        ImageFile,
        DevServer,
        PythonApp
    }

    internal sealed class DetectedProject
    {
        public ProjectMode Mode;
        public string RootDir;
        public string EntryPath;
        public string DevScript;
        public string StartCommand;
        public string FrameworkHint;
        public bool HasNodeModules;
    }

    internal static class ProjectDetector
    {
        private static readonly string[] ScriptPriorities = new string[] { "dev", "start", "serve", "preview", "web" };
        private static readonly string[] StaticSubDirs = new string[] { "ui", "dist", "build", "out", "public", "www", "web", "demo", "static" };
        private static readonly string[] PythonEntries = new string[] { "streamlit_app.py", "webui.py", "app.py", "ui.py", "main.py", "server.py" };

        public static DetectedProject Detect(string inputPath)
        {
            DetectedProject res = new DetectedProject();
            res.Mode = ProjectMode.Unknown;
            res.EntryPath = "/";
            res.StartCommand = "";
            res.FrameworkHint = "";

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
                    res.FrameworkHint = "html";
                }
                else if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".webp")
                {
                    res.Mode = ProjectMode.ImageFile;
                    res.RootDir = Path.GetDirectoryName(full);
                    res.EntryPath = full;
                    res.FrameworkHint = "image";
                }
                else if (ext == ".py")
                {
                    return BuildPythonProject(Path.GetDirectoryName(full), full);
                }
                return res;
            }

            if (!Directory.Exists(full)) return res;

            string pkgPath = Path.Combine(full, "package.json");
            string devScript = ReadDevScript(pkgPath);
            string pm = DetectPackageManager(full);
            bool hasModules = HasNodeModules(full, pm);

            if (!string.IsNullOrEmpty(devScript) && hasModules)
            {
                res.Mode = ProjectMode.DevServer;
                res.RootDir = full;
                res.DevScript = devScript;
                res.HasNodeModules = true;
                res.StartCommand = pm + " run " + devScript;
                res.FrameworkHint = pm + ":" + devScript;
                return res;
            }

            if (File.Exists(Path.Combine(full, "index.html")))
            {
                res.Mode = ProjectMode.StaticDir;
                res.RootDir = full;
                res.EntryPath = "/";
                res.FrameworkHint = "static";
                return res;
            }

            for (int i = 0; i < StaticSubDirs.Length; i++)
            {
                string subDir = Path.Combine(full, StaticSubDirs[i]);
                if (File.Exists(Path.Combine(subDir, "index.html")))
                {
                    res.Mode = ProjectMode.StaticDir;
                    res.RootDir = subDir;
                    res.EntryPath = "/";
                    res.FrameworkHint = "static:" + StaticSubDirs[i];
                    return res;
                }
            }

            if (!string.IsNullOrEmpty(devScript))
            {
                res.Mode = ProjectMode.DevServer;
                res.RootDir = full;
                res.DevScript = devScript;
                res.HasNodeModules = false;
                res.StartCommand = pm + " run " + devScript;
                res.FrameworkHint = pm + ":" + devScript;
                return res;
            }

            for (int p = 0; p < PythonEntries.Length; p++)
            {
                string candidate = Path.Combine(full, PythonEntries[p]);
                if (File.Exists(candidate))
                {
                    DetectedProject pyProj = BuildPythonProject(full, candidate);
                    if (pyProj.Mode == ProjectMode.PythonApp) return pyProj;
                }
            }

            string[] htmlFiles = Directory.GetFiles(full, "*.html", SearchOption.TopDirectoryOnly);
            if (htmlFiles.Length > 0)
            {
                Array.Sort(htmlFiles, StringComparer.OrdinalIgnoreCase);
                res.Mode = ProjectMode.HtmlFile;
                res.RootDir = full;
                res.EntryPath = "/" + Uri.EscapeDataString(Path.GetFileName(htmlFiles[0]));
                res.FrameworkHint = "html";
                return res;
            }

            return res;
        }

        private static string DetectPackageManager(string dir)
        {
            string cur = dir;
            for (int level = 0; level < 2 && !string.IsNullOrEmpty(cur); level++)
            {
                if (File.Exists(Path.Combine(cur, "pnpm-lock.yaml"))) return "pnpm";
                if (File.Exists(Path.Combine(cur, "yarn.lock"))) return "yarn";
                if (File.Exists(Path.Combine(cur, "bun.lockb")) || File.Exists(Path.Combine(cur, "bun.lock"))) return "bun";
                DirectoryInfo parent = Directory.GetParent(cur);
                cur = parent != null ? parent.FullName : null;
            }
            return "npm";
        }

        private static bool HasNodeModules(string dir, string pm)
        {
            if (Directory.Exists(Path.Combine(dir, "node_modules"))) return true;
            DirectoryInfo parent = Directory.GetParent(dir);
            if (parent != null && Directory.Exists(Path.Combine(parent.FullName, "node_modules"))) return true;
            if (pm == "bun" && (File.Exists(Path.Combine(dir, "bun.lockb")) || File.Exists(Path.Combine(dir, "bun.lock")))) return true;
            return false;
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
                for (int i = 0; i < ScriptPriorities.Length; i++)
                {
                    string key = ScriptPriorities[i];
                    if (scripts.ContainsKey(key) && scripts[key] != null) return key;
                }
            }
            catch
            {
            }
            return null;
        }

        private static DetectedProject BuildPythonProject(string dir, string entryFile)
        {
            DetectedProject res = new DetectedProject();
            res.Mode = ProjectMode.Unknown;
            res.RootDir = dir;
            res.EntryPath = "/";

            string source = ReadHeadUtf8(entryFile, 8192);
            string reqs = ReadHeadUtf8(Path.Combine(dir, "requirements.txt"), 4096);
            string lower = (source + "\n" + reqs).ToLowerInvariant();
            string py = ResolvePythonExe(dir);
            string fileName = Path.GetFileName(entryFile);
            string stem = Path.GetFileNameWithoutExtension(entryFile);

            bool hasStreamlit = lower.Contains("streamlit");
            bool hasGradio = lower.Contains("gradio");
            bool hasNiceGui = lower.Contains("nicegui");
            bool hasFlask = lower.Contains("flask");
            bool hasDash = lower.Contains("dash");
            bool hasFastApi = lower.Contains("fastapi");
            bool hasUvicorn = lower.Contains("uvicorn");
            bool hasMainGuard = source.Contains("if __name__");

            if (!hasStreamlit && !hasGradio && !hasNiceGui && !hasFlask && !hasDash && !hasFastApi && !hasUvicorn)
            {
                return res;
            }

            res.Mode = ProjectMode.PythonApp;
            res.EntryPath = "/" + fileName;

            if (hasStreamlit)
            {
                res.FrameworkHint = "streamlit";
                res.StartCommand = QuoteIfNeeded(py) + " -m streamlit run " + QuoteIfNeeded(fileName) + " --server.headless true";
            }
            else if (hasFastApi && !hasMainGuard && !source.Contains("uvicorn.run"))
            {
                res.FrameworkHint = "fastapi";
                res.StartCommand = QuoteIfNeeded(py) + " -m uvicorn " + stem + ":app --host 127.0.0.1 --port 8000";
            }
            else
            {
                if (hasGradio) res.FrameworkHint = "gradio";
                else if (hasNiceGui) res.FrameworkHint = "nicegui";
                else if (hasFlask) res.FrameworkHint = "flask";
                else if (hasDash) res.FrameworkHint = "dash";
                else if (hasFastApi) res.FrameworkHint = "fastapi";
                else res.FrameworkHint = "python-web";
                res.StartCommand = QuoteIfNeeded(py) + " " + QuoteIfNeeded(fileName);
            }

            return res;
        }

        private static string ResolvePythonExe(string dir)
        {
            string c1 = Path.Combine(dir, ".venv", "Scripts", "python.exe");
            if (File.Exists(c1)) return c1;
            string c2 = Path.Combine(dir, "venv", "Scripts", "python.exe");
            if (File.Exists(c2)) return c2;
            return "python";
        }

        private static string QuoteIfNeeded(string arg)
        {
            if (string.IsNullOrEmpty(arg)) return "\"\"";
            if (arg.IndexOf(' ') >= 0 && !arg.StartsWith("\""))
            {
                return "\"" + arg + "\"";
            }
            return arg;
        }

        private static string ReadHeadUtf8(string path, int maxBytes)
        {
            if (!File.Exists(path)) return "";
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    int len = (int)Math.Min(maxBytes, fs.Length);
                    byte[] buf = new byte[len];
                    int read = fs.Read(buf, 0, len);
                    return Encoding.UTF8.GetString(buf, 0, read);
                }
            }
            catch
            {
                return "";
            }
        }
    }

    internal sealed class StaticServer : IDisposable
    {
        private static readonly Dictionary<string, string> MimeTypes = CreateMimeMap();

        private string _rootDir;
        private byte[] _nativePayloadJson;
        private readonly TcpListener _listener;
        private readonly Thread _acceptThread;
        private volatile bool _running;

        public int Port { get; private set; }
        public bool EnableSpaFallback { get; set; }
        public string ApiProxyPrefix { get; set; }
        public string ApiProxyTarget { get; set; }
        public string LiveBridgeTarget { get; set; }
        public Action<int, int, int, int, bool> OnLiveHighlight { get; set; }
        public Func<string> OnHomeState { get; set; }
        public Func<string, string> OnHomeAction { get; set; }
        public Func<byte[]> OnLiveSnapshot { get; set; }

        public StaticServer(string rootDir)
        {
            EnableSpaFallback = true;
            ApiProxyPrefix = "/api";
            ApiProxyTarget = "";

            if (!string.IsNullOrEmpty(rootDir) && Directory.Exists(rootDir))
            {
                SetRoot(rootDir);
            }
            else
            {
                SetRoot(AppDomain.CurrentDomain.BaseDirectory);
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

        public string HomeUrl
        {
            get { return BaseUrl + "/__ai_ui_tuner_home/index.html"; }
        }

        public string NativeTunerUrl
        {
            get { return BaseUrl + "/__ai_ui_tuner_native/index.html"; }
        }

        public string LiveTunerUrl
        {
            get { return BaseUrl + "/__ai_ui_tuner_live/index.html"; }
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

        public void SetNativeCapturePayload(byte[] jsonUtf8)
        {
            _nativePayloadJson = jsonUtf8 ?? Encoding.UTF8.GetBytes("{}");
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

        private static int FindHeaderEnd(byte[] buf, int len)
        {
            for (int i = 0; i <= len - 4; i++)
            {
                if (buf[i] == 13 && buf[i + 1] == 10 && buf[i + 2] == 13 && buf[i + 3] == 10)
                {
                    return i;
                }
            }
            return -1;
        }

        private void HandleClient(TcpClient client)
        {
            using (client)
            {
                try
                {
                    client.ReceiveTimeout = 8000;
                    client.SendTimeout = 15000;
                    NetworkStream stream = client.GetStream();

                    // Read raw bytes until \r\n\r\n so StreamReader never swallows POST request bodies
                    MemoryStream headerBuf = new MemoryStream();
                    byte[] temp = new byte[4096];
                    int headerEnd = -1;
                    while (headerEnd < 0 && headerBuf.Length < 65536)
                    {
                        int n = stream.Read(temp, 0, temp.Length);
                        if (n <= 0) return;
                        headerBuf.Write(temp, 0, n);
                        byte[] arr = headerBuf.GetBuffer();
                        headerEnd = FindHeaderEnd(arr, (int)headerBuf.Length);
                    }
                    if (headerEnd < 0)
                    {
                        WriteError(stream, 400, "Bad Request");
                        return;
                    }

                    byte[] allBytes = headerBuf.ToArray();
                    string headerText = Encoding.ASCII.GetString(allBytes, 0, headerEnd);
                    int bodyStart = headerEnd + 4;
                    int initialBodyLen = allBytes.Length - bodyStart;

                    string[] lines = headerText.Split(new string[] { "\r\n" }, StringSplitOptions.None);
                    if (lines.Length == 0 || string.IsNullOrEmpty(lines[0])) return;

                    string[] parts = lines[0].Split(' ');
                    if (parts.Length < 2)
                    {
                        WriteError(stream, 400, "Bad Request");
                        return;
                    }

                    string method = parts[0].ToUpperInvariant();
                    string rawUrlWithQuery = parts[1];
                    int qIdx = rawUrlWithQuery.IndexOf('?');
                    string rawPath = qIdx >= 0 ? rawUrlWithQuery.Substring(0, qIdx) : rawUrlWithQuery;

                    Dictionary<string, string> reqHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    int contentLength = 0;
                    for (int i = 1; i < lines.Length; i++)
                    {
                        int colon = lines[i].IndexOf(':');
                        if (colon > 0)
                        {
                            string k = lines[i].Substring(0, colon).Trim();
                            string v = lines[i].Substring(colon + 1).Trim();
                            reqHeaders[k] = v;
                            if (k.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                            {
                                int parsed;
                                if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) && parsed > 0)
                                {
                                    contentLength = parsed;
                                }
                            }
                        }
                    }

                    byte[] reqBody = new byte[0];
                    if (contentLength > 0 && contentLength <= 32 * 1024 * 1024)
                    {
                        reqBody = new byte[contentLength];
                        int copied = Math.Min(initialBodyLen, contentLength);
                        if (copied > 0)
                        {
                            Buffer.BlockCopy(allBytes, bodyStart, reqBody, 0, copied);
                        }
                        int offset = copied;
                        while (offset < contentLength)
                        {
                            int n = stream.Read(reqBody, offset, contentLength - offset);
                            if (n <= 0) break;
                            offset += n;
                        }
                    }

                    // 0) Virtual routes for Zero-Jargon Home Guide
                    if (rawPath.Equals("/__ai_ui_tuner_home/index.html", StringComparison.OrdinalIgnoreCase) ||
                        rawPath.Equals("/__ai_ui_tuner_home/", StringComparison.OrdinalIgnoreCase) ||
                        rawPath.Equals("/__ai_ui_tuner_home", StringComparison.OrdinalIgnoreCase))
                    {
                        if (method != "GET" && method != "HEAD")
                        {
                            WriteError(stream, 405, "Method Not Allowed");
                            return;
                        }
                        string homeHtmlPath = ResolveAssetHtmlPath("home.html");
                        if (string.IsNullOrEmpty(homeHtmlPath) || !File.Exists(homeHtmlPath))
                        {
                            WriteError(stream, 404, "home.html Not Found");
                            return;
                        }
                        byte[] homeBytes = File.ReadAllBytes(homeHtmlPath);
                        WriteBytes(stream, 200, "OK", "text/html; charset=utf-8", homeBytes, method == "GET");
                        return;
                    }
                    if (rawPath.Equals("/__ai_ui_tuner_home/state.json", StringComparison.OrdinalIgnoreCase))
                    {
                        if (method != "GET" && method != "HEAD")
                        {
                            WriteError(stream, 405, "Method Not Allowed");
                            return;
                        }
                        string stateJson = null;
                        Func<string> stateCb = OnHomeState;
                        if (stateCb != null)
                        {
                            try { stateJson = stateCb(); } catch { stateJson = null; }
                        }
                        if (string.IsNullOrEmpty(stateJson))
                        {
                            stateJson = "{\"recent\":[],\"proMode\":false,\"clipboardHasImage\":false,\"mountedCount\":0,\"version\":\"1.4.0\"}";
                        }
                        WriteBytes(stream, 200, "OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(stateJson), method == "GET");
                        return;
                    }
                    if (rawPath.Equals("/__ai_ui_tuner_home/action", StringComparison.OrdinalIgnoreCase))
                    {
                        if (method != "POST")
                        {
                            WriteError(stream, 405, "Method Not Allowed");
                            return;
                        }
                        string bodyText = Encoding.UTF8.GetString(reqBody ?? new byte[0]);
                        string actionResp = "{\"ok\":true}";
                        Func<string, string> actCb = OnHomeAction;
                        if (actCb != null)
                        {
                            try
                            {
                                string r = actCb(bodyText);
                                if (!string.IsNullOrEmpty(r)) actionResp = r;
                            }
                            catch (Exception ex)
                            {
                                JavaScriptSerializer serErr = new JavaScriptSerializer();
                                actionResp = "{\"ok\":false,\"error\":" + serErr.Serialize(ex.Message) + "}";
                            }
                        }
                        WriteBytes(stream, 200, "OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(actionResp), true);
                        return;
                    }

                    // 1) Virtual routes for Native Window Visual Tuner
                    if (rawPath.Equals("/__ai_ui_tuner_native/capture.json", StringComparison.OrdinalIgnoreCase))
                    {
                        if (method != "GET" && method != "HEAD")
                        {
                            WriteError(stream, 405, "Method Not Allowed");
                            return;
                        }
                        byte[] payload = _nativePayloadJson ?? Encoding.UTF8.GetBytes("{}");
                        WriteBytes(stream, 200, "OK", "application/json; charset=utf-8", payload, method == "GET");
                        return;
                    }
                    if (rawPath.Equals("/__ai_ui_tuner_native/index.html", StringComparison.OrdinalIgnoreCase) ||
                        rawPath.Equals("/__ai_ui_tuner_native/", StringComparison.OrdinalIgnoreCase) ||
                        rawPath.Equals("/__ai_ui_tuner_native", StringComparison.OrdinalIgnoreCase))
                    {
                        if (method != "GET" && method != "HEAD")
                        {
                            WriteError(stream, 405, "Method Not Allowed");
                            return;
                        }
                        string nativeHtmlPath = ResolveAssetHtmlPath("native-tuner.html");
                        if (string.IsNullOrEmpty(nativeHtmlPath) || !File.Exists(nativeHtmlPath))
                        {
                            WriteError(stream, 404, "native-tuner.html Not Found");
                            return;
                        }
                        byte[] htmlBytes = File.ReadAllBytes(nativeHtmlPath);
                        WriteBytes(stream, 200, "OK", "text/html; charset=utf-8", htmlBytes, method == "GET");
                        return;
                    }

                    // 1b) Virtual routes for Live Native Bridge Tuner (Layer 4)
                    if (rawPath.Equals("/__ai_ui_tuner_live/index.html", StringComparison.OrdinalIgnoreCase) ||
                        rawPath.Equals("/__ai_ui_tuner_live/", StringComparison.OrdinalIgnoreCase) ||
                        rawPath.Equals("/__ai_ui_tuner_live", StringComparison.OrdinalIgnoreCase))
                    {
                        if (method != "GET" && method != "HEAD")
                        {
                            WriteError(stream, 405, "Method Not Allowed");
                            return;
                        }
                        string liveHtmlPath = ResolveAssetHtmlPath("live-tuner.html");
                        if (string.IsNullOrEmpty(liveHtmlPath) || !File.Exists(liveHtmlPath))
                        {
                            WriteError(stream, 404, "live-tuner.html Not Found");
                            return;
                        }
                        byte[] htmlBytes = File.ReadAllBytes(liveHtmlPath);
                        WriteBytes(stream, 200, "OK", "text/html; charset=utf-8", htmlBytes, method == "GET");
                        return;
                    }
                    if (rawPath.Equals("/__ai_ui_tuner_live/snapshot.png", StringComparison.OrdinalIgnoreCase))
                    {
                        if (method != "GET" && method != "HEAD")
                        {
                            WriteError(stream, 405, "Method Not Allowed");
                            return;
                        }
                        byte[] snapBytes = null;
                        Func<byte[]> snapCb = OnLiveSnapshot;
                        if (snapCb != null)
                        {
                            try { snapBytes = snapCb(); } catch { snapBytes = null; }
                        }
                        if (snapBytes == null || snapBytes.Length == 0)
                        {
                            WriteError(stream, 404, "Snapshot Not Available");
                            return;
                        }
                        WriteBytes(stream, 200, "OK", "image/png", snapBytes, method == "GET");
                        return;
                    }
                    if (rawPath.Equals("/__ai_ui_tuner_live/highlight-overlay", StringComparison.OrdinalIgnoreCase))
                    {
                        if (method != "POST")
                        {
                            WriteError(stream, 405, "Method Not Allowed");
                            return;
                        }
                        HandleLiveHighlightOverlay(reqBody);
                        WriteBytes(stream, 200, "OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes("{\"ok\":true}"), true);
                        return;
                    }
                    if (rawPath.StartsWith("/__ai_ui_tuner_live/bridge/", StringComparison.OrdinalIgnoreCase))
                    {
                        string liveTarget = LiveBridgeTarget;
                        if (string.IsNullOrEmpty(liveTarget))
                        {
                            WriteBytes(stream, 503, "Service Unavailable", "application/json; charset=utf-8",
                                Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"Live bridge not connected\"}"), method != "HEAD");
                            return;
                        }
                        string rest = rawUrlWithQuery.Substring("/__ai_ui_tuner_live/bridge/".Length);
                        ForwardProxyRequest(stream, liveTarget, method, "/__tuner/" + rest, reqHeaders, reqBody);
                        return;
                    }

                    // 2) Optional /api reverse proxy
                    string proxyTarget = ApiProxyTarget;
                    string proxyPrefix = string.IsNullOrEmpty(ApiProxyPrefix) ? "/api" : ApiProxyPrefix.Trim();
                    if (!proxyPrefix.StartsWith("/")) proxyPrefix = "/" + proxyPrefix;
                    if (proxyPrefix.Length > 1 && proxyPrefix.EndsWith("/")) proxyPrefix = proxyPrefix.TrimEnd('/');

                    if (!string.IsNullOrEmpty(proxyTarget) &&
                        (rawPath.Equals(proxyPrefix, StringComparison.OrdinalIgnoreCase) ||
                         rawPath.StartsWith(proxyPrefix + "/", StringComparison.OrdinalIgnoreCase)))
                    {
                        ForwardProxyRequest(stream, proxyTarget, method, rawUrlWithQuery, reqHeaders, reqBody);
                        return;
                    }

                    // 3) Static file serving + SPA fallback
                    if (method != "GET" && method != "HEAD")
                    {
                        WriteError(stream, 405, "Method Not Allowed");
                        return;
                    }

                    string decoded = Uri.UnescapeDataString(rawPath);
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
                        string extMissing = Path.GetExtension(rel);
                        string rootIndex = Path.Combine(rootSnapshot, "index.html");
                        if (EnableSpaFallback && string.IsNullOrEmpty(extMissing) && File.Exists(rootIndex))
                        {
                            candidate = rootIndex;
                        }
                        else
                        {
                            WriteError(stream, 404, "Not Found");
                            return;
                        }
                    }

                    string ext = Path.GetExtension(candidate);
                    string contentType = MimeTypes.ContainsKey(ext) ? MimeTypes[ext] : "application/octet-stream";
                    byte[] body = File.ReadAllBytes(candidate);
                    WriteBytes(stream, 200, "OK", contentType, body, method == "GET");
                }
                catch
                {
                }
            }
        }

        private void HandleLiveHighlightOverlay(byte[] reqBody)
        {
            Action<int, int, int, int, bool> cb = OnLiveHighlight;
            if (cb == null) return;
            try
            {
                string json = Encoding.UTF8.GetString(reqBody ?? new byte[0]);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> obj = ser.Deserialize<Dictionary<string, object>>(json);
                if (obj == null) return;
                bool show = obj.ContainsKey("show") && Convert.ToBoolean(obj["show"]);
                int x = obj.ContainsKey("x") ? Convert.ToInt32(obj["x"]) : 0;
                int y = obj.ContainsKey("y") ? Convert.ToInt32(obj["y"]) : 0;
                int w = obj.ContainsKey("w") ? Convert.ToInt32(obj["w"]) : 0;
                int h = obj.ContainsKey("h") ? Convert.ToInt32(obj["h"]) : 0;
                cb(x, y, w, h, show);
            }
            catch
            {
            }
        }

        private static string ResolveAssetHtmlPath(string fileName)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidates = new string[]
            {
                Path.Combine(baseDir, fileName),
                Path.Combine(baseDir, "assets", fileName),
                Path.GetFullPath(Path.Combine(baseDir, "..", "assets", fileName)),
                Path.GetFullPath(Path.Combine(baseDir, "..", "..", "desktop", "assets", fileName))
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i])) return candidates[i];
            }
            return null;
        }

        private static void ForwardProxyRequest(
            NetworkStream stream,
            string targetBase,
            string method,
            string rawUrlWithQuery,
            Dictionary<string, string> reqHeaders,
            byte[] reqBody)
        {
            string targetUrl = targetBase.TrimEnd('/') + rawUrlWithQuery;
            HttpWebResponse resp = null;
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(targetUrl);
                req.Method = method;
                req.Proxy = null;
                req.KeepAlive = false;
                req.ServicePoint.Expect100Continue = false;
                req.Timeout = 15000;
                req.ReadWriteTimeout = 15000;
                req.AllowAutoRedirect = false;

                foreach (KeyValuePair<string, string> kv in reqHeaders)
                {
                    string k = kv.Key;
                    if (k.Equals("Host", StringComparison.OrdinalIgnoreCase) ||
                        k.Equals("Connection", StringComparison.OrdinalIgnoreCase) ||
                        k.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) ||
                        k.Equals("Accept-Encoding", StringComparison.OrdinalIgnoreCase) ||
                        k.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (k.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
                    {
                        req.ContentType = kv.Value;
                    }
                    else if (k.Equals("Accept", StringComparison.OrdinalIgnoreCase))
                    {
                        req.Accept = kv.Value;
                    }
                    else if (k.Equals("User-Agent", StringComparison.OrdinalIgnoreCase))
                    {
                        req.UserAgent = kv.Value;
                    }
                    else if (k.Equals("Referer", StringComparison.OrdinalIgnoreCase))
                    {
                        req.Referer = kv.Value;
                    }
                    else
                    {
                        try { req.Headers.Add(k, kv.Value); } catch { }
                    }
                }

                if (reqBody != null && reqBody.Length > 0 && method != "GET" && method != "HEAD")
                {
                    req.ContentLength = reqBody.Length;
                    using (Stream rs = req.GetRequestStream())
                    {
                        rs.Write(reqBody, 0, reqBody.Length);
                    }
                }

                try
                {
                    resp = (HttpWebResponse)req.GetResponse();
                }
                catch (WebException wex)
                {
                    resp = wex.Response as HttpWebResponse;
                    if (resp == null)
                    {
                        WriteError(stream, 502, "Bad Gateway: " + wex.Message);
                        return;
                    }
                }

                using (resp)
                {
                    MemoryStream ms = new MemoryStream();
                    Stream rStream = resp.GetResponseStream();
                    if (rStream != null)
                    {
                        byte[] buf = new byte[8192];
                        int read;
                        while ((read = rStream.Read(buf, 0, buf.Length)) > 0)
                        {
                            ms.Write(buf, 0, read);
                        }
                    }
                    byte[] body = ms.ToArray();
                    string ct = string.IsNullOrEmpty(resp.ContentType) ? "application/octet-stream" : resp.ContentType;
                    int code = (int)resp.StatusCode;
                    string statusDesc = string.IsNullOrEmpty(resp.StatusDescription) ? "OK" : resp.StatusDescription;
                    WriteBytes(stream, code, statusDesc, ct, body, method != "HEAD");
                }
            }
            catch (Exception ex)
            {
                WriteError(stream, 502, "Proxy Error: " + ex.Message);
            }
        }

        private static void WriteBytes(NetworkStream stream, int code, string status, string contentType, byte[] body, bool sendBody)
        {
            string headers = "HTTP/1.1 " + code + " " + status + "\r\n" +
                "Content-Type: " + contentType + "\r\n" +
                "Content-Length: " + body.Length + "\r\n" +
                "Cache-Control: no-store\r\n" +
                "Connection: close\r\n\r\n";
            byte[] headerBytes = Encoding.ASCII.GetBytes(headers);
            stream.Write(headerBytes, 0, headerBytes.Length);
            if (sendBody && body.Length > 0)
            {
                stream.Write(body, 0, body.Length);
            }
            stream.Flush();
        }

        private static void WriteError(NetworkStream stream, int code, string status)
        {
            byte[] body = Encoding.UTF8.GetBytes(code + " " + status);
            WriteBytes(stream, code, status, "text/plain; charset=utf-8", body, true);
        }

        public void Dispose()
        {
            _running = false;
            try { _listener.Stop(); } catch { }
        }
    }
}
