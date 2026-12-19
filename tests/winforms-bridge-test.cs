using System;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using AiUiTunerBridge;

internal static class WinFormsBridgeTestProgram
{
    [STAThread]
    public static int Main()
    {
        Exception failure = null;
        int exitCode = 0;

        Application.EnableVisualStyles();
        Form form = new Form
        {
            Text = "WinFormsBridgeTest",
            Size = new Size(380, 240),
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000),
            FormBorderStyle = FormBorderStyle.None,
            Opacity = 1.0
        };

        Panel card = new Panel
        {
            Name = "RootPanel",
            Location = new Point(12, 12),
            Size = new Size(340, 190),
            BackColor = Color.FromArgb(20, 30, 45)
        };
        Label title = new Label
        {
            Name = "TitleLabel",
            Text = "原WinForms标题",
            Location = new Point(10, 10),
            Size = new Size(200, 28),
            Font = new Font("Microsoft YaHei UI", 10f),
            ForeColor = Color.White
        };
        Button btn = new Button
        {
            Name = "OkButton",
            Text = "确认",
            Location = new Point(10, 50),
            Size = new Size(90, 32)
        };
        card.Controls.Add(title);
        card.Controls.Add(btn);
        form.Controls.Add(card);

        AiUiTunerWinFormsBridge bridge = null;

        form.Shown += delegate
        {
            try
            {
                bridge = AiUiTunerWinFormsBridge.Attach(form, 0);
                int port = bridge.Port;
                Thread worker = new Thread(delegate()
                {
                    try
                    {
                        string baseUrl = "http://127.0.0.1:" + port;

                        string info = HttpGet(baseUrl + "/__tuner/info");
                        Assert(info.Contains("\"framework\":\"winforms\""), "info missing winforms: " + info);
                        Assert(info.Contains("ai-ui-tuner-live/1"), "info missing protocol: " + info);

                        string tree = HttpGet(baseUrl + "/__tuner/tree");
                        string formId = ExtractNodeId(tree, "Form");
                        string panelId = ExtractNodeId(tree, "RootPanel");
                        string titleId = ExtractNodeId(tree, "TitleLabel");
                        string btnId = ExtractNodeId(tree, "OkButton");
                        Assert(!string.IsNullOrEmpty(formId), "Root Form not found in tree");
                        Assert(!string.IsNullOrEmpty(panelId), "RootPanel not found in tree");
                        Assert(!string.IsNullOrEmpty(titleId), "TitleLabel not found in tree");
                        Assert(!string.IsNullOrEmpty(btnId), "OkButton not found in tree");

                        // Live patch 7 real WinForms properties
                        Assert(HttpPost(baseUrl + "/__tuner/patch", "{\"id\":\"" + titleId + "\",\"prop\":\"text\",\"value\":\"新WinForms标题\"}").Contains("\"ok\":true"), "text patch failed");
                        Assert(HttpPost(baseUrl + "/__tuner/patch", "{\"id\":\"" + btnId + "\",\"prop\":\"width\",\"value\":\"140\"}").Contains("\"ok\":true"), "width patch failed");
                        Assert(HttpPost(baseUrl + "/__tuner/patch", "{\"id\":\"" + titleId + "\",\"prop\":\"fontSize\",\"value\":\"16\"}").Contains("\"ok\":true"), "fontSize patch failed");
                        Assert(HttpPost(baseUrl + "/__tuner/patch", "{\"id\":\"" + panelId + "\",\"prop\":\"background\",\"value\":\"#334455\"}").Contains("\"ok\":true"), "background patch failed");
                        Assert(HttpPost(baseUrl + "/__tuner/patch", "{\"id\":\"" + btnId + "\",\"prop\":\"offsetX\",\"value\":\"25\"}").Contains("\"ok\":true"), "offsetX patch failed");
                        Assert(HttpPost(baseUrl + "/__tuner/patch", "{\"id\":\"" + btnId + "\",\"prop\":\"visibility\",\"value\":\"Hidden\"}").Contains("\"ok\":true"), "visibility patch failed");
                        Assert(HttpPost(baseUrl + "/__tuner/patch", "{\"id\":\"" + formId + "\",\"prop\":\"opacity\",\"value\":\"0.8\"}").Contains("\"ok\":true"), "opacity patch failed");

                        form.Invoke((Action)delegate
                        {
                            Assert(title.Text == "新WinForms标题", "Text mismatch: " + title.Text);
                            Assert(btn.Width == 140, "Width mismatch: " + btn.Width);
                            Assert(Math.Abs(title.Font.Size - 16f) < 0.1f, "FontSize mismatch: " + title.Font.Size);
                            Assert(card.BackColor.R == 0x33 && card.BackColor.G == 0x44 && card.BackColor.B == 0x55, "BackColor mismatch: " + card.BackColor);
                            Assert(btn.Location.X == 35, "OffsetX location mismatch: " + btn.Location.X);
                            Assert(!btn.Visible, "Visibility mismatch");
                            Assert(Math.Abs(form.Opacity - 0.8) < 0.02, "Opacity mismatch: " + form.Opacity);
                        });

                        string diff = HttpGet(baseUrl + "/__tuner/diff");
                        int diffCount = Regex.Matches(diff, "\"prop\":").Count;
                        Assert(diffCount == 7, "Expected 7 diffs, got " + diffCount + " in " + diff);

                        string hl = HttpPost(baseUrl + "/__tuner/highlight", "{\"id\":\"" + titleId + "\"}");
                        Assert(hl.Contains("\"ok\":true"), "highlight fail: " + hl);

                        // Single property reset with camelCase key
                        string rstOne = HttpPost(baseUrl + "/__tuner/reset", "{\"id\":\"" + btnId + "\",\"prop\":\"offsetX\"}");
                        Assert(rstOne.Contains("\"ok\":true"), "single reset fail: " + rstOne);
                        form.Invoke((Action)delegate
                        {
                            Assert(btn.Location.X == 10, "Single reset offsetX failed: " + btn.Location.X);
                        });

                        // Full reset
                        string rst = HttpPost(baseUrl + "/__tuner/reset", "{}");
                        Assert(rst.Contains("\"ok\":true"), "full reset fail: " + rst);

                        form.Invoke((Action)delegate
                        {
                            Assert(title.Text == "原WinForms标题", "Text not restored");
                            Assert(btn.Width == 90, "Width not restored");
                            Assert(Math.Abs(title.Font.Size - 10f) < 0.1f, "FontSize not restored: " + title.Font.Size);
                            Assert(card.BackColor.R == 20 && card.BackColor.G == 30 && card.BackColor.B == 45, "BackColor not restored");
                            Assert(btn.Location.X == 10, "Location not restored");
                            Assert(btn.Visible, "Visibility not restored");
                            Assert(Math.Abs(form.Opacity - 1.0) < 0.02, "Opacity not restored");
                        });

                        string diffAfter = HttpGet(baseUrl + "/__tuner/diff");
                        Assert(diffAfter.Contains("\"diffs\":[]"), "Expected empty diffs after reset: " + diffAfter);

                        form.Invoke((Action)delegate { form.Close(); });
                    }
                    catch (Exception ex)
                    {
                        failure = ex;
                        exitCode = 1;
                        try { form.Invoke((Action)delegate { form.Close(); }); } catch { }
                    }
                });
                worker.IsBackground = true;
                worker.Start();
            }
            catch (Exception ex)
            {
                failure = ex;
                exitCode = 1;
                form.Close();
            }
        };

        Application.Run(form);
        if (bridge != null) bridge.Dispose();

        if (exitCode == 0 && failure == null)
        {
            Console.WriteLine("WINFORMS_BRIDGE_TEST_OK");
            return 0;
        }
        Console.Error.WriteLine("WINFORMS_BRIDGE_TEST_FAIL: " + (failure != null ? failure.ToString() : "unknown"));
        return 1;
    }

    private static void Assert(bool cond, string msg)
    {
        if (!cond) throw new InvalidOperationException(msg);
    }

    private static string ExtractNodeId(string treeJson, string nameOrType)
    {
        Match m = Regex.Match(treeJson, "\"id\":\"([^\"]+)\"[^}]*\"name\":\"" + Regex.Escape(nameOrType) + "\"");
        if (m.Success) return m.Groups[1].Value;
        Match m2 = Regex.Match(treeJson, "\"id\":\"([^\"]+)\"[^}]*\"type\":\"" + Regex.Escape(nameOrType) + "\"");
        return m2.Success ? m2.Groups[1].Value : "";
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
