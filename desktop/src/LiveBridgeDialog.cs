using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AiUiTuner
{
    internal sealed class LiveBridgeInfo
    {
        public string Url;
        public int Port;
        public string Framework;
        public string AppName;
        public string WindowTitle;
        public double Width;
        public double Height;

        public string DisplayLine
        {
            get
            {
                string fw = (Framework ?? "native").ToUpperInvariant();
                string title = string.IsNullOrWhiteSpace(WindowTitle) ? "(无标题)" : WindowTitle;
                return string.Format("[{0}] {1} — {2}  ({3}×{4} dip)  ·  :{5}",
                    fw, AppName ?? "app", title, Math.Round(Width), Math.Round(Height), Port);
            }
        }
    }

    internal sealed class LiveBridgeDialog : Window
    {
        private readonly ListBox _listBox;
        private readonly TextBox _urlBox;
        private readonly TextBlock _statusText;
        private readonly TextBox _snippetBox;
        private readonly Button _tabWpf;
        private readonly Button _tabWinForms;
        private readonly Button _tabWinUi3;
        private readonly Button _tabQt;
        private readonly Button _tabTk;
        private readonly string _initialProjectDir;
        private bool _scanning;

        public string SelectedBridgeUrl { get; private set; }
        public string SelectedSummary { get; private set; }

        public LiveBridgeDialog(Window owner) : this(owner, null)
        {
        }

        public LiveBridgeDialog(Window owner, string initialProjectDir)
        {
            Owner = owner;
            _initialProjectDir = initialProjectDir;
            Title = "⚡ 连接原生桌面实时热调 Bridge（WPF / WinForms / WinUI 3 / PyQt / PySide / Tkinter）";
            Width = 820;
            Height = 560;
            MinWidth = 640;
            MinHeight = 460;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = new SolidColorBrush(Color.FromRgb(15, 23, 42));
            Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240));

            Grid root = new Grid { Margin = new Thickness(16) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Top bar: manual URL + scan
            Grid topRow = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Button btnScan = MakeButton("🔄 重新扫描", false);
            btnScan.Margin = new Thickness(0, 0, 8, 0);
            btnScan.Click += delegate { ScanPortsAsync(); };
            Grid.SetColumn(btnScan, 0);
            topRow.Children.Add(btnScan);

            _urlBox = new TextBox
            {
                Height = 30,
                Padding = new Thickness(8, 4, 8, 4),
                Background = new SolidColorBrush(Color.FromRgb(11, 15, 23)),
                Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
                VerticalContentAlignment = VerticalAlignment.Center,
                Text = "http://127.0.0.1:45821"
            };
            Grid.SetColumn(_urlBox, 1);
            topRow.Children.Add(_urlBox);

            Button btnConnectUrl = MakeButton("连接此地址", true);
            btnConnectUrl.Margin = new Thickness(8, 0, 0, 0);
            btnConnectUrl.Click += delegate { ConnectByUrl(_urlBox.Text); };
            Grid.SetColumn(btnConnectUrl, 2);
            topRow.Children.Add(btnConnectUrl);

            Button btnConnectSel = MakeButton("连接选中项", false);
            btnConnectSel.Margin = new Thickness(6, 0, 0, 0);
            btnConnectSel.Click += delegate { ConnectSelected(); };
            Grid.SetColumn(btnConnectSel, 3);
            topRow.Children.Add(btnConnectSel);

            Grid.SetRow(topRow, 0);
            root.Children.Add(topRow);

            // Discovered instances list
            _listBox = new ListBox
            {
                Background = new SolidColorBrush(Color.FromRgb(11, 15, 23)),
                Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(40, 52, 72)),
                FontSize = 12.5,
                Padding = new Thickness(4),
                Margin = new Thickness(0, 0, 0, 12)
            };
            _listBox.MouseDoubleClick += delegate { ConnectSelected(); };
            _listBox.SelectionChanged += delegate
            {
                ListBoxItem item = _listBox.SelectedItem as ListBoxItem;
                LiveBridgeInfo info = item != null ? item.Tag as LiveBridgeInfo : null;
                if (info != null) _urlBox.Text = info.Url;
            };
            Grid.SetRow(_listBox, 1);
            root.Children.Add(_listBox);

            // One-click integration guide
            Border guideCard = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(21, 30, 46)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(40, 52, 72)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12),
                Margin = new Thickness(0, 0, 0, 10)
            };
            StackPanel guideStack = new StackPanel();
            Grid guideHead = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            guideHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            guideHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            WrapPanel tabRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            _tabWpf = MakeButton("WPF", true);
            _tabWinForms = MakeButton("WinForms", false);
            _tabWinUi3 = MakeButton("WinUI 3", false);
            _tabQt = MakeButton("PyQt/PySide", false);
            _tabTk = MakeButton("Tkinter", false);
            _tabWpf.Margin = new Thickness(0, 0, 5, 2);
            _tabWinForms.Margin = new Thickness(0, 0, 5, 2);
            _tabWinUi3.Margin = new Thickness(0, 0, 5, 2);
            _tabQt.Margin = new Thickness(0, 0, 5, 2);
            _tabTk.Margin = new Thickness(0, 0, 5, 2);
            _tabWpf.Click += delegate { SelectGuide("wpf"); };
            _tabWinForms.Click += delegate { SelectGuide("winforms"); };
            _tabWinUi3.Click += delegate { SelectGuide("winui3"); };
            _tabQt.Click += delegate { SelectGuide("qt"); };
            _tabTk.Click += delegate { SelectGuide("tk"); };
            tabRow.Children.Add(_tabWpf);
            tabRow.Children.Add(_tabWinForms);
            tabRow.Children.Add(_tabWinUi3);
            tabRow.Children.Add(_tabQt);
            tabRow.Children.Add(_tabTk);
            Grid.SetColumn(tabRow, 0);
            guideHead.Children.Add(tabRow);

            StackPanel gOps = new StackPanel { Orientation = Orientation.Horizontal };
            Button btnWizard = MakeButton("🧩 一键挂载 / 卸载向导", true);
            btnWizard.Click += delegate
            {
                BridgeWizardDialog wiz = new BridgeWizardDialog(this, _initialProjectDir);
                wiz.ShowDialog();
                ScanPortsAsync();
            };
            Button btnCopySnippet = MakeButton("📋 复制代码", false);
            btnCopySnippet.Margin = new Thickness(6, 0, 0, 0);
            btnCopySnippet.Click += delegate
            {
                Clipboard.SetText(_snippetBox.Text);
                _statusText.Text = "已复制接入代码到剪贴板";
            };
            Button btnOpenBridges = MakeButton("📂 bridges", false);
            btnOpenBridges.Margin = new Thickness(6, 0, 0, 0);
            btnOpenBridges.Click += delegate { OpenBridgesFolder(); };
            gOps.Children.Add(btnWizard);
            gOps.Children.Add(btnCopySnippet);
            gOps.Children.Add(btnOpenBridges);
            Grid.SetColumn(gOps, 1);
            guideHead.Children.Add(gOps);

            guideStack.Children.Add(guideHead);

            _snippetBox = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.NoWrap,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Height = 96,
                Padding = new Thickness(8),
                FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                FontSize = 11.5,
                Background = new SolidColorBrush(Color.FromRgb(11, 15, 23)),
                Foreground = new SolidColorBrush(Color.FromRgb(186, 230, 253)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(51, 65, 85))
            };
            guideStack.Children.Add(_snippetBox);
            guideCard.Child = guideStack;

            Grid.SetRow(guideCard, 2);
            root.Children.Add(guideCard);

            // Footer
            Grid footer = new Grid();
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _statusText = new TextBlock
            {
                Text = "正在扫描本地实时热调端口 45821–45830…",
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 12
            };
            Grid.SetColumn(_statusText, 0);
            footer.Children.Add(_statusText);

            Button btnClose = MakeButton("关闭", false);
            btnClose.Click += delegate { DialogResult = false; };
            Grid.SetColumn(btnClose, 1);
            footer.Children.Add(btnClose);

            Grid.SetRow(footer, 3);
            root.Children.Add(footer);

            Content = root;
            SelectGuide("wpf");
            Loaded += delegate { ScanPortsAsync(); };
        }

        private void SelectGuide(string kind)
        {
            StyleTab(_tabWpf, kind == "wpf");
            StyleTab(_tabWinForms, kind == "winforms");
            StyleTab(_tabWinUi3, kind == "winui3");
            StyleTab(_tabQt, kind == "qt");
            StyleTab(_tabTk, kind == "tk");
            if (kind == "wpf")
            {
                _snippetBox.Text =
                    "// 1) 将 bridges\\wpf\\AiUiTunerWpfBridge.cs 临时加入 WPF 项目（.NET 4.8 与 .NET 6/8 通用，零外部依赖）\r\n" +
                    "// 2) 在目标 Window 的 Loaded / 构造函数末尾临时加一行（也可直接点上方「一键挂载/卸载向导」）：\r\n" +
                    "AiUiTunerBridge.AiUiTunerWpfBridge.Attach(this);   // 自动监听 127.0.0.1:45821..45830\r\n" +
                    "// 调完导出改码单后，删掉这一行与临时文件即可。";
            }
            else if (kind == "winforms")
            {
                _snippetBox.Text =
                    "// 1) 将 bridges\\winforms\\AiUiTunerWinFormsBridge.cs 临时加入 WinForms 项目（.NET 4.8 / .NET 6/8 零依赖）\r\n" +
                    "// 2) 在 Form 构造函数 InitializeComponent(); 之后临时加一行：\r\n" +
                    "AiUiTunerBridge.AiUiTunerWinFormsBridge.Attach(this);   // 自动监听 127.0.0.1:45821..45830\r\n" +
                    "// 调完后可用向导一键无残留卸载。";
            }
            else if (kind == "winui3")
            {
                _snippetBox.Text =
                    "// 1) 将 bridges\\winui3\\AiUiTunerWinUi3Bridge.cs 临时加入 WinUI 3 项目（.NET 6/8+ Windows App SDK）\r\n" +
                    "// 2) 在 Window 构造函数 InitializeComponent(); 之后临时加一行：\r\n" +
                    "AiUiTunerBridge.AiUiTunerWinUi3Bridge.Attach(this);   // 自动监听 127.0.0.1:45821..45830\r\n" +
                    "// 调完后可用向导一键无残留卸载。";
            }
            else if (kind == "qt")
            {
                _snippetBox.Text =
                    "# 1) 将 bridges\\python\\ai_ui_tuner_bridge.py 放到项目目录（纯标准库，兼容 PyQt5/6 & PySide2/6）\r\n" +
                    "# 2) 在主窗口创建后临时加两行：\r\n" +
                    "from ai_ui_tuner_bridge import attach\r\n" +
                    "_tuner_handle = attach(window)  # 自动监听 127.0.0.1:45821..45830";
            }
            else
            {
                _snippetBox.Text =
                    "# 1) 将 bridges\\python\\ai_ui_tuner_bridge.py 放到项目目录（纯标准库，兼容 Tkinter）\r\n" +
                    "# 2) 在 root = tk.Tk() 之后、root.mainloop() 之前临时加两行：\r\n" +
                    "from ai_ui_tuner_bridge import attach\r\n" +
                    "_tuner_handle = attach(root)  # 自动监听 127.0.0.1:45821..45830";
            }
        }

        private static void StyleTab(Button btn, bool active)
        {
            if (active)
            {
                btn.Background = new SolidColorBrush(Color.FromRgb(34, 211, 238));
                btn.Foreground = new SolidColorBrush(Color.FromRgb(9, 13, 22));
                btn.BorderBrush = new SolidColorBrush(Color.FromRgb(34, 211, 238));
                btn.FontWeight = FontWeights.SemiBold;
            }
            else
            {
                btn.Background = new SolidColorBrush(Color.FromRgb(30, 41, 59));
                btn.Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240));
                btn.BorderBrush = new SolidColorBrush(Color.FromRgb(51, 65, 85));
                btn.FontWeight = FontWeights.Normal;
            }
        }

        private void OpenBridgesFolder()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidates = new string[]
            {
                Path.Combine(baseDir, "bridges"),
                Path.GetFullPath(Path.Combine(baseDir, "..", "..", "bridges"))
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (Directory.Exists(candidates[i]))
                {
                    try { Process.Start("explorer.exe", candidates[i]); } catch { }
                    return;
                }
            }
            _statusText.Text = "未找到 bridges 目录，请确认已运行完整编译或解压包";
        }

        private async void ScanPortsAsync()
        {
            if (_scanning) return;
            _scanning = true;
            _statusText.Text = "正在扫描 127.0.0.1:45821–45830 …";
            _listBox.Items.Clear();

            try
            {
                List<Task<LiveBridgeInfo>> tasks = new List<Task<LiveBridgeInfo>>();
                for (int port = 45821; port <= 45830; port++)
                {
                    int p = port;
                    tasks.Add(Task.Run(delegate { return ProbeUrl("http://127.0.0.1:" + p, 350); }));
                }
                LiveBridgeInfo[] results = await Task.WhenAll(tasks);

                int found = 0;
                for (int i = 0; i < results.Length; i++)
                {
                    if (results[i] == null) continue;
                    found++;
                    ListBoxItem item = new ListBoxItem
                    {
                        Content = results[i].DisplayLine,
                        Tag = results[i],
                        Padding = new Thickness(8, 7, 8, 7)
                    };
                    _listBox.Items.Add(item);
                }

                if (found > 0)
                {
                    _listBox.SelectedIndex = 0;
                    _statusText.Text = string.Format("发现 {0} 个在线实时热调目标（双击即可连接）", found);
                }
                else
                {
                    _statusText.Text = "暂未发现监听 45821–45830 的原生窗口；请按下方代码临时接入一行 Bridge 后点「重新扫描」。";
                }
            }
            finally
            {
                _scanning = false;
            }
        }

        private void ConnectSelected()
        {
            ListBoxItem item = _listBox.SelectedItem as ListBoxItem;
            LiveBridgeInfo info = item != null ? item.Tag as LiveBridgeInfo : null;
            if (info == null)
            {
                _statusText.Text = "请先选中一个在线目标，或直接输入地址点「连接此地址」";
                return;
            }
            SelectedBridgeUrl = info.Url;
            SelectedSummary = info.DisplayLine;
            DialogResult = true;
        }

        private async void ConnectByUrl(string rawUrl)
        {
            string url = (rawUrl ?? "").Trim().TrimEnd('/');
            if (string.IsNullOrEmpty(url)) return;
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                url = "http://" + url;
            }
            _statusText.Text = "正在连接 " + url + " …";
            LiveBridgeInfo info = await Task.Run(delegate { return ProbeUrl(url, 1200); });
            if (info == null)
            {
                _statusText.Text = "无法连接到 " + url + "/__tuner/info（请确认目标软件已运行且已调用 Attach）";
                return;
            }
            SelectedBridgeUrl = info.Url;
            SelectedSummary = info.DisplayLine;
            DialogResult = true;
        }

        private static LiveBridgeInfo ProbeUrl(string baseUrl, int timeoutMs)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(baseUrl.TrimEnd('/') + "/__tuner/info");
                req.Method = "GET";
                req.Proxy = null;
                req.KeepAlive = false;
                req.ServicePoint.Expect100Continue = false;
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream rs = resp.GetResponseStream())
                using (StreamReader sr = new StreamReader(rs, Encoding.UTF8))
                {
                    string json = sr.ReadToEnd();
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    Dictionary<string, object> obj = ser.Deserialize<Dictionary<string, object>>(json);
                    if (obj == null || !obj.ContainsKey("protocol")) return null;
                    string proto = Convert.ToString(obj["protocol"]);
                    if (proto != "ai-ui-tuner-live/1") return null;

                    LiveBridgeInfo info = new LiveBridgeInfo();
                    info.Url = baseUrl.TrimEnd('/');
                    info.Port = obj.ContainsKey("port") ? Convert.ToInt32(obj["port"]) : 0;
                    info.Framework = obj.ContainsKey("framework") ? Convert.ToString(obj["framework"]) : "native";
                    info.AppName = obj.ContainsKey("appName") ? Convert.ToString(obj["appName"]) : "";
                    info.WindowTitle = obj.ContainsKey("windowTitle") ? Convert.ToString(obj["windowTitle"]) : "";
                    info.Width = obj.ContainsKey("width") ? Convert.ToDouble(obj["width"]) : 0;
                    info.Height = obj.ContainsKey("height") ? Convert.ToDouble(obj["height"]) : 0;
                    return info;
                }
            }
            catch
            {
                return null;
            }
        }

        private static Button MakeButton(string text, bool accent)
        {
            Button btn = new Button
            {
                Content = text,
                Height = 30,
                Padding = new Thickness(11, 0, 11, 0),
                Cursor = Cursors.Hand,
                FontSize = 12,
                BorderThickness = new Thickness(1)
            };
            StyleTab(btn, accent);
            return btn;
        }
    }
}
