// Transcripts made on this Mac: an episode's sound as 16 kHz pieces (AVAssetReader, a little at a time, so hours don't fill
// the memory) and Apple's speech recognition, only where it works without the internet. The same way as in Voice Memos.
#import <AVFoundation/AVFoundation.h>
#import <Speech/Speech.h>
#define API __attribute__((visibility("default")))

static NSString *Str(const char *s) { return s ? [NSString stringWithUTF8String:s] ?: @"" : @""; }
static char *Out(NSString *s) { return strdup(s.UTF8String ?: ""); }

typedef void (*Answered)(int64_t n, int32_t access);
static int32_t Is(SFSpeechRecognizerAuthorizationStatus s) { return s == SFSpeechRecognizerAuthorizationStatusAuthorized ? 2 : s == SFSpeechRecognizerAuthorizationStatusNotDetermined ? 0 : 1; }
/// May speech be recognised? 0 not asked yet, 1 no, 2 yes. Looks only; never asks.
API int32_t pod_speech_access(void) { return Is([SFSpeechRecognizer authorizationStatus]); }
/// Has macOS ask. The answer comes on some thread.
API void pod_speech_ask(int64_t n, Answered f) { [SFSpeechRecognizer requestAuthorization:^(SFSpeechRecognizerAuthorizationStatus s) { f(n, Is(s)); }]; }
/// The languages that can be recognised without the internet here: "en-US" a line. Takes a moment.
API char *pod_speech_languages(void)
{
    @autoreleasepool { NSMutableArray *all = [NSMutableArray array]; for (NSLocale *l in [SFSpeechRecognizer supportedLocales]) @autoreleasepool { if ([[SFSpeechRecognizer alloc] initWithLocale:l].supportsOnDeviceRecognition) [all addObject:[l.localeIdentifier stringByReplacingOccurrencesOfString:@"_" withString:@"-"]]; } return Out([all componentsJoinedByString:@"\n"]); }
}

// ───────── an episode's sound, piece by piece ─────────

@interface ArctoliteEar : NSObject { @public NSMutableData *left; double seconds; id<NSObject> awake; }
@property (strong) AVAssetReader *reader; @property (strong) AVAssetReaderTrackOutput *sound;
@end
@implementation ArctoliteEar
@end
/// Opens a file's sound as one channel of 16 kHz; `seconds` gets its length. Null: it can't be read. While it's open the Mac doesn't fall asleep by itself.
API void *pod_ear_open(const char *path, double *seconds)
{
    @autoreleasepool {
#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Wdeprecated-declarations"
        AVURLAsset *a = [AVURLAsset URLAssetWithURL:[NSURL fileURLWithPath:Str(path)] options:nil]; AVAssetTrack *t = [a tracksWithMediaType:AVMediaTypeAudio].firstObject; if (!t) return NULL; double d = CMTimeGetSeconds(a.duration);
#pragma clang diagnostic pop
        AVAssetReader *r = [AVAssetReader assetReaderWithAsset:a error:NULL]; if (!r) return NULL;
        AVAssetReaderTrackOutput *o = [AVAssetReaderTrackOutput assetReaderTrackOutputWithTrack:t outputSettings:@{ AVFormatIDKey: @(kAudioFormatLinearPCM), AVSampleRateKey: @16000, AVNumberOfChannelsKey: @1, AVLinearPCMBitDepthKey: @16, AVLinearPCMIsFloatKey: @NO, AVLinearPCMIsBigEndianKey: @NO, AVLinearPCMIsNonInterleaved: @NO }];
        o.alwaysCopiesSampleData = NO; if (![r canAddOutput:o]) return NULL; [r addOutput:o]; if (![r startReading]) return NULL;
        ArctoliteEar *e = [ArctoliteEar new]; e.reader = r; e.sound = o; e->left = [NSMutableData data]; e->awake = [NSProcessInfo.processInfo beginActivityWithOptions:NSActivityUserInitiated reason:@"Making a transcript"]; *seconds = isfinite(d) && d > 0 ? d : 0; return (__bridge_retained void *)e;
    }
}
/// The next samples: how many (fewer than asked: the end), -1 when reading failed.
API int32_t pod_ear_read(void *p, int16_t *to, int32_t want)
{
    @autoreleasepool {
        ArctoliteEar *e = (__bridge ArctoliteEar *)p; NSUInteger need = (NSUInteger)want * 2;
        while (e->left.length < need)
        {
            CMSampleBufferRef b = [e.sound copyNextSampleBuffer]; if (!b) { if (e.reader.status == AVAssetReaderStatusFailed) return -1; break; }
            CMBlockBufferRef d = CMSampleBufferGetDataBuffer(b); size_t n = d ? CMBlockBufferGetDataLength(d) : 0; if (n) { NSUInteger at = e->left.length; [e->left increaseLengthBy:n]; CMBlockBufferCopyDataBytes(d, 0, n, (char *)e->left.mutableBytes + at); } CFRelease(b);
        }
        NSUInteger n = MIN(need, e->left.length); memcpy(to, e->left.bytes, n); [e->left replaceBytesInRange:NSMakeRange(0, n) withBytes:NULL length:0]; return (int32_t)(n / 2);
    }
}
API void pod_ear_close(void *p) { @autoreleasepool { ArctoliteEar *e = (__bridge_transfer ArctoliteEar *)p; [e.reader cancelReading]; if (e->awake) [NSProcessInfo.processInfo endActivity:e->awake]; } }

// ───────── speech to text, on this Mac only ─────────

/// Recognises a piece of 16 kHz sound (best under a minute). Waits; not on the main thread. The words, one a line: word, tab, start, tab, length. Null: it didn't work, `why` says so.
API char *pod_speech(const char *language, const int16_t *samples, int32_t count, char **why)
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
