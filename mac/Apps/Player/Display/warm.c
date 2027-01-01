// Starts VLC once so that it writes down what its modules can do (plugins.dat): with that list the player starts in a
// few hundredths of a second instead of most of one. Run after the modules are signed: a changed file makes the list stale.
#include <stdio.h>
#include <stdlib.h>
#include <dlfcn.h>
int main(int n, char **a)
{
    if (n < 2) return 2; char p[4096]; snprintf(p, sizeof p, "%s/plugins", a[1]); setenv("VLC_PLUGIN_PATH", p, 1); snprintf(p, sizeof p, "%s/lib/libvlccore.dylib", a[1]); if (!dlopen(p, RTLD_NOW | RTLD_GLOBAL)) { puts(dlerror()); return 1; } snprintf(p, sizeof p, "%s/lib/libvlc.dylib", a[1]); void *v = dlopen(p, RTLD_NOW); if (!v) { puts(dlerror()); return 1; }
    void *(*make)(int, const char *const *) = dlsym(v, "libvlc_new"); void (*end)(void *) = dlsym(v, "libvlc_release"); const char *args[] = { "--quiet", "--reset-plugins-cache" }; void *i = make(2, args); if (!i) return 1; end(i); return 0;
}
