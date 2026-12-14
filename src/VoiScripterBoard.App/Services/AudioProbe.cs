using System.IO;
using NAudio.Wave;

namespace VoiScripterBoard.App.Services;

/// <summary>音声ファイルの再生時間を調べる。</summary>
public static class AudioProbe
{
    public static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".wav", ".mp3", ".m4a", ".aac", ".wma", ".flac", ".aiff", ".aif",
    };

    public static bool IsAudioFile(string path) => Extensions.Contains(Path.GetExtension(path));

    /// <summary>再生時間（ミリ秒）。読めない形式なら例外。</summary>
    public static long GetDurationMs(string path)
    {
        try
        {
            using var reader = new AudioFileReader(path);
            return (long)Math.Round(reader.TotalTime.TotalMilliseconds);
        }
        catch (Exception first) when (first is not FileNotFoundException)
        {
            // wav/mp3/aiff 以外は Media Foundation で読む
            using var mf = new MediaFoundationReader(path);
            return (long)Math.Round(mf.TotalTime.TotalMilliseconds);
        }
    }
}
