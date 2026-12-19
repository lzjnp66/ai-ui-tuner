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

        public WindowPickerDialog(Window owner)
        {
            Owner = owner;
            _excludeHwnd = NativeWindowCapture.GetHwnd(owner);
            ResultMode = PickerResultMode.None;
            _allWindows = new List<WindowSummary>();

            Title = "抓取原生桌面窗口 / 导入 UI 截图（支持 WPF 灵动岛、PyQt、Flutter 等）";
            Width = 760;
            Height = 520;
            MinWidth = 620;
            MinHeight = 400;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = new SolidColorBrush(MediaColor.FromRgb(15, 23, 42));
            Foreground = new SolidColorBrush(MediaColor.FromRgb(226, 232, 240));

            Grid root = new Grid { Margin = new Thickness(14) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Top action bar
            WrapPanel actions = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };

            Button btnCrosshair = MakeButton("🎯 点击屏幕拾取窗口", true);
            btnCrosshair.Click += delegate { PickByCrosshair(); };
            actions.Children.Add(btnCrosshair);

            Button btnClipboard = MakeButton("📋 粘贴剪贴板截图", false);
            btnClipboard.Click += delegate { ImportFromClipboard(); };
            actions.Children.Add(btnClipboard);

            Button btnFile = MakeButton("🖼️ 导入本地截图", false);
            btnFile.Click += delegate { ImportFromImageFile(); };
            actions.Children.Add(btnFile);

            Button btnRefresh = MakeButton("🔄 刷新列表", false);
            btnRefresh.Click += delegate { RefreshList(); };
            actions.Children.Add(btnRefresh);

            Grid.SetRow(actions, 0);
            root.Children.Add(actions);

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
                Text = "提示：已自动包含无任务栏的置顶透明悬浮窗（如 Loom 灵动岛）。双击列表项即可抓取。",
                Foreground = new SolidColorBrush(MediaColor.FromRgb(148, 163, 184)),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_hintText, 0);
            footer.Children.Add(_hintText);

            StackPanel btns = new StackPanel { Orientation = Orientation.Horizontal };
            Button okBtn = MakeButton("抓取并调参", true);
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
            Loaded += delegate { RefreshList(); };
        }

        private void RefreshList()
        {
            _allWindows = NativeWindowCapture.EnumCapturableWindows(_excludeHwnd);
            ApplyFilter();
            _hintText.Text = string.Format("共发现 {0} 个可抓取窗口（含置顶透明悬浮窗）· 可输入 Loom / Island 秒筛", _allWindows.Count);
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
                    Content = ws.DisplayLine,
                    Tag = ws,
                    Padding = new Thickness(8, 6, 8, 6)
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
                Text = "单击要抓取的桌面窗口（如灵动岛 / PyQt 工具）· 按 Esc 取消",
                Foreground = new SolidColorBrush(MediaColor.FromRgb(248, 250, 252)),
                FontSize = 13,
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
