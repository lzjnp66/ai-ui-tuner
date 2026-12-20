using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinForms = System.Windows.Forms;
using MediaColor = System.Windows.Media.Color;

namespace AiUiTuner
{
    internal enum PickerResultMode
    {
        None,
        WindowHandle,
        BitmapImage
    }

    internal sealed class WindowPickerDialog : Window
    {
        private readonly IntPtr _excludeHwnd;
        private readonly TextBox _filterBox;
        private readonly ListBox _listBox;
        private readonly TextBlock _hintText;
        private List<WindowSummary> _allWindows;

        public PickerResultMode ResultMode { get; private set; }
        public IntPtr SelectedHwnd { get; private set; }
        public Bitmap SelectedBitmap { get; private set; }
        public string SelectedImageTitle { get; private set; }

        public WindowPickerDialog(Window owner) : this(owner, false)
        {
        }

        public WindowPickerDialog(Window owner, bool autoCrosshair)
        {
            Owner = owner;
            _excludeHwnd = NativeWindowCapture.GetHwnd(owner);
            ResultMode = PickerResultMode.None;
            _allWindows = new List<WindowSummary>();

            Title = "选择要改的桌面软件或截图";
            Width = 740;
            Height = 530;
            MinWidth = 600;
            MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = new SolidColorBrush(MediaColor.FromRgb(15, 23, 42));
            Foreground = new SolidColorBrush(MediaColor.FromRgb(226, 232, 240));

            Grid root = new Grid { Margin = new Thickness(16) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Top recommended banner + secondary actions
            StackPanel topArea = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            Border heroBanner = new Border
            {
                Background = new SolidColorBrush(MediaColor.FromRgb(16, 36, 54)),
                BorderBrush = new SolidColorBrush(MediaColor.FromRgb(34, 211, 238)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 10)
            };
            Grid bannerGrid = new Grid();
            bannerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bannerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel bannerText = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            bannerText.Children.Add(new TextBlock
            {
                Text = "🎯 点一下屏幕上的软件（最简单，推荐）",
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(MediaColor.FromRgb(248, 250, 252))
            });
            bannerText.Children.Add(new TextBlock
            {
                Text = "点右侧按钮后本窗口会自动躲开，在屏幕上点一下目标软件即可抓进来。",
                FontSize = 12,
                Foreground = new SolidColorBrush(MediaColor.FromRgb(186, 230, 253)),
                Margin = new Thickness(0, 2, 0, 0)
            });
            Grid.SetColumn(bannerText, 0);
            bannerGrid.Children.Add(bannerText);

            Button btnCrosshair = MakeButton("开始点选", true);
            btnCrosshair.Height = 34;
            btnCrosshair.Margin = new Thickness(0);
            btnCrosshair.Click += delegate { PickByCrosshair(); };
            Grid.SetColumn(btnCrosshair, 1);
            bannerGrid.Children.Add(btnCrosshair);

            heroBanner.Child = bannerGrid;
            topArea.Children.Add(heroBanner);

            WrapPanel actions = new WrapPanel();

            Button btnClipboard = MakeButton("📋 粘贴剪贴板截图", false);
            btnClipboard.Click += delegate { ImportFromClipboard(); };
            actions.Children.Add(btnClipboard);

            Button btnFile = MakeButton("🖼️ 打开本地图片", false);
            btnFile.Click += delegate { ImportFromImageFile(); };
            actions.Children.Add(btnFile);

            Button btnRefresh = MakeButton("🔄 刷新软件列表", false);
            btnRefresh.Click += delegate { RefreshList(); };
            actions.Children.Add(btnRefresh);

            topArea.Children.Add(actions);

            Grid.SetRow(topArea, 0);
            root.Children.Add(topArea);

            // Search filter
            Grid filterRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            TextBlock filterLbl = new TextBlock
            {
                Text = "筛选：",
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(MediaColor.FromRgb(148, 163, 184)),
                Margin = new Thickness(0, 0, 6, 0)
            };
            Grid.SetColumn(filterLbl, 0);
            filterRow.Children.Add(filterLbl);

            _filterBox = new TextBox
            {
                Height = 28,
                Padding = new Thickness(8, 4, 8, 4),
                Background = new SolidColorBrush(MediaColor.FromRgb(11, 15, 23)),
                Foreground = new SolidColorBrush(MediaColor.FromRgb(241, 245, 249)),
                BorderBrush = new SolidColorBrush(MediaColor.FromRgb(51, 65, 85)),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _filterBox.TextChanged += delegate { ApplyFilter(); };
            Grid.SetColumn(_filterBox, 1);
            filterRow.Children.Add(_filterBox);

            Grid.SetRow(filterRow, 1);
            root.Children.Add(filterRow);

            // Window list
            _listBox = new ListBox
            {
                Background = new SolidColorBrush(MediaColor.FromRgb(11, 15, 23)),
                Foreground = new SolidColorBrush(MediaColor.FromRgb(226, 232, 240)),
                BorderBrush = new SolidColorBrush(MediaColor.FromRgb(40, 52, 72)),
                FontSize = 12.5,
                Padding = new Thickness(4)
            };
            _listBox.MouseDoubleClick += delegate { ConfirmSelectedWindow(); };
            Grid.SetRow(_listBox, 2);
            root.Children.Add(_listBox);

            // Footer
            Grid footer = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _hintText = new TextBlock
            {
                Text = "提示：支持微信、浏览器、灵动岛悬浮窗等任意桌面软件。双击列表项或点「开始改图」即可。",
                Foreground = new SolidColorBrush(MediaColor.FromRgb(148, 163, 184)),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_hintText, 0);
            footer.Children.Add(_hintText);

            StackPanel btns = new StackPanel { Orientation = Orientation.Horizontal };
            Button okBtn = MakeButton("开始改图", true);
            okBtn.Click += delegate { ConfirmSelectedWindow(); };
            Button cancelBtn = MakeButton("取消", false);
            cancelBtn.Margin = new Thickness(6, 0, 0, 0);
            cancelBtn.Click += delegate { DialogResult = false; };
            btns.Children.Add(okBtn);
            btns.Children.Add(cancelBtn);
            Grid.SetColumn(btns, 1);
            footer.Children.Add(btns);

            Grid.SetRow(footer, 3);
            root.Children.Add(footer);

            Content = root;
            Loaded += delegate
            {
                RefreshList();
                if (autoCrosshair)
                {
                    PickByCrosshair();
                }
            };
        }

        private void RefreshList()
        {
            _allWindows = NativeWindowCapture.EnumCapturableWindows(_excludeHwnd);
            ApplyFilter();
            _hintText.Text = string.Format("找到 {0} 个打开中的桌面软件（含悬浮窗）· 可输入名称快速筛选", _allWindows.Count);
        }

        private void ApplyFilter()
        {
            string q = (_filterBox.Text ?? "").Trim().ToLowerInvariant();
            _listBox.Items.Clear();
            for (int i = 0; i < _allWindows.Count; i++)
            {
                WindowSummary ws = _allWindows[i];
                if (!string.IsNullOrEmpty(q))
                {
                    string hay = (ws.Title + " " + ws.ProcessName + " " + ws.ClassName).ToLowerInvariant();
                    if (!hay.Contains(q)) continue;
                }
                ListBoxItem item = new ListBoxItem
                {
                    Content = ws.SimpleDisplayLine,
                    ToolTip = ws.DisplayLine,
                    Tag = ws,
                    Padding = new Thickness(10, 7, 10, 7)
                };
                _listBox.Items.Add(item);
            }
            if (_listBox.Items.Count > 0) _listBox.SelectedIndex = 0;
        }

        private void ConfirmSelectedWindow()
        {
            ListBoxItem item = _listBox.SelectedItem as ListBoxItem;
            if (item == null || !(item.Tag is WindowSummary))
            {
                _hintText.Text = "请先在列表中选中一个目标窗口，或点击上方「点击屏幕拾取窗口」。";
                return;
            }
            WindowSummary ws = (WindowSummary)item.Tag;
            ResultMode = PickerResultMode.WindowHandle;
            SelectedHwnd = ws.Hwnd;
            DialogResult = true;
        }

        private void PickByCrosshair()
        {
            Hide();
            if (Owner != null) Owner.Hide();
            Thread.Sleep(120);

            IntPtr picked = IntPtr.Zero;
            Window overlay = new Window
            {
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = new SolidColorBrush(MediaColor.FromArgb(24, 34, 211, 238)),
                Topmost = true,
                ShowInTaskbar = false,
                ResizeMode = ResizeMode.NoResize,
                Cursor = Cursors.Cross,
                Left = SystemParameters.VirtualScreenLeft,
                Top = SystemParameters.VirtualScreenTop,
                Width = SystemParameters.VirtualScreenWidth,
                Height = SystemParameters.VirtualScreenHeight
            };

            Border tip = new Border
            {
                Background = new SolidColorBrush(MediaColor.FromArgb(220, 15, 23, 42)),
                BorderBrush = new SolidColorBrush(MediaColor.FromRgb(34, 211, 238)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(16, 8, 16, 8),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 26, 0, 0)
            };
            tip.Child = new TextBlock
            {
                Text = "点一下你想改的软件窗口 · 按 Esc 取消",
                Foreground = new SolidColorBrush(MediaColor.FromRgb(248, 250, 252)),
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold
            };
            overlay.Content = tip;

            overlay.MouseLeftButtonDown += delegate
            {
                overlay.Hide();
                Thread.Sleep(60);
                picked = NativeWindowCapture.GetWindowAtCursorRoot();
                overlay.Close();
            };
            overlay.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape)
                {
                    picked = IntPtr.Zero;
                    overlay.Close();
                }
            };

            overlay.ShowDialog();

            if (Owner != null) Owner.Show();

            IntPtr myHwnd = NativeWindowCapture.GetHwnd(this);
            if (picked != IntPtr.Zero && picked != _excludeHwnd && picked != myHwnd)
            {
                ResultMode = PickerResultMode.WindowHandle;
                SelectedHwnd = picked;
                DialogResult = true;
                return;
            }

            Show();
            Activate();
            _hintText.Text = "已取消屏幕拾取。";
        }

        private void ImportFromClipboard()
        {
            try
            {
                if (WinForms.Clipboard.ContainsImage())
                {
                    System.Drawing.Image img = WinForms.Clipboard.GetImage();
                    if (img != null)
                    {
                        SelectedBitmap = new Bitmap(img);
                        SelectedImageTitle = "剪贴板截图";
                        ResultMode = PickerResultMode.BitmapImage;
                        DialogResult = true;
                        return;
                    }
                }
                _hintText.Text = "剪贴板里当前没有图片，请先用 Win+Shift+S 截一张图再试。";
            }
            catch (Exception ex)
            {
                _hintText.Text = "读取剪贴板失败：" + ex.Message;
            }
        }

        private void ImportFromImageFile()
        {
            using (WinForms.OpenFileDialog dlg = new WinForms.OpenFileDialog())
            {
                dlg.Filter = "图片文件 (*.png;*.jpg;*.jpeg;*.bmp;*.webp)|*.png;*.jpg;*.jpeg;*.bmp;*.webp|所有文件 (*.*)|*.*";
                if (dlg.ShowDialog() == WinForms.DialogResult.OK)
                {
                    try
                    {
                        using (Bitmap loaded = new Bitmap(dlg.FileName))
                        {
                            SelectedBitmap = new Bitmap(loaded);
                        }
                        SelectedImageTitle = System.IO.Path.GetFileName(dlg.FileName);
                        ResultMode = PickerResultMode.BitmapImage;
                        DialogResult = true;
                    }
                    catch (Exception ex)
                    {
                        _hintText.Text = "打开图片失败：" + ex.Message;
                    }
                }
            }
        }

        private static Button MakeButton(string text, bool accent)
        {
            Button btn = new Button
            {
                Content = text,
                Height = 30,
                Margin = new Thickness(0, 0, 8, 4),
                Padding = new Thickness(12, 0, 12, 0),
                Cursor = Cursors.Hand,
                FontSize = 12,
                BorderThickness = new Thickness(1)
            };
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
            }
            return btn;
        }
    }
}
