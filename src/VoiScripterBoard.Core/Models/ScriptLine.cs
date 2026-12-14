namespace VoiScripterBoard.Core.Models;

public enum ScriptLineKind
{
    /// <summary>話者のセリフ。</summary>
    Dialogue,
    /// <summary>ト書き（話者が予約名、または話者列がない行）。</summary>
    Direction,
}

/// <summary>台本の1行。読み込んだあとは変更しない。</summary>
public sealed class ScriptLine
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public ScriptLineKind Kind { get; init; }
    /// <summary>話者名。ト書きでは空。</summary>
    public string Speaker { get; init; } = "";
    public string Text { get; init; } = "";
    /// <summary>VoiScripter の3列目（ユーザープリセット名）。使わないが保持する。</summary>
    public string? Preset { get; init; }

    public bool IsDirection => Kind == ScriptLineKind.Direction;
}
