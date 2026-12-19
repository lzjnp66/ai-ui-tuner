using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WinForms = System.Windows.Forms;

namespace AiUiTuner
{
    internal enum LaunchDialogAction
    {
        None,
        ApplyStaticOptions,
        StartCustomCommand
    }

    internal sealed class LaunchConfigDialog : Window
    {
        private readonly TextBox _cmdBox;
        private readonly TextBox _workDirBox;
        private readonly TextBox _proxyPrefixBox;
        private readonly TextBox _proxyTargetBox;
        private readonly CheckBox _spaFallbackCheck;

        public LaunchDialogAction Action { get; private set; }
        public string CustomCommand { get { return (_cmdBox.Text ?? "").Trim(); } }
        public string WorkDir { get { return (_workDirBox.Text ?? "").Trim(); } }
        public string ApiProxyPrefix { get { return string.IsNullOrWhiteSpace(_proxyPrefixBox.Text) ? "/api" : _proxyPrefixBox.Text.Trim(); } }
        public string ApiProxyTarget { get { return (_proxyTargetBox.Text ?? "").Trim(); } }
        public bool EnableSpaFallback { get { return _spaFallbackCheck.IsChecked == true; } }

        public LaunchConfigDialog(
            Window owner,
            string currentDir,
            string currentCommand,
            string proxyPrefix,
            string proxyTarget,
            bool spaFallback)
        {
            Owner = owner;
            Action = LaunchDialogAction.None;
            Title = "启动命令与本地代理设置";
            Width = 580;
            Height = 410;
            MinWidth = 480;
            MinHeight = 360;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = new SolidColorBrush(Color.FromRgb(15, 23, 42));
            Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240));
            ResizeMode = ResizeMode.NoResize;

            StackPanel root = new StackPanel { Margin = new Thickness(18) };

            // Section 1: Custom dev server command
            root.Children.Add(MakeHeading("1. 自定义开发服务启动命令（兼容 pnpm / yarn / bun / Python / Go 等）"));
            root.Children.Add(MakeLabel("工作目录："));
            Grid dirRow = new Grid { Margin = new Thickness(0, 4, 0, 10) };
            dirRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            dirRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _workDirBox = MakeInput(currentDir ?? "");
            Grid.SetColumn(_workDirBox, 0);
            dirRow.Children.Add(_workDirBox);

            Button browseBtn = MakeButton("浏览…", false);
            browseBtn.Margin = new Thickness(8, 0, 0, 0);
            browseBtn.Click += delegate
            {
                using (WinForms.FolderBrowserDialog dlg = new WinForms.FolderBrowserDialog())
                {
                    if (!string.IsNullOrEmpty(_workDirBox.Text) && Directory.Exists(_workDirBox.Text))
                    {
                        dlg.SelectedPath = _workDirBox.Text;
                    }
                    if (dlg.ShowDialog() == WinForms.DialogResult.OK)
                    {
                        _workDirBox.Text = dlg.SelectedPath;
                    }
                }
            };
            Grid.SetColumn(browseBtn, 1);
            dirRow.Children.Add(browseBtn);
            root.Children.Add(dirRow);

            root.Children.Add(MakeLabel("启动命令（例如：pnpm run dev / python -m streamlit run app.py）："));
            _cmdBox = MakeInput(string.IsNullOrEmpty(currentCommand) ? "pnpm run dev" : currentCommand);
            _cmdBox.Margin = new Thickness(0, 4, 0, 10);
            root.Children.Add(_cmdBox);

            Button startCmdBtn = MakeButton("▶ 立即启动命令并打开页面", true);
            startCmdBtn.HorizontalAlignment = HorizontalAlignment.Left;
            startCmdBtn.Margin = new Thickness(0, 0, 0, 16);
            startCmdBtn.Click += delegate
            {
                if (string.IsNullOrEmpty(CustomCommand))
                {
                    MessageBox.Show(this, "请填写启动命令。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                if (string.IsNullOrEmpty(WorkDir) || !Directory.Exists(WorkDir))
                {
                    MessageBox.Show(this, "请选择有效的工作目录。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                Action = LaunchDialogAction.StartCustomCommand;
                DialogResult = true;
            };
            root.Children.Add(startCmdBtn);

            Border divider = new Border
            {
                Height = 1,
                Background = new SolidColorBrush(Color.FromRgb(40, 52, 72)),
                Margin = new Thickness(0, 0, 0, 14)
            };
            root.Children.Add(divider);

            // Section 2: StaticServer SPA + API reverse proxy
            root.Children.Add(MakeHeading("2. 本地静态服务选项（SPA 路由回退 & /api 反向代理）"));

            Grid proxyGrid = new Grid { Margin = new Thickness(0, 6, 0, 10) };
            proxyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            proxyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            StackPanel prefixCol = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            prefixCol.Children.Add(MakeLabel("代理路径前缀："));
            _proxyPrefixBox = MakeInput(string.IsNullOrEmpty(proxyPrefix) ? "/api" : proxyPrefix);
            _proxyPrefixBox.Margin = new Thickness(0, 4, 0, 0);
            prefixCol.Children.Add(_proxyPrefixBox);
            Grid.SetColumn(prefixCol, 0);
            proxyGrid.Children.Add(prefixCol);

            StackPanel targetCol = new StackPanel();
            targetCol.Children.Add(MakeLabel("后端目标地址（留空关闭，如 http://127.0.0.1:8000）："));
            _proxyTargetBox = MakeInput(proxyTarget ?? "");
            _proxyTargetBox.Margin = new Thickness(0, 4, 0, 0);
            targetCol.Children.Add(_proxyTargetBox);
            Grid.SetColumn(targetCol, 1);
            proxyGrid.Children.Add(targetCol);

            root.Children.Add(proxyGrid);

            _spaFallbackCheck = new CheckBox
            {
                Content = "启用 SPA History 路由回退（无扩展名子路由自动返回 index.html）",
                IsChecked = spaFallback,
                Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                Margin = new Thickness(0, 2, 0, 16)
            };
            root.Children.Add(_spaFallbackCheck);

            StackPanel footer = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            Button applyBtn = MakeButton("应用静态服务设置", false);
            applyBtn.Click += delegate
            {
                Action = LaunchDialogAction.ApplyStaticOptions;
                DialogResult = true;
            };
            Button cancelBtn = MakeButton("关闭", false);
            cancelBtn.Margin = new Thickness(8, 0, 0, 0);
            cancelBtn.Click += delegate { DialogResult = false; };
            footer.Children.Add(applyBtn);
            footer.Children.Add(cancelBtn);
            root.Children.Add(footer);

            Content = root;
        }

        private static TextBlock MakeHeading(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(56, 189, 248)),
                Margin = new Thickness(0, 0, 0, 8)
            };
        }

        private static TextBlock MakeLabel(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184))
            };
        }

        private static TextBox MakeInput(string value)
        {
            return new TextBox
            {
                Text = value,
                Height = 30,
                Padding = new Thickness(8, 4, 8, 4),
                Background = new SolidColorBrush(Color.FromRgb(11, 15, 23)),
                Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
                VerticalContentAlignment = VerticalAlignment.Center
            };
        }

        private static Button MakeButton(string text, bool accent)
        {
            Button btn = new Button
            {
                Content = text,
                Height = 30,
                Padding = new Thickness(12, 0, 12, 0),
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
    }
}
