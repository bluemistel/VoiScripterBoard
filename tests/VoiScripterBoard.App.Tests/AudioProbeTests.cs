using System.IO;
using NAudio.Wave;
using VoiScripterBoard.App.Services;
using VoiScripterBoard.App.ViewModels;
using VoiScripterBoard.Core.Models;

namespace VoiScripterBoard.App.Tests;

public class AudioProbeTests
{
    private static string WriteSilentWav(string dir, string name, double seconds)
    {
        var path = Path.Combine(dir, name);
        var format = new WaveFormat(48000, 16, 1);
        using var writer = new WaveFileWriter(path, format);
        var bytes = new byte[(int)(format.AverageBytesPerSecond * seconds)];
        writer.Write(bytes, 0, bytes.Length);
        return path;
    }

    [Fact]
    public void Reads_wav_duration_and_cut_total_includes_gap()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vsb-audio-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var a = WriteSilentWav(dir, "a.wav", 1.2);
            var b = WriteSilentWav(dir, "b.wav", 0.8);
            Assert.InRange(AudioProbe.GetDurationMs(a), 1195, 1205);

            var vm = new MainViewModel(new AppSettings());
            var cut = new Cut();
            var failed = vm.AddAudio(cut, [b, a, Path.Combine(dir, "memo.txt")]);

            Assert.Equal(["memo.txt"], failed);
            Assert.Equal(["a.wav", "b.wav"], cut.Time.Clips.Select(c => c.FileName));
            Assert.InRange(cut.Time.TotalMs, 1200 + 800 + 600 - 10, 1200 + 800 + 600 + 10);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
