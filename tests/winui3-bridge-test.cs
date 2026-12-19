#nullable disable
using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using AiUiTunerBridge;

internal static class WinUi3BridgeTestProgram
{
    public static int Main()
    {
        Window win = new Window { Title = "WinUi3StubTest" };
        Grid root = new Grid
        {
            Name = "RootGrid",
            ActualWidth = 640,
            ActualHeight = 400,
            CornerRadius = new CornerRadius(4),
            Background = new SolidColorBrush(Color.FromArgb(255, 16, 24, 40))
        };
        Border card = new Border
        {
            Name = "HeroBorder",
            ActualWidth = 300,
            ActualHeight = 140,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10),
            Background = new SolidColorBrush(Color.FromArgb(255, 30, 41, 59))
        };
        TextBlock title = new TextBlock
        {
            Name = "HeroTitle",
            ActualWidth = 180,
            ActualHeight = 28,
            Text = "旧WinUI标题",
            FontSize = 14,
            Foreground = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255))
        };
        Button btn = new Button
        {
            Name = "ActionBtn",
            ActualWidth = 120,
            ActualHeight = 36,
            CornerRadius = new CornerRadius(6),
            Content = "提交"
        };

        root._visualChildren.Add(card);
        card._visualChildren.Add(title);
        card._visualChildren.Add(btn);
        win.Content = root;

        using (AiUiTunerWinUi3Bridge bridge = AiUiTunerWinUi3Bridge.Attach(win, 0))
        using (HttpClient client = new HttpClient())
        {
            string baseUrl = "http://127.0.0.1:" + bridge.Port;

            string info = client.GetStringAsync(baseUrl + "/__tuner/info").GetAwaiter().GetResult();
            Assert(info.Contains("\"framework\":\"winui3\""), "info missing winui3: " + info);
            Assert(info.Contains("ai-ui-tuner-live/1"), "info missing protocol: " + info);

            string tree = client.GetStringAsync(baseUrl + "/__tuner/tree").GetAwaiter().GetResult();
            string rootId = ExtractNodeId(tree, "RootGrid");
            string cardId = ExtractNodeId(tree, "HeroBorder");
            string titleId = ExtractNodeId(tree, "HeroTitle");
            string btnId = ExtractNodeId(tree, "ActionBtn");
            Assert(!string.IsNullOrEmpty(rootId), "RootGrid missing");
            Assert(!string.IsNullOrEmpty(cardId), "HeroBorder missing");
            Assert(!string.IsNullOrEmpty(titleId), "HeroTitle missing");
            Assert(!string.IsNullOrEmpty(btnId), "ActionBtn missing");

            // Patch CornerRadius on Grid, Border, and Control (Button) + Hidden->Collapsed + text + offsetX
            Assert(PostJson(client, baseUrl + "/__tuner/patch", "{\"id\":\"" + rootId + "\",\"prop\":\"cornerRadius\",\"value\":\"16\"}").Contains("\"ok\":true"), "grid cornerRadius fail");
            Assert(PostJson(client, baseUrl + "/__tuner/patch", "{\"id\":\"" + cardId + "\",\"prop\":\"cornerRadius\",\"value\":\"24\"}").Contains("\"ok\":true"), "border cornerRadius fail");
            Assert(PostJson(client, baseUrl + "/__tuner/patch", "{\"id\":\"" + btnId + "\",\"prop\":\"cornerRadius\",\"value\":\"18\"}").Contains("\"ok\":true"), "button cornerRadius fail");
            Assert(PostJson(client, baseUrl + "/__tuner/patch", "{\"id\":\"" + titleId + "\",\"prop\":\"text\",\"value\":\"新WinUI标题\"}").Contains("\"ok\":true"), "text fail");
            Assert(PostJson(client, baseUrl + "/__tuner/patch", "{\"id\":\"" + btnId + "\",\"prop\":\"visibility\",\"value\":\"Hidden\"}").Contains("\"ok\":true"), "visibility Hidden->Collapsed fail");
            Assert(PostJson(client, baseUrl + "/__tuner/patch", "{\"id\":\"" + cardId + "\",\"prop\":\"offsetX\",\"value\":\"15\"}").Contains("\"ok\":true"), "offsetX fail");

            Assert(Math.Abs(root.CornerRadius.TopLeft - 16) < 0.01, "root CornerRadius mismatch");
            Assert(Math.Abs(card.CornerRadius.TopLeft - 24) < 0.01, "card CornerRadius mismatch");
            Assert(Math.Abs(btn.CornerRadius.TopLeft - 18) < 0.01, "btn CornerRadius mismatch");
            Assert(title.Text == "新WinUI标题", "title text mismatch");
            Assert(btn.Visibility == Visibility.Collapsed, "Hidden should map to Collapsed in WinUI 3");

            string diff = client.GetStringAsync(baseUrl + "/__tuner/diff").GetAwaiter().GetResult();
            int diffCount = Regex.Matches(diff, "\"prop\":").Count;
            Assert(diffCount == 6, "Expected 6 diffs, got " + diffCount + " in " + diff);

            // Single camelCase reset
            Assert(PostJson(client, baseUrl + "/__tuner/reset", "{\"id\":\"" + btnId + "\",\"prop\":\"cornerRadius\"}").Contains("\"ok\":true"), "single reset fail");
            Assert(Math.Abs(btn.CornerRadius.TopLeft - 6) < 0.01, "btn CornerRadius not restored by single reset");

            // Full reset
            Assert(PostJson(client, baseUrl + "/__tuner/reset", "{}").Contains("\"ok\":true"), "full reset fail");
            Assert(Math.Abs(root.CornerRadius.TopLeft - 4) < 0.01, "root CornerRadius not restored");
            Assert(Math.Abs(card.CornerRadius.TopLeft - 8) < 0.01, "card CornerRadius not restored");
            Assert(title.Text == "旧WinUI标题", "title text not restored");
            Assert(btn.Visibility == Visibility.Visible, "btn visibility not restored");

            string diffAfter = client.GetStringAsync(baseUrl + "/__tuner/diff").GetAwaiter().GetResult();
            Assert(diffAfter.Contains("\"diffs\":[]"), "Expected empty diffs after reset: " + diffAfter);

            win.RaiseClosed();
        }

        Console.WriteLine("WINUI3_BRIDGE_TEST_OK");
        return 0;
    }

    private static string PostJson(HttpClient client, string url, string json)
    {
        using (StringContent content = new StringContent(json, Encoding.UTF8, "application/json"))
        using (HttpResponseMessage resp = client.PostAsync(url, content).GetAwaiter().GetResult())
        {
            return resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        }
    }

    private static string ExtractNodeId(string treeJson, string name)
    {
        Match m = Regex.Match(treeJson, "\"id\":\"([^\"]+)\"[^}]*\"name\":\"" + Regex.Escape(name) + "\"");
        return m.Success ? m.Groups[1].Value : "";
    }

    private static void Assert(bool cond, string msg)
    {
        if (!cond) throw new InvalidOperationException(msg);
    }
}
