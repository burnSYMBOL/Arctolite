// Arctolite Camera's own library: the camera through AVFoundation (its picture in a layer under the app's window), photos,
// videos with sound, and codes read by Apple's Vision. A plain C interface (Native.cs has the other side).
// The camera works only between cam_start and cam_stop, the microphone only while a video is recorded: that's when their
// lights are on. A picture and a made-up tone can stand in for both (the checks), going the same way as the real ones.
#import <AVFoundation/AVFoundation.h>
#import <AppKit/AppKit.h>
#import <CoreImage/CoreImage.h>
#import <Vision/Vision.h>
#include <sys/mount.h>
#define API __attribute__((visibility("default")))

enum { Started = 1, Failed, PhotoDone, PhotoFailed, RecBegan, RecEnded, Code, Frame, Cameras, Stopped };
typedef void (*Told)(long tag, int what, double a, double b, const char *text);

@interface ArctoliteCameraView : NSView @end
@implementation ArctoliteCameraView
- (NSView *)hitTest:(NSPoint)p { return nil; } // the app's own view above gets every click
@end

@interface ArctoliteCamera : NSObject <AVCaptureVideoDataOutputSampleBufferDelegate, AVCaptureAudioDataOutputSampleBufferDelegate, AVCapturePhotoCaptureDelegate> { @public
    long tag; Told told; double zoom; BOOL scanning, scanBusy, mute, looking; CFAbsoluteTime scanned; CVPixelBufferRef last, still, shown; int fw, fh;
    // how it looks: an effect (0 none), left and right swapped on screen, and where the biggest face is (parts of the picture, from its bottom left)
    int effect; BOOL mirrored, faceBusy; CGPoint face; CFAbsoluteTime faceAt; CVPixelBufferPoolRef pool; int pw, ph;
    // a photo that's wanted
    NSString *photoTo; BOOL photoHeic, photoMirror, photoQuick; int photoAt;
    // a video being written
    CMTime recFirst, recLast; CFAbsoluteTime diskLooked; int64_t toneAt; int recN; BOOL recMirror; int threw; }
@property dispatch_queue_t q, micQ, scanQ; @property AVCaptureSession *session, *mic; @property AVCaptureDevice *device; @property AVCaptureVideoDataOutput *frames; @property AVCapturePhotoOutput *photos;
@property ArctoliteCameraView *view; @property CALayer *pic; @property AVCaptureVideoPreviewLayer *preview; @property AVSampleBufferDisplayLayer *drawn; @property CIContext *ci; @property NSString *micId; @property CIImage *behind; @property dispatch_source_t tick;
@property AVAssetWriter *writer; @property AVAssetWriterInput *vin, *ain; @property AVAssetWriterInputPixelBufferAdaptor *adaptor; @property id<NSObject> awake; @property NSMutableArray *watch;
@end

static NSArray<AVCaptureDevice *> *devices(void)
{
    NSMutableArray *kinds = [@[AVCaptureDeviceTypeBuiltInWideAngleCamera] mutableCopy];
    if (@available(macOS 14.0, *)) [kinds addObjectsFromArray:@[AVCaptureDeviceTypeContinuityCamera, AVCaptureDeviceTypeExternal]];
    else {
        #pragma clang diagnostic push
        #pragma clang diagnostic ignored "-Wdeprecated-declarations"
        [kinds addObject:AVCaptureDeviceTypeExternalUnknown];
        #pragma clang diagnostic pop
    }
    [kinds addObject:AVCaptureDeviceTypeDeskViewCamera];
    return [AVCaptureDeviceDiscoverySession discoverySessionWithDeviceTypes:kinds mediaType:AVMediaTypeVideo position:AVCaptureDevicePositionUnspecified].devices;
}
static double freeMB(NSString *path) { struct statfs s; return statfs(path.stringByDeletingLastPathComponent.fileSystemRepresentation, &s) ? 1e9 : (double)s.f_bavail * s.f_bsize / 1e6; }
static CMTime now(void) { return CMClockGetTime(CMClockGetHostTimeClock()); }

@implementation ArctoliteCamera
- (void)tell:(int)what :(double)a :(double)b :(NSString *)t { told(tag, what, a, b, (t ?: @"").UTF8String); }

// ───────── starting and stopping (on q) ─────────
- (void)start:(NSString *)uid stand:(NSString *)stand mirror:(BOOL)mirror
{
    [self stop];
    if (stand.length) {
        if (![self stand:stand]) { [self tell:Failed :0 :0 :@"failed\tThe stand-in picture can't be read."]; return; }
        fw = (int)CVPixelBufferGetWidth(still); fh = (int)CVPixelBufferGetHeight(still); self.tick = dispatch_source_create(DISPATCH_SOURCE_TYPE_TIMER, 0, 0, self.q); dispatch_source_set_timer(self.tick, DISPATCH_TIME_NOW, NSEC_PER_SEC / 30, NSEC_PER_MSEC);
        __weak ArctoliteCamera *me = self; dispatch_source_set_event_handler(self.tick, ^{ ArctoliteCamera *s = me; if (!s || !s->still) return; [s tone]; [s take:s->still at:now()]; }); dispatch_resume(self.tick); mirrored = mirror; [self look]; [self tell:Started :fw :fh :@""]; return;
    }
    AVCaptureDevice *d = nil; for (AVCaptureDevice *c in devices()) if ([c.uniqueID isEqualToString:uid]) d = c; if (!d) { [self tell:Failed :0 :0 :@"none\tThe camera was disconnected."]; return; }
    NSError *e = nil; AVCaptureDeviceInput *in = [AVCaptureDeviceInput deviceInputWithDevice:d error:&e]; if (!in) { [self tell:Failed :0 :0 :[NSString stringWithFormat:@"%@\t%@", e.code == AVErrorApplicationIsNotAuthorizedToUseDevice ? @"denied" : e.code == AVErrorDeviceInUseByAnotherApplication || e.code == AVErrorDeviceAlreadyUsedByAnotherSession ? @"busy" : @"failed", e.localizedDescription]]; return; }
    AVCaptureSession *s = [AVCaptureSession new]; [s beginConfiguration]; if ([s canSetSessionPreset:AVCaptureSessionPresetHigh]) s.sessionPreset = AVCaptureSessionPresetHigh; if (![s canAddInput:in]) { [s commitConfiguration]; [self tell:Failed :0 :0 :@"failed\tThis camera can't be used."]; return; } [s addInput:in];
    AVCaptureVideoDataOutput *o = [AVCaptureVideoDataOutput new]; o.videoSettings = @{ (id)kCVPixelBufferPixelFormatTypeKey: @(kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange) }; o.alwaysDiscardsLateVideoFrames = YES; [o setSampleBufferDelegate:self queue:self.q]; if ([s canAddOutput:o]) [s addOutput:o];
    AVCapturePhotoOutput *p = [AVCapturePhotoOutput new]; if ([s canAddOutput:p]) [s addOutput:p]; else p = nil; [s commitConfiguration];
    CMVideoDimensions best = {0, 0}; for (NSValue *v in d.activeFormat.supportedMaxPhotoDimensions) { CMVideoDimensions m = v.CMVideoDimensionsValue; if ((int64_t)m.width * m.height > (int64_t)best.width * best.height) best = m; } if (p && best.width) p.maxPhotoDimensions = best;
    self.session = s; self.device = d; self.frames = o; self.photos = p; mirrored = mirror; [self frameNeed];
    __weak ArctoliteCamera *me = self; NSNotificationCenter *n = NSNotificationCenter.defaultCenter; self.watch = [NSMutableArray array];
    [self.watch addObject:[n addObserverForName:AVCaptureSessionRuntimeErrorNotification object:s queue:nil usingBlock:^(NSNotification *x) { NSError *er = x.userInfo[AVCaptureSessionErrorKey]; [me lost:s why:er.localizedDescription ?: @""]; }]];
    [self.watch addObject:[n addObserverForName:AVCaptureDeviceWasDisconnectedNotification object:d queue:nil usingBlock:^(NSNotification *x) { [me lost:s why:@"It was disconnected."]; }]];
    NSString *no = [self run:s]; if (no) { [self stop]; [self tell:Failed :0 :0 :[@"busy\t" stringByAppendingString:no]]; return; }
    CMVideoDimensions m = CMVideoFormatDescriptionGetDimensions(d.activeFormat.formatDescription); fw = m.width; fh = m.height; [self tell:Started :fw :fh :d.hasTorch ? @"torch" : @""];
}
// Everything that changes the session happens here, on q: also making its layer, its mirroring and letting it go. A layer that
// joins the session on the main thread while it starts here ends the app (NSFastEnumerationMutation in startRunning). The main thread
// only puts the finished layer where it's seen.
/// Gives the session its layer and starts it. Nil: it runs; else why not.
- (NSString *)run:(AVCaptureSession *)s
{
    @try {
        if (self.pic) {
            [CATransaction begin]; [CATransaction setDisableActions:YES]; AVCaptureVideoPreviewLayer *l = [AVCaptureVideoPreviewLayer layerWithSession:s]; l.videoGravity = AVLayerVideoGravityResize; self.preview = l; [self turn]; [CATransaction commit];
            dispatch_async(dispatch_get_main_queue(), ^{ if (!self.pic || self.preview != l) return; [CATransaction begin]; [CATransaction setDisableActions:YES]; [self.pic insertSublayer:l atIndex:0]; [CATransaction commit]; [self lay]; });
        }
        [s startRunning]; return s.running ? nil : @"The camera didn't start.";
    }
    @catch (NSException *x) { threw++; NSLog(@"camera: %@ %@", x.name, x.reason); return @"The camera didn't start."; }
}
/// Left and right swapped in the live picture, or not.
- (void)turn { AVCaptureConnection *l = self.preview.connection; if (!l.supportsVideoMirroring) return; if (l.automaticallyAdjustsVideoMirroring) l.automaticallyAdjustsVideoMirroring = NO; if (l.videoMirrored != mirrored) l.videoMirrored = mirrored; }
/// Stops the session and takes its layer from it.
- (void)end:(AVCaptureSession *)s
{
    AVCaptureVideoPreviewLayer *l = self.preview; self.preview = nil;
    @try { [s stopRunning]; for (AVCaptureInput *i in s.inputs.copy) [s removeInput:i]; if (l) { [CATransaction begin]; [CATransaction setDisableActions:YES]; l.session = nil; [CATransaction commit]; } } @catch (NSException *x) { threw++; NSLog(@"camera: %@ %@", x.name, x.reason); }
    dispatch_async(dispatch_get_main_queue(), ^{ [l removeFromSuperlayer]; [self.drawn flushAndRemoveImage]; });
}
- (void)lost:(AVCaptureSession *)s why:(NSString *)why { dispatch_async(self.q, ^{ if (self.session != s) return; [self stop]; [self tell:Failed :1 :0 :[@"failed\t" stringByAppendingString:why]]; }); }
- (void)stop
{
    [self endRecording:@""]; if (photoTo) { photoTo = nil; [self tell:PhotoFailed :0 :0 :@"The camera stopped."]; }
    for (id w in self.watch) [NSNotificationCenter.defaultCenter removeObserver:w]; self.watch = nil; if (self.tick) { dispatch_source_cancel(self.tick); self.tick = nil; }
    AVCaptureSession *s = self.session; self.session = nil; self.device = nil; self.frames = nil; self.photos = nil; [self end:s];
    if (last) CVPixelBufferRelease(last); last = NULL; if (shown) CVPixelBufferRelease(shown); shown = NULL; face = CGPointMake(0.5, 0.5); if (still) CVPixelBufferRelease(still); still = NULL; scanning = NO;
}
/// The picture only comes through here (which costs work) while something needs it: a video, codes, a photo from it.
- (void)frameNeed { [self.frames connectionWithMediaType:AVMediaTypeVideo].enabled = self.writer != nil || scanning || looking || effect || photoTo != nil; }
/// The layers' places (on the main thread; nothing of the session is touched).
- (void)lay { CALayer *p = self.pic; double w = p.bounds.size.width, h = p.bounds.size.height; [CATransaction begin]; [CATransaction setDisableActions:YES]; self.preview.frame = CGRectMake(w / 2 - w * zoom / 2, h / 2 - h * zoom / 2, w * zoom, h * zoom); self.preview.hidden = effect != 0;
    self.drawn.hidden = !effect && !self.tick; self.drawn.bounds = CGRectMake(0, 0, w * zoom, h * zoom); self.drawn.position = CGPointMake(w / 2, h / 2); self.drawn.affineTransform = CGAffineTransformMakeScale(mirrored ? -1 : 1, 1); [CATransaction commit]; }
/// Tells the layers about a new effect or mirroring (from q).
- (void)look { [self frameNeed]; [self turn]; dispatch_async(dispatch_get_main_queue(), ^{ if (self.pic) [self lay]; }); }

// ───────── effects ─────────
static CIFilter *filter(NSString *name, CIImage *i, NSDictionary *v) { CIFilter *f = [CIFilter filterWithName:name]; [f setDefaults]; [f setValue:i forKey:kCIInputImageKey]; for (NSString *k in v) [f setValue:v[k] forKey:k]; return f; }
static CIImage *fill(CIImage *i, CGRect r) { CGRect e = i.extent; double k = MAX(r.size.width / e.size.width, r.size.height / e.size.height); i = [i imageByApplyingTransform:CGAffineTransformMakeScale(k, k)]; e = i.extent; return [[i imageByApplyingTransform:CGAffineTransformMakeTranslation(r.origin.x + (r.size.width - e.size.width) / 2 - e.origin.x, r.origin.y + (r.size.height - e.size.height) / 2 - e.origin.y)] imageByCroppingToRect:r]; }
/// Where people are in the picture, white on black, as big as it (Vision, on this Mac); nil when it can't tell.
static CIImage *people(CIImage *i, CIContext *ci, BOOL best) API_AVAILABLE(macos(12.0))
{
    VNGeneratePersonSegmentationRequest *q = [VNGeneratePersonSegmentationRequest new]; q.qualityLevel = best ? VNGeneratePersonSegmentationRequestQualityLevelAccurate : VNGeneratePersonSegmentationRequestQualityLevelBalanced; q.outputPixelFormat = kCVPixelFormatType_OneComponent8; CGRect e = i.extent;
    if (![[[VNImageRequestHandler alloc] initWithCIImage:i options:@{ VNImageOptionCIContext: ci }] performRequests:@[q] error:nil] || !q.results.count) return nil; CIImage *m = [CIImage imageWithCVPixelBuffer:q.results.firstObject.pixelBuffer]; m = [m imageByApplyingTransform:CGAffineTransformMakeScale(e.size.width / m.extent.size.width, e.size.height / m.extent.size.height)]; return [m imageByApplyingTransform:CGAffineTransformMakeTranslation(e.origin.x, e.origin.y)];
}
/// The picture with an effect (the numbers are CameraEffects' in the app). The same for the live picture, photos and videos, whatever their size.
- (CIImage *)dress:(CIImage *)i effect:(int)n best:(BOOL)best
{
    if (!n) return i; CGRect r = i.extent; double w = r.size.width, h = r.size.height, s = MIN(w, h); CIImage *o = nil, *wide = [i imageByClampingToExtent]; CIVector *mid = [CIVector vectorWithX:r.origin.x + w * face.x Y:r.origin.y + h * face.y], *centre = [CIVector vectorWithX:CGRectGetMidX(r) Y:CGRectGetMidY(r)]; NSString *C = kCIInputCenterKey, *R = kCIInputRadiusKey, *S = kCIInputScaleKey;
    switch (n)
    {
        case 1: o = filter(@"CIPhotoEffectMono", i, nil).outputImage; break;
        case 2: o = filter(@"CIPhotoEffectNoir", i, nil).outputImage; break;
        case 3: o = filter(@"CISepiaTone", i, @{ kCIInputIntensityKey: @0.9 }).outputImage; break;
        case 4: o = filter(@"CIPhotoEffectChrome", i, nil).outputImage; break;
        case 5: o = filter(@"CIPhotoEffectInstant", i, nil).outputImage; break;
        case 6: o = filter(@"CITemperatureAndTint", i, @{ @"inputNeutral": [CIVector vectorWithX:6500 Y:0], @"inputTargetNeutral": [CIVector vectorWithX:4700 Y:0] }).outputImage; break;
        case 7: o = filter(@"CITemperatureAndTint", i, @{ @"inputNeutral": [CIVector vectorWithX:6500 Y:0], @"inputTargetNeutral": [CIVector vectorWithX:9500 Y:0] }).outputImage; break;
        case 8: o = filter(@"CIBloom", wide, @{ R: @(s / 40), kCIInputIntensityKey: @0.9 }).outputImage; break;
        case 9: o = filter(@"CIComicEffect", i, nil).outputImage; break;
        case 10: { CIImage *line = filter(@"CILineOverlay", i, @{ @"inputNRNoiseLevel": @0.07, @"inputNRSharpness": @0.71, @"inputEdgeIntensity": @1, @"inputThreshold": @0.1, kCIInputContrastKey: @50 }).outputImage; o = [line imageByCompositingOverImage:[[CIImage imageWithColor:[CIColor colorWithRed:0.98 green:0.97 blue:0.94]] imageByCroppingToRect:r]]; break; }
        case 11: o = filter(@"CIColorPosterize", filter(@"CIColorControls", i, @{ kCIInputSaturationKey: @2.2, kCIInputContrastKey: @1.15 }).outputImage, @{ @"inputLevels": @4 }).outputImage; break;
        case 12: o = filter(@"CIThermal", i, nil).outputImage; break;
        case 13: o = filter(@"CIXRay", i, nil).outputImage; break;
        case 14: o = filter(@"CIColorInvert", i, nil).outputImage; break;
        case 20: o = filter(@"CIBumpDistortion", wide, @{ C: mid, R: @(s * 0.42), S: @0.75 }).outputImage; break;
        case 21: o = filter(@"CIBumpDistortion", wide, @{ C: mid, R: @(s * 0.45), S: @-0.8 }).outputImage; break;
        case 22: o = filter(@"CITwirlDistortion", wide, @{ C: mid, R: @(s * 0.5), kCIInputAngleKey: @2.6 }).outputImage; break;
        case 23: o = filter(@"CIPinchDistortion", wide, @{ C: mid, R: @(s * 0.6), S: @0.6 }).outputImage; break;
        case 24: { CIImage *l = [i imageByCroppingToRect:CGRectMake(r.origin.x, r.origin.y, w / 2, h)]; o = [l imageByCompositingOverImage:[l imageByApplyingTransform:CGAffineTransformMake(-1, 0, 0, 1, 2 * CGRectGetMidX(r), 0)]]; break; }
        case 25: o = filter(@"CILightTunnel", wide, @{ C: mid, R: @(s * 0.24), @"inputRotation": @1.2 }).outputImage; break;
        case 26: o = filter(@"CIBumpDistortion", wide, @{ C: centre, R: @(s * 0.95), S: @0.55 }).outputImage; break;
        case 27: o = filter(@"CIBumpDistortionLinear", wide, @{ C: mid, R: @(s * 0.6), S: @0.7, kCIInputAngleKey: @0 }).outputImage; break;
        case 28: o = filter(@"CIKaleidoscope", wide, @{ C: centre, @"inputCount": @8, kCIInputAngleKey: @0.3 }).outputImage; break;
        case 29: o = filter(@"CIPixellate", wide, @{ C: centre, S: @(MAX(4, s / 45)) }).outputImage; break;
        case 30: o = filter(@"CICMYKHalftone", wide, @{ C: centre, kCIInputWidthKey: @(MAX(4, s / 90)) }).outputImage; break;
        case 40: case 41: if (@available(macOS 12.0, *)) { CIImage *mask = people(i, self.ci, best), *back = n == 41 && self.behind ? fill(self.behind, r) : [filter(@"CIGaussianBlur", wide, @{ R: @(s / 38) }).outputImage imageByCroppingToRect:r]; o = !mask ? nil : filter(@"CIBlendWithMask", i, @{ kCIInputBackgroundImageKey: back, kCIInputMaskImageKey: mask }).outputImage; } break;
    }
    return o ? [o imageByCroppingToRect:r] : i;
}
/// The biggest face, looked for a few times a second: the funny effects sit on it.
- (void)findFace:(CVPixelBufferRef)px
{
    if (effect < 20 || effect > 27 || faceBusy || CFAbsoluteTimeGetCurrent() - faceAt < 0.12) return; faceBusy = YES; faceAt = CFAbsoluteTimeGetCurrent(); CVPixelBufferRetain(px);
    dispatch_async(self.scanQ, ^{ @autoreleasepool { VNDetectFaceRectanglesRequest *f = [VNDetectFaceRectanglesRequest new]; [[[VNImageRequestHandler alloc] initWithCVPixelBuffer:px options:@{}] performRequests:@[f] error:nil]; CVPixelBufferRelease(px); CGRect best = CGRectZero; for (VNFaceObservation *o in f.results) if (o.boundingBox.size.width > best.size.width) best = o.boundingBox; CGPoint to = best.size.width > 0 ? CGPointMake(CGRectGetMidX(best), CGRectGetMidY(best)) : CGPointMake(0.5, 0.5);
        dispatch_async(self.q, ^{ self->faceBusy = NO; self->face = CGPointMake(self->face.x + (to.x - self->face.x) * 0.5, self->face.y + (to.y - self->face.y) * 0.5); }); } });
}
/// The frame as it's to be seen: itself, or a new one with the effect. The caller lets go of it.
- (CVPixelBufferRef)dressed:(CVPixelBufferRef)px CF_RETURNS_RETAINED
{
    if (!effect) return CVPixelBufferRetain(px); int w = (int)CVPixelBufferGetWidth(px), h = (int)CVPixelBufferGetHeight(px);
    if (!pool || pw != w || ph != h) { if (pool) CVPixelBufferPoolRelease(pool); pool = NULL; pw = w; ph = h; CVPixelBufferPoolCreate(NULL, NULL, (__bridge CFDictionaryRef)@{ (id)kCVPixelBufferPixelFormatTypeKey: @(kCVPixelFormatType_32BGRA), (id)kCVPixelBufferWidthKey: @(w), (id)kCVPixelBufferHeightKey: @(h), (id)kCVPixelBufferIOSurfacePropertiesKey: @{}, (id)kCVPixelBufferMetalCompatibilityKey: @YES }, &pool); }
    CVPixelBufferRef n = NULL; if (!pool || CVPixelBufferPoolCreatePixelBuffer(NULL, pool, &n) != 0) return CVPixelBufferRetain(px); [self findFace:px]; CGColorSpaceRef cs = CGColorSpaceCreateWithName(kCGColorSpaceSRGB); [self.ci render:[self dress:[CIImage imageWithCVPixelBuffer:px] effect:effect best:NO] toCVPixelBuffer:n bounds:CGRectMake(0, 0, w, h) colorSpace:cs]; CVBufferSetAttachment(n, kCVImageBufferCGColorSpaceKey, cs, kCVAttachmentMode_ShouldPropagate); CGColorSpaceRelease(cs); return n;
}
/// Puts a frame on screen, in the layer over macOS' own.
- (void)draw:(CVPixelBufferRef)px
{
    AVSampleBufferDisplayLayer *l = self.drawn; if (!l) return; CMVideoFormatDescriptionRef f = NULL; if (CMVideoFormatDescriptionCreateForImageBuffer(NULL, px, &f) != 0) return; CMSampleTimingInfo at = { kCMTimeInvalid, now(), kCMTimeInvalid }; CMSampleBufferRef b = NULL; CMSampleBufferCreateReadyWithImageBuffer(NULL, px, f, &at, &b); CFRelease(f); if (!b) return;
    CFArrayRef a = CMSampleBufferGetSampleAttachmentsArray(b, true); CFDictionarySetValue((CFMutableDictionaryRef)CFArrayGetValueAtIndex(a, 0), kCMSampleAttachmentKey_DisplayImmediately, kCFBooleanTrue);
    #pragma clang diagnostic push
    #pragma clang diagnostic ignored "-Wdeprecated-declarations"
    if (l.status == AVQueuedSampleBufferRenderingStatusFailed) [l flush]; if (l.readyForMoreMediaData) [l enqueueSampleBuffer:b];
    #pragma clang diagnostic pop
    CFRelease(b);
}

// ───────── every frame (on q) ─────────
- (void)captureOutput:(AVCaptureOutput *)o didOutputSampleBuffer:(CMSampleBufferRef)b fromConnection:(AVCaptureConnection *)c
{
    AVCaptureSession *s = o == self.frames ? self.session : self.mic; if (!s) return; CMClockRef clock = NULL; if (@available(macOS 12.3, *)) clock = s.synchronizationClock; CMTime t = CMSampleBufferGetPresentationTimeStamp(b); if (clock) t = CMSyncConvertTime(t, clock, CMClockGetHostTimeClock());
    if (o == self.frames) { CVPixelBufferRef px = CMSampleBufferGetImageBuffer(b); if (px) [self take:px at:t]; return; }
    CMSampleTimingInfo at = { CMSampleBufferGetDuration(b), t, kCMTimeInvalid }; if (CMSampleBufferGetNumSamples(b) > 0) at.duration = CMTimeMake(1, 48000); CMSampleBufferRef moved = NULL; if (CMSampleBufferCreateCopyWithNewTiming(NULL, b, 1, &at, &moved) == 0) { [self sound:moved]; CFRelease(moved); }
}
- (void)take:(CVPixelBufferRef)px at:(CMTime)t
{
    @autoreleasepool {
        CVPixelBufferRetain(px); if (last) CVPixelBufferRelease(last); last = px; CVPixelBufferRef now_ = [self dressed:px]; if (shown) CVPixelBufferRelease(shown); shown = now_; if (effect || self.tick) [self draw:shown]; if (self.tick) [self tell:Frame :0 :0 :nil];
        if (photoTo) [self save:[CIImage imageWithCVPixelBuffer:px]];
        if (self.writer) [self film:shown at:t];
        if (scanning && !scanBusy && CFAbsoluteTimeGetCurrent() - scanned > 0.25) { scanBusy = YES; scanned = CFAbsoluteTimeGetCurrent(); CVPixelBufferRetain(px); dispatch_async(self.scanQ, ^{ NSString *r = [ArctoliteCamera read:px]; CVPixelBufferRelease(px); dispatch_async(self.q, ^{ self->scanBusy = NO; if (self->scanning) [self tell:Code :0 :0 :r]; }); }); }
    }
}
/// "kind\tx\ty\tw\th\ttext" of the biggest code in the picture (parts of it, from the top left), or "".
+ (NSString *)read:(CVPixelBufferRef)px
{
    @autoreleasepool {
        VNDetectBarcodesRequest *r = [VNDetectBarcodesRequest new]; NSError *e = nil; if (![[[VNImageRequestHandler alloc] initWithCVPixelBuffer:px options:@{}] performRequests:@[r] error:&e]) return @""; VNBarcodeObservation *best = nil; double size = 0;
        for (VNBarcodeObservation *o in r.results) { double a = o.boundingBox.size.width * o.boundingBox.size.height; if (o.payloadStringValue.length && (!best || a > size)) { best = o; size = a; } }
        if (!best) return @""; CGRect b = best.boundingBox; return [NSString stringWithFormat:@"%@\t%f\t%f\t%f\t%f\t%@", [best.symbology stringByReplacingOccurrencesOfString:@"VNBarcodeSymbology" withString:@""], b.origin.x, 1 - b.origin.y - b.size.height, b.size.width, b.size.height, best.payloadStringValue];
    }
}

// ───────── photos ─────────
- (void)photo:(NSString *)to heic:(BOOL)heic mirror:(BOOL)mirror quick:(BOOL)quick
{
    if (photoTo) { [self tell:PhotoFailed :0 :0 :@"One is being taken already."]; return; } if (!self.session && !self.tick) { [self tell:PhotoFailed :0 :0 :@"The camera isn't on."]; return; }
    photoTo = to; photoHeic = heic; photoMirror = mirror; int n = ++photoAt; AVCaptureConnection *c = [self.photos connectionWithMediaType:AVMediaTypeVideo];
    if (!quick && self.photos && c.active) { AVCapturePhotoSettings *s = [AVCapturePhotoSettings photoSettings]; if (self.photos.maxPhotoDimensions.width) s.maxPhotoDimensions = self.photos.maxPhotoDimensions; [self.photos capturePhotoWithSettings:s delegate:self]; } else [self frameNeed];
    dispatch_after(dispatch_time(0, 6 * NSEC_PER_SEC), self.q, ^{ if (self->photoTo && self->photoAt == n) { self->photoTo = nil; [self frameNeed]; [self tell:PhotoFailed :0 :0 :@"The camera sent no picture."]; } });
}
- (void)captureOutput:(AVCapturePhotoOutput *)o didFinishProcessingPhoto:(AVCapturePhoto *)p error:(NSError *)e
{
    NSData *d = e ? nil : p.fileDataRepresentation;
    dispatch_async(self.q, ^{ if (!self->photoTo) return; CIImage *i = d ? [CIImage imageWithData:d options:@{ kCIImageApplyOrientationProperty: @YES }] : nil; if (i) [self save:i]; else [self frameNeed]; }); // no still picture: the next one of the live picture is taken
}
- (CIImage *)cut:(CIImage *)i { if (zoom <= 1.001) return i; CGRect r = i.extent; double w = floor(r.size.width / zoom), h = floor(r.size.height / zoom); CGRect c = CGRectMake(floor(r.origin.x + (r.size.width - w) / 2), floor(r.origin.y + (r.size.height - h) / 2), w, h); return [i imageByCroppingToRect:c]; }
- (void)save:(CIImage *)i
{
    NSString *to = photoTo; photoTo = nil; [self frameNeed]; i = [self cut:[self dress:i effect:effect best:YES]]; if (photoMirror) i = [i imageByApplyingTransform:CGAffineTransformMakeScale(-1, 1)]; i = [i imageByApplyingTransform:CGAffineTransformMakeTranslation(-i.extent.origin.x, -i.extent.origin.y)];
    NSDateFormatter *f = [NSDateFormatter new]; f.locale = [NSLocale localeWithLocaleIdentifier:@"en_US_POSIX"]; f.dateFormat = @"yyyy:MM:dd HH:mm:ss"; NSString *when = [f stringFromDate:NSDate.date]; i = [i imageBySettingProperties:@{ (id)kCGImagePropertyExifDictionary: @{ (id)kCGImagePropertyExifDateTimeOriginal: when, (id)kCGImagePropertyExifDateTimeDigitized: when }, (id)kCGImagePropertyTIFFDictionary: @{ (id)kCGImagePropertyTIFFDateTime: when, (id)kCGImagePropertyTIFFModel: self.device.localizedName ?: @"Camera", (id)kCGImagePropertyTIFFSoftware: @"Arctolite Camera" } }];
    CGColorSpaceRef cs = CGColorSpaceCreateWithName(kCGColorSpaceSRGB); NSURL *part = [NSURL fileURLWithPath:[to.stringByDeletingLastPathComponent stringByAppendingPathComponent:[@"." stringByAppendingString:[to.lastPathComponent stringByAppendingString:@".part"]]]]; NSError *e = nil; NSDictionary *q = @{ (id)kCGImageDestinationLossyCompressionQuality: @0.92 };
    BOOL ok = photoHeic ? [self.ci writeHEIFRepresentationOfImage:i toURL:part format:kCIFormatRGBA8 colorSpace:cs options:q error:&e] : [self.ci writeJPEGRepresentationOfImage:i toURL:part colorSpace:cs options:q error:&e]; CGColorSpaceRelease(cs);
    if (ok) ok = [NSFileManager.defaultManager moveItemAtURL:part toURL:[NSURL fileURLWithPath:to] error:&e]; if (!ok) [NSFileManager.defaultManager removeItemAtURL:part error:nil]; // (its own unfinished file)
    if (ok) [self tell:PhotoDone :i.extent.size.width :i.extent.size.height :to]; else [self tell:PhotoFailed :0 :0 :freeMB(to) < 20 ? @"The disk is full." : e.localizedDescription];
}

// ───────── videos ─────────
- (void)record:(NSString *)to sound:(BOOL)sound
{
    if (self.writer || (!self.session && !self.tick)) { [self tell:RecEnded :0 :1 :@"The camera isn't on."]; return; } if (freeMB(to) < 300) { [self tell:RecEnded :0 :1 :@"The disk is almost full."]; return; }
    NSError *e = nil; AVAssetWriter *w = [AVAssetWriter assetWriterWithURL:[NSURL fileURLWithPath:to] fileType:AVFileTypeMPEG4 error:&e]; if (!w) { [self tell:RecEnded :0 :1 :e.localizedDescription]; return; }
    int W = fw & ~1, H = fh & ~1; w.movieFragmentInterval = CMTimeMake(2, 1); // (what's recorded can be played even if the app or the Mac goes down)
    // (Without frame reordering: with it, finishing a video written in fragments fails now and then (-16341) and its end is lost.)
    AVAssetWriterInput *v = [AVAssetWriterInput assetWriterInputWithMediaType:AVMediaTypeVideo outputSettings:@{ AVVideoCodecKey: AVVideoCodecTypeH264, AVVideoWidthKey: @(W), AVVideoHeightKey: @(H), AVVideoCompressionPropertiesKey: @{ AVVideoAllowFrameReorderingKey: @NO, AVVideoAverageBitRateKey: @(MAX(2000000, (int64_t)W * H * 5)) } }]; v.expectsMediaDataInRealTime = YES; [w addInput:v];
    self.adaptor = [AVAssetWriterInputPixelBufferAdaptor assetWriterInputPixelBufferAdaptorWithAssetWriterInput:v sourcePixelBufferAttributes:@{ (id)kCVPixelBufferPixelFormatTypeKey: @(kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange), (id)kCVPixelBufferWidthKey: @(W), (id)kCVPixelBufferHeightKey: @(H), (id)kCVPixelBufferIOSurfacePropertiesKey: @{} }];
    AVAssetWriterInput *a = nil; if (sound) { a = [AVAssetWriterInput assetWriterInputWithMediaType:AVMediaTypeAudio outputSettings:@{ AVFormatIDKey: @(kAudioFormatMPEG4AAC), AVSampleRateKey: @48000, AVNumberOfChannelsKey: @1, AVEncoderBitRateKey: @128000 }]; a.expectsMediaDataInRealTime = YES; [w addInput:a]; }
    if (![w startWriting]) { [self tell:RecEnded :0 :1 :w.error.localizedDescription]; return; }
    self.vin = v; self.ain = a; self.writer = w; recFirst = recLast = kCMTimeInvalid; diskLooked = CFAbsoluteTimeGetCurrent(); toneAt = -1; recN = 0; self.awake = [NSProcessInfo.processInfo beginActivityWithOptions:NSActivityUserInitiated | NSActivityIdleDisplaySleepDisabled reason:@"Recording a video"]; [self frameNeed]; if (sound && !self.tick) [self listen:YES]; [self tell:RecBegan :0 :0 :to];
}
- (void)listen:(BOOL)on
{
    AVCaptureSession *was = self.mic; self.mic = nil; if (was) dispatch_async(self.micQ, ^{ @try { [was stopRunning]; for (AVCaptureInput *i in was.inputs.copy) [was removeInput:i]; } @catch (NSException *x) { NSLog(@"microphone: %@", x.reason); } }); if (!on) return;
    AVCaptureDevice *d = self.micId.length ? [AVCaptureDevice deviceWithUniqueID:self.micId] : nil; if (!d) d = [AVCaptureDevice defaultDeviceWithMediaType:AVMediaTypeAudio]; AVCaptureDeviceInput *in = d ? [AVCaptureDeviceInput deviceInputWithDevice:d error:nil] : nil; AVCaptureSession *s = [AVCaptureSession new]; if (!in || ![s canAddInput:in]) return; [s addInput:in]; AVCaptureAudioDataOutput *o = [AVCaptureAudioDataOutput new]; o.audioSettings = @{ AVFormatIDKey: @(kAudioFormatLinearPCM), AVSampleRateKey: @48000, AVNumberOfChannelsKey: @1, AVLinearPCMBitDepthKey: @16, AVLinearPCMIsFloatKey: @NO, AVLinearPCMIsBigEndianKey: @NO, AVLinearPCMIsNonInterleaved: @NO };
    [o setSampleBufferDelegate:self queue:self.q]; if (![s canAddOutput:o]) return; [s addOutput:o]; self.mic = s; dispatch_async(self.micQ, ^{ @try { [s startRunning]; } @catch (NSException *x) { NSLog(@"microphone: %@", x.reason); } }); // (takes a moment, and the picture mustn't wait for it)
}
- (void)film:(CVPixelBufferRef)px at:(CMTime)t
{
    AVAssetWriter *w = self.writer; if (w.status != AVAssetWriterStatusWriting) { [self endRecording:freeMB(w.outputURL.path) < 50 ? @"The disk is full." : [NSString stringWithFormat:@"%@ (%@ %ld, %@)", w.error.localizedDescription ?: @"The video couldn't be written.", w.error.domain, (long)w.error.code, w.error.userInfo[NSUnderlyingErrorKey]]]; return; }
    if (CFAbsoluteTimeGetCurrent() - diskLooked > 1) { diskLooked = CFAbsoluteTimeGetCurrent(); if (freeMB(w.outputURL.path) < 200) { [self endRecording:@"The disk is almost full."]; return; } }
    if (!CMTIME_IS_VALID(recFirst)) { recFirst = t; [w startSessionAtSourceTime:t]; } else if (CMTimeCompare(t, recLast) <= 0) return; if (!self.vin.readyForMoreMediaData) return;
    CVPixelBufferRef out = CVPixelBufferRetain(px); int W = fw & ~1, H = fh & ~1;
    if (zoom > 1.001 || recMirror || CVPixelBufferGetWidth(px) != W || CVPixelBufferGetHeight(px) != H) { CVPixelBufferRef n = NULL; if (CVPixelBufferPoolCreatePixelBuffer(NULL, self.adaptor.pixelBufferPool, &n) == 0) { CIImage *i = [self cut:[CIImage imageWithCVPixelBuffer:px]]; if (recMirror) i = [i imageByApplyingTransform:CGAffineTransformMakeScale(-1, 1)]; CGRect r = i.extent; i = [[i imageByApplyingTransform:CGAffineTransformMakeTranslation(-r.origin.x, -r.origin.y)] imageByApplyingTransform:CGAffineTransformMakeScale(W / r.size.width, H / r.size.height)]; CGColorSpaceRef cs = CGColorSpaceCreateWithName(kCGColorSpaceITUR_709); [self.ci render:i toCVPixelBuffer:n bounds:CGRectMake(0, 0, W, H) colorSpace:cs]; CGColorSpaceRelease(cs); CVPixelBufferRelease(out); out = n; } }
    if ([self.adaptor appendPixelBuffer:out withPresentationTime:t]) { recLast = t; recN++; } CVPixelBufferRelease(out);
}
- (void)sound:(CMSampleBufferRef)b { if (self.writer.status == AVAssetWriterStatusWriting && CMTIME_IS_VALID(recFirst) && self.ain.readyForMoreMediaData && CMTimeCompare(CMTimeAdd(CMSampleBufferGetPresentationTimeStamp(b), CMSampleBufferGetDuration(b)), recFirst) > 0) [self.ain appendSampleBuffer:b]; }
- (void)endRecording:(NSString *)why
{
    AVAssetWriter *w = self.writer; if (!w) return; self.writer = nil; [self listen:NO]; [self frameNeed]; NSString *to = w.outputURL.path; double long_ = CMTIME_IS_VALID(recLast) ? CMTimeGetSeconds(CMTimeSubtract(recLast, recFirst)) + 1 / 30.0 : 0; id<NSObject> awake = self.awake; self.awake = nil; if (awake) [NSProcessInfo.processInfo endActivity:awake]; AVAssetWriterInput *v = self.vin, *a = self.ain; self.vin = self.ain = nil; self.adaptor = nil;
    if (!recN) { [w cancelWriting]; [self tell:RecEnded :0 :1 :why.length ? why : @"Nothing was recorded."]; return; }
    if (w.status != AVAssetWriterStatusWriting) { [self tell:RecEnded :long_ :0 :[NSString stringWithFormat:@"%@\t%@", to, why]]; return; }
    [w endSessionAtSourceTime:CMTimeAdd(recLast, CMTimeMake(1, 30))]; [v markAsFinished]; [a markAsFinished]; dispatch_semaphore_t done = dispatch_semaphore_create(0); [w finishWritingWithCompletionHandler:^{ dispatch_semaphore_signal(done); }]; dispatch_semaphore_wait(done, dispatch_time(0, 20 * NSEC_PER_SEC));
    [self tell:RecEnded :long_ :0 :[NSString stringWithFormat:@"%@\t%@", to, w.status == AVAssetWriterStatusCompleted ? why : w.error.localizedDescription ?: why]];
}

// ───────── standing in for camera and microphone (the checks) ─────────
- (BOOL)stand:(NSString *)path
{
    CGImageSourceRef src = CGImageSourceCreateWithURL((__bridge CFURLRef)[NSURL fileURLWithPath:path], NULL); CGImageRef i = src ? CGImageSourceCreateImageAtIndex(src, 0, NULL) : NULL; if (src) CFRelease(src); if (!i) return NO; int w = (int)CGImageGetWidth(i), h = (int)CGImageGetHeight(i); CVPixelBufferRef px = NULL;
    CVPixelBufferCreate(NULL, w, h, kCVPixelFormatType_32BGRA, (__bridge CFDictionaryRef)@{ (id)kCVPixelBufferIOSurfacePropertiesKey: @{} }, &px); CVPixelBufferLockBaseAddress(px, 0); CGColorSpaceRef cs = CGColorSpaceCreateWithName(kCGColorSpaceSRGB); CGContextRef g = CGBitmapContextCreate(CVPixelBufferGetBaseAddress(px), w, h, 8, CVPixelBufferGetBytesPerRow(px), cs, (CGBitmapInfo)kCGImageAlphaPremultipliedFirst | kCGBitmapByteOrder32Little); CGContextDrawImage(g, CGRectMake(0, 0, w, h), i); CGContextRelease(g); CGColorSpaceRelease(cs); CGImageRelease(i); CVPixelBufferUnlockBaseAddress(px, 0); if (still) CVPixelBufferRelease(still); still = px; return YES;
}
- (void)tone
{
    if (!self.ain || mute || !CMTIME_IS_VALID(recFirst)) return; int64_t at = CMTimeConvertScale(now(), 48000, kCMTimeRoundingMethod_Default).value; if (toneAt < 0) toneAt = CMTimeConvertScale(recFirst, 48000, kCMTimeRoundingMethod_Default).value; int n = (int)(at - toneAt); if (n < 480) return; size_t bytes = n * 2; CMBlockBufferRef bb = NULL; CMBlockBufferCreateWithMemoryBlock(NULL, NULL, bytes, NULL, NULL, 0, bytes, kCMBlockBufferAssureMemoryNowFlag, &bb); char *p; CMBlockBufferGetDataPointer(bb, 0, NULL, NULL, &p); for (int k = 0; k < n; k++) ((int16_t *)p)[k] = (int16_t)(8000 * sin((toneAt + k) * 0.0576));
    AudioStreamBasicDescription d = { 48000, kAudioFormatLinearPCM, kAudioFormatFlagIsSignedInteger | kAudioFormatFlagIsPacked, 2, 1, 2, 1, 16, 0 }; CMAudioFormatDescriptionRef f = NULL; CMAudioFormatDescriptionCreate(NULL, &d, 0, NULL, 0, NULL, NULL, &f); CMSampleBufferRef s = NULL; CMAudioSampleBufferCreateReadyWithPacketDescriptions(NULL, bb, f, n, CMTimeMake(toneAt, 48000), NULL, &s); [self sound:s]; CFRelease(s); CFRelease(f); CFRelease(bb); toneAt = at;
}
@end

#define CAM ArctoliteCamera *c = (__bridge ArctoliteCamera *)p
static NSString *str(const char *s) { return s ? @(s) : @""; }
API void cam_free_text(char *p) { free(p); }
/// 0 not asked yet, 1 no, 2 yes
API int cam_access(int sound) { AVAuthorizationStatus s = [AVCaptureDevice authorizationStatusForMediaType:sound ? AVMediaTypeAudio : AVMediaTypeVideo]; return s == AVAuthorizationStatusAuthorized ? 2 : s == AVAuthorizationStatusNotDetermined ? 0 : 1; }
API void cam_ask(int sound, long n, void (*f)(long, int)) { [AVCaptureDevice requestAccessForMediaType:sound ? AVMediaTypeAudio : AVMediaTypeVideo completionHandler:^(BOOL ok) { f(n, ok ? 2 : 1); }]; }
/// Lines of "id\tname\tkind": 0 built in, 1 an iPhone, 2 USB and others, 3 Desk View.
API char *cam_list(void)
{
    @autoreleasepool {
        NSMutableString *s = [NSMutableString string]; for (AVCaptureDevice *d in devices()) { int kind = [d.deviceType isEqual:AVCaptureDeviceTypeBuiltInWideAngleCamera] ? 0 : [d.deviceType isEqual:AVCaptureDeviceTypeDeskViewCamera] ? 3 : d.continuityCamera ? 1 : 2; if (kind == 0 && d.continuityCamera) kind = 1; [s appendFormat:@"%@\t%@\t%d\n", d.uniqueID, [d.localizedName stringByReplacingOccurrencesOfString:@"\t" withString:@" "], kind]; } return strdup(s.UTF8String);
    }
}
API void *cam_new(long tag, Told told)
{
    ArctoliteCamera *c = [ArctoliteCamera new]; c->tag = tag; c->told = told; c->zoom = 1; c->face = CGPointMake(0.5, 0.5); c.q = dispatch_queue_create("arctolite.camera", dispatch_queue_attr_make_with_qos_class(DISPATCH_QUEUE_SERIAL, QOS_CLASS_USER_INITIATED, 0)); c.micQ = dispatch_queue_create("arctolite.camera.sound", DISPATCH_QUEUE_SERIAL); c.scanQ = dispatch_queue_create("arctolite.camera.codes", dispatch_queue_attr_make_with_qos_class(DISPATCH_QUEUE_SERIAL, QOS_CLASS_UTILITY, 0)); c.ci = [CIContext contextWithOptions:@{ kCIContextCacheIntermediates: @NO }]; return (void *)CFBridgingRetain(c);
}
/// Cameras coming and going are told from now on.
API void cam_watch(void *p) { CAM; __weak ArctoliteCamera *me = c; for (NSString *n in @[AVCaptureDeviceWasConnectedNotification, AVCaptureDeviceWasDisconnectedNotification]) [NSNotificationCenter.defaultCenter addObserverForName:n object:nil queue:nil usingBlock:^(NSNotification *x) { if ([x.object isKindOfClass:AVCaptureDevice.class] && [x.object hasMediaType:AVMediaTypeVideo]) [me tell:Cameras :0 :0 :nil]; }]; }
/// Lets go of everything; waits until the camera is off and a video is finished.
API void cam_free(void *p) { ArctoliteCamera *c = CFBridgingRelease(p); dispatch_sync(c.q, ^{ [c stop]; }); dispatch_sync(c.micQ, ^{}); if (c->pool) CVPixelBufferPoolRelease(c->pool); c->pool = NULL; [c.view removeFromSuperview]; c.view = nil; c.pic = nil; c.drawn = nil; }
API int cam_attach(void *p, void *app)
{
    CAM; NSView *a = (__bridge NSView *)app; if (!a.superview) return 0; ArctoliteCameraView *v = [[ArctoliteCameraView alloc] initWithFrame:a.frame]; CALayer *root = [CALayer layer]; root.backgroundColor = CGColorGetConstantColor(kCGColorBlack); root.geometryFlipped = YES; v.layer = root; v.wantsLayer = YES; v.autoresizingMask = NSViewWidthSizable | NSViewHeightSizable; c.pic = [CALayer layer]; c.pic.masksToBounds = YES; [root addSublayer:c.pic]; c.drawn = [AVSampleBufferDisplayLayer layer]; c.drawn.videoGravity = AVLayerVideoGravityResize; c.drawn.hidden = YES; [c.pic addSublayer:c.drawn]; [a.superview addSubview:v positioned:NSWindowBelow relativeTo:a]; c.view = v; return 1;
}
/// Where the picture is, in points from the window's top left.
API void cam_place(void *p, double x, double y, double w, double h) { CAM; [CATransaction begin]; [CATransaction setDisableActions:YES]; c.pic.frame = CGRectMake(x, y, MAX(1, w), MAX(1, h)); [CATransaction commit]; [c lay]; }
API void cam_zoom(void *p, double z) { CAM; dispatch_async(c.q, ^{ c->zoom = z; dispatch_async(dispatch_get_main_queue(), ^{ [c lay]; }); }); }
API void cam_start(void *p, const char *uid, const char *stand, int mirror) { CAM; NSString *u = str(uid), *s = str(stand); dispatch_async(c.q, ^{ @autoreleasepool { [c start:u stand:s mirror:mirror]; } }); }
API void cam_stop(void *p) { CAM; dispatch_async(c.q, ^{ @autoreleasepool { [c stop]; } [c tell:Stopped :0 :0 :nil]; }); }
API void cam_stand(void *p, const char *path) { CAM; NSString *s = str(path); dispatch_async(c.q, ^{ if (c.tick) [c stand:s]; }); }
API void cam_scan(void *p, int on) { CAM; dispatch_async(c.q, ^{ c->scanning = on && (c.session || c.tick); [c frameNeed]; }); }
/// Frames come (for cam_frame) without codes being looked for: Translate reads text in them.
API void cam_look(void *p, int on) { CAM; dispatch_async(c.q, ^{ c->looking = on != 0; [c frameNeed]; }); }
API void cam_photo(void *p, const char *to, int heic, int mirror) { CAM; NSString *t = str(to); dispatch_async(c.q, ^{ @autoreleasepool { [c photo:t heic:heic mirror:mirror quick:NO]; } }); }
/// A photo of the live picture itself, without asking the camera for a finer one: for many in a row.
API void cam_photo_quick(void *p, const char *to, int heic, int mirror) { CAM; NSString *t = str(to); dispatch_async(c.q, ^{ @autoreleasepool { [c photo:t heic:heic mirror:mirror quick:YES]; } }); }
/// The effect of the live picture, photos and videos; `behind` is a picture's path for the one with an own background.
API void cam_effect(void *p, int n, const char *behind) { CAM; NSString *b = str(behind); dispatch_async(c.q, ^{ @autoreleasepool { c.behind = b.length ? [CIImage imageWithContentsOfURL:[NSURL fileURLWithPath:b] options:@{ kCIImageApplyOrientationProperty: @YES }] : nil; c->effect = n; [c look]; } }); }
API void cam_mirror(void *p, int on) { CAM; dispatch_async(c.q, ^{ c->mirrored = on != 0; [c look]; }); }
/// For the next video: whether left and right are swapped in it, and which microphone (nothing: the Mac's usual one).
API void cam_next_video(void *p, int mirror, const char *mic) { CAM; NSString *m = str(mic); dispatch_async(c.q, ^{ if (!c.writer) { c->recMirror = mirror != 0; c.micId = m; } }); }
/// Lines of "id\tname".
API char *cam_mics(void)
{
    @autoreleasepool {
        NSArray *kinds; if (@available(macOS 14.0, *)) kinds = @[AVCaptureDeviceTypeMicrophone, AVCaptureDeviceTypeExternal]; else {
            #pragma clang diagnostic push
            #pragma clang diagnostic ignored "-Wdeprecated-declarations"
            kinds = @[AVCaptureDeviceTypeBuiltInMicrophone, AVCaptureDeviceTypeExternalUnknown];
            #pragma clang diagnostic pop
        }
        NSMutableString *s = [NSMutableString string]; for (AVCaptureDevice *d in [AVCaptureDeviceDiscoverySession discoverySessionWithDeviceTypes:kinds mediaType:AVMediaTypeAudio position:AVCaptureDevicePositionUnspecified].devices) [s appendFormat:@"%@\t%@\n", d.uniqueID, [d.localizedName stringByReplacingOccurrencesOfString:@"\t" withString:@" "]]; return strdup(s.UTF8String);
    }
}
/// Whether macOS has effects of its own for this camera (portrait, studio light…), and its panel for them.
API int cam_mac_effects(void *p) { CAM; __block int y = 0; dispatch_sync(c.q, ^{ AVCaptureDeviceFormat *f = c.device.activeFormat; if (f) { if (@available(macOS 12.0, *)) y = f.portraitEffectSupported || f.centerStageSupported; if (@available(macOS 13.0, *)) y = y || f.studioLightSupported; } }); return y; }
API void cam_mac_effects_show(void) { if (@available(macOS 12.0, *)) [AVCaptureDevice showSystemUserInterface:AVCaptureSystemUserInterfaceVideoEffects]; }
/// The newest picture with an effect tried on it, small, as BGRA (free it with cam_free_text).
API uint8_t *cam_try(void *p, int n, int max, int *w, int *h)
{
    CAM; __block CVPixelBufferRef px = NULL; dispatch_sync(c.q, ^{ if (c->last) px = CVPixelBufferRetain(c->last); }); if (!px) return NULL;
    @autoreleasepool {
        CIImage *i = [CIImage imageWithCVPixelBuffer:px]; double k = MIN(1, (double)max / MAX(i.extent.size.width, i.extent.size.height)); i = [i imageByApplyingTransform:CGAffineTransformMakeScale(k, k)]; *w = (int)i.extent.size.width; *h = (int)i.extent.size.height; i = [[i imageByClampingToExtent] imageByCroppingToRect:CGRectMake(0, 0, *w, *h)];
        i = [c dress:i effect:n best:NO]; uint8_t *o = malloc((size_t)*w * *h * 4); CGColorSpaceRef cs = CGColorSpaceCreateWithName(kCGColorSpaceSRGB); [c.ci render:i toBitmap:o rowBytes:(size_t)*w * 4 bounds:CGRectMake(0, 0, *w, *h) format:kCIFormatBGRA8 colorSpace:cs]; CGColorSpaceRelease(cs); CVPixelBufferRelease(px); return o;
    }
}
/// Sound: 0 none, 1 with the microphone, 2 a microphone that sends nothing (the checks).
API void cam_record(void *p, const char *to, int sound) { CAM; NSString *t = str(to); dispatch_async(c.q, ^{ @autoreleasepool { c->mute = sound == 2; [c record:t sound:sound]; } }); }
API void cam_record_stop(void *p) { CAM; dispatch_async(c.q, ^{ @autoreleasepool { [c endRecording:@""]; } }); }
API void cam_torch(void *p, int on) { CAM; dispatch_async(c.q, ^{ AVCaptureDevice *d = c.device; if (d.hasTorch && [d lockForConfiguration:nil]) { AVCaptureTorchMode m = on ? AVCaptureTorchModeOn : AVCaptureTorchModeOff; if ([d isTorchModeSupported:m]) d.torchMode = m; [d unlockForConfiguration]; } }); }
/// The newest frame as BGRA, for Translate and the checks' pictures (free it with cam_free_text).
API uint8_t *cam_frame(void *p, int *w, int *h)
{
    CAM; __block CVPixelBufferRef px = NULL; dispatch_sync(c.q, ^{ CVPixelBufferRef l = c->shown ?: c->last; if (l) px = CVPixelBufferRetain(l); }); if (!px) return NULL;
    if (CVPixelBufferGetPixelFormatType(px) != kCVPixelFormatType_32BGRA) { // as a real camera sends them
        *w = (int)CVPixelBufferGetWidth(px); *h = (int)CVPixelBufferGetHeight(px); uint8_t *o = malloc((size_t)*w * *h * 4); CGColorSpaceRef cs = CGColorSpaceCreateWithName(kCGColorSpaceSRGB); @autoreleasepool { [c.ci render:[CIImage imageWithCVPixelBuffer:px] toBitmap:o rowBytes:(size_t)*w * 4 bounds:CGRectMake(0, 0, *w, *h) format:kCIFormatBGRA8 colorSpace:cs]; } CGColorSpaceRelease(cs); CVPixelBufferRelease(px); return o;
    }
    CVPixelBufferLockBaseAddress(px, 1); *w = (int)CVPixelBufferGetWidth(px); *h = (int)CVPixelBufferGetHeight(px); uint8_t *o = malloc((size_t)*w * *h * 4), *b = CVPixelBufferGetBaseAddress(px); size_t row = CVPixelBufferGetBytesPerRow(px); for (int y = 0; y < *h; y++) memcpy(o + (size_t)y * *w * 4, b + y * row, (size_t)*w * 4); CVPixelBufferUnlockBaseAddress(px, 1); CVPixelBufferRelease(px); return o;
}
/// A film's first picture as BGRA, at most `max` wide or high (free it with cam_free_text).
API uint8_t *cam_thumb(const char *path, int max, int *w, int *h)
{
    @autoreleasepool {
        AVAssetImageGenerator *g = [AVAssetImageGenerator assetImageGeneratorWithAsset:[AVURLAsset URLAssetWithURL:[NSURL fileURLWithPath:str(path)] options:nil]]; g.maximumSize = CGSizeMake(max, max); g.appliesPreferredTrackTransform = YES; __block CGImageRef i = NULL; dispatch_semaphore_t s = dispatch_semaphore_create(0);
        [g generateCGImagesAsynchronouslyForTimes:@[[NSValue valueWithCMTime:kCMTimeZero]] completionHandler:^(CMTime t, CGImageRef m, CMTime at, AVAssetImageGeneratorResult r, NSError *e) { if (m) i = CGImageRetain(m); dispatch_semaphore_signal(s); }]; dispatch_semaphore_wait(s, DISPATCH_TIME_FOREVER); if (!i) return NULL;
        *w = (int)CGImageGetWidth(i); *h = (int)CGImageGetHeight(i); uint8_t *o = calloc((size_t)*w * *h, 4); CGColorSpaceRef cs = CGColorSpaceCreateWithName(kCGColorSpaceSRGB); CGContextRef c = CGBitmapContextCreate(o, *w, *h, 8, *w * 4, cs, (CGBitmapInfo)kCGImageAlphaPremultipliedFirst | kCGBitmapByteOrder32Little); CGContextDrawImage(c, CGRectMake(0, 0, *w, *h), i); CGContextRelease(c); CGColorSpaceRelease(cs); CGImageRelease(i); return o;
    }
}
/// What a film holds: seconds, width, height and whether it has sound ("" when it can't be played); for the checks.
API char *cam_film(const char *path)
{
    @autoreleasepool {
        AVURLAsset *a = [AVURLAsset URLAssetWithURL:[NSURL fileURLWithPath:str(path)] options:nil]; __block NSString *r = @""; dispatch_semaphore_t s = dispatch_semaphore_create(0); [a loadValuesAsynchronouslyForKeys:@[@"tracks", @"duration", @"playable"] completionHandler:^{
            #pragma clang diagnostic push
            #pragma clang diagnostic ignored "-Wdeprecated-declarations"
            AVAssetTrack *v = [a tracksWithMediaType:AVMediaTypeVideo].firstObject; NSArray *l = [a tracksWithMediaType:AVMediaTypeAudio]; if (v && a.playable) r = [NSString stringWithFormat:@"%.3f\t%d\t%d\t%.3f", CMTimeGetSeconds(a.duration), (int)v.naturalSize.width, (int)v.naturalSize.height, l.count ? CMTimeGetSeconds([l.firstObject timeRange].duration) : 0];
            #pragma clang diagnostic pop
            dispatch_semaphore_signal(s); }]; dispatch_semaphore_wait(s, dispatch_time(0, 10 * NSEC_PER_SEC)); return strdup(r.UTF8String);
    }
}
/// For the checks: starts and stops `times` sessions without any camera in them (none is turned on), each with its layer, while the
/// main thread (call it there) moves, mirrors and zooms the picture. `old`: 1 makes the layer on the main thread, as it once was. Returns how many didn't start because macOS threw an exception.
API int cam_rehearse(int times, int old)
{
    @autoreleasepool {
        ArctoliteCamera *c = CFBridgingRelease(cam_new(0, NULL)); CALayer *root = [CALayer layer]; c.pic = [CALayer layer]; c.pic.frame = CGRectMake(0, 0, 640, 360); [root addSublayer:c.pic]; __block int bad = 0, done = 0;
        for (int n = 0; n < times; n++) dispatch_async(c.q, ^{ @autoreleasepool {
            AVCaptureSession *s = [AVCaptureSession new]; [s beginConfiguration]; [s addOutput:[AVCaptureVideoDataOutput new]]; [s addOutput:[AVCapturePhotoOutput new]]; [s commitConfiguration]; __block AVCaptureVideoPreviewLayer *l = nil;
            if (old) { dispatch_async(dispatch_get_main_queue(), ^{ l = [AVCaptureVideoPreviewLayer layerWithSession:s]; [c.pic insertSublayer:l atIndex:0]; }); usleep(arc4random_uniform(1500)); @try { [s startRunning]; } @catch (NSException *x) { bad++; } [s stopRunning]; dispatch_async(dispatch_get_main_queue(), ^{ [l removeFromSuperlayer]; l = nil; }); }
            else { c->mirrored = n & 1; [c run:s]; if (!c.preview) bad++; usleep(arc4random_uniform(1500)); [c end:s]; }
            done++; } });
        for (int n = 0; done < times && n < 20000; n++) { @autoreleasepool { CFRunLoopRunInMode(kCFRunLoopDefaultMode, 0.001, false); c.pic.frame = CGRectMake(0, 0, 640 + n % 9, 360); [c lay]; if (n % 3 == 0) cam_mirror((__bridge void *)c, n & 1); cam_zoom((__bridge void *)c, 1 + n % 4 * 0.3); } }
        __block int drained = 0; dispatch_async(c.q, ^{ drained = 1; }); for (int n = 0; !drained && n < 5000; n++) CFRunLoopRunInMode(kCFRunLoopDefaultMode, 0.001, false); CFRunLoopRunInMode(kCFRunLoopDefaultMode, 0.05, false); if (c.pic.sublayers.count) bad++; return done == times ? bad + c->threw : -1;
    }
}
