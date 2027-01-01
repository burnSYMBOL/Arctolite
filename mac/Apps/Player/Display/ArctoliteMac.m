// What Arctolite Player asks of macOS beside the picture: Now Playing and the media keys, keeping the Mac awake, the
// Keychain, pictures of files, the window's buttons, and being the default player.
#import <AppKit/AppKit.h>
#import <MediaPlayer/MediaPlayer.h>
#import <QuickLookThumbnailing/QuickLookThumbnailing.h>
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>
#import <IOKit/pwr_mgt/IOPMLib.h>
#import <Security/Security.h>

#define API __attribute__((visibility("default")))
static NSString *S(const char *s) { return s ? [NSString stringWithUTF8String:s] ?: @"" : @""; }

// ───────── Now Playing and media keys ─────────

typedef void (*Pressed)(int what, double value); // 0 play, 1 pause, 2 play or pause, 3 next, 4 previous, 5 by seconds, 6 to a second
static Pressed Tell; static bool Hooked;
/// Shows a file in Control Center's Now Playing and takes the media keys (main thread). state: 0 stopped, 1 playing, 2 paused.
API void arc_now_playing(Pressed tell, const char *title, const char *artist, const char *album, double length, double at, double rate, int state, int audio, const void *art, int artLength)
{
    @autoreleasepool {
        Tell = tell; MPRemoteCommandCenter *c = MPRemoteCommandCenter.sharedCommandCenter;
        if (!Hooked) {
            Hooked = true; NSArray *all = @[c.playCommand, c.pauseCommand, c.togglePlayPauseCommand, c.nextTrackCommand, c.previousTrackCommand];
            for (int i = 0; i < 5; i++) [all[i] addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent *e) { if (!Tell) return MPRemoteCommandHandlerStatusNoActionableNowPlayingItem; Tell(i, 0); return MPRemoteCommandHandlerStatusSuccess; }];
            c.skipForwardCommand.preferredIntervals = c.skipBackwardCommand.preferredIntervals = @[@10];
            [c.skipForwardCommand addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent *e) { if (Tell) Tell(5, ((MPSkipIntervalCommandEvent *)e).interval); return MPRemoteCommandHandlerStatusSuccess; }];
            [c.skipBackwardCommand addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent *e) { if (Tell) Tell(5, -((MPSkipIntervalCommandEvent *)e).interval); return MPRemoteCommandHandlerStatusSuccess; }];
            [c.changePlaybackPositionCommand addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent *e) { if (Tell) Tell(6, ((MPChangePlaybackPositionCommandEvent *)e).positionTime); return MPRemoteCommandHandlerStatusSuccess; }];
        }
        MPNowPlayingInfoCenter *n = MPNowPlayingInfoCenter.defaultCenter; NSMutableDictionary *d = [@{ MPMediaItemPropertyTitle: S(title), MPMediaItemPropertyArtist: S(artist), MPMediaItemPropertyAlbumTitle: S(album), MPMediaItemPropertyPlaybackDuration: @(length), MPNowPlayingInfoPropertyElapsedPlaybackTime: @(at), MPNowPlayingInfoPropertyPlaybackRate: @(state == 1 ? rate : 0), MPNowPlayingInfoPropertyDefaultPlaybackRate: @1, MPNowPlayingInfoPropertyMediaType: @(audio ? MPNowPlayingInfoMediaTypeAudio : MPNowPlayingInfoMediaTypeVideo) } mutableCopy];
        if (art && artLength > 0) { NSImage *i = [[NSImage alloc] initWithData:[NSData dataWithBytes:art length:artLength]]; if (i) d[MPMediaItemPropertyArtwork] = [[MPMediaItemArtwork alloc] initWithBoundsSize:i.size requestHandler:^NSImage *(CGSize s) { return i; }]; }
        n.nowPlayingInfo = d; n.playbackState = state == 1 ? MPNowPlayingPlaybackStatePlaying : state == 2 ? MPNowPlayingPlaybackStatePaused : MPNowPlayingPlaybackStateStopped;
    }
}
API void arc_now_playing_end(void) { if (!Hooked) return; Tell = NULL; MPNowPlayingInfoCenter.defaultCenter.playbackState = MPNowPlayingPlaybackStateStopped; MPNowPlayingInfoCenter.defaultCenter.nowPlayingInfo = nil; }

// ───────── staying awake ─────────

/// 0: the Mac sleeps as usual; 1: the screen stays on (a video plays); 2: only the Mac stays awake (a TV plays a file from it).
API void arc_awake(int how)
{
    static IOPMAssertionID held; static int now; if (how == now) return; if (now) IOPMAssertionRelease(held); now = how; held = 0;
    if (how && IOPMAssertionCreateWithName(how == 1 ? kIOPMAssertionTypePreventUserIdleDisplaySleep : kIOPMAssertionTypePreventUserIdleSystemSleep, kIOPMAssertionLevelOn, how == 1 ? CFSTR("Arctolite Player is playing a video") : CFSTR("Arctolite Player is casting"), &held) != kIOReturnSuccess) now = 0;
}

// ───────── the Keychain ─────────

static NSMutableDictionary *Item(const char *name) { return [@{ (id)kSecClass: (id)kSecClassGenericPassword, (id)kSecAttrService: @"Arctolite Player", (id)kSecAttrAccount: S(name) } mutableCopy]; }
/// Keeps a secret in the login keychain ("" or NULL forgets it). 0 when it worked, else macOS' code.
API int arc_secret_put(const char *name, const char *value)
{
    @autoreleasepool { NSMutableDictionary *q = Item(name); NSString *v = S(value); if (!v.length) { OSStatus s = SecItemDelete((CFDictionaryRef)q); return s == errSecItemNotFound ? 0 : s; } NSData *d = [v dataUsingEncoding:NSUTF8StringEncoding];
        OSStatus s = SecItemUpdate((CFDictionaryRef)q, (CFDictionaryRef)@{ (id)kSecValueData: d }); if (s == errSecItemNotFound) { q[(id)kSecValueData] = d; q[(id)kSecAttrLabel] = @"Arctolite Player: OpenSubtitles.com"; s = SecItemAdd((CFDictionaryRef)q, NULL); } return s; }
}
/// The secret (free with arc_free), or NULL; *code is macOS' answer (-25300: there's none).
API char *arc_secret_get(const char *name, int *code)
{
    @autoreleasepool { NSMutableDictionary *q = Item(name); q[(id)kSecReturnData] = @YES; CFTypeRef r = NULL; OSStatus s = SecItemCopyMatching((CFDictionaryRef)q, &r); if (code) *code = s; if (s || !r) return NULL; NSString *v = [[NSString alloc] initWithData:(__bridge_transfer NSData *)r encoding:NSUTF8StringEncoding]; return v ? strdup(v.UTF8String) : NULL; }
}

// ───────── pictures of files ─────────

/// macOS' own preview of a file (a film's frame, an album's cover) as JPEG; NULL when it only has an icon for it. Off the main thread.
API void *arc_preview(const char *path, int px, int *length)
{
    @autoreleasepool {
        QLThumbnailGenerationRequest *r = [[QLThumbnailGenerationRequest alloc] initWithFileAtURL:[NSURL fileURLWithPath:S(path)] size:CGSizeMake(px, px) scale:1 representationTypes:QLThumbnailGenerationRequestRepresentationTypeThumbnail]; __block NSData *out = nil; dispatch_semaphore_t done = dispatch_semaphore_create(0);
        [QLThumbnailGenerator.sharedGenerator generateBestRepresentationForRequest:r completionHandler:^(QLThumbnailRepresentation *t, NSError *e) { if (t) { NSBitmapImageRep *b = [[NSBitmapImageRep alloc] initWithCGImage:t.CGImage]; out = [b representationUsingType:NSBitmapImageFileTypeJPEG properties:@{ NSImageCompressionFactor: @0.85 }]; } dispatch_semaphore_signal(done); }];
        if (dispatch_semaphore_wait(done, dispatch_time(DISPATCH_TIME_NOW, 8 * NSEC_PER_SEC))) { [QLThumbnailGenerator.sharedGenerator cancelRequest:r]; return NULL; } if (!out.length) return NULL; void *p = malloc(out.length); memcpy(p, out.bytes, out.length); *length = (int)out.length; return p;
    }
}
/// BGRA pixels as a PNG or JPEG file. 1 when it's written.
API int arc_save(const char *path, const void *px, int w, int h, int jpeg)
{
    @autoreleasepool { CGColorSpaceRef cs = CGColorSpaceCreateWithName(kCGColorSpaceSRGB); CGContextRef g = CGBitmapContextCreate((void *)px, w, h, 8, (size_t)w * 4, cs, (CGBitmapInfo)kCGImageAlphaNoneSkipFirst | kCGBitmapByteOrder32Little); CGColorSpaceRelease(cs); if (!g) return 0; CGImageRef i = CGBitmapContextCreateImage(g); CGContextRelease(g); NSBitmapImageRep *b = [[NSBitmapImageRep alloc] initWithCGImage:i]; CGImageRelease(i);
        NSData *d = jpeg ? [b representationUsingType:NSBitmapImageFileTypeJPEG properties:@{ NSImageCompressionFactor: @0.82 }] : [b representationUsingType:NSBitmapImageFileTypePNG properties:@{}]; return [d writeToFile:S(path) atomically:YES]; }
}

// ───────── the window ─────────

/// The red, yellow and green buttons, faded with the player's own controls.
API void arc_window_buttons(void *window, int show)
{
    NSWindow *w = (__bridge NSWindow *)window; [NSAnimationContext runAnimationGroup:^(NSAnimationContext *c) { c.duration = show ? 0.15 : 0.3; for (NSWindowButton b = NSWindowCloseButton; b <= NSWindowZoomButton; b++) [w standardWindowButton:b].animator.alphaValue = show ? 1 : 0; }];
}
/// Picture in picture: over every app, on every desktop, also beside a full screen app.
API void arc_window_float(void *window, int on) { NSWindow *w = (__bridge NSWindow *)window; w.collectionBehavior = on ? NSWindowCollectionBehaviorCanJoinAllSpaces | NSWindowCollectionBehaviorFullScreenAuxiliary : NSWindowCollectionBehaviorFullScreenPrimary; w.level = on ? NSFloatingWindowLevel : NSNormalWindowLevel; }
API double arc_double_click(void) { return NSEvent.doubleClickInterval; }
API int arc_screen_rate(void *window) { NSScreen *s = window ? ((__bridge NSWindow *)window).screen : nil; return (int)(s ?: NSScreen.mainScreen).maximumFramesPerSecond; }

/// Makes this app the one that opens these kinds of files (extensions separated by commas). Returns how many kinds there were.
API int arc_make_default(const char *extensions)
{
    @autoreleasepool { NSMutableSet *seen = [NSMutableSet set]; NSURL *me = NSBundle.mainBundle.bundleURL; for (NSString *e in [S(extensions) componentsSeparatedByString:@","]) { UTType *t = [UTType typeWithFilenameExtension:e]; if (!t || t.dynamic || [seen containsObject:t.identifier] || !([t conformsToType:UTTypeAudiovisualContent] || [t conformsToType:UTTypeAudio] || [t conformsToType:UTTypeMovie])) continue; [seen addObject:t.identifier]; [NSWorkspace.sharedWorkspace setDefaultApplicationAtURL:me toOpenContentType:t completionHandler:nil]; } return (int)seen.count; }
}
