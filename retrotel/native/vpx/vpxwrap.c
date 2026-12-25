/* A small door into libvpx for RetroTel: decodes Telegram's video stickers (VP9 in WebM, with
   a second VP9 stream for transparency) into premultiplied BGRA pixels for XAML.
   Built for ARM by build-vpx.ps1. MIT License, like the rest of RetroTel. */
#include <stdlib.h>
#include <string.h>
#include <stdint.h>
#include "vpx/vpx_decoder.h"
#include "vpx/vp8dx.h"

#ifdef _WIN32
#define EXPORT __declspec(dllexport)
#else
#define EXPORT __attribute__((visibility("default")))
#endif

typedef struct
{
    vpx_codec_ctx_t ctx;
    vpx_image_t *img;
} vw;

EXPORT void *vw_open(void)
{
    vw *v = (vw *)calloc(1, sizeof(vw));
    vpx_codec_dec_cfg_t cfg;
    if (!v) return 0;
    memset(&cfg, 0, sizeof(cfg));
    cfg.threads = 1;
    if (vpx_codec_dec_init(&v->ctx, vpx_codec_vp9_dx(), &cfg, 0) != VPX_CODEC_OK)
    {
        free(v);
        return 0;
    }
    return v;
}

/* 1: a frame is ready (its size in *w, *h); 0: no frame yet; negative: error */
EXPORT int vw_decode(void *h, const uint8_t *data, int len, int *w, int *hgt)
{
    vw *v = (vw *)h;
    vpx_codec_iter_t it = NULL;
    if (!v || !data || len <= 0) return -1;
    if (vpx_codec_decode(&v->ctx, data, (unsigned int)len, NULL, 0) != VPX_CODEC_OK) return -2;
    v->img = vpx_codec_get_frame(&v->ctx, &it);
    if (!v->img) return 0;
    *w = (int)v->img->d_w;
    *hgt = (int)v->img->d_h;
    return 1;
}

static uint8_t clamp(int x) { return (uint8_t)(x < 0 ? 0 : x > 255 ? 255 : x); }

/* the last frame as BGRA (opaque), BT.601 limited range; out holds w*h*4 bytes */
EXPORT int vw_to_bgra(void *h, uint8_t *out, int w, int hgt)
{
    vw *v = (vw *)h;
    vpx_image_t *img = v ? v->img : 0;
    int x, y;
    if (!img || !out) return -1;
    if (img->fmt != VPX_IMG_FMT_I420 && img->fmt != VPX_IMG_FMT_I444 && img->fmt != VPX_IMG_FMT_I422) return -3;
    if ((int)img->d_w != w || (int)img->d_h != hgt) return -4;
    for (y = 0; y < hgt; y++)
    {
        const uint8_t *py = img->planes[0] + y * img->stride[0];
        int cy = y >> img->y_chroma_shift;
        const uint8_t *pu = img->planes[1] + cy * img->stride[1];
        const uint8_t *pv = img->planes[2] + cy * img->stride[2];
        uint8_t *o = out + y * w * 4;
        for (x = 0; x < w; x++)
        {
            int cx = x >> img->x_chroma_shift;
            int c = (py[x] - 16) * 298;
            int d = pu[cx] - 128, e = pv[cx] - 128;
            o[0] = clamp((c + 516 * d + 128) >> 8);
            o[1] = clamp((c - 100 * d - 208 * e + 128) >> 8);
            o[2] = clamp((c + 409 * e + 128) >> 8);
            o[3] = 255;
            o += 4;
        }
    }
    return 0;
}

/* h decoded the alpha stream: its brightness becomes each pixel's opacity (premultiplied) */
EXPORT int vw_apply_alpha(void *h, uint8_t *out, int w, int hgt)
{
    vw *v = (vw *)h;
    vpx_image_t *img = v ? v->img : 0;
    int x, y;
    if (!img || !out) return -1;
    if ((int)img->d_w != w || (int)img->d_h != hgt) return -4;
    for (y = 0; y < hgt; y++)
    {
        const uint8_t *pa = img->planes[0] + y * img->stride[0];
        uint8_t *o = out + y * w * 4;
        for (x = 0; x < w; x++)
        {
            int a = pa[x];
            o[0] = (uint8_t)(o[0] * a / 255);
            o[1] = (uint8_t)(o[1] * a / 255);
            o[2] = (uint8_t)(o[2] * a / 255);
            o[3] = (uint8_t)a;
            o += 4;
        }
    }
    return 0;
}

EXPORT void vw_close(void *h)
{
    vw *v = (vw *)h;
    if (!v) return;
    vpx_codec_destroy(&v->ctx);
    free(v);
}
