// Arctolite Podcasts' sound, media keys and power facts: Apple's AVPlayer (streams and files, 0.5 to 3 times as fast with
// voices keeping their pitch), Now Playing and what macOS says about the battery and the network, behind a small C
// interface (Native.cs). Nothing here polls: the player tells when something changes.
#import <AVFoundation/AVFoundation.h>
#import <AVKit/AVKit.h>
#import <MediaToolbox/MediaToolbox.h>
#import <Accelerate/Accelerate.h>
#import <AppKit/AppKit.h>
#import <MediaPlayer/MediaPlayer.h>
#import <Network/Network.h>
#import <IOKit/ps/IOPowerSources.h>
#define API __attribute__((visibility("default")))

/// What happened to which episode (its number): 1 state (0 paused, 1 waiting for data, 2 playing), 2 ready (its length), 3 played to the end, 4 failed (why), 5 it has a picture (width × 10000 + height), 6 the picture's own window was closed, 7 that window can be seen (1) or not (0). On the main thread.
typedef void (*Told)(int64_t id, int32_t what, double value, const char *text);

@interface ArctolitePodPlayer : NSObject <AVAssetResourceLoaderDelegate, AVPlayerViewPictureInPictureDelegate> { @public Told told; int64_t number; double rate, startAt, jump; int jumps; BOOL want, ready, boost; double *gaps; int gapCount, fw, fh; double saved; BOOL floats, seen; int port; }
@property (copy) NSString *host, *name, *password;
@property (strong) AVPlayer *player; @property (strong) AVPlayerItem *item; @property (strong) AVPlayerItemVideoOutput *frames; @property (strong) id gapWatch; @property (strong) NSWindow *window;
@end

// ───────── voice boost: quiet voices louder, loud ones not (a compressor after a rumble filter), on the sound as it plays ─────────

typedef struct { float level[8], hx[8], hy[8]; float rate; BOOL ok; } Boost; static float lastPeak; // (the checks: the loudest thing that came out)
static void TapInit(MTAudioProcessingTapRef t, void *info, void **store) { *store = calloc(1, sizeof(Boost)); }
static void TapEnd(MTAudioProcessingTapRef t) { free(MTAudioProcessingTapGetStorage(t)); }
static void TapReady(MTAudioProcessingTapRef t, CMItemCount max, const AudioStreamBasicDescription *f) { Boost *b = MTAudioProcessingTapGetStorage(t); memset(b, 0, sizeof *b); b->rate = f->mSampleRate; b->ok = f->mFormatID == kAudioFormatLinearPCM && (f->mFormatFlags & kAudioFormatFlagIsFloat) && f->mBitsPerChannel == 32; }
static void TapRun(MTAudioProcessingTapRef t, CMItemCount n, MTAudioProcessingTapFlags fl, AudioBufferList *io, CMItemCount *got, MTAudioProcessingTapFlags *out)
{
    if (MTAudioProcessingTapGetSourceAudio(t, n, io, out, NULL, got) != noErr) return; Boost *b = MTAudioProcessingTapGetStorage(t); if (!b->ok || b->rate <= 0) return;
    const float up = 1 - expf(-1 / (b->rate * 0.004f)), down = 1 - expf(-1 / (b->rate * 0.18f)), rc = 1 / (2 * (float)M_PI * 85), hp = rc / (rc + 1 / b->rate); float peak = 0; int at = 0;
    for (UInt32 i = 0; i < io->mNumberBuffers; i++)
    {
        AudioBuffer *a = &io->mBuffers[i]; int ch = MAX(1, a->mNumberChannels); float *d = a->mData; long frames = a->mDataByteSize / 4 / ch; if (!d) continue;
        for (int c = 0; c < ch && at < 8; c++, at++) for (long k = 0; k < frames; k++)
        {
            float x = d[k * ch + c], y = hp * (b->hy[at] + x - b->hx[at]); b->hx[at] = x; b->hy[at] = y; float m = fabsf(y); b->level[at] += (m - b->level[at]) * (m > b->level[at] ? up : down);
            float l = b->level[at], g = l > 0.05f ? powf(l / 0.05f, -0.62f) : l > 0.004f ? 1 : l / 0.004f; y *= g * 3.2f; y = y > 0.7f ? 0.7f + 0.29f * tanhf((y - 0.7f) / 0.29f) : y < -0.7f ? -0.7f + 0.29f * tanhf((y + 0.7f) / 0.29f) : y; if (fabsf(y) > peak) peak = fabsf(y); d[k * ch + c] = y;
        }
    }
    lastPeak = fmaxf(peak, lastPeak * 0.98f);
}

@implementation ArctolitePodPlayer
- (instancetype)initWith:(Told)t muted:(BOOL)muted
{
    if (!(self = [super init])) return nil;
    told = t; rate = 1; jump = -1; self.player = [AVPlayer new]; self.player.muted = muted; self.player.allowsExternalPlayback = NO; self.player.preventsDisplaySleepDuringVideoPlayback = NO; // (the app says when the display stays on: it knows whether the picture can be seen)
    [self.player addObserver:self forKeyPath:@"timeControlStatus" options:0 context:NULL];
    return self;
}
- (void)say:(int)what value:(double)v text:(NSString *)s { if (told) told(number, what, v, s.UTF8String); }

- (void)letGo
{
    if (!self.item) return; [self.item removeObserver:self forKeyPath:@"status"]; [self.item removeObserver:self forKeyPath:@"duration"]; [self.item removeObserver:self forKeyPath:@"presentationSize"]; [self.item removeObserver:self forKeyPath:@"tracks"]; [NSNotificationCenter.defaultCenter removeObserver:self name:AVPlayerItemDidPlayToEndTimeNotification object:self.item]; [NSNotificationCenter.defaultCenter removeObserver:self name:AVPlayerItemFailedToPlayToEndTimeNotification object:self.item]; self.item = nil; self.frames = nil; [self gaps:NULL count:0]; [self.player replaceCurrentItemWithPlayerItem:nil];
}
/// The voice boost on or off, on what's playing now (not for live streams in parts: Apple's player has no tracks there).
- (void)mix
{
    AVPlayerItem *i = self.item; if (!i) return; if (!boost) { if (i.audioMix) i.audioMix = nil; return; } if (i.audioMix) return; AVAssetTrack *t = nil; for (AVPlayerItemTrack *x in i.tracks) if ([x.assetTrack.mediaType isEqualToString:AVMediaTypeAudio]) { t = x.assetTrack; break; } if (!t) return;
    MTAudioProcessingTapCallbacks c; memset(&c, 0, sizeof c); c.version = kMTAudioProcessingTapCallbacksVersion_0; c.init = TapInit; c.finalize = TapEnd; c.prepare = TapReady; c.process = TapRun; /* (a constant one here can't be linked: its layout is packed) */ MTAudioProcessingTapRef tap = NULL; if (MTAudioProcessingTapCreate(NULL, &c, kMTAudioProcessingTapCreationFlag_PostEffects, &tap) != noErr || !tap) return;
    AVMutableAudioMixInputParameters *p = [AVMutableAudioMixInputParameters audioMixInputParametersWithTrack:t]; p.audioTapProcessor = tap; CFRelease(tap); AVMutableAudioMix *m = [AVMutableAudioMix audioMix]; m.inputParameters = @[p]; i.audioMix = m;
}
/// Pauses in the talk to jump over: pairs of from and to, in order.
- (void)gaps:(const double *)g count:(int)n
{
    if (self.gapWatch) { [self.player removeTimeObserver:self.gapWatch]; self.gapWatch = nil; } free(gaps); gaps = NULL; gapCount = 0; if (n <= 0 || !g) return;
    gaps = malloc(n * 2 * sizeof(double)); memcpy(gaps, g, n * 2 * sizeof(double)); gapCount = n; NSMutableArray *a = [NSMutableArray arrayWithCapacity:n]; for (int i = 0; i < n; i++) [a addObject:[NSValue valueWithCMTime:CMTimeMakeWithSeconds(g[i * 2], 1000)]];
    __weak ArctolitePodPlayer *me = self; self.gapWatch = [self.player addBoundaryTimeObserverForTimes:a queue:dispatch_get_main_queue() usingBlock:^{ [me gap]; }];
}
- (void)gap
{
    if (!want || !ready || jump >= 0 || startAt > 0) return; double t = CMTimeGetSeconds(self.player.currentTime); int lo = 0, hi = gapCount - 1, f = -1; while (lo <= hi) { int m = (lo + hi) / 2; if (gaps[m * 2] <= t + 0.02) { f = m; lo = m + 1; } else hi = m - 1; }
    if (f < 0 || t > gaps[f * 2 + 1] - 0.15) return; double to = gaps[f * 2 + 1]; saved += to - t; [self.item seekToTime:CMTimeMakeWithSeconds(to, 1000) toleranceBefore:kCMTimeZero toleranceAfter:kCMTimeZero completionHandler:nil];
}
/// The picture in a window of its own, with Apple's controls (picture in picture, full screen, AirPlay).
- (void)watch:(NSString *)title
{
    if (self.window) { [self.window makeKeyAndOrderFront:nil]; return; } CGSize z = self.item.presentationSize; if (z.width < 1) z = CGSizeMake(16, 9); double w = 860, h = w * z.height / z.width; if (h > 640) { h = 640; w = h * z.width / z.height; }
    NSWindow *n = [[NSWindow alloc] initWithContentRect:NSMakeRect(0, 0, w, h) styleMask:NSWindowStyleMaskTitled | NSWindowStyleMaskClosable | NSWindowStyleMaskResizable | NSWindowStyleMaskMiniaturizable backing:NSBackingStoreBuffered defer:NO]; n.title = title; n.releasedWhenClosed = NO; n.contentAspectRatio = NSMakeSize(z.width, z.height); n.collectionBehavior = NSWindowCollectionBehaviorFullScreenPrimary; n.backgroundColor = NSColor.blackColor;
    AVPlayerView *v = [[AVPlayerView alloc] initWithFrame:n.contentView.bounds]; v.autoresizingMask = NSViewWidthSizable | NSViewHeightSizable; v.controlsStyle = AVPlayerViewControlsStyleFloating; v.allowsPictureInPicturePlayback = YES; v.showsFullScreenToggleButton = YES; v.updatesNowPlayingInfoCenter = NO; v.player = self.player; v.pictureInPictureDelegate = self; [n.contentView addSubview:v];
    self.window = n; [NSNotificationCenter.defaultCenter addObserver:self selector:@selector(windowGone:) name:NSWindowWillCloseNotification object:n]; [NSNotificationCenter.defaultCenter addObserver:self selector:@selector(look) name:NSWindowDidChangeOcclusionStateNotification object:n]; [n center]; [n makeKeyAndOrderFront:nil]; [self look];
}
/// Whether the picture in its own window (or floating over the others) can be seen; told when that changes.
- (void)look { BOOL s = self.window && (floats || (self.window.occlusionState & NSWindowOcclusionStateVisible)); if (s == seen) return; seen = s; [self say:7 value:s text:nil]; }
- (void)playerViewWillStartPictureInPicture:(AVPlayerView *)v { floats = YES; [self look]; }
- (void)playerViewDidStopPictureInPicture:(AVPlayerView *)v { floats = NO; [self look]; }
/// A host asks who it is: only the one the name and password are for gets them, and only once.
- (BOOL)resourceLoader:(AVAssetResourceLoader *)l shouldWaitForResponseToAuthenticationChallenge:(NSURLAuthenticationChallenge *)c
{
    NSURLProtectionSpace *s = c.protectionSpace; if (!self.host || c.previousFailureCount > 0 || s.isProxy || ![s.host.lowercaseString isEqualToString:self.host.lowercaseString] || s.port != port || !([s.authenticationMethod isEqualToString:NSURLAuthenticationMethodHTTPBasic] || [s.authenticationMethod isEqualToString:NSURLAuthenticationMethodHTTPDigest])) return NO;
    [c.sender useCredential:[NSURLCredential credentialWithUser:self.name password:self.password persistence:NSURLCredentialPersistenceNone] forAuthenticationChallenge:c]; return YES;
}
- (void)windowGone:(NSNotification *)x { if (x.object != self.window) return; [NSNotificationCenter.defaultCenter removeObserver:self name:NSWindowWillCloseNotification object:self.window]; [NSNotificationCenter.defaultCenter removeObserver:self name:NSWindowDidChangeOcclusionStateNotification object:self.window]; floats = seen = NO; for (NSView *v in self.window.contentView.subviews) if ([v isKindOfClass:AVPlayerView.class]) ((AVPlayerView *)v).player = nil; self.window = nil; [self say:6 value:0 text:nil]; }
- (void)picture { CGSize z = self.item.presentationSize; if (z.width > 1 && z.height > 1) [self say:5 value:round(z.width) * 10000 + round(z.height) text:nil]; }
- (void)open:(NSURL *)url number:(int64_t)n at:(double)at play:(BOOL)play agent:(NSString *)agent
{
    [self.player pause]; [self letGo]; number = n; startAt = at; jump = -1; want = play; ready = NO;
    NSMutableDictionary *o = [NSMutableDictionary dictionary]; if (url.isFileURL) o[AVURLAssetPreferPreciseDurationAndTimingKey] = @YES; // an MP3 with a varying rate would else land in the wrong place
    else if (agent) o[AVURLAssetHTTPUserAgentKey] = agent;
    AVURLAsset *a = [AVURLAsset URLAssetWithURL:url options:o]; if (self.host && !url.isFileURL) [a.resourceLoader setDelegate:self queue:dispatch_get_main_queue()];
    AVPlayerItem *i = [AVPlayerItem playerItemWithAsset:a automaticallyLoadedAssetKeys:@[@"playable", @"duration"]];
    i.audioTimePitchAlgorithm = AVAudioTimePitchAlgorithmTimeDomain; // made for voices: the pitch stays
    self.item = i; [i addObserver:self forKeyPath:@"status" options:0 context:NULL]; [i addObserver:self forKeyPath:@"duration" options:0 context:NULL]; [i addObserver:self forKeyPath:@"presentationSize" options:0 context:NULL]; [i addObserver:self forKeyPath:@"tracks" options:0 context:NULL];
    NSNotificationCenter *c = NSNotificationCenter.defaultCenter; [c addObserver:self selector:@selector(ended:) name:AVPlayerItemDidPlayToEndTimeNotification object:i]; [c addObserver:self selector:@selector(cut:) name:AVPlayerItemFailedToPlayToEndTimeNotification object:i];
    [self.player replaceCurrentItemWithPlayerItem:i];
}
- (void)begin
{
    if (ready) return; ready = YES; double d = CMTimeGetSeconds(self.item.duration); [self say:2 value:isfinite(d) ? d : 0 text:nil];
    if (startAt > 0) { AVPlayerItem *i = self.item; __weak ArctolitePodPlayer *me = self; double at = startAt; [i seekToTime:CMTimeMakeWithSeconds(at, 1000) toleranceBefore:kCMTimeZero toleranceAfter:kCMTimeZero completionHandler:^(BOOL done) { dispatch_async(dispatch_get_main_queue(), ^{ ArctolitePodPlayer *s = me; if (s && s.item == i) { s->startAt = 0; [s go]; } }); }]; }
    else [self go];
}
- (void)go { if (want && ready && startAt <= 0) self.player.rate = rate; }
- (void)fail:(NSError *)e { want = NO; [self.player pause]; NSError *deep = e.userInfo[NSUnderlyingErrorKey]; [self say:4 value:deep ? deep.code : e.code text:e.localizedFailureReason ?: e.localizedDescription ?: @""]; }

- (void)observeValueForKeyPath:(NSString *)key ofObject:(id)o change:(NSDictionary *)ch context:(void *)ctx
{
    // Normally on the main thread already; never act on another.
    if (!NSThread.isMainThread) { dispatch_async(dispatch_get_main_queue(), ^{ [self observeValueForKeyPath:key ofObject:o change:ch context:ctx]; }); return; }
    if (o == self.player) { AVPlayerTimeControlStatus s = self.player.timeControlStatus; [self say:1 value:s == AVPlayerTimeControlStatusPlaying ? 2 : s == AVPlayerTimeControlStatusPaused ? 0 : 1 text:nil]; return; }
    if (o != self.item) return;
    if ([key isEqualToString:@"presentationSize"]) { [self picture]; return; } if ([key isEqualToString:@"tracks"]) { [self mix]; return; }
    if ([key isEqualToString:@"status"]) { if (self.item.status == AVPlayerItemStatusReadyToPlay) [self begin]; else if (self.item.status == AVPlayerItemStatusFailed) [self fail:self.item.error]; }
    else if (ready) { double d = CMTimeGetSeconds(self.item.duration); if (isfinite(d) && d > 0) [self say:2 value:d text:nil]; }
}
- (void)ended:(NSNotification *)n { dispatch_async(dispatch_get_main_queue(), ^{ if (n.object != self.item) return; self->want = NO; [self say:3 value:0 text:nil]; }); }
- (void)cut:(NSNotification *)n { dispatch_async(dispatch_get_main_queue(), ^{ if (n.object == self.item) [self fail:n.userInfo[AVPlayerItemFailedToPlayToEndTimeErrorKey]]; }); }
- (void)close { told = NULL; [self.window close]; [self.player pause]; [self letGo]; [self.player removeObserver:self forKeyPath:@"timeControlStatus"]; self.player = nil; }
@end

#define P(p) ((__bridge ArctolitePodPlayer *)(p))
static NSString *Str(const char *s) { return s ? [NSString stringWithUTF8String:s] ?: @"" : @""; }

API void *pod_new(Told t, int32_t muted) { return (__bridge_retained void *)[[ArctolitePodPlayer alloc] initWith:t muted:muted != 0]; }
API void pod_free(void *p) { ArctolitePodPlayer *s = (__bridge_transfer ArctolitePodPlayer *)p; [s close]; }
/// Opens a file (a path) or an address; 0 when that can't be one.
API int32_t pod_open(void *p, int64_t n, const char *where, int32_t file, double at, int32_t play, const char *agent)
{
    @autoreleasepool { NSURL *u = file ? [NSURL fileURLWithPath:Str(where)] : [NSURL URLWithString:Str(where)]; if (!u || (!file && !([u.scheme.lowercaseString isEqualToString:@"http"] || [u.scheme.lowercaseString isEqualToString:@"https"]))) return 0; [P(p) open:u number:n at:at play:play != 0 agent:agent ? Str(agent) : nil]; return 1; }
}
/// The name and password for what's opened next, and the one host they're for (null: none).
API void pod_login(void *p, const char *host, int32_t port, const char *name, const char *password) { @autoreleasepool { ArctolitePodPlayer *s = P(p); s.host = host ? Str(host) : nil; s->port = port; s.name = Str(name); s.password = Str(password); } }
/// Lets go of the episode, its connection and the Mac's sound output.
API void pod_let_go(void *p) { @autoreleasepool { P(p)->want = NO; [P(p).player pause]; [P(p) letGo]; } }
API void pod_play(void *p) { P(p)->want = YES; [P(p) go]; }
API void pod_pause(void *p) { P(p)->want = NO; [P(p).player pause]; }
API void pod_rate(void *p, double r) { P(p)->rate = r; if (P(p).player.rate != 0) P(p).player.rate = r; }
API void pod_volume(void *p, double v) { P(p).player.volume = v; }
API void pod_seek(void *p, double at)
{
    ArctolitePodPlayer *s = P(p); if (!s.item) return; if (!s->ready || s->startAt > 0) { s->startAt = at > 0 ? at : 0; if (!s->ready) return; }
    s->startAt = 0; s->jump = at; int n = ++s->jumps; __weak ArctolitePodPlayer *me = s; // until it has arrived, the place asked for is the place
    [s.item seekToTime:CMTimeMakeWithSeconds(at, 1000) toleranceBefore:kCMTimeZero toleranceAfter:kCMTimeZero completionHandler:^(BOOL done) { dispatch_async(dispatch_get_main_queue(), ^{ ArctolitePodPlayer *x = me; if (x && x->jumps == n) x->jump = -1; }); }]; [s go];
}
API double pod_position(void *p) { ArctolitePodPlayer *s = P(p); if (!s.item) return 0; if (!s->ready || s->startAt > 0) return s->startAt; if (s->jump >= 0) return s->jump; double t = CMTimeGetSeconds(s.player.currentTime); return isfinite(t) && t > 0 ? t : 0; }
/// The speed it really runs at now, and whether voices keep their pitch (for the checks).
API double pod_running(void *p, int32_t *keeps) { if (keeps) *keeps = [P(p).item.audioTimePitchAlgorithm isEqualToString:AVAudioTimePitchAlgorithmTimeDomain]; return P(p).player.rate; }
API void pod_boost(void *p, int32_t on) { @autoreleasepool { P(p)->boost = on != 0; [P(p) mix]; } }
/// The loudest thing the boost let out lately (for the checks); below 0: it isn't at work.
API double pod_boosted(void *p) { return P(p).item.audioMix ? lastPeak : -1; }
API void pod_gaps(void *p, const double *g, int32_t n) { @autoreleasepool { [P(p) gaps:g count:n]; } }
/// Seconds of silence jumped over since it was last asked.
API double pod_saved(void *p) { double s = P(p)->saved; P(p)->saved = 0; return s; }
API void pod_watch(void *p, const char *title) { @autoreleasepool { [P(p) watch:Str(title)]; } }
API void pod_unwatch(void *p) { @autoreleasepool { [P(p).window close]; } }
/// The newest picture as BGRA in w × h; 0 when there's no new one.
API int32_t pod_frame(void *p, uint8_t *to, int32_t w, int32_t h, int32_t stride)
{
    @autoreleasepool {
        ArctolitePodPlayer *s = P(p); if (!s.item || !s->ready) return 0; NSDictionary *want = @{ (id)kCVPixelBufferPixelFormatTypeKey: @(kCVPixelFormatType_32BGRA), (id)kCVPixelBufferWidthKey: @(w), (id)kCVPixelBufferHeightKey: @(h) };
        if (!s.frames || s->fw != w || s->fh != h) { if (s.frames) [s.item removeOutput:s.frames]; s.frames = [[AVPlayerItemVideoOutput alloc] initWithPixelBufferAttributes:want]; s->fw = w; s->fh = h; [s.item addOutput:s.frames]; }
        CMTime t = [s.frames itemTimeForHostTime:CACurrentMediaTime()]; if (![s.frames hasNewPixelBufferForItemTime:t]) return 0; CVPixelBufferRef b = [s.frames copyPixelBufferForItemTime:t itemTimeForDisplay:NULL]; if (!b) return 0;
        CVPixelBufferLockBaseAddress(b, kCVPixelBufferLock_ReadOnly); size_t bw = CVPixelBufferGetWidth(b), bh = CVPixelBufferGetHeight(b), bs = CVPixelBufferGetBytesPerRow(b); uint8_t *from = CVPixelBufferGetBaseAddress(b); size_t n = MIN((size_t)w, bw) * 4; for (size_t y = 0; y < MIN((size_t)h, bh); y++) memcpy(to + y * stride, from + y * bs, n);
        CVPixelBufferUnlockBaseAddress(b, kCVPixelBufferLock_ReadOnly); CVPixelBufferRelease(b); return 1;
    }
}
API void pod_frames_off(void *p) { ArctolitePodPlayer *s = P(p); if (s.frames) { [s.item removeOutput:s.frames]; s.frames = nil; } }

// ───────── looking into files (not on the main thread) ─────────

/// Finds the pauses in a downloaded episode: at most `most` pairs of from and to (seconds). -1 when it can't be read. Stops early when *stop becomes something else than 0.
API int32_t pod_silences(const char *path, double *out, int32_t most, const int32_t *stop)
{
    @autoreleasepool {
        AVURLAsset *a = [AVURLAsset URLAssetWithURL:[NSURL fileURLWithPath:Str(path)] options:@{ AVURLAssetPreferPreciseDurationAndTimingKey: @YES }]; __block NSArray *ts = nil; dispatch_semaphore_t w = dispatch_semaphore_create(0);
        [a loadTracksWithMediaType:AVMediaTypeAudio completionHandler:^(NSArray<AVAssetTrack *> *t, NSError *e) { ts = t; dispatch_semaphore_signal(w); }]; if (dispatch_semaphore_wait(w, dispatch_time(DISPATCH_TIME_NOW, 30 * NSEC_PER_SEC)) || ts.count == 0) return -1;
        AVAssetReader *r = [AVAssetReader assetReaderWithAsset:a error:nil]; AVAssetReaderAudioMixOutput *o = [AVAssetReaderAudioMixOutput assetReaderAudioMixOutputWithAudioTracks:@[ts[0]] audioSettings:@{ AVFormatIDKey: @(kAudioFormatLinearPCM), AVSampleRateKey: @8000, AVNumberOfChannelsKey: @1, AVLinearPCMBitDepthKey: @16, AVLinearPCMIsFloatKey: @NO, AVLinearPCMIsBigEndianKey: @NO, AVLinearPCMIsNonInterleaved: @NO }];
        o.alwaysCopiesSampleData = NO; if (!r || ![r canAddOutput:o]) return -1; [r addOutput:o]; if (![r startReading]) return -1;
        const int W = 160; NSMutableData *levels = [NSMutableData data]; double sum = 0; int k = 0; CMSampleBufferRef b; // (levels of 20 ms each)
        while ((b = [o copyNextSampleBuffer])) { if (*stop) { CFRelease(b); [r cancelReading]; return -1; } CMBlockBufferRef d = CMSampleBufferGetDataBuffer(b); size_t len = 0; char *p = NULL; if (d && CMBlockBufferGetDataPointer(d, 0, NULL, &len, &p) == noErr) { int16_t *x = (int16_t *)p; for (size_t i = 0; i < len / 2; i++) { sum += (double)x[i] * x[i]; if (++k == W) { float v = sqrt(sum / W); [levels appendBytes:&v length:4]; sum = 0; k = 0; } } } CFRelease(b); }
        if (r.status == AVAssetReaderStatusFailed) return -1; long n = levels.length / 4; const float *l = levels.bytes; if (n < 50) return 0;
        // What counts as silent depends on how loud people talk here.
        float *s = malloc(n * 4); memcpy(s, l, n * 4); vDSP_vsort(s, n, 1); float loud = s[(long)(n * 0.8)]; free(s); float quiet = fminf(260, fmaxf(12, loud * 0.06f)); int32_t found = 0; long from = -1;
        for (long i = 0; i <= n; i++)
        {
            if (i < n && l[i] < quiet) { if (from < 0) from = i; continue; } if (from < 0) continue; double a0 = from * 0.02 + 0.22, b0 = i * 0.02 - 0.16; from = -1; // a little of the pause stays, and nothing is cut off words
            if (b0 - a0 < 0.3 || found >= most) continue; out[found * 2] = a0; out[found * 2 + 1] = i < n ? b0 : b0 - 0.3; found++;
        }
        return found;
    }
}
/// The chapters inside a file (M4A, M4B, MP4): lines of "start<tab>title". The text is to be freed with pod_free_text; NULL: none.
API char *pod_chapters(const char *where, int32_t file, const char *agent)
{
    @autoreleasepool {
        NSURL *u = file ? [NSURL fileURLWithPath:Str(where)] : [NSURL URLWithString:Str(where)]; if (!u) return NULL; AVURLAsset *a = [AVURLAsset URLAssetWithURL:u options:!file && agent ? @{ AVURLAssetHTTPUserAgentKey: Str(agent) } : nil]; __block NSArray<AVTimedMetadataGroup *> *g = nil; dispatch_semaphore_t w = dispatch_semaphore_create(0);
        [a loadChapterMetadataGroupsBestMatchingPreferredLanguages:[NSLocale.preferredLanguages arrayByAddingObject:@"und"] completionHandler:^(NSArray<AVTimedMetadataGroup *> *x, NSError *e) { g = x; dispatch_semaphore_signal(w); }];
        if (dispatch_semaphore_wait(w, dispatch_time(DISPATCH_TIME_NOW, 20 * NSEC_PER_SEC)) || g.count == 0) { [a cancelLoading]; return NULL; } NSMutableString *s = [NSMutableString string];
        for (AVTimedMetadataGroup *c in g) { AVMetadataItem *t = [AVMetadataItem metadataItemsFromArray:c.items filteredByIdentifier:AVMetadataCommonIdentifierTitle].firstObject; dispatch_semaphore_t v = dispatch_semaphore_create(0); __block NSString *name = nil; if (t) { [t loadValuesAsynchronouslyForKeys:@[@"value"] completionHandler:^{ name = t.stringValue; dispatch_semaphore_signal(v); }]; dispatch_semaphore_wait(v, dispatch_time(DISPATCH_TIME_NOW, 3 * NSEC_PER_SEC)); } double at = CMTimeGetSeconds(c.timeRange.start); if (isfinite(at)) [s appendFormat:@"%f\t%@\n", at, [name ?: @"" stringByReplacingOccurrencesOfString:@"\n" withString:@" "]]; }
        return s.length ? strdup(s.UTF8String) : NULL;
    }
}
API void pod_free_text(char *t) { free(t); }

/// The checks have no Apple event loop of their own: hands over what's waiting on the main thread.
API void pod_pump(void) { while (CFRunLoopRunInMode(kCFRunLoopDefaultMode, 0, true) == kCFRunLoopRunHandledSource) { } }

// ───────── Now Playing and the media keys ─────────

/// 0 play, 1 pause, 2 play or pause, 3 forward, 4 back, 5 to a place (seconds). On the main thread.
typedef void (*Pressed)(int32_t what, double value);
static Pressed pressed; static NSMutableDictionary *now; static BOOL any;

API void pod_keys(Pressed f)
{
    @autoreleasepool {
        pressed = f; MPRemoteCommandCenter *c = MPRemoteCommandCenter.sharedCommandCenter; now = [NSMutableDictionary dictionary];
        c.skipForwardCommand.preferredIntervals = @[@30]; c.skipBackwardCommand.preferredIntervals = @[@15];
        NSArray *all = @[@[c.playCommand, @0], @[c.pauseCommand, @1], @[c.stopCommand, @1], @[c.togglePlayPauseCommand, @2], @[c.skipForwardCommand, @3], @[c.nextTrackCommand, @3], @[c.skipBackwardCommand, @4], @[c.previousTrackCommand, @4], @[c.changePlaybackPositionCommand, @5]];
        for (NSArray *a in all) { int what = [a[1] intValue]; [(MPRemoteCommand *)a[0] addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent *e) {
            if (!any) return MPRemoteCommandHandlerStatusNoActionableNowPlayingItem; double v = what == 5 ? ((MPChangePlaybackPositionCommandEvent *)e).positionTime : 0; dispatch_async(dispatch_get_main_queue(), ^{ if (pressed) pressed(what, v); }); return MPRemoteCommandHandlerStatusSuccess; }]; }
    }
}
API void pod_skips(int32_t back, int32_t forward) { @autoreleasepool { MPRemoteCommandCenter *c = MPRemoteCommandCenter.sharedCommandCenter; c.skipForwardCommand.preferredIntervals = @[@(forward)]; c.skipBackwardCommand.preferredIntervals = @[@(back)]; } }
/// What's playing: title, show, author, its picture (a file's bytes; none keeps the one there was when <c>keep</c>).
API void pod_now(const char *title, const char *show, const char *author, const uint8_t *art, int32_t length)
{
    @autoreleasepool {
        [now removeAllObjects]; any = YES; now[MPMediaItemPropertyTitle] = Str(title); now[MPMediaItemPropertyArtist] = Str(show); now[MPMediaItemPropertyAlbumTitle] = Str(author); now[MPNowPlayingInfoPropertyMediaType] = @(MPNowPlayingInfoMediaTypeAudio);
        NSImage *i = art && length > 0 ? [[NSImage alloc] initWithData:[NSData dataWithBytes:art length:length]] : nil;
        if (i) now[MPMediaItemPropertyArtwork] = [[MPMediaItemArtwork alloc] initWithBoundsSize:i.size requestHandler:^NSImage *(CGSize s) { return i; }];
    }
}
/// state: 0 nothing, 1 playing, 2 paused.
API void pod_now_at(int32_t state, double at, double length, double rate)
{
    @autoreleasepool {
        MPNowPlayingInfoCenter *c = MPNowPlayingInfoCenter.defaultCenter; if (state == 0) { any = NO; c.nowPlayingInfo = nil; c.playbackState = MPNowPlayingPlaybackStateStopped; return; } if (!any) return;
        now[MPNowPlayingInfoPropertyElapsedPlaybackTime] = @(at); if (length > 0) now[MPMediaItemPropertyPlaybackDuration] = @(length); now[MPNowPlayingInfoPropertyPlaybackRate] = @(state == 1 ? rate : 0); now[MPNowPlayingInfoPropertyDefaultPlaybackRate] = @1.0;
        c.nowPlayingInfo = now; c.playbackState = state == 1 ? MPNowPlayingPlaybackStatePlaying : MPNowPlayingPlaybackStatePaused;
    }
}

// ───────── the battery and the network ─────────

/// 1: on battery, 2: Low Power Mode, 4: a costly or "Low Data" network (a phone's hotspot), 8: no network. Not on the main thread: waits for macOS' answer (a moment).
API int32_t pod_facts(void)
{
    @autoreleasepool {
        int32_t r = 0; CFTypeRef i = IOPSCopyPowerSourcesInfo(); if (i) { CFStringRef s = IOPSGetProvidingPowerSourceType(i); if (s && CFEqual(s, CFSTR(kIOPMBatteryPowerKey))) r |= 1; CFRelease(i); } if (NSProcessInfo.processInfo.lowPowerModeEnabled) r |= 2;
        __block int32_t net = 0; dispatch_semaphore_t t = dispatch_semaphore_create(0); nw_path_monitor_t m = nw_path_monitor_create(); nw_path_monitor_set_queue(m, dispatch_get_global_queue(QOS_CLASS_UTILITY, 0));
        nw_path_monitor_set_update_handler(m, ^(nw_path_t p) { net = nw_path_get_status(p) == nw_path_status_satisfied ? nw_path_is_expensive(p) || nw_path_is_constrained(p) ? 4 : 0 : 8; dispatch_semaphore_signal(t); });
        nw_path_monitor_start(m); dispatch_semaphore_wait(t, dispatch_time(DISPATCH_TIME_NOW, NSEC_PER_SEC)); nw_path_monitor_cancel(m); return r | net;
    }
}
