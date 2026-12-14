using System.Text.Json.Serialization;
using VoiScripterBoard.Core.Export;

namespace VoiScripterBoard.Core.Models;

/// <summary>カメラの動き方。YMM4 のアニメーションの種類に対応する。</summary>
public enum CameraEasing
{
    /// <summary>等速（YMM4: 直線移動）</summary>
    Linear,

    /// <summary>だんだん遅く（YMM4: Sine_Out）</summary>
    EaseOut,

    /// <summary>だんだん速く（YMM4: Sine_In）</summary>
    EaseIn,

    /// <summary>ゆっくり始まりゆっくり止まる（YMM4: Sine_InOut）</summary>
    EaseInOut,
}

/// <summary>
/// カメラワーク（パン・ドリー・ズーム）。キャンバス上の開始枠と終了枠で表す。
/// Start が null なら既定の枠（キャンバス中央の最大の 16:9）で動かない。
/// End が null なら Start のまま動かない。
/// </summary>
public sealed record CameraMove(CameraFrame? Start = null, CameraFrame? End = null, double MoveEnd = 1.0, CameraEasing Easing = CameraEasing.EaseOut)
{
    public static readonly CameraMove None = new();

    [JsonIgnore]
    public bool IsMoving => Start is { } s && End is { } e && s != e;

    [JsonIgnore]
    public bool IsSet => Start is not null;
}

/// <summary>カットの入り方。</summary>
public enum TransitionIn
{
    None,

    /// <summary>黒からフェードイン。</summary>
    Fade,

    /// <summary>前のカットからクロスフェード。</summary>
    CrossFade,
}

/// <summary>場面転換（カットの入りと終わり）。</summary>
public sealed record CutTransition(TransitionIn In = TransitionIn.None, double InSeconds = 0.5, bool FadeOut = false, double OutSeconds = 0.5)
{
    public static readonly CutTransition None = new();

    [JsonIgnore]
    public bool IsSet => In != TransitionIn.None || FadeOut;
}
