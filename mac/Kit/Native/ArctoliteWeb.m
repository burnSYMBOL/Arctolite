// Arctolite's web panel: Apple's WebKit (the engine of Safari) for the apps that show web pages. C# talks to it through the few
// functions at the end (Kit/WebPane.cs). Everything runs on the main thread, except Fetch (an app's own pages).
//
// The page lies UNDER the app's own see-through view, so menus and sheets can cover it. That view gets every click first; it
// lets go of the ones C# says belong to the page (`Hit`).
#import <WebKit/WebKit.h>
#import <AppKit/AppKit.h>
#import <QuartzCore/QuartzCore.h>
#import <CoreLocation/CoreLocation.h>
#import <CommonCrypto/CommonDigest.h>
#import <objc/runtime.h>
#import <objc/message.h>
#define API __attribute__((visibility("default")))

enum { Navigating = 1, Committed, Finished, Failed, Changed, Progress, Message, NewWindow, Popup, Closed, Dialog, Login, Permission, Download, DownloadProgress, DownloadDone, Gone, MenuItems, MenuChosen, FullScreen, Hit, Result, Keys, Inside, Certificate };
typedef char *(*Tell)(void *me, int what, const char *a, const char *b, double n);              // the answer is malloc'd (or NULL)
typedef void (*Bytes)(void *me, int64_t id, const void *data, int64_t length);                 // a picture or PDF that was asked for
typedef int (*Fetch)(void *me, const char *url, void **data, int64_t *length, char **mime);    // a page of the app's own (any thread)
static Tell tell; static Bytes give; static Fetch fetch;

static NSString *Str(const char *s) { return s ? [NSString stringWithUTF8String:s] ?: @"" : nil; }
static NSString *Json(id o) { if (!o) return @"null"; NSData *d = [NSJSONSerialization isValidJSONObject:@[o]] ? [NSJSONSerialization dataWithJSONObject:@[o] options:0 error:nil] : nil; if (!d) return @"null"; NSString *s = [[NSString alloc] initWithData:d encoding:NSUTF8StringEncoding]; return [s substringWithRange:NSMakeRange(1, s.length - 2)]; }

@class ArcWeb;
@interface ArcView : WKWebView @property (weak) ArcWeb *owner; @end
@interface ArcWeb : NSObject <WKNavigationDelegate, WKUIDelegate, WKScriptMessageHandler, WKDownloadDelegate> { @public void *me; int64_t next; double status; }
@property (strong) ArcView *view; @property (strong) NSView *box; @property (weak) NSView *app; @property (strong) NSMutableDictionary<NSNumber *, id> *waiting; @property (strong) NSMutableDictionary<NSNumber *, WKDownload *> *downloads; @property (copy) NSString *context; @property (strong) NSMutableDictionary<NSNumber *, NSData *> *paused;
@end

/// The app's own pages (arctolite://…): asked from C#, off the main thread.
@interface ArcPages : NSObject <WKURLSchemeHandler> { @public void *me; } @property (strong) NSHashTable *open; @end
@implementation ArcPages
- (void)webView:(WKWebView *)v startURLSchemeTask:(id<WKURLSchemeTask>)t
{
    if (!self.open) self.open = [NSHashTable weakObjectsHashTable]; [self.open addObject:t]; NSURL *url = t.request.URL; void *who = me;
    dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0), ^{
        void *data = NULL; int64_t n = 0; char *mime = NULL; int code = fetch ? fetch(who, url.absoluteString.UTF8String, &data, &n, &mime) : 404; NSData *d = data ? [NSData dataWithBytesNoCopy:data length:n freeWhenDone:YES] : [NSData data]; NSString *type = Str(mime) ?: @"text/plain"; free(mime);
        dispatch_async(dispatch_get_main_queue(), ^{
            if (![self.open containsObject:t]) return; [self.open removeObject:t]; // (stopped meanwhile: answering then would throw)
            [t didReceiveResponse:[[NSHTTPURLResponse alloc] initWithURL:url statusCode:code HTTPVersion:@"HTTP/1.1" headerFields:@{ @"Content-Type": type, @"Content-Length": @(d.length).stringValue, @"Cache-Control": @"no-cache" }]]; [t didReceiveData:d]; [t didFinish];
        });
    });
}
- (void)webView:(WKWebView *)v stopURLSchemeTask:(id<WKURLSchemeTask>)t { [self.open removeObject:t]; }
@end

/// One ear for all panels: a popup shares its opener's channel, so each message goes to the panel it came from.
@interface ArcEar : NSObject <WKScriptMessageHandler> @end
@implementation ArcEar - (void)userContentController:(WKUserContentController *)c didReceiveScriptMessage:(WKScriptMessage *)m { if ([m.webView isKindOfClass:ArcView.class]) { ArcWeb *w = ((ArcView *)m.webView).owner; [w userContentController:c didReceiveScriptMessage:m]; } } @end

/// Scripts apart from the page's own ("inside": the app's, "scripts": the user's). Pages can't see or call this channel. Each message gets an answer.
@interface ArcInsideEar : NSObject <WKScriptMessageHandlerWithReply> @end
@interface ArcWeb () - (void)inside:(WKScriptMessage *)m then:(void (^)(id, NSString *))r; @end
@implementation ArcInsideEar - (void)userContentController:(WKUserContentController *)c didReceiveScriptMessage:(WKScriptMessage *)m replyHandler:(void (^)(id, NSString *))r { if ([m.webView isKindOfClass:ArcView.class]) { ArcWeb *w = ((ArcView *)m.webView).owner; if (w) { [w inside:m then:r]; return; } } r(nil, nil); } @end
static WKContentWorld *World(int w) { return w == 1 ? WKContentWorld.defaultClientWorld : w == 2 ? [WKContentWorld worldWithName:@"arctoliteScripts"] : WKContentWorld.pageWorld; }
static NSString *Origin(WKSecurityOrigin *o) { return o.port ? [NSString stringWithFormat:@"%@://%@:%ld", o.protocol, o.host, (long)o.port] : [NSString stringWithFormat:@"%@://%@", o.protocol, o.host]; }
/// Certificates the user chose to go on with, until the app ends: "host:port fingerprint".
static NSMutableSet<NSString *> *Accepted(void) { static NSMutableSet *s; if (!s) s = [NSMutableSet new]; return s; }
static id Leaf(SecTrustRef t) { NSArray *c = t ? CFBridgingRelease(SecTrustCopyCertificateChain(t)) : nil; return c.firstObject; }
static NSString *Print(SecTrustRef t) { id c = Leaf(t); if (!c) return nil; NSData *d = CFBridgingRelease(SecCertificateCopyData((__bridge SecCertificateRef)c)); unsigned char h[CC_SHA256_DIGEST_LENGTH]; CC_SHA256(d.bytes, (CC_LONG)d.length, h); NSMutableString *s = [NSMutableString new]; for (int i = 0; i < CC_SHA256_DIGEST_LENGTH; i++) [s appendFormat:@"%02x", h[i]]; return s; }
static id Extensions; // (WKWebExtensionController, for the app that has any)

/// A link the user pressed: a script's own click() on a link long after counts for WebKit as "link activated" too, so it's also asked whether a person did it (where this WebKit can say).
static BOOL ByHand(WKNavigationAction *a) { if (a.navigationType != WKNavigationTypeLinkActivated) return NO; SEL s = NSSelectorFromString(@"_isUserInitiated"); return ![a respondsToSelector:s] || ((BOOL (*)(id, SEL))[a methodForSelector:s])(a, s); }

@implementation ArcWeb
- (void)inside:(WKScriptMessage *)m then:(void (^)(id, NSString *))r
{
    int64_t n = [self wait:^(NSString *s) { NSObject *o = nil; NSData *d = s ? [s dataUsingEncoding:NSUTF8StringEncoding] : nil; if (d) o = [NSJSONSerialization JSONObjectWithData:d options:NSJSONReadingFragmentsAllowed error:nil]; r(o ?: NSNull.null, nil); }];
    [self tell:Inside a:Json(m.body) b:[NSString stringWithFormat:@"%d %d %@", [m.world isEqual:World(2)] ? 2 : 1, m.frameInfo.mainFrame, Origin(m.frameInfo.securityOrigin)] n:n];
}
- (NSString *)tell:(int)what a:(NSString *)a b:(NSString *)b n:(double)n { if (!tell || !me) return nil; char *r = tell(me, what, a.UTF8String, b.UTF8String, n); NSString *s = Str(r); free(r); return s; }
/// Something C# answers later (web_answer), exactly once.
- (int64_t)wait:(void (^)(NSString *))then { int64_t id = ++next; self.waiting[@(id)] = [then copy]; return id; }
static BOOL Playing(WKWebView *v) { SEL s = NSSelectorFromString(@"_isPlayingAudio"); return [v respondsToSelector:s] && ((BOOL (*)(id, SEL))[v methodForSelector:s])(v, s); }
- (void)changed { WKWebView *v = self.view; [self tell:Changed a:v.URL.absoluteString b:v.title n:(v.loading ? 1 : 0) | (v.canGoBack ? 2 : 0) | (v.canGoForward ? 4 : 0) | (v.hasOnlySecureContent ? 8 : 0) | (Playing(v) ? 16 : 0)]; }
- (void)observeValueForKeyPath:(NSString *)k ofObject:(id)o change:(NSDictionary *)c context:(void *)x { if ([k isEqual:@"estimatedProgress"]) [self tell:Progress a:nil b:nil n:self.view.estimatedProgress]; else if ([k isEqual:@"fullscreenState"]) [self tell:FullScreen a:nil b:nil n:self.view.fullscreenState == WKFullscreenStateInFullscreen || self.view.fullscreenState == WKFullscreenStateEnteringFullscreen]; else [self changed]; }
static NSString *const Seen[] = { @"URL", @"title", @"loading", @"canGoBack", @"canGoForward", @"hasOnlySecureContent", @"estimatedProgress", @"fullscreenState" };
- (void)watch:(BOOL)on { for (int i = 0; i < 8; i++) if (on) [self.view addObserver:self forKeyPath:Seen[i] options:0 context:NULL]; else [self.view removeObserver:self forKeyPath:Seen[i]]; if ([self.view respondsToSelector:NSSelectorFromString(@"_isPlayingAudio")]) { if (on) [self.view addObserver:self forKeyPath:@"_isPlayingAudio" options:0 context:NULL]; else [self.view removeObserver:self forKeyPath:@"_isPlayingAudio"]; } }

// ── going places ──
- (void)webView:(WKWebView *)v decidePolicyForNavigationAction:(WKNavigationAction *)a preferences:(WKWebpagePreferences *)p decisionHandler:(void (^)(WKNavigationActionPolicy, WKWebpagePreferences *))ok
{
    if (a.shouldPerformDownload) { ok(WKNavigationActionPolicyDownload, p); return; } NSEventModifierFlags m = a.modifierFlags;
    NSString *how = [NSString stringWithFormat:@"%@%@%@%@%@", !a.targetFrame ? @"new " : a.targetFrame.mainFrame ? @"main " : @"frame ", ByHand(a) ? @"click " : @"", m & NSEventModifierFlagCommand || a.buttonNumber == 4 ? @"tab " : @"", m & NSEventModifierFlagShift ? @"shift " : @"", a.navigationType == WKNavigationTypeReload ? @"reload " : @""];
    NSString *r = [self tell:Navigating a:a.request.URL.absoluteString b:how n:a.navigationType]; if ([r isEqual:@"norules"]) { SEL q = NSSelectorFromString(@"_setContentBlockersEnabled:"); if ([p respondsToSelector:q]) ((void (*)(id, SEL, BOOL))[p methodForSelector:q])(p, q, NO); } ok([r isEqual:@"no"] ? WKNavigationActionPolicyCancel : [r isEqual:@"save"] ? WKNavigationActionPolicyDownload : WKNavigationActionPolicyAllow, p);
}
- (void)webView:(WKWebView *)v decidePolicyForNavigationResponse:(WKNavigationResponse *)r decisionHandler:(void (^)(WKNavigationResponsePolicy))ok
{
    NSHTTPURLResponse *h = [r.response isKindOfClass:NSHTTPURLResponse.class] ? (id)r.response : nil; if (r.forMainFrame) status = h ? h.statusCode : 0;
    BOOL save = !r.canShowMIMEType || [[h valueForHTTPHeaderField:@"Content-Disposition"].lowercaseString hasPrefix:@"attachment"]; ok(save ? WKNavigationResponsePolicyDownload : WKNavigationResponsePolicyAllow);
}
- (void)webView:(WKWebView *)v didCommitNavigation:(WKNavigation *)n { [self tell:Committed a:v.URL.absoluteString b:nil n:status]; }
- (void)webView:(WKWebView *)v didFinishNavigation:(WKNavigation *)n { [self tell:Finished a:v.URL.absoluteString b:nil n:status]; }
- (void)fail:(NSError *)e { if (e.code <= NSURLErrorServerCertificateHasBadDate && e.code >= NSURLErrorServerCertificateNotYetValid) [self distrust:e]; if (e.code == NSURLErrorCancelled || ([e.domain isEqual:@"WebKitErrorDomain"] && (e.code == 102 || e.code == 204))) return; /* replaced by another page, became a download, or a film plays by itself */ [self tell:Failed a:[e.userInfo[NSURLErrorFailingURLStringErrorKey] description] ?: [e.userInfo[NSURLErrorFailingURLErrorKey] absoluteString] ?: @"" b:e.localizedDescription n:e.code]; }
- (void)webView:(WKWebView *)v didFailNavigation:(WKNavigation *)n withError:(NSError *)e { [self fail:e]; }
- (void)webView:(WKWebView *)v didFailProvisionalNavigation:(WKNavigation *)n withError:(NSError *)e { [self fail:e]; }
- (void)webViewWebContentProcessDidTerminate:(WKWebView *)v { [self tell:Gone a:v.URL.absoluteString b:nil n:0]; }
/// A certificate macOS doesn't trust: what's wrong goes to C# (just before Failed), which may ask the user (web_accept).
- (void)distrust:(NSError *)e { SecTrustRef t = (__bridge SecTrustRef)e.userInfo[NSURLErrorFailingURLPeerTrustErrorKey]; NSURL *u = e.userInfo[NSURLErrorFailingURLErrorKey]; if (!t || !u) return; id c = Leaf(t); NSString *who = c ? CFBridgingRelease(SecCertificateCopySubjectSummary((__bridge SecCertificateRef)c)) : @""; [self tell:Certificate a:[NSString stringWithFormat:@"%@:%ld %@", u.host, u.port ? (long)u.port.integerValue : 443L, Print(t)] b:who n:e.code]; }
- (void)webView:(WKWebView *)v didReceiveAuthenticationChallenge:(NSURLAuthenticationChallenge *)c completionHandler:(void (^)(NSURLSessionAuthChallengeDisposition, NSURLCredential *))ok
{
    NSString *m = c.protectionSpace.authenticationMethod; if ([m isEqual:NSURLAuthenticationMethodServerTrust] && Accepted().count) { SecTrustRef t = c.protectionSpace.serverTrust; if ([Accepted() containsObject:[NSString stringWithFormat:@"%@:%ld %@", c.protectionSpace.host, (long)c.protectionSpace.port, Print(t)]]) { ok(NSURLSessionAuthChallengeUseCredential, [NSURLCredential credentialForTrust:t]); return; } }
    if (!([m isEqual:NSURLAuthenticationMethodHTTPBasic] || [m isEqual:NSURLAuthenticationMethodHTTPDigest])) { ok(NSURLSessionAuthChallengePerformDefaultHandling, nil); return; } // certificates: macOS' own judgement, unless the user went on with this very one
    int64_t id = [self wait:^(NSString *s) { NSRange r = [s rangeOfString:@"\n"]; if (!s || r.location == NSNotFound) ok(NSURLSessionAuthChallengeCancelAuthenticationChallenge, nil); else ok(NSURLSessionAuthChallengeUseCredential, [NSURLCredential credentialWithUser:[s substringToIndex:r.location] password:[s substringFromIndex:r.location + 1] persistence:NSURLCredentialPersistenceForSession]); }];
    [self tell:Login a:c.protectionSpace.host b:[NSString stringWithFormat:@"%@\n%ld\n%@", c.protectionSpace.protocol, (long)c.previousFailureCount, c.protectionSpace.realm ?: @""] n:id];
}

// ── windows, questions, permissions ──
- (WKWebView *)webView:(WKWebView *)v createWebViewWithConfiguration:(WKWebViewConfiguration *)c forNavigationAction:(WKNavigationAction *)a windowFeatures:(WKWindowFeatures *)f
{
    NSString *r = [self tell:NewWindow a:a.request.URL.absoluteString b:[NSString stringWithFormat:@"%d %d %d", a.navigationType == WKNavigationTypeLinkActivated, f.width.intValue, f.height.intValue] n:0]; if (![r isEqual:@"popup"]) return nil; // (anything else: C# has dealt with it)
    ArcWeb *w = [ArcWeb new]; [w make:c agent:self.view.customUserAgent]; [self tell:Popup a:[NSString stringWithFormat:@"%lld", (long long)(intptr_t)(__bridge_retained void *)w] b:nil n:0]; return w.view;
}
- (void)webViewDidClose:(WKWebView *)v { [self tell:Closed a:nil b:nil n:0]; }
- (void)ask:(NSString *)kind text:(NSString *)t was:(NSString *)d then:(void (^)(NSString *))then { [self tell:Dialog a:t b:[NSString stringWithFormat:@"%@\n%@", kind, d ?: @""] n:[self wait:then]]; }
- (void)webView:(WKWebView *)v runJavaScriptAlertPanelWithMessage:(NSString *)t initiatedByFrame:(WKFrameInfo *)f completionHandler:(void (^)(void))ok { [self ask:@"alert" text:t was:nil then:^(NSString *s) { ok(); }]; }
- (void)webView:(WKWebView *)v runJavaScriptConfirmPanelWithMessage:(NSString *)t initiatedByFrame:(WKFrameInfo *)f completionHandler:(void (^)(BOOL))ok { [self ask:@"confirm" text:t was:nil then:^(NSString *s) { ok(s != nil); }]; }
- (void)webView:(WKWebView *)v runJavaScriptTextInputPanelWithPrompt:(NSString *)t defaultText:(NSString *)d initiatedByFrame:(WKFrameInfo *)f completionHandler:(void (^)(NSString *))ok { [self ask:@"prompt" text:t was:d then:^(NSString *s) { ok(s); }]; }
- (void)webView:(WKWebView *)v runOpenPanelWithParameters:(WKOpenPanelParameters *)p initiatedByFrame:(WKFrameInfo *)f completionHandler:(void (^)(NSArray<NSURL *> *))ok { NSOpenPanel *o = [NSOpenPanel openPanel]; o.allowsMultipleSelection = p.allowsMultipleSelection; o.canChooseDirectories = p.allowsDirectories; if (!v.window) { ok(nil); return; } [o beginSheetModalForWindow:v.window completionHandler:^(NSModalResponse r) { ok(r == NSModalResponseOK ? o.URLs : nil); }]; }
- (void)webView:(WKWebView *)v requestMediaCapturePermissionForOrigin:(WKSecurityOrigin *)o initiatedByFrame:(WKFrameInfo *)f type:(WKMediaCaptureType)t decisionHandler:(void (^)(WKPermissionDecision))ok { [self tell:Permission a:Origin(o) b:t == WKMediaCaptureTypeCamera ? @"camera" : t == WKMediaCaptureTypeMicrophone ? @"microphone" : @"camera and microphone" n:[self wait:^(NSString *s) { ok(s ? WKPermissionDecisionGrant : WKPermissionDecisionDeny); }]]; }
- (void)userContentController:(WKUserContentController *)c didReceiveScriptMessage:(WKScriptMessage *)m
{
    if ([m.name isEqual:@"arcContext"]) { self.context = Json(m.body); return; }
    WKSecurityOrigin *o = m.frameInfo.securityOrigin; [self tell:Message a:Json(m.body) b:[NSString stringWithFormat:@"%@://%@", o.protocol, o.host] n:m.frameInfo.mainFrame];
}

// ── downloads ──
- (void)take:(WKDownload *)d { d.delegate = self; }
- (void)webView:(WKWebView *)v navigationAction:(WKNavigationAction *)a didBecomeDownload:(WKDownload *)d { [self take:d]; }
- (void)webView:(WKWebView *)v navigationResponse:(WKNavigationResponse *)r didBecomeDownload:(WKDownload *)d { [self take:d]; }
- (void)download:(WKDownload *)d decideDestinationUsingResponse:(NSURLResponse *)r suggestedFilename:(NSString *)name completionHandler:(void (^)(NSURL *))ok
{
    __block int64_t id = 0; NSString *was = objc_getAssociatedObject(d, "path"); if (was) { ok([NSURL fileURLWithPath:was]); return; } id = [self wait:^(NSString *path) { if (path) { self.downloads[@(id)] = d; objc_setAssociatedObject(d, "id", @(id), OBJC_ASSOCIATION_RETAIN); objc_setAssociatedObject(d, "path", path, OBJC_ASSOCIATION_COPY); } ok(path ? [NSURL fileURLWithPath:path] : nil); }];
    [self tell:Download a:name b:[NSString stringWithFormat:@"%@\n%lld\n%@", r.URL.absoluteString, r.expectedContentLength, r.MIMEType ?: @""] n:id];
}
- (void)done:(WKDownload *)d why:(NSString *)w { NSNumber *id = objc_getAssociatedObject(d, "id"); if (!id) return; [self.downloads removeObjectForKey:id]; [self tell:DownloadDone a:w b:nil n:id.doubleValue]; }
- (void)downloadDidFinish:(WKDownload *)d { [self done:d why:nil]; }
- (void)download:(WKDownload *)d didFailWithError:(NSError *)e resumeData:(NSData *)r { NSNumber *id = objc_getAssociatedObject(d, "id"); if (id && r) { [self keep:r of:id]; [self tell:DownloadProgress a:e.localizedDescription b:nil n:id.doubleValue]; return; } [self done:d why:e.localizedDescription]; }
/// Paused by the user, or cut off where it can go on.
- (void)keep:(NSData *)r of:(NSNumber *)id { if (!self.paused) self.paused = [NSMutableDictionary new]; self.paused[id] = r; [self.downloads removeObjectForKey:id]; }

// ── making and ending ──
- (void)make:(WKWebViewConfiguration *)c agent:(NSString *)agent
{
    self.waiting = [NSMutableDictionary new]; self.downloads = [NSMutableDictionary new]; self.view = [[ArcView alloc] initWithFrame:NSMakeRect(0, 0, 800, 600) configuration:c]; self.view.owner = self; self.view.navigationDelegate = self; self.view.UIDelegate = self; self.view.autoresizingMask = NSViewWidthSizable | NSViewHeightSizable;
    self.view.allowsMagnification = YES; self.view.allowsBackForwardNavigationGestures = YES; if (agent.length) self.view.customUserAgent = agent; self.box = [[NSView alloc] initWithFrame:self.view.frame]; self.box.wantsLayer = YES; self.box.layer.masksToBounds = YES; [self.box addSubview:self.view]; [self watch:YES];
    static ArcEar *ear; if (!ear) ear = [ArcEar new]; WKUserContentController *u = c.userContentController; for (NSString *n in @[@"arctolite", @"arcContext"]) { [u removeScriptMessageHandlerForName:n]; [u addScriptMessageHandler:ear name:n]; }
    static ArcInsideEar *in; if (!in) in = [ArcInsideEar new]; for (int i = 1; i <= 2; i++) { [u removeScriptMessageHandlerForName:@"arctolite" contentWorld:World(i)]; [u addScriptMessageHandlerWithReply:in contentWorld:World(i) name:@"arctolite"]; }
}
- (void)end { me = NULL; [self watch:NO]; self.view.navigationDelegate = nil; self.view.UIDelegate = nil; for (WKDownload *d in self.downloads.allValues) [d cancel:nil]; [self.view stopLoading]; NSDictionary *w = self.waiting.copy; [self.waiting removeAllObjects]; for (void (^then)(NSString *) in w.allValues) then(nil); [self.view removeFromSuperview]; [self.box removeFromSuperview]; }
@end

@implementation ArcView
/// Copy, paste, undo… work in the page even when the app's menu bar has no entries for them (the page itself goes first).
- (BOOL)performKeyEquivalent:(NSEvent *)e
{
    if ([super performKeyEquivalent:e]) return YES; NSResponder *f = self.window.firstResponder; if (![f isKindOfClass:NSView.class] || ![(NSView *)f isDescendantOf:self]) return NO;
    NSEventModifierFlags m = e.modifierFlags & (NSEventModifierFlagCommand | NSEventModifierFlagShift | NSEventModifierFlagOption | NSEventModifierFlagControl); NSString *k = e.charactersIgnoringModifiers.lowercaseString; NSDictionary *plain = @{ @"c": @"copy:", @"x": @"cut:", @"v": @"paste:", @"a": @"selectAll:", @"z": @"undo:" };
    NSString *a = m == NSEventModifierFlagCommand ? plain[k] : m == (NSEventModifierFlagCommand | NSEventModifierFlagShift) && [k isEqual:@"z"] ? @"redo:" : m == (NSEventModifierFlagCommand | NSEventModifierFlagShift | NSEventModifierFlagOption) && [k isEqual:@"v"] ? @"pasteAsPlainText:" : nil; if (a) return [NSApp sendAction:NSSelectorFromString(a) to:nil from:self];
    return [[self.owner tell:Keys a:[e charactersByApplyingModifiers:0] b:nil n:(m & NSEventModifierFlagOption ? 1 : 0) | (m & NSEventModifierFlagControl ? 2 : 0) | (m & NSEventModifierFlagShift ? 4 : 0) | (m & NSEventModifierFlagCommand ? 8 : 0)] isEqual:@"yes"]; // the app's own shortcuts
}
/// The page's own right-click menu, with the app's entries on top.
- (void)willOpenMenu:(NSMenu *)menu withEvent:(NSEvent *)e
{
    [super willOpenMenu:menu withEvent:e]; for (NSMenuItem *i in menu.itemArray.copy) if ([@[@"WKMenuItemIdentifierOpenLinkInNewWindow", @"WKMenuItemIdentifierDownloadLinkedFile", @"WKMenuItemIdentifierDownloadImage", @"WKMenuItemIdentifierOpenImageInNewWindow", @"WKMenuItemIdentifierOpenMediaInNewWindow", @"WKMenuItemIdentifierDownloadMedia"] containsObject:i.identifier ?: @""]) [menu removeItem:i];
    NSString *mine = [self.owner tell:MenuItems a:self.owner.context b:nil n:0]; int at = 0; for (NSString *line in [mine componentsSeparatedByString:@"\n"]) { NSArray *p = [line componentsSeparatedByString:@"\t"]; if (p.count < 2) { if (at) [menu insertItem:NSMenuItem.separatorItem atIndex:at++]; continue; } NSMenuItem *i = [[NSMenuItem alloc] initWithTitle:p[1] action:@selector(chosen:) keyEquivalent:@""]; i.target = self; i.representedObject = p[0]; [menu insertItem:i atIndex:at++]; } if (at && at < menu.numberOfItems) [menu insertItem:NSMenuItem.separatorItem atIndex:at];
}
- (void)chosen:(NSMenuItem *)i { [self.owner tell:MenuChosen a:i.representedObject b:self.owner.context n:0]; }
@end

// ── the app's own view, on top: a copy of its class that lets clicks on the page through ──
static NSHashTable<ArcWeb *> *Webs(NSView *a) { NSHashTable *t = objc_getAssociatedObject(a, "webs"); if (!t) { t = [NSHashTable weakObjectsHashTable]; objc_setAssociatedObject(a, "webs", t, OBJC_ASSOCIATION_RETAIN); } return t; }
static NSView *Through(NSView *self, SEL s, NSPoint p)
{
    NSPoint q = [self convertPoint:p fromView:self.superview]; for (ArcWeb *w in Webs(self)) if (w.box.superview == self.superview && !w.box.hidden && NSPointInRect(p, w.box.frame)) { double y = self.isFlipped ? q.y : self.bounds.size.height - q.y; if ([[w tell:Hit a:nil b:[NSString stringWithFormat:@"%.2f", y] n:q.x] isEqual:@"page"]) return nil; }
    struct objc_super up = { self, class_getSuperclass(object_getClass(self)) }; return ((NSView *(*)(struct objc_super *, SEL, NSPoint))objc_msgSendSuper)(&up, s, p);
}
static void LetThrough(NSView *a)
{
    NSString *n = [@"ArcThrough_" stringByAppendingString:NSStringFromClass(object_getClass(a))]; if ([NSStringFromClass(object_getClass(a)) hasPrefix:@"ArcThrough_"]) return;
    Class c = NSClassFromString(n); if (!c) { c = objc_allocateClassPair(object_getClass(a), n.UTF8String, 0); Method m = class_getInstanceMethod(NSView.class, @selector(hitTest:)); class_addMethod(c, @selector(hitTest:), (IMP)Through, method_getTypeEncoding(m)); objc_registerClassPair(c); } object_setClass(a, c);
}

// ───────── for C# ─────────
#define W ArcWeb *w = (__bridge ArcWeb *)h
API void web_setup(Tell t, Bytes b, Fetch f) { tell = t; give = b; fetch = f; }
/// flags: 1 private (nothing kept), 2 no JavaScript, 4 films start by themselves, 8 Web Inspector, 16 see-through background, 32 with the app's extensions. agent: the name after "Safari", or a whole one starting with "Mozilla/".
static WKWebsiteDataStore *NextStore; /// cookies and site data for the next panel (nil: the usual ones). macOS 14 or later.
API void web_store(const char *id) { NextStore = nil; if (id) if (@available(macOS 14.0, *)) { NSUUID *u = [[NSUUID alloc] initWithUUIDString:Str(id)]; if (u) NextStore = [WKWebsiteDataStore dataStoreForIdentifier:u]; } }
API void web_store_drop(const char *id) { if (@available(macOS 14.0, *)) { NSUUID *u = [[NSUUID alloc] initWithUUIDString:Str(id)]; if (u) [WKWebsiteDataStore removeDataStoreForIdentifier:u completionHandler:^(NSError *e) { }]; } }
API void *web_new(void *me, int flags, const char *agent)
{
    WKWebViewConfiguration *c = [WKWebViewConfiguration new]; c.websiteDataStore = flags & 1 ? WKWebsiteDataStore.nonPersistentDataStore : NextStore ?: WKWebsiteDataStore.defaultDataStore; c.defaultWebpagePreferences.allowsContentJavaScript = !(flags & 2); c.mediaTypesRequiringUserActionForPlayback = flags & 4 ? WKAudiovisualMediaTypeNone : WKAudiovisualMediaTypeAll;
    c.preferences.elementFullscreenEnabled = YES; c.preferences.javaScriptCanOpenWindowsAutomatically = NO; c.preferences.tabFocusesLinks = YES; NSString *a = Str(agent); if (a.length && ![a hasPrefix:@"Mozilla/"]) c.applicationNameForUserAgent = a; if (flags & 32 && Extensions) [c setValue:Extensions forKey:@"webExtensionController"]; @try { [c.preferences setValue:@YES forKey:@"allowsPictureInPictureMediaPlayback"]; } @catch (NSException *x) { } ArcPages *p = [ArcPages new]; p->me = me; [c setURLSchemeHandler:p forURLScheme:@"arctolite"];
    ArcWeb *w = [ArcWeb new]; w->me = me; [w make:c agent:[a hasPrefix:@"Mozilla/"] ? a : nil]; if (flags & 8) if (@available(macOS 13.3, *)) w.view.inspectable = YES; if (flags & 16) { [w.view setValue:@NO forKey:@"drawsBackground"]; w.view.underPageBackgroundColor = NSColor.clearColor; } return (__bridge_retained void *)w;
}
/// A window a page opened (Popup): from now on it speaks for `me`.
API void web_adopt(void *h, void *me) { W; w->me = me; }
/// A private panel that shares another's cookies (two private tabs of one window).
API void *web_beside(void *h, void *me, int flags, const char *agent) { W; void *n = web_new(me, flags | 1, agent); ArcWeb *o = (__bridge ArcWeb *)n; if (flags & 1) { WKWebViewConfiguration *c = o.view.configuration; c.websiteDataStore = w.view.configuration.websiteDataStore; [o watch:NO]; [o.view removeFromSuperview]; [o make:c agent:o.view.customUserAgent]; } return n; }
API void web_free(void *h) { ArcWeb *w = (__bridge_transfer ArcWeb *)h; [w end]; }
API void *web_view(void *h) { W; return (__bridge void *)w.view; } // WKWebView, for what only one app needs
API int web_attach(void *h, void *app) { W; NSView *a = (__bridge NSView *)app; if (!a.superview) return 0; w.app = a; [a.superview addSubview:w.box positioned:NSWindowBelow relativeTo:a]; [Webs(a) addObject:w]; LetThrough(a); return 1; }
API void web_place(void *h, double x, double y, double wd, double ht, double round, int shown)
{
    W; NSView *a = w.app; [CATransaction begin]; [CATransaction setDisableActions:YES]; if (a) w.box.frame = NSMakeRect(a.frame.origin.x + x, a.superview.isFlipped ? a.frame.origin.y + y : NSMaxY(a.frame) - y - ht, wd, ht); else w.box.frame = NSMakeRect(0, 0, wd, ht); w.view.frame = w.box.bounds; w.box.layer.cornerRadius = round; w.box.hidden = !shown; [CATransaction commit];
}
API void web_front(void *h) { W; [w.view.window makeFirstResponder:w.view]; }
API void web_back(void *h) { W; if (w.app && [w.view.window.firstResponder isKindOfClass:NSView.class] && [(NSView *)w.view.window.firstResponder isDescendantOf:w.view]) [w.view.window makeFirstResponder:w.app]; }
API int web_focused(void *h) { W; NSResponder *r = w.view.window.firstResponder; return [r isKindOfClass:NSView.class] && [(NSView *)r isDescendantOf:w.view]; }
API int web_go(void *h, const char *url, const char *from) { W; NSURL *u = [NSURL URLWithString:Str(url)]; if (!u) return 0; if (u.isFileURL) { [w.view loadFileURL:u allowingReadAccessToURL:from ? [NSURL fileURLWithPath:Str(from)] : u]; return 1; } NSMutableURLRequest *r = [NSMutableURLRequest requestWithURL:u]; if (from) [r setValue:Str(from) forHTTPHeaderField:@"Referer"]; [w.view loadRequest:r]; return 1; }
API void web_html(void *h, const char *html, const char *base) { W; [w.view loadHTMLString:Str(html) baseURL:base ? [NSURL URLWithString:Str(base)] : nil]; }
/// 0 stop, 1 reload, 2 reload everything afresh, 3 back, 4 forward, 5 pause films and sound, 6 print, 7 close open films' full screen
API void web_do(void *h, int what) { W; WKWebView *v = w.view; switch (what) { case 0: [v stopLoading]; break; case 1: [v reload]; break; case 2: [v reloadFromOrigin]; break; case 3: [v goBack]; break; case 4: [v goForward]; break; case 5: [v pauseAllMediaPlaybackWithCompletionHandler:nil]; break; case 6: { NSPrintOperation *o = [v printOperationWithPrintInfo:NSPrintInfo.sharedPrintInfo]; o.view.frame = NSMakeRect(0, 0, 595, 842); if (v.window) [o runOperationModalForWindow:v.window delegate:nil didRunSelector:nil contextInfo:nil]; break; } case 7: [v closeAllMediaPresentationsWithCompletionHandler:nil]; break; } }
/// 0 zoom, 1 pinch zoom, 2 muted, 3 dark (0 light, 1 dark, 2 as the Mac), 4 pages may open windows nobody clicked for, 5 pinch and swipe gestures
API void web_set(void *h, int what, double n) { W; WKWebView *v = w.view; if (what == 5) { v.allowsMagnification = v.allowsBackForwardNavigationGestures = n != 0; return; } if (what == 0) v.pageZoom = n; else if (what == 1) v.magnification = n; else if (what == 2) { SEL s = NSSelectorFromString(@"_setPageMuted:"); if ([v respondsToSelector:s]) ((void (*)(id, SEL, NSUInteger))[v methodForSelector:s])(v, s, n ? 1 : 0); } else if (what == 3) { v.appearance = n == 2 ? nil : [NSAppearance appearanceNamed:n ? NSAppearanceNameDarkAqua : NSAppearanceNameAqua]; if (!v.window) [v viewDidChangeEffectiveAppearance]; } else if (what == 4) v.configuration.preferences.javaScriptCanOpenWindowsAutomatically = n != 0; }
API double web_get(void *h, int what) { W; return what == 0 ? w.view.pageZoom : what == 1 ? w.view.magnification : 0; }
API void web_script(void *h, const char *js, int all, int end) { W; [w.view.configuration.userContentController addUserScript:[[WKUserScript alloc] initWithSource:Str(js) injectionTime:end ? WKUserScriptInjectionTimeAtDocumentEnd : WKUserScriptInjectionTimeAtDocumentStart forMainFrameOnly:!all]]; }
API void web_scripts_clear(void *h) { W; [w.view.configuration.userContentController removeAllUserScripts]; }
/// Runs JavaScript; the answer comes as Result (JSON, or an error in b). inside: apart from the page's own scripts, which can't see or fool it.
API void web_run(void *h, const char *js, int inside, int64_t n) { W; __weak ArcWeb *k = w; [w.view evaluateJavaScript:Str(js) inFrame:nil inContentWorld:inside ? WKContentWorld.defaultClientWorld : WKContentWorld.pageWorld completionHandler:^(id r, NSError *e) { NSString *why = e.userInfo[@"WKJavaScriptExceptionMessage"] ?: e.localizedDescription; if (e.code == WKErrorJavaScriptResultTypeIsUnsupported) why = nil; [k tell:Result a:Json(r) b:why n:n]; }]; }
API void web_answer(void *h, int64_t id, const char *text) { W; void (^then)(NSString *) = w.waiting[@(id)]; if (!then) return; [w.waiting removeObjectForKey:@(id)]; then(Str(text)); }
API void web_picture(void *h, double width, int64_t id) { W; __weak ArcWeb *k = w; WKSnapshotConfiguration *c = [WKSnapshotConfiguration new]; if (width > 0) c.snapshotWidth = @(width); [w.view takeSnapshotWithConfiguration:c completionHandler:^(NSImage *i, NSError *e) { ArcWeb *s = k; if (!s || !s->me) return; NSBitmapImageRep *r = i ? [NSBitmapImageRep imageRepWithData:i.TIFFRepresentation] : nil; NSData *d = [r representationUsingType:NSBitmapImageFileTypePNG properties:@{}]; give(s->me, id, d.bytes, d.length); }]; }
API void web_pdf(void *h, int64_t id) { W; __weak ArcWeb *k = w; [w.view createPDFWithConfiguration:nil completionHandler:^(NSData *d, NSError *e) { ArcWeb *s = k; if (s && s->me) give(s->me, id, d.bytes, d.length); }]; }
API void web_find(void *h, const char *text, int back, int exact, int64_t id) { W; __weak ArcWeb *k = w; WKFindConfiguration *c = [WKFindConfiguration new]; c.backwards = back; c.caseSensitive = exact; c.wraps = YES; [w.view findString:Str(text) withConfiguration:c completionHandler:^(WKFindResult *r) { [k tell:Result a:r.matchFound ? @"true" : @"false" b:nil n:id]; }]; }
API void web_download(void *h, const char *url) { W; NSURL *u = [NSURL URLWithString:Str(url)]; if (u) [w.view startDownloadUsingRequest:[NSURLRequest requestWithURL:u] completionHandler:^(WKDownload *d) { [w take:d]; }]; }
/// How far a download is ("got\ntotal"); asked only while somebody looks.
API int web_download_at(void *h, int64_t id, int64_t *got, int64_t *all) { W; WKDownload *d = w.downloads[@(id)]; if (!d) return 0; *got = d.progress.completedUnitCount; *all = d.progress.totalUnitCount; return 1; }
API void web_download_stop(void *h, int64_t id) { W; WKDownload *d = w.downloads[@(id)]; [d cancel:^(NSData *r) { [w done:d why:@"cancelled"]; }]; }
/// Content rules (ad blocking) in WebKit's own format: compiled once per name + version, kept by macOS. The answer comes as Result.
API void web_rules(void *h, const char *name, const char *json, int64_t id)
{
    W; __weak ArcWeb *k = w; WKContentRuleListStore *s = WKContentRuleListStore.defaultStore; NSString *n = Str(name), *j = Str(json); WKUserContentController *u = w.view.configuration.userContentController;
    void (^use)(WKContentRuleList *, NSError *) = ^(WKContentRuleList *l, NSError *e) { if (l) [u addContentRuleList:l]; [k tell:Result a:l ? @"true" : @"false" b:e.localizedDescription n:id]; };
    [s lookUpContentRuleListForIdentifier:n completionHandler:^(WKContentRuleList *l, NSError *e) { if (l || !j) use(l, e); else [s compileContentRuleListForIdentifier:n encodedContentRuleList:j completionHandler:use]; }];
}
API void web_rules_clear(void *h) { W; [w.view.configuration.userContentController removeAllContentRuleLists]; }
API void web_rules_forget(const char *name) { [WKContentRuleListStore.defaultStore removeContentRuleListForIdentifier:Str(name) completionHandler:^(NSError *e) { }]; }
/// Forgets what sites kept since a moment (seconds since 1970; 0: all). kinds: 1 cookies and site data, 2 cache.
API void web_forget(void *h, int kinds, double since, int64_t id) { W; __weak ArcWeb *k = w; NSMutableSet *t = [NSMutableSet new]; if (kinds & 1) { [t unionSet:WKWebsiteDataStore.allWebsiteDataTypes]; [t minusSet:[NSSet setWithArray:@[WKWebsiteDataTypeDiskCache, WKWebsiteDataTypeMemoryCache]]]; } if (kinds & 2) [t addObjectsFromArray:@[WKWebsiteDataTypeDiskCache, WKWebsiteDataTypeMemoryCache]]; [w.view.configuration.websiteDataStore removeDataOfTypes:t modifiedSince:[NSDate dateWithTimeIntervalSince1970:since] completionHandler:^{ [k tell:Result a:@"true" b:nil n:id]; }]; }
/// Lets WebKit work while no real window runs (off-screen checks).
API void web_pump(void) { CFRunLoopRunInMode(kCFRunLoopDefaultMode, 0.002, false); }
/// What a click at a point of the app's view would reach: 1 the page, 0 the app (self-check of the see-through view).
API int web_probe(void *app, double x, double y) { NSView *a = (__bridge NSView *)app; NSView *v = [a.superview hitTest:[a.superview convertPoint:NSMakePoint(x, a.isFlipped ? y : a.bounds.size.height - y) fromView:a]]; while (v && ![v isKindOfClass:ArcView.class]) v = v.superview; return v != nil; }

// ───────── what a whole browser needs ─────────
/// The extensions' controller (WKWebExtensionController) for panels made with flag 32.
API void web_extensions(void *controller) { Extensions = (__bridge id)controller; }
/// A script for the pages in a world: 0 the page's own, 1 the app's (inside), 2 the user's scripts. In 1 and 2, webkit.messageHandlers.arctolite.postMessage gives a promise of C#'s answer.
API void web_script_in(void *h, const char *js, int all, int end, int world) { W; [w.view.configuration.userContentController addUserScript:[[WKUserScript alloc] initWithSource:Str(js) injectionTime:end ? WKUserScriptInjectionTimeAtDocumentEnd : WKUserScriptInjectionTimeAtDocumentStart forMainFrameOnly:!all inContentWorld:World(world)]]; }
/// Goes on with this very certificate ("host:port fingerprint", from Certificate) until the app ends.
API void web_accept(const char *key) { [Accepted() addObject:Str(key)]; }
/// Whether the page's certificate is one the user went on with, and whom it's for: "0|1 name\nissuer".
API char *web_certificate(void *h)
{
    W; SecTrustRef t = w.view.serverTrust; if (!t) return NULL; NSArray *c = CFBridgingRelease(SecTrustCopyCertificateChain(t)); NSString *who = c.count ? CFBridgingRelease(SecCertificateCopySubjectSummary((__bridge SecCertificateRef)c[0])) : @"", *by = c.count > 1 ? CFBridgingRelease(SecCertificateCopySubjectSummary((__bridge SecCertificateRef)c[1])) : @""; NSURL *u = w.view.URL;
    BOOL own = [Accepted() containsObject:[NSString stringWithFormat:@"%@:%ld %@", u.host, u.port ? (long)u.port.integerValue : 443L, Print(t)]]; return strdup([NSString stringWithFormat:@"%d %@\n%@", own, who ?: @"", by ?: @""].UTF8String);
}
API void web_text_free(char *s) { free(s); }
/// The page with its back and forward pages, to bring a closed tab back as it was.
API void web_state(void *h, int64_t n) { W; NSObject *s = w.view.interactionState; NSData *d = [s isKindOfClass:NSData.class] ? (NSData *)s : nil; give(w->me, n, d.bytes, d.length); }
API int web_state_set(void *h, const void *data, int64_t n) { W; NSData *d = [NSData dataWithBytes:data length:n]; @try { w.view.interactionState = d; } @catch (NSException *x) { return 0; } return w.view.URL != nil || w.view.loading; }
/// Pausing keeps what has arrived; going on takes it from there. 0 when that isn't possible.
API void web_download_pause(void *h, int64_t id) { W; WKDownload *d = w.downloads[@(id)]; if (!d) return; [d cancel:^(NSData *r) { if (r) [w keep:r of:@(id)]; else [w done:d why:@"cancelled"]; }]; }
API int web_download_resume(void *h, int64_t id)
{
    W; NSData *r = w.paused[@(id)]; if (!r) return 0; [w.paused removeObjectForKey:@(id)];
    [w.view resumeDownloadFromResumeData:r completionHandler:^(WKDownload *d) { objc_setAssociatedObject(d, "id", @(id), OBJC_ASSOCIATION_RETAIN); w.downloads[@(id)] = d; [w take:d]; }]; return 1;
}
API void web_download_forget(void *h, int64_t id) { W; [w.paused removeObjectForKey:@(id)]; }
/// The page's source as the server sent it / the whole page with its pictures as a web archive.
API void web_source(void *h, int64_t n) { W; __weak ArcWeb *k = w; SEL s = NSSelectorFromString(@"_getMainResourceDataWithCompletionHandler:"); void (^done)(NSData *, NSError *) = ^(NSData *d, NSError *e) { ArcWeb *a = k; if (a && a->me) give(a->me, n, d.bytes, d.length); }; if ([w.view respondsToSelector:s]) ((void (*)(id, SEL, id))[w.view methodForSelector:s])(w.view, s, done); else done(nil, nil); }
API void web_archive(void *h, int64_t id) { W; __weak ArcWeb *k = w; [w.view createWebArchiveDataWithCompletionHandler:^(NSData *d, NSError *e) { ArcWeb *a = k; if (a && a->me) give(a->me, id, d.bytes, d.length); }]; }
/// Forgets one site's cookies and data (its name and the names under it).
API void web_forget_site(void *h, const char *host, int64_t id)
{
    W; __weak ArcWeb *k = w; NSString *site = Str(host).lowercaseString; WKWebsiteDataStore *s = w.view.configuration.websiteDataStore; NSSet *t = WKWebsiteDataStore.allWebsiteDataTypes;
    [s fetchDataRecordsOfTypes:t completionHandler:^(NSArray<WKWebsiteDataRecord *> *all) { NSMutableArray *mine = [NSMutableArray new]; for (WKWebsiteDataRecord *r in all) { NSString *n = r.displayName.lowercaseString; if ([n isEqual:site] || [site hasSuffix:[@"." stringByAppendingString:n]] || [n hasSuffix:[@"." stringByAppendingString:site]]) [mine addObject:r]; } [s removeDataOfTypes:t forDataRecords:mine completionHandler:^{ [k tell:Result a:@"true" b:nil n:id]; }]; }];
}
/// The Web Inspector (panels made with flag 8).
API void web_inspect(void *h) { W; SEL s = NSSelectorFromString(@"_inspector"); if (![w.view respondsToSelector:s]) return; id i = ((id (*)(id, SEL))[w.view methodForSelector:s])(w.view, s); SEL show = NSSelectorFromString(@"show"); if ([i respondsToSelector:show]) ((void (*)(id, SEL))[i methodForSelector:show])(i, show); }
/// Does "copy:", "paste:", "undo:"… where the keyboard is, if that's something of AppKit's or WebKit's (0: it's the app's own view).
API int web_act(const char *what) { SEL s = NSSelectorFromString(Str(what)); if (s == @selector(undo:) || s == @selector(redo:)) { NSResponder *r = NSApp.keyWindow.firstResponder; NSView *v = [r isKindOfClass:NSView.class] ? (NSView *)r : nil; while (v && ![v isKindOfClass:WKWebView.class]) v = v.superview; if (!v) return 0; } return [NSApp sendAction:s to:nil from:nil]; }
/// Marks a downloaded file as from the internet, as Safari does, so macOS checks it when it's opened. Addresses are left out for private tabs.
API int web_quarantine(const char *path, const char *url, const char *page)
{
    NSMutableDictionary *q = [@{ (id)kLSQuarantineTypeKey: (id)kLSQuarantineTypeWebDownload, (id)kLSQuarantineAgentNameKey: [NSBundle.mainBundle objectForInfoDictionaryKey:@"CFBundleName"] ?: @"Arctolite", (id)kLSQuarantineTimeStampKey: NSDate.date } mutableCopy]; NSURL *u = url ? [NSURL URLWithString:Str(url)] : nil, *o = page ? [NSURL URLWithString:Str(page)] : nil; if (u) q[(id)kLSQuarantineDataURLKey] = u; if (o) q[(id)kLSQuarantineOriginURLKey] = o;
    return [[NSURL fileURLWithPath:Str(path)] setResourceValue:q forKey:NSURLQuarantinePropertiesKey error:nil];
}

// ── where this Mac is: once, when asked ──
typedef void (*Where)(int64_t id, double lat, double lon, double accuracy, const char *why);
@interface ArcWhere : NSObject <CLLocationManagerDelegate> { @public Where say; int64_t id; } @property (strong) CLLocationManager *m; @property (strong) ArcWhere *me; @property BOOL waiting; @end
@implementation ArcWhere
- (void)end:(CLLocation *)l why:(NSString *)w { if (!self.me) return; say(id, l.coordinate.latitude, l.coordinate.longitude, l.horizontalAccuracy, l ? NULL : w.UTF8String); self.m.delegate = nil; [self.m stopUpdatingLocation]; self.me = nil; }
- (void)go { CLAuthorizationStatus s = self.m.authorizationStatus; if (s == kCLAuthorizationStatusNotDetermined) { if (!self.waiting) { self.waiting = YES; [self.m requestWhenInUseAuthorization]; } } else if (s == kCLAuthorizationStatusDenied || s == kCLAuthorizationStatusRestricted) [self end:nil why:@"denied"]; else [self.m requestLocation]; }
- (void)locationManagerDidChangeAuthorization:(CLLocationManager *)m { [self go]; }
- (void)locationManager:(CLLocationManager *)m didUpdateLocations:(NSArray<CLLocation *> *)l { [self end:l.lastObject why:nil]; }
- (void)locationManager:(CLLocationManager *)m didFailWithError:(NSError *)e { [self end:nil why:e.domain == kCLErrorDomain && e.code == kCLErrorDenied ? @"denied" : @"unknown"]; }
@end
API void web_where(int64_t id, Where say) { if (!CLLocationManager.locationServicesEnabled) { say(id, 0, 0, 0, "off"); return; } ArcWhere *w = [ArcWhere new]; w->say = say; w->id = id; w.me = w; w.m = [CLLocationManager new]; w.m.desiredAccuracy = kCLLocationAccuracyHundredMeters; w.m.delegate = w; /* (its first call is locationManagerDidChangeAuthorization) */ }

// ── the default browser: macOS asks the user itself ──
API int web_is_default(const char *scheme) { NSURL *u = [NSWorkspace.sharedWorkspace URLForApplicationToOpenURL:[NSURL URLWithString:[Str(scheme) stringByAppendingString:@"://example.com"]]]; return [[NSBundle bundleWithURL:u].bundleIdentifier isEqual:NSBundle.mainBundle.bundleIdentifier]; }
API void web_make_default(const char *scheme) { [NSWorkspace.sharedWorkspace setDefaultApplicationAtURL:NSBundle.mainBundle.bundleURL toOpenURLsWithScheme:Str(scheme) completionHandler:^(NSError *e) { }]; }
