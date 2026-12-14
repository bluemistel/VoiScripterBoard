using System.Runtime.InteropServices;

namespace VoiScripterBoard.Paint.Interop;

/// <summary>vsb_mypaint.dll（native/mypaint-shim）の関数。</summary>
internal static partial class NativeMethods
{
    private const string Dll = "vsb_mypaint";

    [LibraryImport(Dll)] internal static partial IntPtr vsb_surface_new(int width, int height);
    [LibraryImport(Dll)] internal static partial void vsb_surface_free(IntPtr surface);
    [LibraryImport(Dll)] internal static partial void vsb_surface_clear(IntPtr surface);
    [LibraryImport(Dll)] internal static unsafe partial void vsb_surface_read_bgra(IntPtr surface, int x, int y, int w, int h, byte* dst, int stride);
    [LibraryImport(Dll)] internal static unsafe partial void vsb_surface_write_bgra(IntPtr surface, int x, int y, int w, int h, byte* src, int stride);
    [LibraryImport(Dll)] internal static partial int vsb_surface_backup(IntPtr surface);
    [LibraryImport(Dll)] internal static unsafe partial int vsb_surface_read_raw(IntPtr surface, int fromBackup, int x, int y, int w, int h, ushort* dst);
    [LibraryImport(Dll)] internal static unsafe partial int vsb_surface_write_raw(IntPtr surface, int x, int y, int w, int h, ushort* src);

    [LibraryImport(Dll)] internal static partial IntPtr vsb_brush_new();
    [LibraryImport(Dll)] internal static partial void vsb_brush_free(IntPtr brush);
    [LibraryImport(Dll, StringMarshalling = StringMarshalling.Utf8)] internal static partial int vsb_brush_load(IntPtr brush, string json);
    [LibraryImport(Dll)] internal static partial void vsb_brush_load_defaults(IntPtr brush);
    [LibraryImport(Dll, StringMarshalling = StringMarshalling.Utf8)] internal static partial int vsb_setting_from_name(string cname);
    [LibraryImport(Dll)] internal static partial void vsb_brush_set_base(IntPtr brush, int setting, float value);
    [LibraryImport(Dll)] internal static partial float vsb_brush_get_base(IntPtr brush, int setting);

    [LibraryImport(Dll)] internal static partial void vsb_stroke_begin(IntPtr brush);
    [LibraryImport(Dll)] internal static unsafe partial void vsb_stroke_to(IntPtr surface, IntPtr brush, float x, float y, float pressure,
        float xtilt, float ytilt, double dtime, int* dirty);
}
