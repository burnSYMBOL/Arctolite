// Arctolite Voice Memos' microphone, file work and speech to text with Apple's own parts (AVAudioEngine, ExtAudioFile,
// SFSpeechRecognizer on this Mac only), behind a small C interface (Native.cs).
//
// A recording is written as it comes in, as plain 16-bit sound (a .wav whose header is brought up to date every second), so
// nothing but the last moment is lost when the app or the Mac goes down or the disk is full; it's turned into .m4a at the end.
#import <AVFoundation/AVFoundation.h>
#import <AudioToolbox/AudioToolbox.h>
#import <CoreAudio/CoreAudio.h>
#import <Speech/Speech.h>
#include <sys/mount.h>
#include "mp3.h"
#define API __attribute__((visibility("default")))

static NSString *Str(const char *s) { return s ? [NSString stringWithUTF8String:s] ?: @"" : @""; }
static char *Out(NSString *s) { return strdup(s.UTF8String ?: ""); }
API void mem_free(char *p) { free(p); }

// ───────── may we? 0 not asked yet, 1 no, 2 yes ─────────

typedef void (*Answered)(int64_t n, int32_t access);
static int32_t MicNow(void) { AVAuthorizationStatus s = [AVCaptureDevice authorizationStatusForMediaType:AVMediaTypeAudio]; return s == AVAuthorizationStatusAuthorized ? 2 : s == AVAuthorizationStatusNotDetermined ? 0 : 1; }
static int32_t SpeechIs(SFSpeechRecognizerAuthorizationStatus s) { return s == SFSpeechRecognizerAuthorizationStatusAuthorized ? 2 : s == SFSpeechRecognizerAuthorizationStatusNotDetermined ? 0 : 1; }
/// Looks only; never asks.
API int32_t mem_access(int32_t speech) { return speech ? SpeechIs([SFSpeechRecognizer authorizationStatus]) : MicNow(); }
/// Has macOS ask. The answer comes on some thread.
API void mem_ask(int32_t speech, int64_t n, Answered f)
{
    if (speech) [SFSpeechRecognizer requestAuthorization:^(SFSpeechRecognizerAuthorizationStatus s) { f(n, SpeechIs(s)); }];
    else [AVCaptureDevice requestAccessForMediaType:AVMediaTypeAudio completionHandler:^(BOOL ok) { f(n, ok ? 2 : 1); }];
}

// ───────── microphones ─────────

static NSString *Text(AudioObjectID o, AudioObjectPropertySelector p)
{
    CFStringRef s = NULL; UInt32 n = sizeof s; AudioObjectPropertyAddress a = { p, kAudioObjectPropertyScopeGlobal, kAudioObjectPropertyElementMain };
    return AudioObjectGetPropertyData(o, &a, 0, NULL, &n, &s) == noErr && s ? CFBridgingRelease(s) : @"";
}
static NSArray<NSNumber *> *Devices(void)
{
    AudioObjectPropertyAddress a = { kAudioHardwarePropertyDevices, kAudioObjectPropertyScopeGlobal, kAudioObjectPropertyElementMain }; UInt32 n = 0; NSMutableArray *r = [NSMutableArray array];
    if (AudioObjectGetPropertyDataSize(kAudioObjectSystemObject, &a, 0, NULL, &n) != noErr || n == 0) return r; AudioObjectID *d = calloc(1, n); if (AudioObjectGetPropertyData(kAudioObjectSystemObject, &a, 0, NULL, &n, d) == noErr)
        for (UInt32 i = 0; i < n / sizeof *d; i++) { AudioObjectPropertyAddress s = { kAudioDevicePropertyStreams, kAudioObjectPropertyScopeInput, kAudioObjectPropertyElementMain }; UInt32 m = 0; if (AudioObjectGetPropertyDataSize(d[i], &s, 0, NULL, &m) == noErr && m > 0) [r addObject:@(d[i])]; }
    free(d); return r;
}
/// One a line: id, tab, name, tab, 1 for macOS' own choice. Opens nothing and needs no permission.
API char *mem_microphones(void)
{
    @autoreleasepool {
        AudioObjectID usual = 0; UInt32 n = sizeof usual; AudioObjectPropertyAddress a = { kAudioHardwarePropertyDefaultInputDevice, kAudioObjectPropertyScopeGlobal, kAudioObjectPropertyElementMain }; AudioObjectGetPropertyData(kAudioObjectSystemObject, &a, 0, NULL, &n, &usual);
        NSMutableArray *l = [NSMutableArray array]; for (NSNumber *d in Devices()) { NSString *uid = Text(d.unsignedIntValue, kAudioDevicePropertyDeviceUID), *name = Text(d.unsignedIntValue, kAudioObjectPropertyName); if (uid.length && ![uid hasPrefix:@"CADefaultDeviceAggregate"]) [l addObject:[@[uid, name, d.unsignedIntValue == usual ? @"1" : @"0"] componentsJoinedByString:@"\t"]]; }
        return Out([l componentsJoinedByString:@"\n"]);
    }
}

// ───────── recording ─────────

/// New sound, one channel (on the recorder's own thread); what went wrong otherwise (count 0; the recording is safe up to there and waits to be stopped).
typedef void (*Heard)(const float *samples, int32_t count, const char *trouble);
enum { RATE = 48000 };

@interface ArctoliteRecorder : NSObject { @public Heard heard; FILE *file; uint64_t frames, marked; BOOL paused, broken; UInt32 ch, want; dispatch_queue_t q; dispatch_source_t play; float *mono; UInt32 room; }
@property (strong) AVAudioEngine *engine; @property (strong) AVAudioConverter *rate; @property (strong) NSString *mic; @property (strong) id<NSObject> watcher, awake; @property (strong) NSString *path;
@end
@implementation ArctoliteRecorder
- (BOOL)openFile
{
    file = fopen(self.path.fileSystemRepresentation, "wbx"); if (!file) return NO; q = dispatch_queue_create("arctolite.recorder", DISPATCH_QUEUE_SERIAL); return [self mark];
}
/// The header says how much there is so far.
- (BOOL)mark
{
    uint32_t data = (uint32_t)MIN(frames * 2 * ch, 0xFFFFFF00ull), riff = data + 36, sixteen = 16, r = RATE, bytes = RATE * 2 * ch; uint16_t one = 1, sides = ch, two = 2 * ch, bits = 16; uint8_t h[44];
    memcpy(h, "RIFF", 4); memcpy(h + 4, &riff, 4); memcpy(h + 8, "WAVEfmt ", 8); memcpy(h + 16, &sixteen, 4); memcpy(h + 20, &one, 2); memcpy(h + 22, &sides, 2); memcpy(h + 24, &r, 4); memcpy(h + 28, &bytes, 4); memcpy(h + 32, &two, 2); memcpy(h + 34, &bits, 2); memcpy(h + 36, "data", 4); memcpy(h + 40, &data, 4);
    BOOL ok = fseeko(file, 0, SEEK_SET) == 0 && fwrite(h, 1, 44, file) == 44 && fseeko(file, 0, SEEK_END) == 0 && fflush(file) == 0; marked = frames; return ok;
}
- (void)fail:(NSString *)why { if (broken) return; broken = YES; heard(NULL, 0, why.UTF8String); }
/// Writes sound at 48 kHz and passes it on as one channel. On q.
- (void)take:(AVAudioPCMBuffer *)b
{
    UInt32 n = b.frameLength, has = b.format.channelCount; if (paused || broken || !file || n == 0) return; float *const *c = b.floatChannelData; int16_t *o = malloc(n * 2 * ch); float *mix = malloc(n * 4);
    for (UInt32 i = 0; i < n; i++) { float s = 0; for (UInt32 k = 0; k < ch; k++) { float v = c[k < has ? k : 0][i]; s += v; o[i * ch + k] = (int16_t)lrintf(fmaxf(-1, fminf(1, v)) * 32767); } mix[i] = s / ch; }
    size_t w = fwrite(o, 2 * ch, n, file); free(o); frames += w; heard(mix, (int32_t)n, NULL); free(mix);
    if (w < n) { clearerr(file); [self mark]; [self fail:@"The disk is full."]; return; }
    if (frames - marked < RATE) return; struct statfs f; if (![self mark]) { [self fail:@"The disk is full."]; return; }
    if (statfs(self.path.fileSystemRepresentation, &f) == 0 && (uint64_t)f.f_bavail * f.f_bsize < 80ull << 20) [self fail:@"The disk is almost full."]; // enough is left to finish the recording
    else if (frames * 2 * ch > 4000000000ull) [self fail:@"That's as long as one recording can be."];
}
/// Any sound the microphone gives: mixed to one channel (or its first two kept), at 48 kHz.
- (void)hear:(AVAudioPCMBuffer *)b
{
    float *const *c = b.floatChannelData; UInt32 n = b.frameLength, has = b.format.channelCount, to = ch == 2 && has > 1 ? 2 : 1; if (!c || n == 0) return; AVAudioFormat *f = [[AVAudioFormat alloc] initWithCommonFormat:AVAudioPCMFormatFloat32 sampleRate:b.format.sampleRate channels:to interleaved:NO];
    AVAudioPCMBuffer *m = [[AVAudioPCMBuffer alloc] initWithPCMFormat:f frameCapacity:n]; m.frameLength = n; float *const *d = m.floatChannelData; for (UInt32 i = 0; i < n; i++) if (to == 2) { d[0][i] = c[0][i * b.stride]; d[1][i] = c[1][i * b.stride]; } else { float s = 0; for (UInt32 k = 0; k < has; k++) s += c[k][i * b.stride]; d[0][i] = s / has; }
    dispatch_async(q, ^{
        if (f.sampleRate == RATE) { [self take:m]; return; }
        if (!self.rate || ![self.rate.inputFormat isEqual:f]) self.rate = [[AVAudioConverter alloc] initFromFormat:f toFormat:[[AVAudioFormat alloc] initWithCommonFormat:AVAudioPCMFormatFloat32 sampleRate:RATE channels:to interleaved:NO]];
        AVAudioPCMBuffer *o = [[AVAudioPCMBuffer alloc] initWithPCMFormat:self.rate.outputFormat frameCapacity:(AVAudioFrameCount)(n * RATE / f.sampleRate) + 256]; __block BOOL given = NO; NSError *e;
        [self.rate convertToBuffer:o error:&e withInputFromBlock:^AVAudioBuffer *(AVAudioPacketCount c, AVAudioConverterInputStatus *s) { if (given) { *s = AVAudioConverterInputStatus_NoDataNow; return nil; } given = YES; *s = AVAudioConverterInputStatus_HaveData; return m; }];
        [self take:o];
    });
}
/// Opens the microphone (its light goes on). Nil: it's open.
- (NSString *)listen
{
    AVAudioEngine *e = [AVAudioEngine new]; AVAudioInputNode *in; @try { in = e.inputNode; } @catch (NSException *x) { return x.reason ?: @"?"; }
    if (self.mic.length) for (NSNumber *d in Devices()) if ([Text(d.unsignedIntValue, kAudioDevicePropertyDeviceUID) isEqualToString:self.mic]) { AudioDeviceID id = d.unsignedIntValue; AudioUnitSetProperty(in.audioUnit, kAudioOutputUnitProperty_CurrentDevice, kAudioUnitScope_Global, 0, &id, sizeof id); break; }
    AVAudioFormat *f = [in outputFormatForBus:0]; if (f.sampleRate == 0 || f.channelCount == 0) return @"none"; if (frames == 0) ch = MIN(want, f.channelCount); __weak ArctoliteRecorder *me = self; NSError *err;
    @try { [in installTapOnBus:0 bufferSize:(AVAudioFrameCount)(f.sampleRate / 20) format:f block:^(AVAudioPCMBuffer *b, AVAudioTime *t) { [me hear:b]; }]; [e prepare]; if (![e startAndReturnError:&err]) { [in removeTapOnBus:0]; return err.localizedDescription ?: @"?"; } }
    @catch (NSException *x) { return x.reason ?: @"?"; }
    self.engine = e;
    // The microphone was unplugged, or another one took its place: go on with the one there is.
    self.watcher = [NSNotificationCenter.defaultCenter addObserverForName:AVAudioEngineConfigurationChangeNotification object:e queue:nil usingBlock:^(NSNotification *n) { dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0), ^{ ArctoliteRecorder *s = me; if (!s) return; @synchronized (s) { if (!s.engine) return; [s quiet]; NSString *no = [s listen]; if (no) dispatch_async(s->q, ^{ [s fail:@"The microphone stopped working."]; }); } }); }];
    return nil;
}
/// Closes the microphone: its light goes out.
- (void)quiet { if (self.watcher) [NSNotificationCenter.defaultCenter removeObserver:self.watcher]; self.watcher = nil; [self.engine.inputNode removeTapOnBus:0]; [self.engine stop]; self.engine = nil; }
/// For the checks: a sound file in place of the microphone, `speed` times as fast.
- (NSString *)play:(NSString *)path speed:(double)speed
{
    NSError *e; AVAudioFile *a = [[AVAudioFile alloc] initForReading:[NSURL fileURLWithPath:path] error:&e]; if (!a) return e.localizedDescription; AVAudioFormat *f = a.processingFormat; ch = MIN(want, f.channelCount); AVAudioFrameCount size = f.sampleRate / 20; dispatch_source_t t = dispatch_source_create(DISPATCH_SOURCE_TYPE_TIMER, 0, 0, dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0));
    dispatch_source_set_timer(t, DISPATCH_TIME_NOW, NSEC_PER_SEC / 20 / speed, 0); dispatch_source_set_event_handler(t, ^{ if (self->paused) return; AVAudioPCMBuffer *b = [[AVAudioPCMBuffer alloc] initWithPCMFormat:f frameCapacity:size]; if (a.framePosition >= a.length) a.framePosition = 0; if ([a readIntoBuffer:b frameCount:size error:NULL]) [self hear:b]; }); play = t; dispatch_resume(t); return nil;
}
- (void)shut { @synchronized (self) { if (play) dispatch_source_cancel(play); play = nil; [self quiet]; } if (self.awake) [NSProcessInfo.processInfo endActivity:self.awake]; self.awake = nil; if (q) dispatch_sync(q, ^{ if (self->file) { [self mark]; fclose(self->file); self->file = NULL; } }); }
@end

#define R(p) ((__bridge ArctoliteRecorder *)(p))
/// Starts writing to `path` (a new .wav), in one or (when the microphone has them) two channels. `mic`: its id, or empty for macOS' choice; `stand`: a file in its place (checks). Null when it didn't work: `why` says so ("none": no microphone, "file": no file there). Takes a moment: not on the main thread.
API void *mem_record(const char *path, const char *mic, const char *stand, double speed, int32_t channels, Heard f, char **why)
{
    @autoreleasepool {
        ArctoliteRecorder *r = [ArctoliteRecorder new]; r->heard = f; r->ch = 1; r->want = channels == 2 ? 2 : 1; r.path = Str(path); r.mic = Str(mic); if (![r openFile]) { *why = Out(@"file"); return NULL; }
        NSString *no; if (stand) no = [r play:Str(stand) speed:speed]; else @synchronized (r) { no = [r listen]; } if (no) { [r shut]; remove(path); *why = Out(no); return NULL; }
        r.awake = [NSProcessInfo.processInfo beginActivityWithOptions:NSActivityUserInitiated | NSActivityIdleSystemSleepDisabled reason:@"Recording"]; return (__bridge_retained void *)r;
    }
}
/// Paused the microphone is closed (its light is out); going on opens it again. Null: fine.
API char *mem_pause(void *p, int32_t on)
{
    @autoreleasepool { ArctoliteRecorder *r = R(p); if (on) { dispatch_sync(r->q, ^{ r->paused = YES; [r mark]; }); if (!r->play) @synchronized (r) { [r quiet]; } return NULL; } NSString *no = nil; if (!r->play) @synchronized (r) { no = [r listen]; } if (no) return Out(no); dispatch_sync(r->q, ^{ r->paused = NO; }); return NULL; }
}
API double mem_seconds(void *p) { __block double s; ArctoliteRecorder *r = R(p); dispatch_sync(r->q, ^{ s = r->frames / (double)RATE; }); return s; }
/// Closes the microphone and the file.
API void mem_stop(void *p) { @autoreleasepool { ArctoliteRecorder *r = (__bridge_transfer ArctoliteRecorder *)p; [r shut]; } }

// ───────── files ─────────

/// A sound file's length in seconds; 0 when macOS can't read it.
API double mem_length(const char *path)
{
    @autoreleasepool {
        ExtAudioFileRef f; if (ExtAudioFileOpenURL((__bridge CFURLRef)[NSURL fileURLWithPath:Str(path)], &f) != noErr) return 0; SInt64 n = 0; UInt32 s = sizeof n; AudioStreamBasicDescription d = {0}; UInt32 z = sizeof d;
        ExtAudioFileGetProperty(f, kExtAudioFileProperty_FileLengthFrames, &s, &n); ExtAudioFileGetProperty(f, kExtAudioFileProperty_FileDataFormat, &z, &d); ExtAudioFileDispose(f); return d.mSampleRate > 0 && n > 0 ? n / d.mSampleRate : 0;
    }
}
/// Writes start..end (end <= 0: all) of a sound file as one channel: .m4a (AAC) or 16-bit .wav by `aac`, at `rate` (0: as it is, at most 48 kHz). `cancel`: looked at now and then. Null: done; else why not.
API char *mem_convert(const char *from, const char *to, double rate, int32_t aac, double start, double end, const int32_t *cancel)
{
    @autoreleasepool {
        ExtAudioFileRef a = NULL, b = NULL; OSStatus e; NSString *why = nil; NSURL *out = [NSURL fileURLWithPath:Str(to)];
        if ((e = ExtAudioFileOpenURL((__bridge CFURLRef)[NSURL fileURLWithPath:Str(from)], &a)) != noErr) return Out(@"macOS can't read this kind of sound file.");
        AudioStreamBasicDescription in = {0}; UInt32 z = sizeof in; ExtAudioFileGetProperty(a, kExtAudioFileProperty_FileDataFormat, &z, &in); UInt32 ch = in.mChannelsPerFrame ?: 1; if (rate <= 0) rate = in.mSampleRate > 48000 || in.mSampleRate < 8000 ? 48000 : in.mSampleRate;
        AudioStreamBasicDescription work = { rate, kAudioFormatLinearPCM, kAudioFormatFlagsNativeFloatPacked, 4 * ch, 1, 4 * ch, ch, 32, 0 }, mono = { rate, kAudioFormatLinearPCM, kAudioFormatFlagsNativeFloatPacked, 4, 1, 4, 1, 32, 0 };
        e = ExtAudioFileSetProperty(a, kExtAudioFileProperty_ClientDataFormat, sizeof work, &work);
        if (e == noErr && start > 0) e = ExtAudioFileSeek(a, (SInt64)(start * in.mSampleRate));
        AudioStreamBasicDescription file = aac ? (AudioStreamBasicDescription){ rate, kAudioFormatMPEG4AAC, 0, 0, 1024, 0, 1, 0, 0 } : (AudioStreamBasicDescription){ rate, kAudioFormatLinearPCM, kAudioFormatFlagIsSignedInteger | kAudioFormatFlagIsPacked, 2, 1, 2, 1, 16, 0 };
        if (e == noErr) e = ExtAudioFileCreateWithURL((__bridge CFURLRef)out, aac ? kAudioFileM4AType : kAudioFileWAVEType, &file, NULL, 0, &b); // never over a file that's there
        if (e == noErr) e = ExtAudioFileSetProperty(b, kExtAudioFileProperty_ClientDataFormat, sizeof mono, &mono);
        if (e == noErr && aac) { AudioConverterRef c = NULL; UInt32 s = sizeof c; if (ExtAudioFileGetProperty(b, kExtAudioFileProperty_AudioConverter, &s, &c) == noErr && c) { UInt32 bits = rate >= 44100 ? 128000 : rate >= 32000 ? 96000 : 0; CFArrayRef none = NULL; if (bits && AudioConverterSetProperty(c, kAudioConverterEncodeBitRate, sizeof bits, &bits) == noErr) ExtAudioFileSetProperty(b, kExtAudioFileProperty_ConverterConfig, sizeof none, &none); } }
        enum { N = 16384 }; float *x = malloc(N * ch * 4), *y = malloc(N * 4); SInt64 left = end > 0 ? (SInt64)((end - MAX(0, start)) * rate) : INT64_MAX;
        while (e == noErr && left > 0)
        {
            if (cancel && *cancel) { why = @"cancelled"; break; } UInt32 n = (UInt32)MIN(left, N); AudioBufferList l = { 1, {{ ch, n * ch * 4, x }} }; if ((e = ExtAudioFileRead(a, &n, &l)) != noErr || n == 0) break;
            for (UInt32 i = 0; i < n; i++) { float s = 0; for (UInt32 k = 0; k < ch; k++) s += x[i * ch + k]; y[i] = s / ch; } AudioBufferList m = { 1, {{ 1, n * 4, y }} }; e = ExtAudioFileWrite(b, n, &m); left -= n;
        }
        free(x); free(y); if (a) ExtAudioFileDispose(a); if (b) { OSStatus d = ExtAudioFileDispose(b); if (e == noErr) e = d; } // (an .m4a is only finished here)
        if (e != noErr) why = e == -34 || e == 28 ? @"The disk is full." : [NSString stringWithFormat:@"macOS couldn't convert it (%d).", (int)e]; if (why) { if (b) [NSFileManager.defaultManager removeItemAtURL:out error:NULL]; return Out(why); } return NULL;
    }
}

/// Channels of a sound file (0: can't be read).
API int32_t mem_channels(const char *path)
{
    @autoreleasepool { ExtAudioFileRef f; if (ExtAudioFileOpenURL((__bridge CFURLRef)[NSURL fileURLWithPath:Str(path)], &f) != noErr) return 0; AudioStreamBasicDescription d = {0}; UInt32 z = sizeof d; ExtAudioFileGetProperty(f, kExtAudioFileProperty_FileDataFormat, &z, &d); ExtAudioFileDispose(f); return (int32_t)d.mChannelsPerFrame; }
}
/// Null: the file is about that long, and its beginning and end can be read. (Before an original is put away.)
API char *mem_reads(const char *path, double seconds)
{
    @autoreleasepool {
        double l = mem_length(path); if (l < seconds - MAX(0.3, seconds * 0.002) || l > seconds + MAX(0.5, seconds * 0.002)) return Out([NSString stringWithFormat:@"The new file has %.1f seconds in place of %.1f.", l, seconds]);
        ExtAudioFileRef f; if (ExtAudioFileOpenURL((__bridge CFURLRef)[NSURL fileURLWithPath:Str(path)], &f) != noErr) return Out(@"The new file can't be opened."); AudioStreamBasicDescription in = {0}; UInt32 z = sizeof in; ExtAudioFileGetProperty(f, kExtAudioFileProperty_FileDataFormat, &z, &in); UInt32 ch = in.mChannelsPerFrame ?: 1;
        AudioStreamBasicDescription work = { in.mSampleRate, kAudioFormatLinearPCM, kAudioFormatFlagsNativeFloatPacked, 4 * ch, 1, 4 * ch, ch, 32, 0 }; OSStatus e = ExtAudioFileSetProperty(f, kExtAudioFileProperty_ClientDataFormat, sizeof work, &work); UInt32 want = (UInt32)MIN(in.mSampleRate / 2, l * in.mSampleRate / 2); float *x = malloc((want + 1) * ch * 4); BOOL ok = e == noErr;
        for (int k = 0; k < 3 && ok; k++) { if (k > 0) ok = ExtAudioFileSeek(f, (SInt64)((k == 1 ? l / 2 : l) * in.mSampleRate) - want) == noErr; UInt32 got = 0; while (ok && got < want) { UInt32 n = want - got; AudioBufferList b = { 1, {{ ch, n * ch * 4, x }} }; if (ExtAudioFileRead(f, &n, &b) != noErr || n == 0) break; got += n; } ok = ok && got >= want * 0.8; }
        free(x); ExtAudioFileDispose(f); return ok ? NULL : Out(@"The new file can't be read to its end.");
    }
}

/// Where joined sound goes: Apple's file writer or the MP3 one.
typedef struct { ExtAudioFileRef file; Mp3 *mp3; FILE *f; UInt32 ch; } Sink;
static OSStatus Write(Sink *s, float *x, UInt32 n) { if (s->mp3) return mp3_write(s->mp3, x, (int)n) ? noErr : 28; AudioBufferList l = { 1, {{ s->ch, n * s->ch * 4, x }} }; return ExtAudioFileWrite(s->file, n, &l); }
static void Tag(FILE *f, NSString *title) // the title, as music apps show it (ID3)
{
    NSData *t = [title dataUsingEncoding:NSUTF16LittleEndianStringEncoding]; uint32_t n = (uint32_t)t.length + 3, all = n + 10; uint8_t h[23] = { 'I', 'D', '3', 3, 0, 0, all >> 21 & 127, all >> 14 & 127, all >> 7 & 127, all & 127, 'T', 'I', 'T', '2', n >> 24, n >> 16, n >> 8, n, 0, 0, 1, 0xFF, 0xFE }; fwrite(h, 1, 23, f); fwrite(t.bytes, 1, t.length, f);
}
/// Writes pieces of sound files one after another into a new file, a little at a time (hours take no more memory than seconds).
/// ends[i] <= 0: to its end. kind: 0 .wav, 1 .m4a, 2 .mp3 (with `title`). Channels stay (at most two). Joints are faded over 10 ms.
/// gains: loudness by the place in the first file, `perSecond` of them (null: as it is). `state`: [0] set: stop; [1] how far, in thousandths.
API char *mem_join(const char *const *from, const double *starts, const double *ends, int32_t count, const char *to, int32_t kind, const char *title, const float *gains, int32_t gainCount, double perSecond, volatile int32_t *state)
{
    @autoreleasepool {
        NSURL *out = [NSURL fileURLWithPath:Str(to)]; OSStatus e = noErr; NSString *why = nil; double rate = 0, total = 0, done = 0; UInt32 ch = 1; double *length = calloc(count, sizeof *length); Sink sink = {0}; ExtAudioFileRef a = NULL; float *x = NULL;
        for (int i = 0; i < count && !why; i++)
        {
            ExtAudioFileRef f; if (ExtAudioFileOpenURL((__bridge CFURLRef)[NSURL fileURLWithPath:Str(from[i])], &f) != noErr) { why = @"macOS can't read this kind of sound file."; break; } AudioStreamBasicDescription d = {0}; UInt32 z = sizeof d; ExtAudioFileGetProperty(f, kExtAudioFileProperty_FileDataFormat, &z, &d); ExtAudioFileDispose(f);
            if (d.mChannelsPerFrame > 1) ch = 2; rate = MAX(rate, d.mSampleRate); double all = mem_length(from[i]), s = MAX(0, starts[i]); length[i] = MAX(0, (ends[i] > 0 ? MIN(ends[i], all) : all) - s); total += length[i];
        }
        if (!why && total <= 0) why = @"There's nothing in it."; if (why) { free(length); return Out(why); }
        if (rate > 48000 || rate < 8000) rate = 48000; if (kind == 2) rate = 44100; sink.ch = ch; AudioStreamBasicDescription work = { rate, kAudioFormatLinearPCM, kAudioFormatFlagsNativeFloatPacked, 4 * ch, 1, 4 * ch, ch, 32, 0 };
        if (kind == 2) { sink.f = fopen(out.fileSystemRepresentation, "wbx"); if (!sink.f) e = 28; else { NSString *t = Str(title); if (t.length) Tag(sink.f, t); sink.mp3 = mp3_open(sink.f, (int)ch, ch == 2 ? 192 : 128); } }
        else
        {
            AudioStreamBasicDescription file = kind == 1 ? (AudioStreamBasicDescription){ rate, kAudioFormatMPEG4AAC, 0, 0, 1024, 0, ch, 0, 0 } : (AudioStreamBasicDescription){ rate, kAudioFormatLinearPCM, kAudioFormatFlagIsSignedInteger | kAudioFormatFlagIsPacked, 2 * ch, 1, 2 * ch, ch, 16, 0 };
            e = ExtAudioFileCreateWithURL((__bridge CFURLRef)out, kind == 1 ? kAudioFileM4AType : kAudioFileWAVEType, &file, NULL, 0, &sink.file); if (e == noErr) e = ExtAudioFileSetProperty(sink.file, kExtAudioFileProperty_ClientDataFormat, sizeof work, &work);
            if (e == noErr && kind == 1) { AudioConverterRef c = NULL; UInt32 s = sizeof c; if (ExtAudioFileGetProperty(sink.file, kExtAudioFileProperty_AudioConverter, &s, &c) == noErr && c) { UInt32 bits = (rate >= 44100 ? 128000 : rate >= 32000 ? 96000 : 0) * (ch == 2 ? 3 : 2) / 2; CFArrayRef none = NULL; if (bits && AudioConverterSetProperty(c, kAudioConverterEncodeBitRate, sizeof bits, &bits) == noErr) ExtAudioFileSetProperty(sink.file, kExtAudioFileProperty_ConverterConfig, sizeof none, &none); } }
        }
        BOOL made = e == noErr; enum { N = 16384 }; x = malloc(N * 4 * ch); SInt64 ramp = (SInt64)(rate / 100);
        for (int i = 0; i < count && e == noErr && !why; i++)
        {
            if (length[i] <= 0) continue; if ((e = ExtAudioFileOpenURL((__bridge CFURLRef)[NSURL fileURLWithPath:Str(from[i])], &a)) != noErr) break; AudioStreamBasicDescription in = {0}; UInt32 z = sizeof in; ExtAudioFileGetProperty(a, kExtAudioFileProperty_FileDataFormat, &z, &in);
            if ((e = ExtAudioFileSetProperty(a, kExtAudioFileProperty_ClientDataFormat, sizeof work, &work)) != noErr) break; double start = MAX(0, starts[i]); if (start > 0 && (e = ExtAudioFileSeek(a, (SInt64)(start * in.mSampleRate))) != noErr) break;
            SInt64 all = llround(length[i] * rate), at = 0; BOOL in10 = i > 0, out10 = i < count - 1;
            while (at < all)
            {
                if (state && state[0]) { why = @"cancelled"; break; } UInt32 n = (UInt32)MIN(all - at, N); AudioBufferList l = { 1, {{ ch, n * ch * 4, x }} }; if ((e = ExtAudioFileRead(a, &n, &l)) != noErr || n == 0) break;
                if (gains || (in10 && at < ramp) || (out10 && at + n > all - ramp)) for (UInt32 k = 0; k < n; k++)
                {
                    float g = 1; SInt64 p = at + k; if (in10 && p < ramp) g = p / (float)ramp; if (out10 && all - p < ramp) g *= (all - p) / (float)ramp;
                    if (gains && gainCount > 0) { double q = (start + p / rate) * perSecond - 0.5; int j = (int)floor(q); float r = (float)(q - j); int j0 = MIN(MAX(j, 0), gainCount - 1), j1 = MIN(MAX(j + 1, 0), gainCount - 1); g *= gains[j0] + (gains[j1] - gains[j0]) * r; }
                    for (UInt32 c = 0; c < ch; c++) x[k * ch + c] = fmaxf(-1, fminf(1, x[k * ch + c] * g));
                }
                if ((e = Write(&sink, x, n)) != noErr) break; at += n; if (state) state[1] = (int32_t)MIN(999, 1000 * (done + at / rate) / total);
            }
            done += length[i]; ExtAudioFileDispose(a); a = NULL;
        }
        free(x); free(length); if (a) ExtAudioFileDispose(a); if (sink.file) { OSStatus d = ExtAudioFileDispose(sink.file); if (e == noErr) e = d; } if (sink.mp3 && !mp3_close(sink.mp3) && e == noErr) e = 28; if (sink.f && fclose(sink.f) != 0 && e == noErr) e = 28;
        if (e != noErr && !why) why = e == -34 || e == 28 ? (made || kind == 2 ? @"The disk is full, or the file can't be written there." : @"The file can't be written there.") : e == -48 ? @"There's already a file with that name." : [NSString stringWithFormat:@"macOS couldn't convert it (%d).", (int)e]; if (why) { if (made) [NSFileManager.defaultManager removeItemAtURL:out error:NULL]; return Out(why); } return NULL;
    }
}

// ───────── speech to text, on this Mac only ─────────

/// Every language that can be recognised without the internet here, one a line ("en-US"). Takes a moment: not on the main thread.
API char *mem_languages(void)
{
    @autoreleasepool { NSMutableArray *l = [NSMutableArray array]; for (NSLocale *x in [SFSpeechRecognizer supportedLocales]) if ([[SFSpeechRecognizer alloc] initWithLocale:x].supportsOnDeviceRecognition) [l addObject:[x.localeIdentifier stringByReplacingOccurrencesOfString:@"_" withString:@"-"]]; return Out([[l sortedArrayUsingSelector:@selector(compare:)] componentsJoinedByString:@"\n"]); }
}

/// The words while they're being said.
typedef void (*Said)(int64_t n, const char *text);
@interface ArctoliteLive : NSObject { @public Said said; int64_t number; BOOL over; int empty; double last; }
@property (strong) SFSpeechRecognizer *recognizer; @property (strong) SFSpeechAudioBufferRecognitionRequest *request; @property (strong) SFSpeechRecognitionTask *task; @property (strong) NSMutableString *kept; @property (strong) NSString *now; @property (strong) AVAudioFormat *format;
@end
@implementation ArctoliteLive
- (void)begin
{
    SFSpeechAudioBufferRecognitionRequest *q = [SFSpeechAudioBufferRecognitionRequest new]; q.requiresOnDeviceRecognition = YES; q.shouldReportPartialResults = YES; q.taskHint = SFSpeechRecognitionTaskHintDictation; if (@available(macOS 13, *)) q.addsPunctuation = YES; self.request = q; self.now = @""; last = -1; __weak ArctoliteLive *me = self;
    self.task = [self.recognizer recognitionTaskWithRequest:q resultHandler:^(SFSpeechRecognitionResult *x, NSError *e) { ArctoliteLive *s = me; if (!s) return; @synchronized (s) { if (s.request == q) [s told:x error:e]; } }];
}
- (void)keep { if (self.now.length) { if (self.kept.length) [self.kept appendString:@" "]; [self.kept appendString:self.now]; if (self.kept.length > 1200) [self.kept deleteCharactersInRange:NSMakeRange(0, self.kept.length - 1000)]; empty = 0; } self.now = @""; }
- (void)told:(SFSpeechRecognitionResult *)x error:(NSError *)e
{
    if (over) return;
    if (x)
    {
        NSString *t = x.bestTranscription.formattedString; NSArray<SFTranscriptionSegment *> *w = x.bestTranscription.segments; double first = w.firstObject.timestamp; if (last >= 0 && w.count && first > last + 0.01) [self keep]; if (t.length) self.now = t; last = w.lastObject.timestamp;
        if (x.speechRecognitionMetadata && !x.isFinal) { [self keep]; last = -1; } NSString *all = self.kept.length ? [NSString stringWithFormat:@"%@ %@", self.kept, self.now] : self.now; said(number, all.UTF8String);
    }
    // macOS stops after a silence or a while: go on with a new request (not for ever when it only fails).
    if (e || x.isFinal) { [self keep]; if (++empty < 200) { ArctoliteLive *s = self; self.request = nil; dispatch_after(dispatch_time(DISPATCH_TIME_NOW, NSEC_PER_SEC * (empty > 5 ? 3 : 0.1)), dispatch_get_global_queue(QOS_CLASS_UTILITY, 0), ^{ @synchronized (s) { if (!s->over) [s begin]; } }); } else over = YES; }
}
@end
/// Null: it can't (the language isn't on this Mac).
API void *mem_live(const char *language, int64_t n, Said f)
{
    @autoreleasepool { SFSpeechRecognizer *r = [[SFSpeechRecognizer alloc] initWithLocale:[NSLocale localeWithLocaleIdentifier:Str(language)]]; if (!r || !r.supportsOnDeviceRecognition) return NULL; ArctoliteLive *l = [ArctoliteLive new]; NSOperationQueue *q = [NSOperationQueue new]; q.maxConcurrentOperationCount = 1; r.queue = q; l.recognizer = r; l->said = f; l->number = n; l.kept = [NSMutableString string]; l.format = [[AVAudioFormat alloc] initWithCommonFormat:AVAudioPCMFormatFloat32 sampleRate:RATE channels:1 interleaved:NO]; @synchronized (l) { [l begin]; } return (__bridge_retained void *)l; }
}
/// New sound: one channel at 48 kHz.
API void mem_live_hear(void *p, const float *s, int32_t n)
{
    @autoreleasepool { ArctoliteLive *l = (__bridge ArctoliteLive *)p; AVAudioPCMBuffer *b = [[AVAudioPCMBuffer alloc] initWithPCMFormat:l.format frameCapacity:n]; b.frameLength = n; memcpy(b.floatChannelData[0], s, n * 4); @synchronized (l) { [l.request appendAudioPCMBuffer:b]; } }
}
API void mem_live_end(void *p) { @autoreleasepool { ArctoliteLive *l = (__bridge_transfer ArctoliteLive *)p; @synchronized (l) { l->over = YES; [l.request endAudio]; [l.task cancel]; } } }


/// The languages that can be recognised without the internet here: "en-US" a line.
API int32_t mem_speech_language(const char *l) { @autoreleasepool { return [[SFSpeechRecognizer alloc] initWithLocale:[NSLocale localeWithLocaleIdentifier:Str(l)]].supportsOnDeviceRecognition ? 1 : 0; } }
/// Recognises a piece of 16 kHz sound (best under a minute). Waits; not on the main thread. The words, one a line: word, tab, start, tab, length. Null: it didn't work, `why` says so.
API char *mem_speech(const char *language, const int16_t *samples, int32_t count, char **why)
{
    @autoreleasepool {
        static NSOperationQueue *results; static dispatch_once_t once; dispatch_once(&once, ^{ results = [NSOperationQueue new]; results.maxConcurrentOperationCount = 1; });
        SFSpeechRecognizer *r = [[SFSpeechRecognizer alloc] initWithLocale:[NSLocale localeWithLocaleIdentifier:Str(language)]]; if (!r || !r.supportsOnDeviceRecognition) { *why = Out(@"macOS can't recognise this language without the internet."); return NULL; } r.queue = results;
        SFSpeechAudioBufferRecognitionRequest *q = [SFSpeechAudioBufferRecognitionRequest new]; q.requiresOnDeviceRecognition = YES; q.shouldReportPartialResults = YES; q.taskHint = SFSpeechRecognitionTaskHintDictation; if (@available(macOS 13, *)) q.addsPunctuation = YES;
        AVAudioFormat *f = [[AVAudioFormat alloc] initWithCommonFormat:AVAudioPCMFormatFloat32 sampleRate:16000 channels:1 interleaved:NO]; AVAudioPCMBuffer *b = [[AVAudioPCMBuffer alloc] initWithPCMFormat:f frameCapacity:count]; b.frameLength = count; for (int32_t i = 0; i < count; i++) b.floatChannelData[0][i] = samples[i] / 32768.0f; [q appendAudioPCMBuffer:b]; [q endAudio];
        // A long pause makes macOS start afresh: what it had until then is kept first (metadata says a part is done).
        NSMutableArray *kept = [NSMutableArray array]; __block NSArray *now = @[]; __block NSString *no = nil; dispatch_semaphore_t done = dispatch_semaphore_create(0); __block BOOL over = NO;
        NSArray *(^words)(SFTranscription *) = ^NSArray *(SFTranscription *t) { NSMutableArray *w = [NSMutableArray array]; for (SFTranscriptionSegment *s in t.segments) if (s.substring.length) [w addObject:@[[s.substring stringByReplacingOccurrencesOfString:@"\t" withString:@" "], @(s.timestamp), @(s.duration)]]; return w; };
        SFSpeechRecognitionTask *task = [r recognitionTaskWithRequest:q resultHandler:^(SFSpeechRecognitionResult *x, NSError *e) {
            if (over) return;
            if (x) { NSArray *w = words(x.bestTranscription); if (w.count) { double first = [w[0][1] doubleValue], last = now.count ? [now.lastObject[1] doubleValue] : -1; if (now.count && first > last + 0.01) { [kept addObjectsFromArray:now]; } now = w; } if (x.speechRecognitionMetadata && !x.isFinal && now.count && [now.lastObject[1] doubleValue] > 0) { [kept addObjectsFromArray:now]; now = @[]; } if (x.isFinal) { over = YES; dispatch_semaphore_signal(done); } return; }
            if (e) { over = YES; if (e.code != 1110) no = [NSString stringWithFormat:@"%@ (%ld)", e.localizedDescription, (long)e.code]; dispatch_semaphore_signal(done); } // 1110: no speech in it
        }];
        if (dispatch_semaphore_wait(done, dispatch_time(DISPATCH_TIME_NOW, (int64_t)(60 + count / 16000) * NSEC_PER_SEC)) != 0) { [task cancel]; no = @"macOS' speech recognition didn't answer."; }
        __block NSArray *all; [results addOperations:@[[NSBlockOperation blockOperationWithBlock:^{ all = [kept arrayByAddingObjectsFromArray:now]; }]] waitUntilFinished:YES]; if (no && all.count == 0) { *why = Out(no); return NULL; }
        NSMutableString *o = [NSMutableString string]; double last = -1; for (NSArray *w in all) { if ([w[1] doubleValue] < last) continue; last = [w[1] doubleValue]; [o appendFormat:@"%@\t%.3f\t%.3f\n", w[0], [w[1] doubleValue], [w[2] doubleValue]]; } return Out(o);
    }
}
