using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NAudio.Wave;
using VoiScripterBoard.App.Services;
using VoiScripterBoard.Core.Export;
using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.App.Tests;

public class VideoExportTests
{
    private static readonly ProjectVideoSettings Video = new() { Width = 320, Height = 180, Fps = 30 };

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
        if (error is not null) throw new Exception(error.ToString(), error);
    }

    private static BitmapSource Solid(Color color, int w, int h)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawRectangle(new SolidColorBrush(color), null, new Rect(0, 0, w, h));
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

    private static Cut MakeCut(int ms, int w = 320, int h = 180)
    {
        var c = new Cut();
        c.Picture.CanvasWidth = w;
        c.Picture.CanvasHeight = h;
        c.Time.ManualDurationMs = ms;
        return c;
    }

    private static Color Sample(FrameRenderer renderer, double ms, int x = 160, int y = 90)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) renderer.Draw(dc, ms);
        var rtb = new RenderTargetBitmap(Video.Width, Video.Height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        var px = new byte[4];
        rtb.CopyPixels(new Int32Rect(x, y, 1, 1), px, 4, 0);
        return Color.FromRgb(px[2], px[1], px[0]);
    }

    [Fact]
    public void Renders_fades_crossfade_and_camera()
    {
        RunSta(() =>
        {
            var red = MakeCut(1000);
            red.Transition = new CutTransition(TransitionIn.Fade, 0.5);
            var blue = MakeCut(1000);
            blue.Transition = new CutTransition(TransitionIn.CrossFade, 0.5, FadeOut: true, OutSeconds: 0.5);
            // 左半分が緑・右半分が黄の横長の絵を、左から右へパン
            var pan = MakeCut(1000, 640, 180);
            pan.Camera = new CameraMove(new CameraFrame(160, 90, 320), new CameraFrame(480, 90, 320), 1.0, CameraEasing.Linear);

            var images = new Dictionary<Cut, BitmapSource>
            {
                [red] = Solid(Colors.Red, 320, 180),
                [blue] = Solid(Colors.Blue, 320, 180),
            };
            var panVisual = new DrawingVisual();
            using (var dc = panVisual.RenderOpen())
            {
                dc.DrawRectangle(Brushes.Lime, null, new Rect(0, 0, 320, 180));
                dc.DrawRectangle(Brushes.Yellow, null, new Rect(320, 0, 320, 180));
            }
            var panBmp = new RenderTargetBitmap(640, 180, 96, 96, PixelFormats.Pbgra32);
            panBmp.Render(panVisual);
            panBmp.Freeze();
            images[pan] = panBmp;

            var plan = PlaybackPlan.Build([red, blue, pan]);
            var renderer = new FrameRenderer(plan, Video, c => images[c], subtitles: null);

            Assert.Equal(Colors.Black, Sample(renderer, 0));                       // フェードインの頭は黒
            Assert.InRange(Sample(renderer, 250).R, 110, 145);                      // 半分
            Assert.Equal(Colors.Red, Sample(renderer, 800));
            var mid = Sample(renderer, 1250);                                       // 赤から青へのクロスフェードの途中
            Assert.InRange(mid.R, 100, 155);
            Assert.InRange(mid.B, 100, 155);
            Assert.InRange(Sample(renderer, 1750).B, 110, 145);                     // フェードアウトの途中
            Assert.Equal(Colors.Lime, Sample(renderer, 2000));                      // パンの最初は左（緑）
            Assert.Equal(Colors.Yellow, Sample(renderer, 2999));                    // 最後は右（黄）
        });
    }

    [Fact]
    public void Ffmpeg_check_rejects_files_that_are_not_ffmpeg()
    {
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        Assert.False(VideoExporter.IsFfmpeg(Path.Combine(system, "no-such-ffmpeg.exe")));
        Assert.False(VideoExporter.IsFfmpeg(Path.Combine(system, "where.exe")));
        // 標準入力を待つ exe でも止まらない
        Assert.False(VideoExporter.IsFfmpeg(Path.Combine(system, "cmd.exe")));

        var fake = Path.Combine(Path.GetTempPath(), "vsb-fake-" + Guid.NewGuid().ToString("N") + ".exe");
        File.WriteAllText(fake, "not an exe");
        try
        {
            Assert.False(VideoExporter.IsFfmpeg(fake));
            // 設定に違う exe が入っていても、それは使わない
            Assert.NotEqual(fake, VideoExporter.FindFfmpeg(fake));
        }
        finally
        {
            File.Delete(fake);
        }
    }

    [Fact]
    public void Ffmpeg_check_accepts_ffmpeg()
    {
        var ffmpeg = VideoExporter.FindFfmpeg(null);
        if (ffmpeg is null) return; // FFmpeg のない環境では確かめられない
        Assert.True(VideoExporter.IsFfmpeg(ffmpeg));
        Assert.Equal(ffmpeg, VideoExporter.FindFfmpeg(ffmpeg));
    }

    [Fact]
    public void Exports_mp4_with_the_storyboard_length()
    {
        var ffmpeg = VideoExporter.FindFfmpeg(null);
        if (ffmpeg is null) return; // FFmpeg のない環境では確かめられない
        var ffprobe = Path.Combine(Path.GetDirectoryName(ffmpeg)!, "ffprobe.exe");

        var dir = Path.Combine(Path.GetTempPath(), "vsb-video-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var wav = Path.Combine(dir, "a.wav");
            using (var writer = new WaveFileWriter(wav, new WaveFormat(44100, 16, 1)))
            {
                var bytes = new byte[44100 * 2];
                for (var i = 0; i < bytes.Length / 2; i++)
                {
                    var v = (short)(Math.Sin(i * 2 * Math.PI * 440 / 44100) * 8000);
                    bytes[i * 2] = (byte)v;
                    bytes[i * 2 + 1] = (byte)(v >> 8);
                }
                writer.Write(bytes, 0, bytes.Length);
            }
            var c1 = MakeCut(1500);
            var c2 = MakeCut(0);
            c2.Time.AddClip(new AudioClip(wav, 1000));
            c2.DialogueText = "ずんだもん「テストなのだ」";
            var plan = PlaybackPlan.Build([c1, c2]);
            Assert.Equal(2800, plan.TotalMs);

            var output = Path.Combine(dir, "out.mp4");
            RunSta(() => VideoExporter.Export(plan, Video, _ => null, new SubtitleStyle { FontFamily = "Yu Gothic UI" }, null, ffmpeg, output, null, CancellationToken.None));
            Assert.True(File.Exists(output));

            if (File.Exists(ffprobe))
            {
                var psi = new ProcessStartInfo(ffprobe, $"-v error -show_entries stream=codec_type,nb_frames -of csv=p=0 \"{output}\"")
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                using var p = Process.Start(psi)!;
                var text = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                Assert.Contains("video,84", text);   // 2.8秒 × 30fps
                Assert.Contains("audio", text);
            }
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
