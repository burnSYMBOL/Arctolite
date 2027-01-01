// Arctolite Player's own picture for VLC on the Mac: a small VLC module ("vout display") that hands each decoded frame
// straight to macOS, and draws VLC's subtitles in a layer above it.
//
// Why not VLC's own windows or a bitmap? A frame decoded by the Mac's media engine already lies in memory the screen can
// show (a CVPixelBuffer). Here it goes to an AVSampleBufferDisplayLayer as it is: nothing is copied, converted or redrawn,
// not even for 4K at 60. Each frame also carries the exact time VLC wants it seen, and macOS shows it on the refresh
// nearest that time, so small delays in the program never become uneven motion. HDR stays HDR. Subtitles are drawn by VLC at the size of
// the window, so they're sharp over a small video too. The controls lie above in their own layer and aren't redrawn.
//
// The app makes a "screen" (arc_screen_new) and gives it to a VLC player as its drawable. A screen without a view keeps the
// newest frame only: the seek preview, the library's pictures and the off-screen checks use that.

#define MODULE_STRING "arctolite_display"
#define MODULE_NAME_IS_arctolite_display 1
#define __PLUGIN__ 1
#define N_(s) s
#define _(s) s
#include <sys/types.h>
#include <vlc_common.h>
#include <vlc_plugin.h>
#include <vlc_vout_display.h>
#include <vlc_picture_pool.h>
#include <vlc_subpicture.h>
#include <vlc_fourcc.h>
#import <AVFoundation/AVFoundation.h>
#import <AppKit/AppKit.h>
#import <VideoToolbox/VideoToolbox.h>
#import <os/lock.h>

#define API __attribute__((visibility("default")))
// How long after VLC's "now" a frame is shown, in µs. macOS lines frames up with the screen's refreshes, but only if they
// reach it a refresh or two ahead (16.7 ms each at 60 Hz). The sound is delayed by the same time, so lips and voices agree.
static int64_t ahead = 34000;
#define AHEAD ahead

typedef struct { double w, h, cx, cy, angle, zoom, sx, sy, sw, sh, scale, floor, flip; } Place; // flip: 1 left and right swapped, 2 top and bottom, 3 both (as it's seen, after turning)
typedef struct { int64_t frames, late, dropped, words; int32_t width, height, hdr, sarNum, sarDen, hardware; double worst; } Facts;

@interface ArctoliteScreenView : NSView @end
@implementation ArctoliteScreenView
- (NSView *)hitTest:(NSPoint)p { return nil; } // the app's own view above gets every click
- (BOOL)isOpaque { return YES; }
@end

@interface ArctoliteScreen : NSObject { @public
    int64_t macLost, unseen; // frames macOS skipped: in all, and while the window was covered
    os_unfair_lock lock; vout_display_t *vd; Place place; Facts facts; video_orientation_t turn;
    CVPixelBufferRef last; CGImageRef words; CGRect wordsAt; uint64_t wordsKey; CMVideoFormatDescriptionRef kind; BOOL fresh, held; void (*first)(void *); void *firstArg; }
@property (strong) ArctoliteScreenView *view; @property (strong) AVSampleBufferDisplayLayer *video; @property (strong) CALayer *text;
@end

static CGAffineTransform Turned(video_orientation_t o) // as a layer or a picture has to be turned to stand upright (y up)
{
    switch (o) {
        case ORIENT_TOP_RIGHT: return CGAffineTransformMakeScale(-1, 1);
        case ORIENT_BOTTOM_LEFT: return CGAffineTransformMakeScale(1, -1);
        case ORIENT_BOTTOM_RIGHT: return CGAffineTransformMakeRotation(M_PI);
        case ORIENT_ROTATED_90: return CGAffineTransformMakeRotation(-M_PI_2);
        case ORIENT_ROTATED_270: return CGAffineTransformMakeRotation(M_PI_2);
        case ORIENT_TRANSPOSED: return CGAffineTransformScale(CGAffineTransformMakeRotation(M_PI_2), 1, -1);
        case ORIENT_ANTI_TRANSPOSED: return CGAffineTransformScale(CGAffineTransformMakeRotation(-M_PI_2), 1, -1);
        default: return CGAffineTransformIdentity;
    }
}

@implementation ArctoliteScreen
- (instancetype)initWithView:(BOOL)view
{
    if (!(self = [super init])) return nil;
    lock = OS_UNFAIR_LOCK_INIT; place.zoom = 1; place.scale = 2;
    if (view) {
        self.view = [[ArctoliteScreenView alloc] initWithFrame:NSMakeRect(0, 0, 640, 360)]; CALayer *root = [CALayer layer]; root.backgroundColor = CGColorGetConstantColor(kCGColorBlack); root.masksToBounds = YES;
        self.view.layer = root; self.view.wantsLayer = YES; self.view.autoresizingMask = NSViewWidthSizable | NSViewHeightSizable;
        self.video = [AVSampleBufferDisplayLayer layer]; self.video.videoGravity = AVLayerVideoGravityResize; self.video.preventsDisplaySleepDuringVideoPlayback = NO; // the app says when the Mac stays awake
        self.text = [CALayer layer]; self.text.contentsGravity = kCAGravityResize; [root addSublayer:self.video]; [root addSublayer:self.text];
    }
    return self;
}
- (void)dealloc { if (last) CVPixelBufferRelease(last); if (words) CGImageRelease(words); if (kind) CFRelease(kind); }

/// Puts the picture and the subtitles where the app wants them (main thread).
- (void)layout
{
    if (!self.view) return; CGFloat H = self.view.bounds.size.height; Place p = place; BOOL side = turn == ORIENT_ROTATED_90 || turn == ORIENT_ROTATED_270 || turn == ORIENT_TRANSPOSED || turn == ORIENT_ANTI_TRANSPOSED;
    CGAffineTransform t = CGAffineTransformConcat(Turned(turn), CGAffineTransformMakeRotation(-p.angle * M_PI / 180)); t = CGAffineTransformConcat(t, CGAffineTransformMakeScale((int)p.flip & 1 ? -p.zoom : p.zoom, (int)p.flip & 2 ? -p.zoom : p.zoom));
    [CATransaction begin]; [CATransaction setDisableActions:YES];
    self.video.bounds = CGRectMake(0, 0, side ? p.h : p.w, side ? p.w : p.h); self.video.position = CGPointMake(p.cx, H - p.cy); self.video.affineTransform = t;
    os_unfair_lock_lock(&lock); CGRect r = wordsAt; os_unfair_lock_unlock(&lock); self.text.frame = [self wordsRect:r height:H]; [CATransaction commit];
}
- (CGRect)wordsRect:(CGRect)r height:(CGFloat)H { Place p = place; double x = p.sx + r.origin.x * p.sw, y = p.sy + r.origin.y * p.sh, w = r.size.width * p.sw, h = r.size.height * p.sh; if (p.floor > h && y + h > p.floor) y = p.floor - h; /* above the controls while they show */ return CGRectMake(x, H - y - h, w, h); }

- (void)show:(CVPixelBufferRef)px date:(vlc_tick_t)date words:(subpicture_t *)sub
{
    vlc_tick_t now = mdate(); BOOL steady = date > now - 200000 && date < now + 500000 && !fresh, begins = fresh; fresh = NO; uint64_t before = wordsKey; [self take:sub];
    if (px == last && before == wordsKey && !begins) return; // paused: VLC shows the same frame again and again, nothing has to happen
    os_unfair_lock_lock(&lock); CVPixelBufferRef was = last; last = CVPixelBufferRetain(px); facts.frames++; double late = (now - date) / 1000.0; if (steady && now > date + AHEAD) facts.late++; if (steady && late > facts.worst) facts.worst = late; os_unfair_lock_unlock(&lock);
    if (was) CVPixelBufferRelease(was); if (begins && first) first(firstArg); if (!self.video || held) return;
    if (!kind || !CMVideoFormatDescriptionMatchesImageBuffer(kind, px)) { if (kind) CFRelease(kind); kind = NULL; if (CMVideoFormatDescriptionCreateForImageBuffer(NULL, px, &kind)) return; }
    CMSampleTimingInfo at = { kCMTimeInvalid, CMTimeMake(date + AHEAD, 1000000), kCMTimeInvalid }; CMSampleBufferRef s = NULL; if (CMSampleBufferCreateReadyWithImageBuffer(NULL, px, kind, &at, &s)) return;
    if (!steady) { CFMutableDictionaryRef a = (CFMutableDictionaryRef)CFArrayGetValueAtIndex(CMSampleBufferGetSampleAttachmentsArray(s, true), 0); CFDictionarySetValue(a, kCMSampleAttachmentKey_DisplayImmediately, kCFBooleanTrue); }
    if (self.video.status == AVQueuedSampleBufferRenderingStatusFailed) [self.video flush];
    [self.video enqueueSampleBuffer:s]; CFRelease(s);
}

/// VLC's subtitles as one picture (only made again when they change).
- (void)take:(subpicture_t *)sub
{
    uint64_t key = 0; CGRect box = CGRectNull; int W = 0, H = 0;
    if (sub && sub->i_original_picture_width > 0 && sub->i_original_picture_height > 0) {
        W = sub->i_original_picture_width; H = sub->i_original_picture_height; key = 1469598103934665603ull ^ (uint64_t)W << 32 ^ H;
        for (subpicture_region_t *r = sub->p_region; r; r = r->p_next) {
            if (!r->p_picture || r->fmt.i_chroma != VLC_CODEC_RGBA) continue; int w = r->fmt.i_visible_width, h = r->fmt.i_visible_height; if (w <= 0 || h <= 0) continue;
            box = CGRectUnion(box, CGRectMake(r->i_x, r->i_y, w, h)); key = (key ^ (uint64_t)(r->i_x * 73856093 ^ r->i_y * 19349663 ^ w << 12 ^ h ^ (r->i_alpha * sub->i_alpha) << 3)) * 1099511628211ull;
            const plane_t *p = &r->p_picture->p[0]; for (int y = 0; y < h; y++) { const uint8_t *q = p->p_pixels + (y + r->fmt.i_y_offset) * p->i_pitch + r->fmt.i_x_offset * 4; for (int x = 0; x + 8 <= w * 4; x += 8) { uint64_t v; memcpy(&v, q + x, 8); key = (key ^ v) * 1099511628211ull; } }
        }
    }
    if (key == wordsKey) return; wordsKey = key; CGImageRef img = NULL; CGRect at = CGRectZero;
    if (!CGRectIsNull(box)) {
        int bw = box.size.width, bh = box.size.height; uint8_t *px = calloc((size_t)bw * bh, 4);
        for (subpicture_region_t *r = sub->p_region; r && px; r = r->p_next) {
            if (!r->p_picture || r->fmt.i_chroma != VLC_CODEC_RGBA) continue; int w = r->fmt.i_visible_width, h = r->fmt.i_visible_height, al = r->i_alpha * sub->i_alpha / 255; const plane_t *p = &r->p_picture->p[0]; if (w <= 0 || h <= 0) continue;
            for (int y = 0; y < h; y++) { const uint8_t *q = p->p_pixels + (y + r->fmt.i_y_offset) * p->i_pitch + r->fmt.i_x_offset * 4; uint8_t *d = px + ((size_t)(r->i_y - (int)box.origin.y + y) * bw + (r->i_x - (int)box.origin.x)) * 4;
                for (int x = 0; x < w; x++, q += 4, d += 4) { int a = q[3] * al / 255; if (!a) continue; for (int c = 0; c < 3; c++) d[c] = q[c] * a / 255 + d[c] * (255 - a) / 255; d[3] = a + d[3] * (255 - a) / 255; } }
        }
        if (px) { CGColorSpaceRef cs = CGColorSpaceCreateWithName(kCGColorSpaceSRGB); CFDataRef data = CFDataCreateWithBytesNoCopy(NULL, px, (CFIndex)bw * bh * 4, kCFAllocatorMalloc); CGDataProviderRef dp = CGDataProviderCreateWithCFData(data);
            img = CGImageCreate(bw, bh, 8, 32, bw * 4, cs, (CGBitmapInfo)kCGImageAlphaPremultipliedLast, dp, NULL, false, kCGRenderingIntentDefault); CGDataProviderRelease(dp); CFRelease(data); CGColorSpaceRelease(cs); }
        at = CGRectMake(box.origin.x / W, box.origin.y / H, box.size.width / W, box.size.height / H);
    }
    os_unfair_lock_lock(&lock); CGImageRef old = words; words = img; wordsAt = at; if (img) facts.words++; os_unfair_lock_unlock(&lock); if (old) CGImageRelease(old); if (!self.text) return;
    CALayer *t = self.text; CGFloat vh = self.view.layer.bounds.size.height; [CATransaction begin]; [CATransaction setDisableActions:YES]; t.contents = (__bridge id)img; if (img) t.frame = [self wordsRect:at height:vh]; t.hidden = !img; [CATransaction commit]; [CATransaction flush];
}
@end

// ───────── the VLC module ─────────

struct vout_display_sys_t { void *screen; picture_pool_t *pool; CVPixelBufferPoolRef own; OSType type; };
#define SCREEN(vd) ((__bridge ArctoliteScreen *)(vd)->sys->screen)

/// The Mac's own frame inside a picture decoded by VideoToolbox (VLC keeps it right after the picture's context).
static CVPixelBufferRef Inside(picture_t *p) { struct { picture_context_t s; CVPixelBufferRef px; } *c = (void *)p->context; CVPixelBufferRef px = c ? c->px : NULL; return px && CFGetTypeID(px) == CVPixelBufferGetTypeID() ? px : NULL; }

/// Tells macOS what the colours mean: from the file, else what a video of this size normally uses.
static void Colours(CVPixelBufferRef px, const video_format_t *f, bool sure)
{
    CFStringRef pri = NULL, tr = NULL, m = NULL; bool hd = f->i_visible_height > 576 || f->i_visible_width > 1024;
    switch (f->primaries) { case COLOR_PRIMARIES_BT709: pri = kCVImageBufferColorPrimaries_ITU_R_709_2; break; case COLOR_PRIMARIES_BT2020: pri = kCVImageBufferColorPrimaries_ITU_R_2020; break; case COLOR_PRIMARIES_DCI_P3: pri = kCVImageBufferColorPrimaries_P3_D65; break; case COLOR_PRIMARIES_BT601_625: pri = kCVImageBufferColorPrimaries_EBU_3213; break; case COLOR_PRIMARIES_BT601_525: pri = kCVImageBufferColorPrimaries_SMPTE_C; break; default: break; }
    switch (f->transfer) { case TRANSFER_FUNC_SMPTE_ST2084: tr = kCVImageBufferTransferFunction_SMPTE_ST_2084_PQ; break; case TRANSFER_FUNC_HLG: tr = kCVImageBufferTransferFunction_ITU_R_2100_HLG; break; case TRANSFER_FUNC_SMPTE_240: tr = kCVImageBufferTransferFunction_SMPTE_240M_1995; break; case TRANSFER_FUNC_UNDEF: break; default: tr = kCVImageBufferTransferFunction_ITU_R_709_2; }
    switch (f->space) { case COLOR_SPACE_BT601: m = kCVImageBufferYCbCrMatrix_ITU_R_601_4; break; case COLOR_SPACE_BT709: m = kCVImageBufferYCbCrMatrix_ITU_R_709_2; break; case COLOR_SPACE_BT2020: m = kCVImageBufferYCbCrMatrix_ITU_R_2020; break; default: break; }
    #define PUT(k, v, other) do { CFTypeRef has = CVBufferCopyAttachment(px, k, NULL); if ((v) && (sure || !has)) CVBufferSetAttachment(px, k, v, kCVAttachmentMode_ShouldPropagate); else if (!has) CVBufferSetAttachment(px, k, other, kCVAttachmentMode_ShouldPropagate); if (has) CFRelease(has); } while (0)
    PUT(kCVImageBufferYCbCrMatrixKey, m, hd ? kCVImageBufferYCbCrMatrix_ITU_R_709_2 : kCVImageBufferYCbCrMatrix_ITU_R_601_4); PUT(kCVImageBufferColorPrimariesKey, pri, hd ? kCVImageBufferColorPrimaries_ITU_R_709_2 : kCVImageBufferColorPrimaries_SMPTE_C); PUT(kCVImageBufferTransferFunctionKey, tr, kCVImageBufferTransferFunction_ITU_R_709_2);
}

/// A frame VLC decoded itself (formats the media engine doesn't know), copied once into memory the screen can show.
static CVPixelBufferRef Copied(vout_display_t *vd, picture_t *pic)
{
    vout_display_sys_t *s = vd->sys; const video_format_t *f = &pic->format; int w = f->i_visible_width & ~1, h = f->i_visible_height & ~1; if (w <= 0 || h <= 0) return NULL;
    if (!s->own) { NSDictionary *a = @{ (id)kCVPixelBufferPixelFormatTypeKey: @(s->type), (id)kCVPixelBufferWidthKey: @(w), (id)kCVPixelBufferHeightKey: @(h), (id)kCVPixelBufferIOSurfacePropertiesKey: @{} }; if (CVPixelBufferPoolCreate(NULL, NULL, (__bridge CFDictionaryRef)a, &s->own)) return NULL; }
    CVPixelBufferRef px = NULL; if (CVPixelBufferPoolCreatePixelBuffer(NULL, s->own, &px)) return NULL; CVPixelBufferLockBaseAddress(px, 0);
    if (CVPixelBufferIsPlanar(px)) for (int i = 0; i < 2 && i < pic->i_planes; i++) { size_t to = CVPixelBufferGetBytesPerRowOfPlane(px, i), n = __MIN(to, (size_t)pic->p[i].i_pitch), rows = CVPixelBufferGetHeightOfPlane(px, i); uint8_t *d = CVPixelBufferGetBaseAddressOfPlane(px, i); size_t bytes = s->type == kCVPixelFormatType_420YpCbCr10BiPlanarVideoRange ? 2 : 1; const uint8_t *q = pic->p[i].p_pixels + (f->i_y_offset / (i + 1)) * pic->p[i].i_pitch + (f->i_x_offset & ~1) * bytes; for (size_t y = 0; y < rows && y < (size_t)pic->p[i].i_lines; y++) memcpy(d + y * to, q + y * pic->p[i].i_pitch, n - (f->i_x_offset & ~1) * bytes); }
    else { size_t to = CVPixelBufferGetBytesPerRow(px), n = __MIN(to, (size_t)pic->p[0].i_pitch); uint8_t *d = CVPixelBufferGetBaseAddress(px); for (int y = 0; y < h; y++) memcpy(d + y * to, pic->p[0].p_pixels + (y + f->i_y_offset) * pic->p[0].i_pitch, n); }
    CVPixelBufferUnlockBaseAddress(px, 0); return px;
}

static picture_pool_t *Pool(vout_display_t *vd, unsigned n) { if (!vd->sys->pool) vd->sys->pool = picture_pool_NewFromFormat(&vd->fmt, n); return vd->sys->pool; }

static void Display(vout_display_t *vd, picture_t *pic, subpicture_t *sub)
{
    @autoreleasepool {
        CVPixelBufferRef px = Inside(pic); bool mine = false; if (!px && vd->sys->type) { px = Copied(vd, pic); mine = px != NULL; }
        if (px) {
            Colours(px, &vd->source, mine || vd->source.transfer == TRANSFER_FUNC_SMPTE_ST2084 || vd->source.transfer == TRANSFER_FUNC_HLG);
            // Padding some codecs add below or beside the picture is cut off.
            size_t w = CVPixelBufferGetWidth(px), h = CVPixelBufferGetHeight(px), vw = vd->source.i_visible_width, vh = vd->source.i_visible_height;
            if (!mine && (w > vw || h > vh) && vw && vh) { CFTypeRef has = CVBufferCopyAttachment(px, kCVImageBufferCleanApertureKey, NULL); if (has) CFRelease(has); else CVBufferSetAttachment(px, kCVImageBufferCleanApertureKey, (__bridge CFDictionaryRef)@{ (id)kCVImageBufferCleanApertureWidthKey: @(vw), (id)kCVImageBufferCleanApertureHeightKey: @(vh), (id)kCVImageBufferCleanApertureHorizontalOffsetKey: @(((double)vw - w) / 2), (id)kCVImageBufferCleanApertureVerticalOffsetKey: @(((double)vh - h) / 2) }, kCVAttachmentMode_ShouldPropagate); }
            [SCREEN(vd) show:px date:pic->date words:sub]; if (mine) CVPixelBufferRelease(px);
        }
    }
    picture_Release(pic); if (sub) subpicture_Delete(sub);
}

static int Control(vout_display_t *vd, int q, va_list a)
{
    (void)vd; (void)a;
    switch (q) { case VOUT_DISPLAY_CHANGE_DISPLAY_SIZE: case VOUT_DISPLAY_CHANGE_DISPLAY_FILLED: case VOUT_DISPLAY_CHANGE_ZOOM: case VOUT_DISPLAY_CHANGE_SOURCE_ASPECT: case VOUT_DISPLAY_CHANGE_SOURCE_CROP: return VLC_SUCCESS; default: return VLC_EGENERIC; }
}

static int Open(vlc_object_t *o)
{
    vout_display_t *vd = (vout_display_t *)o; void *d = var_InheritAddress(vd, "drawable-nsobject"); if (!d) return VLC_EGENERIC;
    @autoreleasepool {
        ArctoliteScreen *s = (__bridge ArctoliteScreen *)d; if (![s isKindOfClass:[ArctoliteScreen class]]) return VLC_EGENERIC; vout_display_sys_t *sys = calloc(1, sizeof *sys); if (!sys) return VLC_ENOMEM;
        video_format_t f = vd->fmt; bool hard = true;
        switch (f.i_chroma) {
            case VLC_CODEC_CVPX_NV12: case VLC_CODEC_CVPX_P010: case VLC_CODEC_CVPX_BGRA: case VLC_CODEC_CVPX_UYVY: case VLC_CODEC_CVPX_I420: break;
            case VLC_CODEC_P010: case VLC_CODEC_I420_10L: f.i_chroma = VLC_CODEC_P010; sys->type = kCVPixelFormatType_420YpCbCr10BiPlanarVideoRange; hard = false; break;
            case VLC_CODEC_RGB32: case VLC_CODEC_RGB24: case VLC_CODEC_RGBA: case VLC_CODEC_BGRA: case VLC_CODEC_ARGB: case VLC_CODEC_RGB8: case VLC_CODEC_RGBP: case VLC_CODEC_RGB15: case VLC_CODEC_RGB16: f.i_chroma = VLC_CODEC_RGB32; f.i_rmask = 0xff0000; f.i_gmask = 0xff00; f.i_bmask = 0xff; video_format_FixRgb(&f); sys->type = kCVPixelFormatType_32BGRA; hard = false; break;
            default: f.i_chroma = VLC_CODEC_NV12; sys->type = f.b_color_range_full || vd->source.i_chroma == VLC_CODEC_J420 ? kCVPixelFormatType_420YpCbCr8BiPlanarFullRange : kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange; hard = false; break;
        }
        static const vlc_fourcc_t words[] = { VLC_CODEC_RGBA, 0 }; sys->screen = (__bridge_retained void *)s; vd->sys = sys; vd->fmt = f; vd->info.has_pictures_invalid = false; vd->info.subpicture_chromas = words; vd->pool = Pool; vd->prepare = NULL; vd->display = Display; vd->control = Control;
        bool side = ORIENT_IS_SWAP(vd->source.orientation);
        os_unfair_lock_lock(&s->lock); s->vd = vd; s->turn = vd->source.orientation; s->fresh = YES; Facts *x = &s->facts; x->width = side ? vd->source.i_visible_height : vd->source.i_visible_width; x->height = side ? vd->source.i_visible_width : vd->source.i_visible_height; x->sarNum = side ? vd->source.i_sar_den : vd->source.i_sar_num; x->sarDen = side ? vd->source.i_sar_num : vd->source.i_sar_den;
        x->hdr = vd->source.transfer == TRANSFER_FUNC_SMPTE_ST2084 || vd->source.transfer == TRANSFER_FUNC_HLG; x->hardware = hard; Place p = s->place; os_unfair_lock_unlock(&s->lock);
        if (p.sw > 1 && p.sh > 1) vout_display_SendEventDisplaySize(vd, (int)(p.sw * p.scale), (int)(p.sh * p.scale)); else vout_display_SendEventDisplaySize(vd, x->width, x->height);
        if (s.view) dispatch_async(dispatch_get_main_queue(), ^{ [s layout]; });
    }
    return VLC_SUCCESS;
}

static void Close(vlc_object_t *o)
{
    vout_display_t *vd = (vout_display_t *)o; vout_display_sys_t *sys = vd->sys; ArctoliteScreen *s = (__bridge_transfer ArctoliteScreen *)sys->screen;
    os_unfair_lock_lock(&s->lock); if (s->vd == vd) s->vd = NULL; os_unfair_lock_unlock(&s->lock); if (sys->pool) picture_pool_Release(sys->pool); if (sys->own) CVPixelBufferPoolRelease(sys->own); free(sys);
}

vlc_module_begin()
    set_shortname("Arctolite")
    set_description("Arctolite Player's picture")
    set_category(CAT_VIDEO)
    set_subcategory(SUBCAT_VIDEO_VOUT)
    set_capability("vout display", 1000)
    set_callbacks(Open, Close)
    add_shortcut("arctolite")
vlc_module_end()

// ───────── for the app ─────────

API void arc_ahead(int ms) { ahead = ms * 1000LL; }
API void *arc_screen_new(int view) { return (__bridge_retained void *)[[ArctoliteScreen alloc] initWithView:view != 0]; }
API void arc_screen_free(void *p) { ArctoliteScreen *s = (__bridge_transfer ArctoliteScreen *)p; [s.view removeFromSuperview]; }
/// Told (on VLC's thread) when a video's first frame is there.
API void arc_screen_first(void *p, void (*tell)(void *), void *arg) { ArctoliteScreen *s = (__bridge ArctoliteScreen *)p; s->firstArg = arg; s->first = tell; }
/// Puts the screen under the app's own view (which has to be see-through where the video shows). 0 when there's no such view.
API int arc_screen_attach(void *p, void *app)
{
    ArctoliteScreen *s = (__bridge ArctoliteScreen *)p; NSView *a = (__bridge NSView *)app; if (!s.view || !a.superview) return 0; s.view.frame = a.frame; [a.superview addSubview:s.view positioned:NSWindowBelow relativeTo:a]; return 1;
}
API void arc_screen_place(void *p, const Place *at)
{
    ArctoliteScreen *s = (__bridge ArctoliteScreen *)p; s->place = *at; [s layout]; os_unfair_lock_lock(&s->lock); if (s->vd && at->sw > 1 && at->sh > 1) vout_display_SendEventDisplaySize(s->vd, (int)(at->sw * at->scale), (int)(at->sh * at->scale)); os_unfair_lock_unlock(&s->lock);
}
/// On: new frames are kept but not shown (the player looks for another one). Off: the newest one appears at once.
API void arc_screen_hold(void *p, int on)
{
    ArctoliteScreen *s = (__bridge ArctoliteScreen *)p; BOOL was = s->held; s->held = on != 0; if (on || !was || !s.video) return;
    os_unfair_lock_lock(&s->lock); CVPixelBufferRef px = s->last ? CVPixelBufferRetain(s->last) : NULL; os_unfair_lock_unlock(&s->lock); if (!px) return; CMVideoFormatDescriptionRef k = NULL; CMSampleBufferRef b = NULL; CMSampleTimingInfo at = { kCMTimeInvalid, CMTimeMake(mdate(), 1000000), kCMTimeInvalid };
    if (!CMVideoFormatDescriptionCreateForImageBuffer(NULL, px, &k) && !CMSampleBufferCreateReadyWithImageBuffer(NULL, px, k, &at, &b)) { CFDictionarySetValue((CFMutableDictionaryRef)CFArrayGetValueAtIndex(CMSampleBufferGetSampleAttachmentsArray(b, true), 0), kCMSampleAttachmentKey_DisplayImmediately, kCFBooleanTrue); [s.video enqueueSampleBuffer:b]; CFRelease(b); }
    if (k) CFRelease(k); CVPixelBufferRelease(px);
}
API void arc_screen_clear(void *p) { ArctoliteScreen *s = (__bridge ArctoliteScreen *)p; [s.video flushAndRemoveImage]; [s take:NULL]; os_unfair_lock_lock(&s->lock); CVPixelBufferRef was = s->last; s->last = NULL; os_unfair_lock_unlock(&s->lock); if (was) CVPixelBufferRelease(was); }
API void arc_screen_facts(void *p, Facts *out)
{
    ArctoliteScreen *s = (__bridge ArctoliteScreen *)p; os_unfair_lock_lock(&s->lock); *out = s->facts; s->facts.worst = 0; os_unfair_lock_unlock(&s->lock);
    if (@available(macOS 14.4, *)) if (s.video) { BOOL seen = (s.view.window.occlusionState & NSWindowOcclusionStateVisible) != 0; // (macOS doesn't draw a covered window: frames it skips then aren't lost)
        [s.video.sampleBufferRenderer loadVideoPerformanceMetricsWithCompletionHandler:^(AVVideoPerformanceMetrics *m) { if (m) { os_unfair_lock_lock(&s->lock); int64_t n = m.numberOfDroppedFrames; if (n < s->macLost) s->unseen = 0; else if (!seen) s->unseen += n - s->macLost; s->macLost = n; s->facts.dropped = MAX(0, n - s->unseen); os_unfair_lock_unlock(&s->lock); } }]; }
}
/// The newest frame, upright, at most `max` wide (0: full size), with the subtitles if asked, as BGRA (free with arc_free). NULL when there's none.
API uint8_t *arc_screen_picture(void *p, int max, int words, int *w, int *h)
{
    @autoreleasepool {
        ArctoliteScreen *s = (__bridge ArctoliteScreen *)p; os_unfair_lock_lock(&s->lock); CVPixelBufferRef px = s->last ? CVPixelBufferRetain(s->last) : NULL; CGImageRef t = words && s->words ? CGImageRetain(s->words) : NULL; CGRect at = s->wordsAt; Facts f = s->facts; video_orientation_t turn = s->turn; os_unfair_lock_unlock(&s->lock); if (!px) { if (t) CGImageRelease(t); return NULL; }
        CGImageRef img = NULL; VTCreateCGImageFromCVPixelBuffer(px, NULL, &img); CGRect clean = CVImageBufferGetCleanRect(px); if (img && (clean.size.width < CGImageGetWidth(img) || clean.size.height < CGImageGetHeight(img))) { CGImageRef c = CGImageCreateWithImageInRect(img, clean); if (c) { CGImageRelease(img); img = c; } } CVPixelBufferRelease(px); if (!img) { if (t) CGImageRelease(t); return NULL; }
        double W = f.width, H = f.height; if (f.sarNum > 0 && f.sarDen > 0) W = W * f.sarNum / f.sarDen; double k = max > 0 && W > max ? max / W : 1; int ow = MAX(2, (int)round(W * k)), oh = MAX(2, (int)round(H * k)); uint8_t *out = malloc((size_t)ow * oh * 4); CGColorSpaceRef cs = CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
        CGContextRef g = CGBitmapContextCreate(out, ow, oh, 8, ow * 4, cs, (CGBitmapInfo)kCGImageAlphaPremultipliedFirst | kCGBitmapByteOrder32Little); CGColorSpaceRelease(cs); CGContextSetInterpolationQuality(g, kCGInterpolationMedium); bool side = ORIENT_IS_SWAP(turn); double iw = side ? oh : ow, ih = side ? ow : oh;
        CGContextSaveGState(g); CGContextTranslateCTM(g, ow / 2.0, oh / 2.0); CGContextConcatCTM(g, Turned(turn)); CGContextDrawImage(g, CGRectMake(-iw / 2, -ih / 2, iw, ih), img); CGContextRestoreGState(g); if (t) { CGContextDrawImage(g, CGRectMake(at.origin.x * ow, oh - (at.origin.y + at.size.height) * oh, at.size.width * ow, at.size.height * oh), t); CGImageRelease(t); }
        CGContextRelease(g); CGImageRelease(img); *w = ow; *h = oh; return out;
    }
}
API void arc_free(void *p) { free(p); }
