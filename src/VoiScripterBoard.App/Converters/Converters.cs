using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Data;
using VoiScripterBoard.Core.Models;
using VoiScripterBoard.Paint;

namespace VoiScripterBoard.App.Converters;

/// <summary>[FlatFile(相対), Revision, WorkingFolder] → サムネイル画像。描き直すと Revision が変わって読み直す。</summary>
public sealed class PictureThumbConverter : IMultiValueConverter
{
    public object? Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Length < 3 || values[0] is not string rel || values[2] is not string folder) return null;
        var path = Path.GetFullPath(Path.Combine(folder, rel));
        return ImageIo.LoadForDisplay(path, decodeWidth: 640);
    }

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>ミリ秒 → "m:ss.f"。</summary>
public sealed class DurationConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is long ms ? CutTiming.Format(ms) : value is int i ? CutTiming.Format(i) : "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>幅 → 16:9 の高さ。PICTURE 列の幅に合わせてサムネイルの枠を決める。</summary>
public sealed class AspectHeightConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double w && w > 0 ? w * 9.0 / 16.0 : 90.0;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>[幅, 高さ] → 16:9 以外のときだけ「3840×1080」のような表示。parameter="visibility" なら表示するかどうか。</summary>
public sealed class CanvasSizeLabelConverter : IMultiValueConverter
{
    public object Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        var visibility = parameter as string == "visibility";
        if (values.Length < 2 || values[0] is not int w || values[1] is not int h)
            return visibility ? Visibility.Collapsed : "";
        var is169 = w * 9 == h * 16;
        if (visibility) return is169 ? Visibility.Collapsed : Visibility.Visible;
        return is169 ? "" : $"{w}×{h}";
    }

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var b = value is bool v && v;
        if (Invert) b = !b;
        return b ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>文字列が空なら Collapsed。</summary>
public sealed class EmptyToCollapsedConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string s && s.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>0 なら Collapsed（件数で表示を切り替える）。parameter="invert" で逆。</summary>
public sealed class CountToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var any = value is int n && n > 0;
        if (parameter as string == "invert") any = !any;
        return any ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>CUT 欄に出すカメラワーク・場面転換の略語（PAN / T.U. / F.I. / O.L. …）。values: [Cut, Camera, Transition]</summary>
public sealed class DirectionNotesConverter : System.Windows.Data.IMultiValueConverter
{
    private static readonly VoiScripterBoard.Core.Models.ProjectVideoSettings Video = new();

    public object Convert(object[] values, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
        values.Length > 0 && values[0] is VoiScripterBoard.Core.Models.Cut cut
            ? string.Join("\n", VoiScripterBoard.Core.Export.DirectionNotes.Describe(cut, Video))
            : "";

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>
/// サムネイルに重ねるカメラ枠。キャンバスと同じ大きさの透明な絵に枠を描くので、
/// サムネイルと同じ Stretch="Uniform" で重ねればぴったり合う。values: [Camera, CanvasWidth, CanvasHeight]
/// </summary>
public sealed class CameraOverlayConverter : System.Windows.Data.IMultiValueConverter
{
    private static readonly System.Windows.Media.Brush StartBrush = Freeze(new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xD3, 0x39, 0x49)));
    private static readonly System.Windows.Media.Brush EndBrush = Freeze(new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x03, 0x7E, 0xC9)));

    public object? Convert(object[] values, Type targetType, object parameter, System.Globalization.CultureInfo culture)
    {
        if (values.Length < 3 || values[0] is not VoiScripterBoard.Core.Models.CameraMove camera || !camera.IsSet
            || values[1] is not int w || values[2] is not int h || w <= 0 || h <= 0)
            return null;
        const double aspect = 16.0 / 9.0;
        var thickness = Math.Max(w, h) / 160.0;
        var group = new System.Windows.Media.DrawingGroup();
        using (var dc = group.Open())
        {
            dc.DrawRectangle(System.Windows.Media.Brushes.Transparent, null, new System.Windows.Rect(0, 0, w, h));
            void Frame(VoiScripterBoard.Core.Export.CameraFrame f, System.Windows.Media.Brush brush)
            {
                var fh = f.HeightFor(aspect);
                var pen = new System.Windows.Media.Pen(brush, thickness) { DashStyle = new System.Windows.Media.DashStyle([3, 2], 0) };
                dc.DrawRectangle(null, pen, new System.Windows.Rect(f.Cx - f.Width / 2, f.Cy - fh / 2, f.Width, fh));
            }
            Frame(camera.Start!.Value, StartBrush);
            if (camera.IsMoving) Frame(camera.End!.Value, EndBrush);
        }
        group.Freeze();
        var image = new System.Windows.Media.DrawingImage(group);
        image.Freeze();
        return image;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();

    private static T Freeze<T>(T f) where T : System.Windows.Freezable
    {
        f.Freeze();
        return f;
    }
}
