// Web extensions for Arctolite Browser: Apple's WKWebExtension (macOS 15.4 and later; everything here says "no" before that).
// The browser stays in charge: C# tells which windows and tabs exist, and is asked before anything opens, closes or gets a new permission.
#import <AppKit/AppKit.h>
#import <WebKit/WebKit.h>
#define API __attribute__((visibility("default")))
#define NEW API_AVAILABLE(macos(15.4))

/// What C# hears. ask != 0: answer with ext_answer(ask, yes).
enum { Changed = 1, OpenTab, OpenOptions, AskPermission, CloseTab, ChooseTab, GoTo, Reload, Mute, Pin, NoPopup, Zoom, Back, Forward };
typedef void (*Say)(int what, const char *extension, int64_t tab, const char *text, int64_t ask);
typedef void (*Done)(int64_t id, const char *json);
static Say Tell; static int64_t Asks; static NSMutableDictionary<NSNumber *, void (^)(BOOL)> *Waiting;
static NSString *Str(const char *s) { return s ? [NSString stringWithUTF8String:s] ?: @"" : @""; }
static int64_t Ask(void (^then)(BOOL)) { if (!Waiting) Waiting = [NSMutableDictionary new]; Waiting[@(++Asks)] = [then copy]; return Asks; }
static NSString *Json(id o) { NSData *d = [NSJSONSerialization dataWithJSONObject:o options:0 error:nil]; return d ? [[NSString alloc] initWithData:d encoding:NSUTF8StringEncoding] : @"{}"; }
static NSError *No(NSString *why) { return [NSError errorWithDomain:@"ArctoliteBrowser" code:1 userInfo:@{ NSLocalizedDescriptionKey: why }]; }

NEW @interface ArcTab : NSObject <WKWebExtensionTab> @property int64_t number, home; @property (weak) WKWebView *web; @property (copy) NSString *title; @property (copy) NSURL *url; @property BOOL active, pinned, muted, playing, loading; @property NSUInteger place; @end
NEW @interface ArcWindow : NSObject <WKWebExtensionWindow> @property int64_t number; @property CGRect frame; @end
NEW @interface ArcExtensions : NSObject <WKWebExtensionControllerDelegate, WKUIDelegate, WKNavigationDelegate, NSWindowDelegate>
@property WKWebExtensionController *controller; @property NSMutableDictionary<NSNumber *, ArcTab *> *tabs; @property NSMutableDictionary<NSNumber *, ArcWindow *> *windows; @property int64_t front; @property (weak) NSView *anchor; @property NSRect spot; @property NSMutableArray<NSWindow *> *pages; @end
static id Shared; /* (ArcExtensions) */ static BOOL Kept;
static NEW ArcExtensions *X(void) { return Shared; }
static NEW WKWebExtensionContext *Find(const char *name) { NSString *n = Str(name); for (WKWebExtensionContext *c in X().controller.extensionContexts) if ([c.uniqueIdentifier isEqual:n]) return c; return nil; }

@implementation ArcTab
- (id<WKWebExtensionWindow>)windowForWebExtensionContext:(WKWebExtensionContext *)c { return X().windows[@(self.home)]; }
- (NSUInteger)indexInWindowForWebExtensionContext:(WKWebExtensionContext *)c { return self.place; }
- (WKWebView *)webViewForWebExtensionContext:(WKWebExtensionContext *)c { return self.web; }
- (NSString *)titleForWebExtensionContext:(WKWebExtensionContext *)c { return self.title; }
- (NSURL *)urlForWebExtensionContext:(WKWebExtensionContext *)c { return self.url; }
- (BOOL)isPinnedForWebExtensionContext:(WKWebExtensionContext *)c { return self.pinned; }
- (BOOL)isMutedForWebExtensionContext:(WKWebExtensionContext *)c { return self.muted; }
- (BOOL)isPlayingAudioForWebExtensionContext:(WKWebExtensionContext *)c { return self.playing; }
- (BOOL)isLoadingCompleteForWebExtensionContext:(WKWebExtensionContext *)c { return !self.loading; }
- (BOOL)isSelectedForWebExtensionContext:(WKWebExtensionContext *)c { return self.active; }
- (CGSize)sizeForWebExtensionContext:(WKWebExtensionContext *)c { return self.web.bounds.size; }
- (double)zoomFactorForWebExtensionContext:(WKWebExtensionContext *)c { return self.web ? self.web.pageZoom : 1; }
#define DO(what, text) Tell(what, c.uniqueIdentifier.UTF8String, self.number, text, 0); ok(nil)
- (void)setPinned:(BOOL)on forWebExtensionContext:(WKWebExtensionContext *)c completionHandler:(void (^)(NSError *))ok { DO(Pin, on ? "1" : "0"); }
- (void)setMuted:(BOOL)on forWebExtensionContext:(WKWebExtensionContext *)c completionHandler:(void (^)(NSError *))ok { DO(Mute, on ? "1" : "0"); }
- (void)setZoomFactor:(double)z forWebExtensionContext:(WKWebExtensionContext *)c completionHandler:(void (^)(NSError *))ok { DO(Zoom, ([NSString stringWithFormat:@"%f", z].UTF8String)); }
- (void)loadURL:(NSURL *)u forWebExtensionContext:(WKWebExtensionContext *)c completionHandler:(void (^)(NSError *))ok { DO(GoTo, u.absoluteString.UTF8String); }
- (void)reloadFromOrigin:(BOOL)fresh forWebExtensionContext:(WKWebExtensionContext *)c completionHandler:(void (^)(NSError *))ok { DO(Reload, fresh ? "1" : "0"); }
- (void)goBackForWebExtensionContext:(WKWebExtensionContext *)c completionHandler:(void (^)(NSError *))ok { DO(Back, ""); }
- (void)goForwardForWebExtensionContext:(WKWebExtensionContext *)c completionHandler:(void (^)(NSError *))ok { DO(Forward, ""); }
- (void)activateForWebExtensionContext:(WKWebExtensionContext *)c completionHandler:(void (^)(NSError *))ok { DO(ChooseTab, ""); }
- (void)closeForWebExtensionContext:(WKWebExtensionContext *)c completionHandler:(void (^)(NSError *))ok { DO(CloseTab, ""); }
@end

@implementation ArcWindow
- (NSArray *)tabsForWebExtensionContext:(WKWebExtensionContext *)c { NSMutableArray *l = [NSMutableArray new]; for (ArcTab *t in X().tabs.allValues) if (t.home == self.number) [l addObject:t]; [l sortUsingComparator:^(ArcTab *a, ArcTab *b) { return a.place < b.place ? NSOrderedAscending : NSOrderedDescending; }]; return l; }
- (id<WKWebExtensionTab>)activeTabForWebExtensionContext:(WKWebExtensionContext *)c { for (ArcTab *t in X().tabs.allValues) if (t.home == self.number && t.active) return t; return nil; }
- (WKWebExtensionWindowType)windowTypeForWebExtensionContext:(WKWebExtensionContext *)c { return WKWebExtensionWindowTypeNormal; }
- (WKWebExtensionWindowState)windowStateForWebExtensionContext:(WKWebExtensionContext *)c { return WKWebExtensionWindowStateNormal; }
- (BOOL)isPrivateForWebExtensionContext:(WKWebExtensionContext *)c { return NO; } // (private tabs are never told of)
- (CGRect)frameForWebExtensionContext:(WKWebExtensionContext *)c { return self.frame; }
@end

@implementation ArcExtensions
- (NSArray *)webExtensionController:(WKWebExtensionController *)k openWindowsForExtensionContext:(WKWebExtensionContext *)c { NSMutableArray *l = [self.windows.allValues mutableCopy]; ArcWindow *f = self.windows[@(self.front)]; if (f) { [l removeObject:f]; [l insertObject:f atIndex:0]; } return l; }
- (id<WKWebExtensionWindow>)webExtensionController:(WKWebExtensionController *)k focusedWindowForExtensionContext:(WKWebExtensionContext *)c { return self.windows[@(self.front)]; }
/// A web page opens as a tab of the browser; a page of the extension's own in a small window (only the extension's own settings may show it).
- (void)webExtensionController:(WKWebExtensionController *)k openNewTabUsingConfiguration:(WKWebExtensionTabConfiguration *)g forExtensionContext:(WKWebExtensionContext *)c completionHandler:(void (^)(id<WKWebExtensionTab>, NSError *))ok
{
    if (!g.url) { ok(nil, No(@"Empty tabs aren't opened for extensions.")); return; } if ([g.url.scheme isEqual:c.baseURL.scheme]) { if ([g.url.host isEqual:c.baseURL.host]) [self show:g.url of:c]; ok(nil, nil); return; }
    Tell(OpenTab, c.uniqueIdentifier.UTF8String, 0, [NSString stringWithFormat:@"%@%@", g.shouldBeActive ? @"1" : @"0", g.url.absoluteString].UTF8String, 0); ok(nil, nil);
}
- (void)webExtensionController:(WKWebExtensionController *)k openOptionsPageForExtensionContext:(WKWebExtensionContext *)c completionHandler:(void (^)(NSError *))ok { if (c.optionsPageURL) [self show:c.optionsPageURL of:c]; ok(c.optionsPageURL ? nil : No(@"It has no settings.")); }
- (void)webExtensionController:(WKWebExtensionController *)k promptForPermissions:(NSSet<WKWebExtensionPermission> *)p inTab:(id<WKWebExtensionTab>)t forExtensionContext:(WKWebExtensionContext *)c completionHandler:(void (^)(NSSet<WKWebExtensionPermission> *, NSDate *))ok
{ Tell(AskPermission, c.uniqueIdentifier.UTF8String, 0, Json(@{ @"permissions": [p.allObjects sortedArrayUsingSelector:@selector(compare:)] }).UTF8String, Ask(^(BOOL yes) { ok(yes ? p : [NSSet set], nil); })); }
- (void)webExtensionController:(WKWebExtensionController *)k promptForPermissionToAccessURLs:(NSSet<NSURL *> *)u inTab:(id<WKWebExtensionTab>)t forExtensionContext:(WKWebExtensionContext *)c completionHandler:(void (^)(NSSet<NSURL *> *, NSDate *))ok
{ NSMutableArray *l = [NSMutableArray new]; for (NSURL *x in u) if (l.count < 20) [l addObject:x.absoluteString]; Tell(AskPermission, c.uniqueIdentifier.UTF8String, 0, Json(@{ @"sites": l }).UTF8String, Ask(^(BOOL yes) { ok(yes ? u : [NSSet set], nil); })); }
- (void)webExtensionController:(WKWebExtensionController *)k promptForPermissionMatchPatterns:(NSSet<WKWebExtensionMatchPattern *> *)m inTab:(id<WKWebExtensionTab>)t forExtensionContext:(WKWebExtensionContext *)c completionHandler:(void (^)(NSSet<WKWebExtensionMatchPattern *> *, NSDate *))ok
{ NSMutableArray *l = [NSMutableArray new]; for (WKWebExtensionMatchPattern *x in m) if (l.count < 20) [l addObject:x.string]; Tell(AskPermission, c.uniqueIdentifier.UTF8String, 0, Json(@{ @"sites": l }).UTF8String, Ask(^(BOOL yes) { ok(yes ? m : [NSSet set], nil); })); }
- (void)webExtensionController:(WKWebExtensionController *)k didUpdateAction:(WKWebExtensionAction *)a forExtensionContext:(WKWebExtensionContext *)c { Tell(Changed, c.uniqueIdentifier.UTF8String, 0, "", 0); }
- (void)webExtensionController:(WKWebExtensionController *)k presentPopupForAction:(WKWebExtensionAction *)a forExtensionContext:(WKWebExtensionContext *)c completionHandler:(void (^)(NSError *))ok
{
    NSView *v = self.anchor; if (!v.window.visible) { Tell(NoPopup, c.uniqueIdentifier.UTF8String, 0, "", 0); ok(nil); return; } a.popupWebView.UIDelegate = self; [a.popupPopover showRelativeToRect:self.spot ofView:v preferredEdge:v.flipped ? NSRectEdgeMaxY : NSRectEdgeMinY]; ok(nil);
}
/// Native programs aren't reached: an extension can't start or talk to anything on the Mac.
- (void)webExtensionController:(WKWebExtensionController *)k sendMessage:(id)m toApplicationWithIdentifier:(NSString *)i forExtensionContext:(WKWebExtensionContext *)c replyHandler:(void (^)(id, NSError *))ok { ok(nil, No(@"Arctolite Browser doesn't connect extensions with apps.")); }
- (void)webExtensionController:(WKWebExtensionController *)k connectUsingMessagePort:(WKWebExtensionMessagePort *)p forExtensionContext:(WKWebExtensionContext *)c completionHandler:(void (^)(NSError *))ok { ok(No(@"Arctolite Browser doesn't connect extensions with apps.")); }

/// The extension's own page (settings) in a window. (Real windows only.)
- (void)show:(NSURL *)u of:(WKWebExtensionContext *)c
{
    Tell(OpenOptions, c.uniqueIdentifier.UTF8String, 0, u.absoluteString.UTF8String, 0); WKWebViewConfiguration *g = c.webViewConfiguration; if (!g || !self.anchor.window.visible) return; WKWebView *w = [[WKWebView alloc] initWithFrame:NSMakeRect(0, 0, 760, 620) configuration:g]; w.UIDelegate = self; w.navigationDelegate = self;
    NSWindow *n = [[NSWindow alloc] initWithContentRect:w.frame styleMask:NSWindowStyleMaskTitled | NSWindowStyleMaskClosable | NSWindowStyleMaskResizable | NSWindowStyleMaskMiniaturizable backing:NSBackingStoreBuffered defer:NO]; n.releasedWhenClosed = NO; n.title = c.webExtension.displayName ?: @"Extension"; n.contentView = w; n.delegate = self; if (!self.pages) self.pages = [NSMutableArray new]; [self.pages addObject:n]; [w loadRequest:[NSURLRequest requestWithURL:u]]; [n center]; [n makeKeyAndOrderFront:nil];
}
- (void)windowWillClose:(NSNotification *)n { NSWindow *w = n.object; dispatch_async(dispatch_get_main_queue(), ^{ w.contentView = nil; [self.pages removeObject:w]; }); }
/// Links in an extension's page or popup: its own stay there, the web's go to the browser, anything else nowhere.
- (void)webView:(WKWebView *)v decidePolicyForNavigationAction:(WKNavigationAction *)a decisionHandler:(void (^)(WKNavigationActionPolicy))ok
{ NSURL *u = a.request.URL; WKWebExtensionContext *c = [self.controller extensionContextForURL:u]; if (c || !a.targetFrame.mainFrame || [u.scheme isEqual:@"about"]) { ok(WKNavigationActionPolicyAllow); return; } ok(WKNavigationActionPolicyCancel); if ([u.scheme hasPrefix:@"http"]) Tell(OpenTab, "", 0, [@"1" stringByAppendingString:u.absoluteString].UTF8String, 0); }
- (WKWebView *)webView:(WKWebView *)v createWebViewWithConfiguration:(WKWebViewConfiguration *)g forNavigationAction:(WKNavigationAction *)a windowFeatures:(WKWindowFeatures *)f { NSURL *u = a.request.URL; if ([u.scheme hasPrefix:@"http"]) Tell(OpenTab, "", 0, [@"1" stringByAppendingString:u.absoluteString].UTF8String, 0); return nil; }
@end

/// The controller for the web panels (Kit: web_extensions), or null before macOS 15.4. keep: extensions' settings stay between runs.
API void *ext_start(Say say, int keep)
{
    Tell = say; Kept = keep != 0; if (@available(macOS 15.4, *)) { if (!Shared) { ArcExtensions *x = [ArcExtensions new]; x.tabs = [NSMutableDictionary new]; x.windows = [NSMutableDictionary new]; WKWebExtensionControllerConfiguration *c = keep ? WKWebExtensionControllerConfiguration.defaultConfiguration : WKWebExtensionControllerConfiguration.nonPersistentConfiguration; x.controller = [[WKWebExtensionController alloc] initWithConfiguration:c]; x.controller.delegate = x; Shared = x; } return (__bridge void *)X().controller; } return NULL;
}
static NEW NSDictionary *About(WKWebExtension *e)
{
    NSMutableArray *sites = [NSMutableArray new]; for (WKWebExtensionMatchPattern *m in e.allRequestedMatchPatterns) [sites addObject:m.string]; NSMutableArray *errors = [NSMutableArray new]; for (NSError *x in e.errors) if (errors.count < 10) [errors addObject:x.localizedDescription ?: @""];
    return @{ @"name": e.displayName ?: @"", @"version": e.displayVersion ?: @"", @"about": e.displayDescription ?: @"", @"permissions": [e.requestedPermissions.allObjects sortedArrayUsingSelector:@selector(compare:)], @"sites": [sites sortedArrayUsingSelector:@selector(compare:)], @"errors": errors, @"options": @(e.hasOptionsPage), @"all": @([sites containsObject:@"<all_urls>"] || [sites containsObject:@"*://*/*"]) };
}
/// Reads an extension's folder without running it: {name, version, about, permissions, sites, errors, options} or {error}.
API void ext_read(const char *folder, int64_t id, Done done) { if (@available(macOS 15.4, *)) { [WKWebExtension extensionWithResourceBaseURL:[NSURL fileURLWithPath:Str(folder) isDirectory:YES] completionHandler:^(WKWebExtension *e, NSError *x) { dispatch_async(dispatch_get_main_queue(), ^{ done(id, Json(e ? About(e) : @{ @"error": x.localizedDescription ?: @"?" }).UTF8String); }); }]; } else done(id, "{\"error\":\"macOS 15.4 is needed\"}"); }
/// Starts one, with everything its manifest asks for (the user agreed to that list when adding it).
API void ext_load(const char *folder, const char *name, int inspect, int64_t id, Done done)
{
    if (@available(macOS 15.4, *)) { NSString *n = Str(name); [WKWebExtension extensionWithResourceBaseURL:[NSURL fileURLWithPath:Str(folder) isDirectory:YES] completionHandler:^(WKWebExtension *e, NSError *x) { dispatch_async(dispatch_get_main_queue(), ^{
        if (!e) { done(id, Json(@{ @"error": x.localizedDescription ?: @"?" }).UTF8String); return; } WKWebExtensionContext *c = [WKWebExtensionContext contextForExtension:e]; c.uniqueIdentifier = n; c.baseURL = [NSURL URLWithString:[NSString stringWithFormat:@"webkit-extension://%@", n]]; c.inspectable = inspect != 0; c.hasAccessToPrivateData = !Kept; /* (without storage every page counts as private: only in checks; the browser's private tabs never carry the controller) */
        for (WKWebExtensionPermission p in e.requestedPermissions) [c setPermissionStatus:WKWebExtensionContextPermissionStatusGrantedExplicitly forPermission:p]; for (WKWebExtensionMatchPattern *m in e.allRequestedMatchPatterns) [c setPermissionStatus:WKWebExtensionContextPermissionStatusGrantedExplicitly forMatchPattern:m];
        NSError *bad = nil; if (![X().controller loadExtensionContext:c error:&bad]) { done(id, Json(@{ @"error": bad.localizedDescription ?: @"?" }).UTF8String); return; } done(id, Json(About(e)).UTF8String); }); }]; } else done(id, "{\"error\":\"macOS 15.4 is needed\"}");
}
API void ext_unload(const char *name) { if (@available(macOS 15.4, *)) { WKWebExtensionContext *c = Find(name); if (c) [X().controller unloadExtensionContext:c error:nil]; } }
/// Everything it stored goes too.
API void ext_forget(const char *name, int64_t id, Done done) { if (@available(macOS 15.4, *)) { WKWebExtensionContext *c = Find(name); if (!c) { done(id, "{}"); return; } NSSet *all = WKWebExtensionController.allExtensionDataTypes; [X().controller fetchDataRecordOfTypes:all forExtensionContext:c completionHandler:^(WKWebExtensionDataRecord *r) { if (!r) { done(id, "{}"); return; } [X().controller removeDataOfTypes:all fromDataRecords:@[r] completionHandler:^{ done(id, "{}"); }]; }]; } else done(id, "{}"); }

API void ext_window(int64_t n, double x, double y, double w, double h, int front) { if (@available(macOS 15.4, *)) { ArcWindow *a = X().windows[@(n)]; BOOL new = !a; if (new) { a = [ArcWindow new]; a.number = n; X().windows[@(n)] = a; } a.frame = CGRectMake(x, y, w, h); if (new) [X().controller didOpenWindow:a]; if (front && X().front != n) { X().front = n; [X().controller didFocusWindow:a]; } } }
API void ext_window_gone(int64_t n) { if (@available(macOS 15.4, *)) { ArcWindow *a = X().windows[@(n)]; if (!a) return; [X().windows removeObjectForKey:@(n)]; [X().controller didCloseWindow:a]; if (X().front == n) X().front = X().windows.allKeys.firstObject.longLongValue; } }
/// flags: 1 in front, 2 pinned, 4 muted, 8 playing, 16 loading. web: the WKWebView, or null for a tab at rest.
API void ext_tab(int64_t n, int64_t window, void *web, const char *url, const char *title, int flags, int place)
{
    if (@available(macOS 15.4, *)) {
        ArcTab *t = X().tabs[@(n)]; BOOL new = !t; if (new) { t = [ArcTab new]; t.number = n; X().tabs[@(n)] = t; } WKWebExtensionTabChangedProperties ch = 0; NSURL *u = [NSURL URLWithString:Str(url)]; NSString *s = Str(title); t.web = (__bridge WKWebView *)web; t.home = window; t.place = place;
        if (![u isEqual:t.url] && u != t.url) ch |= WKWebExtensionTabChangedPropertiesURL; if (![s isEqual:t.title]) ch |= WKWebExtensionTabChangedPropertiesTitle; if (!!(flags & 2) != t.pinned) ch |= WKWebExtensionTabChangedPropertiesPinned; if (!!(flags & 4) != t.muted) ch |= WKWebExtensionTabChangedPropertiesMuted; if (!!(flags & 8) != t.playing) ch |= WKWebExtensionTabChangedPropertiesPlayingAudio; if (!!(flags & 16) != t.loading) ch |= WKWebExtensionTabChangedPropertiesLoading;
        t.url = u; t.title = s; t.pinned = !!(flags & 2); t.muted = !!(flags & 4); t.playing = !!(flags & 8); t.loading = !!(flags & 16); if (new) [X().controller didOpenTab:t]; else if (ch) [X().controller didChangeTabProperties:ch forTab:t];
        if (flags & 1 && !t.active) { ArcTab *old = nil; for (ArcTab *o in X().tabs.allValues) if (o != t && o.home == window && o.active) { o.active = NO; old = o; } t.active = YES; [X().controller didActivateTab:t previousActiveTab:old]; } else if (!(flags & 1)) t.active = NO;
    }
}
API void ext_tab_gone(int64_t n) { if (@available(macOS 15.4, *)) { ArcTab *t = X().tabs[@(n)]; if (!t) return; [X().tabs removeObjectForKey:@(n)]; [X().controller didCloseTab:t windowIsClosing:NO]; } }

/// Its button for a tab: {label, badge, on, popup}; null when it has none.
API void ext_button(const char *name, int64_t tab, int64_t id, Done done) { if (@available(macOS 15.4, *)) { WKWebExtensionContext *c = Find(name); WKWebExtensionAction *a = [c actionForTab:X().tabs[@(tab)]]; done(id, a ? Json(@{ @"label": a.label ?: @"", @"badge": a.badgeText ?: @"", @"on": @(a.enabled), @"popup": @(a.presentsPopup) }).UTF8String : "null"); } else done(id, "null"); }
typedef void (*Bytes)(int64_t id, const void *p, int64_t n);
/// Its picture as PNG.
API void ext_icon(const char *name, int64_t tab, double size, int64_t id, Bytes done)
{
    if (@available(macOS 15.4, *)) { WKWebExtensionContext *c = Find(name); NSImage *i = [[c actionForTab:X().tabs[@(tab)]] iconForSize:CGSizeMake(size, size)] ?: [c.webExtension iconForSize:CGSizeMake(size, size)]; if (i) { NSBitmapImageRep *r = [[NSBitmapImageRep alloc] initWithBitmapDataPlanes:NULL pixelsWide:size pixelsHigh:size bitsPerSample:8 samplesPerPixel:4 hasAlpha:YES isPlanar:NO colorSpaceName:NSDeviceRGBColorSpace bytesPerRow:0 bitsPerPixel:0]; [NSGraphicsContext saveGraphicsState]; NSGraphicsContext.currentContext = [NSGraphicsContext graphicsContextWithBitmapImageRep:r]; [i drawInRect:NSMakeRect(0, 0, size, size)]; [NSGraphicsContext restoreGraphicsState]; NSData *d = [r representationUsingType:NSBitmapImageFileTypePNG properties:@{}]; done(id, d.bytes, d.length); return; } } done(id, NULL, 0);
}
/// A click on its button: its popup opens under it (view and rectangle, from the top left), or it does its work.
API void ext_click(const char *name, int64_t tab, void *view, double x, double y, double w, double h) { if (@available(macOS 15.4, *)) { WKWebExtensionContext *c = Find(name); ArcTab *t = X().tabs[@(tab)]; NSView *v = (__bridge NSView *)view; X().anchor = v; X().spot = NSMakeRect(x, v.flipped ? y : v.bounds.size.height - y - h, w, h); if (t) [c userGesturePerformedInTab:t]; [c performActionForTab:t]; } }
/// An extension's own entries for a tab: [{ext, text, on, checked, sub, line}], in order; where 0: the tab's menu, 1: its button. They stay valid until the next call.
static NSMutableArray<NSMenuItem *> *Entries;
static NEW NSArray *List(NSArray<NSMenuItem *> *l, int deep) { NSMutableArray *o = [NSMutableArray new]; for (NSMenuItem *i in l) { if (o.count >= 60) break; if (i.hidden) continue; if (i.separatorItem) { [o addObject:@{ @"line": @YES }]; continue; } NSMutableDictionary *d = [@{ @"n": @(Entries.count), @"text": i.title ?: @"", @"on": @(i.enabled), @"checked": i.state == NSControlStateValueOn ? @YES : @NO } mutableCopy]; [Entries addObject:i]; if (i.submenu && deep < 4) d[@"sub"] = List(i.submenu.itemArray, deep + 1); [o addObject:d]; } return o; }
API void ext_menu(int64_t tab, const char *only, int64_t id, Done done) { if (@available(macOS 15.4, *)) { Entries = [NSMutableArray new]; NSMutableArray *o = [NSMutableArray new]; ArcTab *t = X().tabs[@(tab)]; NSString *n = Str(only); if (t) for (WKWebExtensionContext *c in X().controller.extensionContexts) { if (n.length && ![c.uniqueIdentifier isEqual:n]) continue; NSArray *l = List(n.length ? [c actionForTab:t].menuItems : [c menuItemsForTab:t], 0); if (l.count) [o addObject:@{ @"ext": c.uniqueIdentifier, @"items": l }]; } done(id, Json(o).UTF8String); } else done(id, "[]"); }
/// Does one of them.
API void ext_menu_do(int n) { if (n < 0 || n >= (int)Entries.count) return; NSMenuItem *i = Entries[n]; if (i.enabled && i.action && i.target) ((void (*)(id, SEL, id))[i.target methodForSelector:i.action])(i.target, i.action, i); }
API void ext_options(const char *name, void *view) { if (@available(macOS 15.4, *)) { WKWebExtensionContext *c = Find(name); X().anchor = (__bridge NSView *)view; if (c.optionsPageURL) [X() show:c.optionsPageURL of:c]; } }
API void ext_answer(int64_t ask, int yes) { void (^then)(BOOL) = Waiting[@(ask)]; [Waiting removeObjectForKey:@(ask)]; if (then) then(yes != 0); }
/// Problems it ran into, for its page in the browser.
API void ext_errors(const char *name, int64_t id, Done done) { if (@available(macOS 15.4, *)) { NSMutableArray *l = [NSMutableArray new]; for (NSError *e in Find(name).errors) if (l.count < 10) [l addObject:e.localizedDescription ?: @""]; done(id, Json(l).UTF8String); } else done(id, "[]"); }
/// For the checks: runs JavaScript in its popup, which stays off-screen.
API void ext_popup_run(const char *name, int64_t tab, const char *js, int64_t n, Done done) { if (@available(macOS 15.4, *)) { WKWebView *v = [Find(name) actionForTab:X().tabs[@(tab)]].popupWebView; if (!v) { done(n, "null"); return; } [v evaluateJavaScript:Str(js) completionHandler:^(id r, NSError *e) { done(n, Json(@[e ? e.localizedDescription : r ?: NSNull.null]).UTF8String); }]; } else done(n, "null"); }
