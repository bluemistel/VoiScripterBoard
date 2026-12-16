using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VoiScripterBoard.App.Services;
using VoiScripterBoard.App.ViewModels;

namespace VoiScripterBoard.App.Tests;

/// <summary>描画画面の「最近の画像」（絵コンテを閉じるまでの一時置き場）。</summary>
public class RecentImagesTests
{
    private static void RunSta(Action action)
    {
        Exception? error = null;
        var t = new Thread(() => { try { action(); } catch (Exception ex) { error = ex; } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error is not null) throw new Exception(error.ToString(), error);
    }

    private static BitmapSource Solid(byte value, int w = 40, int h = 20)
    {
        var px = Enumerable.Repeat(value, w * h * 4).ToArray();
        var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        b.Freeze();
        return b;
    }

    [Fact]
    public void Adds_newest_first_moves_duplicates_and_limits_count() => RunSta(() =>
    {
        var work = Path.Combine(Path.GetTempPath(), "vsb-recent-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new RecentImageStore(work);
            var a = store.Add(Solid(10), "a")!;
            var b = store.Add(Solid(200), "b")!;
            Assert.Equal(["b", "a"], store.Items.Select(i => i.Name));
            Assert.True(File.Exists(a.Path));
            Assert.StartsWith(Path.Combine(work, RecentImageStore.FolderName), a.Path);
            Assert.Equal((40, 20), (a.Width, a.Height));
            Assert.NotNull(a.Thumbnail);

            // 同じ画像をもう一度読み込んだら、増やさずに先頭へ
            Assert.Same(a, store.Add(Solid(10), "a2"));
            Assert.Equal(["a", "b"], store.Items.Select(i => i.Name));

            // 読み直すと同じ大きさ
            var loaded = RecentImageStore.Load(b)!;
            Assert.Equal((40, 20), (loaded.PixelWidth, loaded.PixelHeight));

            store.Remove(b);
            Assert.False(File.Exists(b.Path));
            Assert.Single(store.Items);

            for (var i = 0; i < RecentImageStore.MaxCount + 5; i++) store.Add(Solid((byte)i, 8, 8), $"n{i}");
            Assert.Equal(RecentImageStore.MaxCount, store.Items.Count);
            Assert.Equal(RecentImageStore.MaxCount, Directory.GetFiles(Path.Combine(work, RecentImageStore.FolderName)).Length);
        }
        finally
        {
            if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
        }
    });

    [Fact]
    public void Recent_images_go_away_with_the_project() => RunSta(() =>
    {
        var vm = new MainViewModel(new AppSettings());
        try
        {
            var item = vm.RecentImages.Add(Solid(50), "画像")!;
            Assert.True(File.Exists(item.Path));

            // 保存するファイルには入らない
            var file = Path.Combine(Path.GetTempPath(), $"vsb-recent-{Guid.NewGuid():N}.vsboard");
            vm.Save(file);
            using (var zip = System.IO.Compression.ZipFile.OpenRead(file))
                Assert.DoesNotContain(zip.Entries, e => e.FullName.Contains(RecentImageStore.FolderName));
            File.Delete(file);

            // 新規にすると（前の絵コンテを閉じると）消える
            var old = vm.RecentImages;
            vm.NewProject();
            Assert.NotSame(old, vm.RecentImages);
            Assert.Empty(vm.RecentImages.Items);
            Assert.False(File.Exists(item.Path));
        }
        finally
        {
            vm.Close();
        }
    });
}
