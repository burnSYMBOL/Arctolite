// What Arctolite Photos asks of macOS beyond plain pictures: playing and cutting videos, looking at what a picture shows
// (Vision, on this Mac), and reading the lists of Apple's Photos library (PhotoKit; nothing in there is ever changed).
#import <AVFoundation/AVFoundation.h>
#import <AppKit/AppKit.h>
#import <CoreLocation/CoreLocation.h>
#import <Photos/Photos.h>
#import <QuartzCore/QuartzCore.h>
#import <Vision/Vision.h>
#define API __attribute__((visibility("default")))

static NSString *str(const char *s) { return s ? [NSString stringWithUTF8String:s] ?: @"" : @""; }
static char *json(id o) { NSData *d = o ? [NSJSONSerialization dataWithJSONObject:o options:0 error:nil] : nil; if (!d) return NULL; char *c = malloc(d.length + 1); memcpy(c, d.bytes, d.length); c[d.length] = 0; return c; }
API void ph_let_go(void *p) { free(p); }
API void ph_pump(void) { while (CFRunLoopRunInMode(kCFRunLoopDefaultMode, 0, true) == kCFRunLoopRunHandledSource) { } } // the checks' stand-in for the app's own loop

// ───────── playing a video: AVPlayer keeps time and sound, its pictures are fetched as they are due ─────────

@interface PhVideo : NSObject { @public AVPlayer *player; AVPlayerItem *item; AVPlayerItemVideoOutput *out; double length, w, h; float rate; BOOL ready, failed, ended, wants; id over; double seekTo; BOOL seeking; }
@end
@implementation PhVideo
- (void)seek:(double)t { seekTo = t; ended = NO; if (!seeking) [self next]; }
- (void)next // one jump at a time: the newest wins (a dragged handle asks far more often than a video can answer)
{
    double t = seekTo; seeking = YES; [player seekToTime:CMTimeMakeWithSeconds(t, 60000) toleranceBefore:kCMTimeZero toleranceAfter:kCMTimeZero completionHandler:^(BOOL done) { dispatch_async(dispatch_get_main_queue(), ^{ self->seeking = NO; if (self->seekTo != t) [self next]; }); }];
}
@end

API void *ph_video(const char *path, int most, int muted)
{
    PhVideo *v = [PhVideo new]; v->rate = 1; AVURLAsset *a = [AVURLAsset URLAssetWithURL:[NSURL fileURLWithPath:str(path)] options:nil]; __weak PhVideo *weak = v;
    [a loadValuesAsynchronouslyForKeys:@[@"tracks", @"duration", @"playable"] completionHandler:^{ dispatch_async(dispatch_get_main_queue(), ^{
        PhVideo *v = weak; if (!v) return; AVAssetTrack *t = [a statusOfValueForKey:@"tracks" error:nil] == AVKeyValueStatusLoaded ? [a tracksWithMediaType:AVMediaTypeVideo].firstObject : nil; if (!t || !a.playable) { v->failed = YES; return; }
        CGSize s = CGSizeApplyAffineTransform(t.naturalSize, t.preferredTransform); double w = fabs(s.width), h = fabs(s.height), k = MIN(1, most / MAX(1, MAX(w, h))); v->w = MAX(2, round(w * k / 2) * 2); v->h = MAX(2, round(h * k / 2) * 2); v->length = CMTimeGetSeconds(a.duration);
        AVPlayerItem *i = [AVPlayerItem playerItemWithAsset:a]; // the composition turns a clip filmed upright and makes it no bigger than the window
        AVMutableVideoComposition *c = [AVMutableVideoComposition videoCompositionWithPropertiesOfAsset:a]; if (!CGAffineTransformIsIdentity(t.preferredTransform) || k < 1) { double was = MAX(1, c.renderSize.width); double f = v->w / was; if (fabs(f - 1) > 0.001) { AVMutableVideoCompositionInstruction *in = [AVMutableVideoCompositionInstruction videoCompositionInstruction]; in.timeRange = CMTimeRangeMake(kCMTimeZero, a.duration); AVMutableVideoCompositionLayerInstruction *l = [AVMutableVideoCompositionLayerInstruction videoCompositionLayerInstructionWithAssetTrack:t]; CGRect box = CGRectApplyAffineTransform((CGRect){CGPointZero, t.naturalSize}, t.preferredTransform); CGAffineTransform m = CGAffineTransformConcat(t.preferredTransform, CGAffineTransformMakeTranslation(-box.origin.x, -box.origin.y)); [l setTransform:CGAffineTransformConcat(m, CGAffineTransformMakeScale(v->w / box.size.width, v->h / box.size.height)) atTime:kCMTimeZero]; in.layerInstructions = @[l]; c.instructions = @[in]; c.renderSize = CGSizeMake(v->w, v->h); } i.videoComposition = c; }
        v->out = [[AVPlayerItemVideoOutput alloc] initWithPixelBufferAttributes:@{ (id)kCVPixelBufferPixelFormatTypeKey: @(kCVPixelFormatType_32BGRA), (id)kCVPixelBufferWidthKey: @(v->w), (id)kCVPixelBufferHeightKey: @(v->h) }]; [i addOutput:v->out]; v->item = i;
        v->player = [AVPlayer playerWithPlayerItem:i]; v->player.muted = muted != 0; v->player.actionAtItemEnd = AVPlayerActionAtItemEndPause; v->player.preventsDisplaySleepDuringVideoPlayback = YES; i.audioTimePitchAlgorithm = AVAudioTimePitchAlgorithmTimeDomain;
        v->over = [NSNotificationCenter.defaultCenter addObserverForName:AVPlayerItemDidPlayToEndTimeNotification object:i queue:NSOperationQueue.mainQueue usingBlock:^(NSNotification *n) { PhVideo *v = weak; if (v) { v->ended = YES; v->wants = NO; } }]; v->ready = YES; if (v->wants) v->player.rate = v->rate;
    }); }]; return (void *)CFBridgingRetain(v);
}
#define V PhVideo *v = (__bridge PhVideo *)p
API void ph_video_free(void *p) { PhVideo *v = CFBridgingRelease(p); [v->player pause]; if (v->over) [NSNotificationCenter.defaultCenter removeObserver:v->over]; [v->player replaceCurrentItemWithPlayerItem:nil]; }
/// 0: still opening, 1: ready, 2: played to the end, −1: the Mac can't play it.
API int ph_video_state(void *p, double *length, int *w, int *h) { V; *length = isfinite(v->length) ? v->length : 0; *w = (int)v->w; *h = (int)v->h; return v->failed || v->item.status == AVPlayerItemStatusFailed ? -1 : !v->ready || v->item.status != AVPlayerItemStatusReadyToPlay ? 0 : v->ended ? 2 : 1; }
API void ph_video_play(void *p, int on) { V; v->wants = on != 0; if (!v->ready) return; if (on && v->ended) { v->ended = NO; [v seek:0]; } v->player.rate = on ? v->rate : 0; }
API void ph_video_seek(void *p, double t) { V; if (v->ready) [v seek:t]; }
API double ph_video_at(void *p) { V; if (!v->ready) return 0; if (v->seeking) return v->seekTo; double t = CMTimeGetSeconds(v->player.currentTime); return isfinite(t) ? t : 0; }
API void ph_video_sound(void *p, double volume, double rate) { V; v->rate = rate; if (!v->ready) return; v->player.volume = volume; if (v->wants) v->player.rate = rate; }
/// The picture that is due, if it is a new one: 1 and its pixels in to (w × h × 4).
API int ph_video_picture(void *p, uint8_t *to, int w, int h)
{
    V; if (!v->ready) return 0; CMTime t = [v->out itemTimeForHostTime:CACurrentMediaTime()]; if (v->player.rate == 0) t = v->player.currentTime; if (![v->out hasNewPixelBufferForItemTime:t]) return 0; CVPixelBufferRef b = [v->out copyPixelBufferForItemTime:t itemTimeForDisplay:NULL]; if (!b) return 0;
    CVPixelBufferLockBaseAddress(b, 1); int bw = (int)CVPixelBufferGetWidth(b), bh = (int)CVPixelBufferGetHeight(b); size_t row = CVPixelBufferGetBytesPerRow(b); uint8_t *s = CVPixelBufferGetBaseAddress(b); int ok = bw == w && bh == h; if (ok) for (int y = 0; y < h; y++) memcpy(to + (size_t)y * w * 4, s + y * row, (size_t)w * 4); CVPixelBufferUnlockBaseAddress(b, 1); CVPixelBufferRelease(b); return ok;
}

/// Writes a part of a video into a new file, without compressing it again. NULL when it worked, else why not. Not on the main thread.
API char *ph_trim(const char *from, const char *to, double a, double b)
{
    @autoreleasepool
    {
        AVURLAsset *s = [AVURLAsset URLAssetWithURL:[NSURL fileURLWithPath:str(from)] options:@{ AVURLAssetPreferPreciseDurationAndTimingKey: @YES }]; AVAssetExportSession *e = [AVAssetExportSession exportSessionWithAsset:s presetName:AVAssetExportPresetPassthrough]; if (!e) return strdup("This kind of video can't be cut.");
        NSString *x = str(to).pathExtension.lowercaseString; e.outputURL = [NSURL fileURLWithPath:str(to)]; e.outputFileType = [x isEqual:@"mp4"] ? AVFileTypeMPEG4 : [x isEqual:@"m4v"] ? AVFileTypeAppleM4V : AVFileTypeQuickTimeMovie; if (![e.supportedFileTypes containsObject:e.outputFileType]) return strdup("This kind of video can't be cut.");
        e.timeRange = CMTimeRangeFromTimeToTime(CMTimeMakeWithSeconds(a, 60000), CMTimeMakeWithSeconds(b, 60000)); e.metadata = s.metadata; dispatch_semaphore_t done = dispatch_semaphore_create(0); [e exportAsynchronouslyWithCompletionHandler:^{ dispatch_semaphore_signal(done); }]; dispatch_semaphore_wait(done, DISPATCH_TIME_FOREVER);
        return e.status == AVAssetExportSessionStatusCompleted ? NULL : strdup((e.error.localizedDescription ?: @"The part couldn't be written.").UTF8String);
    }
}

/// When and where a video was filmed: {"taken":"2024-…","lat":…,"lon":…,"seconds":…,"w":…,"h":…}.
API char *ph_video_facts(const char *path)
{
    @autoreleasepool
    {
        AVURLAsset *a = [AVURLAsset URLAssetWithURL:[NSURL fileURLWithPath:str(path)] options:nil]; NSMutableDictionary *o = [NSMutableDictionary new]; double len = CMTimeGetSeconds(a.duration); if (isfinite(len)) o[@"seconds"] = @(len); AVAssetTrack *t = [a tracksWithMediaType:AVMediaTypeVideo].firstObject; if (t) { CGSize s = CGSizeApplyAffineTransform(t.naturalSize, t.preferredTransform); o[@"w"] = @((int)fabs(s.width)); o[@"h"] = @((int)fabs(s.height)); }
        NSDate *d = nil; for (AVMetadataItem *i in a.metadata) if ([i.identifier isEqual:AVMetadataIdentifierQuickTimeMetadataCreationDate]) d = i.dateValue; if (!d) d = a.creationDate.dateValue; if (d) o[@"taken"] = @(d.timeIntervalSince1970);
        for (AVMetadataItem *i in a.metadata) if ([i.commonKey isEqual:AVMetadataCommonKeyLocation] && i.stringValue) { NSScanner *s = [NSScanner scannerWithString:i.stringValue]; double la, lo; if ([s scanDouble:&la] && [s scanDouble:&lo] && fabs(la) <= 90 && fabs(lo) <= 180) { o[@"lat"] = @(la); o[@"lon"] = @(lo); } } return json(o);
    }
}

// ───────── a slideshow's music ─────────

static AVAudioPlayer *music;
API int ph_music(const char *path) { [music stop]; music = nil; if (!path) return 1; music = [[AVAudioPlayer alloc] initWithContentsOfURL:[NSURL fileURLWithPath:str(path)] error:nil]; if (!music) return 0; music.numberOfLoops = -1; music.volume = 0; [music play]; [music setVolume:0.8 fadeDuration:1.5]; return 1; }

// ───────── what a picture shows ─────────

/// {"labels":["dog","beach",…],"faces":2,"text":"…"} for upright BGRA pixels; words can be left out (they cost the most).
API char *ph_look(const uint8_t *bgra, int w, int h, int words)
{
    @autoreleasepool
    {
        CGColorSpaceRef cs = CGColorSpaceCreateWithName(kCGColorSpaceSRGB); CGContextRef g = CGBitmapContextCreate((void *)bgra, w, h, 8, (size_t)w * 4, cs, (CGBitmapInfo)kCGImageAlphaPremultipliedFirst | kCGBitmapByteOrder32Little); CGColorSpaceRelease(cs); if (!g) return NULL; CGImageRef i = CGBitmapContextCreateImage(g); CGContextRelease(g);
        VNImageRequestHandler *v = [[VNImageRequestHandler alloc] initWithCGImage:i options:@{}]; CGImageRelease(i); VNClassifyImageRequest *c = [VNClassifyImageRequest new]; VNDetectFaceRectanglesRequest *f = [VNDetectFaceRectanglesRequest new]; NSMutableArray *all = [@[c, f] mutableCopy]; VNRecognizeTextRequest *t = nil; if (words) { t = [VNRecognizeTextRequest new]; t.recognitionLevel = VNRequestTextRecognitionLevelAccurate; t.usesLanguageCorrection = NO; if (@available(macOS 13.0, *)) t.automaticallyDetectsLanguage = YES; [all addObject:t]; }
        NSError *e = nil; if (![v performRequests:all error:&e]) return NULL; NSMutableArray *l = [NSMutableArray new]; for (VNClassificationObservation *o in c.results) if (o.confidence > 0.25 && [o hasMinimumRecall:0.01 forPrecision:0.8]) [l addObject:o.identifier]; NSMutableString *s = [NSMutableString new]; for (VNRecognizedTextObservation *o in t.results) { NSString *x = [o topCandidates:1].firstObject.string; if (x.length > 1 && s.length < 4000) [s appendFormat:@"%@ ", x]; }
        return json(@{ @"labels": l, @"faces": @(f.results.count), @"text": s });
    }
}

// ───────── Apple's Photos library: lists only ─────────

/// 0: not asked yet, 1: allowed (all or some), 2: refused.
API int ph_apple_leave(void) { PHAuthorizationStatus s = [PHPhotoLibrary authorizationStatusForAccessLevel:PHAccessLevelReadWrite]; return s == PHAuthorizationStatusNotDetermined ? 0 : s == PHAuthorizationStatusAuthorized || s == PHAuthorizationStatusLimited ? 1 : 2; }
API void ph_apple_ask(void (*told)(int)) { [PHPhotoLibrary requestAuthorizationForAccessLevel:PHAccessLevelReadWrite handler:^(PHAuthorizationStatus s) { told(s == PHAuthorizationStatusAuthorized || s == PHAuthorizationStatusLimited); }]; }
static NSString *uid(PHAsset *a) { return [a.localIdentifier componentsSeparatedByString:@"/"].firstObject ?: @""; }
/// {"all":[{"id":…,"at":…,"fav":1,"video":1,"w":…,"h":…,"sec":…,"lat":…,"lon":…}],"albums":[{"name":…,"ids":[…]}]}. Not on the main thread.
API char *ph_apple_lists(void)
{
    @autoreleasepool
    {
        if (ph_apple_leave() != 1) return NULL; NSMutableArray *all = [NSMutableArray new], *albums = [NSMutableArray new]; PHFetchOptions *o = [PHFetchOptions new]; o.includeHiddenAssets = NO; PHFetchResult<PHAsset *> *r = [PHAsset fetchAssetsWithOptions:o];
        for (NSUInteger n = 0; n < r.count; n++) @autoreleasepool { PHAsset *a = r[n]; NSMutableDictionary *d = [@{ @"id": uid(a), @"at": @(a.creationDate.timeIntervalSince1970), @"w": @(a.pixelWidth), @"h": @(a.pixelHeight) } mutableCopy]; if (a.favorite) d[@"fav"] = @1; if (a.mediaType == PHAssetMediaTypeVideo) { d[@"video"] = @1; d[@"sec"] = @(a.duration); } if (a.location) { d[@"lat"] = @(a.location.coordinate.latitude); d[@"lon"] = @(a.location.coordinate.longitude); } [all addObject:d]; }
        for (NSNumber *k in @[@(PHAssetCollectionTypeAlbum)]) { PHFetchResult<PHAssetCollection *> *c = [PHAssetCollection fetchAssetCollectionsWithType:k.integerValue subtype:PHAssetCollectionSubtypeAny options:nil]; for (PHAssetCollection *x in c) { PHFetchResult<PHAsset *> *in = [PHAsset fetchAssetsInAssetCollection:x options:o]; NSMutableArray *ids = [NSMutableArray new]; for (PHAsset *a in in) [ids addObject:uid(a)]; if (ids.count) [albums addObject:@{ @"name": x.localizedTitle ?: @"Album", @"ids": ids }]; } }
        return json(@{ @"all": all, @"albums": albums });
    }
}
static PHAsset *asset(const char *id_) { return [PHAsset fetchAssetsWithLocalIdentifiers:@[[str(id_) stringByAppendingString:@"/L0/001"]] options:nil].firstObject; }
/// A JPEG of what is on this Mac of it, however small; never goes online.
API uint8_t *ph_apple_small(const char *id_, int px, int *length)
{
    @autoreleasepool
    {
        PHAsset *a = asset(id_); if (!a) return NULL; PHImageRequestOptions *o = [PHImageRequestOptions new]; o.synchronous = YES; o.networkAccessAllowed = NO; o.deliveryMode = PHImageRequestOptionsDeliveryModeHighQualityFormat; o.resizeMode = PHImageRequestOptionsResizeModeFast; __block NSImage *i = nil;
        [PHImageManager.defaultManager requestImageForAsset:a targetSize:CGSizeMake(px, px) contentMode:PHImageContentModeAspectFill options:o resultHandler:^(NSImage *r, NSDictionary *info) { i = r; }]; CGImageRef c = [i CGImageForProposedRect:NULL context:nil hints:nil]; if (!c) return NULL;
        NSData *d = [[[NSBitmapImageRep alloc] initWithCGImage:c] representationUsingType:NSBitmapImageFileTypeJPEG properties:@{ NSImageCompressionFactor: @0.85 }]; if (!d) return NULL; uint8_t *b = malloc(d.length); memcpy(b, d.bytes, d.length); *length = (int)d.length; return b;
    }
}
/// Gets the original (from iCloud when it isn't here) into a file of ours. 1 when it worked. Waits; not on the main thread.
API int ph_apple_fetch(const char *id_, const char *folder, char *name, int room)
{
    @autoreleasepool
    {
        PHAsset *a = asset(id_); if (!a) return 0; PHAssetResource *best = nil; for (PHAssetResource *r in [PHAssetResource assetResourcesForAsset:a]) { BOOL whole = r.type == PHAssetResourceTypeFullSizePhoto || r.type == PHAssetResourceTypeFullSizeVideo, plain = r.type == PHAssetResourceTypePhoto || r.type == PHAssetResourceTypeVideo; if (whole || (plain && !best)) best = r; } if (!best) return 0;
        NSString *n = [NSString stringWithFormat:@"%@.%@", str(id_), best.originalFilename.pathExtension.length ? best.originalFilename.pathExtension : @"jpg"]; NSURL *to = [NSURL fileURLWithPath:[str(folder) stringByAppendingPathComponent:n]]; [NSFileManager.defaultManager removeItemAtURL:to error:nil]; PHAssetResourceRequestOptions *o = [PHAssetResourceRequestOptions new]; o.networkAccessAllowed = YES; __block BOOL ok = NO; dispatch_semaphore_t s = dispatch_semaphore_create(0);
        [PHAssetResourceManager.defaultManager writeDataForAssetResource:best toFile:to options:o completionHandler:^(NSError *e) { ok = e == nil; dispatch_semaphore_signal(s); }]; dispatch_semaphore_wait(s, DISPATCH_TIME_FOREVER); if (ok) strlcpy(name, n.UTF8String, room); return ok;
    }
}

// ───────── when and where, for thousands of files ─────────

/// The picture's own note of when it was taken ("2023:07:14 18:30:05", as the clock said there) and where. 0: can't be read, 1: read, 2: with a place.
API int ph_photo_facts(const char *path, char *taken, int room, double *lat, double *lon, int *w, int *h)
{
    @autoreleasepool
    {
        taken[0] = 0; CGImageSourceRef s = CGImageSourceCreateWithURL((__bridge CFURLRef)[NSURL fileURLWithPath:str(path)], (__bridge CFDictionaryRef)@{ (id)kCGImageSourceShouldCache: @NO }); if (!s) return 0; NSDictionary *p = CFBridgingRelease(CGImageSourceCopyPropertiesAtIndex(s, 0, NULL)); CFRelease(s); if (!p) return 0;
        *w = [p[(id)kCGImagePropertyPixelWidth] intValue]; *h = [p[(id)kCGImagePropertyPixelHeight] intValue]; if ([p[(id)kCGImagePropertyOrientation] intValue] >= 5) { int t = *w; *w = *h; *h = t; } NSDictionary *e = p[(id)kCGImagePropertyExifDictionary], *g = p[(id)kCGImagePropertyGPSDictionary];
        id t = e[(id)kCGImagePropertyExifDateTimeOriginal] ?: e[(id)kCGImagePropertyExifDateTimeDigitized] ?: p[(id)kCGImagePropertyTIFFDictionary][(id)kCGImagePropertyTIFFDateTime]; if ([t isKindOfClass:NSString.class]) strlcpy(taken, [t UTF8String], room);
        NSNumber *a = g[(id)kCGImagePropertyGPSLatitude], *o = g[(id)kCGImagePropertyGPSLongitude]; if (!a || !o) return 1; *lat = a.doubleValue * ([g[(id)kCGImagePropertyGPSLatitudeRef] isEqual:@"S"] ? -1 : 1); *lon = o.doubleValue * ([g[(id)kCGImagePropertyGPSLongitudeRef] isEqual:@"W"] ? -1 : 1); return 2;
    }
}
