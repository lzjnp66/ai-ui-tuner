using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;

namespace AiUiTuner
{
    internal sealed class WindowSummary
    {
        public IntPtr Hwnd;
        public string Title;
        public string ProcessName;
        public int ProcessId;
        public string ClassName;
        public int LeftPx;
        public int TopPx;
        public int WidthPx;
        public int HeightPx;
        public int WidthDip;
        public int HeightDip;
        public double DpiScale;
        public bool IsLayered;
        public bool IsTopMost;

        public string DisplayLine
        {
            get
            {
                string titlePart = string.IsNullOrWhiteSpace(Title) ? "(无标题)" : Title;
                string flags = "";
                if (IsLayered) flags += " [透明分层]";
                if (IsTopMost) flags += " [置顶]";
                return string.Format("{0}  —  [{1}] {2}  ({3}×{4} dip / {5}×{6} px){7}",
                    titlePart, ProcessName, ClassName, WidthDip, HeightDip, WidthPx, HeightPx, flags);
            }
        }

        public string SimpleDisplayLine
        {
            get
            {
                string titlePart = string.IsNullOrWhiteSpace(Title) ? "(无标题)" : Title;
                string badge = (IsLayered || IsTopMost) ? "  [悬浮窗]" : "";
                return string.Format("{0}  ·  {1}{2}", titlePart, ProcessName, badge);
            }
        }
    }

    internal sealed class UiControlNode
    {
        public int id { get; set; }
        public int parentId { get; set; }
        public string controlType { get; set; }
        public string className { get; set; }
        public string automationId { get; set; }
        public string name { get; set; }
        public int x { get; set; }
        public int y { get; set; }
        public int w { get; set; }
        public int h { get; set; }
        public int dipX { get; set; }
        public int dipY { get; set; }
        public int dipW { get; set; }
        public int dipH { get; set; }
        public int depth { get; set; }
    }

    internal sealed class NativeCapturePayload
    {
        public string source { get; set; }
        public string title { get; set; }
        public string processName { get; set; }
        public string className { get; set; }
        public string capturedAt { get; set; }
        public double dpiScale { get; set; }
        public int widthPx { get; set; }
        public int heightPx { get; set; }
        public int widthDip { get; set; }
        public int heightDip { get; set; }
        public bool isLayered { get; set; }
        public bool uiaTruncated { get; set; }
        public string imageDataUrl { get; set; }
        public List<UiControlNode> controls { get; set; }
    }

    internal static class NativeWindowCapture
    {
        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_LAYERED = 0x00080000;
        private const int WS_EX_TOPMOST = 0x00000008;
        private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
        private const int DWMWA_CLOAKED = 14;
        private const uint GA_ROOT = 2;
        private const uint PW_RENDERFULLCONTENT = 0x00000002;

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(POINT point);

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

        private static readonly HashSet<string> ShellClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Progman",
            "WorkerW",
            "Shell_TrayWnd",
            "Shell_SecondaryTrayWnd",
            "Windows.UI.Core.CoreWindow",
            "ApplicationFrameInputSinkWindow"
        };

        public static List<WindowSummary> EnumCapturableWindows(IntPtr excludeHwnd)
        {
            List<WindowSummary> list = new List<WindowSummary>();
            int myPid = Process.GetCurrentProcess().Id;

            EnumWindows(delegate(IntPtr hwnd, IntPtr lParam)
            {
                try
                {
                    if (hwnd == IntPtr.Zero || hwnd == excludeHwnd) return true;
                    if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;

                    int cloaked = 0;
                    int hrCloak = DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out cloaked, Marshal.SizeOf(typeof(int)));
                    if (hrCloak == 0 && cloaked != 0) return true;

                    uint pidU;
                    GetWindowThreadProcessId(hwnd, out pidU);
                    int pid = (int)pidU;
                    if (pid == myPid) return true;

                    StringBuilder clsSb = new StringBuilder(256);
                    GetClassName(hwnd, clsSb, clsSb.Capacity);
                    string cls = clsSb.ToString();
                    if (ShellClasses.Contains(cls)) return true;

                    RECT rect = GetBestWindowRect(hwnd);
                    int w = rect.Right - rect.Left;
                    int h = rect.Bottom - rect.Top;
                    if (w < 24 || h < 16) return true;

                    StringBuilder titleSb = new StringBuilder(512);
                    GetWindowText(hwnd, titleSb, titleSb.Capacity);
                    string title = titleSb.ToString().Trim();

                    int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
                    bool isLayered = (exStyle & WS_EX_LAYERED) != 0;
                    bool isTopMost = (exStyle & WS_EX_TOPMOST) != 0;

                    // Keep layered/topmost windows even if title is empty (e.g., Dynamic Island / floating HUD)
                    if (string.IsNullOrEmpty(title) && !isLayered && !isTopMost)
                    {
                        return true;
                    }

                    string procName = "unknown";
                    try
                    {
                        using (Process p = Process.GetProcessById(pid))
                        {
                            procName = p.ProcessName;
                        }
                    }
                    catch
                    {
                    }

                    double dpiScale = ReadDpiScale(hwnd);
                    WindowSummary ws = new WindowSummary();
                    ws.Hwnd = hwnd;
                    ws.Title = string.IsNullOrEmpty(title) ? ("<" + procName + " 悬浮窗>") : title;
                    ws.ProcessName = procName;
                    ws.ProcessId = pid;
                    ws.ClassName = cls;
                    ws.LeftPx = rect.Left;
                    ws.TopPx = rect.Top;
                    ws.WidthPx = w;
                    ws.HeightPx = h;
                    ws.DpiScale = dpiScale;
                    ws.WidthDip = Math.Max(1, (int)Math.Round(w / dpiScale));
                    ws.HeightDip = Math.Max(1, (int)Math.Round(h / dpiScale));
                    ws.IsLayered = isLayered;
                    ws.IsTopMost = isTopMost;
                    list.Add(ws);
                }
                catch
                {
                }
                return true;
            }, IntPtr.Zero);

            list.Sort(delegate(WindowSummary a, WindowSummary b)
            {
                if (a.IsLayered != b.IsLayered) return b.IsLayered.CompareTo(a.IsLayered);
                int byProc = string.Compare(a.ProcessName, b.ProcessName, StringComparison.OrdinalIgnoreCase);
                if (byProc != 0) return byProc;
                return string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase);
            });

            return list;
        }

        public static IntPtr GetWindowAtCursorRoot()
        {
            POINT pt;
            if (!GetCursorPos(out pt)) return IntPtr.Zero;
            IntPtr hit = WindowFromPoint(pt);
            if (hit == IntPtr.Zero) return IntPtr.Zero;
            IntPtr root = GetAncestor(hit, GA_ROOT);
            return root != IntPtr.Zero ? root : hit;
        }

        public static byte[] CaptureWindowToJson(IntPtr hwnd, Window hostWindow, out string summaryMsg)
        {
            summaryMsg = "";
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
            {
                throw new InvalidOperationException("目标窗口无效或已关闭");
            }

            WindowState prevState = WindowState.Normal;
            bool minimizedHost = false;
            if (hostWindow != null)
            {
                prevState = hostWindow.WindowState;
                if (prevState != WindowState.Minimized)
                {
                    hostWindow.WindowState = WindowState.Minimized;
                    minimizedHost = true;
                    Thread.Sleep(180);
                }
            }

            try
            {
                uint pidU;
                GetWindowThreadProcessId(hwnd, out pidU);
                int pid = (int)pidU;
                string procName = "unknown";
                try
                {
                    using (Process p = Process.GetProcessById(pid))
                    {
                        procName = p.ProcessName;
                    }
                }
                catch
                {
                }

                StringBuilder clsSb = new StringBuilder(256);
                GetClassName(hwnd, clsSb, clsSb.Capacity);
                string cls = clsSb.ToString();

                StringBuilder titleSb = new StringBuilder(512);
                GetWindowText(hwnd, titleSb, titleSb.Capacity);
                string title = titleSb.ToString().Trim();
                if (string.IsNullOrEmpty(title)) title = "<" + procName + " 悬浮窗>";

                int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
                bool isLayered = (exStyle & WS_EX_LAYERED) != 0;
                bool isTopMost = (exStyle & WS_EX_TOPMOST) != 0;

                if (!isLayered && !isTopMost)
                {
                    try
                    {
                        SetForegroundWindow(hwnd);
                        Thread.Sleep(120);
                    }
                    catch
                    {
                    }
                }

                RECT rect = GetBestWindowRect(hwnd);
                int w = rect.Right - rect.Left;
                int h = rect.Bottom - rect.Top;
                if (w <= 0 || h <= 0)
                {
                    throw new InvalidOperationException("目标窗口尺寸无效");
                }

                double dpiScale = ReadDpiScale(hwnd);
                Bitmap bmp = CaptureBitmap(hwnd, rect, w, h, isLayered);
                string dataUrl;
                using (bmp)
                {
                    dataUrl = EncodePngDataUrl(bmp);
                }

                bool truncated;
                List<UiControlNode> controls = ExtractUiaControlsWithTimeout(hwnd, rect, dpiScale, 1500, out truncated);

                NativeCapturePayload payload = new NativeCapturePayload();
                payload.source = "window";
                payload.title = title;
                payload.processName = procName;
                payload.className = cls;
                payload.capturedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                payload.dpiScale = Math.Round(dpiScale, 3);
                payload.widthPx = w;
                payload.heightPx = h;
                payload.widthDip = Math.Max(1, (int)Math.Round(w / dpiScale));
                payload.heightDip = Math.Max(1, (int)Math.Round(h / dpiScale));
                payload.isLayered = isLayered;
                payload.uiaTruncated = truncated;
                payload.imageDataUrl = dataUrl;
                payload.controls = controls;

                summaryMsg = string.Format("已抓取 [{0}] {1} · {2}×{3} dip ({4}×{5} px @ {6:0.##}x) · UIA 控件 {7} 个{8}",
                    procName, title, payload.widthDip, payload.heightDip, w, h, dpiScale, controls.Count, truncated ? " (已截断)" : "");
                return SerializePayload(payload);
            }
            finally
            {
                if (minimizedHost && hostWindow != null)
                {
                    hostWindow.WindowState = prevState;
                    hostWindow.Activate();
                }
            }
        }

        public static byte[] CaptureWindowPngByPidOrTitle(int pid, string windowTitle, IntPtr excludeHwnd)
        {
            try
            {
                List<WindowSummary> wins = EnumCapturableWindows(excludeHwnd);
                if (wins == null || wins.Count == 0) return null;

                string titleClean = (windowTitle ?? "").Trim();
                WindowSummary chosen = null;

                if (pid > 0)
                {
                    List<WindowSummary> samePid = new List<WindowSummary>();
                    for (int i = 0; i < wins.Count; i++)
                    {
                        if (wins[i].ProcessId == pid) samePid.Add(wins[i]);
                    }
                    if (samePid.Count == 1)
                    {
                        chosen = samePid[0];
                    }
                    else if (samePid.Count > 1)
                    {
                        long bestArea = -1;
                        for (int j = 0; j < samePid.Count; j++)
                        {
                            WindowSummary ws = samePid[j];
                            if (!string.IsNullOrEmpty(titleClean) &&
                                string.Equals(ws.Title, titleClean, StringComparison.OrdinalIgnoreCase))
                            {
                                chosen = ws;
                                break;
                            }
                        }
                        if (chosen == null && !string.IsNullOrEmpty(titleClean))
                        {
                            for (int k = 0; k < samePid.Count; k++)
                            {
                                WindowSummary ws = samePid[k];
                                if ((ws.Title ?? "").IndexOf(titleClean, StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    chosen = ws;
                                    break;
                                }
                            }
                        }
                        if (chosen == null)
                        {
                            for (int m = 0; m < samePid.Count; m++)
                            {
                                WindowSummary ws = samePid[m];
                                long area = (long)ws.WidthPx * (long)ws.HeightPx;
                                if (area > bestArea)
                                {
                                    bestArea = area;
                                    chosen = ws;
                                }
                            }
                        }
                    }
                }

                if (chosen == null && !string.IsNullOrEmpty(titleClean))
                {
                    for (int i = 0; i < wins.Count; i++)
                    {
                        if (string.Equals(wins[i].Title, titleClean, StringComparison.OrdinalIgnoreCase))
                        {
                            chosen = wins[i];
                            break;
                        }
                    }
                }

                if (chosen == null || chosen.Hwnd == IntPtr.Zero || !IsWindow(chosen.Hwnd)) return null;

                RECT rect = GetBestWindowRect(chosen.Hwnd);
                int w = rect.Right - rect.Left;
                int h = rect.Bottom - rect.Top;
                if (w <= 0 || h <= 0) return null;

                using (Bitmap bmp = CaptureBitmapPreferPrintWindow(chosen.Hwnd, rect, w, h, chosen.IsLayered))
                using (MemoryStream ms = new MemoryStream())
                {
                    bmp.Save(ms, ImageFormat.Png);
                    return ms.ToArray();
                }
            }
            catch
            {
                return null;
            }
        }

        private static Bitmap CaptureBitmapPreferPrintWindow(IntPtr hwnd, RECT rect, int w, int h, bool isLayered)
        {
            if (isLayered)
            {
                return CaptureBitmap(hwnd, rect, w, h, true);
            }
            Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            bool okPrint = false;
            using (Graphics g = Graphics.FromImage(bmp))
            {
                try
                {
                    IntPtr hdc = g.GetHdc();
                    try
                    {
                        okPrint = PrintWindow(hwnd, hdc, PW_RENDERFULLCONTENT);
                    }
                    finally
                    {
                        g.ReleaseHdc(hdc);
                    }
                }
                catch
                {
                    okPrint = false;
                }
            }
            if (!okPrint || IsBitmapAlmostEmpty(bmp))
            {
                bmp.Dispose();
                return CaptureBitmap(hwnd, rect, w, h, false);
            }
            return bmp;
        }

        public static byte[] BuildFromBitmapToJson(Bitmap bmp, string sourceTitle, out string summaryMsg)
        {
            if (bmp == null) throw new ArgumentNullException("bmp");
            NativeCapturePayload payload = new NativeCapturePayload();
            payload.source = "image";
            payload.title = string.IsNullOrEmpty(sourceTitle) ? "导入截图" : sourceTitle;
            payload.processName = "image";
            payload.className = "Bitmap";
            payload.capturedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            payload.dpiScale = 1.0;
            payload.widthPx = bmp.Width;
            payload.heightPx = bmp.Height;
            payload.widthDip = bmp.Width;
            payload.heightDip = bmp.Height;
            payload.isLayered = false;
            payload.uiaTruncated = false;
            payload.imageDataUrl = EncodePngDataUrl(bmp);
            payload.controls = new List<UiControlNode>();

            summaryMsg = string.Format("已导入截图「{0}」· {1}×{2} px（可使用「自由框选」标注任意区域）",
                payload.title, bmp.Width, bmp.Height);
            return SerializePayload(payload);
        }

        private static byte[] SerializePayload(NativeCapturePayload payload)
        {
            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = 64 * 1024 * 1024;
            string json = ser.Serialize(payload);
            return Encoding.UTF8.GetBytes(json);
        }

        private static string EncodePngDataUrl(Bitmap bmp)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                return "data:image/png;base64," + Convert.ToBase64String(ms.ToArray());
            }
        }

        private static Bitmap CaptureBitmap(IntPtr hwnd, RECT rect, int w, int h, bool isLayered)
        {
            Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                try
                {
                    // CopyFromScreen preserves DWM glass/transparency for WS_EX_LAYERED windows like Loom Dynamic Island
                    g.CopyFromScreen(rect.Left, rect.Top, 0, 0, new System.Drawing.Size(w, h), CopyPixelOperation.SourceCopy);
                    if (!isLayered && IsBitmapAlmostEmpty(bmp))
                    {
                        IntPtr hdc = g.GetHdc();
                        try
                        {
                            PrintWindow(hwnd, hdc, PW_RENDERFULLCONTENT);
                        }
                        finally
                        {
                            g.ReleaseHdc(hdc);
                        }
                    }
                }
                catch
                {
                    IntPtr hdc = g.GetHdc();
                    try
                    {
                        PrintWindow(hwnd, hdc, PW_RENDERFULLCONTENT);
                    }
                    finally
                    {
                        g.ReleaseHdc(hdc);
                    }
                }
            }
            return bmp;
        }

        private static bool IsBitmapAlmostEmpty(Bitmap bmp)
        {
            int stepX = Math.Max(1, bmp.Width / 8);
            int stepY = Math.Max(1, bmp.Height / 8);
            int nonZero = 0;
            for (int y = stepY / 2; y < bmp.Height; y += stepY)
            {
                for (int x = stepX / 2; x < bmp.Width; x += stepX)
                {
                    Color c = bmp.GetPixel(x, y);
                    if (c.R > 2 || c.G > 2 || c.B > 2) nonZero++;
                    if (nonZero >= 2) return false;
                }
            }
            return true;
        }

        private static RECT GetBestWindowRect(IntPtr hwnd)
        {
            RECT rect;
            int hr = DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out rect, Marshal.SizeOf(typeof(RECT)));
            if (hr == 0 && (rect.Right - rect.Left) > 0 && (rect.Bottom - rect.Top) > 0)
            {
                return rect;
            }
            GetWindowRect(hwnd, out rect);
            return rect;
        }

        private static double ReadDpiScale(IntPtr hwnd)
        {
            try
            {
                uint dpi = GetDpiForWindow(hwnd);
                if (dpi >= 72 && dpi <= 480) return dpi / 96.0;
            }
            catch
            {
            }
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                {
                    if (g.DpiX >= 72 && g.DpiX <= 480) return g.DpiX / 96.0;
                }
            }
            catch
            {
            }
            return 1.0;
        }

        private sealed class UiaQueueItem
        {
            public AutomationElement Element;
            public int ParentId;
            public int Depth;
        }

        private static List<UiControlNode> ExtractUiaControlsWithTimeout(
            IntPtr hwnd,
            RECT winRect,
            double dpiScale,
            int timeoutMs,
            out bool truncated)
        {
            List<UiControlNode> result = new List<UiControlNode>();
            bool localTruncated = false;
            int winW = winRect.Right - winRect.Left;
            int winH = winRect.Bottom - winRect.Top;

            Thread worker = new Thread(delegate()
            {
                try
                {
                    AutomationElement root = AutomationElement.FromHandle(hwnd);
                    if (root == null) return;

                    TreeWalker walker = TreeWalker.ControlViewWalker;
                    Queue<UiaQueueItem> q = new Queue<UiaQueueItem>();
                    q.Enqueue(new UiaQueueItem { Element = root, ParentId = 0, Depth = 0 });

                    int nextId = 1;
                    int maxDepth = 12;
                    int maxNodes = 260;

                    while (q.Count > 0)
                    {
                        if (result.Count >= maxNodes)
                        {
                            localTruncated = true;
                            break;
                        }
                        UiaQueueItem item = q.Dequeue();
                        AutomationElement el = item.Element;
                        if (el == null) continue;

                        int myId = 0;
                        try
                        {
                            if (!el.Current.IsOffscreen)
                            {
                                Rect br = el.Current.BoundingRectangle;
                                if (!br.IsEmpty && !double.IsInfinity(br.Width) && !double.IsInfinity(br.Height) &&
                                    br.Width >= 4 && br.Height >= 4)
                                {
                                    double lx = br.Left - winRect.Left;
                                    double ly = br.Top - winRect.Top;
                                    double rx = lx + br.Width;
                                    double ry = ly + br.Height;

                                    if (rx > 0 && ry > 0 && lx < winW && ly < winH)
                                    {
                                        int cx = Math.Max(0, (int)Math.Round(lx));
                                        int cy = Math.Max(0, (int)Math.Round(ly));
                                        int cw = Math.Min(winW, (int)Math.Round(rx)) - cx;
                                        int ch = Math.Min(winH, (int)Math.Round(ry)) - cy;
                                        if (cw >= 4 && ch >= 4)
                                        {
                                            myId = nextId++;
                                            string ctrlType = "";
                                            try
                                            {
                                                ControlType ct = el.Current.ControlType;
                                                ctrlType = ct != null ? ct.ProgrammaticName.Replace("ControlType.", "") : "";
                                            }
                                            catch
                                            {
                                            }

                                            string clsName = "";
                                            string autoId = "";
                                            string name = "";
                                            try { clsName = el.Current.ClassName ?? ""; } catch { }
                                            try { autoId = el.Current.AutomationId ?? ""; } catch { }
                                            try { name = el.Current.Name ?? ""; } catch { }
                                            if (name.Length > 120) name = name.Substring(0, 120);

                                            UiControlNode node = new UiControlNode();
                                            node.id = myId;
                                            node.parentId = item.ParentId;
                                            node.controlType = ctrlType;
                                            node.className = clsName;
                                            node.automationId = autoId;
                                            node.name = name;
                                            node.x = cx;
                                            node.y = cy;
                                            node.w = cw;
                                            node.h = ch;
                                            node.dipX = (int)Math.Round(cx / dpiScale);
                                            node.dipY = (int)Math.Round(cy / dpiScale);
                                            node.dipW = Math.Max(1, (int)Math.Round(cw / dpiScale));
                                            node.dipH = Math.Max(1, (int)Math.Round(ch / dpiScale));
                                            node.depth = item.Depth;
                                            result.Add(node);
                                        }
                                    }
                                }
                            }
                        }
                        catch
                        {
                        }

                        if (item.Depth >= maxDepth) continue;

                        try
                        {
                            AutomationElement child = walker.GetFirstChild(el);
                            int siblings = 0;
                            while (child != null && siblings < 120)
                            {
                                q.Enqueue(new UiaQueueItem
                                {
                                    Element = child,
                                    ParentId = myId > 0 ? myId : item.ParentId,
                                    Depth = item.Depth + 1
                                });
                                child = walker.GetNextSibling(child);
                                siblings++;
                            }
                        }
                        catch
                        {
                        }
                    }
                }
                catch
                {
                }
            });

            worker.IsBackground = true;
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
            bool finished = worker.Join(timeoutMs);
            if (!finished)
            {
                localTruncated = true;
                try { worker.Abort(); } catch { }
            }

            truncated = localTruncated;
            return new List<UiControlNode>(result);
        }

        public static IntPtr GetHwnd(Window window)
        {
            if (window == null) return IntPtr.Zero;
            return new WindowInteropHelper(window).Handle;
        }
    }
}
