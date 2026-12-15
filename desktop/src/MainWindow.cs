using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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
        private readonly CheckBox _backdropCheck;

        private StaticServer _staticServer;
        private DevServerRunner _devServer;
        private string _tunerScript;
        private string _currentProjectDir;
        private string _initialTarget;
        private string _pendingUrl;
        private bool _webReady;
        private bool _backdropOn;
        private string _initError;

        private readonly Action<bool, string> _smokeCallback;
        private bool _smokeDone;

        public MainWindow(string initialTarget) : this(initialTarget, null)
        {
        }

        public MainWindow(string initialTarget, Action<bool, string> smokeCallback)
        {
            _initialTarget = initialTarget;
            _smokeCallback = smokeCallback;
            Title = "AI UI Tuner — 通用前端 UI 调参工作台";
            MinWidth = 960;
            MinHeight = 620;

            Rect area = SystemParameters.WorkArea;
            Width = Math.Min(1340, Math.Max(MinWidth, area.Width - 20));
            Height = Math.Min(820, Math.Max(MinHeight, area.Height - 20));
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
                Padding = new Thickness(10, 8, 10, 8)
            };

            WrapPanel toolbar = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };

            Button btnOpenFolder = MakeButton("📂 导入项目", true);
            btnOpenFolder.ToolTip = "选择前端项目文件夹（支持 E:\\loom、penguin-wall2\\ui、dist 或 React/Vue 工程）";
            btnOpenFolder.Click += delegate { PickFolder(); };
            toolbar.Children.Add(btnOpenFolder);

            Button btnOpenFile = MakeButton("📄 打开 HTML", false);
            btnOpenFile.Click += delegate { PickHtmlFile(); };
            toolbar.Children.Add(btnOpenFile);

            Button btnDemo = MakeButton("演示页", false);
            btnDemo.Click += delegate { OpenBundledDemo(); };
            toolbar.Children.Add(btnDemo);

            _urlBox = new TextBox
            {
                Width = 260,
                Height = 28,
                Margin = new Thickness(6, 2, 4, 2),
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
                Margin = new Thickness(8, 2, 6, 2)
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
                Margin = new Thickness(3, 2, 3, 2),
                Padding = new Thickness(10, 0, 10, 0),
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
                Margin = new Thickness(6, 2, 6, 2),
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

        private static string BuildBootstrapScript(string tunerScript)
        {
            // Mask window.chrome.webview so WebView2-hosted apps (e.g. Loom / penguin-wall2)
            // enter standalone preview/mock mode instead of waiting forever for a C# backend host.
            string shim =
                "(function(){\n" +
                "  try{\n" +
                "    if(window.chrome && window.chrome.webview){\n" +
                "      try{ Object.defineProperty(window.chrome,'webview',{value:undefined,configurable:true}); }catch(_){}\n" +
                "      if(window.chrome && window.chrome.webview){\n" +
                "        var cloned={};\n" +
                "        var ks=Object.keys(window.chrome);\n" +
                "        for(var i=0;i<ks.length;i++){ if(ks[i]!=='webview') cloned[ks[i]]=window.chrome[ks[i]]; }\n" +
                "        try{ Object.defineProperty(window,'chrome',{value:cloned,configurable:true}); }catch(_){ try{ window.chrome=cloned; }catch(__){} }\n" +
                "      }\n" +
                "    }\n" +
                "  }catch(_){}\n" +
                "})();\n" +
                "window.__AI_UI_TUNER_AUTO_OPEN__ = true;\n";
            return shim + (tunerScript ?? "");
        }

        private async void InitWebViewAsync()
        {
            try
            {
                string udf = ResolveUserDataFolder();
                CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, udf, null);
                await _web.EnsureCoreWebView2Async(env);

                string script = LoadTunerScript();
                if (!string.IsNullOrEmpty(script))
                {
                    await _web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(BuildBootstrapScript(script));
                }

                _web.CoreWebView2.NavigationCompleted += OnNavigationCompleted;
                _webReady = true;
                _initError = null;
                SetStatus("就绪：支持直接拖入项目文件夹 / HTML 文件（如 E:\\loom），或输入 localhost URL");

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
                string check = await _web.CoreWebView2.ExecuteScriptAsync("typeof window.__AI_UI_TUNER__");
                if (check == "\"undefined\"")
                {
                    string script = LoadTunerScript();
                    if (!string.IsNullOrEmpty(script))
                    {
                        await _web.CoreWebView2.ExecuteScriptAsync(BuildBootstrapScript(script));
                    }
                }
                if (_backdropOn) ApplyBackdropSimulation();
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
                    "<div style='text-align:center'><h2>将项目文件夹或 HTML 文件拖放到此窗口</h2><p style='color:#94a3b8'>或点击上方「导入项目」/ 输入 localhost 地址</p></div>" +
                    "</body></html>");
            }
        }

        private void PickFolder()
        {
            using (WinForms.FolderBrowserDialog dlg = new WinForms.FolderBrowserDialog())
            {
                dlg.Description = "选择前端项目文件夹（支持 E:\\loom、penguin-wall2\\ui、dist 或 React/Vue 工程）";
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

        private void PickHtmlFile()
        {
            using (WinForms.OpenFileDialog dlg = new WinForms.OpenFileDialog())
            {
                dlg.Filter = "HTML 页面 (*.html;*.htm)|*.html;*.htm|所有文件 (*.*)|*.*";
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
                SetStatus("未能识别为前端项目：" + path + "（目录中未找到 index.html 或含 dev 脚本的 package.json）");
                return;
            }

            _currentProjectDir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);

            if (proj.Mode == ProjectMode.StaticDir || proj.Mode == ProjectMode.HtmlFile)
            {
                StopDevServer();
                if (_staticServer == null)
                {
                    _staticServer = new StaticServer(proj.RootDir);
                }
                else
                {
                    _staticServer.SetRoot(proj.RootDir);
                }
                string url = _staticServer.BaseUrl + proj.EntryPath;
                SetStatus("已挂载本地项目：" + proj.RootDir + " -> " + url + "（提示：点工作台顶部「正常操作」或按住 Alt 可点击页内导航）");
                NavigateUrl(url);
                return;
            }

            if (proj.Mode == ProjectMode.DevServer)
            {
                if (!proj.HasNodeModules)
                {
                    SetStatus("检测到前端工程但缺少 node_modules，请先在项目目录执行 npm install：" + proj.RootDir);
                    return;
                }
                StartDevServer(proj.RootDir, proj.DevScript);
            }
        }

        private void StartDevServer(string dir, string scriptName)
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
            SetStatus("正在启动 npm run " + scriptName + " (" + dir + ") ...");
            _devServer.Start(dir, scriptName);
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
            if (!EnsureWebReady()) return;
            string js = _backdropOn
                ? "(function(){var s=document.getElementById('ai-tuner-backdrop-sim');if(!s){s=document.createElement('style');s.id='ai-tuner-backdrop-sim';s.textContent='html,body{background:radial-gradient(60% 50% at 20% 20%,rgba(34,211,238,0.45),transparent 65%),radial-gradient(60% 55% at 82% 72%,rgba(99,102,241,0.48),transparent 68%),#07101f!important;}';document.head.appendChild(s);}})();"
                : "(function(){var s=document.getElementById('ai-tuner-backdrop-sim');if(s)s.remove();})();";
            try { await _web.CoreWebView2.ExecuteScriptAsync(js); } catch { }
        }

        private async void ToggleTuner()
        {
            if (!EnsureWebReady()) return;
            try
            {
                string res = await _web.CoreWebView2.ExecuteScriptAsync("window.__AI_UI_TUNER__ ? String(window.__AI_UI_TUNER__.toggle()) : 'missing'");
                if (res == "\"missing\"")
                {
                    string script = LoadTunerScript();
                    if (!string.IsNullOrEmpty(script))
                    {
                        await _web.CoreWebView2.ExecuteScriptAsync(BuildBootstrapScript(script));
                    }
                }
            }
            catch (Exception ex)
            {
                SetStatus("切换调参台失败：" + ex.Message);
            }
        }

        private async System.Threading.Tasks.Task<string> FetchExportPatchAsync()
        {
            if (!EnsureWebReady()) return "";
            try
            {
                string raw = await _web.CoreWebView2.ExecuteScriptAsync(
                    "window.__AI_UI_TUNER__ ? window.__AI_UI_TUNER__.exportPatch() : ''");
                JavaScriptSerializer ser = new JavaScriptSerializer();
                return ser.Deserialize<string>(raw) ?? "";
            }
            catch
            {
                return "";
            }
        }

        private async void CopyPatchToClipboard()
        {
            string patch = await FetchExportPatchAsync();
            if (string.IsNullOrEmpty(patch))
            {
                SetStatus("当前页面尚未加载调参台或暂无可导出内容");
                return;
            }
            Clipboard.SetText(patch);
            SetStatus("已复制 AI 精准改码单到剪贴板，直接粘贴给 AI 即可");
        }

        private async void SavePatchToFile()
        {
            string patch = await FetchExportPatchAsync();
            if (string.IsNullOrEmpty(patch))
            {
                SetStatus("当前没有可保存的改码单");
                return;
            }
            using (WinForms.SaveFileDialog dlg = new WinForms.SaveFileDialog())
            {
                dlg.FileName = "ui-patch.md";
                dlg.Filter = "Markdown 文件 (*.md)|*.md|所有文件 (*.*)|*.*";
                if (!string.IsNullOrEmpty(_currentProjectDir) && Directory.Exists(_currentProjectDir))
                {
                    dlg.InitialDirectory = _currentProjectDir;
                }
                if (dlg.ShowDialog() == WinForms.DialogResult.OK)
                {
                    File.WriteAllText(dlg.FileName, patch, Encoding.UTF8);
                    SetStatus("已保存改码单至：" + dlg.FileName);
                }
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
            StopDevServer();
            if (_staticServer != null)
            {
                _staticServer.Dispose();
                _staticServer = null;
            }
        }
    }
}
