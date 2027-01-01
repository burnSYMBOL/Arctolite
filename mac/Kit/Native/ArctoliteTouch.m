// Fingers on a Mac's screen (macOS 27 and newer): macOS turns a tap into a click by itself; scrolling, pinching, holding and
// dragging on a view that draws its own controls is up to the app. This only listens and tells Kit/Touch.cs, which decides.
#import <AppKit/AppKit.h>
#import <objc/runtime.h>
#define API __attribute__((visibility("default")))
/// what: 1 pan with one finger, 2 pinch, 3 hold, 4 pan with two or more. phase: 1 begins, 2 moves, 3 ends, 4 cancelled. a, b: moved since the last call (pan), speed per second when it ends; or the factor since the last call (pinch).
typedef void (*Told)(void *me, int what, int phase, double x, double y, double a, double b);

@interface ArcFingers : NSObject <NSGestureRecognizerDelegate> { @public void *me; Told told; NSPoint was[2]; double scale; } @property (weak) NSView *view; @end
@implementation ArcFingers
- (NSPoint)at:(NSGestureRecognizer *)g { NSPoint p = [g locationInView:self.view]; if (!self.view.isFlipped) p.y = self.view.bounds.size.height - p.y; return p; }
static int Phase(NSGestureRecognizer *g) { switch (g.state) { case NSGestureRecognizerStateBegan: return 1; case NSGestureRecognizerStateChanged: return 2; case NSGestureRecognizerStateEnded: return 3; case NSGestureRecognizerStateCancelled: return 4; default: return 0; } }
- (void)pan:(NSPanGestureRecognizer *)g { int f = Phase(g); if (!f || !me) return; NSPoint p = [self at:g], t = [g translationInView:self.view], v = [g velocityInView:self.view]; double s = self.view.isFlipped ? 1 : -1; int two = 0; if (@available(macOS 27.0, *)) two = g.minimumNumberOfTouches > 1; if (f == 1) { was[two] = NSZeroPoint; p.x -= t.x; p.y -= t.y * s; } /* where the finger came down */ told(me, two ? 4 : 1, f, p.x, p.y, f >= 3 ? v.x : t.x - was[two].x, f >= 3 ? v.y * s : (t.y - was[two].y) * s); was[two] = t; }
- (void)pinch:(NSMagnificationGestureRecognizer *)g { int f = Phase(g); if (!f || !me) return; NSPoint p = [self at:g]; double m = 1 + g.magnification; if (f == 1) scale = 1; told(me, 2, f, p.x, p.y, m > 0.01 ? m / scale : 1, 0); if (m > 0.01) scale = m; }
- (void)hold:(NSPressGestureRecognizer *)g { int f = Phase(g); if (!f || !me) return; NSPoint p = [self at:g]; told(me, 3, f, p.x, p.y, 0, 0); }
- (BOOL)gestureRecognizer:(NSGestureRecognizer *)a shouldRecognizeSimultaneouslyWithGestureRecognizer:(NSGestureRecognizer *)b { return [a isKindOfClass:NSPressGestureRecognizer.class] == [b isKindOfClass:NSPressGestureRecognizer.class] && a.view == b.view; } // two fingers pan and pinch at once; holding is on its own
@end

/// 1 when it listens (macOS 27 or newer).
API int touch_attach(void *app, void *me, Told told)
{
    NSView *a = (__bridge NSView *)app; if (@available(macOS 27.0, *)) {
        ArcFingers *f = [ArcFingers new]; f->me = me; f->told = told; f.view = a; objc_setAssociatedObject(a, "fingers", f, OBJC_ASSOCIATION_RETAIN);
        NSPanGestureRecognizer *p = [[NSPanGestureRecognizer alloc] initWithTarget:f action:@selector(pan:)]; p.buttonMask = 0; p.maximumNumberOfTouches = 1; NSPanGestureRecognizer *q = [[NSPanGestureRecognizer alloc] initWithTarget:f action:@selector(pan:)]; q.buttonMask = 0; q.minimumNumberOfTouches = 2; NSMagnificationGestureRecognizer *m = [[NSMagnificationGestureRecognizer alloc] initWithTarget:f action:@selector(pinch:)]; NSPressGestureRecognizer *h = [[NSPressGestureRecognizer alloc] initWithTarget:f action:@selector(hold:)]; h.buttonMask = 0; h.minimumPressDuration = 0.5;
        for (NSGestureRecognizer *g in @[p, q, m, h]) { g.allowedTouchTypes = NSTouchTypeMaskDirect; g.delegate = f; [a addGestureRecognizer:g]; } return 1;
    } return 0;
}
/// A finger that drags something is a mouse with its button down. what: 1 down, 2 dragged, 3 up, 4 right click
API void touch_mouse(void *app, int what, double x, double y)
{
    NSView *a = (__bridge NSView *)app; if (!a.window) return; NSPoint p = [a convertPoint:NSMakePoint(x, a.isFlipped ? y : a.bounds.size.height - y) toView:nil]; NSTimeInterval t = NSProcessInfo.processInfo.systemUptime; static NSInteger n = 0;
    NSEvent *(^e)(NSEventType) = ^(NSEventType k) { return [NSEvent mouseEventWithType:k location:p modifierFlags:0 timestamp:t windowNumber:a.window.windowNumber context:nil eventNumber:++n clickCount:1 pressure:k == NSEventTypeLeftMouseUp ? 0 : 1]; };
    if (what == 1) [a mouseDown:e(NSEventTypeLeftMouseDown)]; else if (what == 2) [a mouseDragged:e(NSEventTypeLeftMouseDragged)]; else if (what == 3) [a mouseUp:e(NSEventTypeLeftMouseUp)]; else { [a rightMouseDown:e(NSEventTypeRightMouseDown)]; [a rightMouseUp:e(NSEventTypeRightMouseUp)]; }
}
