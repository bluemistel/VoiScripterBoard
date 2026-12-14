using System.IO;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using VoiScripterBoard.Core.Export;

namespace VoiScripterBoard.App.Services;

/// <summary>再生計画の音声を1本にまとめる（48kHz ステレオ）。プレビュー再生と動画書き出しで使う。</summary>
public sealed class AudioMixer : IDisposable
{
    public const int SampleRate = 48000;

    private readonly List<IDisposable> _readers = [];

    public ISampleProvider? Output { get; }

    /// <summary>fromMs の位置から鳴らす。音声がなければ Output は null。</summary>
    public AudioMixer(PlaybackPlan plan, double fromMs = 0)
    {
        var mixer = new MixingSampleProvider(WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 2)) { ReadFully = false };
        foreach (var a in plan.Audio)
        {
            if (a.StartMs + a.DurationMs <= fromMs || !File.Exists(a.Path)) continue;
            WaveStream reader;
            try
            {
                reader = Open(a.Path);
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or FormatException or System.Runtime.InteropServices.COMException or ArgumentException)
            {
                continue;
            }
            _readers.Add(reader);

            var skip = Math.Max(0, fromMs - a.StartMs);
            if (skip > 0) reader.CurrentTime = TimeSpan.FromMilliseconds(skip);

            var sp = reader is AudioFileReader afr ? (ISampleProvider)afr : reader.ToSampleProvider();
            if (sp.WaveFormat.Channels == 1) sp = new MonoToStereoSampleProvider(sp);
            else if (sp.WaveFormat.Channels > 2) continue;
            if (sp.WaveFormat.SampleRate != SampleRate) sp = new WdlResamplingSampleProvider(sp, SampleRate);

            var offset = new OffsetSampleProvider(sp)
            {
                DelayBy = TimeSpan.FromMilliseconds(Math.Max(0, a.StartMs - fromMs)),
                Take = TimeSpan.FromMilliseconds(Math.Max(1, a.DurationMs - skip)),
            };
            mixer.AddMixerInput(offset);
        }
        Output = mixer.MixerInputs.Any() ? mixer : null;
    }

    private static WaveStream Open(string path)
    {
        try
        {
            return new AudioFileReader(path);
        }
        catch (Exception first) when (first is not FileNotFoundException)
        {
            return new MediaFoundationReader(path);
        }
    }

    /// <summary>全体を 16bit WAV に書く。音声がなければ false。</summary>
    public static bool WriteWav(PlaybackPlan plan, string path)
    {
        using var mixer = new AudioMixer(plan);
        if (mixer.Output is null) return false;
        WaveFileWriter.CreateWaveFile16(path, mixer.Output);
        return true;
    }

    public void Dispose()
    {
        foreach (var r in _readers) r.Dispose();
        _readers.Clear();
    }
}
