using System.Windows.Media;

namespace VoiScripterBoard.App.Services;

/// <summary>
/// 話者のパーソナルカラー。VoiScripter と同じく「枠線」「話者名バッジ」「薄い背景」の3か所だけに使う。
/// 色が設定されていない話者には、名前から決まる色を割り当てる。
/// </summary>
public static class SpeakerPalette
{
    private static readonly string[] Fallback =
    [
        "#7DD3FC", "#F9A8D4", "#A3E635", "#FCD34D", "#C4B5FD", "#FDBA74", "#5EEAD4", "#FCA5A5", "#93C5FD", "#D9F99D",
    ];

    public static Color ColorFor(string speaker, IReadOnlyDictionary<string, string> assigned)
    {
        if (assigned.TryGetValue(speaker, out var hex) && TryParse(hex, out var c)) return c;
        var hash = 0;
        foreach (var ch in speaker) hash = unchecked(hash * 31 + ch);
        TryParse(Fallback[(int)((uint)hash % Fallback.Length)], out var fb);
        return fb;
    }

    /// <summary>台本ブロックの薄い背景（VoiScripter の bubbleFill: ライト 0x14 / ダーク 0x24 の不透明度）。</summary>
    public static Color BubbleFill(Color c, bool dark) => Color.FromArgb(dark ? (byte)0x24 : (byte)0x14, c.R, c.G, c.B);

    /// <summary>バッジの文字色。明るい色には同系の暗い色、暗い色には白に近い色。</summary>
    public static Color BadgeText(Color c)
    {
        var lum = (0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B));
        return lum > 0.35
            ? Color.FromRgb((byte)(c.R * 0.28), (byte)(c.G * 0.28), (byte)(c.B * 0.28))
            : Color.FromRgb(250, 250, 250);
    }

    private static double Lin(byte v)
    {
        var s = v / 255.0;
        return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }

    public static bool TryParse(string? hex, out Color color)
    {
        color = Colors.Gray;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        try
        {
            color = (Color)ColorConverter.ConvertFromString(hex);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public static SolidColorBrush Brush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
