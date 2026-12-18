using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VoiScripterBoard.Core.Export;
using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.App.Services;

public readonly record struct VideoProgress(int Frame, int TotalFrames);

/// <summary>
/// 動画（H.264 / AAC の MP4）を書き出す。フレームは WPF で描いて FFmpeg の標準入力に流し、
/// 音声は先に1本の WAV にまとめて渡す。FFmpeg は外部の ffmpeg.exe を使う。
/// </summary>
public static class VideoExporter
{
    /// <summary>
    /// 設定のパス → PATH の順に ffmpeg.exe を探す。
    /// 設定のパスは FFmpeg でなければ使わない（間違えて選んだ exe で書き出しが失敗し続けないように）。
    /// </summary>
    public static string? FindFfmpeg(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured) && IsFfmpeg(configured)) return configured;
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim('"'), "ffmpeg.exe");
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException)
            {
                // PATH に変な文字が入っていても無視する
            }
        }
        foreach (var guess in new[] { @"C:\ffmpeg\bin\ffmpeg.exe", @"C:\ffmpeg\ffmpeg.exe" })
            if (File.Exists(guess)) return guess;
        return null;
    }

    /// <summary>
    /// <paramref name="path"/> が FFmpeg か。<c>-version</c> を付けて起動し、出力が "ffmpeg version" で始まるかで判定する。
    /// 標準入力はすぐ閉じ、応答がなければ打ち切るので、入力を待つ exe を選ばれても止まらない。
    /// </summary>
    public static bool IsFfmpeg(string path, int timeoutMs = 5000)
    {
        if (!File.Exists(path)) return false;
        var psi = new ProcessStartInfo(path, "-version")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        Process? process = null;
        try
        {
            process = Process.Start(psi);
            if (process is null) return false;
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeoutMs) || !output.Wait(1000)) return false;
            return output.Result.TrimStart().StartsWith("ffmpeg version", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return false; // 実行できないファイル
        }
        finally
        {
            if (process is not null)
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
                process.Dispose();
            }
        }
    }

    public static int TotalFrames(PlaybackPlan plan, int fps) => (int)Math.Max(1, Core.Ymmp.YmmpWriter.MsToFrame(plan.TotalMs, fps));

    /// <summary>
    /// 書き出す。呼び出したスレッドで描くので、STA のスレッドから呼ぶ（UI を止めないよう専用スレッドで）。
    /// </summary>
    /// <param name="subtitles">字幕の見た目。null なら字幕を焼き込まない。</param>
    public static void Export(PlaybackPlan plan, ProjectVideoSettings video, Func<Cut, BitmapSource?> loadCanvas,
        SubtitleStyle? subtitles, IReadOnlyDictionary<string, string>? speakerColors,
        string ffmpeg, string output, IProgress<VideoProgress>? progress, CancellationToken cancel)
    {
        var fps = Math.Max(1, video.Fps);
        int w = video.Width, h = video.Height;
        var total = TotalFrames(plan, fps);
        var renderer = new FrameRenderer(plan, video, loadCanvas, subtitles, speakerColors);

        var wav = Path.Combine(Path.GetTempPath(), $"vsb-audio-{Guid.NewGuid():N}.wav");
        var tmpOut = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(output))!, $".{Path.GetFileNameWithoutExtension(output)}.{Guid.NewGuid():N}.tmp.mp4");
        var hasAudio = AudioMixer.WriteWav(plan, wav);

        var args = new StringBuilder();
        args.Append($"-hide_banner -loglevel error -y -f rawvideo -pix_fmt bgra -s {w}x{h} -framerate {fps} -i - ");
        if (hasAudio) args.Append($"-i \"{wav}\" -map 0:v -map 1:a -c:a aac -b:a 192k -af apad -shortest ");
        args.Append($"-c:v libx264 -preset medium -crf 20 -pix_fmt yuv420p -movflags +faststart \"{tmpOut}\"");

        var psi = new ProcessStartInfo(ffmpeg, args.ToString())
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        var errors = new StringBuilder();
        using var process = new Process { StartInfo = psi };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            lock (errors)
            {
                if (errors.Length < 8000) errors.AppendLine(e.Data);
            }
        };

        try
        {
            process.Start();
            process.BeginErrorReadLine();
            var stdin = process.StandardInput.BaseStream;
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            var buffer = new byte[w * h * 4];
            for (var f = 0; f < total; f++)
            {
                cancel.ThrowIfCancellationRequested();
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen()) renderer.Draw(dc, f * 1000.0 / fps);
                rtb.Clear();
                rtb.Render(visual);
                rtb.CopyPixels(buffer, w * 4, 0);
                try
                {
                    stdin.Write(buffer, 0, buffer.Length);
                }
                catch (IOException)
                {
                    break; // FFmpeg が先に終わった（エラーは下で拾う）
                }
                if (f % 5 == 0 || f == total - 1) progress?.Report(new VideoProgress(f + 1, total));
            }
            stdin.Close();
            process.WaitForExit();
            if (process.ExitCode != 0)
                throw new IOException("FFmpeg が失敗しました。\n" + errors.ToString().Trim());
            File.Move(tmpOut, output, overwrite: true);
        }
        catch
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                process.WaitForExit();
            }
            if (File.Exists(tmpOut)) File.Delete(tmpOut);
            throw;
        }
        finally
        {
            if (File.Exists(wav)) File.Delete(wav);
        }
    }
}
