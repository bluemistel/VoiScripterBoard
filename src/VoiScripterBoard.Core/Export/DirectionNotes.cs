using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.Core.Export;

/// <summary>
/// カメラワークと場面転換を絵コンテの略語で書く。
/// PAN（パン）・T.U.（ズームイン）・T.B.（ズームアウト）・F.I. / F.O.（フェード）・O.L.（オーバーラップ＝クロスフェード）。
/// </summary>
public static class DirectionNotes
{
    public static List<string> Describe(Cut cut, ProjectVideoSettings video)
    {
        var notes = new List<string>();
        var t = cut.Transition;
        if (t.In == TransitionIn.Fade) notes.Add($"F.I. {t.InSeconds:0.#}秒");
        if (t.In == TransitionIn.CrossFade) notes.Add($"O.L. {t.InSeconds:0.#}秒");

        var camera = cut.Camera;
        if (camera.IsMoving)
        {
            var (a, b) = CameraFraming.Endpoints(camera, cut.Picture.CanvasWidth, cut.Picture.CanvasHeight, video);
            var parts = new List<string>();
            var startFrame = camera.Start!.Value;
            var endFrame = camera.End!.Value;
            var move = Math.Max(Math.Abs(endFrame.Cx - startFrame.Cx), Math.Abs(endFrame.Cy - startFrame.Cy));
            if (move > startFrame.Width * 0.02) parts.Add("PAN");
            if (b.Zoom > a.Zoom * 1.01) parts.Add("T.U.");
            else if (b.Zoom < a.Zoom * 0.99) parts.Add("T.B.");
            notes.Add(parts.Count > 0 ? string.Join("・", parts) : "カメラ");
        }

        if (t.FadeOut) notes.Add($"F.O. {t.OutSeconds:0.#}秒");
        return notes;
    }
}
