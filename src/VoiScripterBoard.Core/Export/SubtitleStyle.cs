using System.Globalization;

namespace VoiScripterBoard.Core.Export;

/// <summary>
/// 字幕の見た目（アプリ全体の設定）。大きさ・位置は 1080p のときのピクセルで持ち、画面の高さに合わせて拡大縮小する。
/// プレビュー・動画（MP4）・YMM4 の ymmp で共通に使う。縁取りの太さは YMM4 では指定できないので、プレビューと動画だけに効く。
/// </summary>
public sealed class SubtitleStyle
{
    public const string DefaultFont = "BIZ UDPゴシック";

    public string FontFamily { get; set; } = DefaultFont;

    /// <summary>文字の大きさ（1080p のときの px）。</summary>
    public double FontSize { get; set; } = 60;

    /// <summary>文字の色（#RRGGBB）。</summary>
    public string TextColor { get; set; } = "#000000";

    /// <summary>縁取りの色（#RRGGBB）。話者の色を使うときは、色のない話者・話者のない行に使う。</summary>
    public string OutlineColor { get; set; } = "#FFFFFF";

    /// <summary>縁取りを話者のイメージカラー（左の台本の色）にする。</summary>
    public bool OutlineFromSpeaker { get; set; } = true;

    /// <summary>縁取りの太さ（1080p のときの px）。</summary>
    public double OutlineWidth { get; set; } = 10;

    /// <summary>画面の下端から字幕の中心までの距離（1080p のときの px）。</summary>
    public double BottomOffset { get; set; } = 59.6;

    public SubtitleStyle Clone() => (SubtitleStyle)MemberwiseClone();

    /// <summary>その行の縁取りの色（#RRGGBB）。</summary>
    public string OutlineFor(string? speaker, IReadOnlyDictionary<string, string>? speakerColors)
    {
        if (OutlineFromSpeaker && speaker is not null && speakerColors is not null
            && speakerColors.TryGetValue(speaker, out var c) && TryParseColor(c, out _, out _, out _, out _))
            return c;
        return OutlineColor;
    }

    /// <summary>「#RGB」「#RRGGBB」「#AARRGGBB」を読む。</summary>
    public static bool TryParseColor(string? text, out byte a, out byte r, out byte g, out byte b)
    {
        a = 255; r = g = b = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var hex = text.Trim().TrimStart('#');
        if (hex.Length == 3) hex = string.Concat(hex.Select(ch => new string(ch, 2)));
        if (hex.Length is not (6 or 8) || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return false;
        if (hex.Length == 8) a = (byte)(v >> 24);
        r = (byte)(v >> 16);
        g = (byte)(v >> 8);
        b = (byte)v;
        return true;
    }

    /// <summary>YMM4 の色の書き方（#AARRGGBB）にする。読めない色は fallback。</summary>
    public static string ToArgb(string? color, string fallback)
    {
        if (!TryParseColor(color, out var a, out var r, out var g, out var b) && !TryParseColor(fallback, out a, out r, out g, out b))
            return "#FF000000";
        return $"#{a:X2}{r:X2}{g:X2}{b:X2}";
    }
}
