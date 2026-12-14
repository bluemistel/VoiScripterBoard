/*
 * vsb_mypaint: VoiScripterBoard から P/Invoke で呼ぶ libmypaint の薄いラッパー。
 *
 * - 描画面は libmypaint の MyPaintFixedTiledSurface（64x64 タイル、RGBA 16bit、プリマルチプライド、1.0 = 1<<15）
 * - C# 側とは WPF の Pbgra32（8bit プリマルチプライド BGRA）でやり取りする
 * - アンドゥ用に、ストローク前の状態を丸ごとバックアップし、変更範囲だけを 16bit のまま取り出せる
 */
#include <stdint.h>
#include <stdlib.h>
#include <string.h>

#include "mypaint-brush.h"
#include "mypaint-fixed-tiled-surface.h"
#include "mypaint-tiled-surface.h"
#include "mypaint-surface.h"

#define VSB_API __declspec(dllexport)
#define TILE MYPAINT_TILE_SIZE
#define ONE16 (1 << 15)

typedef struct VsbSurface {
    MyPaintFixedTiledSurface *surface;
    int width;
    int height;
    int tiles_w;
    int tiles_h;
    uint16_t *backup; /* タイル順・タイル内は行優先 RGBA16 */
} VsbSurface;

static MyPaintTiledSurface *tiled(VsbSurface *s) { return (MyPaintTiledSurface *)s->surface; }

static size_t tile_len(void) { return (size_t)TILE * TILE * 4; }

/* タイル (tx,ty) の先頭ポインタ。FixedTiledSurface は内部バッファを直接返す。 */
static uint16_t *tile_ptr(VsbSurface *s, int tx, int ty)
{
    MyPaintTileRequest req;
    mypaint_tile_request_init(&req, 0, tx, ty, FALSE);
    mypaint_tiled_surface_tile_request_start(tiled(s), &req);
    uint16_t *p = req.buffer;
    mypaint_tiled_surface_tile_request_end(tiled(s), &req);
    return p;
}

static uint16_t *backup_tile_ptr(VsbSurface *s, int tx, int ty)
{
    return s->backup + ((size_t)ty * s->tiles_w + tx) * tile_len();
}

static int clip_rect(VsbSurface *s, int *x, int *y, int *w, int *h)
{
    int x0 = *x < 0 ? 0 : *x;
    int y0 = *y < 0 ? 0 : *y;
    int x1 = *x + *w > s->width ? s->width : *x + *w;
    int y1 = *y + *h > s->height ? s->height : *y + *h;
    if (x1 <= x0 || y1 <= y0) return 0;
    *x = x0; *y = y0; *w = x1 - x0; *h = y1 - y0;
    return 1;
}

/* ---------- 描画面 ---------- */

VSB_API VsbSurface *vsb_surface_new(int width, int height)
{
    if (width <= 0 || height <= 0) return NULL;
    VsbSurface *s = (VsbSurface *)calloc(1, sizeof(VsbSurface));
    if (!s) return NULL;
    s->surface = mypaint_fixed_tiled_surface_new(width, height);
    if (!s->surface) { free(s); return NULL; }
    s->width = width;
    s->height = height;
    s->tiles_w = (width + TILE - 1) / TILE;
    s->tiles_h = (height + TILE - 1) / TILE;
    /* FixedTiledSurface は白で初期化されるので、レイヤー用に透明へ戻す */
    for (int ty = 0; ty < s->tiles_h; ty++)
        for (int tx = 0; tx < s->tiles_w; tx++)
            memset(tile_ptr(s, tx, ty), 0, tile_len() * sizeof(uint16_t));
    return s;
}

VSB_API void vsb_surface_free(VsbSurface *s)
{
    if (!s) return;
    mypaint_surface_unref(mypaint_fixed_tiled_surface_interface(s->surface));
    free(s->backup);
    free(s);
}

VSB_API void vsb_surface_clear(VsbSurface *s)
{
    for (int ty = 0; ty < s->tiles_h; ty++)
        for (int tx = 0; tx < s->tiles_w; tx++)
            memset(tile_ptr(s, tx, ty), 0, tile_len() * sizeof(uint16_t));
}

/* 範囲を Pbgra32 で読む。dst は stride バイトごとの行。 */
VSB_API void vsb_surface_read_bgra(VsbSurface *s, int x, int y, int w, int h, uint8_t *dst, int stride)
{
    int ox = x, oy = y;
    if (!clip_rect(s, &x, &y, &w, &h)) return;
    for (int py = y; py < y + h; py++) {
        int ty = py / TILE, iy = py % TILE;
        uint8_t *row = dst + (size_t)(py - oy) * stride + (size_t)(x - ox) * 4;
        int px = x;
        while (px < x + w) {
            int tx = px / TILE, ix = px % TILE;
            int run = TILE - ix;
            if (px + run > x + w) run = x + w - px;
            const uint16_t *src = tile_ptr(s, tx, ty) + ((size_t)iy * TILE + ix) * 4;
            for (int i = 0; i < run; i++, src += 4, row += 4) {
                uint32_t r = ((uint32_t)src[0] * 255 + (ONE16 / 2)) >> 15;
                uint32_t g = ((uint32_t)src[1] * 255 + (ONE16 / 2)) >> 15;
                uint32_t b = ((uint32_t)src[2] * 255 + (ONE16 / 2)) >> 15;
                uint32_t a = ((uint32_t)src[3] * 255 + (ONE16 / 2)) >> 15;
                row[0] = (uint8_t)(b > 255 ? 255 : b);
                row[1] = (uint8_t)(g > 255 ? 255 : g);
                row[2] = (uint8_t)(r > 255 ? 255 : r);
                row[3] = (uint8_t)(a > 255 ? 255 : a);
            }
            px += run;
        }
    }
}

/* 範囲に Pbgra32 を書く（PNG 読み込み・キャンバスサイズ変更で使う）。 */
VSB_API void vsb_surface_write_bgra(VsbSurface *s, int x, int y, int w, int h, const uint8_t *src, int stride)
{
    int ox = x, oy = y;
    if (!clip_rect(s, &x, &y, &w, &h)) return;
    for (int py = y; py < y + h; py++) {
        int ty = py / TILE, iy = py % TILE;
        const uint8_t *row = src + (size_t)(py - oy) * stride + (size_t)(x - ox) * 4;
        int px = x;
        while (px < x + w) {
            int tx = px / TILE, ix = px % TILE;
            int run = TILE - ix;
            if (px + run > x + w) run = x + w - px;
            uint16_t *d = tile_ptr(s, tx, ty) + ((size_t)iy * TILE + ix) * 4;
            for (int i = 0; i < run; i++, d += 4, row += 4) {
                d[0] = (uint16_t)(((uint32_t)row[2] * ONE16 + 127) / 255);
                d[1] = (uint16_t)(((uint32_t)row[1] * ONE16 + 127) / 255);
                d[2] = (uint16_t)(((uint32_t)row[0] * ONE16 + 127) / 255);
                d[3] = (uint16_t)(((uint32_t)row[3] * ONE16 + 127) / 255);
            }
            px += run;
        }
    }
}

/* ---------- アンドゥ用（16bit のまま扱う） ---------- */

/* 現在の状態をバックアップする（ストローク開始時に呼ぶ）。 */
VSB_API int vsb_surface_backup(VsbSurface *s)
{
    size_t total = (size_t)s->tiles_w * s->tiles_h * tile_len();
    if (!s->backup) {
        s->backup = (uint16_t *)malloc(total * sizeof(uint16_t));
        if (!s->backup) return 0;
    }
    for (int ty = 0; ty < s->tiles_h; ty++)
        for (int tx = 0; tx < s->tiles_w; tx++)
            memcpy(backup_tile_ptr(s, tx, ty), tile_ptr(s, tx, ty), tile_len() * sizeof(uint16_t));
    return 1;
}

static void copy_region(VsbSurface *s, int from_backup, int to_surface, int x, int y, int w, int h, uint16_t *buf)
{
    /* buf は w*h*4 個の uint16（行優先 RGBA16） */
    for (int py = y; py < y + h; py++) {
        int ty = py / TILE, iy = py % TILE;
        uint16_t *b = buf + (size_t)(py - y) * w * 4;
        int px = x;
        while (px < x + w) {
            int tx = px / TILE, ix = px % TILE;
            int run = TILE - ix;
            if (px + run > x + w) run = x + w - px;
            uint16_t *t = (from_backup ? backup_tile_ptr(s, tx, ty) : tile_ptr(s, tx, ty)) + ((size_t)iy * TILE + ix) * 4;
            if (to_surface) memcpy(t, b, (size_t)run * 4 * sizeof(uint16_t));
            else memcpy(b, t, (size_t)run * 4 * sizeof(uint16_t));
            b += (size_t)run * 4;
            px += run;
        }
    }
}

/* 範囲を RGBA16 で取り出す。from_backup=1 ならストローク前の状態から。範囲は呼び出し側で面の内側に収めること。 */
VSB_API int vsb_surface_read_raw(VsbSurface *s, int from_backup, int x, int y, int w, int h, uint16_t *dst)
{
    if (from_backup && !s->backup) return 0;
    if (x < 0 || y < 0 || w <= 0 || h <= 0 || x + w > s->width || y + h > s->height) return 0;
    copy_region(s, from_backup, 0, x, y, w, h, dst);
    return 1;
}

VSB_API int vsb_surface_write_raw(VsbSurface *s, int x, int y, int w, int h, const uint16_t *src)
{
    if (x < 0 || y < 0 || w <= 0 || h <= 0 || x + w > s->width || y + h > s->height) return 0;
    copy_region(s, 0, 1, x, y, w, h, (uint16_t *)src);
    return 1;
}

/* ---------- ブラシ ---------- */

VSB_API MyPaintBrush *vsb_brush_new(void)
{
    MyPaintBrush *b = mypaint_brush_new();
    mypaint_brush_from_defaults(b);
    return b;
}

VSB_API void vsb_brush_free(MyPaintBrush *b)
{
    if (b) mypaint_brush_unref(b);
}

/* .myb（JSON、UTF-8）を読み込む。成功で 1。 */
VSB_API int vsb_brush_load(MyPaintBrush *b, const char *json_utf8)
{
    return mypaint_brush_from_string(b, json_utf8) ? 1 : 0;
}

VSB_API void vsb_brush_load_defaults(MyPaintBrush *b)
{
    mypaint_brush_from_defaults(b);
}

/* 設定名（"radius_logarithmic" など）から設定 ID。見つからなければ -1。 */
VSB_API int vsb_setting_from_name(const char *cname)
{
    return (int)mypaint_brush_setting_from_cname(cname);
}

VSB_API void vsb_brush_set_base(MyPaintBrush *b, int setting, float value)
{
    if (setting >= 0) mypaint_brush_set_base_value(b, (MyPaintBrushSetting)setting, value);
}

VSB_API float vsb_brush_get_base(MyPaintBrush *b, int setting)
{
    return setting >= 0 ? mypaint_brush_get_base_value(b, (MyPaintBrushSetting)setting) : 0.0f;
}

/* ---------- ストローク ---------- */

/* ストローク開始。次の vsb_stroke_to は位置の初期化だけで描画しない。 */
VSB_API void vsb_stroke_begin(MyPaintBrush *b)
{
    mypaint_brush_reset(b);
    mypaint_brush_new_stroke(b);
}

/*
 * ストロークを (x,y) まで伸ばす。dtime は前回からの経過秒。
 * dirty には今回変更された範囲 {x, y, w, h} を返す（変更なしなら w=h=0）。
 */
VSB_API void vsb_stroke_to(VsbSurface *s, MyPaintBrush *b, float x, float y, float pressure,
                           float xtilt, float ytilt, double dtime, int *dirty)
{
    MyPaintSurface *surface = mypaint_fixed_tiled_surface_interface(s->surface);
    MyPaintRectangle roi = {0, 0, 0, 0};
    mypaint_surface_begin_atomic(surface);
    mypaint_brush_stroke_to(b, surface, x, y, pressure, xtilt, ytilt, dtime);
    mypaint_surface_end_atomic(surface, &roi);
    if (dirty) {
        int rx = roi.x, ry = roi.y, rw = roi.width, rh = roi.height;
        if (rw > 0 && rh > 0 && clip_rect(s, &rx, &ry, &rw, &rh)) {
            dirty[0] = rx; dirty[1] = ry; dirty[2] = rw; dirty[3] = rh;
        } else {
            dirty[0] = dirty[1] = dirty[2] = dirty[3] = 0;
        }
    }
}
