using System.Collections.ObjectModel;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VoiScripterBoard.App.Services;

/// <summary>一時的に覚えている画像1枚。</summary>
public sealed class RecentImage
{
    public required string Path { get; init; }
    public required string Name { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required ImageSource Thumbnail { get; init; }
    public required string Hash { get; init; }

    public string SizeText => $"{Width}×{Height}";

    public string ToolTipText => $"{Name}（{SizeText}）";
}

/// <summary>
/// 描画画面などに読み込んだ画像を、すぐ使い回せるよう一時的に覚えておく。
/// 絵コンテの作業フォルダの中に PNG で置くので、絵コンテを閉じる（別の絵コンテを開く・新規・アプリの終了）と消える。
/// 保存するファイル（.vsboard）には入らない。新しいものが先頭。同じ画像をもう一度読み込んだら先頭へ動かす。
/// </summary>
public sealed class RecentImageStore
{
    public const string FolderName = "recent-images";
    public const int MaxCount = 30;
    public const int ThumbnailWidth = 200;

    private readonly string _folder;

    public RecentImageStore(string workFolder) => _folder = System.IO.Path.Combine(workFolder, FolderName);

    public ObservableCollection<RecentImage> Items { get; } = [];

    /// <summary>画像を覚える（PNG に保存してサムネイルを作る）。覚えたもの（同じ画像が前からあればそれ）を返す。</summary>
    public RecentImage? Add(BitmapSource image, string name)
    {
        byte[] png;
        try
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            png = ms.ToArray();
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException)
        {
            return null;
        }

        var hash = Convert.ToHexString(SHA256.HashData(png));
        if (Items.FirstOrDefault(i => i.Hash == hash) is { } same)
        {
            Items.Move(Items.IndexOf(same), 0);
            return same;
        }

        try
        {
            Directory.CreateDirectory(_folder);
            var path = System.IO.Path.Combine(_folder, hash[..16] + ".png");
            File.WriteAllBytes(path, png);
            var item = new RecentImage
            {
                Path = path,
                Name = string.IsNullOrWhiteSpace(name) ? "画像" : name.Trim(),
                Width = image.PixelWidth,
                Height = image.PixelHeight,
                Thumbnail = MakeThumbnail(png),
                Hash = hash,
            };
            Items.Insert(0, item);
            while (Items.Count > MaxCount) Remove(Items[^1]);
            return item;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>覚えている画像を読む（読めなければ null）。</summary>
    public static BitmapSource? Load(RecentImage item)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.UriSource = new Uri(item.Path);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    public void Remove(RecentImage item)
    {
        Items.Remove(item);
        try
        {
            if (File.Exists(item.Path)) File.Delete(item.Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public void Clear()
    {
        foreach (var item in Items.ToList()) Remove(item);
    }

    private static ImageSource MakeThumbnail(byte[] png)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.DecodePixelWidth = ThumbnailWidth;
        bmp.StreamSource = new MemoryStream(png);
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }
}
