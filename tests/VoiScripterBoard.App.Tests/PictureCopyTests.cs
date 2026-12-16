using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VoiScripterBoard.App.Services;
using VoiScripterBoard.App.ViewModels;
using VoiScripterBoard.Core.Export;
using VoiScripterBoard.Core.Models;
using VoiScripterBoard.Paint;

namespace VoiScripterBoard.App.Tests;

/// <summary>カットの絵のコピー・貼り付けと、メイン画面の元に戻す。</summary>
public class PictureCopyTests
{
    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw new Exception(error.Message, error);
    }

    private static BitmapSource Solid(int w, int h, Color color)
    {
        var px = new byte[w * h * 4];
        for (var i = 0; i < px.Length; i += 4)
        {
            px[i] = color.B;
            px[i + 1] = color.G;
            px[i + 2] = color.R;
            px[i + 3] = color.A;
        }
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        bmp.Freeze();
        return bmp;
    }

    private static Color FlatPixel(string folder, Cut cut, int x, int y)
    {
        var bmp = ImageIo.LoadForDisplay(Path.Combine(folder, cut.Picture.FlatFile!))!;
        var px = new byte[4];
        new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(x, y, 1, 1), px, 4, 0);
        return Color.FromArgb(px[3], px[2], px[1], px[0]);
    }

    private static void WithFolder(Action<string> body)
    {
        var dir = Path.Combine(Path.GetTempPath(), "vsb-copy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try { body(dir); }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Saving_again_writes_a_new_version_and_keeps_the_old_files() => RunSta(() => WithFolder(dir =>
    {
        var cut = new Cut();
        PictureStore.Import(dir, cut, Solid(1920, 1080, Colors.Red), "a", ImageImportMode.Replace);
        var first = cut.Picture.FlatFile!;
        PictureStore.Import(dir, cut, Solid(1920, 1080, Colors.Blue), "b", ImageImportMode.Replace);
        Assert.NotEqual(first, cut.Picture.FlatFile);
        Assert.True(File.Exists(Path.Combine(dir, first))); // 元に戻したときのために残る
        Assert.Equal(Colors.Blue, FlatPixel(dir, cut, 10, 10));
    }));

    [Fact]
    public void Copy_then_paste_duplicates_all_layers() => RunSta(() => WithFolder(dir =>
    {
        var source = new Cut { Number = 1 };
        PictureStore.Import(dir, source, Solid(3840, 1080, Colors.Green), "背景", ImageImportMode.Replace);
        source.Camera = new CameraMove(new CameraFrame(960, 540, 1920), new CameraFrame(2880, 540, 1920));
        var copied = PictureStore.Copy(dir, source)!;

        // コピーしたあとで元のカットを描き直しても、コピーした時点の絵が貼られる
        PictureStore.Import(dir, source, Solid(1920, 1080, Colors.Red), "別の絵", ImageImportMode.Replace);

        var target = new Cut { Number = 3 };
        PictureStore.Paste(dir, target, copied, new PicturePasteOptions(PicturePasteMode.Replace, CopyDirection: true));
        Assert.Equal((3840, 1080), (target.Picture.CanvasWidth, target.Picture.CanvasHeight));
        Assert.Equal(["背景", "線画"], target.Picture.Layers.Select(l => l.Name));
        Assert.Equal(Colors.Green, FlatPixel(dir, target, 100, 100));
        Assert.Equal(copied.Camera, target.Camera);
        Assert.StartsWith($"pictures/{target.Id}/", target.Picture.FlatFile);
    }));

    [Fact]
    public void Paste_as_underlay_puts_a_faded_layer_at_the_bottom() => RunSta(() => WithFolder(dir =>
    {
        var source = new Cut { Number = 1 };
        PictureStore.Import(dir, source, Solid(1920, 1080, Colors.Black), "元", ImageImportMode.Replace);
        var copied = PictureStore.Copy(dir, source)!;

        // 空のカット: 下絵 + 空の線画
        var empty = new Cut { Number = 2 };
        PictureStore.Paste(dir, empty, copied, new PicturePasteOptions(PicturePasteMode.Underlay, 0.35));
        Assert.Equal(["下絵（カット1）", "線画"], empty.Picture.Layers.Select(l => l.Name));
        Assert.Equal(0.35, empty.Picture.Layers[0].Opacity, 3);
        var gray = FlatPixel(dir, empty, 500, 500);
        Assert.InRange(gray.R, 150, 180); // 白い紙の上に 35% の黒

        // 絵のあるカット: 一番下に敷く・一番上に重ねる
        var drawn = new Cut { Number = 3 };
        PictureStore.Import(dir, drawn, Solid(1920, 1080, Color.FromArgb(0, 0, 0, 0)), "線画", ImageImportMode.Replace);
        PictureStore.Paste(dir, drawn, copied, new PicturePasteOptions(PicturePasteMode.Underlay, 0.35));
        Assert.Equal("下絵（カット1）", drawn.Picture.Layers[0].Name);
        PictureStore.Paste(dir, drawn, copied, new PicturePasteOptions(PicturePasteMode.Overlay, 1.0));
        Assert.Equal("カット1", drawn.Picture.Layers[^1].Name);
        Assert.Equal(Colors.Black, FlatPixel(dir, drawn, 500, 500));
    }));

    [Fact]
    public void Main_window_undo_and_redo_restore_cuts_and_pictures() => RunSta(() =>
    {
        var vm = new MainViewModel(new AppSettings());
        try
        {
            var scene = new Scene { Name = "シーン1" };
            vm.Project.Scenes.Add(scene);
            vm.SelectedScene = scene;
            vm.InsertEmptyCutCommand.Execute(null);
            vm.InsertEmptyCutCommand.Execute(null);
            var cut = scene.Cuts[0];
            cut.ActionText = "教";
            cut.ActionText = "教室";        // 続けて打った文字は1回分になる
            PictureStore.Import(vm.WorkingFolder, cut, Solid(1920, 1080, Colors.Red), "絵", ImageImportMode.Replace);
            vm.PictureChanged();
            var redPicture = cut.Picture.FlatFile;
            vm.DeleteCut(scene.Cuts[1]);
            Assert.Single(vm.SelectedScene!.Cuts);

            vm.Undo(); // カットの削除を戻す
            Assert.Equal(2, vm.SelectedScene!.Cuts.Count);
            Assert.Equal("教室", vm.SelectedScene.Cuts[0].ActionText);
            Assert.Equal(redPicture, vm.SelectedScene.Cuts[0].Picture.FlatFile);

            vm.Redo();
            Assert.Single(vm.SelectedScene!.Cuts);
            vm.Undo();
            vm.Undo(); // 絵・文字・カットの追加…と順に戻る
            Assert.True(vm.CanUndo);
            Assert.True(vm.CanRedo);
        }
        finally
        {
            vm.Close();
        }
    });
}
