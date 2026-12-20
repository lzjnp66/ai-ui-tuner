using System;
using System.Collections.Generic;
using System.Drawing;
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
using MediaColor = System.Windows.Media.Color;

namespace AiUiTuner
{
    internal sealed class MainWindow : Window
    {
        private readonly WebView2 _web;
        private readonly Border _stageHost;
        private readonly WrapPanel _proBar;
        private readonly Border _proBarBorder;
        private readonly TextBox _urlBox;
        private readonly TextBlock _statusText;
        private readonly TextBlock _modePillText;
        private readonly Button _compareBtn;
        private readonly Button _sendAiBtn;
        private readonly Button _proToggleBtn;
        private readonly Button _stopServerBtn;
        private readonly Button _copyAnnotatedBtn;
        private readonly CheckBox _backdropCheck;
        private readonly ComboBox _shellCombo;
        private readonly DispatcherTimer _hudTimer;

        private StaticServer _staticServer;
        private DevServerRunner _devServer;
        private UserPrefsData _prefs;
        private string _tunerScript;
        private string _currentProjectDir;
        private string _currentStartCmd;
        private string _initialTarget;
        private string _pendingUrl;
        private bool _webReady;
        private bool _backdropOn;
        private bool _isHomeMode;
        private bool _isNativeMode;
        private bool _isLiveMode;
        private bool _comparingState;
        private string _initError;
        private string _bootstrapScriptId;
        private ShellPreset _shellPreset = ShellPreset.AutoWeb;
        private bool _spaFallback = true;
        private string _apiProxyPrefix = "/api";
        private string _apiProxyTarget = "";
        private int _liveBridgePid;
        private string _liveBridgeTitle = "";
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
            _prefs = UserPrefsStore.Load();

            Title = "AI UI Tuner v1.4.0 — 零门槛可视化界面改图工具";
            MinWidth = 960;
            MinHeight = 620;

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

            Background = new SolidColorBrush(MediaColor.FromRgb(11, 15, 23));
            Foreground = new SolidColorBrush(MediaColor.FromRgb(226, 232, 240));
            AllowDrop = true;
            DragOver += OnWindowDragOver;
            Drop += OnWindowDrop;
            PreviewKeyDown += OnWindowPreviewKeyDown;
            Closing += OnWindowClosing;

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Row 0: Simple Top Toolbar (default 6 intuitive actions)
            Border simpleBorder = new Border
            {
                Background = new SolidColorBrush(MediaColor.FromRgb(16, 23, 35)),
                BorderBrush = new SolidColorBrush(MediaColor.FromRgb(38, 50, 70)),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(10, 7, 10, 7)
            };

            Grid simpleGrid = new Grid();
            simpleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            simpleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            simpleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel leftOps = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Button btnHome = MakeButton("🏠 首页", false);
            btnHome.ToolTip = "回到开始引导页";
            btnHome.Click += delegate { OpenHome(); };
            leftOps.Children.Add(btnHome);

            Button btnSwitch = MakeButton("📂 换个界面 ▾", false);
            btnSwitch.Margin = new Thickness(4, 2, 2, 2);
            btnSwitch.ToolTip = "抓软件窗口、粘贴截图、打开文件夹或体验示例页";
            btnSwitch.Click += delegate { ShowSwitchMenu(btnSwitch); };
            leftOps.Children.Add(btnSwitch);

            Grid.SetColumn(leftOps, 0);
            simpleGrid.Children.Add(leftOps);

            Border modePill = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(MediaColor.FromRgb(22, 33, 50)),
                BorderBrush = new SolidColorBrush(MediaColor.FromRgb(51, 65, 85)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(12, 4, 12, 4)
            };
            _modePillText = new TextBlock
            {
                Text = "首页 · 选择要改的界面",
                FontSize = 12,
                Foreground = new SolidColorBrush(MediaColor.FromRgb(186, 230, 253))
            };
            modePill.Child = _modePillText;
            Grid.SetColumn(modePill, 1);
            simpleGrid.Children.Add(modePill);

            StackPanel rightOps = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Button btnUndo = MakeButton("↩️ 撤销", false);
            btnUndo.ToolTip = "撤销上一步修改 (Ctrl+Z)";
            btnUndo.Click += delegate { TriggerUndo(); };
            rightOps.Children.Add(btnUndo);

            _compareBtn = MakeButton("👁 看改前", false);
            _compareBtn.ToolTip = "切换查看修改前后的对比效果";
            _compareBtn.Click += delegate { TriggerCompareToggle(); };
            rightOps.Children.Add(_compareBtn);

            _sendAiBtn = MakeButton("📋 发给 AI", true);
            _sendAiBtn.Margin = new Thickness(4, 2, 4, 2);
            _sendAiBtn.ToolTip = "一键生成带指令的修改清单并复制给 AI";
            _sendAiBtn.Click += delegate { HandleSendToAi(); };
            rightOps.Children.Add(_sendAiBtn);

            _proToggleBtn = MakeButton(_prefs.ProMode ? "🔧 专业工具 ▴" : "🔧 专业工具 ▾", false);
            _proToggleBtn.ToolTip = "展开或收起网址、视口、壳垫片、代理、真机热调等高级功能";
            _proToggleBtn.Click += delegate { ToggleProMode(); };
            rightOps.Children.Add(_proToggleBtn);

            Grid.SetColumn(rightOps, 2);
            simpleGrid.Children.Add(rightOps);

            simpleBorder.Child = simpleGrid;
            Grid.SetRow(simpleBorder, 0);
            root.Children.Add(simpleBorder);

            // Row 1: Collapsible Professional Toolbar (retains 100% of v1.3.0 capabilities)
            _proBarBorder = new Border
            {
                Background = new SolidColorBrush(MediaColor.FromRgb(19, 26, 38)),
                BorderBrush = new SolidColorBrush(MediaColor.FromRgb(40, 52, 72)),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(10, 6, 10, 6),
                Visibility = _prefs.ProMode ? Visibility.Visible : Visibility.Collapsed
            };
            _proBar = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };

            Button btnOpenFolder = MakeButton("📂 导入项目", false);
            btnOpenFolder.ToolTip = "支持静态页、dist、React/Vue(npm/pnpm/yarn/bun)、Python(Streamlit/Gradio/Flask/FastAPI)";
            btnOpenFolder.Click += delegate { PickFolder(); };
            _proBar.Children.Add(btnOpenFolder);

            Button btnCaptureWin = MakeButton("🪟 抓桌面窗口", false);
            btnCaptureWin.Click += delegate { OpenWindowPicker(false); };
            _proBar.Children.Add(btnCaptureWin);

            Button btnLiveBridge = MakeButton("⚡ 真机热调", false);
            btnLiveBridge.Click += delegate { OpenLiveBridgeDialog(); };
            _proBar.Children.Add(btnLiveBridge);

            Button btnBridgeWizard = MakeButton("🧩 调试通道", false);
            btnBridgeWizard.Click += delegate { OpenBridgeWizard(); };
            _proBar.Children.Add(btnBridgeWizard);

            Button btnOpenFile = MakeButton("📄 HTML/PY", false);
            btnOpenFile.Click += delegate { PickHtmlOrPyFile(); };
            _proBar.Children.Add(btnOpenFile);

            Button btnLaunchCfg = MakeButton("⚙️ 启动/代理", false);
            btnLaunchCfg.Click += delegate { OpenLaunchConfig(); };
            _proBar.Children.Add(btnLaunchCfg);

            _urlBox = new TextBox
            {
                Width = 210,
                Height = 28,
                Margin = new Thickness(4, 2, 3, 2),
                Padding = new Thickness(8, 4, 8, 4),
                Background = new SolidColorBrush(MediaColor.FromRgb(11, 15, 23)),
                Foreground = new SolidColorBrush(MediaColor.FromRgb(241, 245, 249)),
                BorderBrush = new SolidColorBrush(MediaColor.FromRgb(51, 65, 85)),
                VerticalContentAlignment = VerticalAlignment.Center,
                Text = "http://localhost:5173"
            };
            _urlBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) NavigateUrl(_urlBox.Text);
            };
            _proBar.Children.Add(_urlBox);

            Button btnGo = MakeButton("打开", false);
            btnGo.Click += delegate { NavigateUrl(_urlBox.Text); };
            _proBar.Children.Add(btnGo);

            _proBar.Children.Add(MakeSeparator());

            TextBlock shellLbl = new TextBlock
            {
                Text = "壳:",
                Foreground = new SolidColorBrush(MediaColor.FromRgb(148, 163, 184)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 2, 4, 2),
                FontSize = 12
            };
            _proBar.Children.Add(shellLbl);

            _shellCombo = new ComboBox
            {
                Width = 108,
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
            _proBar.Children.Add(_shellCombo);

            _proBar.Children.Add(MakeSeparator());
            Button vpFull = MakeButton("自适应", false);
            vpFull.Click += delegate { SetViewportWidth(double.NaN); };
            Button vp1440 = MakeButton("1440", false);
            vp1440.Click += delegate { SetViewportWidth(1440); };
            Button vp1280 = MakeButton("1280", false);
            vp1280.Click += delegate { SetViewportWidth(1280); };
            Button vp390 = MakeButton("手机390", false);
            vp390.Click += delegate { SetViewportWidth(390); };
            _proBar.Children.Add(vpFull);
            _proBar.Children.Add(vp1440);
            _proBar.Children.Add(vp1280);
            _proBar.Children.Add(vp390);

            _backdropCheck = new CheckBox
            {
                Content = "底图模拟",
                Foreground = new SolidColorBrush(MediaColor.FromRgb(203, 213, 225)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 2, 4, 2)
            };
            _backdropCheck.Checked += delegate { _backdropOn = true; ApplyBackdropSimulation(); };
            _backdropCheck.Unchecked += delegate { _backdropOn = false; ApplyBackdropSimulation(); };
            _proBar.Children.Add(_backdropCheck);

            _proBar.Children.Add(MakeSeparator());

            Button btnToggleTuner = MakeButton("🎯 开关调参浮窗", false);
            btnToggleTuner.Click += delegate { ToggleTuner(); };
            _proBar.Children.Add(btnToggleTuner);

            Button btnSavePatch = MakeButton("💾 存成文件", false);
            btnSavePatch.Click += delegate { SavePatchToFile(); };
            _proBar.Children.Add(btnSavePatch);

            _copyAnnotatedBtn = MakeButton("🖼️ 复制标注图", false);
            _copyAnnotatedBtn.Visibility = Visibility.Collapsed;
            _copyAnnotatedBtn.Click += delegate { CopyAnnotatedImageToClipboard(); };
            _proBar.Children.Add(_copyAnnotatedBtn);

            _stopServerBtn = MakeButton("⏹ 停服务", false);
            _stopServerBtn.Visibility = Visibility.Collapsed;
            _stopServerBtn.Click += delegate { StopDevServer(); };
            _proBar.Children.Add(_stopServerBtn);

            _proBarBorder.Child = _proBar;
            Grid.SetRow(_proBarBorder, 1);
            root.Children.Add(_proBarBorder);

            // Row 2: Stage + WebView2
            Grid stageWrap = new Grid
            {
                Background = new SolidColorBrush(MediaColor.FromRgb(9, 12, 18))
            };
            _stageHost = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                BorderBrush = new SolidColorBrush(MediaColor.FromRgb(30, 41, 59)),
                BorderThickness = new Thickness(0)
            };

            _web = new WebView2();
            _web.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 11, 15, 23);
            DisableWebExternalDrop(_web);
            _stageHost.Child = _web;
            stageWrap.Children.Add(_stageHost);
            Grid.SetRow(stageWrap, 2);
            root.Children.Add(stageWrap);

            // Row 3: Status bar
            Border statusBorder = new Border
            {
                Background = new SolidColorBrush(MediaColor.FromRgb(15, 23, 42)),
                BorderBrush = new SolidColorBrush(MediaColor.FromRgb(30, 41, 59)),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(12, 5, 12, 5)
            };
            _statusText = new TextBlock
            {
                Text = "正在准备界面…",
                FontSize = 12,
                Foreground = new SolidColorBrush(MediaColor.FromRgb(148, 163, 184))
            };
            statusBorder.Child = _statusText;
            Grid.SetRow(statusBorder, 3);
            root.Children.Add(statusBorder);

            Content = root;

            _hudTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            _hudTimer.Tick += delegate { RefreshHudBadgeAsync(); };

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
                Height = 29,
                Margin = new Thickness(2, 2, 2, 2),
                Padding = new Thickness(10, 0, 10, 0),
                Cursor = Cursors.Hand,
                FontSize = 12,
                BorderThickness = new Thickness(1)
            };
            StyleButton(btn, accent);
            return btn;
        }

        private static void StyleButton(Button btn, bool accent)
        {
            if (accent)
            {
                btn.Background = new SolidColorBrush(MediaColor.FromRgb(34, 211, 238));
                btn.Foreground = new SolidColorBrush(MediaColor.FromRgb(9, 13, 22));
                btn.BorderBrush = new SolidColorBrush(MediaColor.FromRgb(34, 211, 238));
                btn.FontWeight = FontWeights.SemiBold;
            }
            else
            {
                btn.Background = new SolidColorBrush(MediaColor.FromRgb(30, 41, 59));
                btn.Foreground = new SolidColorBrush(MediaColor.FromRgb(226, 232, 240));
                btn.BorderBrush = new SolidColorBrush(MediaColor.FromRgb(51, 65, 85));
                btn.FontWeight = FontWeights.Normal;
            }
        }

        private static Border MakeSeparator()
        {
            return new Border
            {
                Width = 1,
                Height = 18,
                Margin = new Thickness(5, 2, 5, 2),
                Background = new SolidColorBrush(MediaColor.FromRgb(51, 65, 85))
            };
        }

        private void ShowSwitchMenu(Button anchor)
        {
            ContextMenu menu = new ContextMenu();
            menu.Items.Add(MakeMenuItem("🎯 直接点屏幕上的软件（推荐）", delegate { OpenWindowPicker(true); }));
            menu.Items.Add(MakeMenuItem("📋 粘贴剪贴板截图 (Ctrl+Shift+V)", delegate { TryPasteClipboardImage(true); }));
            menu.Items.Add(MakeMenuItem("🖼️ 打开本地图片", delegate { PickImageFile(); }));
            menu.Items.Add(MakeMenuItem("🪟 从软件列表选择", delegate { OpenWindowPicker(false); }));
            menu.Items.Add(new Separator());
            menu.Items.Add(MakeMenuItem("📂 选择网页/项目文件夹", delegate { PickFolder(); }));
            menu.Items.Add(MakeMenuItem("📄 打开 HTML / Python 文件", delegate { PickHtmlOrPyFile(); }));
            menu.Items.Add(MakeMenuItem("🎮 30秒体验示例页", delegate { OpenBundledDemo(); }));
            menu.Items.Add(new Separator());
            menu.Items.Add(MakeMenuItem("⚡ 进阶：真机滑块热调", delegate { OpenLiveBridgeDialog(); }));
            menu.PlacementTarget = anchor;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        private static MenuItem MakeMenuItem(string header, Action onClick)
        {
            MenuItem mi = new MenuItem { Header = header, FontSize = 12.5, Padding = new Thickness(6, 4, 10, 4) };
            mi.Click += delegate { onClick(); };
            return mi;
        }

        private void ToggleProMode()
        {
            _prefs.ProMode = !_prefs.ProMode;
            UserPrefsStore.Save(_prefs);
            _proBarBorder.Visibility = _prefs.ProMode ? Visibility.Visible : Visibility.Collapsed;
            _proToggleBtn.Content = _prefs.ProMode ? "🔧 专业工具 ▴" : "🔧 专业工具 ▾";
            SyncSimpleModeToWebAsync();
            SetStatus(_prefs.ProMode ? "已展开专业工具栏（网址、视口、壳垫片、代理与高级参数已打开）" : "已切回简洁模式（界面更清爽，需要时可随时再展开）");
        }

        private async void SyncSimpleModeToWebAsync()
        {
            if (!_webReady || _web.CoreWebView2 == null) return;
            try
            {
                string simpleArg = _prefs.ProMode ? "false" : "true";
                await _web.CoreWebView2.ExecuteScriptAsync(
                    "window.__AI_UI_TUNER__ && window.__AI_UI_TUNER__.setSimpleMode && window.__AI_UI_TUNER__.setSimpleMode(" + simpleArg + ");");
            }
            catch
            {
            }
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
                if (!_isNativeMode && !_isHomeMode && !_isLiveMode)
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
                if (_smokeCallback == null) _hudTimer.Start();

                SetStatus("准备好了：可直接把截图、文件夹或网页拖进来，或按 Ctrl+Shift+V 粘贴截图");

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
                else if (_smokeCallback != null)
                {
                    OpenBundledDemo();
                }
                else
                {
                    OpenHome();
                }
            }
            catch (Exception ex)
            {
                _initError = ex.Message;
                SetStatus("内置浏览组件初始化失败：" + ex.Message);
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
                    if (url.IndexOf("/__ai_ui_tuner_", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        _urlBox.Text = url;
                    }
                }

                bool homeRoute = !string.IsNullOrEmpty(url) && url.IndexOf("/__ai_ui_tuner_home/", StringComparison.OrdinalIgnoreCase) >= 0;
                bool nativeRoute = !string.IsNullOrEmpty(url) && url.IndexOf("/__ai_ui_tuner_native/", StringComparison.OrdinalIgnoreCase) >= 0;
                bool liveRoute = !string.IsNullOrEmpty(url) && url.IndexOf("/__ai_ui_tuner_live/", StringComparison.OrdinalIgnoreCase) >= 0;
                string homeFlag = await _web.CoreWebView2.ExecuteScriptAsync("window.__AI_UI_TUNER_HOME_MODE__ === true");
                string nativeFlag = await _web.CoreWebView2.ExecuteScriptAsync("window.__AI_UI_TUNER_NATIVE_MODE__ === true");
                string liveFlag = await _web.CoreWebView2.ExecuteScriptAsync("window.__AI_UI_TUNER_LIVE_MODE__ === true");
                _isHomeMode = homeRoute || homeFlag == "true";
                _isNativeMode = nativeRoute || nativeFlag == "true";
                _isLiveMode = liveRoute || liveFlag == "true";
                _copyAnnotatedBtn.Visibility = _isNativeMode ? Visibility.Visible : Visibility.Collapsed;
                if (!_isLiveMode && _liveHighlight != null)
                {
                    _liveHighlight.HideHighlight();
                }

                UpdateModePill();

                if (!_isHomeMode && !_isNativeMode && !_isLiveMode)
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

                if (!_isHomeMode)
                {
                    SyncSimpleModeToWebAsync();
                }
                RefreshHudBadgeAsync();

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

        private void UpdateModePill()
        {
            if (_isHomeMode) _modePillText.Text = "首页 · 选择要改的界面";
            else if (_isNativeMode) _modePillText.Text = "截图圈改 · 轻点选按钮 / 拖动自由画框";
            else if (_isLiveMode) _modePillText.Text = "真机热调 · 拖滑块实时改软件画面";
            else _modePillText.Text = "网页改图 · 点哪里就改哪里";
        }

        private async void RefreshHudBadgeAsync()
        {
            if (!_webReady || _web.CoreWebView2 == null) return;
            if (_isHomeMode)
            {
                _sendAiBtn.Content = "📋 发给 AI";
                _compareBtn.IsEnabled = false;
                StyleButton(_compareBtn, false);
                return;
            }
            _compareBtn.IsEnabled = true;
            try
            {
                string raw = await _web.CoreWebView2.ExecuteScriptAsync(
                    "(function(){var t=window.__AI_UI_TUNER__;if(!t)return '';return JSON.stringify({n:(t.getChangeCount?t.getChangeCount():0),c:!!(t.isComparingOriginal&&t.isComparingOriginal())});})()");
                JavaScriptSerializer ser = new JavaScriptSerializer();
                string inner = ser.Deserialize<string>(raw);
                if (string.IsNullOrEmpty(inner)) return;
                Dictionary<string, object> obj = ser.Deserialize<Dictionary<string, object>>(inner);
                int count = obj.ContainsKey("n") ? Convert.ToInt32(obj["n"]) : 0;
                bool cmp = obj.ContainsKey("c") && Convert.ToBoolean(obj["c"]);
                _sendAiBtn.Content = count > 0 ? string.Format("📋 发给 AI ({0})", count) : "📋 发给 AI";
                _comparingState = cmp;
                _compareBtn.Content = cmp ? "👁 回改后" : "👁 看改前";
                StyleButton(_compareBtn, cmp);
            }
            catch
            {
            }
        }

        private async void TriggerUndo()
        {
            if (!EnsureWebReady() || _isHomeMode) return;
            try
            {
                await _web.CoreWebView2.ExecuteScriptAsync("window.__AI_UI_TUNER__ && window.__AI_UI_TUNER__.undo && window.__AI_UI_TUNER__.undo();");
                RefreshHudBadgeAsync();
            }
            catch
            {
            }
        }

        private async void TriggerCompareToggle()
        {
            if (!EnsureWebReady() || _isHomeMode) return;
            try
            {
                string nextFlag = _comparingState ? "false" : "true";
                await _web.CoreWebView2.ExecuteScriptAsync(
                    "(function(){var t=window.__AI_UI_TUNER__;if(!t)return;if(t.setCompareOriginal){t.setCompareOriginal(" + nextFlag + ");}else if(t.setCompareMode){t.setCompareMode(" + nextFlag + ");}})();");
                RefreshHudBadgeAsync();
            }
            catch
            {
            }
        }

        private async void HandleSendToAi()
        {
            if (!EnsureWebReady()) return;
            if (_isHomeMode)
            {
                SetStatus("请先放进来一个界面（点屏幕上的软件、粘贴截图，或选一个文件夹），改完再发给 AI。");
                return;
            }

            int count = await FetchChangeCountAsync();
            if (_isNativeMode)
            {
                ExportGuideDialog dlg = new ExportGuideDialog(
                    this,
                    count,
                    true,
                    delegate
                    {
                        string patch = FetchExportPatchSyncFallback();
                        if (string.IsNullOrEmpty(patch)) return false;
                        Clipboard.SetText(patch);
                        SetStatus("✅ 已复制修改说明文字！再点第 2 步复制标注图，或直接粘贴到 AI 里。");
                        return true;
                    },
                    delegate
                    {
                        CopyAnnotatedImageToClipboard();
                        return true;
                    },
                    delegate { SavePatchToFile(); });
                dlg.ShowDialog();
                return;
            }

            if (count == 0)
            {
                SetStatus("还没做任何修改呢，先点画面上想改的地方改改字或提个意见吧。");
                return;
            }

            string md = await FetchExportPatchAsync(null);
            if (string.IsNullOrEmpty(md))
            {
                SetStatus("暂时未能生成修改清单，请稍候重试。");
                return;
            }
            Clipboard.SetText(md);
            SetStatus(string.Format("✅ 已复制 {0} 处修改清单！现在打开任意 AI 对话框按 Ctrl+V 发送即可。", count));
        }

        private async System.Threading.Tasks.Task<int> FetchChangeCountAsync()
        {
            if (!_webReady || _web.CoreWebView2 == null) return 0;
            try
            {
                string raw = await _web.CoreWebView2.ExecuteScriptAsync(
                    "window.__AI_UI_TUNER__ && window.__AI_UI_TUNER__.getChangeCount ? Number(window.__AI_UI_TUNER__.getChangeCount()) : 0");
                int n;
                if (int.TryParse(raw, out n)) return n;
            }
            catch
            {
            }
            return 0;
        }

        private string FetchExportPatchSyncFallback()
        {
            try
            {
                System.Threading.Tasks.Task<string> task = FetchExportPatchAsync(null);
                DispatcherFrame frame = new DispatcherFrame();
                task.ContinueWith(delegate { frame.Continue = false; });
                Dispatcher.PushFrame(frame);
                return task.Result ?? "";
            }
            catch
            {
                return "";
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
                    Dictionary<string, object> info = ser.Deserialize<Dictionary<string, object>>(inner);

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
                SetStatus("内置浏览组件未就绪：" + _initError);
            }
            else
            {
                SetStatus("正在初始化，请稍等 1 秒再试…");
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
            _staticServer.OnHomeState = BuildHomeStateJson;
            _staticServer.OnHomeAction = HandleHomeActionJson;
            _staticServer.OnLiveSnapshot = delegate
            {
                return NativeWindowCapture.CaptureWindowPngByPidOrTitle(
                    _liveBridgePid,
                    _liveBridgeTitle,
                    NativeWindowCapture.GetHwnd(this));
            };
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

        private string BuildHomeStateJson()
        {
            bool hasClip = false;
            try
            {
                hasClip = (bool)Dispatcher.Invoke((Func<bool>)delegate
                {
                    try { return WinForms.Clipboard.ContainsImage(); } catch { return false; }
                });
            }
            catch
            {
                hasClip = false;
            }
            int mountedCount = 0;
            try { mountedCount = BridgeInjector.LoadMountedProjects().Count; } catch { }
            Dictionary<string, object> state = new Dictionary<string, object>();
            state["version"] = "1.4.0";
            state["proMode"] = _prefs.ProMode;
            state["clipboardHasImage"] = hasClip;
            state["mountedCount"] = mountedCount;
            state["recent"] = _prefs.Recent ?? new List<RecentTarget>();
            JavaScriptSerializer ser = new JavaScriptSerializer();
            return ser.Serialize(state);
        }

        private string HandleHomeActionJson(string bodyText)
        {
            JavaScriptSerializer ser = new JavaScriptSerializer();
            Dictionary<string, object> req = ser.Deserialize<Dictionary<string, object>>(bodyText);
            if (req == null || !req.ContainsKey("action")) return "{\"ok\":false}";
            string act = Convert.ToString(req["action"]);

            if (act == "pasteClipboard")
            {
                bool ok = (bool)Dispatcher.Invoke((Func<bool>)delegate { return TryPasteClipboardImage(true); });
                return ok ? "{\"ok\":true}" : "{\"ok\":false,\"message\":\"剪贴板里还没有截图，先按 Win+Shift+S 截一张再试\"}";
            }

            Dispatcher.BeginInvoke((Action)delegate
            {
                if (act == "pickCrosshair") OpenWindowPicker(true);
                else if (act == "pickWindow") OpenWindowPicker(false);
                else if (act == "pickImage") PickImageFile();
                else if (act == "pickFolder") PickFolder();
                else if (act == "openDemo") OpenBundledDemo();
                else if (act == "openLive") OpenLiveBridgeDialog();
                else if (act == "openUrl")
                {
                    string u = req.ContainsKey("url") ? Convert.ToString(req["url"]) : "";
                    if (!string.IsNullOrWhiteSpace(u))
                    {
                        UserPrefsStore.RecordRecent(_prefs, "url", u.Trim(), u.Trim());
                        UserPrefsStore.Save(_prefs);
                        NavigateUrl(u);
                    }
                }
                else if (act == "openRecent")
                {
                    string kind = req.ContainsKey("kind") ? Convert.ToString(req["kind"]) : "";
                    string target = req.ContainsKey("target") ? Convert.ToString(req["target"]) : "";
                    if (kind == "demo") OpenBundledDemo();
                    else if (kind == "url") NavigateUrl(target);
                    else if (!string.IsNullOrEmpty(target) && (File.Exists(target) || Directory.Exists(target))) ImportPath(target);
                    else SetStatus("找不到该记录对应的文件或目录：" + target);
                }
            });
            return "{\"ok\":true}";
        }

        private void OpenHome()
        {
            StopDevServer();
            EnsureStaticServer(null);
            _isHomeMode = true;
            _isNativeMode = false;
            _isLiveMode = false;
            _copyAnnotatedBtn.Visibility = Visibility.Collapsed;
            UpdateModePill();
            SetStatus("首页：直接点屏幕上的软件、按 Ctrl+V 粘截图，或者把文件夹拖进来。");
            NavigateUrl(_staticServer.HomeUrl);
        }

        private void OpenLiveBridgeDialog()
        {
            LiveBridgeDialog dlg = new LiveBridgeDialog(this, _currentProjectDir);
            if (dlg.ShowDialog() != true || string.IsNullOrEmpty(dlg.SelectedBridgeUrl)) return;

            StopDevServer();
            EnsureStaticServer(null);
            _liveBridgePid = dlg.SelectedPid;
            _liveBridgeTitle = dlg.SelectedWindowTitle ?? "";
            _staticServer.LiveBridgeTarget = dlg.SelectedBridgeUrl;
            _isHomeMode = false;
            _isNativeMode = false;
            _isLiveMode = true;
            _copyAnnotatedBtn.Visibility = Visibility.Collapsed;
            SetStatus("已连上真机热调：" + dlg.SelectedSummary);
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
                if (_smokeCallback == null)
                {
                    UserPrefsStore.RecordRecent(_prefs, "demo", "示例练手页", demoDir);
                    UserPrefsStore.Save(_prefs);
                }
                ImportPath(demoDir);
            }
            else if (EnsureWebReady())
            {
                _web.CoreWebView2.NavigateToString(
                    "<html><body style='margin:0;min-height:100vh;display:grid;place-items:center;background:#0b0f17;color:#e2e8f0;font-family:sans-serif;'>" +
                    "<div style='text-align:center'><h2>把项目文件夹、网页或截图拖到这里</h2><p style='color:#94a3b8'>或点击左上角「🏠 首页」选择要改的界面</p></div>" +
                    "</body></html>");
            }
        }

        private void OpenWindowPicker(bool autoCrosshair)
        {
            WindowPickerDialog dlg = new WindowPickerDialog(this, autoCrosshair);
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
                _isHomeMode = false;
                _isNativeMode = true;
                _isLiveMode = false;
                _copyAnnotatedBtn.Visibility = Visibility.Visible;
                SetStatus(summary);
                NavigateUrl(_staticServer.NativeTunerUrl);
            }
            catch (Exception ex)
            {
                SetStatus("抓取画面失败：" + ex.Message);
            }
        }

        private bool OpenBitmapCapture(Bitmap bmp, string title)
        {
            if (bmp == null) return false;
            try
            {
                string summary;
                byte[] payloadBytes = NativeWindowCapture.BuildFromBitmapToJson(bmp, title, out summary);
                StopDevServer();
                EnsureStaticServer(null);
                _staticServer.SetNativeCapturePayload(payloadBytes);
                _isHomeMode = false;
                _isNativeMode = true;
                _isLiveMode = false;
                _copyAnnotatedBtn.Visibility = Visibility.Visible;
                SetStatus(summary);
                NavigateUrl(_staticServer.NativeTunerUrl);
                return true;
            }
            catch (Exception ex)
            {
                SetStatus("打开截图失败：" + ex.Message);
                return false;
            }
        }

        private bool TryPasteClipboardImage(bool showEmptyHint)
        {
            try
            {
                if (WinForms.Clipboard.ContainsImage())
                {
                    System.Drawing.Image img = WinForms.Clipboard.GetImage();
                    if (img != null)
                    {
                        using (Bitmap bmp = new Bitmap(img))
                        {
                            return OpenBitmapCapture(bmp, "剪贴板截图");
                        }
                    }
                }
                if (showEmptyHint)
                {
                    SetStatus("剪贴板里当前没有图片，先按 Win+Shift+S 截一张图再试。");
                }
            }
            catch (Exception ex)
            {
                SetStatus("读取剪贴板截图失败：" + ex.Message);
            }
            return false;
        }

        private void PickImageFile()
        {
            using (WinForms.OpenFileDialog dlg = new WinForms.OpenFileDialog())
            {
                dlg.Filter = "图片文件 (*.png;*.jpg;*.jpeg;*.bmp;*.webp)|*.png;*.jpg;*.jpeg;*.bmp;*.webp|所有文件 (*.*)|*.*";
                if (dlg.ShowDialog() == WinForms.DialogResult.OK)
                {
                    ImportPath(dlg.FileName);
                }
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
                if (_webReady && _web.CoreWebView2 != null && !_isNativeMode && !_isHomeMode)
                {
                    _web.CoreWebView2.Reload();
                }
            }
        }

        private void PickFolder()
        {
            using (WinForms.FolderBrowserDialog dlg = new WinForms.FolderBrowserDialog())
            {
                dlg.Description = "选择要改的网页或项目文件夹（支持 HTML、React/Vue、Gradio/Streamlit 等）";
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
                dlg.Filter = "HTML / Python UI (*.html;*.htm;*.py)|*.html;*.htm;*.py|图片 (*.png;*.jpg;*.jpeg;*.bmp;*.webp)|*.png;*.jpg;*.jpeg;*.bmp;*.webp|所有文件 (*.*)|*.*";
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

            if (proj.Mode == ProjectMode.ImageFile)
            {
                try
                {
                    using (Bitmap loaded = new Bitmap(proj.EntryPath))
                    using (Bitmap copy = new Bitmap(loaded))
                    {
                        string fn = Path.GetFileName(proj.EntryPath);
                        if (_smokeCallback == null)
                        {
                            UserPrefsStore.RecordRecent(_prefs, "image", fn, proj.EntryPath);
                            UserPrefsStore.Save(_prefs);
                        }
                        OpenBitmapCapture(copy, fn);
                    }
                }
                catch (Exception ex)
                {
                    SetStatus("打开图片失败：" + ex.Message);
                }
                return;
            }

            if (proj.Mode == ProjectMode.Unknown)
            {
                if (Directory.Exists(path) && _smokeCallback == null)
                {
                    BridgeInspectionResult ins = BridgeInjector.InspectProject(path);
                    if (ins != null && ins.Framework != BridgeFramework.Unknown)
                    {
                        MessageBoxResult choice = MessageBox.Show(
                            this,
                            string.Format("识别到这是一个桌面软件项目（{0}）。\n\n• 点「是」：直接点屏幕抓它正在运行的窗口来改（最简单，不改代码）\n• 点「否」：打开真机滑块热调助手（适合精准微调样式）\n• 点「取消」：先不打开", ins.FrameworkLabel),
                            "发现桌面软件项目",
                            MessageBoxButton.YesNoCancel,
                            MessageBoxImage.Information);
                        if (choice == MessageBoxResult.Yes) OpenWindowPicker(true);
                        else if (choice == MessageBoxResult.No) { _currentProjectDir = path; OpenLiveBridgeDialog(); }
                        return;
                    }
                }
                SetStatus("暂时没认出这个目录里的界面文件。你可以直接点左上角「换个界面 → 直接点屏幕上的软件」或「粘贴截图」来改！");
                return;
            }

            _currentProjectDir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);

            if (proj.Mode == ProjectMode.StaticDir || proj.Mode == ProjectMode.HtmlFile)
            {
                StopDevServer();
                EnsureStaticServer(proj.RootDir);
                string url = _staticServer.BaseUrl + proj.EntryPath;
                if (_smokeCallback == null)
                {
                    string label = Path.GetFileName(path.TrimEnd('\\', '/'));
                    string kind = proj.Mode == ProjectMode.HtmlFile ? "file" : "folder";
                    UserPrefsStore.RecordRecent(_prefs, kind, string.IsNullOrEmpty(label) ? path : label, path);
                    UserPrefsStore.Save(_prefs);
                }
                _isHomeMode = false;
                _isNativeMode = false;
                _isLiveMode = false;
                SetStatus("已打开界面：" + (Path.GetFileName(proj.RootDir.TrimEnd('\\', '/')) ?? proj.RootDir) + " · 直接点页面选中要改的地方即可");
                NavigateUrl(url);
                return;
            }

            if (proj.Mode == ProjectMode.DevServer)
            {
                if (!proj.HasNodeModules)
                {
                    if (_smokeCallback == null)
                    {
                        MessageBoxResult choice = MessageBox.Show(
                            this,
                            "这个前端项目还没安装运行环境（缺少 node_modules），暂时无法直接启动预览。\n\n• 点「是」：改用「抓软件窗口 / 截图圈改」直接改（最省事）\n• 点「否」：打开自定义启动命令设置（专业选项）\n• 点「取消」：先不处理",
                            "需要先启动项目",
                            MessageBoxButton.YesNoCancel,
                            MessageBoxImage.Information);
                        if (choice == MessageBoxResult.Yes) OpenWindowPicker(true);
                        else if (choice == MessageBoxResult.No) OpenLaunchConfig();
                    }
                    else
                    {
                        SetStatus("检测到前端工程（" + proj.FrameworkHint + "）但缺少 node_modules");
                    }
                    return;
                }
                if (_smokeCallback == null)
                {
                    UserPrefsStore.RecordRecent(_prefs, "folder", Path.GetFileName(path.TrimEnd('\\', '/')), path);
                    UserPrefsStore.Save(_prefs);
                }
                _currentStartCmd = proj.StartCommand;
                StartDevCommand(proj.RootDir, proj.StartCommand);
                return;
            }

            if (proj.Mode == ProjectMode.PythonApp)
            {
                if (_smokeCallback == null)
                {
                    UserPrefsStore.RecordRecent(_prefs, "folder", Path.GetFileName(path.TrimEnd('\\', '/')), path);
                    UserPrefsStore.Save(_prefs);
                }
                _currentStartCmd = proj.StartCommand;
                SetStatus("正在启动 Python 网页界面（" + proj.FrameworkHint + "）…");
                StartDevCommand(proj.RootDir, proj.StartCommand);
            }
        }

        private void StartDevCommand(string dir, string commandLine)
        {
            StopDevServer();
            _devServer = new DevServerRunner();
            _devServer.OnOutputLine += delegate(string line)
            {
                Dispatcher.BeginInvoke((Action)delegate { SetStatus("[启动中] " + line); });
            };
            _devServer.OnUrlDetected += delegate(string url)
            {
                Dispatcher.BeginInvoke((Action)delegate
                {
                    SetStatus("已打开本地项目：" + url);
                    NavigateUrl(url);
                });
            };
            _devServer.OnExited += delegate(int code)
            {
                Dispatcher.BeginInvoke((Action)delegate
                {
                    _stopServerBtn.Visibility = Visibility.Collapsed;
                    if (code != 0) SetStatus("项目服务已退出 (code=" + code + ")");
                });
            };

            _stopServerBtn.Visibility = Visibility.Visible;
            SetStatus("正在启动 " + commandLine + " ...");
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
            if (clean.IndexOf("/__ai_ui_tuner_", StringComparison.OrdinalIgnoreCase) < 0)
            {
                _urlBox.Text = clean;
            }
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
                SetStatus("画面宽度：自适应窗口");
            }
            else
            {
                _stageHost.Width = width;
                _stageHost.HorizontalAlignment = HorizontalAlignment.Center;
                _stageHost.BorderThickness = new Thickness(1, 0, 1, 0);
                SetStatus("已切换模拟宽度为 " + Math.Round(width) + "px");
            }
        }

        private async void ApplyBackdropSimulation()
        {
            if (!EnsureWebReady() || _isNativeMode || _isHomeMode) return;
            string js = _backdropOn
                ? "(function(){var s=document.getElementById('ai-tuner-backdrop-sim');if(!s){s=document.createElement('style');s.id='ai-tuner-backdrop-sim';s.textContent='html,body{background:radial-gradient(60% 50% at 20% 20%,rgba(34,211,238,0.45),transparent 65%),radial-gradient(60% 55% at 82% 72%,rgba(99,102,241,0.48),transparent 68%),#07101f!important;}';document.head.appendChild(s);}})();"
                : "(function(){var s=document.getElementById('ai-tuner-backdrop-sim');if(s)s.remove();})();";
            try { await _web.CoreWebView2.ExecuteScriptAsync(js); } catch { }
        }

        private async void ToggleTuner()
        {
            if (!EnsureWebReady()) return;
            if (_isHomeMode)
            {
                SetStatus("当前在首页，请先选择要改的界面。");
                return;
            }
            if (_isNativeMode)
            {
                SetStatus("当前处于截图圈改模式（轻点选中元素，按住拖动自由画框）");
                return;
            }
            if (_isLiveMode)
            {
                SetStatus("当前处于真机热调模式（点左侧元素或中间画面，拖滑块实时改软件）");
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
                SetStatus("切换调参浮窗失败：" + ex.Message);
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
                SetStatus("无法生成标注图，请确认已加载截图画面");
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
                SetStatus("✅ 已复制带编号标注图，现在可以直接粘贴到 AI 聊天框里。");
            }
            catch (Exception ex)
            {
                SetStatus("复制标注图失败：" + ex.Message);
            }
        }

        private async void SavePatchToFile()
        {
            using (WinForms.SaveFileDialog dlg = new WinForms.SaveFileDialog())
            {
                dlg.FileName = "给AI的修改说明.md";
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
                    imgFileName = stem + "-标注图.png";
                    imgPath = Path.Combine(dir, imgFileName);
                }

                string patch = await FetchExportPatchAsync(imgFileName);
                if (string.IsNullOrEmpty(patch))
                {
                    SetStatus("当前没有可保存的修改清单");
                    return;
                }

                File.WriteAllText(mdPath, patch, Encoding.UTF8);

                if (_isNativeMode && !string.IsNullOrEmpty(imgPath))
                {
                    byte[] png = await FetchAnnotatedPngBytesAsync();
                    if (png != null && png.Length > 0)
                    {
                        File.WriteAllBytes(imgPath, png);
                        SetStatus("✅ 已保存修改说明与标注图：" + mdPath);
                        try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + mdPath + "\""); } catch { }
                        return;
                    }
                }
                SetStatus("✅ 已保存修改说明至：" + mdPath);
                try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + mdPath + "\""); } catch { }
            }
        }

        private void SetStatus(string msg)
        {
            _statusText.Text = msg;
        }

        private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            if (!ctrl || e.Key != Key.V) return;

            bool focusedText = Keyboard.FocusedElement is TextBox;
            if (shift && !focusedText)
            {
                if (TryPasteClipboardImage(true)) e.Handled = true;
                return;
            }
            if (_isHomeMode && !focusedText)
            {
                if (TryPasteClipboardImage(false)) e.Handled = true;
            }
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
            if (_smokeCallback == null)
            {
                try
                {
                    List<MountedProjectRecord> mounted = BridgeInjector.LoadMountedProjects();
                    if (mounted != null && mounted.Count > 0)
                    {
                        StringBuilder names = new StringBuilder();
                        for (int i = 0; i < mounted.Count; i++)
                        {
                            names.Append("• ").Append(mounted[i].ProjectDir).Append("\n");
                        }
                        MessageBoxResult r = MessageBox.Show(
                            this,
                            "你刚才给以下项目开启了临时调试通道，退出前要顺手一键清理干净吗？（不会影响你正式改好的代码）\n\n" + names.ToString(),
                            "退出前清理提醒",
                            MessageBoxButton.YesNoCancel,
                            MessageBoxImage.Question);
                        if (r == MessageBoxResult.Cancel)
                        {
                            e.Cancel = true;
                            return;
                        }
                        if (r == MessageBoxResult.Yes)
                        {
                            for (int j = 0; j < mounted.Count; j++)
                            {
                                BridgeInjector.Unmount(mounted[j].ProjectDir);
                            }
                        }
                    }
                }
                catch
                {
                }
            }

            if (_hudTimer != null) _hudTimer.Stop();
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
