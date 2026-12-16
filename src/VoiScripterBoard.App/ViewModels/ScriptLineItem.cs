using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using VoiScripterBoard.App.Services;
using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.App.ViewModels;

/// <summary>台本ビューの1行（VoiScripter の台本ブロックと同じ見た目で表示する）。</summary>
public sealed partial class ScriptLineItem : ObservableObject
{
    public ScriptLine Line { get; }
    public int Index { get; }

    public bool IsDirection => Line.IsDirection;
    public string Speaker => Line.Speaker.Length > 0 ? Line.Speaker : "（話者なし）";
    public string Text => Line.Text;

    /// <summary>話者の色（ト書きは透明）。枠線に使う。</summary>
    public Brush AccentBrush { get; }
    /// <summary>話者名バッジの塗り。</summary>
    public Brush BadgeBrush { get; }
    public Brush BadgeTextBrush { get; }
    /// <summary>ブロックの薄い背景。</summary>
    public Brush BubbleBrush { get; }

    /// <summary>このセリフ・ト書きを使っているカット番号（例: "C3, C4"）。未使用なら空。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUsed))]
    private string _usedLabel = "";

    public bool IsUsed => UsedLabel.Length > 0;

    /// <summary>本文を直している途中か（ダブルクリック・F2）。</summary>
    [ObservableProperty]
    private bool _isEditing;

    /// <summary>直している途中の本文。確定するまで台本には入れない。</summary>
    [ObservableProperty]
    private string _editText = "";

    public ScriptLineItem(ScriptLine line, int index, IReadOnlyDictionary<string, string> speakerColors, bool dark)
    {
        Line = line;
        Index = index;
        if (line.IsDirection)
        {
            AccentBrush = Brushes.Transparent;
            BadgeBrush = Brushes.Transparent;
            BadgeTextBrush = Brushes.Transparent;
            BubbleBrush = Brushes.Transparent;
        }
        else
        {
            var c = SpeakerPalette.ColorFor(line.Speaker, speakerColors);
            AccentBrush = SpeakerPalette.Brush(c);
            BadgeBrush = AccentBrush;
            BadgeTextBrush = SpeakerPalette.Brush(SpeakerPalette.BadgeText(c));
            BubbleBrush = SpeakerPalette.Brush(SpeakerPalette.BubbleFill(c, dark));
        }
    }
}
