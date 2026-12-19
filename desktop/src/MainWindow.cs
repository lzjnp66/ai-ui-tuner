using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using WinForms = System.Windows.Forms;

namespace AiUiTuner
{
    internal sealed class MainWindow : Window
    {
        private readonly WebView2 _web;
        private readonly Border _stageHost;
        private readonly TextBox _urlBox;
        private readonly TextBlock _statusText;
        private readonly Button _stopServerBtn;
        private readonly Button _copyAnnotatedBtn;
        private readonly CheckBox _backdropCheck;
        private readonly ComboBox _shellCombo;

        private StaticServer _staticServer;
        private DevServerRunner _devServer;
        private string _tunerScript;
        private string _currentProjectDir;
        private string _currentStartCmd;
        private string _initialTarget;
        private string _pendingUrl;
        private bool _webReady;
        private bool _backdropOn;
        private bool _isNativeMode;
        private string _initError;
        private string _bootstrapScriptId;
        private ShellPreset _shellPreset = ShellPreset.AutoWeb;
        private bool _spaFallback = true;
        private string _apiProxyPrefix = "/api";
        private string _apiProxyTarget = "";
        private bool _isLiveMode;
        private LiveHighlightOverlay _liveHighlight;

        private readonly Action<bool, string> _smokeCallback;
        private bool _smokeDone;

        public MainWindow(string initialTarget) : this(initialTarget, null)
        {
        }

        public MainWindow(string initialTarget, Action<bool, string> smokeCallback)
        {
            _initialTarget = initialTarget;
            _smokeCallback = smokeCallback;
            Title = "AI UI Tuner v1.3.0 — 通用前端 & 原生桌面 UI 调参工作台";
            MinWidth = 980;
            MinHeight = 640;

            Rect area = SystemParameters.WorkArea;
            Width = Math.Min(1380, Math.Max(MinWidth, area.Width - 20));
            Height = Math.Min(840, Math.Max(MinHeight, area.Height - 20));
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = area.Left + (area.Width - Width) / 2;
            Top = area.Top + (area.Height - Height) / 2;

            if (_smokeCallback != null)
            {
                ShowInTaskbar = false;
                Left = -32000;
                Top = -32000;
            }

            Background = new SolidColorBrush(Color.FromRgb(11, 15, 23));
            Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240));
            AllowDrop = true;
            DragOver += OnWindowDragOver;
            Drop += OnWindowDrop;
            Closing += OnWindowClosing;

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Top Toolbar
            Border toolbarBorder = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(19, 26, 38)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(40, 52, 72)),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(10, 7, 10, 7)
            };

            WrapPanel toolbar = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };

            Button btnOpenFolder = MakeButton("📂 导入项目", true);
            btnOpenFolder.ToolTip = "支持静态页、dist、React/Vue(npm/pnpm/yarn/bun)、Python(Streamlit/Gradio/Flask/FastAPI)";
            btnOpenFolder.Click += delegate { PickFolder(); };
            toolbar.Children.Add(btnOpenFolder);

            Button btnCaptureWin = MakeButton("🪟 抓桌面窗口", true);
            btnCaptureWin.ToolTip = "抓取任意 Windows 原生窗口（WPF 灵动岛、PyQt、Tkinter、Flutter 等）或剪贴板截图并提取 UIA 控件树";
            btnCaptureWin.Click += delegate { OpenWindowPicker(); };
            toolbar.Children.Add(btnCaptureWin);

            Button btnLiveBridge = MakeButton("⚡ 实时热调", true);
            btnLiveBridge.ToolTip = "连接已挂载 Bridge 的 WPF / WinForms / WinUI 3 / PyQt / PySide / Tkinter 窗口，真机滑块实时调参";
            btnLiveBridge.Click += delegate { OpenLiveBridgeDialog(); };
            toolbar.Children.Add(btnLiveBridge);

            Button btnBridgeWizard = MakeButton("🧩 挂载向导", false);
            btnBridgeWizard.ToolTip = "一键自动临时挂载或零残留卸载原生桌面 Bridge（WPF / WinForms / WinUI 3 / PyQt / PySide / Tkinter）";
            btnBridgeWizard.Click += delegate { OpenBridgeWizard(); };
            toolbar.Children.Add(btnBridgeWizard);

            Button btnOpenFile = MakeButton("📄 HTML/PY", false);
            btnOpenFile.ToolTip = "直接打开单个 .html 页面或 .py (Streamlit/Gradio/Flask) 文件";
            btnOpenFile.Click += delegate { PickHtmlOrPyFile(); };
            toolbar.Children.Add(btnOpenFile);

            Button btnDemo = MakeButton("演示页", false);
            btnDemo.Click += delegate { OpenBundledDemo(); };
            toolbar.Children.Add(btnDemo);

            Button btnLaunchCfg = MakeButton("⚙️ 启动/代理", false);
            btnLaunchCfg.ToolTip = "自定义启动命令、SPA 路由回退及 /api 反向代理";
            btnLaunchCfg.Click += delegate { OpenLaunchConfig(); };
            toolbar.Children.Add(btnLaunchCfg);

            _urlBox = new TextBox
            {
                Width = 220,
                Height = 28,
                Margin = new Thickness(4, 2, 3, 2),
                Padding = new Thickness(8, 4, 8, 4),
                Background = new SolidColorBrush(Color.FromRgb(11, 15, 23)),
                Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
                VerticalContentAlignment = VerticalAlignment.Center,
                Text = "http://localhost:5173"
            };
            _urlBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) NavigateUrl(_urlBox.Text);
            };
            toolbar.Children.Add(_urlBox);

            Button btnGo = MakeButton("打开", false);
            btnGo.Click += delegate { NavigateUrl(_urlBox.Text); };
            toolbar.Children.Add(btnGo);

            toolbar.Children.Add(MakeSeparator());

            TextBlock shellLbl = new TextBlock
            {
                Text = "壳:",
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 2, 4, 2),
                FontSize = 12
            };
            toolbar.Children.Add(shellLbl);

            _shellCombo = new ComboBox
            {
                Width = 112,
                Height = 28,
                Margin = new Thickness(0, 2, 4, 2),
                VerticalContentAlignment = VerticalAlignment.Center,
                FontSize = 12,
                ToolTip = "切换跨端壳环境模拟垫片（切换后自动刷新当前页面）"
            };
            ShellPreset[] presets = BridgeShims.AllPresets();
            for (int i = 0; i < presets.Length; i++)
            {
                ComboBoxItem item = new ComboBoxItem
                {
                    Content = BridgeShims.GetDisplayName(presets[i]),
                    Tag = presets[i]
                };
                _shellCombo.Items.Add(item);
            }
            _shellCombo.SelectedIndex = 0;
            _shellCombo.SelectionChanged += OnShellPresetChanged;
            toolbar.Children.Add(_shellCombo);

            toolbar.Children.Add(MakeSeparator());
            Button vpFull = MakeButton("自适应", false);
            vpFull.Click += delegate { SetViewportWidth(double.NaN); };
            Button vp1440 = MakeButton("1440", false);
            vp1440.Click += delegate { SetViewportWidth(1440); };
            Button vp1280 = MakeButton("1280", false);
            vp1280.Click += delegate { SetViewportWidth(1280); };
            Button vp390 = MakeButton("手机390", false);
            vp390.Click += delegate { SetViewportWidth(390); };
            toolbar.Children.Add(vpFull);
            toolbar.Children.Add(vp1440);
            toolbar.Children.Add(vp1280);
            toolbar.Children.Add(vp390);

            _backdropCheck = new CheckBox
            {
                Content = "底图模拟",
                Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 2, 4, 2)
            };
            _backdropCheck.Checked += delegate { _backdropOn = true; ApplyBackdropSimulation(); };
            _backdropCheck.Unchecked += delegate { _backdropOn = false; ApplyBackdropSimulation(); };
            toolbar.Children.Add(_backdropCheck);

            toolbar.Children.Add(MakeSeparator());

            Button btnToggleTuner = MakeButton("🎯 调参台", true);
            btnToggleTuner.Click += delegate { ToggleTuner(); };
            toolbar.Children.Add(btnToggleTuner);

            Button btnCopyPatch = MakeButton("📋 复制改码单", false);
            btnCopyPatch.Click += delegate { CopyPatchToClipboard(); };
            toolbar.Children.Add(btnCopyPatch);

            Button btnSavePatch = MakeButton("💾 存改码单", false);
            btnSavePatch.Click += delegate { SavePatchToFile(); };
            toolbar.Children.Add(btnSavePatch);

            _copyAnnotatedBtn = MakeButton("🖼️ 复制标注图", false);
            _copyAnnotatedBtn.Visibility = Visibility.Collapsed;
            _copyAnnotatedBtn.Click += delegate { CopyAnnotatedImageToClipboard(); };
            toolbar.Children.Add(_copyAnnotatedBtn);

            _stopServerBtn = MakeButton("⏹ 停服务", false);
            _stopServerBtn.Visibility = Visibility.Collapsed;
            _stopServerBtn.Click += delegate { StopDevServer(); };
            toolbar.Children.Add(_stopServerBtn);

            toolbarBorder.Child = toolbar;
            Grid.SetRow(toolbarBorder, 0);
            root.Children.Add(toolbarBorder);

            // Stage + WebView2
            Grid stageWrap = new Grid
            {
                Background = new SolidColorBrush(Color.FromRgb(9, 12, 18))
            };
            _stageHost = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                BorderBrush = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
                BorderThickness = new Thickness(0)
            };

            _web = new WebView2();
            _web.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 11, 15, 23);
            DisableWebExternalDrop(_web);
            _stageHost.Child = _web;
            stageWrap.Children.Add(_stageHost);
            Grid.SetRow(stageWrap, 1);
            root.Children.Add(stageWrap);

            // Status bar
            Border statusBorder = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(12, 5, 12, 5)
            };
            _statusText = new TextBlock
            {
                Text = "正在初始化内置浏览器内核…",
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184))
            };
            statusBorder.Child = _statusText;
            Grid.SetRow(statusBorder, 2);
            root.Children.Add(statusBorder);

            Content = root;
            Loaded += delegate { InitWebViewAsync(); };
        }

        internal static string ResolveUserDataFolder()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] candidates = new string[]
            {
                Path.Combine(baseDir, "webview2-data"),
                Path.Combine(localApp, "Temp", "Low", "AI-UI-Tuner-WebView2"),
                Path.Combine(Path.GetTempPath(), "AI-UI-Tuner-WebView2")
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                string dir = candidates[i];
                try
                {
                    Directory.CreateDirectory(dir);
                    string probe = Path.Combine(dir, ".write-probe");
                    File.WriteAllText(probe, "ok", Encoding.ASCII);
                    File.Delete(probe);
                    return dir;
                }
                catch
                {
                }
            }
            return Path.Combine(Path.GetTempPath(), "AI-UI-Tuner-WebView2");
        }

        private static void DisableWebExternalDrop(WebView2 web)
        {
            try
            {
                PropertyInfo prop = typeof(WebView2).GetProperty("AllowExternalDrop", BindingFlags.Public | BindingFlags.Instance);
                if (prop != null && prop.CanWrite)
                {
                    prop.SetValue(web, false, null);
                }
            }
            catch
            {
            }
        }

        private static Button MakeButton(string text, bool accent)
        {
            Button btn = new Button
            {
                Content = text,
                Height = 28,
                Margin = new Thickness(2, 2, 2, 2),
                Padding = new Thickness(9, 0, 9, 0),
                Cursor = Cursors.Hand,
                FontSize = 12,
                BorderThickness = new Thickness(1)
            };
            if (accent)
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
            }
            return btn;
        }

        private static Border MakeSeparator()
        {
            return new Border
            {
                Width = 1,
                Height = 18,
                Margin = new Thickness(5, 2, 5, 2),
                Background = new SolidColorBrush(Color.FromRgb(51, 65, 85))
            };
        }

        private string LoadTunerScript()
        {
            if (!string.IsNullOrEmpty(_tunerScript)) return _tunerScript;
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidates = new string[]
            {
                Path.Combine(baseDir, "ai-ui-tuner.js"),
                Path.GetFullPath(Path.Combine(baseDir, "..", "..", "core", "ai-ui-tuner.js"))
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i]))
                {
                    _tunerScript = File.ReadAllText(candidates[i], Encoding.UTF8);
                    return _tunerScript;
                }
            }
            return "";
        }

        private async void OnShellPresetChanged(object sender, SelectionChangedEventArgs e)
        {
            ComboBoxItem item = _shellCombo.SelectedItem as ComboBoxItem;
            if (item == null || !(item.Tag is ShellPreset)) return;
            _shellPreset = (ShellPreset)item.Tag;
            if (!_webReady || _web.CoreWebView2 == null) return;

            try
            {
                await InstallBootstrapScriptAsync();
                if (!_isNativeMode)
                {
                    SetStatus("已切换壳环境为「" + BridgeShims.GetDisplayName(_shellPreset) + "」，正在重新加载页面…");
                    _web.CoreWebView2.Reload();
                }
            }
            catch (Exception ex)
            {
                SetStatus("切换壳环境失败：" + ex.Message);
            }
        }

        private async System.Threading.Tasks.Task InstallBootstrapScriptAsync()
        {
            if (_web.CoreWebView2 == null) return;
            if (!string.IsNullOrEmpty(_bootstrapScriptId))
            {
                try { _web.CoreWebView2.RemoveScriptToExecuteOnDocumentCreated(_bootstrapScriptId); } catch { }
                _bootstrapScriptId = null;
            }
            string script = LoadTunerScript();
            string bootstrap = BridgeShims.BuildBootstrapScript(script, _shellPreset);
            _bootstrapScriptId = await _web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(bootstrap);
        }

        private async void InitWebViewAsync()
        {
            try
            {
                string udf = ResolveUserDataFolder();
                CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, udf, null);
                await _web.EnsureCoreWebView2Async(env);

                await InstallBootstrapScriptAsync();

                _web.CoreWebView2.NavigationCompleted += OnNavigationCompleted;
                _webReady = true;
                _initError = null;
                SetStatus("就绪：支持拖入 Web/Python 项目、HTML 文件，或点「🪟 抓桌面窗口」直接调 Loom 灵动岛等原生软件");

                if (!string.IsNullOrEmpty(_pendingUrl))
                {
                    string targetUrl = _pendingUrl;
                    _pendingUrl = null;
                    NavigateUrl(targetUrl);
                }
                else if (!string.IsNullOrEmpty(_initialTarget))
                {
                    if (_initialTarget.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                        _initialTarget.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    {
                        NavigateUrl(_initialTarget);
                    }
                    else
                    {
                        ImportPath(_initialTarget);
                    }
                }
                else
                {
                    OpenBundledDemo();
                }
            }
            catch (Exception ex)
            {
                _initError = ex.Message;
                SetStatus("WebView2 初始化失败：" + ex.Message);
                FinishSmoke(false, "WebView2 init failed: " + ex.Message);
            }
        }

        private async void OnNavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (!_webReady || _web.CoreWebView2 == null) return;
            try
            {
                string url = _web.CoreWebView2.Source;
                if (!string.IsNullOrEmpty(url) && !url.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                {
                    _urlBox.Text = url;
                }

                bool nativeRoute = !string.IsNullOrEmpty(url) && url.IndexOf("/__ai_ui_tuner_native/", StringComparison.OrdinalIgnoreCase) >= 0;
                bool liveRoute = !string.IsNullOrEmpty(url) && url.IndexOf("/__ai_ui_tuner_live/", StringComparison.OrdinalIgnoreCase) >= 0;
                string nativeFlag = await _web.CoreWebView2.ExecuteScriptAsync("window.__AI_UI_TUNER_NATIVE_MODE__ === true");
                string liveFlag = await _web.CoreWebView2.ExecuteScriptAsync("window.__AI_UI_TUNER_LIVE_MODE__ === true");
                _isNativeMode = nativeRoute || nativeFlag == "true";
                _isLiveMode = liveRoute || liveFlag == "true";
                _copyAnnotatedBtn.Visibility = _isNativeMode ? Visibility.Visible : Visibility.Collapsed;
                if (!_isLiveMode && _liveHighlight != null)
                {
                    _liveHighlight.HideHighlight();
                }

                if (!_isNativeMode && !_isLiveMode)
                {
                    string check = await _web.CoreWebView2.ExecuteScriptAsync("typeof window.__AI_UI_TUNER__");
                    if (check == "\"undefined\"")
                    {
                        string script = LoadTunerScript();
                        await _web.CoreWebView2.ExecuteScriptAsync(BridgeShims.BuildBootstrapScript(script, _shellPreset));
                    }
                    if (_backdropOn) ApplyBackdropSimulation();
                    if (_shellPreset == ShellPreset.AutoWeb)
                    {
                        CheckShimHintAsync();
                    }
                }

                if (_smokeCallback != null && !_smokeDone)
                {
                    StartSmokePoll();
                }
            }
            catch (Exception ex)
            {
                FinishSmoke(false, "NavigationCompleted error: " + ex.Message);
            }
        }

        private async void CheckShimHintAsync()
        {
            try
            {
                string raw = await _web.CoreWebView2.ExecuteScriptAsync("window.__AI_UI_TUNER_SHIM_HINT__ || ''");
                JavaScriptSerializer ser = new JavaScriptSerializer();
                string hint = ser.Deserialize<string>(raw) ?? "";
                if (!string.IsNullOrEmpty(hint))
                {
                    SetStatus(hint);
                }
            }
            catch
            {
            }
        }

        private void StartSmokePoll()
        {
            int ticks = 0;
            DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            timer.Tick += async delegate
            {
                ticks++;
                if (_smokeDone)
                {
                    timer.Stop();
                    return;
                }
                try
                {
                    string resJson = await _web.CoreWebView2.ExecuteScriptAsync(
                        "(function(){return JSON.stringify({tuner:typeof window.__AI_UI_TUNER__,open:!!(window.__AI_UI_TUNER__&&window.__AI_UI_TUNER__.isOpen()),title:document.title,cards:document.querySelectorAll('.card').length,hasWebview:!!(window.chrome&&window.chrome.webview)});})()");
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    string inner = ser.Deserialize<string>(resJson);
                    System.Collections.Generic.Dictionary<string, object> info =
                        ser.Deserialize<System.Collections.Generic.Dictionary<string, object>>(inner);

                    string tunerType = Convert.ToString(info["tuner"]);
                    int cards = Convert.ToInt32(info["cards"]);
                    bool hasWebview = Convert.ToBoolean(info["hasWebview"]);
                    string title = Convert.ToString(info["title"]);

                    if ((tunerType == "object" && cards > 0 && !hasWebview) || ticks >= 24)
                    {
                        timer.Stop();
                        string summary = string.Format("tuner={0} cards={1} hasWebview={2} title={3}", tunerType, cards, hasWebview, title);
                        bool ok = tunerType == "object" && cards > 0 && !hasWebview;
                        FinishSmoke(ok, summary);
                    }
                }
                catch (Exception ex)
                {
                    if (ticks >= 24)
                    {
                        timer.Stop();
                        FinishSmoke(false, "Smoke poll exception: " + ex.Message);
                    }
                }
            };
            timer.Start();
        }

        private void FinishSmoke(bool ok, string msg)
        {
            if (_smokeCallback == null || _smokeDone) return;
            _smokeDone = true;
            _smokeCallback(ok, msg);
            Close();
        }

        private bool EnsureWebReady()
        {
            if (_webReady && _web.CoreWebView2 != null) return true;
            if (!string.IsNullOrEmpty(_initError))
            {
                SetStatus("无法执行操作，WebView2 未初始化：" + _initError);
            }
            else
            {
                SetStatus("WebView2 正在初始化，请稍候 1 秒后再试…");
            }
            return false;
        }

        private void EnsureStaticServer(string rootDir)
        {
            if (_staticServer == null)
            {
                _staticServer = new StaticServer(rootDir);
            }
            else if (!string.IsNullOrEmpty(rootDir) && Directory.Exists(rootDir))
            {
                _staticServer.SetRoot(rootDir);
            }
            _staticServer.EnableSpaFallback = _spaFallback;
            _staticServer.ApiProxyPrefix = _apiProxyPrefix;
            _staticServer.ApiProxyTarget = _apiProxyTarget;
            _staticServer.OnLiveHighlight = delegate(int x, int y, int w, int h, bool show)
            {
                Dispatcher.BeginInvoke((Action)delegate
                {
                    if (_liveHighlight == null) _liveHighlight = new LiveHighlightOverlay();
                    if (show && _isLiveMode) _liveHighlight.ShowPhysicalRect(x, y, w, h);
                    else _liveHighlight.HideHighlight();
                });
            };
        }

        private void OpenLiveBridgeDialog()
        {
            LiveBridgeDialog dlg = new LiveBridgeDialog(this, _currentProjectDir);
            if (dlg.ShowDialog() != true || string.IsNullOrEmpty(dlg.SelectedBridgeUrl)) return;

            StopDevServer();
            EnsureStaticServer(null);
            _staticServer.LiveBridgeTarget = dlg.SelectedBridgeUrl;
            _isNativeMode = false;
            _isLiveMode = true;
            _copyAnnotatedBtn.Visibility = Visibility.Collapsed;
            SetStatus("已连接实时热调目标：" + dlg.SelectedSummary);
            NavigateUrl(_staticServer.LiveTunerUrl);
        }

        private void OpenBridgeWizard()
        {
            BridgeWizardDialog dlg = new BridgeWizardDialog(this, _currentProjectDir);
            bool? ok = dlg.ShowDialog();
            if (ok == true && dlg.OpenLiveConnectAfter)
            {
                OpenLiveBridgeDialog();
            }
        }

        private void OpenBundledDemo()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string demoDir = Path.Combine(baseDir, "demo");
            if (!Directory.Exists(demoDir))
            {
                demoDir = Path.GetFullPath(Path.Combine(baseDir, "..", "..", "demo"));
            }
            if (Directory.Exists(demoDir) && File.Exists(Path.Combine(demoDir, "index.html")))
            {
                ImportPath(demoDir);
            }
            else if (EnsureWebReady())
            {
                _web.CoreWebView2.NavigateToString(
                    "<html><body style='margin:0;min-height:100vh;display:grid;place-items:center;background:#0b0f17;color:#e2e8f0;font-family:sans-serif;'>" +
                    "<div style='text-align:center'><h2>将项目文件夹 / HTML / Python 文件拖放到此窗口</h2><p style='color:#94a3b8'>或点击上方「🪟 抓桌面窗口」调整任意原生桌面 UI</p></div>" +
                    "</body></html>");
            }
        }

        private void OpenWindowPicker()
        {
            WindowPickerDialog dlg = new WindowPickerDialog(this);
            bool? ok = dlg.ShowDialog();
            if (ok != true) return;

            try
            {
                string summary;
                byte[] payloadBytes;
                if (dlg.ResultMode == PickerResultMode.WindowHandle)
                {
                    payloadBytes = NativeWindowCapture.CaptureWindowToJson(dlg.SelectedHwnd, this, out summary);
                }
                else if (dlg.ResultMode == PickerResultMode.BitmapImage && dlg.SelectedBitmap != null)
                {
                    using (dlg.SelectedBitmap)
                    {
                        payloadBytes = NativeWindowCapture.BuildFromBitmapToJson(dlg.SelectedBitmap, dlg.SelectedImageTitle, out summary);
                    }
                }
                else
                {
                    return;
                }

                StopDevServer();
                EnsureStaticServer(null);
                _staticServer.SetNativeCapturePayload(payloadBytes);
                _isNativeMode = true;
                _copyAnnotatedBtn.Visibility = Visibility.Visible;
                SetStatus(summary);
                NavigateUrl(_staticServer.NativeTunerUrl);
            }
            catch (Exception ex)
            {
                SetStatus("抓取窗口失败：" + ex.Message);
            }
        }

        private void OpenLaunchConfig()
        {
            LaunchConfigDialog dlg = new LaunchConfigDialog(
                this,
                _currentProjectDir,
                _currentStartCmd,
                _apiProxyPrefix,
                _apiProxyTarget,
                _spaFallback);

            if (dlg.ShowDialog() != true) return;

            _apiProxyPrefix = dlg.ApiProxyPrefix;
            _apiProxyTarget = dlg.ApiProxyTarget;
            _spaFallback = dlg.EnableSpaFallback;
            if (_staticServer != null)
            {
                _staticServer.ApiProxyPrefix = _apiProxyPrefix;
                _staticServer.ApiProxyTarget = _apiProxyTarget;
                _staticServer.EnableSpaFallback = _spaFallback;
            }

            if (dlg.Action == LaunchDialogAction.StartCustomCommand)
            {
                _currentProjectDir = dlg.WorkDir;
                _currentStartCmd = dlg.CustomCommand;
                StartDevCommand(dlg.WorkDir, dlg.CustomCommand);
            }
            else if (dlg.Action == LaunchDialogAction.ApplyStaticOptions)
            {
                string proxyInfo = string.IsNullOrEmpty(_apiProxyTarget)
                    ? "已关闭 API 代理"
                    : ("API 代理 " + _apiProxyPrefix + " -> " + _apiProxyTarget);
                SetStatus("静态服务设置已更新：SPA 回退=" + (_spaFallback ? "开" : "关") + " · " + proxyInfo);
                if (_webReady && _web.CoreWebView2 != null && !_isNativeMode)
                {
                    _web.CoreWebView2.Reload();
                }
            }
        }

        private void PickFolder()
        {
            using (WinForms.FolderBrowserDialog dlg = new WinForms.FolderBrowserDialog())
            {
                dlg.Description = "选择前端或 Python Web 项目文件夹（支持 HTML、dist、React/Vue、Gradio/Streamlit 等）";
                if (!string.IsNullOrEmpty(_currentProjectDir) && Directory.Exists(_currentProjectDir))
                {
                    dlg.SelectedPath = _currentProjectDir;
                }
                if (dlg.ShowDialog() == WinForms.DialogResult.OK)
                {
                    ImportPath(dlg.SelectedPath);
                }
            }
        }

        private void PickHtmlOrPyFile()
        {
            using (WinForms.OpenFileDialog dlg = new WinForms.OpenFileDialog())
            {
                dlg.Filter = "HTML / Python UI (*.html;*.htm;*.py)|*.html;*.htm;*.py|所有文件 (*.*)|*.*";
                if (dlg.ShowDialog() == WinForms.DialogResult.OK)
                {
                    ImportPath(dlg.FileName);
                }
            }
        }

        private void ImportPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            DetectedProject proj = ProjectDetector.Detect(path);
            if (proj.Mode == ProjectMode.Unknown)
            {
                SetStatus("未能识别为 Web/Python 前端项目：" + path + "（可用「⚙️ 启动/代理」自定义命令，或用「🪟 抓桌面窗口」抓取其原生界面）");
                return;
            }

            _currentProjectDir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);

            if (proj.Mode == ProjectMode.StaticDir || proj.Mode == ProjectMode.HtmlFile)
            {
                StopDevServer();
                EnsureStaticServer(proj.RootDir);
                string url = _staticServer.BaseUrl + proj.EntryPath;
                SetStatus("已挂载本地项目：" + proj.RootDir + " -> " + url + "（SPA 回退=" + (_spaFallback ? "开" : "关") + "）");
                NavigateUrl(url);
                return;
            }

            if (proj.Mode == ProjectMode.DevServer)
            {
                if (!proj.HasNodeModules)
                {
                    SetStatus("检测到前端工程（" + proj.FrameworkHint + "）但缺少 node_modules，请先安装依赖或在「⚙️ 启动/代理」手动启动：" + proj.RootDir);
                    return;
                }
                _currentStartCmd = proj.StartCommand;
                StartDevCommand(proj.RootDir, proj.StartCommand);
                return;
            }

            if (proj.Mode == ProjectMode.PythonApp)
            {
                _currentStartCmd = proj.StartCommand;
                SetStatus("识别到 Python Web UI（" + proj.FrameworkHint + "），正在启动：" + proj.StartCommand);
                StartDevCommand(proj.RootDir, proj.StartCommand);
            }
        }

        private void StartDevCommand(string dir, string commandLine)
        {
            StopDevServer();
            _devServer = new DevServerRunner();
            _devServer.OnOutputLine += delegate(string line)
            {
                Dispatcher.BeginInvoke((Action)delegate { SetStatus("[dev] " + line); });
            };
            _devServer.OnUrlDetected += delegate(string url)
            {
                Dispatcher.BeginInvoke((Action)delegate
                {
                    SetStatus("开发服务器已就绪：" + url);
                    NavigateUrl(url);
                });
            };
            _devServer.OnExited += delegate(int code)
            {
                Dispatcher.BeginInvoke((Action)delegate
                {
                    _stopServerBtn.Visibility = Visibility.Collapsed;
                    if (code != 0) SetStatus("开发服务器已退出 (code=" + code + ")");
                });
            };

            _stopServerBtn.Visibility = Visibility.Visible;
            SetStatus("正在启动 " + commandLine + " (" + dir + ") ...");
            _devServer.StartCommand(dir, commandLine);
        }

        private void StopDevServer()
        {
            if (_devServer != null)
            {
                _devServer.Stop();
                _devServer.Dispose();
                _devServer = null;
            }
            _stopServerBtn.Visibility = Visibility.Collapsed;
        }

        private void NavigateUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            string clean = url.Trim();
            if (!clean.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
                !clean.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            {
                clean = "http://" + clean;
            }
            _urlBox.Text = clean;
            if (!EnsureWebReady())
            {
                _pendingUrl = clean;
                return;
            }
            _web.CoreWebView2.Navigate(clean);
        }

        private void SetViewportWidth(double width)
        {
            if (double.IsNaN(width))
            {
                _stageHost.Width = double.NaN;
                _stageHost.HorizontalAlignment = HorizontalAlignment.Stretch;
                _stageHost.BorderThickness = new Thickness(0);
                SetStatus("视口：自适应窗口宽度");
            }
            else
            {
                _stageHost.Width = width;
                _stageHost.HorizontalAlignment = HorizontalAlignment.Center;
                _stageHost.BorderThickness = new Thickness(1, 0, 1, 0);
                SetStatus("视口已切换为 " + Math.Round(width) + "px");
            }
        }

        private async void ApplyBackdropSimulation()
        {
            if (!EnsureWebReady() || _isNativeMode) return;
            string js = _backdropOn
                ? "(function(){var s=document.getElementById('ai-tuner-backdrop-sim');if(!s){s=document.createElement('style');s.id='ai-tuner-backdrop-sim';s.textContent='html,body{background:radial-gradient(60% 50% at 20% 20%,rgba(34,211,238,0.45),transparent 65%),radial-gradient(60% 55% at 82% 72%,rgba(99,102,241,0.48),transparent 68%),#07101f!important;}';document.head.appendChild(s);}})();"
                : "(function(){var s=document.getElementById('ai-tuner-backdrop-sim');if(s)s.remove();})();";
            try { await _web.CoreWebView2.ExecuteScriptAsync(js); } catch { }
        }

        private async void ToggleTuner()
        {
            if (!EnsureWebReady()) return;
            if (_isNativeMode)
            {
                SetStatus("当前处于原生桌面窗口批注模式（直接在画布上点选 UIA 控件或自由框选即可）");
                return;
            }
            if (_isLiveMode)
            {
                SetStatus("当前处于实时热调模式（在左侧控件树或线框图选中控件，拖动滑块即可实时改真机）");
                return;
            }
            try
            {
                string res = await _web.CoreWebView2.ExecuteScriptAsync("window.__AI_UI_TUNER__ ? String(window.__AI_UI_TUNER__.toggle()) : 'missing'");
                if (res == "\"missing\"")
                {
                    string script = LoadTunerScript();
                    if (!string.IsNullOrEmpty(script))
                    {
                        await _web.CoreWebView2.ExecuteScriptAsync(BridgeShims.BuildBootstrapScript(script, _shellPreset));
                    }
                }
            }
            catch (Exception ex)
            {
                SetStatus("切换调参台失败：" + ex.Message);
            }
        }

        private async System.Threading.Tasks.Task<string> FetchExportPatchAsync(string imageFileName)
        {
            if (!EnsureWebReady()) return "";
            try
            {
                string js;
                if (!string.IsNullOrEmpty(imageFileName) && _isNativeMode)
                {
                    JavaScriptSerializer serArg = new JavaScriptSerializer();
                    js = "window.__AI_UI_TUNER__ ? window.__AI_UI_TUNER__.exportPatch(" + serArg.Serialize(imageFileName) + ") : ''";
                }
                else
                {
                    js = "window.__AI_UI_TUNER__ ? window.__AI_UI_TUNER__.exportPatch() : ''";
                }
                string raw = await _web.CoreWebView2.ExecuteScriptAsync(js);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                return ser.Deserialize<string>(raw) ?? "";
            }
            catch
            {
                return "";
            }
        }

        private async System.Threading.Tasks.Task<byte[]> FetchAnnotatedPngBytesAsync()
        {
            if (!EnsureWebReady() || !_isNativeMode) return null;
            try
            {
                string raw = await _web.CoreWebView2.ExecuteScriptAsync(
                    "window.__AI_UI_TUNER__ && window.__AI_UI_TUNER__.exportAnnotatedPng ? window.__AI_UI_TUNER__.exportAnnotatedPng() : ''");
                JavaScriptSerializer ser = new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024 };
                string dataUrl = ser.Deserialize<string>(raw) ?? "";
                int comma = dataUrl.IndexOf(',');
                if (comma < 0) return null;
                return Convert.FromBase64String(dataUrl.Substring(comma + 1));
            }
            catch
            {
                return null;
            }
        }

        private async void CopyAnnotatedImageToClipboard()
        {
            byte[] png = await FetchAnnotatedPngBytesAsync();
            if (png == null || png.Length == 0)
            {
                SetStatus("无法生成标注图，请确认已加载原生窗口截图");
                return;
            }
            try
            {
                using (MemoryStream ms = new MemoryStream(png))
                {
                    BitmapImage bi = new BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.StreamSource = ms;
                    bi.EndInit();
                    bi.Freeze();
                    Clipboard.SetImage(bi);
                }
                SetStatus("已复制带编号标注截图到剪贴板，可直接粘贴到对话里给 AI 看");
            }
            catch (Exception ex)
            {
                SetStatus("复制标注图失败：" + ex.Message);
            }
        }

        private async void CopyPatchToClipboard()
        {
            string patch = await FetchExportPatchAsync(null);
            if (string.IsNullOrEmpty(patch))
            {
                SetStatus("当前页面尚未加载调参台或暂无可导出内容");
                return;
            }
            Clipboard.SetText(patch);
            if (_isNativeMode)
            {
                SetStatus("已复制原生 UI 改码单到剪贴板（可再点「🖼️ 复制标注图」或「💾 存改码单」一起导出图片）");
            }
            else
            {
                SetStatus("已复制 AI 精准改码单到剪贴板，直接粘贴给 AI 即可");
            }
        }

        private async void SavePatchToFile()
        {
            using (WinForms.SaveFileDialog dlg = new WinForms.SaveFileDialog())
            {
                dlg.FileName = "ui-patch.md";
                dlg.Filter = "Markdown 文件 (*.md)|*.md|所有文件 (*.*)|*.*";
                if (!string.IsNullOrEmpty(_currentProjectDir) && Directory.Exists(_currentProjectDir))
                {
                    dlg.InitialDirectory = _currentProjectDir;
                }
                if (dlg.ShowDialog() != WinForms.DialogResult.OK) return;

                string mdPath = dlg.FileName;
                string imgFileName = null;
                string imgPath = null;
                if (_isNativeMode)
                {
                    string dir = Path.GetDirectoryName(mdPath);
                    string stem = Path.GetFileNameWithoutExtension(mdPath);
                    imgFileName = stem + "-annotated.png";
                    imgPath = Path.Combine(dir, imgFileName);
                }

                string patch = await FetchExportPatchAsync(imgFileName);
                if (string.IsNullOrEmpty(patch))
                {
                    SetStatus("当前没有可保存的改码单");
                    return;
                }

                File.WriteAllText(mdPath, patch, Encoding.UTF8);

                if (_isNativeMode && !string.IsNullOrEmpty(imgPath))
                {
                    byte[] png = await FetchAnnotatedPngBytesAsync();
                    if (png != null && png.Length > 0)
                    {
                        File.WriteAllBytes(imgPath, png);
                        SetStatus("已双文件导出：" + mdPath + " + " + imgPath);
                        return;
                    }
                }
                SetStatus("已保存改码单至：" + mdPath);
            }
        }

        private void SetStatus(string msg)
        {
            _statusText.Text = msg;
        }

        private void OnWindowDragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void OnWindowDrop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files != null && files.Length > 0)
            {
                ImportPath(files[0]);
            }
        }

        private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_liveHighlight != null)
            {
                try { _liveHighlight.Close(); } catch { }
                _liveHighlight = null;
            }
            StopDevServer();
            if (_staticServer != null)
            {
                _staticServer.Dispose();
                _staticServer = null;
            }
        }
    }
}
