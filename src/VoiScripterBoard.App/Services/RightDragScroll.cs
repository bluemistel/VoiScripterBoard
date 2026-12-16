using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace VoiScripterBoard.App.Services;

/// <summary>
/// 右ボタン（ペンのサイドボタン）を押したままドラッグしてスクロールする。
/// 少し（<see cref="Threshold"/>）動かしたらスクロールにして、その操作では右クリックのメニューを出さない。
/// 動かさずに離したら、いつもどおりメニューを出す。
/// </summary>
public static class RightDragScroll
{
    public const double Threshold = 6;

    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(RightDragScroll), new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject d) => (bool)d.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject d, bool value) => d.SetValue(IsEnabledProperty, value);

    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
        "State", typeof(DragState), typeof(RightDragScroll));

    private sealed class DragState
    {
        public Point Start;
        public double StartX;
        public double StartY;
        public ScrollViewer? Viewer;
        public bool Pressed;
        public bool Scrolling;
        /// <summary>直前の操作がスクロールだった（このあと来る右クリックのメニューを出さない）。</summary>
        public bool SuppressMenu;
    }

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element) return;
        if ((bool)e.NewValue)
        {
            element.SetValue(StateProperty, new DragState());
            element.PreviewMouseRightButtonDown += OnDown;
            element.PreviewMouseMove += OnMove;
            element.PreviewMouseRightButtonUp += OnUp;
            element.LostMouseCapture += OnLostCapture;
            if (element is FrameworkElement fe) fe.ContextMenuOpening += OnContextMenuOpening;
        }
        else
        {
            element.PreviewMouseRightButtonDown -= OnDown;
            element.PreviewMouseMove -= OnMove;
            element.PreviewMouseRightButtonUp -= OnUp;
            element.LostMouseCapture -= OnLostCapture;
            if (element is FrameworkElement fe) fe.ContextMenuOpening -= OnContextMenuOpening;
        }
    }

    private static DragState State(object sender) => (DragState)((DependencyObject)sender).GetValue(StateProperty);

    private static void OnDown(object sender, MouseButtonEventArgs e)
    {
        var s = State(sender);
        s.Viewer = FindViewer((DependencyObject)sender);
        if (s.Viewer is null) return;
        s.Start = e.GetPosition((IInputElement)sender);
        s.StartX = s.Viewer.HorizontalOffset;
        s.StartY = s.Viewer.VerticalOffset;
        s.Pressed = true;
        s.Scrolling = false;
        s.SuppressMenu = false;
    }

    private static void OnMove(object sender, MouseEventArgs e)
    {
        var s = State(sender);
        if (!s.Pressed || s.Viewer is not { } viewer) return;
        if (e.RightButton != MouseButtonState.Pressed)
        {
            s.Pressed = false;
            return;
        }
        var element = (UIElement)sender;
        var d = e.GetPosition(element) - s.Start;
        if (!s.Scrolling)
        {
            if (Math.Abs(d.X) < Threshold && Math.Abs(d.Y) < Threshold) return;
            s.Scrolling = true;
            element.CaptureMouse();
            Mouse.OverrideCursor = Cursors.ScrollAll;
        }
        Apply(viewer, s, d);
        e.Handled = true;
    }

    /// <summary>ドラッグした分だけ中身を動かす（つかんで動かす向き）。項目単位でスクロールする欄は、項目の高さで割る。</summary>
    public static void Apply(ScrollViewer viewer, Point startOffset, Vector delta)
    {
        var sx = 1.0;
        var sy = 1.0;
        if (viewer.CanContentScroll)
        {
            if (viewer.ViewportHeight > 0 && viewer.ActualHeight > 0) sy = viewer.ViewportHeight / viewer.ActualHeight;
            if (viewer.ViewportWidth > 0 && viewer.ActualWidth > 0) sx = viewer.ViewportWidth / viewer.ActualWidth;
        }
        viewer.ScrollToHorizontalOffset(startOffset.X - delta.X * sx);
        viewer.ScrollToVerticalOffset(startOffset.Y - delta.Y * sy);
    }

    private static void Apply(ScrollViewer viewer, DragState s, Vector delta) => Apply(viewer, new Point(s.StartX, s.StartY), delta);

    private static void OnUp(object sender, MouseButtonEventArgs e)
    {
        var s = State(sender);
        var wasScrolling = s.Scrolling;
        End(sender, s);
        if (!wasScrolling) return;
        s.SuppressMenu = true;
        e.Handled = true;
    }

    private static void OnLostCapture(object sender, MouseEventArgs e)
    {
        var s = State(sender);
        if (s.Scrolling) End(sender, s);
    }

    private static void End(object sender, DragState s)
    {
        var was = s.Scrolling;
        s.Pressed = false;
        s.Scrolling = false;
        if (!was) return;
        Mouse.OverrideCursor = null;
        if (sender is UIElement { IsMouseCaptured: true } element) element.ReleaseMouseCapture();
    }

    private static void OnContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var s = State(sender);
        if (!s.SuppressMenu) return;
        s.SuppressMenu = false;
        e.Handled = true;
    }

    /// <summary>その要素自身、または中にある最初の ScrollViewer。</summary>
    public static ScrollViewer? FindViewer(DependencyObject d)
    {
        if (d is ScrollViewer sv) return sv;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            if (FindViewer(VisualTreeHelper.GetChild(d, i)) is { } found)
                return found;
        return null;
    }
}
