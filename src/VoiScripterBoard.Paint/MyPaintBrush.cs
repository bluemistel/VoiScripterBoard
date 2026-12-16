using System.Windows.Media;
using VoiScripterBoard.Paint.Interop;

namespace VoiScripterBoard.Paint;

/// <summary>libmypaint のブラシ。プリセット（.myb）を読み込み、色・太さ・消しゴムを上書きして使う。</summary>
public sealed class MyPaintBrush : IDisposable
{
    private IntPtr _handle;
    private static readonly Dictionary<string, int> SettingIds = [];

    internal IntPtr Handle => _handle != IntPtr.Zero ? _handle : throw new ObjectDisposedException(nameof(MyPaintBrush));

    public MyPaintBrush()
    {
        _handle = NativeMethods.vsb_brush_new();
        if (_handle == IntPtr.Zero) throw new OutOfMemoryException("ブラシを作れませんでした。");
    }

    /// <summary>
    /// プリセットを読み込む。libmypaint はプリセットに書かれていない設定を前のブラシのまま残すので、
    /// 先に既定値へ戻してから読み込む（前に使ったブラシの「ぼかし」「透明部分を保護」などが残って
    /// 鉛筆が描けなくなるのを防ぐ）。
    /// </summary>
    public bool Load(string mybJson)
    {
        LoadDefaults();
        return NativeMethods.vsb_brush_load(Handle, mybJson) != 0;
    }

    public void LoadDefaults() => NativeMethods.vsb_brush_load_defaults(Handle);

    public float this[string settingName]
    {
        get => NativeMethods.vsb_brush_get_base(Handle, SettingId(settingName));
        set => NativeMethods.vsb_brush_set_base(Handle, SettingId(settingName), value);
    }

    /// <summary>太さ（半径、ピクセル）。libmypaint は対数で持つ。</summary>
    public float RadiusPixels
    {
        get => MathF.Exp(this["radius_logarithmic"]);
        set => this["radius_logarithmic"] = MathF.Log(Math.Clamp(value, 0.2f, 500f));
    }

    public bool IsEraser
    {
        get => this["eraser"] > 0.5f;
        set => this["eraser"] = value ? 1f : 0f;
    }

    public void SetColor(Color color)
    {
        RgbToHsv(color.R / 255f, color.G / 255f, color.B / 255f, out var h, out var s, out var v);
        this["color_h"] = h;
        this["color_s"] = s;
        this["color_v"] = v;
    }

    public void BeginStroke() => NativeMethods.vsb_stroke_begin(Handle);

    private static int SettingId(string name)
    {
        lock (SettingIds)
        {
            if (!SettingIds.TryGetValue(name, out var id))
            {
                id = NativeMethods.vsb_setting_from_name(name);
                SettingIds[name] = id;
            }
            return id;
        }
    }

    internal static void RgbToHsv(float r, float g, float b, out float h, out float s, out float v)
    {
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        v = max;
        var d = max - min;
        s = max <= 0 ? 0 : d / max;
        if (d <= 0) { h = 0; return; }
        if (max == r) h = (g - b) / d + (g < b ? 6 : 0);
        else if (max == g) h = (b - r) / d + 2;
        else h = (r - g) / d + 4;
        h /= 6f;
    }

    public void Dispose()
    {
        if (_handle == IntPtr.Zero) return;
        NativeMethods.vsb_brush_free(_handle);
        _handle = IntPtr.Zero;
        GC.SuppressFinalize(this);
    }

    ~MyPaintBrush()
    {
        if (_handle != IntPtr.Zero) NativeMethods.vsb_brush_free(_handle);
    }
}
