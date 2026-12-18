using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VoiScripterBoard.App.Services;
using VoiScripterBoard.Core.Models;
using VoiScripterBoard.Core.Ymmp;
using VoiScripterBoard.Paint;

namespace VoiScripterBoard.App.Tests;

public class StoryboardExporterTests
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

    /// <summary>左半分が赤・右半分が青の 3840×1080 の絵を描いたカットと、絵のないカット。</summary>
    private static (StoryboardProject Project, string Dir) MakeProject()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vsb-export-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "pictures", "c1"));
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.Red, null, new Rect(0, 0, 1920, 1080));
            dc.DrawRectangle(Brushes.Blue, null, new Rect(1920, 0, 1920, 1080));
        }
        var rtb = new RenderTargetBitmap(3840, 1080, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        ImageIo.SavePng(rtb, Path.Combine(dir, "pictures", "c1", "flat.png"));

        var c1 = new Cut { Number = 1, ActionText = "横パン", DialogueText = "ずんだもん「いくのだ」" };
        c1.Picture.CanvasWidth = 3840;
        c1.Picture.FlatFile = "pictures/c1/flat.png";
        c1.Time.ManualDurationMs = 2000;
        var c2 = new Cut { Number = 2, ActionText = "まだ描いていない" };
        var scene = new Scene { Name = "アバン" };
        scene.Cuts.Add(c1);
        scene.Cuts.Add(c2);
        var project = new StoryboardProject { Name = "テスト" };
        project.Scenes.Add(scene);
        return (project, dir);
    }

    private static Color PixelAt(BitmapSource bmp, int x, int y)
    {
        var src = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
        var px = new byte[4];
        src.CopyPixels(new Int32Rect(x, y, 1, 1), px, 4, 0);
        return Color.FromArgb(px[3], px[2], px[1], px[0]);
    }

    [Fact]
    public void Exports_cut_images_ymmp_and_sheets()
    {
        RunSta(() =>
        {
            var (project, dir) = MakeProject();
            try
            {
                var exporter = new StoryboardExporter(project, rel => Path.GetFullPath(Path.Combine(dir, rel)));
                var scenes = project.Scenes.ToList();

                // カット画像: 動画サイズで、横長の絵は中央（赤と青の境目）を切り出す。絵のないカットは白
                var files = exporter.ExportCutImages(scenes, Path.Combine(dir, "out"), "テスト");
                Assert.Equal(["テスト_S01_C001.png", "テスト_S01_C002.png"], files.Select(Path.GetFileName));
                var img = ImageIo.LoadForDisplay(files[0])!;
                Assert.Equal((1920, 1080), (img.PixelWidth, img.PixelHeight));
                Assert.Equal(Colors.Red, PixelAt(img, 100, 540));
                Assert.Equal(Colors.Blue, PixelAt(img, 1820, 540));
                Assert.Equal(Colors.White, PixelAt(ImageIo.LoadForDisplay(files[1])!, 960, 540));

                // YMM4: 絵をコピーして参照する
                var ymmp = Path.Combine(dir, "out", "テスト.ymmp");
                var result = exporter.ExportYmmp(scenes, ymmp, new YmmpExportOptions());
                Assert.True(File.Exists(Path.Combine(result.ImageFolder, "C001.png")));
                Assert.True(File.Exists(Path.Combine(result.ImageFolder, "C002.png")));
                var doc = JsonNode.Parse(File.ReadAllText(ymmp))!;
                var items = doc["Timelines"]![0]!["Items"]!.AsArray();
                var paths = items.Where(i => i!["$type"]!.GetValue<string>().Contains(".ImageItem,")).Select(i => i!["FilePath"]!.GetValue<string>()).ToList();
                Assert.Equal([Path.Combine(result.ImageFolder, "C001.png"), Path.Combine(result.ImageFolder, "C002.png")], paths);
                Assert.Equal(120L, doc["Timelines"]![0]!["Length"]!.GetValue<long>()); // 2秒 + 2秒（既定）

                // VoiScripter 用の絵コンテ: 書き出して、別の絵コンテに読み込むと、カットと絵が戻る
                var package = Path.Combine(dir, "out", "テスト.vsbx");
                Assert.Equal(2, exporter.ExportPackage(scenes, package, "test"));
                var other = new VoiScripterBoard.App.ViewModels.MainViewModel(new VoiScripterBoard.App.Services.AppSettings());
                try
                {
                    Assert.Equal(0, other.ImportPackage(package));
                    var imported = Assert.Single(other.Project.Scenes);
                    Assert.Equal(2, imported.Cuts.Count);
                    Assert.False(imported.Cuts[0].Picture.IsEmpty);
                    Assert.True(imported.Cuts[1].Picture.IsEmpty); // 絵のないカットは絵なしのまま
                    other.Undo();
                    Assert.Empty(other.Project.Scenes);
                }
                finally
                {
                    other.Close();
                }

                // 絵コンテシート: 2カット → 1ページ
                Assert.Equal(1, exporter.ExportSheetPdf(scenes, Path.Combine(dir, "out", "sheet.pdf")));
                Assert.StartsWith("%PDF", File.ReadAllText(Path.Combine(dir, "out", "sheet.pdf"))[..4]);
                var pages = exporter.ExportSheetPngs(scenes, Path.Combine(dir, "out"), "テスト");
                var page = ImageIo.LoadForDisplay(Assert.Single(pages))!;
                Assert.Equal((StoryboardExporter.SheetWidth, StoryboardExporter.SheetHeight), (page.PixelWidth, page.PixelHeight));
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        });
    }

    /// <summary>
    /// VoiScripter が書き出すパッケージ（無圧縮の zip、video なし、durationMs は 0、カットの絵は JPEG もある）を読める。
    /// </summary>
    [Fact]
    public void Imports_package_written_by_VoiScripter()
    {
        RunSta(() =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "vsb-vsx-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var vm = new VoiScripterBoard.App.ViewModels.MainViewModel(new AppSettings());
            try
            {
                var bitmap = new WriteableBitmap(64, 36, 96, 96, PixelFormats.Bgra32, null);
                var jpeg = new JpegBitmapEncoder();
                jpeg.Frames.Add(BitmapFrame.Create(bitmap));
                using var jpegBytes = new MemoryStream();
                jpeg.Save(jpegBytes);

                const string manifest = """
                    {
                      "format": "voiscripter-storyboard",
                      "formatVersion": 1,
                      "generator": { "app": "VoiScripter", "version": "0.4.1" },
                      "title": "作品",
                      "speakerColors": { "めたん": "#E07AB0" },
                      "scenes": [{
                        "name": "アバン", "voiScripterSceneId": "s1", "script": "S01_script.csv",
                        "lines": [
                          { "kind": "direction", "speaker": "", "text": "朝の教室", "blockId": "b1" },
                          { "kind": "dialogue", "speaker": "めたん", "text": "おはよう", "blockId": "b2" },
                          { "kind": "dialogue", "speaker": "めたん", "text": "いい天気", "blockId": "b3" }
                        ],
                        "cuts": [
                          { "number": 1, "firstLine": 0, "lines": [0, 1], "image": "images/S01_C001.jpg", "durationMs": 0,
                            "action": "朝の教室", "dialogue": "めたん「おはよう」" },
                          { "number": 2, "firstLine": 2, "lines": [2], "image": null, "durationMs": 0,
                            "action": "", "dialogue": "めたん「いい天気」" }
                        ]
                      }]
                    }
                    """;
                var path = Path.Combine(dir, "作品.vsbx");
                using (var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create))
                {
                    void Add(string name, byte[] data)
                    {
                        using var s = zip.CreateEntry(name, System.IO.Compression.CompressionLevel.NoCompression).Open();
                        s.Write(data);
                    }
                    Add("manifest.json", System.Text.Encoding.UTF8.GetBytes(manifest));
                    Add("S01_script.csv", System.Text.Encoding.UTF8.GetBytes("﻿ト書き,朝の教室\r\nめたん,おはよう\r\nめたん,いい天気\r\n"));
                    Add("images/S01_C001.jpg", jpegBytes.ToArray());
                }

                Assert.Equal(0, vm.ImportPackage(path));

                var scene = Assert.Single(vm.Project.Scenes);
                Assert.Equal(2, scene.Cuts.Count);
                Assert.False(scene.Cuts[0].Picture.IsEmpty);
                Assert.True(scene.Cuts[1].Picture.IsEmpty);
                var script = Assert.Single(vm.Project.Scripts);
                Assert.Equal(["b1", "b2", "b3"], script.Lines.Select(l => l.BlockId));
                Assert.Equal("s1", script.SourceSceneId);
                Assert.Equal("#E07AB0", vm.Project.SpeakerColors["めたん"]);
                Assert.Equal("作品", vm.Project.Name);
            }
            finally
            {
                vm.Close();
                Directory.Delete(dir, recursive: true);
            }
        });
    }
}
