using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Windows;

namespace AiUiTuner
{
    internal static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (args != null && args.Length > 0 && args[0] == "--self-test")
            {
                return RunSelfTest();
            }

            if (args != null && args.Length > 0 && args[0] == "--smoke-webview")
            {
                string target = args.Length > 1 ? args[1] : null;
                return RunWebViewSmoke(target);
            }

            string initialTarget = (args != null && args.Length > 0) ? args[0] : null;
            Application app = new Application();
            app.Run(new MainWindow(initialTarget));
            return 0;
        }

        private static int RunWebViewSmoke(string target)
        {
            bool smokeOk = false;
            string smokeMsg = "Did not complete";
            Application app = new Application();
            MainWindow win = new MainWindow(target, delegate(bool ok, string msg)
            {
                smokeOk = ok;
                smokeMsg = msg;
            });
            app.Run(win);
            if (smokeOk)
            {
                Console.WriteLine("WEBVIEW_SMOKE_OK " + smokeMsg);
                return 0;
            }
            Console.Error.WriteLine("WEBVIEW_SMOKE_FAIL " + smokeMsg);
            return 1;
        }

        private static int RunSelfTest()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string demoDir = Path.Combine(baseDir, "demo");
            if (!Directory.Exists(demoDir))
            {
                demoDir = Path.GetFullPath(Path.Combine(baseDir, "..", "..", "demo"));
            }

            if (!Directory.Exists(demoDir) || !File.Exists(Path.Combine(demoDir, "index.html")))
            {
                Console.Error.WriteLine("SELF_TEST_FAIL: missing demo/index.html at " + demoDir);
                return 1;
            }

            string udf = MainWindow.ResolveUserDataFolder();
            if (string.IsNullOrEmpty(udf) || !Directory.Exists(udf))
            {
                Console.Error.WriteLine("SELF_TEST_FAIL: ResolveUserDataFolder failed");
                return 8;
            }

            DetectedProject demoProj = ProjectDetector.Detect(demoDir);
            if (demoProj.Mode != ProjectMode.StaticDir)
            {
                Console.Error.WriteLine("SELF_TEST_FAIL: expected StaticDir for demo/, got " + demoProj.Mode);
                return 2;
            }

            string htmlFile = Path.Combine(demoDir, "index.html");
            DetectedProject fileProj = ProjectDetector.Detect(htmlFile);
            if (fileProj.Mode != ProjectMode.HtmlFile)
            {
                Console.Error.WriteLine("SELF_TEST_FAIL: expected HtmlFile for demo/index.html");
                return 3;
            }

            string loomRepo = @"e:\workspace\penguin-wall2";
            if (Directory.Exists(loomRepo))
            {
                DetectedProject loomProj = ProjectDetector.Detect(loomRepo);
                if (loomProj.Mode != ProjectMode.StaticDir || !loomProj.RootDir.EndsWith("ui", StringComparison.OrdinalIgnoreCase))
                {
                    Console.Error.WriteLine("SELF_TEST_FAIL: expected StaticDir->ui for penguin-wall2, got " + loomProj.Mode + " " + loomProj.RootDir);
                    return 9;
                }
            }

            // Test multi-ecosystem ProjectDetector (pnpm preview + Python Streamlit)
            string tempRoot = Path.Combine(udf, "selftest-" + Guid.NewGuid().ToString("N"));
            try
            {
                string pnpmDir = Path.Combine(tempRoot, "pnpm-app");
                Directory.CreateDirectory(pnpmDir);
                Directory.CreateDirectory(Path.Combine(pnpmDir, "node_modules"));
                File.WriteAllText(Path.Combine(pnpmDir, "pnpm-lock.yaml"), "lockfileVersion: 6.0\n", Encoding.UTF8);
                File.WriteAllText(Path.Combine(pnpmDir, "package.json"), "{\"scripts\":{\"preview\":\"vite preview\"}}", Encoding.UTF8);
                DetectedProject pnpmProj = ProjectDetector.Detect(pnpmDir);
                if (pnpmProj.Mode != ProjectMode.DevServer || pnpmProj.StartCommand != "pnpm run preview")
                {
                    Console.Error.WriteLine("SELF_TEST_FAIL: pnpm detect mismatch: " + pnpmProj.Mode + " " + pnpmProj.StartCommand);
                    return 10;
                }

                string pyDir = Path.Combine(tempRoot, "st-app");
                Directory.CreateDirectory(pyDir);
                File.WriteAllText(Path.Combine(pyDir, "app.py"), "import streamlit as st\nst.title('hi')\n", Encoding.UTF8);
                DetectedProject pyProj = ProjectDetector.Detect(pyDir);
                if (pyProj.Mode != ProjectMode.PythonApp || !pyProj.StartCommand.Contains("streamlit run"))
                {
                    Console.Error.WriteLine("SELF_TEST_FAIL: python detect mismatch: " + pyProj.Mode + " " + pyProj.StartCommand);
                    return 11;
                }
            }
            finally
            {
                try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); } catch { }
            }

            // Test BridgeShims presets
            string sAuto = BridgeShims.BuildBootstrapScript("/*t*/", ShellPreset.AutoWeb);
            string sElec = BridgeShims.BuildBootstrapScript("/*t*/", ShellPreset.Electron);
            string sTauri = BridgeShims.BuildBootstrapScript("/*t*/", ShellPreset.Tauri);
            string sExt = BridgeShims.BuildBootstrapScript("/*t*/", ShellPreset.ChromeExtension);
            string sMp = BridgeShims.BuildBootstrapScript("/*t*/", ShellPreset.MiniProgram);
            if (!sAuto.Contains("__AI_UI_TUNER_SHIM_HINT__") ||
                !sAuto.Contains("/__ai_ui_tuner_live/") ||
                !sElec.Contains("window.electronAPI") ||
                !sTauri.Contains("window.__TAURI__") ||
                !sExt.Contains("baseChrome.storage") ||
                !sMp.Contains("window.wx"))
            {
                Console.Error.WriteLine("SELF_TEST_FAIL: BridgeShims preset content missing");
                return 12;
            }

            // Mock backend API server for reverse proxy test
            TcpListener mockApi = new TcpListener(IPAddress.Loopback, 0);
            mockApi.Start();
            int mockApiPort = ((IPEndPoint)mockApi.LocalEndpoint).Port;
            volatile_flag mockFlag = new volatile_flag { Running = true };
            Thread mockThread = new Thread(delegate()
            {
                while (mockFlag.Running)
                {
                    try
                    {
                        using (TcpClient c = mockApi.AcceptTcpClient())
                        {
                            c.ReceiveTimeout = 5000;
                            NetworkStream ns = c.GetStream();
                            MemoryStream ms = new MemoryStream();
                            byte[] buf = new byte[4096];
                            int hEnd = -1;
                            while (hEnd < 0)
                            {
                                int n = ns.Read(buf, 0, buf.Length);
                                if (n <= 0) break;
                                ms.Write(buf, 0, n);
                                byte[] arr = ms.GetBuffer();
                                int len = (int)ms.Length;
                                for (int i = 0; i <= len - 4; i++)
                                {
                                    if (arr[i] == 13 && arr[i + 1] == 10 && arr[i + 2] == 13 && arr[i + 3] == 10)
                                    {
                                        hEnd = i;
                                        break;
                                    }
                                }
                            }
                            byte[] all = ms.ToArray();
                            int cl = 0;
                            if (hEnd > 0)
                            {
                                string hdr = Encoding.ASCII.GetString(all, 0, hEnd);
                                string[] hLines = hdr.Split(new string[] { "\r\n" }, StringSplitOptions.None);
                                for (int li = 0; li < hLines.Length; li++)
                                {
                                    if (hLines[li].StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                                    {
                                        int.TryParse(hLines[li].Substring(15).Trim(), out cl);
                                    }
                                }
                                int gotBody = all.Length - (hEnd + 4);
                                while (gotBody < cl)
                                {
                                    int n2 = ns.Read(buf, 0, buf.Length);
                                    if (n2 <= 0) break;
                                    ms.Write(buf, 0, n2);
                                    gotBody += n2;
                                }
                            }
                            string req = Encoding.UTF8.GetString(ms.ToArray());
                            string respBody = req.Contains("hello-proxy") ? "{\"ok\":true,\"echo\":\"hello-proxy\"}" : "{\"ok\":false}";
                            byte[] b = Encoding.UTF8.GetBytes(respBody);
                            string h = "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: " + b.Length + "\r\nConnection: close\r\n\r\n";
                            byte[] hb = Encoding.ASCII.GetBytes(h);
                            ns.Write(hb, 0, hb.Length);
                            ns.Write(b, 0, b.Length);
                            ns.Flush();
                        }
                    }
                    catch
                    {
                        if (!mockFlag.Running) break;
                    }
                }
            });
            mockThread.IsBackground = true;
            mockThread.Start();

            try
            {
                using (StaticServer server = new StaticServer(demoDir))
                {
                    server.EnableSpaFallback = true;
                    server.ApiProxyPrefix = "/api";
                    server.ApiProxyTarget = "http://127.0.0.1:" + mockApiPort;

                    using (WebClient wc = new WebClient())
                    {
                        wc.Proxy = null;
                        wc.Encoding = Encoding.UTF8;
                        string html = wc.DownloadString(server.BaseUrl + "/index.html");
                        if (!html.Contains("AI UI Tuner"))
                        {
                            Console.Error.WriteLine("SELF_TEST_FAIL: demo/index.html body mismatch");
                            return 4;
                        }
                        string contentType = wc.ResponseHeaders["Content-Type"] ?? "";
                        if (!contentType.Contains("text/html"))
                        {
                            Console.Error.WriteLine("SELF_TEST_FAIL: bad content-type " + contentType);
                            return 5;
                        }

                        // SPA history fallback -> 200 index.html
                        string spaHtml = wc.DownloadString(server.BaseUrl + "/dashboard/settings");
                        if (!spaHtml.Contains("AI UI Tuner"))
                        {
                            Console.Error.WriteLine("SELF_TEST_FAIL: SPA fallback failed");
                            return 13;
                        }

                        // Reverse proxy POST /api/ping
                        wc.Headers[HttpRequestHeader.ContentType] = "application/json";
                        string proxyResp = wc.UploadString(server.BaseUrl + "/api/ping", "POST", "{\"msg\":\"hello-proxy\"}");
                        if (!proxyResp.Contains("hello-proxy"))
                        {
                            Console.Error.WriteLine("SELF_TEST_FAIL: API proxy echo mismatch: " + proxyResp);
                            return 14;
                        }

                        // Native window virtual route + Bitmap payload
                        string imgSummary;
                        byte[] payloadBytes;
                        using (Bitmap bmp = new Bitmap(80, 40))
                        {
                            payloadBytes = NativeWindowCapture.BuildFromBitmapToJson(bmp, "self-test-bmp", out imgSummary);
                        }
                        server.SetNativeCapturePayload(payloadBytes);
                        string nativeHtml = wc.DownloadString(server.NativeTunerUrl);
                        if (!nativeHtml.Contains("__AI_UI_TUNER_NATIVE_MODE__"))
                        {
                            Console.Error.WriteLine("SELF_TEST_FAIL: native-tuner.html marker missing");
                            return 15;
                        }
                        string nativeJson = wc.DownloadString(server.BaseUrl + "/__ai_ui_tuner_native/capture.json");
                        if (!nativeJson.Contains("self-test-bmp"))
                        {
                            Console.Error.WriteLine("SELF_TEST_FAIL: native capture.json mismatch");
                            return 16;
                        }

                        // Live Bridge virtual route + proxy pass-through
                        server.LiveBridgeTarget = "http://127.0.0.1:" + mockApiPort;
                        string liveHtml = wc.DownloadString(server.LiveTunerUrl);
                        if (!liveHtml.Contains("__AI_UI_TUNER_LIVE_MODE__"))
                        {
                            Console.Error.WriteLine("SELF_TEST_FAIL: live-tuner.html marker missing");
                            return 19;
                        }
                        string liveProxy = wc.DownloadString(server.BaseUrl + "/__ai_ui_tuner_live/bridge/info");
                        if (!liveProxy.Contains("\"ok\""))
                        {
                            Console.Error.WriteLine("SELF_TEST_FAIL: live bridge proxy mismatch: " + liveProxy);
                            return 20;
                        }
                    }

                    // Missing asset with extension must still return 404 (not SPA fallback)
                    int missingStatus = SendRawStatus(server.Port, "GET /nonexistent-script.js HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n");
                    if (missingStatus != 404)
                    {
                        Console.Error.WriteLine("SELF_TEST_FAIL: expected 404 on missing .js asset, got " + missingStatus);
                        return 17;
                    }

                    // Raw TCP traversal test -> must reject with 403
                    int traversalStatus = SendRawStatus(server.Port, "GET /../core/ai-ui-tuner.js HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n");
                    if (traversalStatus != 403)
                    {
                        Console.Error.WriteLine("SELF_TEST_FAIL: expected 403 on traversal, got " + traversalStatus);
                        return 7;
                    }
                }
            }
            finally
            {
                mockFlag.Running = false;
                try { mockApi.Stop(); } catch { }
            }

            // Verify native window enumeration does not throw
            List<WindowSummary> wins = NativeWindowCapture.EnumCapturableWindows(IntPtr.Zero);
            if (wins == null)
            {
                Console.Error.WriteLine("SELF_TEST_FAIL: EnumCapturableWindows returned null");
                return 18;
            }

            Console.WriteLine("SELF_TEST_OK windows=" + wins.Count);
            return 0;
        }

        private sealed class volatile_flag
        {
            public volatile bool Running;
        }

        private static int SendRawStatus(int port, string rawRequest)
        {
            using (TcpClient tcp = new TcpClient("127.0.0.1", port))
            {
                NetworkStream ns = tcp.GetStream();
                byte[] reqBytes = Encoding.ASCII.GetBytes(rawRequest);
                ns.Write(reqBytes, 0, reqBytes.Length);
                ns.Flush();
                using (StreamReader sr = new StreamReader(ns, Encoding.ASCII))
                {
                    string statusLine = sr.ReadLine() ?? "";
                    string[] parts = statusLine.Split(' ');
                    if (parts.Length >= 2)
                    {
                        int code;
                        if (int.TryParse(parts[1], out code)) return code;
                    }
                    return 0;
                }
            }
        }
    }
}
