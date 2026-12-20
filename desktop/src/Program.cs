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
                !sAuto.Contains("/__ai_ui_tuner_home/") ||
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

                        // v1.4.0 Home virtual routes
                        string homeHtml = wc.DownloadString(server.HomeUrl);
                        if (!homeHtml.Contains("__AI_UI_TUNER_HOME_MODE__"))
                        {
                            Console.Error.WriteLine("SELF_TEST_FAIL: home.html marker missing");
                            return 22;
                        }
                        string homeState = wc.DownloadString(server.BaseUrl + "/__ai_ui_tuner_home/state.json");
                        if (!homeState.Contains("recent") || !homeState.Contains("clipboardHasImage"))
                        {
                            Console.Error.WriteLine("SELF_TEST_FAIL: home state.json mismatch: " + homeState);
                            return 23;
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

            // Test BridgeInjector mount / preserve user edits / legacy csproj / zero-residue unmount across 5 frameworks
            string injCode = RunBridgeInjectorSelfTest(udf);
            if (injCode != null)
            {
                Console.Error.WriteLine("SELF_TEST_FAIL: " + injCode);
                return 21;
            }

            // v1.4.0 ImageFile detection & UserPrefsStore roundtrip/dedup/cap
            string v14Err = RunV14SelfTest(udf);
            if (v14Err != null)
            {
                Console.Error.WriteLine("SELF_TEST_FAIL: " + v14Err);
                return 24;
            }

            Console.WriteLine("SELF_TEST_OK windows=" + wins.Count);
            return 0;
        }

        private static string RunV14SelfTest(string udf)
        {
            string dir = Path.Combine(udf, "v14-selftest-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(dir);
                string imgPath = Path.Combine(dir, "sample.png");
                using (Bitmap b = new Bitmap(8, 8))
                {
                    b.Save(imgPath, System.Drawing.Imaging.ImageFormat.Png);
                }
                DetectedProject imgProj = ProjectDetector.Detect(imgPath);
                if (imgProj.Mode != ProjectMode.ImageFile) return "expected ImageFile for sample.png, got " + imgProj.Mode;

                UserPrefsData prefs = new UserPrefsData();
                prefs.ProMode = true;
                for (int i = 1; i <= 7; i++)
                {
                    UserPrefsStore.RecordRecent(prefs, "folder", "proj" + i, @"C:\tmp\proj" + i);
                }
                UserPrefsStore.RecordRecent(prefs, "folder", "proj3-again", @"C:\tmp\proj3");
                if (prefs.Recent.Count != 5) return "expected Recent capped at 5, got " + prefs.Recent.Count;
                if (prefs.Recent[0].Title != "proj3-again") return "expected deduped item promoted to top";
                UserPrefsStore.Save(prefs, dir);
                UserPrefsData loaded = UserPrefsStore.Load(dir);
                if (!loaded.ProMode || loaded.Recent.Count != 5 || loaded.Recent[0].Title != "proj3-again")
                {
                    return "UserPrefsStore roundtrip mismatch";
                }
                return null;
            }
            catch (Exception ex)
            {
                return "v14 self-test exception: " + ex.Message;
            }
            finally
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            }
        }

        private static string RunBridgeInjectorSelfTest(string udf)
        {
            string root = Path.Combine(udf, "bridge-inj-" + Guid.NewGuid().ToString("N"));
            try
            {
                // 1) Pure-code WPF (Content = ..., no InitializeComponent)
                string wpfDir = Path.Combine(root, "wpf-code");
                Directory.CreateDirectory(Path.Combine(wpfDir, "src"));
                string wpfFile = Path.Combine(wpfDir, "src", "MyIslandWindow.cs");
                File.WriteAllText(wpfFile,
                    "using System.Windows;\r\npublic class MyIslandWindow : Window {\r\n  public MyIslandWindow() {\r\n    var dummy = new System.Windows.Controls.Button {\r\n      Content = \"×\",\r\n    };\r\n    Content = null;\r\n  }\r\n}\r\n",
                    new UTF8Encoding(true));
                BridgeInspectionResult wpfIns = BridgeInjector.InspectProject(wpfDir);
                if (wpfIns.Framework != BridgeFramework.Wpf || wpfIns.Candidates.Count == 0) return "wpf detect failed";
                if (wpfIns.Candidates[0].AnchorPreview != "Content = null;") return "wpf anchor matched initializer: " + wpfIns.Candidates[0].AnchorPreview;
                BridgeOperationResult wpfMount = BridgeInjector.Mount(wpfIns, wpfIns.Candidates[0]);
                if (!wpfMount.Ok) return "wpf mount failed: " + wpfMount.Summary;
                // Simulate user editing the source file while mounted
                string wpfAfterEdit = File.ReadAllText(wpfFile, Encoding.UTF8) + "// USER_EDIT_KEPT\r\n";
                File.WriteAllText(wpfFile, wpfAfterEdit, new UTF8Encoding(true));
                BridgeOperationResult wpfUn = BridgeInjector.Unmount(wpfDir);
                if (!wpfUn.Ok) return "wpf unmount failed: " + wpfUn.Summary;
                byte[] wpfRaw = File.ReadAllBytes(wpfFile);
                if (!(wpfRaw.Length >= 3 && wpfRaw[0] == 0xEF && wpfRaw[1] == 0xBB && wpfRaw[2] == 0xBF)) return "wpf BOM lost";
                string wpfFinal = Encoding.UTF8.GetString(wpfRaw, 3, wpfRaw.Length - 3);
                if (!wpfFinal.Contains("USER_EDIT_KEPT")) return "wpf user edit overwritten";
                if (!wpfFinal.Contains("\r\n")) return "wpf CRLF lost";
                if (BridgeInjector.ScanResidue(wpfDir).Count != 0) return "wpf residue found";

                // 2) Legacy non-SDK WinForms .csproj
                string wfDir = Path.Combine(root, "wf-legacy");
                Directory.CreateDirectory(wfDir);
                string wfProj = Path.Combine(wfDir, "LegacyApp.csproj");
                File.WriteAllText(wfProj,
                    "<Project ToolsVersion=\"15.0\">\n  <ItemGroup>\n    <Compile Include=\"MainForm.cs\" />\n  </ItemGroup>\n</Project>\n",
                    new UTF8Encoding(false));
                string wfForm = Path.Combine(wfDir, "MainForm.cs");
                File.WriteAllText(wfForm,
                    "using System.Windows.Forms;\npublic class MainForm : Form {\n  public MainForm() {\n    InitializeComponent();\n  }\n}\n",
                    new UTF8Encoding(false));
                BridgeInspectionResult wfIns = BridgeInjector.InspectProject(wfDir);
                if (wfIns.Framework != BridgeFramework.WinForms || !wfIns.HasLegacyCsproj || wfIns.Candidates.Count == 0) return "winforms legacy detect failed";
                if (!BridgeInjector.Mount(wfIns, wfIns.Candidates[0]).Ok) return "winforms mount failed";
                if (!File.ReadAllText(wfProj).Contains("AiUiTunerWinFormsBridge.cs")) return "winforms csproj not patched";
                if (!BridgeInjector.Unmount(wfDir).Ok) return "winforms unmount failed";
                if (File.ReadAllText(wfProj).Contains("AiUiTunerWinFormsBridge.cs")) return "winforms csproj not cleaned";
                if (File.ReadAllText(wfForm).Contains("\r\n")) return "winforms LF changed to CRLF";
                if (BridgeInjector.ScanResidue(wfDir).Count != 0) return "winforms residue found";

                // 3) WinUI 3
                string ui3Dir = Path.Combine(root, "winui3-app");
                Directory.CreateDirectory(ui3Dir);
                File.WriteAllText(Path.Combine(ui3Dir, "App.csproj"),
                    "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><UseWinUI>true</UseWinUI></PropertyGroup></Project>\n",
                    Encoding.UTF8);
                File.WriteAllText(Path.Combine(ui3Dir, "MainWindow.cs"),
                    "using Microsoft.UI.Xaml;\npublic sealed class MainWindow : Window {\n  public MainWindow() {\n    this.InitializeComponent();\n  }\n}\n",
                    Encoding.UTF8);
                BridgeInspectionResult ui3Ins = BridgeInjector.InspectProject(ui3Dir);
                if (ui3Ins.Framework != BridgeFramework.WinUi3 || ui3Ins.Candidates.Count == 0) return "winui3 detect failed";
                if (!BridgeInjector.Mount(ui3Ins, ui3Ins.Candidates[0]).Ok) return "winui3 mount failed";
                if (!BridgeInjector.Unmount(ui3Dir).Ok) return "winui3 unmount failed";
                if (BridgeInjector.ScanResidue(ui3Dir).Count != 0) return "winui3 residue found";

                // 4) PyQt
                string qtDir = Path.Combine(root, "pyqt-app");
                Directory.CreateDirectory(qtDir);
                string qtFile = Path.Combine(qtDir, "main.py");
                File.WriteAllText(qtFile,
                    "from PyQt6.QtWidgets import QMainWindow\nwin = QMainWindow()\nwin.show()\n",
                    new UTF8Encoding(false));
                BridgeInspectionResult qtIns = BridgeInjector.InspectProject(qtDir);
                if (qtIns.Framework != BridgeFramework.PyQtPySide || qtIns.Candidates.Count == 0) return "pyqt detect failed";
                if (!BridgeInjector.Mount(qtIns, qtIns.Candidates[0]).Ok) return "pyqt mount failed";
                // Delete manifest to ensure fallback full-tree scan still cleans up
                File.Delete(qtIns.ManifestPath);
                if (!BridgeInjector.Unmount(qtDir).Ok) return "pyqt unmount without manifest failed";
                if (BridgeInjector.ScanResidue(qtDir).Count != 0) return "pyqt residue found";

                // 5) Tkinter
                string tkDir = Path.Combine(root, "tk-app");
                Directory.CreateDirectory(tkDir);
                string tkFile = Path.Combine(tkDir, "app.py");
                File.WriteAllText(tkFile,
                    "import tkinter as tk\nroot = tk.Tk()\nroot.mainloop()\n",
                    new UTF8Encoding(false));
                BridgeInspectionResult tkIns = BridgeInjector.InspectProject(tkDir);
                if (tkIns.Framework != BridgeFramework.Tkinter || tkIns.Candidates.Count == 0) return "tkinter detect failed";
                if (!BridgeInjector.Mount(tkIns, tkIns.Candidates[0]).Ok) return "tkinter mount failed";
                File.AppendAllText(tkFile, "# USER_PY_EDIT\n", new UTF8Encoding(false));
                if (!BridgeInjector.Unmount(tkDir).Ok) return "tkinter unmount failed";
                if (!File.ReadAllText(tkFile).Contains("# USER_PY_EDIT")) return "tkinter user edit lost";
                if (BridgeInjector.ScanResidue(tkDir).Count != 0) return "tkinter residue found";

                return null;
            }
            catch (Exception ex)
            {
                return "BridgeInjector exception: " + ex.Message;
            }
            finally
            {
                try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
            }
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
