using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace AiUiTuner
{
    /// <summary>
    /// Transparent, click-through topmost desktop overlay highlighting a control inside a live native window.
    /// </summary>
    internal sealed class LiveHighlightOverlay : Window
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        public LiveHighlightOverlay()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            ResizeMode = ResizeMode.NoResize;
            IsHitTestVisible = false;
            Width = 10;
            Height = 10;
            Left = -32000;
            Top = -32000;

            Border frame = new Border
            {
                BorderBrush = new SolidColorBrush(Color.FromRgb(34, 211, 238)),
                BorderThickness = new Thickness(2.5),
                Background = new SolidColorBrush(Color.FromArgb(34, 34, 211, 238)),
                CornerRadius = new CornerRadius(3),
                IsHitTestVisible = false
            };
            Content = frame;

            SourceInitialized += delegate
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
                SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
            };
        }

        public void ShowPhysicalRect(int xPx, int yPx, int wPx, int hPx)
        {
            if (wPx < 2 || hPx < 2)
            {
                HideHighlight();
                return;
            }
            if (!IsVisible)
            {
                Show();
            }

            double scaleX = 1.0;
            double scaleY = 1.0;
            try
            {
                PresentationSource src = PresentationSource.FromVisual(this);
                if (src != null && src.CompositionTarget != null)
                {
                    scaleX = src.CompositionTarget.TransformToDevice.M11;
                    scaleY = src.CompositionTarget.TransformToDevice.M22;
                }
            }
            catch
            {
            }

            if (scaleX <= 0) scaleX = 1.0;
            if (scaleY <= 0) scaleY = 1.0;

            Left = xPx / scaleX;
            Top = yPx / scaleY;
            Width = Math.Max(4, wPx / scaleX);
            Height = Math.Max(4, hPx / scaleY);
        }

        public void HideHighlight()
        {
            if (IsVisible)
            {
                Hide();
            }
        }
    }
}
