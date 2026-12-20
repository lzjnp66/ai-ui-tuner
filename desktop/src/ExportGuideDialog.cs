using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AiUiTuner
{
    internal sealed class ExportGuideDialog : Window
    {
        private readonly Button _btnCopyText;
        private readonly Button _btnCopyImg;
        private readonly TextBlock _hintText;

        private readonly Func<bool> _copyTextAction;
        private readonly Func<bool> _copyImageAction;
        private readonly Action _savePackageAction;

        public ExportGuideDialog(
            Window owner,
            int changeCount,
            bool hasAnnotatedImage,
            Func<bool> copyTextAction,
            Func<bool> copyImageAction,
            Action savePackageAction)
        {
            Owner = owner;
            _copyTextAction = copyTextAction;
            _copyImageAction = copyImageAction;
            _savePackageAction = savePackageAction;

            Title = "📋 一键发给 AI";
            Width = 460;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = new SolidColorBrush(Color.FromRgb(15, 23, 42));
            Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240));

            StackPanel root = new StackPanel { Margin = new Thickness(20) };

            TextBlock heading = new TextBlock
            {
                Text = changeCount > 0
                    ? string.Format("已整理好 {0} 处界面修改", changeCount)
                    : "当前还没有修改记录",
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(248, 250, 252)),
                Margin = new Thickness(0, 0, 0, 6)
            };
            root.Children.Add(heading);

            TextBlock sub = new TextBlock
            {
                Text = hasAnnotatedImage
                    ? "带图发给 AI 看得最准，按下面两步点一下再粘进聊天框就行："
                    : "复制后打开任意 AI 聊天框，直接按 Ctrl+V 发送即可。",
                FontSize = 12.5,
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 14)
            };
            root.Children.Add(sub);

            // Way 1 card
            Border way1 = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(20, 28, 43)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(34, 211, 238)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14),
                Margin = new Thickness(0, 0, 0, 12)
            };
            StackPanel w1Stack = new StackPanel();
            w1Stack.Children.Add(new TextBlock
            {
                Text = "方式一 · 聊天框直接粘（推荐）",
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(103, 232, 249)),
                Margin = new Thickness(0, 0, 0, 10)
            });

            _btnCopyText = MakeBigButton("1️⃣ 复制修改说明文字", true);
            _btnCopyText.Click += delegate
            {
                if (_copyTextAction != null && _copyTextAction())
                {
                    _btnCopyText.Content = "✅ 文字已复制（去 AI 聊天框按 Ctrl+V）";
                    _btnCopyText.Background = new SolidColorBrush(Color.FromRgb(16, 185, 129));
                    _btnCopyText.BorderBrush = new SolidColorBrush(Color.FromRgb(16, 185, 129));
                    _hintText.Text = hasAnnotatedImage
                        ? "文字已复制！再点下方第 2 步把编号截图也粘给 AI，改得更准。"
                        : "已复制！现在切换到 AI 对话框按 Ctrl+V 发送即可。";
                }
            };
            w1Stack.Children.Add(_btnCopyText);

            if (hasAnnotatedImage)
            {
                _btnCopyImg = MakeBigButton("2️⃣ 复制带编号的标注图", false);
                _btnCopyImg.Margin = new Thickness(0, 8, 0, 0);
                _btnCopyImg.Click += delegate
                {
                    if (_copyImageAction != null && _copyImageAction())
                    {
                        _btnCopyImg.Content = "✅ 标注图已复制（再去 AI 里按 Ctrl+V）";
                        _btnCopyImg.Background = new SolidColorBrush(Color.FromRgb(16, 185, 129));
                        _btnCopyImg.Foreground = new SolidColorBrush(Color.FromRgb(9, 13, 22));
                        _btnCopyImg.BorderBrush = new SolidColorBrush(Color.FromRgb(16, 185, 129));
                        _hintText.Text = "两步都完成了！把文字和截图一起发给 AI 即可。";
                    }
                };
                w1Stack.Children.Add(_btnCopyImg);
            }
            way1.Child = w1Stack;
            root.Children.Add(way1);

            // Way 2 card
            Border way2 = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(20, 28, 43)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14),
                Margin = new Thickness(0, 0, 0, 12)
            };
            StackPanel w2Stack = new StackPanel();
            w2Stack.Children.Add(new TextBlock
            {
                Text = "方式二 · 存成文件并打开文件夹（适合拖进 AI）",
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                Margin = new Thickness(0, 0, 0, 8)
            });
            Button btnSavePkg = MakeBigButton("📦 存成文件并打开文件夹", false);
            btnSavePkg.Click += delegate
            {
                if (_savePackageAction != null) _savePackageAction();
                DialogResult = true;
            };
            w2Stack.Children.Add(btnSavePkg);
            way2.Child = w2Stack;
            root.Children.Add(way2);

            _hintText = new TextBlock
            {
                Text = "适配 Antigravity、ChatGPT、Claude、Cursor、豆包等所有 AI 对话框。",
                FontSize = 11.5,
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12)
            };
            root.Children.Add(_hintText);

            Button btnClose = new Button
            {
                Content = "完成",
                Width = 88,
                Height = 30,
                HorizontalAlignment = HorizontalAlignment.Right,
                Background = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
                Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
                Cursor = Cursors.Hand
            };
            btnClose.Click += delegate { DialogResult = true; };
            root.Children.Add(btnClose);

            Content = root;
        }

        private static Button MakeBigButton(string text, bool accent)
        {
            Button btn = new Button
            {
                Content = text,
                Height = 38,
                Padding = new Thickness(12, 0, 12, 0),
                FontSize = 13,
                Cursor = Cursors.Hand,
                BorderThickness = new Thickness(1),
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            if (accent)
            {
                btn.Background = new SolidColorBrush(Color.FromRgb(34, 211, 238));
                btn.Foreground = new SolidColorBrush(Color.FromRgb(9, 13, 22));
                btn.BorderBrush = new SolidColorBrush(Color.FromRgb(34, 211, 238));
                btn.FontWeight = FontWeights.Bold;
            }
            else
            {
                btn.Background = new SolidColorBrush(Color.FromRgb(30, 41, 59));
                btn.Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249));
                btn.BorderBrush = new SolidColorBrush(Color.FromRgb(71, 85, 105));
                btn.FontWeight = FontWeights.SemiBold;
            }
            return btn;
        }
    }
}
