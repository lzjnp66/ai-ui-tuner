using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AiUiTunerBridge
{
    /// <summary>
    /// Zero-dependency single-file live UI tuning bridge for WinForms (.NET Framework 4.8 and .NET 6/8).
    /// Protocol: ai-ui-tuner-live/1 on http://127.0.0.1:45821..45830
    /// Usage: AiUiTunerBridge.AiUiTunerWinFormsBridge.Attach(this);
    /// </summary>
    public sealed class AiUiTunerWinFormsBridge : IDisposable
    {
        private const string ProtocolName = "ai-ui-tuner-live/1";
        private const int DefaultPortStart = 45821;
        private const int DefaultPortEnd = 45830;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool LogicalToPhysicalPointForPerMonitorDPI(IntPtr hWnd, ref NativePoint lpPoint);

        private readonly Form _form;
        private readonly TcpListener _listener;
        private readonly Thread _acceptThread;
        private volatile bool _running;

        private readonly Dictionary<string, Control> _nodeMap = new Dictionary<string, Control>();
        private readonly Dictionary<Control, string> _revMap = new Dictionary<Control, string>();
        private readonly Dictionary<string, string> _pathMap = new Dictionary<string, string>();
        private readonly Dictionary<string, int> _depthMap = new Dictionary<string, int>();
        private readonly Dictionary<string, string> _parentMap = new Dictionary<string, string>();
        private readonly Dictionary<string, Dictionary<string, SavedProp>> _originals = new Dictionary<string, Dictionary<string, SavedProp>>();
        private readonly Dictionary<string, Dictionary<string, DiffEntry>> _diffs = new Dictionary<string, Dictionary<string, DiffEntry>>();
        private readonly HashSet<Control> _hiddenByBridge = new HashSet<Control>();
        private readonly Dictionary<Control, OffsetState> _offsetMap = new Dictionary<Control, OffsetState>();
        private int _nextId = 1;

        public int Port { get; private set; }

        private sealed class SavedProp
        {
            public object Value;
        }

        private sealed class OffsetState
        {
            public Point BaseLocation;
            public int OffsetX;
            public int OffsetY;
        }

        private sealed class DiffEntry
        {
            public string Id;
            public string Type;
            public string Name;
            public string Path;
            public string Prop;
            public string Orig;
            public string Next;
        }

        private sealed class NodeSnapshot
        {
            public string Id;
            public string ParentId;
            public int Depth;
            public string Type;
            public string Name;
            public string Path;
            public double X;
            public double Y;
            public double W;
            public double H;
            public int ScreenX;
            public int ScreenY;
            public int ScreenW;
            public int ScreenH;
            public bool Visible;
            public string WidthStr;
            public string HeightStr;
            public string MarginStr;
            public string PaddingStr;
            public string CornerRadiusStr;
            public string OpacityStr;
            public string FontSizeStr;
            public string BackgroundStr;
            public string ForegroundStr;
            public string TextStr;
            public string VisibilityStr;
            public string OffsetXStr;
            public string OffsetYStr;
            public List<string> Editable;
        }

        public static AiUiTunerWinFormsBridge Attach(Form form)
        {
            return Attach(form, 0);
        }

        public static AiUiTunerWinFormsBridge Attach(Form form, int port)
        {
            if (form == null) throw new ArgumentNullException("form");
            return new AiUiTunerWinFormsBridge(form, port);
        }

        private AiUiTunerWinFormsBridge(Form form, int requestedPort)
        {
            _form = form;
            TcpListener listener = null;
            int boundPort = 0;

            if (requestedPort > 0)
            {
                listener = new TcpListener(IPAddress.Loopback, requestedPort);
                listener.Start();
                boundPort = requestedPort;
            }
            else
            {
                Exception lastEx = null;
                for (int p = DefaultPortStart; p <= DefaultPortEnd; p++)
                {
                    try
                    {
                        TcpListener tryListener = new TcpListener(IPAddress.Loopback, p);
                        tryListener.Start();
                        listener = tryListener;
                        boundPort = p;
                        break;
                    }
                    catch (Exception ex)
                    {
                        lastEx = ex;
                    }
                }
                if (listener == null)
                {
                    try
                    {
                        listener = new TcpListener(IPAddress.Loopback, 0);
                        listener.Start();
                        boundPort = ((IPEndPoint)listener.LocalEndpoint).Port;
                    }
                    catch
                    {
                        throw lastEx ?? new InvalidOperationException("Unable to bind live bridge port.");
                    }
                }
            }

            _listener = listener;
            Port = boundPort;
            _running = true;

            _form.FormClosed += OnFormClosed;

            _acceptThread = new Thread(AcceptLoop);
            _acceptThread.IsBackground = true;
            _acceptThread.Name = "AiUiTunerWinFormsBridge-" + Port;
            _acceptThread.Start();
        }

        private void OnFormClosed(object sender, FormClosedEventArgs e)
        {
            Detach();
        }

        public void Detach()
        {
            _running = false;
            try { _form.FormClosed -= OnFormClosed; } catch { }
            try { _listener.Stop(); } catch { }
        }

        public void Dispose()
        {
            Detach();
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
                    client.ReceiveTimeout = 8000;
                    client.SendTimeout = 10000;
                    NetworkStream stream = client.GetStream();

                    MemoryStream headerBuf = new MemoryStream();
                    byte[] tmp = new byte[4096];
                    int headerEnd = -1;
                    while (headerEnd < 0 && headerBuf.Length < 65536)
                    {
                        int n = stream.Read(tmp, 0, tmp.Length);
                        if (n <= 0) return;
                        headerBuf.Write(tmp, 0, n);
                        headerEnd = FindHeaderEnd(headerBuf.GetBuffer(), (int)headerBuf.Length);
                    }
                    if (headerEnd < 0)
                    {
                        WriteJson(stream, 400, "Bad Request", "{\"ok\":false,\"error\":\"Bad request\"}");
                        return;
                    }

                    byte[] all = headerBuf.ToArray();
                    string headerText = Encoding.ASCII.GetString(all, 0, headerEnd);
                    string[] lines = headerText.Split(new string[] { "\r\n" }, StringSplitOptions.None);
                    if (lines.Length == 0) return;

                    string[] reqParts = lines[0].Split(' ');
                    if (reqParts.Length < 2)
                    {
                        WriteJson(stream, 400, "Bad Request", "{\"ok\":false,\"error\":\"Invalid request line\"}");
                        return;
                    }

                    string method = reqParts[0].ToUpperInvariant();
                    string rawUrl = reqParts[1];
                    int qIdx = rawUrl.IndexOf('?');
                    string path = qIdx >= 0 ? rawUrl.Substring(0, qIdx) : rawUrl;

                    int contentLength = 0;
                    for (int i = 1; i < lines.Length; i++)
                    {
                        if (lines[i].StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                        {
                            int parsed;
                            if (int.TryParse(lines[i].Substring(15).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) && parsed > 0)
                            {
                                contentLength = parsed;
                            }
                        }
                    }

                    string body = "";
                    if (contentLength > 0 && contentLength <= 4 * 1024 * 1024)
                    {
                        byte[] bodyBytes = new byte[contentLength];
                        int bodyStart = headerEnd + 4;
                        int copied = Math.Min(all.Length - bodyStart, contentLength);
                        if (copied > 0) Buffer.BlockCopy(all, bodyStart, bodyBytes, 0, copied);
                        int off = copied;
                        while (off < contentLength)
                        {
                            int n = stream.Read(bodyBytes, off, contentLength - off);
                            if (n <= 0) break;
                            off += n;
                        }
                        body = Encoding.UTF8.GetString(bodyBytes, 0, off);
                    }

                    if (method == "OPTIONS")
                    {
                        WriteJson(stream, 200, "OK", "{\"ok\":true}");
                        return;
                    }

                    if (method == "GET" && path == "/__tuner/info")
                    {
                        WriteJson(stream, 200, "OK", HandleInfo());
                    }
                    else if (method == "GET" && path == "/__tuner/tree")
                    {
                        WriteJson(stream, 200, "OK", HandleTree());
                    }
                    else if (method == "POST" && path == "/__tuner/patch")
                    {
                        WriteJson(stream, 200, "OK", HandlePatch(body));
                    }
                    else if (method == "POST" && path == "/__tuner/reset")
                    {
                        WriteJson(stream, 200, "OK", HandleReset(body));
                    }
                    else if (method == "POST" && path == "/__tuner/highlight")
                    {
                        WriteJson(stream, 200, "OK", HandleHighlight(body));
                    }
                    else if (method == "GET" && path == "/__tuner/diff")
                    {
                        WriteJson(stream, 200, "OK", HandleDiff());
                    }
                    else
                    {
                        WriteJson(stream, 404, "Not Found", "{\"ok\":false,\"error\":\"Not found\"}");
                    }
                }
                catch (Exception ex)
                {
                    try
                    {
                        WriteJson(client.GetStream(), 500, "Internal Server Error",
                            "{\"ok\":false,\"error\":\"" + JsonEscape(ex.Message) + "\"}");
                    }
                    catch
                    {
                    }
                }
            }
        }

        private T OnUi<T>(Func<T> fn, T fallback)
        {
            if (_form == null || _form.IsDisposed || _form.Disposing || !_form.IsHandleCreated)
            {
                return fallback;
            }
            if (!_form.InvokeRequired)
            {
                return fn();
            }
            try
            {
                return (T)_form.Invoke(fn);
            }
            catch
            {
                return fallback;
            }
        }

        private string HandleInfo()
        {
            return OnUi(delegate
            {
                double dpi = ReadDpiScale(_form);
                string appName = "winforms-app";
                try { appName = Process.GetCurrentProcess().ProcessName; } catch { }
                string title = _form.Text ?? "";
                double w = _form.ClientSize.Width > 0 ? _form.ClientSize.Width : _form.Width;
                double h = _form.ClientSize.Height > 0 ? _form.ClientSize.Height : _form.Height;
                int pid = 0;
                try { pid = Process.GetCurrentProcess().Id; } catch { }

                StringBuilder sb = new StringBuilder();
                sb.Append("{");
                sb.Append("\"protocol\":\"").Append(ProtocolName).Append("\",");
                sb.Append("\"framework\":\"winforms\",");
                sb.Append("\"appName\":\"").Append(JsonEscape(appName)).Append("\",");
                sb.Append("\"windowTitle\":\"").Append(JsonEscape(title)).Append("\",");
                sb.Append("\"width\":").Append(FormatNum(w / dpi)).Append(",");
                sb.Append("\"height\":").Append(FormatNum(h / dpi)).Append(",");
                sb.Append("\"dpiScale\":").Append(FormatNum(dpi)).Append(",");
                sb.Append("\"port\":").Append(Port).Append(",");
                sb.Append("\"pid\":").Append(pid);
                sb.Append("}");
                return sb.ToString();
            }, "{\"ok\":false,\"error\":\"Form handle unavailable\"}");
        }

        private string HandleTree()
        {
            return OnUi(delegate
            {
                double dpi = ReadDpiScale(_form);
                List<NodeSnapshot> nodes = new List<NodeSnapshot>();
                CollectTree(_form, "", 0, "", dpi, nodes);

                double winW = _form.ClientSize.Width > 0 ? _form.ClientSize.Width : _form.Width;
                double winH = _form.ClientSize.Height > 0 ? _form.ClientSize.Height : _form.Height;

                StringBuilder sb = new StringBuilder();
                sb.Append("{");
                sb.Append("\"framework\":\"winforms\",");
                sb.Append("\"windowTitle\":\"").Append(JsonEscape(_form.Text ?? "")).Append("\",");
                sb.Append("\"width\":").Append(FormatNum(winW / dpi)).Append(",");
                sb.Append("\"height\":").Append(FormatNum(winH / dpi)).Append(",");
                sb.Append("\"dpiScale\":").Append(FormatNum(dpi)).Append(",");
                sb.Append("\"nodes\":[");
                for (int i = 0; i < nodes.Count; i++)
                {
                    if (i > 0) sb.Append(",");
                    AppendNodeJson(sb, nodes[i]);
                }
                sb.Append("]}");
                return sb.ToString();
            }, "{\"framework\":\"winforms\",\"nodes\":[]}");
        }

        private string RegisterControl(Control ctrl, string parentId, int depth, string path)
        {
            string id;
            if (!_revMap.TryGetValue(ctrl, out id))
            {
                id = "n" + (_nextId++);
                _revMap[ctrl] = id;
            }
            _nodeMap[id] = ctrl;
            _parentMap[id] = parentId ?? "";
            _depthMap[id] = depth;
            _pathMap[id] = path;
            return id;
        }

        private void CollectTree(Control ctrl, string parentId, int depth, string parentPath, double dpi, List<NodeSnapshot> output)
        {
            if (ctrl == null || ctrl.IsDisposed || depth > 16 || output.Count >= 300) return;

            bool isRoot = ReferenceEquals(ctrl, _form);
            bool isHiddenByUs = _hiddenByBridge.Contains(ctrl);
            bool hasSize = ctrl.Width >= 1 && ctrl.Height >= 1;

            string nextParentId = parentId;
            int nextDepth = depth;
            string nextPath = parentPath;

            if (isRoot || hasSize || isHiddenByUs)
            {
                string typeName = ctrl.GetType().Name;
                string seg = typeName;
                if (!string.IsNullOrEmpty(ctrl.Name)) seg += "#" + ctrl.Name;
                string curPath = string.IsNullOrEmpty(parentPath) ? seg : (parentPath + " > " + seg);
                string id = RegisterControl(ctrl, parentId, depth, curPath);

                output.Add(CaptureSnapshot(ctrl, id, parentId, depth, typeName, curPath, dpi));

                nextParentId = id;
                nextDepth = depth + 1;
                nextPath = curPath;
            }

            Control.ControlCollection children = null;
            try { children = ctrl.Controls; } catch { }
            if (children == null) return;
            for (int i = 0; i < children.Count; i++)
            {
                if (output.Count >= 300) break;
                Control ch = children[i];
                if (ch != null && !ch.IsDisposed)
                {
                    CollectTree(ch, nextParentId, nextDepth, nextPath, dpi, output);
                }
            }
        }

        private NodeSnapshot CaptureSnapshot(Control ctrl, string id, string parentId, int depth, string typeName, string path, double dpi)
        {
            NodeSnapshot s = new NodeSnapshot();
            s.Id = id;
            s.ParentId = parentId ?? "";
            s.Depth = depth;
            s.Type = typeName;
            s.Name = ctrl.Name ?? "";
            s.Path = path;
            s.Visible = ctrl.Visible;

            if (ReferenceEquals(ctrl, _form))
            {
                s.X = 0;
                s.Y = 0;
                double fw = _form.ClientSize.Width > 0 ? _form.ClientSize.Width : _form.Width;
                double fh = _form.ClientSize.Height > 0 ? _form.ClientSize.Height : _form.Height;
                s.W = fw / dpi;
                s.H = fh / dpi;
            }
            else
            {
                double rx = 0;
                double ry = 0;
                Control cur = ctrl;
                while (cur != null && !ReferenceEquals(cur, _form))
                {
                    rx += cur.Left;
                    ry += cur.Top;
                    cur = cur.Parent;
                }
                s.X = rx / dpi;
                s.Y = ry / dpi;
                s.W = ctrl.Width / dpi;
                s.H = ctrl.Height / dpi;
            }

            int sx, sy, sw, sh;
            if (TryGetPhysicalScreenRect(ctrl, out sx, out sy, out sw, out sh))
            {
                s.ScreenX = sx;
                s.ScreenY = sy;
                s.ScreenW = sw;
                s.ScreenH = sh;
            }

            List<string> editable = new List<string>();
            s.WidthStr = ctrl.Width.ToString(CultureInfo.InvariantCulture);
            s.HeightStr = ctrl.Height.ToString(CultureInfo.InvariantCulture);
            s.MarginStr = FormatPadding(ctrl.Margin);
            s.PaddingStr = FormatPadding(ctrl.Padding);
            s.CornerRadiusStr = "";
            s.VisibilityStr = ctrl.Visible ? "Visible" : "Hidden";
            s.FontSizeStr = ctrl.Font != null ? FormatNum(ctrl.Font.Size) : "";
            s.BackgroundStr = FormatColor(ctrl.BackColor);
            s.ForegroundStr = FormatColor(ctrl.ForeColor);
            s.TextStr = ctrl.Text ?? "";

            editable.Add("width");
            editable.Add("height");
            editable.Add("margin");
            editable.Add("padding");
            editable.Add("fontSize");
            editable.Add("background");
            editable.Add("foreground");
            editable.Add("text");
            editable.Add("visibility");

            if (ReferenceEquals(ctrl, _form))
            {
                s.OpacityStr = FormatNum(_form.Opacity);
                editable.Add("opacity");
            }
            else
            {
                s.OpacityStr = "";
            }

            OffsetState os;
            int ox = 0;
            int oy = 0;
            if (_offsetMap.TryGetValue(ctrl, out os))
            {
                ox = os.OffsetX;
                oy = os.OffsetY;
            }
            s.OffsetXStr = ox.ToString(CultureInfo.InvariantCulture);
            s.OffsetYStr = oy.ToString(CultureInfo.InvariantCulture);
            editable.Add("offsetX");
            editable.Add("offsetY");

            s.Editable = editable;
            return s;
        }

        private static bool TryGetPhysicalScreenRect(Control ctrl, out int x, out int y, out int w, out int h)
        {
            x = 0;
            y = 0;
            w = 0;
            h = 0;
            if (ctrl == null || ctrl.IsDisposed || !ctrl.IsHandleCreated || !ctrl.Visible)
            {
                return false;
            }
            try
            {
                Point p1 = ctrl.PointToScreen(new Point(0, 0));
                Point p2 = ctrl.PointToScreen(new Point(ctrl.Width, ctrl.Height));

                NativePoint np1 = new NativePoint { X = p1.X, Y = p1.Y };
                NativePoint np2 = new NativePoint { X = p2.X, Y = p2.Y };
                try
                {
                    if (LogicalToPhysicalPointForPerMonitorDPI(ctrl.Handle, ref np1) &&
                        LogicalToPhysicalPointForPerMonitorDPI(ctrl.Handle, ref np2))
                    {
                        p1 = new Point(np1.X, np1.Y);
                        p2 = new Point(np2.X, np2.Y);
                    }
                }
                catch
                {
                }

                x = p1.X;
                y = p1.Y;
                w = Math.Max(1, p2.X - p1.X);
                h = Math.Max(1, p2.Y - p1.Y);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private string HandlePatch(string body)
        {
            Dictionary<string, string> args = ParseFlatJson(body);
            string id = GetArg(args, "id");
            string prop = GetArg(args, "prop");
            string value = GetArg(args, "value");

            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(prop))
            {
                return "{\"ok\":false,\"error\":\"Missing id or prop\"}";
            }

            return OnUi(delegate
            {
                Control ctrl;
                if (!_nodeMap.TryGetValue(id, out ctrl) || ctrl == null || ctrl.IsDisposed)
                {
                    return "{\"ok\":false,\"error\":\"Node not found: " + JsonEscape(id) + "\"}";
                }

                string origStr;
                string err;
                if (!ApplyProp(id, ctrl, prop, value, out origStr, out err))
                {
                    return "{\"ok\":false,\"error\":\"" + JsonEscape(err) + "\"}";
                }

                RecordDiff(id, ctrl, prop, origStr, value);

                return "{\"ok\":true,\"id\":\"" + JsonEscape(id) +
                    "\",\"prop\":\"" + JsonEscape(prop) +
                    "\",\"orig\":\"" + JsonEscape(origStr) +
                    "\",\"value\":\"" + JsonEscape(value) + "\"}";
            }, "{\"ok\":false,\"error\":\"Form handle unavailable\"}");
        }

        private void EnsureOriginalSaved(string id, string prop, Func<SavedProp> capture)
        {
            Dictionary<string, SavedProp> map;
            if (!_originals.TryGetValue(id, out map))
            {
                map = new Dictionary<string, SavedProp>(StringComparer.OrdinalIgnoreCase);
                _originals[id] = map;
            }
            if (!map.ContainsKey(prop))
            {
                map[prop] = capture();
            }
        }

        private void RecordDiff(string id, Control ctrl, string prop, string origStr, string nextStr)
        {
            Dictionary<string, DiffEntry> map;
            if (!_diffs.TryGetValue(id, out map))
            {
                map = new Dictionary<string, DiffEntry>(StringComparer.OrdinalIgnoreCase);
                _diffs[id] = map;
            }
            DiffEntry entry;
            if (!map.TryGetValue(prop, out entry))
            {
                string pathStr;
                _pathMap.TryGetValue(id, out pathStr);
                entry = new DiffEntry
                {
                    Id = id,
                    Type = ctrl.GetType().Name,
                    Name = ctrl.Name ?? "",
                    Path = pathStr ?? ctrl.GetType().Name,
                    Prop = prop,
                    Orig = origStr,
                    Next = nextStr
                };
                map[prop] = entry;
            }
            else
            {
                entry.Next = nextStr;
            }
        }

        private bool ApplyProp(string id, Control ctrl, string prop, string value, out string origStr, out string error)
        {
            origStr = "";
            error = "";
            string p = prop.ToLowerInvariant();
            try
            {
                if (p == "width")
                {
                    origStr = ctrl.Width.ToString(CultureInfo.InvariantCulture);
                    EnsureOriginalSaved(id, "width", delegate { return new SavedProp { Value = ctrl.Width }; });
                    if (!string.Equals(value, "auto", StringComparison.OrdinalIgnoreCase))
                    {
                        ctrl.Width = Math.Max(0, (int)Math.Round(ParseDouble(value)));
                    }
                    return true;
                }
                if (p == "height")
                {
                    origStr = ctrl.Height.ToString(CultureInfo.InvariantCulture);
                    EnsureOriginalSaved(id, "height", delegate { return new SavedProp { Value = ctrl.Height }; });
                    if (!string.Equals(value, "auto", StringComparison.OrdinalIgnoreCase))
                    {
                        ctrl.Height = Math.Max(0, (int)Math.Round(ParseDouble(value)));
                    }
                    return true;
                }
                if (p == "margin")
                {
                    origStr = FormatPadding(ctrl.Margin);
                    EnsureOriginalSaved(id, "margin", delegate { return new SavedProp { Value = ctrl.Margin }; });
                    ctrl.Margin = ParsePadding(value);
                    return true;
                }
                if (p == "padding")
                {
                    origStr = FormatPadding(ctrl.Padding);
                    EnsureOriginalSaved(id, "padding", delegate { return new SavedProp { Value = ctrl.Padding }; });
                    ctrl.Padding = ParsePadding(value);
                    return true;
                }
                if (p == "opacity")
                {
                    Form form = ctrl as Form;
                    if (form == null)
                    {
                        error = "WinForms opacity is only supported on root Form";
                        return false;
                    }
                    origStr = FormatNum(form.Opacity);
                    EnsureOriginalSaved(id, "opacity", delegate { return new SavedProp { Value = form.Opacity }; });
                    double op = ParseDouble(value);
                    if (op > 1.0 && op <= 100.0) op = op / 100.0;
                    form.Opacity = Math.Max(0.05, Math.Min(1.0, op));
                    return true;
                }
                if (p == "fontsize")
                {
                    Font origFont = ctrl.Font;
                    if (origFont == null)
                    {
                        error = "Control has no Font";
                        return false;
                    }
                    origStr = FormatNum(origFont.Size);
                    EnsureOriginalSaved(id, "fontSize", delegate { return new SavedProp { Value = origFont }; });
                    float nextSize = (float)Math.Max(6.0, ParseDouble(value));
                    ctrl.Font = new Font(origFont.FontFamily, nextSize, origFont.Style, origFont.Unit);
                    return true;
                }
                if (p == "background")
                {
                    origStr = FormatColor(ctrl.BackColor);
                    EnsureOriginalSaved(id, "background", delegate { return new SavedProp { Value = ctrl.BackColor }; });
                    ctrl.BackColor = ParseColor(value);
                    return true;
                }
                if (p == "foreground")
                {
                    origStr = FormatColor(ctrl.ForeColor);
                    EnsureOriginalSaved(id, "foreground", delegate { return new SavedProp { Value = ctrl.ForeColor }; });
                    ctrl.ForeColor = ParseColor(value);
                    return true;
                }
                if (p == "text")
                {
                    origStr = ctrl.Text ?? "";
                    EnsureOriginalSaved(id, "text", delegate { return new SavedProp { Value = ctrl.Text }; });
                    ctrl.Text = value;
                    return true;
                }
                if (p == "visibility")
                {
                    origStr = ctrl.Visible ? "Visible" : "Hidden";
                    EnsureOriginalSaved(id, "visibility", delegate { return new SavedProp { Value = ctrl.Visible }; });
                    if (string.Equals(value, "Visible", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
                    {
                        ctrl.Visible = true;
                        _hiddenByBridge.Remove(ctrl);
                        return true;
                    }
                    if (string.Equals(value, "Hidden", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(value, "Collapsed", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(value, "false", StringComparison.OrdinalIgnoreCase))
                    {
                        ctrl.Visible = false;
                        _hiddenByBridge.Add(ctrl);
                        return true;
                    }
                    error = "Invalid visibility: " + value;
                    return false;
                }
                if (p == "offsetx" || p == "offsety")
                {
                    OffsetState os = EnsureOffsetState(id, ctrl);
                    origStr = (p == "offsetx" ? os.OffsetX : os.OffsetY).ToString(CultureInfo.InvariantCulture);
                    EnsureOriginalSaved(id, p, delegate
                    {
                        return new SavedProp { Value = (p == "offsetx" ? os.OffsetX : os.OffsetY) };
                    });
                    int delta = (int)Math.Round(ParseDouble(value));
                    if (p == "offsetx") os.OffsetX = delta;
                    else os.OffsetY = delta;
                    ctrl.Location = new Point(os.BaseLocation.X + os.OffsetX, os.BaseLocation.Y + os.OffsetY);
                    return true;
                }

                error = "Unsupported property: " + prop;
                return false;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private OffsetState EnsureOffsetState(string id, Control ctrl)
        {
            OffsetState os;
            if (_offsetMap.TryGetValue(ctrl, out os))
            {
                return os;
            }
            os = new OffsetState { BaseLocation = ctrl.Location, OffsetX = 0, OffsetY = 0 };
            _offsetMap[ctrl] = os;
            EnsureOriginalSaved(id, "_origLocation", delegate { return new SavedProp { Value = ctrl.Location }; });
            return os;
        }

        private string HandleReset(string body)
        {
            Dictionary<string, string> args = ParseFlatJson(body);
            string id = GetArg(args, "id");
            string prop = GetArg(args, "prop");

            return OnUi(delegate
            {
                int restored = 0;
                if (string.IsNullOrEmpty(id))
                {
                    List<string> allIds = new List<string>(_originals.Keys);
                    for (int i = 0; i < allIds.Count; i++)
                    {
                        restored += RestoreNode(allIds[i], null);
                    }
                    _originals.Clear();
                    _diffs.Clear();
                    _hiddenByBridge.Clear();
                    _offsetMap.Clear();
                }
                else
                {
                    restored = RestoreNode(id, string.IsNullOrEmpty(prop) ? null : prop);
                }
                return "{\"ok\":true,\"restored\":" + restored + "}";
            }, "{\"ok\":false,\"error\":\"Form handle unavailable\"}");
        }

        private int RestoreNode(string id, string onlyProp)
        {
            Control ctrl;
            Dictionary<string, SavedProp> map;
            if (!_nodeMap.TryGetValue(id, out ctrl) || ctrl == null || ctrl.IsDisposed || !_originals.TryGetValue(id, out map))
            {
                return 0;
            }
            int restored = 0;
            List<string> keys = onlyProp == null ? new List<string>(map.Keys) : new List<string> { onlyProp };

            for (int i = 0; i < keys.Count; i++)
            {
                string key = keys[i];
                SavedProp sp;
                if (!map.TryGetValue(key, out sp)) continue;
                string p = key.ToLowerInvariant();
                try
                {
                    if (p == "width") ctrl.Width = (int)sp.Value;
                    else if (p == "height") ctrl.Height = (int)sp.Value;
                    else if (p == "margin") ctrl.Margin = (Padding)sp.Value;
                    else if (p == "padding") ctrl.Padding = (Padding)sp.Value;
                    else if (p == "opacity" && ctrl is Form) ((Form)ctrl).Opacity = (double)sp.Value;
                    else if (p == "fontsize")
                    {
                        Font f = sp.Value as Font;
                        if (f != null) ctrl.Font = f;
                    }
                    else if (p == "background") ctrl.BackColor = (Color)sp.Value;
                    else if (p == "foreground") ctrl.ForeColor = (Color)sp.Value;
                    else if (p == "text") ctrl.Text = sp.Value as string;
                    else if (p == "visibility")
                    {
                        bool vis = (bool)sp.Value;
                        ctrl.Visible = vis;
                        if (vis) _hiddenByBridge.Remove(ctrl);
                    }
                    else if (p == "offsetx" || p == "offsety")
                    {
                        OffsetState os;
                        if (_offsetMap.TryGetValue(ctrl, out os))
                        {
                            if (p == "offsetx") os.OffsetX = (int)sp.Value;
                            else os.OffsetY = (int)sp.Value;
                            ctrl.Location = new Point(os.BaseLocation.X + os.OffsetX, os.BaseLocation.Y + os.OffsetY);
                        }
                    }
                    else if (p == "_origlocation")
                    {
                        ctrl.Location = (Point)sp.Value;
                        _offsetMap.Remove(ctrl);
                    }
                    restored++;
                }
                catch
                {
                }
                if (onlyProp != null)
                {
                    map.Remove(key);
                    Dictionary<string, DiffEntry> dMap;
                    if (_diffs.TryGetValue(id, out dMap)) dMap.Remove(key);
                }
            }

            if (onlyProp == null)
            {
                _originals.Remove(id);
                _diffs.Remove(id);
            }
            return restored;
        }

        private string HandleHighlight(string body)
        {
            Dictionary<string, string> args = ParseFlatJson(body);
            string id = GetArg(args, "id");
            if (string.IsNullOrEmpty(id))
            {
                return "{\"ok\":true,\"screenRect\":null}";
            }
            return OnUi(delegate
            {
                Control ctrl;
                if (!_nodeMap.TryGetValue(id, out ctrl) || ctrl == null || ctrl.IsDisposed || !ctrl.Visible)
                {
                    return "{\"ok\":true,\"screenRect\":null}";
                }
                int sx, sy, sw, sh;
                if (!TryGetPhysicalScreenRect(ctrl, out sx, out sy, out sw, out sh))
                {
                    return "{\"ok\":true,\"screenRect\":null}";
                }
                return "{\"ok\":true,\"screenRect\":{\"x\":" + sx + ",\"y\":" + sy + ",\"w\":" + sw + ",\"h\":" + sh + "}}";
            }, "{\"ok\":true,\"screenRect\":null}");
        }

        private string HandleDiff()
        {
            return OnUi(delegate
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("{\"framework\":\"winforms\",\"windowTitle\":\"").Append(JsonEscape(_form.Text ?? "")).Append("\",\"diffs\":[");
                bool first = true;
                foreach (KeyValuePair<string, Dictionary<string, DiffEntry>> kv in _diffs)
                {
                    foreach (KeyValuePair<string, DiffEntry> dv in kv.Value)
                    {
                        DiffEntry d = dv.Value;
                        if (!first) sb.Append(",");
                        first = false;
                        sb.Append("{");
                        sb.Append("\"id\":\"").Append(JsonEscape(d.Id)).Append("\",");
                        sb.Append("\"type\":\"").Append(JsonEscape(d.Type)).Append("\",");
                        sb.Append("\"name\":\"").Append(JsonEscape(d.Name)).Append("\",");
                        sb.Append("\"path\":\"").Append(JsonEscape(d.Path)).Append("\",");
                        sb.Append("\"prop\":\"").Append(JsonEscape(d.Prop)).Append("\",");
                        sb.Append("\"orig\":\"").Append(JsonEscape(d.Orig)).Append("\",");
                        sb.Append("\"next\":\"").Append(JsonEscape(d.Next)).Append("\"");
                        sb.Append("}");
                    }
                }
                sb.Append("]}");
                return sb.ToString();
            }, "{\"framework\":\"winforms\",\"diffs\":[]}");
        }

        private static void AppendNodeJson(StringBuilder sb, NodeSnapshot n)
        {
            sb.Append("{");
            sb.Append("\"id\":\"").Append(JsonEscape(n.Id)).Append("\",");
            sb.Append("\"parentId\":\"").Append(JsonEscape(n.ParentId)).Append("\",");
            sb.Append("\"depth\":").Append(n.Depth).Append(",");
            sb.Append("\"type\":\"").Append(JsonEscape(n.Type)).Append("\",");
            sb.Append("\"name\":\"").Append(JsonEscape(n.Name)).Append("\",");
            sb.Append("\"path\":\"").Append(JsonEscape(n.Path)).Append("\",");
            sb.Append("\"x\":").Append(FormatNum(n.X)).Append(",");
            sb.Append("\"y\":").Append(FormatNum(n.Y)).Append(",");
            sb.Append("\"w\":").Append(FormatNum(n.W)).Append(",");
            sb.Append("\"h\":").Append(FormatNum(n.H)).Append(",");
            sb.Append("\"screenX\":").Append(n.ScreenX).Append(",");
            sb.Append("\"screenY\":").Append(n.ScreenY).Append(",");
            sb.Append("\"screenW\":").Append(n.ScreenW).Append(",");
            sb.Append("\"screenH\":").Append(n.ScreenH).Append(",");
            sb.Append("\"visible\":").Append(n.Visible ? "true" : "false").Append(",");
            sb.Append("\"props\":{");
            sb.Append("\"width\":\"").Append(JsonEscape(n.WidthStr)).Append("\",");
            sb.Append("\"height\":\"").Append(JsonEscape(n.HeightStr)).Append("\",");
            sb.Append("\"margin\":\"").Append(JsonEscape(n.MarginStr)).Append("\",");
            sb.Append("\"padding\":\"").Append(JsonEscape(n.PaddingStr)).Append("\",");
            sb.Append("\"cornerRadius\":\"").Append(JsonEscape(n.CornerRadiusStr)).Append("\",");
            sb.Append("\"opacity\":\"").Append(JsonEscape(n.OpacityStr)).Append("\",");
            sb.Append("\"fontSize\":\"").Append(JsonEscape(n.FontSizeStr)).Append("\",");
            sb.Append("\"background\":\"").Append(JsonEscape(n.BackgroundStr)).Append("\",");
            sb.Append("\"foreground\":\"").Append(JsonEscape(n.ForegroundStr)).Append("\",");
            sb.Append("\"text\":\"").Append(JsonEscape(n.TextStr)).Append("\",");
            sb.Append("\"visibility\":\"").Append(JsonEscape(n.VisibilityStr)).Append("\",");
            sb.Append("\"offsetX\":\"").Append(JsonEscape(n.OffsetXStr)).Append("\",");
            sb.Append("\"offsetY\":\"").Append(JsonEscape(n.OffsetYStr)).Append("\"");
            sb.Append("},\"editable\":[");
            for (int i = 0; i < n.Editable.Count; i++)
            {
                if (i > 0) sb.Append(",");
                sb.Append("\"").Append(JsonEscape(n.Editable[i])).Append("\"");
            }
            sb.Append("]}");
        }

        private static double ReadDpiScale(Form form)
        {
            try
            {
                if (form != null && form.IsHandleCreated)
                {
                    uint dpi = GetDpiForWindow(form.Handle);
                    if (dpi >= 72 && dpi <= 480) return dpi / 96.0;
                }
            }
            catch
            {
            }
            try
            {
                if (form != null && !form.IsDisposed)
                {
                    using (Graphics g = form.CreateGraphics())
                    {
                        if (g.DpiX >= 72 && g.DpiX <= 480) return g.DpiX / 96.0;
                    }
                }
            }
            catch
            {
            }
            return 1.0;
        }

        private static string FormatNum(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return "0";
            return Math.Round(v, 2).ToString(CultureInfo.InvariantCulture);
        }

        private static double ParseDouble(string s)
        {
            string clean = (s ?? "").Trim().Replace("px", "").Replace("dip", "").Replace("%", "").Trim();
            double v;
            if (double.TryParse(clean, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
            return 0;
        }

        private static string FormatPadding(Padding p)
        {
            return p.Left + "," + p.Top + "," + p.Right + "," + p.Bottom;
        }

        private static Padding ParsePadding(string s)
        {
            string[] parts = (s ?? "0").Split(',');
            if (parts.Length == 1)
            {
                int v = Math.Max(0, (int)Math.Round(ParseDouble(parts[0])));
                return new Padding(v);
            }
            if (parts.Length == 2)
            {
                int h = Math.Max(0, (int)Math.Round(ParseDouble(parts[0])));
                int v = Math.Max(0, (int)Math.Round(ParseDouble(parts[1])));
                return new Padding(h, v, h, v);
            }
            if (parts.Length >= 4)
            {
                return new Padding(
                    Math.Max(0, (int)Math.Round(ParseDouble(parts[0]))),
                    Math.Max(0, (int)Math.Round(ParseDouble(parts[1]))),
                    Math.Max(0, (int)Math.Round(ParseDouble(parts[2]))),
                    Math.Max(0, (int)Math.Round(ParseDouble(parts[3]))));
            }
            return new Padding(0);
        }

        private static string FormatColor(Color c)
        {
            if (c.IsEmpty) return "";
            if (c.A == 255) return string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
            return string.Format("#{0:X2}{1:X2}{2:X2}{3:X2}", c.A, c.R, c.G, c.B);
        }

        private static Color ParseColor(string s)
        {
            string v = (s ?? "").Trim();
            if (string.IsNullOrEmpty(v) || v.Equals("transparent", StringComparison.OrdinalIgnoreCase))
            {
                return Color.Transparent;
            }
            if (v.StartsWith("#"))
            {
                string hex = v.Substring(1);
                if (hex.Length == 3)
                {
                    int r = int.Parse(new string(hex[0], 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    int g = int.Parse(new string(hex[1], 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    int b = int.Parse(new string(hex[2], 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    return Color.FromArgb(255, r, g, b);
                }
                if (hex.Length == 6)
                {
                    int r = int.Parse(hex.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    int g = int.Parse(hex.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    int b = int.Parse(hex.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    return Color.FromArgb(255, r, g, b);
                }
                if (hex.Length == 8)
                {
                    int a = int.Parse(hex.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    int r = int.Parse(hex.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    int g = int.Parse(hex.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    int b = int.Parse(hex.Substring(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    return Color.FromArgb(a, r, g, b);
                }
            }
            return ColorTranslator.FromHtml(v);
        }

        private static int FindHeaderEnd(byte[] buf, int len)
        {
            for (int i = 0; i <= len - 4; i++)
            {
                if (buf[i] == 13 && buf[i + 1] == 10 && buf[i + 2] == 13 && buf[i + 3] == 10) return i;
            }
            return -1;
        }

        private static void WriteJson(NetworkStream stream, int code, string status, string json)
        {
            byte[] body = Encoding.UTF8.GetBytes(json ?? "{}");
            string headers = "HTTP/1.1 " + code + " " + status + "\r\n" +
                "Content-Type: application/json; charset=utf-8\r\n" +
                "Content-Length: " + body.Length + "\r\n" +
                "Cache-Control: no-store\r\n" +
                "Access-Control-Allow-Origin: *\r\n" +
                "Connection: close\r\n\r\n";
            byte[] hb = Encoding.ASCII.GetBytes(headers);
            stream.Write(hb, 0, hb.Length);
            stream.Write(body, 0, body.Length);
            stream.Flush();
        }

        private static string GetArg(Dictionary<string, string> dict, string key)
        {
            string v;
            return dict.TryGetValue(key, out v) ? v : "";
        }

        private static string JsonEscape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder sb = new StringBuilder(s.Length + 8);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\') sb.Append("\\\\");
                else if (c == '"') sb.Append("\\\"");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\t') sb.Append("\\t");
                else if (c < 0x20) sb.AppendFormat("\\u{0:x4}", (int)c);
                else sb.Append(c);
            }
            return sb.ToString();
        }

        private static Dictionary<string, string> ParseFlatJson(string json)
        {
            Dictionary<string, string> res = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(json)) return res;
            int i = 0;
            int n = json.Length;
            while (i < n && json[i] != '{') i++;
            if (i >= n) return res;
            i++;

            while (i < n)
            {
                SkipWs(json, ref i);
                if (i >= n || json[i] == '}') break;
                if (json[i] == ',') { i++; continue; }
                string key = ReadJsonString(json, ref i);
                SkipWs(json, ref i);
                if (i >= n || json[i] != ':') break;
                i++;
                SkipWs(json, ref i);
                string val = ReadJsonValueAsString(json, ref i);
                if (key != null) res[key] = val ?? "";
            }
            return res;
        }

        private static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }

        private static string ReadJsonString(string s, ref int i)
        {
            if (i >= s.Length || s[i] != '"') return null;
            i++;
            StringBuilder sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c == '\\' && i < s.Length)
                {
                    char esc = s[i++];
                    if (esc == '"') sb.Append('"');
                    else if (esc == '\\') sb.Append('\\');
                    else if (esc == '/') sb.Append('/');
                    else if (esc == 'n') sb.Append('\n');
                    else if (esc == 'r') sb.Append('\r');
                    else if (esc == 't') sb.Append('\t');
                    else if (esc == 'u' && i + 4 <= s.Length)
                    {
                        int code;
                        if (int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                        {
                            sb.Append((char)code);
                        }
                        i += 4;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        private static string ReadJsonValueAsString(string s, ref int i)
        {
            if (i >= s.Length) return "";
            if (s[i] == '"') return ReadJsonString(s, ref i);
            int start = i;
            while (i < s.Length && s[i] != ',' && s[i] != '}' && !char.IsWhiteSpace(s[i])) i++;
            string raw = s.Substring(start, i - start);
            if (raw == "null") return "";
            return raw;
        }
    }
}
