using System.IO;
using System.Windows.Media.Imaging;
using VoiScripterBoard.App.Services;
using VoiScripterBoard.Core.Exchange;
using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.App.ViewModels;

/// <summary>VoiScripter との交換パッケージ（.vsbx）の読み込み。書き出しは StoryboardExporter。</summary>
public sealed partial class MainViewModel
{
    /// <summary>
    /// パッケージのシーンごとに、台本とシーン（カットと絵）を足す。元に戻す1回で戻る。
    /// 読めなかった絵の数を返す。
    /// </summary>
    public int ImportPackage(string path)
    {
        var content = StoryboardPackage.Read(path);
        var failed = 0;
        Step(() =>
        {
            var parts = StoryboardPackage.ToProject(content.Manifest);
            foreach (var (name, color) in content.Manifest.SpeakerColors) Project.SpeakerColors.TryAdd(name, color);
            if (Project.Scripts.Count == 0 && Project.Scenes.Count == 0 && content.Manifest.Title.Trim().Length > 0)
                Project.Name = content.Manifest.Title.Trim();
            foreach (var (script, scene, images) in parts)
            {
                if (script.Lines.Count > 0) Project.Scripts.Add(script);
                Project.Scenes.Add(scene);
                foreach (var (cut, image) in images)
                {
                    if (DecodeImage(content.File(image)) is not { } bitmap)
                    {
                        failed++;
                        continue;
                    }
                    PictureStore.Import(WorkingFolder, cut, bitmap, "パッケージの絵", ImageImportMode.Replace);
                }
            }
            if (parts.FirstOrDefault() is { } first)
            {
                SelectedScene = first.Scene;
                if (first.Script.Lines.Count > 0) SelectedScript = first.Script;
            }
            OnPropertyChanged(nameof(WindowTitle));
            RebuildScriptItems();
            MarkChanged();
            var cuts = parts.Sum(p => p.Scene.Cuts.Count);
            StatusMessage = $"絵コンテのパッケージを読み込みました（シーン {parts.Count}・カット {cuts}）" + (failed > 0 ? $"。読めなかった絵が {failed} 枚あります" : "");
        });
        return failed;
    }

    /// <summary>カットの絵（PNG。VoiScripter が書き出したパッケージでは JPEG もある）。読めなければ null。</summary>
    private static BitmapSource? DecodeImage(byte[]? bytes)
    {
        if (bytes is null) return null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = new MemoryStream(bytes);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or IOException or InvalidOperationException)
        {
            return null;
        }
    }
}
