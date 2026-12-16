namespace VoiScripterBoard.Paint;

/// <summary>
/// ペンの筆圧で太さを変える（入り・抜き）。
/// 設定した太さを「いちばん強く押したときの太さ」とし、弱く押すほど細くする。
/// libmypaint のプリセットは筆圧を主に濃さに使うものが多く、太さの強弱がつきにくいので、こちらで足す。
/// </summary>
public static class PressureCurve
{
    /// <summary>細くしすぎて線が消えないための下限（設定した太さに対する割合）。</summary>
    public const double MinScale = 0.05;

    /// <summary>
    /// 太さに掛ける倍率。strength は 0（筆圧で太さを変えない）〜 1（筆圧 0 でほぼ消える）。
    /// 低い筆圧のところを少し持ち上げ（γ=0.8）、軽いタッチでも線が途切れにくくする。
    /// </summary>
    public static double Scale(double pressure, double strength)
    {
        strength = Math.Clamp(strength, 0, 1);
        var p = Math.Pow(Math.Clamp(pressure, 0, 1), 0.8);
        return Math.Max(MinScale, 1 - strength + strength * p);
    }
}
