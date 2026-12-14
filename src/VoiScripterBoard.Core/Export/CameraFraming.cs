using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.Core.Export;

/// <summary>カメラ枠。キャンバス上の中心（Cx, Cy）と幅で表す。高さは動画の縦横比から決まる。</summary>
public readonly record struct CameraFrame(double Cx, double Cy, double Width)
{
    public double HeightFor(double aspect) => Width / aspect;
}

/// <summary>YMM4 の画像アイテムに入れる位置と拡大率（画面中央が原点、下が＋）。</summary>
public readonly record struct YmmTransform(double X, double Y, double Zoom)
{
    public static YmmTransform Lerp(YmmTransform a, YmmTransform b, double t) =>
        new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Zoom + (b.Zoom - a.Zoom) * t);
}

/// <summary>
/// カメラ枠と YMM4 の X / Y / Zoom の換算、カメラの動きの評価。
/// 動きは YMM4 と同じく X・Y・Zoom をそれぞれ補間して作るので、
/// プレビュー・動画書き出し・ymmp で同じ動きになる。
/// </summary>
public static class CameraFraming
{
    /// <summary>
    /// 既定のカメラ枠: キャンバスの中央に収まる最大の枠（動画の縦横比）。
    /// 描画ウィンドウの点線のカメラ枠と同じ。
    /// </summary>
    public static CameraFrame DefaultFrame(int canvasWidth, int canvasHeight, double aspect = 16.0 / 9.0)
    {
        double fw = canvasWidth;
        var fh = fw / aspect;
        if (fh > canvasHeight) fw = canvasHeight * aspect;
        return new CameraFrame(canvasWidth / 2.0, canvasHeight / 2.0, fw);
    }

    /// <summary>枠をキャンバスの中に収める（はみ出すと絵のない部分が映るため）。</summary>
    public static CameraFrame Clamp(CameraFrame f, int canvasWidth, int canvasHeight, double aspect = 16.0 / 9.0, double minWidth = 64)
    {
        var max = DefaultFrame(canvasWidth, canvasHeight, aspect).Width;
        var w = Math.Clamp(f.Width, Math.Min(minWidth, max), max);
        var h = w / aspect;
        var cx = Math.Clamp(f.Cx, w / 2, canvasWidth - w / 2);
        var cy = Math.Clamp(f.Cy, h / 2, canvasHeight - h / 2);
        return new CameraFrame(cx, cy, w);
    }

    /// <summary>
    /// カメラ枠を YMM4 の X / Y / Zoom に変換する。
    /// YMM4 は拡大率 100% で画像を等倍のまま画面中央に置くので、
    /// 枠が画面いっぱいになる拡大率にして、枠の中心が画面中央に来るようにずらす。
    /// </summary>
    public static YmmTransform ToYmm(CameraFrame frame, int canvasWidth, int canvasHeight, int videoWidth)
    {
        var zoom = videoWidth / frame.Width * 100.0;
        var x = (canvasWidth / 2.0 - frame.Cx) * zoom / 100.0;
        var y = (canvasHeight / 2.0 - frame.Cy) * zoom / 100.0;
        return new YmmTransform(Round(x), Round(y), Round(zoom));
    }

    /// <summary>YMM4 の X / Y / Zoom からカメラ枠に戻す。</summary>
    public static CameraFrame FromYmm(YmmTransform t, int canvasWidth, int canvasHeight, int videoWidth)
    {
        var width = videoWidth * 100.0 / t.Zoom;
        return new CameraFrame(canvasWidth / 2.0 - t.X * 100.0 / t.Zoom, canvasHeight / 2.0 - t.Y * 100.0 / t.Zoom, width);
    }

    /// <summary>カメラの開始と終了を YMM4 の値で返す。</summary>
    public static (YmmTransform Start, YmmTransform End) Endpoints(CameraMove camera, int canvasWidth, int canvasHeight, ProjectVideoSettings video)
    {
        var aspect = (double)video.Width / video.Height;
        var start = camera.Start ?? DefaultFrame(canvasWidth, canvasHeight, aspect);
        var end = camera.End ?? start;
        return (ToYmm(start, canvasWidth, canvasHeight, video.Width), ToYmm(end, canvasWidth, canvasHeight, video.Width));
    }

    /// <summary>カット内の進み具合（0〜1）でのカメラ。動きは MoveEnd の位置で止まる。</summary>
    public static YmmTransform Evaluate(CameraMove camera, int canvasWidth, int canvasHeight, ProjectVideoSettings video, double cutProgress)
    {
        var (a, b) = Endpoints(camera, canvasWidth, canvasHeight, video);
        if (!camera.IsMoving) return a;
        var moveEnd = Math.Clamp(camera.MoveEnd, 0.01, 1.0);
        var p = Math.Clamp(cutProgress / moveEnd, 0, 1);
        return YmmTransform.Lerp(a, b, Ease(camera.Easing, p));
    }

    /// <summary>YMM4 の Sine 系イージングと同じ曲線。</summary>
    public static double Ease(CameraEasing easing, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return easing switch
        {
            CameraEasing.EaseOut => Math.Sin(t * Math.PI / 2),
            CameraEasing.EaseIn => 1 - Math.Cos(t * Math.PI / 2),
            CameraEasing.EaseInOut => -(Math.Cos(Math.PI * t) - 1) / 2,
            _ => t,
        };
    }

    /// <summary>YMM4 の AnimationType の名前。</summary>
    public static string YmmAnimationType(CameraEasing easing) => easing switch
    {
        CameraEasing.EaseOut => "Sine_Out",
        CameraEasing.EaseIn => "Sine_In",
        CameraEasing.EaseInOut => "Sine_InOut",
        _ => "直線移動",
    };

    private static double Round(double v) => Math.Round(v, 3);
}
