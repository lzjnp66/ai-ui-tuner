using System;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AiUiTunerBridge;

internal static class WpfBridgeTestProgram
{
    [STAThread]
    public static int Main()
    {
        Exception failure = null;
        int exitCode = 0;

        Application app = new Application();
        Window win = new Window
        {
            Title = "BridgeTestWin",
            Width = 360,
            Height = 220,
            ShowInTaskbar = false,
            Left = -32000,
            Top = -32000,
            WindowStyle = WindowStyle.None
        };

        Border card = new Border
        {
            Name = "RootCard",
            CornerRadius = new CornerRadius(8),
            Opacity = 1.0,
            Padding = new Thickness(12),
            Background = new SolidColorBrush(Color.FromRgb(20, 30, 45))
        };
        StackPanel stack = new StackPanel();
        TextBlock title = new TextBlock
        {
            Name = "TitleTxt",
            Text = "原标题",
            FontSize = 14,
            Foreground = Brushes.White
        };
        Button btn = new Button
        {
            Name = "OkBtn",
            Content = "确定",
            Width = 90,
            Height = 32
        };
        stack.Children.Add(title);
        stack.Children.Add(btn);
        card.Child = stack;
        win.Content = card;

        AiUiTunerWpfBridge bridge = null;

        win.Loaded += delegate
        {
            try
            {
                bridge = AiUiTunerWpfBridge.Attach(win, 0);
                // Force an ephemeral free port? Attach(win, 0) binds 45821..45830
                int port = bridge.Port;
                Thread worker = new Thread(delegate()
                {
                    try
                    {
                        string baseUrl = "http://127.0.0.1:" + port;

                        string info = HttpGet(baseUrl + "/__tuner/info");
                        Assert(info.Contains("\"framework\":\"wpf\""), "info missing wpf: " + info);
                        Assert(info.Contains("ai-ui-tuner-live/1"), "info missing protocol: " + info);

                        string tree = HttpGet(baseUrl + "/__tuner/tree");
                        string cardId = ExtractNodeId(tree, "RootCard");
                        string titleId = ExtractNodeId(tree, "TitleTxt");
                        string btnId = ExtractNodeId(tree, "OkBtn");
                        Assert(!string.IsNullOrEmpty(cardId), "RootCard not found in tree");
                        Assert(!string.IsNullOrEmpty(titleId), "TitleTxt not found in tree");
                        Assert(!string.IsNullOrEmpty(btnId), "OkBtn not found in tree");

                        // Live patch 4 real WPF properties
                        string p1 = HttpPost(baseUrl + "/__tuner/patch", "{\"id\":\"" + cardId + "\",\"prop\":\"cornerRadius\",\"value\":\"24\"}");
                        string p2 = HttpPost(baseUrl + "/__tuner/patch", "{\"id\":\"" + cardId + "\",\"prop\":\"opacity\",\"value\":\"0.75\"}");
                        string p3 = HttpPost(baseUrl + "/__tuner/patch", "{\"id\":\"" + titleId + "\",\"prop\":\"text\",\"value\":\"热调新标题\"}");
                        string p4 = HttpPost(baseUrl + "/__tuner/patch", "{\"id\":\"" + btnId + "\",\"prop\":\"visibility\",\"value\":\"Collapsed\"}");
                        Assert(p1.Contains("\"ok\":true"), "p1 fail: " + p1);
                        Assert(p2.Contains("\"ok\":true"), "p2 fail: " + p2);
                        Assert(p3.Contains("\"ok\":true"), "p3 fail: " + p3);
                        Assert(p4.Contains("\"ok\":true"), "p4 fail: " + p4);

                        // Assert real WPF objects on UI thread
                        win.Dispatcher.Invoke(delegate
                        {
                            Assert(Math.Abs(card.CornerRadius.TopLeft - 24) < 0.01, "CornerRadius did not update: " + card.CornerRadius.TopLeft);
                            Assert(Math.Abs(card.Opacity - 0.75) < 0.01, "Opacity did not update: " + card.Opacity);
                            Assert(title.Text == "热调新标题", "Text did not update: " + title.Text);
                            Assert(btn.Visibility == Visibility.Collapsed, "Visibility did not update: " + btn.Visibility);
                        });

                        string diff = HttpGet(baseUrl + "/__tuner/diff");
                        int diffCount = Regex.Matches(diff, "\"prop\":").Count;
                        Assert(diffCount == 4, "Expected 4 diffs, got " + diffCount + " in " + diff);

                        string hl = HttpPost(baseUrl + "/__tuner/highlight", "{\"id\":\"" + cardId + "\"}");
                        Assert(hl.Contains("\"ok\":true"), "highlight fail: " + hl);

                        // Full reset & verify restoration
                        string rst = HttpPost(baseUrl + "/__tuner/reset", "{}");
                        Assert(rst.Contains("\"ok\":true"), "reset fail: " + rst);

                        win.Dispatcher.Invoke(delegate
                        {
                            Assert(Math.Abs(card.CornerRadius.TopLeft - 8) < 0.01, "CornerRadius not restored: " + card.CornerRadius.TopLeft);
                            Assert(Math.Abs(card.Opacity - 1.0) < 0.01, "Opacity not restored: " + card.Opacity);
                            Assert(title.Text == "原标题", "Text not restored: " + title.Text);
                            Assert(btn.Visibility == Visibility.Visible, "Visibility not restored: " + btn.Visibility);
                        });

                        string diffAfter = HttpGet(baseUrl + "/__tuner/diff");
                        Assert(diffAfter.Contains("\"diffs\":[]"), "Expected empty diffs after reset: " + diffAfter);

                        win.Dispatcher.Invoke(delegate { win.Close(); });
                    }
                    catch (Exception ex)
                    {
                        failure = ex;
                        exitCode = 1;
                        try { win.Dispatcher.Invoke(delegate { win.Close(); }); } catch { }
                    }
                });
                worker.IsBackground = true;
                worker.Start();
            }
            catch (Exception ex)
            {
                failure = ex;
                exitCode = 1;
                win.Close();
            }
        };

        app.Run(win);
        if (bridge != null) bridge.Dispose();

        if (exitCode == 0 && failure == null)
        {
            Console.WriteLine("WPF_BRIDGE_TEST_OK");
            return 0;
        }
        Console.Error.WriteLine("WPF_BRIDGE_TEST_FAIL: " + (failure != null ? failure.ToString() : "unknown"));
        return 1;
    }

    private static void Assert(bool cond, string msg)
    {
        if (!cond) throw new InvalidOperationException(msg);
    }

    private static string ExtractNodeId(string treeJson, string name)
    {
        Match m = Regex.Match(treeJson, "\"id\":\"([^\"]+)\"[^}]*\"name\":\"" + Regex.Escape(name) + "\"");
        return m.Success ? m.Groups[1].Value : "";
    }

    private static string HttpGet(string url)
    {
        HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
        req.Method = "GET";
        req.Proxy = null;
        req.KeepAlive = false;
        req.Timeout = 5000;
        using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
        using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
        {
            return sr.ReadToEnd();
        }
    }

    private static string HttpPost(string url, string jsonBody)
    {
        HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
        req.Method = "POST";
        req.ContentType = "application/json; charset=utf-8";
        req.Proxy = null;
        req.KeepAlive = false;
        req.ServicePoint.Expect100Continue = false;
        req.Timeout = 5000;
        byte[] data = Encoding.UTF8.GetBytes(jsonBody);
        req.ContentLength = data.Length;
        using (Stream rs = req.GetRequestStream())
        {
            rs.Write(data, 0, data.Length);
        }
        using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
        using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
        {
            return sr.ReadToEnd();
        }
    }
}
