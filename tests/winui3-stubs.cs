#nullable disable
using System;
using System.Collections.Generic;

namespace Windows.Foundation
{
    public struct Point
    {
        public double X;
        public double Y;
        public Point(double x, double y) { X = x; Y = y; }
    }

    public struct Rect
    {
        public double X;
        public double Y;
        public double Width;
        public double Height;
        public Rect(double x, double y, double width, double height) { X = x; Y = y; Width = width; Height = height; }
    }

    public delegate void TypedEventHandler<TSender, TResult>(TSender sender, TResult args);
}

namespace Windows.UI
{
    public struct Color
    {
        public byte A;
        public byte R;
        public byte G;
        public byte B;
        public static Color FromArgb(byte a, byte r, byte g, byte b)
        {
            return new Color { A = a, R = r, G = g, B = b };
        }
    }
}

namespace Microsoft.UI.Dispatching
{
    public delegate void DispatcherQueueHandler();

    public sealed class DispatcherQueue
    {
        public bool HasThreadAccess { get { return true; } }
        public bool TryEnqueue(DispatcherQueueHandler callback)
        {
            callback();
            return true;
        }
    }
}

namespace Microsoft.UI.Xaml
{
    public enum Visibility
    {
        Visible = 0,
        Collapsed = 1
    }

    public struct Thickness
    {
        public double Left;
        public double Top;
        public double Right;
        public double Bottom;
        public Thickness(double uniform) { Left = Top = Right = Bottom = uniform; }
        public Thickness(double l, double t, double r, double b) { Left = l; Top = t; Right = r; Bottom = b; }
    }

    public struct CornerRadius
    {
        public double TopLeft;
        public double TopRight;
        public double BottomRight;
        public double BottomLeft;
        public CornerRadius(double uniform) { TopLeft = TopRight = BottomRight = BottomLeft = uniform; }
        public CornerRadius(double tl, double tr, double br, double bl) { TopLeft = tl; TopRight = tr; BottomRight = br; BottomLeft = bl; }
    }

    public sealed class WindowEventArgs
    {
        public bool Handled { get; set; }
    }

    public sealed class XamlRoot
    {
        public double RasterizationScale { get; set; }
        public XamlRoot() { RasterizationScale = 1.25; }
    }

    public class DependencyObject
    {
        internal List<DependencyObject> _visualChildren = new List<DependencyObject>();
    }

    public class UIElement : DependencyObject
    {
        public Visibility Visibility { get; set; }
        public double Opacity { get; set; }
        public Microsoft.UI.Xaml.Media.Transform RenderTransform { get; set; }
        public UIElement() { Opacity = 1.0; Visibility = Visibility.Visible; }
        public Microsoft.UI.Xaml.Media.GeneralTransform TransformToVisual(UIElement visual)
        {
            return new Microsoft.UI.Xaml.Media.GeneralTransform();
        }
    }

    public class FrameworkElement : UIElement
    {
        public string Name { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public double ActualWidth { get; set; }
        public double ActualHeight { get; set; }
        public Thickness Margin { get; set; }
        public XamlRoot XamlRoot { get; set; }
        public FrameworkElement()
        {
            Width = double.NaN;
            Height = double.NaN;
            ActualWidth = 100;
            ActualHeight = 40;
            XamlRoot = new XamlRoot();
        }
    }

    public class Window
    {
        public string Title { get; set; }
        public UIElement Content { get; set; }
        public Windows.Foundation.Rect Bounds { get; set; }
        public Microsoft.UI.Dispatching.DispatcherQueue DispatcherQueue { get; set; }
        public event Windows.Foundation.TypedEventHandler<object, WindowEventArgs> Closed;

        public Window()
        {
            DispatcherQueue = new Microsoft.UI.Dispatching.DispatcherQueue();
            Bounds = new Windows.Foundation.Rect(0, 0, 640, 480);
        }

        public void RaiseClosed()
        {
            if (Closed != null) Closed(this, new WindowEventArgs());
        }
    }
}

namespace Microsoft.UI.Xaml.Media
{
    public class GeneralTransform
    {
        public Windows.Foundation.Point TransformPoint(Windows.Foundation.Point point)
        {
            return point;
        }
    }

    public class Transform : GeneralTransform
    {
    }

    public sealed class TranslateTransform : Transform
    {
        public double X { get; set; }
        public double Y { get; set; }
    }

    public sealed class TransformGroup : Transform
    {
        public List<Transform> Children { get; private set; }
        public TransformGroup() { Children = new List<Transform>(); }
    }

    public class Brush
    {
    }

    public sealed class SolidColorBrush : Brush
    {
        public Windows.UI.Color Color { get; set; }
        public SolidColorBrush() { }
        public SolidColorBrush(Windows.UI.Color c) { Color = c; }
    }

    public static class VisualTreeHelper
    {
        public static int GetChildrenCount(Microsoft.UI.Xaml.DependencyObject reference)
        {
            return reference == null ? 0 : reference._visualChildren.Count;
        }
        public static Microsoft.UI.Xaml.DependencyObject GetChild(Microsoft.UI.Xaml.DependencyObject reference, int childIndex)
        {
            return reference._visualChildren[childIndex];
        }
    }
}

namespace Microsoft.UI.Xaml.Shapes
{
    public class Shape : Microsoft.UI.Xaml.FrameworkElement
    {
        public Microsoft.UI.Xaml.Media.Brush Fill { get; set; }
    }
    public class Path : Shape
    {
    }
}

namespace Microsoft.UI.Xaml.Controls
{
    public class Border : Microsoft.UI.Xaml.FrameworkElement
    {
        public Microsoft.UI.Xaml.Thickness Padding { get; set; }
        public Microsoft.UI.Xaml.CornerRadius CornerRadius { get; set; }
        public Microsoft.UI.Xaml.Media.Brush Background { get; set; }
        public Microsoft.UI.Xaml.UIElement Child { get; set; }
    }

    public class Panel : Microsoft.UI.Xaml.FrameworkElement
    {
        public Microsoft.UI.Xaml.Media.Brush Background { get; set; }
        public List<Microsoft.UI.Xaml.UIElement> Children { get; private set; }
        public Panel() { Children = new List<Microsoft.UI.Xaml.UIElement>(); }
    }

    public class Grid : Panel
    {
        public Microsoft.UI.Xaml.Thickness Padding { get; set; }
        public Microsoft.UI.Xaml.CornerRadius CornerRadius { get; set; }
    }

    public class StackPanel : Panel
    {
        public Microsoft.UI.Xaml.Thickness Padding { get; set; }
        public Microsoft.UI.Xaml.CornerRadius CornerRadius { get; set; }
    }

    public class Control : Microsoft.UI.Xaml.FrameworkElement
    {
        public Microsoft.UI.Xaml.Thickness Padding { get; set; }
        public Microsoft.UI.Xaml.CornerRadius CornerRadius { get; set; }
        public double FontSize { get; set; }
        public Microsoft.UI.Xaml.Media.Brush Background { get; set; }
        public Microsoft.UI.Xaml.Media.Brush Foreground { get; set; }
        public Control() { FontSize = 14; }
    }

    public class ContentControl : Control
    {
        public object Content { get; set; }
    }

    public class Button : ContentControl
    {
    }

    public class TextBlock : Microsoft.UI.Xaml.FrameworkElement
    {
        public Microsoft.UI.Xaml.Thickness Padding { get; set; }
        public double FontSize { get; set; }
        public Microsoft.UI.Xaml.Media.Brush Foreground { get; set; }
        public string Text { get; set; }
        public TextBlock() { FontSize = 14; Text = ""; }
    }

    public class TextBox : Control
    {
        public string Text { get; set; }
        public TextBox() { Text = ""; }
    }
}

namespace WinRT.Interop
{
    public static class WindowNative
    {
        public static IntPtr GetWindowHandle(object target)
        {
            return IntPtr.Zero;
        }
    }
}
