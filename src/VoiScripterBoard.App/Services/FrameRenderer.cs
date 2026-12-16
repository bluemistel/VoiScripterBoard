using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VoiScripterBoard.Core.Export;
using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.App.Services;

/// <summary>
/// 再生計画の1フレームを描く。プレビュー（画面）と動画書き出し（RenderTargetBitmap）で共通。
/// 座標は動画のピクセル（0〜幅, 0〜高さ）。カメラは YMM4 と同じ X / Y / 拡大率で置く。
/// </summary>
public sealed class FrameRenderer
{
    private readonly PlaybackPlan _plan;
    private readonly ProjectVideoSettings _video;
    private readonly Func<Cut, BitmapSource?> _loadCanvas;
    private readonly SubtitleStyle? _style;
    private readonly IReadOnlyDictionary<string, string>? _speakerColors;
    private readonly Typeface? _typeface;
    private readonly Dictionary<Cut, BitmapSource?> _images = [];
    private readonly Dictionary<PlanSubtitle, (Geometry Geometry, Brush Fill, Pen? Stroke)> _subtitleCache = [];

    /// <param name="subtitles">字幕の見た目。null なら字幕を描かない。</param>
    /// <param name="speakerColors">話者名 → 色（縁取りを話者の色にするとき）。</param>
    public FrameRenderer(PlaybackPlan plan, ProjectVideoSettings video, Func<Cut, BitmapSource?> loadCanvas,
        SubtitleStyle? subtitles, IReadOnlyDictionary<string, string>? speakerColors = null)
    {
        _plan = plan;
        _video = video;
        _loadCanvas = loadCanvas;
        _style = subtitles?.Clone();
        _speakerColors = speakerColors;
        if (_style is not null)
            _typeface = new Typeface(new FontFamily(_style.FontFamily), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    }

    public PlaybackPlan Plan => _plan;

    /// <summary>絵を読み直す（描画ウィンドウで描き直したあと）。</summary>
    public void Invalidate(Cut? cut = null)
    {
        if (cut is null) _images.Clear();
        else _images.Remove(cut);
    }

    private BitmapSource? Image(Cut cut)
    {
        if (!_images.TryGetValue(cut, out var img))
        {
            img = _loadCanvas(cut);
            _images[cut] = img;
        }
        return img;
    }

    public void Draw(DrawingContext dc, double ms)
    {
        dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, _video.Width, _video.Height));
        var i = _plan.IndexAt(ms);
        if (i < 0) return;
        var pc = _plan.Cuts[i];
        var local = ms - pc.StartMs;

        var alpha = 1.0;
        if (pc.InMs > 0 && local < pc.InMs && (pc.FadesIn || pc.CrossFadesIn)) alpha = local / pc.InMs;
        if (pc.Cut.Transition.FadeOut && pc.OutMs > 0 && pc.EndMs - ms < pc.OutMs) alpha = Math.Min(alpha, (pc.EndMs - ms) / pc.OutMs);

        if (pc.CrossFadesIn && local < pc.InMs && i > 0)
        {
            // 前のカットは止めた最後の状態のまま下に敷き、その上に今のカットを重ねていく
            var prev = _plan.Cuts[i - 1];
            DrawCut(dc, prev.Cut, Image(prev.Cut), _video, 1.0, prev.Cut.Transition.FadeOut ? 0 : 1);
        }
        DrawCut(dc, pc.Cut, Image(pc.Cut), _video, pc.Progress(ms), alpha);

        if (_style is not null)
        {
            foreach (var sub in _plan.Subtitles)
            {
                if (sub.StartMs <= ms && ms < sub.EndMs) DrawSubtitle(dc, sub);
            }
        }
    }

    /// <summary>1カットを、カット内の進み具合 progress（0〜1）のカメラで描く。</summary>
    public static void DrawCut(DrawingContext dc, Cut cut, BitmapSource? image, ProjectVideoSettings video, double progress, double alpha)
    {
        if (alpha <= 0) return;
        int cw = cut.Picture.CanvasWidth, ch = cut.Picture.CanvasHeight;
        var t = CameraFraming.Evaluate(cut.Camera, cw, ch, video, progress);
        var s = t.Zoom / 100.0;
        var cx = video.Width / 2.0 + t.X;
        var cy = video.Height / 2.0 + t.Y;
        var rect = new Rect(cx - cw * s / 2, cy - ch * s / 2, cw * s, ch * s);
        if (alpha < 1) dc.PushOpacity(alpha);
        dc.DrawRectangle(Brushes.White, null, rect);
        if (image is not null) dc.DrawImage(image, rect);
        if (alpha < 1) dc.Pop();
    }

    private void DrawSubtitle(DrawingContext dc, PlanSubtitle sub)
    {
        if (!_subtitleCache.TryGetValue(sub, out var cached))
        {
            cached = BuildSubtitle(sub.Text, _style!, _typeface!, _video, _style!.OutlineFor(sub.Speaker, _speakerColors));
            _subtitleCache[sub] = cached;
        }
        if (cached.Stroke is not null) dc.DrawGeometry(null, cached.Stroke, cached.Geometry);
        dc.DrawGeometry(cached.Fill, null, cached.Geometry);
    }

    /// <summary>字幕1つの形と色。設定画面の見本でも使う。</summary>
    public static (Geometry Geometry, Brush Fill, Pen? Stroke) BuildSubtitle(string text, SubtitleStyle style, Typeface typeface,
        ProjectVideoSettings video, string outlineColor)
    {
        var scale = video.Height / 1080.0;
        var fill = Brush(style.TextColor, Colors.Black);
        var ft = new FormattedText(text, CultureInfo.GetCultureInfo("ja-JP"), FlowDirection.LeftToRight, typeface,
            Math.Max(1, style.FontSize) * scale, fill, 1.0)
        {
            TextAlignment = TextAlignment.Center,
            MaxTextWidth = video.Width * 0.95,
        };
        // 既定は YMM4 の字幕（サンプル）と同じく画面下寄り。複数行はまとめて中心をそろえる
        var centerY = video.Height - style.BottomOffset * scale;
        var origin = new Point(video.Width / 2.0 - ft.MaxTextWidth / 2, centerY - ft.Height / 2);
        var geometry = ft.BuildGeometry(origin);
        geometry.Freeze();
        Pen? stroke = null;
        if (style.OutlineWidth > 0)
        {
            stroke = new Pen(Brush(outlineColor, Colors.White), style.OutlineWidth * scale) { LineJoin = PenLineJoin.Round };
            stroke.Freeze();
        }
        return (geometry, fill, stroke);
    }

    private static SolidColorBrush Brush(string color, Color fallback)
    {
        var c = SubtitleStyle.TryParseColor(color, out var a, out var r, out var g, out var b) ? Color.FromArgb(a, r, g, b) : fallback;
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }
}
