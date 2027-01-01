"""Stops a build that carries somebody's own mail address: ./tools/no-email.py <folder or file> ...
Looks at every file as plain text and as UTF-16, the way .NET stores its texts."""
import os, re, subprocess, sys
HOSTS = rb"(?:gmail|googlemail|icloud|me|mac|yahoo|outlook|hotmail|live|proton|protonmail|aol|gmx)\.(?:com|me|net|de)"
plain = re.compile(rb"[A-Za-z0-9._%+-]{2,64}@" + HOSTS + rb"\b")
own = set()
for scope in ("--global", "--system"):
    r = subprocess.run(["git", "config", scope, "--get-all", "user.email"], capture_output=True).stdout.split()
    own |= {m.lower() for m in r if not m.endswith(b"@users.noreply.github.com")}
bad = 0
for root in sys.argv[1:]:
    files = [root] if os.path.isfile(root) else [os.path.join(d, f) for d, _, fs in os.walk(root) if "/obj" not in d and "/bin" not in d for f in fs]
    for f in files:
        if os.path.islink(f): continue
        b = open(f, "rb").read()
        for text in (b, b[::2], b[1::2]):  # UTF-16 is every other byte
            if plain.search(text) or any(m in text.lower() for m in own): print("A mail address is in", f); bad = 1; break
sys.exit(bad)
