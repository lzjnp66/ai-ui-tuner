using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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
        private bool _webReady;
        private bool _backdropOn;

        public MainWindow(string initialTarget)
        {
            _initialTarget = initialTarget;
            Title = "AI UI Tuner — 通用前端 UI 调参工作台";
            Width = 1380;
            Height = 860;
            MinWidth = 960;
            MinHeight = 620;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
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
                Width = 270,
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

            // Viewport presets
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

            // Transparent UI backdrop toggle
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
                Text = "就绪：支持直接拖入项目文件夹 / HTML 文件，或输入 localhost URL",
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184))
            };
            statusBorder.Child = _statusText;
            Grid.SetRow(statusBorder, 2);
            root.Children.Add(statusBorder);

            Content = root;
            Loaded += delegate { InitWebViewAsync(); };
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

        private async void InitWebViewAsync()
        {
            try
            {
                string udf = Path.Combine(Path.GetTempPath(), "AI-UI-Tuner-WebView2");
                CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, udf, null);
                await _web.EnsureCoreWebView2Async(env);

                string script = LoadTunerScript();
                if (!string.IsNullOrEmpty(script))
                {
                    string bootstrap = "window.__AI_UI_TUNER_AUTO_OPEN__ = true;\n" + script;
                    await _web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(bootstrap);
                }

                _web.CoreWebView2.NavigationCompleted += OnNavigationCompleted;
                _webReady = true;

                if (!string.IsNullOrEmpty(_initialTarget))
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
                SetStatus("WebView2 初始化失败（请确认已安装 Edge WebView2 Runtime）：" + ex.Message);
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
                        await _web.CoreWebView2.ExecuteScriptAsync("window.__AI_UI_TUNER_AUTO_OPEN__ = true;\n" + script);
                    }
                }
                if (_backdropOn) ApplyBackdropSimulation();
            }
            catch
            {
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
            else if (_webReady && _web.CoreWebView2 != null)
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
                dlg.Description = "选择前端项目文件夹（静态页面目录、dist、React/Vue/Vite 工程均可）";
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
                SetStatus("已挂载本地静态项目：" + proj.RootDir + " -> " + url);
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
            if (_webReady && _web.CoreWebView2 != null)
            {
                _web.CoreWebView2.Navigate(clean);
            }
        }

        private void SetViewportWidth(double width)
        {
            if (double.IsNaN(width))
            {
                _stageHost.Width = double.NaN;
                _stageHost.HorizontalAlignment = HorizontalAlignment.Stretch;
                _stageHost.BorderThickness = new Thickness(0);
            }
            else
            {
                _stageHost.Width = width;
                _stageHost.HorizontalAlignment = HorizontalAlignment.Center;
                _stageHost.BorderThickness = new Thickness(1, 0, 1, 0);
            }
        }

        private async void ApplyBackdropSimulation()
        {
            if (!_webReady || _web.CoreWebView2 == null) return;
            string js = _backdropOn
                ? "(function(){var s=document.getElementById('ai-tuner-backdrop-sim');if(!s){s=document.createElement('style');s.id='ai-tuner-backdrop-sim';s.textContent='html,body{background:radial-gradient(60% 50% at 20% 20%,rgba(34,211,238,0.45),transparent 65%),radial-gradient(60% 55% at 82% 72%,rgba(99,102,241,0.48),transparent 68%),#07101f!important;}';document.head.appendChild(s);}})();"
                : "(function(){var s=document.getElementById('ai-tuner-backdrop-sim');if(s)s.remove();})();";
            try { await _web.CoreWebView2.ExecuteScriptAsync(js); } catch { }
        }

        private async void ToggleTuner()
        {
            if (!_webReady || _web.CoreWebView2 == null) return;
            try
            {
                await _web.CoreWebView2.ExecuteScriptAsync("window.__AI_UI_TUNER__ && window.__AI_UI_TUNER__.toggle();");
            }
            catch { }
        }

        private async System.Threading.Tasks.Task<string> FetchExportPatchAsync()
        {
            if (!_webReady || _web.CoreWebView2 == null) return "";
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
