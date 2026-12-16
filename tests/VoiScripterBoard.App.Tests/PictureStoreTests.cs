using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VoiScripterBoard.App.Services;
using VoiScripterBoard.Core.Export;
using VoiScripterBoard.Core.Models;
using VoiScripterBoard.Paint;

namespace VoiScripterBoard.App.Tests;

/// <summary>画像を PICTURE に取り込む（ドロップ・貼り付けの中身）。</summary>
public class PictureStoreTests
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

    private static string TempFolder()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vsb-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void Importing_into_an_empty_cut_makes_a_new_picture() => RunSta(() =>
    {
        var dir = TempFolder();
        try
        {
            var cut = new Cut();
            PictureStore.Import(dir, cut, Solid(3000, 1000, Colors.Blue), "背景", ImageImportMode.Replace);

            var pic = cut.Picture;
            Assert.Equal((3240, 1080), (pic.CanvasWidth, pic.CanvasHeight));
            Assert.Equal(["背景", "線画"], pic.Layers.Select(l => l.Name));
            Assert.StartsWith($"pictures/{cut.Id}/", pic.FlatFile);
            Assert.EndsWith("/flat.png", pic.FlatFile);
            Assert.Equal(1, pic.Revision);
            Assert.All(pic.Layers, l => Assert.True(File.Exists(Path.Combine(dir, l.File))));
            Assert.Equal(Colors.Blue, FlatPixel(dir, cut, 1620, 540));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    });

    [Fact]
    public void Adding_as_layer_keeps_the_canvas_and_camera() => RunSta(() =>
    {
        var dir = TempFolder();
        try
        {
            var cut = new Cut();
            PictureStore.Import(dir, cut, Solid(1920, 1080, Colors.White), "下絵", ImageImportMode.Replace);
            var camera = new CameraMove(new CameraFrame(960, 540, 1920), new CameraFrame(960, 540, 1440));
            cut.Camera = camera;

            // 半透明の赤い正方形を重ねる → 中央に収まり、左右は下の白が見える
            PictureStore.Import(dir, cut, Solid(500, 500, Color.FromArgb(128, 255, 0, 0)), "重ね", ImageImportMode.AddLayer);

            var pic = cut.Picture;
            Assert.Equal((1920, 1080), (pic.CanvasWidth, pic.CanvasHeight));
            Assert.Equal(["下絵", "線画", "重ね"], pic.Layers.Select(l => l.Name));
            Assert.Equal(camera, cut.Camera);
            Assert.Equal(2, pic.Revision);
            Assert.Equal(Colors.White, FlatPixel(dir, cut, 100, 540));
            var mid = FlatPixel(dir, cut, 960, 540);
            Assert.True(mid.R > 250 && mid.G is > 115 and < 140, $"白の上に半透明の赤: {mid}");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    });

    [Fact]
    public void Replacing_with_another_canvas_size_clears_the_camera() => RunSta(() =>
    {
        var dir = TempFolder();
        try
        {
            var cut = new Cut();
            PictureStore.Import(dir, cut, Solid(1920, 1080, Colors.White), "a", ImageImportMode.Replace);
            cut.Camera = new CameraMove(new CameraFrame(960, 540, 1920), new CameraFrame(960, 540, 1440));
            cut.Picture.Layers.Add(new PictureLayer { Name = "余分", File = $"pictures/{cut.Id}/layer_3.png" });

            PictureStore.Import(dir, cut, Solid(3840, 1080, Colors.Green), "b", ImageImportMode.Replace);

            Assert.Equal(CameraMove.None, cut.Camera);
            Assert.Equal(["b", "線画"], cut.Picture.Layers.Select(l => l.Name));
            Assert.Equal(3840, cut.Picture.CanvasWidth);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    });

    [Theory]
    [InlineData(@"C:\絵\C001_教室.png", "C001_教室")]
    [InlineData(null, "画像")]
    [InlineData("とてもとてもとてもとてもとても長い名前のファイルです.png", "とてもとてもとてもとてもとても長い名前のファイル…")]
    public void Layer_name_comes_from_the_file_name(string? path, string expected)
    {
        Assert.Equal(expected, PictureStore.LayerNameFor(path));
    }
}
