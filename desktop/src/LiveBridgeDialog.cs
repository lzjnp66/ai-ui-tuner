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
        public int Pid;

        public string DisplayLine
        {
            get
            {
                string fw = (Framework ?? "native").ToUpperInvariant();
                string title = string.IsNullOrWhiteSpace(WindowTitle) ? "(无标题)" : WindowTitle;
                return string.Format("{0} — {1}  [{2}]  ·  端口 {3}",
                    AppName ?? "app", title, fw, Port);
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
        private readonly Button _btnCleanupMounted;
        private readonly StackPanel _manualCodePanel;
        private readonly Button _btnToggleManual;
        private readonly string _initialProjectDir;
        private bool _scanning;

        public string SelectedBridgeUrl { get; private set; }
        public string SelectedSummary { get; private set; }
        public int SelectedPid { get; private set; }
        public string SelectedWindowTitle { get; private set; }

        public LiveBridgeDialog(Window owner) : this(owner, null)
        {
        }

        public LiveBridgeDialog(Window owner, string initialProjectDir)
        {
            Owner = owner;
            _initialProjectDir = initialProjectDir;
            Title = "⚡ 真机滑块热调（支持桌面软件实时调样式）";
            Width = 780;
            Height = 520;
            MinWidth = 640;
            MinHeight = 420;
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

            Button btnConnectSel = MakeButton("🚀 连接并开始调参", true);
            btnConnectSel.Margin = new Thickness(8, 0, 0, 0);
            btnConnectSel.Click += delegate
            {
                if (_listBox.SelectedItem != null) ConnectSelected();
                else ConnectByUrl(_urlBox.Text);
            };
            Grid.SetColumn(btnConnectSel, 2);
            topRow.Children.Add(btnConnectSel);

            Button btnConnectUrl = MakeButton("按地址连接", false);
            btnConnectUrl.Margin = new Thickness(6, 0, 0, 0);
            btnConnectUrl.Click += delegate { ConnectByUrl(_urlBox.Text); };
            Grid.SetColumn(btnConnectUrl, 3);
            topRow.Children.Add(btnConnectUrl);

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

            // Simplified guided setup card + collapsible manual developer code
            Border guideCard = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(21, 30, 46)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(40, 52, 72)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14),
                Margin = new Thickness(0, 0, 0, 10)
            };
            StackPanel guideStack = new StackPanel();
            guideStack.Children.Add(new TextBlock
            {
                Text = "还没看到你的软件？只需 3 步开启临时调试通道（调完可一键清理干净）",
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(248, 250, 252)),
                Margin = new Thickness(0, 0, 0, 4)
            });
            guideStack.Children.Add(new TextBlock
            {
                Text = "① 点下方按钮选择你的桌面软件文件夹 → ② 点一下自动开启临时调试 → ③ 重新运行你的软件后再点上方「重新扫描」。",
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            });

            WrapPanel wizardRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            Button btnWizard = MakeButton("🧩 一键开启软件调试通道", true);
            btnWizard.Margin = new Thickness(0, 0, 8, 4);
            btnWizard.Click += delegate
            {
                BridgeWizardDialog wiz = new BridgeWizardDialog(this, _initialProjectDir);
                wiz.ShowDialog();
                UpdateCleanupButton();
                ScanPortsAsync();
            };
            wizardRow.Children.Add(btnWizard);

            _btnCleanupMounted = MakeButton("🧹 清理临时调试通道", false);
            _btnCleanupMounted.Margin = new Thickness(0, 0, 8, 4);
            _btnCleanupMounted.Click += delegate
            {
                BridgeWizardDialog wiz = new BridgeWizardDialog(this, _initialProjectDir);
                wiz.ShowDialog();
                UpdateCleanupButton();
                ScanPortsAsync();
            };
            wizardRow.Children.Add(_btnCleanupMounted);

            _btnToggleManual = MakeButton("▸ 开发者手动接入代码（可选）", false);
            _btnToggleManual.Margin = new Thickness(0, 0, 0, 4);
            _btnToggleManual.Click += delegate
            {
                bool show = _manualCodePanel.Visibility != Visibility.Visible;
                _manualCodePanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                _btnToggleManual.Content = show ? "▾ 收起手动接入代码" : "▸ 开发者手动接入代码（可选）";
            };
            wizardRow.Children.Add(_btnToggleManual);
            guideStack.Children.Add(wizardRow);

            _manualCodePanel = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0) };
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
            Button btnCopySnippet = MakeButton("📋 复制代码", false);
            btnCopySnippet.Click += delegate
            {
                Clipboard.SetText(_snippetBox.Text);
                _statusText.Text = "已复制接入代码到剪贴板";
            };
            Button btnOpenBridges = MakeButton("📂 bridges", false);
            btnOpenBridges.Margin = new Thickness(6, 0, 0, 0);
            btnOpenBridges.Click += delegate { OpenBridgesFolder(); };
            gOps.Children.Add(btnCopySnippet);
            gOps.Children.Add(btnOpenBridges);
            Grid.SetColumn(gOps, 1);
            guideHead.Children.Add(gOps);

            _manualCodePanel.Children.Add(guideHead);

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
            _manualCodePanel.Children.Add(_snippetBox);
            guideStack.Children.Add(_manualCodePanel);
            guideCard.Child = guideStack;

            Grid.SetRow(guideCard, 2);
            root.Children.Add(guideCard);

            // Footer
            Grid footer = new Grid();
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _statusText = new TextBlock
            {
                Text = "正在自动寻找可实时调节的桌面软件…",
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
            UpdateCleanupButton();
            Loaded += delegate { ScanPortsAsync(); };
        }

        private void UpdateCleanupButton()
        {
            if (_btnCleanupMounted == null) return;
            int count = BridgeInjector.LoadMountedProjects().Count;
            if (count > 0)
            {
                _btnCleanupMounted.Visibility = Visibility.Visible;
                _btnCleanupMounted.Content = string.Format("🧹 清理已开启的临时通道 ({0})", count);
            }
            else
            {
                _btnCleanupMounted.Visibility = Visibility.Collapsed;
            }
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
                    _statusText.Text = "暂未发现运行中的可热调软件；点击上方「🧩 一键开启软件调试通道」即可快速配置。";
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
                _statusText.Text = "请先选中一个在线软件，或直接输入地址连接";
                return;
            }
            SelectedBridgeUrl = info.Url;
            SelectedSummary = info.DisplayLine;
            SelectedPid = info.Pid;
            SelectedWindowTitle = info.WindowTitle;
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
                _statusText.Text = "还没连上 " + url + "，请确认目标软件正在运行且已开启调试通道。";
                return;
            }
            SelectedBridgeUrl = info.Url;
            SelectedSummary = info.DisplayLine;
            SelectedPid = info.Pid;
            SelectedWindowTitle = info.WindowTitle;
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
                    info.Pid = obj.ContainsKey("pid") ? Convert.ToInt32(obj["pid"]) : 0;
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
