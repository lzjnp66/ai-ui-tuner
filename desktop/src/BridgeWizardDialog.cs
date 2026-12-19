using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WinForms = System.Windows.Forms;

namespace AiUiTuner
{
    internal sealed class BridgeWizardDialog : Window
    {
        private readonly TextBox _dirBox;
        private readonly ComboBox _recentCombo;
        private readonly TextBlock _fwBadge;
        private readonly TextBlock _stateBadge;
        private readonly ComboBox _candidateCombo;
        private readonly TextBox _previewBox;
        private readonly TextBlock _statusText;
        private readonly Button _btnMount;
        private readonly Button _btnUnmount;
        private readonly Button _btnScan;

        private BridgeInspectionResult _inspection;
        private bool _updatingRecent;

        public bool OpenLiveConnectAfter { get; private set; }

        public BridgeWizardDialog(Window owner, string initialProjectDir)
        {
            Owner = owner;
            Title = "🧩 一键临时挂载 / 无残留卸载向导";
            Width = 780;
            Height = 560;
            MinWidth = 660;
            MinHeight = 480;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = new SolidColorBrush(Color.FromRgb(15, 23, 42));
            Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240));

            Grid root = new Grid { Margin = new Thickness(16) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Row 0: Directory picker + recent mounted dropdown
            StackPanel topStack = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };

            Grid dirRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            dirRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            dirRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            dirRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _dirBox = new TextBox
            {
                Height = 30,
                Padding = new Thickness(8, 4, 8, 4),
                Background = new SolidColorBrush(Color.FromRgb(11, 15, 23)),
                Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
                VerticalContentAlignment = VerticalAlignment.Center,
                Text = initialProjectDir ?? ""
            };
            _dirBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) InspectCurrentDir();
            };
            Grid.SetColumn(_dirBox, 0);
            dirRow.Children.Add(_dirBox);

            Button btnBrowse = MakeButton("📂 选择项目", false);
            btnBrowse.Margin = new Thickness(8, 0, 0, 0);
            btnBrowse.Click += delegate { BrowseFolder(); };
            Grid.SetColumn(btnBrowse, 1);
            dirRow.Children.Add(btnBrowse);

            Button btnInspect = MakeButton("🔍 识别项目", true);
            btnInspect.Margin = new Thickness(6, 0, 0, 0);
            btnInspect.Click += delegate { InspectCurrentDir(); };
            Grid.SetColumn(btnInspect, 2);
            dirRow.Children.Add(btnInspect);
            topStack.Children.Add(dirRow);

            Grid recentRow = new Grid();
            recentRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            recentRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            TextBlock recentLbl = new TextBlock
            {
                Text = "待清理已挂载项目：",
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
                FontSize = 12
            };
            Grid.SetColumn(recentLbl, 0);
            recentRow.Children.Add(recentLbl);

            _recentCombo = new ComboBox
            {
                Height = 28,
                FontSize = 12,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _recentCombo.SelectionChanged += OnRecentSelected;
            Grid.SetColumn(_recentCombo, 1);
            recentRow.Children.Add(_recentCombo);
            topStack.Children.Add(recentRow);

            Grid.SetRow(topStack, 0);
            root.Children.Add(topStack);

            // Row 1: Badges + candidate dropdown
            Border metaCard = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(21, 30, 46)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(40, 52, 72)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12),
                Margin = new Thickness(0, 0, 0, 10)
            };
            StackPanel metaStack = new StackPanel();
            WrapPanel badgeRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };

            _fwBadge = MakeBadge("框架：待识别", Color.FromRgb(56, 189, 248));
            _stateBadge = MakeBadge("状态：未知", Color.FromRgb(148, 163, 184));
            badgeRow.Children.Add(WrapBadge(_fwBadge));
            badgeRow.Children.Add(WrapBadge(_stateBadge));
            metaStack.Children.Add(badgeRow);

            Grid candRow = new Grid();
            candRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            candRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            TextBlock candLbl = new TextBlock
            {
                Text = "入口窗口候选：",
                Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
                FontSize = 12
            };
            Grid.SetColumn(candLbl, 0);
            candRow.Children.Add(candLbl);

            _candidateCombo = new ComboBox
            {
                Height = 28,
                FontSize = 12,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _candidateCombo.SelectionChanged += delegate { UpdatePreview(); };
            Grid.SetColumn(_candidateCombo, 1);
            candRow.Children.Add(_candidateCombo);
            metaStack.Children.Add(candRow);

            metaCard.Child = metaStack;
            Grid.SetRow(metaCard, 1);
            root.Children.Add(metaCard);

            // Row 2: Read-only preview / operation log
            _previewBox = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(10),
                FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                FontSize = 12,
                Background = new SolidColorBrush(Color.FromRgb(11, 15, 23)),
                Foreground = new SolidColorBrush(Color.FromRgb(186, 230, 253)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
                Margin = new Thickness(0, 0, 0, 12),
                Text = "请选择 WPF / WinForms / WinUI 3 / PyQt / PySide / Tkinter 项目目录后点击「🔍 识别项目」。"
            };
            Grid.SetRow(_previewBox, 2);
            root.Children.Add(_previewBox);

            // Row 3: Action buttons
            WrapPanel actions = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            _btnMount = MakeButton("🚀 一键临时挂载", true);
            _btnMount.Margin = new Thickness(0, 0, 8, 4);
            _btnMount.Click += delegate { DoMount(); };

            _btnUnmount = MakeButton("🧹 一键无残留卸载", false);
            _btnUnmount.Margin = new Thickness(0, 0, 8, 4);
            _btnUnmount.Click += delegate { DoUnmount(); };

            _btnScan = MakeButton("🔍 扫描零残留", false);
            _btnScan.Margin = new Thickness(0, 0, 8, 4);
            _btnScan.Click += delegate { DoScan(); };

            Button btnGoLive = MakeButton("⚡ 去连接实时热调", false);
            btnGoLive.Margin = new Thickness(0, 0, 8, 4);
            btnGoLive.Click += delegate
            {
                OpenLiveConnectAfter = true;
                DialogResult = true;
            };

            actions.Children.Add(_btnMount);
            actions.Children.Add(_btnUnmount);
            actions.Children.Add(_btnScan);
            actions.Children.Add(btnGoLive);
            Grid.SetRow(actions, 3);
            root.Children.Add(actions);

            // Row 4: Footer
            Grid footer = new Grid();
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _statusText = new TextBlock
            {
                Text = "提示：挂载仅插入带标记的一行语句或围栏块，卸载时绝不覆盖你的正式改动。",
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap
            };
            Grid.SetColumn(_statusText, 0);
            footer.Children.Add(_statusText);

            Button btnClose = MakeButton("关闭", false);
            btnClose.Click += delegate { DialogResult = false; };
            Grid.SetColumn(btnClose, 1);
            footer.Children.Add(btnClose);

            Grid.SetRow(footer, 4);
            root.Children.Add(footer);

            Content = root;
            RefreshRecentDropdown();
            if (!string.IsNullOrWhiteSpace(_dirBox.Text) && Directory.Exists(_dirBox.Text))
            {
                InspectCurrentDir();
            }
            else
            {
                UpdateButtonStates();
            }
        }

        private void BrowseFolder()
        {
            using (WinForms.FolderBrowserDialog dlg = new WinForms.FolderBrowserDialog())
            {
                dlg.Description = "选择原生桌面项目根目录（WPF / WinForms / WinUI 3 / PyQt / PySide / Tkinter）";
                if (!string.IsNullOrWhiteSpace(_dirBox.Text) && Directory.Exists(_dirBox.Text))
                {
                    dlg.SelectedPath = _dirBox.Text;
                }
                if (dlg.ShowDialog() == WinForms.DialogResult.OK)
                {
                    _dirBox.Text = dlg.SelectedPath;
                    InspectCurrentDir();
                }
            }
        }

        private void RefreshRecentDropdown()
        {
            _updatingRecent = true;
            try
            {
                _recentCombo.Items.Clear();
                List<MountedProjectRecord> list = BridgeInjector.LoadMountedProjects();
                if (list.Count == 0)
                {
                    _recentCombo.Items.Add(new ComboBoxItem { Content = "（当前无已登记的临时挂载项目）", Tag = "" });
                    _recentCombo.SelectedIndex = 0;
                    _recentCombo.IsEnabled = false;
                }
                else
                {
                    _recentCombo.IsEnabled = true;
                    _recentCombo.Items.Add(new ComboBoxItem { Content = "（选择项目快速切换并卸载…）", Tag = "" });
                    for (int i = 0; i < list.Count; i++)
                    {
                        _recentCombo.Items.Add(new ComboBoxItem
                        {
                            Content = string.Format("[{0}] {1}  ({2})", list[i].Framework, list[i].ProjectDir, list[i].MountedAt),
                            Tag = list[i].ProjectDir
                        });
                    }
                    _recentCombo.SelectedIndex = 0;
                }
            }
            finally
            {
                _updatingRecent = false;
            }
        }

        private void OnRecentSelected(object sender, SelectionChangedEventArgs e)
        {
            if (_updatingRecent) return;
            ComboBoxItem item = _recentCombo.SelectedItem as ComboBoxItem;
            string dir = item != null ? item.Tag as string : null;
            if (!string.IsNullOrEmpty(dir))
            {
                _dirBox.Text = dir;
                InspectCurrentDir();
            }
        }

        private void InspectCurrentDir()
        {
            string dir = (_dirBox.Text ?? "").Trim();
            _inspection = BridgeInjector.InspectProject(dir);

            _fwBadge.Text = "框架：" + _inspection.FrameworkLabel;
            if (_inspection.IsMounted)
            {
                _stateBadge.Text = string.Format("状态：已挂载 / 残留 {0} 处", _inspection.Residue.Count);
                _stateBadge.Foreground = new SolidColorBrush(Color.FromRgb(251, 191, 36));
            }
            else if (_inspection.Framework != BridgeFramework.Unknown)
            {
                _stateBadge.Text = "状态：干净（未挂载）";
                _stateBadge.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
            }
            else
            {
                _stateBadge.Text = "状态：未识别";
                _stateBadge.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            }

            _candidateCombo.Items.Clear();
            for (int i = 0; i < _inspection.Candidates.Count; i++)
            {
                _candidateCombo.Items.Add(_inspection.Candidates[i]);
            }
            if (_candidateCombo.Items.Count > 0) _candidateCombo.SelectedIndex = 0;

            _statusText.Text = _inspection.Message;
            UpdatePreview();
            UpdateButtonStates();
        }

        private void UpdatePreview()
        {
            if (_inspection == null)
            {
                _previewBox.Text = "请选择项目目录后点击「🔍 识别项目」。";
                return;
            }
            if (_inspection.IsMounted)
            {
                string txt = "检测到该项目存在临时挂载或残留项（点击「🧹 一键无残留卸载」可精准清除）：\r\n\r\n";
                for (int i = 0; i < _inspection.Residue.Count; i++)
                {
                    txt += " - " + _inspection.Residue[i] + "\r\n";
                }
                _previewBox.Text = txt;
                return;
            }
            BridgeCandidate cand = _candidateCombo.SelectedItem as BridgeCandidate;
            _previewBox.Text = BridgeInjector.BuildMountPreview(_inspection, cand);
        }

        private void UpdateButtonStates()
        {
            bool hasDir = _inspection != null && !string.IsNullOrEmpty(_inspection.ProjectDir) && Directory.Exists(_inspection.ProjectDir);
            bool canMount = hasDir && !_inspection.IsMounted &&
                _inspection.Framework != BridgeFramework.Unknown &&
                _candidateCombo.SelectedItem is BridgeCandidate;
            _btnMount.IsEnabled = canMount;
            _btnUnmount.IsEnabled = hasDir;
            _btnScan.IsEnabled = hasDir;
        }

        private void DoMount()
        {
            BridgeCandidate cand = _candidateCombo.SelectedItem as BridgeCandidate;
            BridgeOperationResult res = BridgeInjector.Mount(_inspection, cand);
            _statusText.Text = res.Summary;
            string log = res.Summary + "\r\n\r\n" + string.Join("\r\n", res.Details.ToArray());
            RefreshRecentDropdown();
            InspectCurrentDir();
            _previewBox.Text = log;
        }

        private void DoUnmount()
        {
            string dir = (_dirBox.Text ?? "").Trim();
            BridgeOperationResult res = BridgeInjector.Unmount(dir);
            _statusText.Text = res.Summary;
            string log = res.Summary + "\r\n\r\n" + string.Join("\r\n", res.Details.ToArray());
            RefreshRecentDropdown();
            InspectCurrentDir();
            _previewBox.Text = log;
        }

        private void DoScan()
        {
            string dir = (_dirBox.Text ?? "").Trim();
            List<string> left = BridgeInjector.ScanResidue(dir);
            if (left.Count == 0)
            {
                _statusText.Text = "扫描通过：0 处残留（100% 干净）。";
                _previewBox.Text = "✅ 零残留核验通过！目录中未发现 .ai-ui-tuner-bridge.json、临时 Bridge 文件或 [AI-UI-TUNER-TEMP] 标记。\r\n\r\n目录：" + dir;
            }
            else
            {
                _statusText.Text = string.Format("发现 {0} 处残留，建议点击「🧹 一键无残留卸载」。", left.Count);
                _previewBox.Text = "⚠️ 发现以下临时挂载残留项：\r\n\r\n - " + string.Join("\r\n - ", left.ToArray());
            }
        }

        private static TextBlock MakeBadge(string text, Color fg)
        {
            return new TextBlock
            {
                Text = text,
                Foreground = new SolidColorBrush(fg),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold
            };
        }

        private static Border WrapBadge(TextBlock tb)
        {
            return new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(11, 15, 23)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(10, 3, 10, 3),
                Margin = new Thickness(0, 0, 8, 0),
                Child = tb
            };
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
