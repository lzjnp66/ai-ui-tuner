#nullable disable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using WinRT.Interop;

namespace AiUiTunerBridge
{
    /// <summary>
    /// Zero-dependency single-file live UI tuning bridge for WinUI 3 (.NET 6/8+ Windows App SDK).
    /// Protocol: ai-ui-tuner-live/1 on http://127.0.0.1:45821..45830
    /// Usage: AiUiTunerBridge.AiUiTunerWinUi3Bridge.Attach(this);
    /// </summary>
    public sealed class AiUiTunerWinUi3Bridge : IDisposable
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
        private static extern bool ClientToScreen(IntPtr hWnd, ref NativePoint lpPoint);

        private readonly Window _window;
        private readonly TcpListener _listener;
        private readonly Thread _acceptThread;
        private volatile bool _running;

        private readonly Dictionary<string, FrameworkElement> _nodeMap = new Dictionary<string, FrameworkElement>();
        private readonly Dictionary<FrameworkElement, string> _revMap = new Dictionary<FrameworkElement, string>();
        private readonly Dictionary<string, string> _pathMap = new Dictionary<string, string>();
        private readonly Dictionary<string, int> _depthMap = new Dictionary<string, int>();
        private readonly Dictionary<string, string> _parentMap = new Dictionary<string, string>();
        private readonly Dictionary<string, Dictionary<string, SavedProp>> _originals = new Dictionary<string, Dictionary<string, SavedProp>>();
        private readonly Dictionary<string, Dictionary<string, DiffEntry>> _diffs = new Dictionary<string, Dictionary<string, DiffEntry>>();
        private readonly HashSet<FrameworkElement> _hiddenByBridge = new HashSet<FrameworkElement>();
        private readonly Dictionary<FrameworkElement, TranslateTransform> _translateMap = new Dictionary<FrameworkElement, TranslateTransform>();
        private int _nextId = 1;

        public int Port { get; private set; }

        private sealed class SavedProp
        {
            public object Value;
            public bool WasUnset;
            public Transform OrigRenderTransform;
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

        public static AiUiTunerWinUi3Bridge Attach(Window window)
        {
            return Attach(window, 0);
        }

        public static AiUiTunerWinUi3Bridge Attach(Window window, int port)
        {
            if (window == null) throw new ArgumentNullException("window");
            return new AiUiTunerWinUi3Bridge(window, port);
        }

        private AiUiTunerWinUi3Bridge(Window window, int requestedPort)
        {
            _window = window;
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

            _window.Closed += OnWindowClosed;

            _acceptThread = new Thread(AcceptLoop);
            _acceptThread.IsBackground = true;
            _acceptThread.Name = "AiUiTunerWinUi3Bridge-" + Port;
            _acceptThread.Start();
        }

        private void OnWindowClosed(object sender, WindowEventArgs args)
        {
            Detach();
        }

        public void Detach()
        {
            _running = false;
            try { _window.Closed -= OnWindowClosed; } catch { }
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
                    string reqPath = qIdx >= 0 ? rawUrl.Substring(0, qIdx) : rawUrl;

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

                    if (method == "GET" && reqPath == "/__tuner/info")
                    {
                        WriteJson(stream, 200, "OK", HandleInfo());
                    }
                    else if (method == "GET" && reqPath == "/__tuner/tree")
                    {
                        WriteJson(stream, 200, "OK", HandleTree());
                    }
                    else if (method == "POST" && reqPath == "/__tuner/patch")
                    {
                        WriteJson(stream, 200, "OK", HandlePatch(body));
                    }
                    else if (method == "POST" && reqPath == "/__tuner/reset")
                    {
                        WriteJson(stream, 200, "OK", HandleReset(body));
                    }
                    else if (method == "POST" && reqPath == "/__tuner/highlight")
                    {
                        WriteJson(stream, 200, "OK", HandleHighlight(body));
                    }
                    else if (method == "GET" && reqPath == "/__tuner/diff")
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
            if (_window == null) return fallback;
            DispatcherQueue dq = _window.DispatcherQueue;
            if (dq == null) return fallback;
            if (dq.HasThreadAccess) return fn();

            T result = fallback;
            Exception err = null;
            using (ManualResetEventSlim done = new ManualResetEventSlim(false))
            {
                bool queued = dq.TryEnqueue(delegate
                {
                    try
                    {
                        result = fn();
                    }
                    catch (Exception ex)
                    {
                        err = ex;
                    }
                    finally
                    {
                        done.Set();
                    }
                });
                if (!queued) return fallback;
                if (!done.Wait(5000)) return fallback;
            }
            if (err != null) throw err;
            return result;
        }

        private FrameworkElement GetRootElement()
        {
            return _window.Content as FrameworkElement;
        }

        private double ReadDpiScale(FrameworkElement root)
        {
            try
            {
                if (root != null && root.XamlRoot != null && root.XamlRoot.RasterizationScale > 0)
                {
                    return root.XamlRoot.RasterizationScale;
                }
            }
            catch
            {
            }
            return 1.0;
        }

        private void ReadWindowSize(FrameworkElement root, out double w, out double h)
        {
            if (root != null && root.ActualWidth > 0 && root.ActualHeight > 0)
            {
                w = root.ActualWidth;
                h = root.ActualHeight;
                return;
            }
            Rect b = _window.Bounds;
            w = b.Width > 0 ? b.Width : 0;
            h = b.Height > 0 ? b.Height : 0;
        }

        private string HandleInfo()
        {
            return OnUi(delegate
            {
                FrameworkElement root = GetRootElement();
                double dpi = ReadDpiScale(root);
                double w, h;
                ReadWindowSize(root, out w, out h);
                string appName = "winui3-app";
                try { appName = Process.GetCurrentProcess().ProcessName; } catch { }
                int pid = 0;
                try { pid = Process.GetCurrentProcess().Id; } catch { }

                StringBuilder sb = new StringBuilder();
                sb.Append("{");
                sb.Append("\"protocol\":\"").Append(ProtocolName).Append("\",");
                sb.Append("\"framework\":\"winui3\",");
                sb.Append("\"appName\":\"").Append(JsonEscape(appName)).Append("\",");
                sb.Append("\"windowTitle\":\"").Append(JsonEscape(_window.Title ?? "")).Append("\",");
                sb.Append("\"width\":").Append(FormatNum(w)).Append(",");
                sb.Append("\"height\":").Append(FormatNum(h)).Append(",");
                sb.Append("\"dpiScale\":").Append(FormatNum(dpi)).Append(",");
                sb.Append("\"port\":").Append(Port).Append(",");
                sb.Append("\"pid\":").Append(pid);
                sb.Append("}");
                return sb.ToString();
            }, "{\"ok\":false,\"error\":\"DispatcherQueue unavailable\"}");
        }

        private string HandleTree()
        {
            return OnUi(delegate
            {
                FrameworkElement root = GetRootElement();
                double dpi = ReadDpiScale(root);
                double winW, winH;
                ReadWindowSize(root, out winW, out winH);

                List<NodeSnapshot> nodes = new List<NodeSnapshot>();
                if (root != null)
                {
                    CollectTree(root, root, "", 0, "", dpi, nodes);
                }

                StringBuilder sb = new StringBuilder();
                sb.Append("{");
                sb.Append("\"framework\":\"winui3\",");
                sb.Append("\"windowTitle\":\"").Append(JsonEscape(_window.Title ?? "")).Append("\",");
                sb.Append("\"width\":").Append(FormatNum(winW)).Append(",");
                sb.Append("\"height\":").Append(FormatNum(winH)).Append(",");
                sb.Append("\"dpiScale\":").Append(FormatNum(dpi)).Append(",");
                sb.Append("\"nodes\":[");
                for (int i = 0; i < nodes.Count; i++)
                {
                    if (i > 0) sb.Append(",");
                    AppendNodeJson(sb, nodes[i]);
                }
                sb.Append("]}");
                return sb.ToString();
            }, "{\"framework\":\"winui3\",\"nodes\":[]}");
        }

        private string RegisterElement(FrameworkElement el, string parentId, int depth, string nodePath)
        {
            string id;
            if (!_revMap.TryGetValue(el, out id))
            {
                id = "n" + (_nextId++);
                _revMap[el] = id;
            }
            _nodeMap[id] = el;
            _parentMap[id] = parentId ?? "";
            _depthMap[id] = depth;
            _pathMap[id] = nodePath;
            return id;
        }

        private void CollectTree(DependencyObject obj, FrameworkElement root, string parentId, int depth, string parentPath, double dpi, List<NodeSnapshot> output)
        {
            if (obj == null || depth > 16 || output.Count >= 300) return;

            string nextParentId = parentId;
            int nextDepth = depth;
            string nextPath = parentPath;

            FrameworkElement fe = obj as FrameworkElement;
            if (fe != null)
            {
                bool isHiddenByUs = _hiddenByBridge.Contains(fe);
                bool hasSize = fe.ActualWidth >= 1 && fe.ActualHeight >= 1;
                bool isRoot = ReferenceEquals(fe, root);
                if (isRoot || hasSize || isHiddenByUs)
                {
                    string typeName = fe.GetType().Name;
                    string seg = typeName;
                    if (!string.IsNullOrEmpty(fe.Name)) seg += "#" + fe.Name;
                    string curPath = string.IsNullOrEmpty(parentPath) ? seg : (parentPath + " > " + seg);
                    string id = RegisterElement(fe, parentId, depth, curPath);

                    output.Add(CaptureSnapshot(fe, root, id, parentId, depth, typeName, curPath, dpi));

                    nextParentId = id;
                    nextDepth = depth + 1;
                    nextPath = curPath;
                }
            }

            int count = 0;
            try { count = VisualTreeHelper.GetChildrenCount(obj); } catch { count = 0; }
            for (int i = 0; i < count; i++)
            {
                if (output.Count >= 300) break;
                DependencyObject ch = null;
                try { ch = VisualTreeHelper.GetChild(obj, i); } catch { }
                if (ch != null)
                {
                    CollectTree(ch, root, nextParentId, nextDepth, nextPath, dpi, output);
                }
            }
        }

        private NodeSnapshot CaptureSnapshot(FrameworkElement fe, FrameworkElement root, string id, string parentId, int depth, string typeName, string nodePath, double dpi)
        {
            NodeSnapshot s = new NodeSnapshot();
            s.Id = id;
            s.ParentId = parentId ?? "";
            s.Depth = depth;
            s.Type = typeName;
            s.Name = fe.Name ?? "";
            s.Path = nodePath;
            s.Visible = fe.Visibility == Visibility.Visible;
            s.W = fe.ActualWidth;
            s.H = fe.ActualHeight;

            try
            {
                if (ReferenceEquals(fe, root))
                {
                    s.X = 0;
                    s.Y = 0;
                }
                else
                {
                    GeneralTransform t = fe.TransformToVisual(root);
                    Point p = t.TransformPoint(new Point(0, 0));
                    s.X = p.X;
                    s.Y = p.Y;
                }
            }
            catch
            {
                s.X = 0;
                s.Y = 0;
            }

            int sx, sy, sw, sh;
            if (TryGetPhysicalScreenRect(fe, root, dpi, out sx, out sy, out sw, out sh))
            {
                s.ScreenX = sx;
                s.ScreenY = sy;
                s.ScreenW = sw;
                s.ScreenH = sh;
            }

            List<string> editable = new List<string>();
            s.WidthStr = double.IsNaN(fe.Width) ? "auto" : FormatNum(fe.Width);
            s.HeightStr = double.IsNaN(fe.Height) ? "auto" : FormatNum(fe.Height);
            s.MarginStr = FormatThickness(fe.Margin);
            s.OpacityStr = FormatNum(fe.Opacity);
            s.VisibilityStr = fe.Visibility.ToString();
            editable.Add("width");
            editable.Add("height");
            editable.Add("margin");
            editable.Add("opacity");
            editable.Add("visibility");

            TranslateTransform tr;
            double ox = 0;
            double oy = 0;
            if (_translateMap.TryGetValue(fe, out tr))
            {
                ox = tr.X;
                oy = tr.Y;
            }
            s.OffsetXStr = FormatNum(ox);
            s.OffsetYStr = FormatNum(oy);
            editable.Add("offsetX");
            editable.Add("offsetY");

            Border border = fe as Border;
            Control ctrl = fe as Control;
            Grid grid = fe as Grid;
            StackPanel stack = fe as StackPanel;
            Panel panel = fe as Panel;
            TextBlock tb = fe as TextBlock;
            TextBox tbox = fe as TextBox;
            ContentControl cc = fe as ContentControl;
            Shape shape = fe as Shape;

            // Padding
            if (border != null)
            {
                s.PaddingStr = FormatThickness(border.Padding);
                editable.Add("padding");
            }
            else if (ctrl != null)
            {
                s.PaddingStr = FormatThickness(ctrl.Padding);
                editable.Add("padding");
            }
            else if (grid != null)
            {
                s.PaddingStr = FormatThickness(grid.Padding);
                editable.Add("padding");
            }
            else if (stack != null)
            {
                s.PaddingStr = FormatThickness(stack.Padding);
                editable.Add("padding");
            }
            else if (tb != null)
            {
                s.PaddingStr = FormatThickness(tb.Padding);
                editable.Add("padding");
            }
            else
            {
                s.PaddingStr = "";
            }

            // CornerRadius (WinUI 3 supports CornerRadius directly on Border, Control, Grid, StackPanel)
            if (border != null)
            {
                s.CornerRadiusStr = FormatCornerRadius(border.CornerRadius);
                editable.Add("cornerRadius");
            }
            else if (ctrl != null)
            {
                s.CornerRadiusStr = FormatCornerRadius(ctrl.CornerRadius);
                editable.Add("cornerRadius");
            }
            else if (grid != null)
            {
                s.CornerRadiusStr = FormatCornerRadius(grid.CornerRadius);
                editable.Add("cornerRadius");
            }
            else if (stack != null)
            {
                s.CornerRadiusStr = FormatCornerRadius(stack.CornerRadius);
                editable.Add("cornerRadius");
            }
            else
            {
                s.CornerRadiusStr = "";
            }

            // FontSize
            if (tb != null)
            {
                s.FontSizeStr = FormatNum(tb.FontSize);
                editable.Add("fontSize");
            }
            else if (ctrl != null)
            {
                s.FontSizeStr = FormatNum(ctrl.FontSize);
                editable.Add("fontSize");
            }
            else
            {
                s.FontSizeStr = "";
            }

            // Background
            if (border != null)
            {
                s.BackgroundStr = FormatBrush(border.Background);
                editable.Add("background");
            }
            else if (panel != null)
            {
                s.BackgroundStr = FormatBrush(panel.Background);
                editable.Add("background");
            }
            else if (ctrl != null)
            {
                s.BackgroundStr = FormatBrush(ctrl.Background);
                editable.Add("background");
            }
            else if (shape != null)
            {
                s.BackgroundStr = FormatBrush(shape.Fill);
                editable.Add("background");
            }
            else
            {
                s.BackgroundStr = "";
            }

            // Foreground
            if (tb != null)
            {
                s.ForegroundStr = FormatBrush(tb.Foreground);
                editable.Add("foreground");
            }
            else if (ctrl != null)
            {
                s.ForegroundStr = FormatBrush(ctrl.Foreground);
                editable.Add("foreground");
            }
            else
            {
                s.ForegroundStr = "";
            }

            // Text
            if (tb != null)
            {
                s.TextStr = tb.Text ?? "";
                editable.Add("text");
            }
            else if (tbox != null)
            {
                s.TextStr = tbox.Text ?? "";
                editable.Add("text");
            }
            else if (cc != null && (cc.Content == null || cc.Content is string))
            {
                s.TextStr = cc.Content == null ? "" : (string)cc.Content;
                editable.Add("text");
            }
            else
            {
                s.TextStr = "";
            }

            s.Editable = editable;
            return s;
        }

        private bool TryGetPhysicalScreenRect(FrameworkElement fe, FrameworkElement root, double dpi, out int x, out int y, out int w, out int h)
        {
            x = 0;
            y = 0;
            w = 0;
            h = 0;
            if (fe == null || root == null || fe.Visibility != Visibility.Visible) return false;
            try
            {
                IntPtr hwnd = WindowNative.GetWindowHandle(_window);
                if (hwnd == IntPtr.Zero) return false;
                NativePoint origin = new NativePoint { X = 0, Y = 0 };
                if (!ClientToScreen(hwnd, ref origin)) return false;

                Point rel = new Point(0, 0);
                if (!ReferenceEquals(fe, root))
                {
                    GeneralTransform tr = fe.TransformToVisual(root);
                    rel = tr.TransformPoint(new Point(0, 0));
                }
                x = origin.X + (int)Math.Round(rel.X * dpi);
                y = origin.Y + (int)Math.Round(rel.Y * dpi);
                w = Math.Max(1, (int)Math.Round(fe.ActualWidth * dpi));
                h = Math.Max(1, (int)Math.Round(fe.ActualHeight * dpi));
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
                FrameworkElement el;
                if (!_nodeMap.TryGetValue(id, out el) || el == null)
                {
                    return "{\"ok\":false,\"error\":\"Node not found: " + JsonEscape(id) + "\"}";
                }

                string origStr;
                string err;
                if (!ApplyProp(id, el, prop, value, out origStr, out err))
                {
                    return "{\"ok\":false,\"error\":\"" + JsonEscape(err) + "\"}";
                }

                RecordDiff(id, el, prop, origStr, value);

                return "{\"ok\":true,\"id\":\"" + JsonEscape(id) +
                    "\",\"prop\":\"" + JsonEscape(prop) +
                    "\",\"orig\":\"" + JsonEscape(origStr) +
                    "\",\"value\":\"" + JsonEscape(value) + "\"}";
            }, "{\"ok\":false,\"error\":\"DispatcherQueue unavailable\"}");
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

        private void RecordDiff(string id, FrameworkElement el, string prop, string origStr, string nextStr)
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
                    Type = el.GetType().Name,
                    Name = el.Name ?? "",
                    Path = pathStr ?? el.GetType().Name,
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

        private bool ApplyProp(string id, FrameworkElement el, string prop, string value, out string origStr, out string error)
        {
            origStr = "";
            error = "";
            string p = prop.ToLowerInvariant();
            try
            {
                if (p == "width")
                {
                    origStr = double.IsNaN(el.Width) ? "auto" : FormatNum(el.Width);
                    EnsureOriginalSaved(id, "width", delegate { return new SavedProp { Value = el.Width, WasUnset = double.IsNaN(el.Width) }; });
                    if (string.Equals(value, "auto", StringComparison.OrdinalIgnoreCase)) el.Width = double.NaN;
                    else el.Width = Math.Max(0, ParseDouble(value));
                    return true;
                }
                if (p == "height")
                {
                    origStr = double.IsNaN(el.Height) ? "auto" : FormatNum(el.Height);
                    EnsureOriginalSaved(id, "height", delegate { return new SavedProp { Value = el.Height, WasUnset = double.IsNaN(el.Height) }; });
                    if (string.Equals(value, "auto", StringComparison.OrdinalIgnoreCase)) el.Height = double.NaN;
                    else el.Height = Math.Max(0, ParseDouble(value));
                    return true;
                }
                if (p == "margin")
                {
                    origStr = FormatThickness(el.Margin);
                    EnsureOriginalSaved(id, "margin", delegate { return new SavedProp { Value = el.Margin }; });
                    el.Margin = ParseThickness(value);
                    return true;
                }
                if (p == "padding")
                {
                    Border b = el as Border;
                    Control c = el as Control;
                    Grid g = el as Grid;
                    StackPanel sp = el as StackPanel;
                    TextBlock tb = el as TextBlock;
                    if (b != null)
                    {
                        origStr = FormatThickness(b.Padding);
                        EnsureOriginalSaved(id, "padding", delegate { return new SavedProp { Value = b.Padding }; });
                        b.Padding = ParseThickness(value);
                        return true;
                    }
                    if (c != null)
                    {
                        origStr = FormatThickness(c.Padding);
                        EnsureOriginalSaved(id, "padding", delegate { return new SavedProp { Value = c.Padding }; });
                        c.Padding = ParseThickness(value);
                        return true;
                    }
                    if (g != null)
                    {
                        origStr = FormatThickness(g.Padding);
                        EnsureOriginalSaved(id, "padding", delegate { return new SavedProp { Value = g.Padding }; });
                        g.Padding = ParseThickness(value);
                        return true;
                    }
                    if (sp != null)
                    {
                        origStr = FormatThickness(sp.Padding);
                        EnsureOriginalSaved(id, "padding", delegate { return new SavedProp { Value = sp.Padding }; });
                        sp.Padding = ParseThickness(value);
                        return true;
                    }
                    if (tb != null)
                    {
                        origStr = FormatThickness(tb.Padding);
                        EnsureOriginalSaved(id, "padding", delegate { return new SavedProp { Value = tb.Padding }; });
                        tb.Padding = ParseThickness(value);
                        return true;
                    }
                    error = "Element has no Padding property";
                    return false;
                }
                if (p == "cornerradius")
                {
                    Border b = el as Border;
                    Control c = el as Control;
                    Grid g = el as Grid;
                    StackPanel sp = el as StackPanel;
                    if (b != null)
                    {
                        origStr = FormatCornerRadius(b.CornerRadius);
                        EnsureOriginalSaved(id, "cornerRadius", delegate { return new SavedProp { Value = b.CornerRadius }; });
                        b.CornerRadius = ParseCornerRadius(value);
                        return true;
                    }
                    if (c != null)
                    {
                        origStr = FormatCornerRadius(c.CornerRadius);
                        EnsureOriginalSaved(id, "cornerRadius", delegate { return new SavedProp { Value = c.CornerRadius }; });
                        c.CornerRadius = ParseCornerRadius(value);
                        return true;
                    }
                    if (g != null)
                    {
                        origStr = FormatCornerRadius(g.CornerRadius);
                        EnsureOriginalSaved(id, "cornerRadius", delegate { return new SavedProp { Value = g.CornerRadius }; });
                        g.CornerRadius = ParseCornerRadius(value);
                        return true;
                    }
                    if (sp != null)
                    {
                        origStr = FormatCornerRadius(sp.CornerRadius);
                        EnsureOriginalSaved(id, "cornerRadius", delegate { return new SavedProp { Value = sp.CornerRadius }; });
                        sp.CornerRadius = ParseCornerRadius(value);
                        return true;
                    }
                    error = "Element has no CornerRadius property";
                    return false;
                }
                if (p == "opacity")
                {
                    origStr = FormatNum(el.Opacity);
                    EnsureOriginalSaved(id, "opacity", delegate { return new SavedProp { Value = el.Opacity }; });
                    double op = ParseDouble(value);
                    if (op > 1.0 && op <= 100.0) op = op / 100.0;
                    el.Opacity = Math.Max(0.0, Math.Min(1.0, op));
                    return true;
                }
                if (p == "fontsize")
                {
                    TextBlock tb = el as TextBlock;
                    Control c = el as Control;
                    if (tb != null)
                    {
                        origStr = FormatNum(tb.FontSize);
                        EnsureOriginalSaved(id, "fontSize", delegate { return new SavedProp { Value = tb.FontSize }; });
                        tb.FontSize = Math.Max(6.0, ParseDouble(value));
                        return true;
                    }
                    if (c != null)
                    {
                        origStr = FormatNum(c.FontSize);
                        EnsureOriginalSaved(id, "fontSize", delegate { return new SavedProp { Value = c.FontSize }; });
                        c.FontSize = Math.Max(6.0, ParseDouble(value));
                        return true;
                    }
                    error = "Element has no FontSize property";
                    return false;
                }
                if (p == "background")
                {
                    Brush nextBrush = ParseBrush(value);
                    Border b = el as Border;
                    Panel pn = el as Panel;
                    Control c = el as Control;
                    Shape sh = el as Shape;
                    if (b != null)
                    {
                        origStr = FormatBrush(b.Background);
                        EnsureOriginalSaved(id, "background", delegate { return new SavedProp { Value = b.Background }; });
                        b.Background = nextBrush;
                        return true;
                    }
                    if (pn != null)
                    {
                        origStr = FormatBrush(pn.Background);
                        EnsureOriginalSaved(id, "background", delegate { return new SavedProp { Value = pn.Background }; });
                        pn.Background = nextBrush;
                        return true;
                    }
                    if (c != null)
                    {
                        origStr = FormatBrush(c.Background);
                        EnsureOriginalSaved(id, "background", delegate { return new SavedProp { Value = c.Background }; });
                        c.Background = nextBrush;
                        return true;
                    }
                    if (sh != null)
                    {
                        origStr = FormatBrush(sh.Fill);
                        EnsureOriginalSaved(id, "background", delegate { return new SavedProp { Value = sh.Fill }; });
                        sh.Fill = nextBrush;
                        return true;
                    }
                    error = "Element has no Background property";
                    return false;
                }
                if (p == "foreground")
                {
                    Brush nextBrush = ParseBrush(value);
                    TextBlock tb = el as TextBlock;
                    Control c = el as Control;
                    if (tb != null)
                    {
                        origStr = FormatBrush(tb.Foreground);
                        EnsureOriginalSaved(id, "foreground", delegate { return new SavedProp { Value = tb.Foreground }; });
                        tb.Foreground = nextBrush;
                        return true;
                    }
                    if (c != null)
                    {
                        origStr = FormatBrush(c.Foreground);
                        EnsureOriginalSaved(id, "foreground", delegate { return new SavedProp { Value = c.Foreground }; });
                        c.Foreground = nextBrush;
                        return true;
                    }
                    error = "Element has no Foreground property";
                    return false;
                }
                if (p == "text")
                {
                    TextBlock tb = el as TextBlock;
                    TextBox tbox = el as TextBox;
                    ContentControl cc = el as ContentControl;
                    if (tb != null)
                    {
                        origStr = tb.Text ?? "";
                        EnsureOriginalSaved(id, "text", delegate { return new SavedProp { Value = tb.Text }; });
                        tb.Text = value;
                        return true;
                    }
                    if (tbox != null)
                    {
                        origStr = tbox.Text ?? "";
                        EnsureOriginalSaved(id, "text", delegate { return new SavedProp { Value = tbox.Text }; });
                        tbox.Text = value;
                        return true;
                    }
                    if (cc != null && (cc.Content == null || cc.Content is string))
                    {
                        origStr = cc.Content == null ? "" : (string)cc.Content;
                        EnsureOriginalSaved(id, "text", delegate { return new SavedProp { Value = cc.Content }; });
                        cc.Content = value;
                        return true;
                    }
                    error = "Element has no editable text property";
                    return false;
                }
                if (p == "visibility")
                {
                    origStr = el.Visibility.ToString();
                    EnsureOriginalSaved(id, "visibility", delegate { return new SavedProp { Value = el.Visibility }; });
                    if (string.Equals(value, "Visible", StringComparison.OrdinalIgnoreCase))
                    {
                        el.Visibility = Visibility.Visible;
                        _hiddenByBridge.Remove(el);
                        return true;
                    }
                    if (string.Equals(value, "Collapsed", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(value, "Hidden", StringComparison.OrdinalIgnoreCase))
                    {
                        el.Visibility = Visibility.Collapsed;
                        _hiddenByBridge.Add(el);
                        return true;
                    }
                    error = "Invalid visibility: " + value;
                    return false;
                }
                if (p == "offsetx" || p == "offsety")
                {
                    TranslateTransform tr = EnsureTranslateTransform(id, el);
                    origStr = FormatNum(p == "offsetx" ? tr.X : tr.Y);
                    EnsureOriginalSaved(id, p, delegate
                    {
                        return new SavedProp
                        {
                            Value = (p == "offsetx" ? tr.X : tr.Y),
                            OrigRenderTransform = el.RenderTransform
                        };
                    });
                    if (p == "offsetx") tr.X = ParseDouble(value);
                    else tr.Y = ParseDouble(value);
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

        private TranslateTransform EnsureTranslateTransform(string id, FrameworkElement el)
        {
            TranslateTransform existing;
            if (_translateMap.TryGetValue(el, out existing))
            {
                return existing;
            }

            TranslateTransform tr = new TranslateTransform();
            EnsureOriginalSaved(id, "_origRenderTransform", delegate
            {
                return new SavedProp
                {
                    Value = el.RenderTransform,
                    OrigRenderTransform = el.RenderTransform
                };
            });

            Transform orig = el.RenderTransform;
            if (orig == null)
            {
                el.RenderTransform = tr;
            }
            else
            {
                TransformGroup grp = new TransformGroup();
                grp.Children.Add(orig);
                grp.Children.Add(tr);
                el.RenderTransform = grp;
            }
            _translateMap[el] = tr;
            return tr;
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
                    _translateMap.Clear();
                }
                else
                {
                    restored = RestoreNode(id, string.IsNullOrEmpty(prop) ? null : prop);
                }
                return "{\"ok\":true,\"restored\":" + restored + "}";
            }, "{\"ok\":false,\"error\":\"DispatcherQueue unavailable\"}");
        }

        private int RestoreNode(string id, string onlyProp)
        {
            FrameworkElement el;
            Dictionary<string, SavedProp> map;
            if (!_nodeMap.TryGetValue(id, out el) || el == null || !_originals.TryGetValue(id, out map))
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
                    if (p == "width") el.Width = sp.WasUnset ? double.NaN : (double)sp.Value;
                    else if (p == "height") el.Height = sp.WasUnset ? double.NaN : (double)sp.Value;
                    else if (p == "margin") el.Margin = (Thickness)sp.Value;
                    else if (p == "padding")
                    {
                        Border b = el as Border;
                        Control c = el as Control;
                        Grid g = el as Grid;
                        StackPanel sPanel = el as StackPanel;
                        TextBlock tb = el as TextBlock;
                        if (b != null) b.Padding = (Thickness)sp.Value;
                        else if (c != null) c.Padding = (Thickness)sp.Value;
                        else if (g != null) g.Padding = (Thickness)sp.Value;
                        else if (sPanel != null) sPanel.Padding = (Thickness)sp.Value;
                        else if (tb != null) tb.Padding = (Thickness)sp.Value;
                    }
                    else if (p == "cornerradius")
                    {
                        Border b = el as Border;
                        Control c = el as Control;
                        Grid g = el as Grid;
                        StackPanel sPanel = el as StackPanel;
                        if (b != null) b.CornerRadius = (CornerRadius)sp.Value;
                        else if (c != null) c.CornerRadius = (CornerRadius)sp.Value;
                        else if (g != null) g.CornerRadius = (CornerRadius)sp.Value;
                        else if (sPanel != null) sPanel.CornerRadius = (CornerRadius)sp.Value;
                    }
                    else if (p == "opacity") el.Opacity = (double)sp.Value;
                    else if (p == "fontsize")
                    {
                        TextBlock tb = el as TextBlock;
                        Control c = el as Control;
                        if (tb != null) tb.FontSize = (double)sp.Value;
                        else if (c != null) c.FontSize = (double)sp.Value;
                    }
                    else if (p == "background")
                    {
                        Border b = el as Border;
                        Panel pn = el as Panel;
                        Control c = el as Control;
                        Shape sh = el as Shape;
                        Brush br = sp.Value as Brush;
                        if (b != null) b.Background = br;
                        else if (pn != null) pn.Background = br;
                        else if (c != null) c.Background = br;
                        else if (sh != null) sh.Fill = br;
                    }
                    else if (p == "foreground")
                    {
                        TextBlock tb = el as TextBlock;
                        Control c = el as Control;
                        Brush br = sp.Value as Brush;
                        if (tb != null) tb.Foreground = br;
                        else if (c != null) c.Foreground = br;
                    }
                    else if (p == "text")
                    {
                        TextBlock tb = el as TextBlock;
                        TextBox tbox = el as TextBox;
                        ContentControl cc = el as ContentControl;
                        if (tb != null) tb.Text = sp.Value as string;
                        else if (tbox != null) tbox.Text = sp.Value as string;
                        else if (cc != null) cc.Content = sp.Value;
                    }
                    else if (p == "visibility")
                    {
                        Visibility v = (Visibility)sp.Value;
                        el.Visibility = v;
                        if (v == Visibility.Visible) _hiddenByBridge.Remove(el);
                    }
                    else if (p == "offsetx" || p == "offsety")
                    {
                        TranslateTransform tr;
                        if (_translateMap.TryGetValue(el, out tr))
                        {
                            if (p == "offsetx") tr.X = (double)sp.Value;
                            else tr.Y = (double)sp.Value;
                        }
                    }
                    else if (p == "_origrendertransform")
                    {
                        el.RenderTransform = sp.OrigRenderTransform;
                        _translateMap.Remove(el);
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
                FrameworkElement el;
                FrameworkElement root = GetRootElement();
                if (!_nodeMap.TryGetValue(id, out el) || el == null || root == null || el.Visibility != Visibility.Visible)
                {
                    return "{\"ok\":true,\"screenRect\":null}";
                }
                double dpi = ReadDpiScale(root);
                int sx, sy, sw, sh;
                if (!TryGetPhysicalScreenRect(el, root, dpi, out sx, out sy, out sw, out sh))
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
                sb.Append("{\"framework\":\"winui3\",\"windowTitle\":\"").Append(JsonEscape(_window.Title ?? "")).Append("\",\"diffs\":[");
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
            }, "{\"framework\":\"winui3\",\"diffs\":[]}");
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

        private static string FormatThickness(Thickness t)
        {
            return FormatNum(t.Left) + "," + FormatNum(t.Top) + "," + FormatNum(t.Right) + "," + FormatNum(t.Bottom);
        }

        private static Thickness ParseThickness(string s)
        {
            string[] parts = (s ?? "0").Split(',');
            if (parts.Length == 1)
            {
                double v = ParseDouble(parts[0]);
                return new Thickness(v);
            }
            if (parts.Length == 2)
            {
                double h = ParseDouble(parts[0]);
                double v = ParseDouble(parts[1]);
                return new Thickness(h, v, h, v);
            }
            if (parts.Length >= 4)
            {
                return new Thickness(ParseDouble(parts[0]), ParseDouble(parts[1]), ParseDouble(parts[2]), ParseDouble(parts[3]));
            }
            return new Thickness(0);
        }

        private static string FormatCornerRadius(CornerRadius cr)
        {
            if (Math.Abs(cr.TopLeft - cr.TopRight) < 0.01 &&
                Math.Abs(cr.TopLeft - cr.BottomRight) < 0.01 &&
                Math.Abs(cr.TopLeft - cr.BottomLeft) < 0.01)
            {
                return FormatNum(cr.TopLeft);
            }
            return FormatNum(cr.TopLeft) + "," + FormatNum(cr.TopRight) + "," + FormatNum(cr.BottomRight) + "," + FormatNum(cr.BottomLeft);
        }

        private static CornerRadius ParseCornerRadius(string s)
        {
            string[] parts = (s ?? "0").Split(',');
            if (parts.Length == 1) return new CornerRadius(Math.Max(0, ParseDouble(parts[0])));
            if (parts.Length >= 4)
            {
                return new CornerRadius(
                    Math.Max(0, ParseDouble(parts[0])),
                    Math.Max(0, ParseDouble(parts[1])),
                    Math.Max(0, ParseDouble(parts[2])),
                    Math.Max(0, ParseDouble(parts[3])));
            }
            return new CornerRadius(0);
        }

        private static string FormatBrush(Brush br)
        {
            SolidColorBrush scb = br as SolidColorBrush;
            if (scb == null) return "";
            Color c = scb.Color;
            if (c.A == 255) return string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
            return string.Format("#{0:X2}{1:X2}{2:X2}{3:X2}", c.A, c.R, c.G, c.B);
        }

        private static Brush ParseBrush(string s)
        {
            string v = (s ?? "").Trim();
            if (string.IsNullOrEmpty(v) || v.Equals("transparent", StringComparison.OrdinalIgnoreCase))
            {
                return new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
            }
            if (v.StartsWith("#"))
            {
                string hex = v.Substring(1);
                if (hex.Length == 3)
                {
                    byte r = byte.Parse(new string(hex[0], 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    byte g = byte.Parse(new string(hex[1], 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    byte b = byte.Parse(new string(hex[2], 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    return new SolidColorBrush(Color.FromArgb(255, r, g, b));
                }
                if (hex.Length == 6)
                {
                    byte r = byte.Parse(hex.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    byte g = byte.Parse(hex.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    byte b = byte.Parse(hex.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    return new SolidColorBrush(Color.FromArgb(255, r, g, b));
                }
                if (hex.Length == 8)
                {
                    byte a = byte.Parse(hex.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    byte r = byte.Parse(hex.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    byte g = byte.Parse(hex.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    byte b = byte.Parse(hex.Substring(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    return new SolidColorBrush(Color.FromArgb(a, r, g, b));
                }
            }
            string low = v.ToLowerInvariant();
            if (low == "white") return new SolidColorBrush(Color.FromArgb(255, 255, 255, 255));
            if (low == "black") return new SolidColorBrush(Color.FromArgb(255, 0, 0, 0));
            if (low == "red") return new SolidColorBrush(Color.FromArgb(255, 255, 0, 0));
            if (low == "green") return new SolidColorBrush(Color.FromArgb(255, 0, 128, 0));
            if (low == "blue") return new SolidColorBrush(Color.FromArgb(255, 0, 0, 255));
            throw new FormatException("Invalid color: " + s);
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
