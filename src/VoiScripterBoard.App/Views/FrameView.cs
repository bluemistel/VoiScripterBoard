using System.Windows;
using System.Windows.Media;
using VoiScripterBoard.App.Services;
using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.App.Views;

/// <summary>再生計画の1フレームを表示する（16:9 に収めて中央に置く）。プレビューと編集画面で使う。</summary>
public sealed class FrameView : FrameworkElement
{
    private FrameRenderer? _renderer;
    private double _timeMs;

    public FrameView()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    public ProjectVideoSettings Video { get; set; } = new();

    public FrameRenderer? Renderer
    {
        get => _renderer;
        set
        {
            _renderer = value;
            InvalidateVisual();
        }
    }

    public double TimeMs
    {
        get => _timeMs;
        set
        {
            _timeMs = value;
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = new Size(ActualWidth, ActualHeight);
        dc.DrawRectangle(Brushes.Black, null, new Rect(size));
        if (_renderer is null || size.Width <= 0 || size.Height <= 0) return;
        var s = Math.Min(size.Width / Video.Width, size.Height / Video.Height);
        var ox = (size.Width - Video.Width * s) / 2;
        var oy = (size.Height - Video.Height * s) / 2;
        dc.PushTransform(new TranslateTransform(ox, oy));
        dc.PushTransform(new ScaleTransform(s, s));
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, Video.Width, Video.Height)));
        _renderer.Draw(dc, _timeMs);
        dc.Pop();
        dc.Pop();
        dc.Pop();
    }
}
