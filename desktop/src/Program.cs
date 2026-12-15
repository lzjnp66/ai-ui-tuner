using System;
using System.IO;
using System.Net;
using System.Text;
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

            using (StaticServer server = new StaticServer(demoDir))
            {
                using (WebClient wc = new WebClient())
                {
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
                }

                // Raw TCP traversal test -> must reject with 403 (WebRequest/Uri normalizes ../ client-side)
                using (System.Net.Sockets.TcpClient tcp = new System.Net.Sockets.TcpClient("127.0.0.1", server.Port))
                {
                    System.Net.Sockets.NetworkStream ns = tcp.GetStream();
                    byte[] reqBytes = Encoding.ASCII.GetBytes("GET /../core/ai-ui-tuner.js HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n");
                    ns.Write(reqBytes, 0, reqBytes.Length);
                    ns.Flush();
                    using (StreamReader sr = new StreamReader(ns, Encoding.ASCII))
                    {
                        string statusLine = sr.ReadLine() ?? "";
                        if (!statusLine.Contains("403"))
                        {
                            Console.Error.WriteLine("SELF_TEST_FAIL: expected 403 on traversal, got " + statusLine);
                            return 7;
                        }
                    }
                }
            }

            Console.WriteLine("SELF_TEST_OK");
            return 0;
        }
    }
}
