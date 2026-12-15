#!/usr/bin/env python3
"""Makes an Arctolite release for GitHub: Arctolite-x64.exe, Arctolite-ARM64.exe, Arctolite-Portable-x64.zip,
Arctolite-Portable-ARM64.zip, Arctolite-<version>-source.zip, SHA256SUMS.txt and release-notes.md.

Reads dist/arctolite-win-x64/Arctolite.exe, dist/arctolite-win-arm64/Arctolite.exe and the portable zips
dist/Arctolite-Portable-x64.zip / -ARM64.zip (all made by ./build.sh) and the version from Directory.Build.props.
The source zip is `git archive` of HEAD (AGENTS.md, CLAUDE.md, README.md and docs/ at its root, for people and AI
coding agents who get the zip instead of the repository); --no-source skips it. Writes everything into one folder (default dist/release/v<version>), ready to
upload to a GitHub release tagged v<version>, and prints the exact upload steps.

Arctolite is one exe with every Arctolite app built in. Its update check (Settings > Advanced) reads the newest
release's tag on GitHub; updating is opening the newer exe.

Usage:
  python3 tools/Release/make_release.py --repo owner/name [--prerelease] [--version 3.0.0] [--notes notes.md] [--no-source]
Python 3.8+, standard library only. Nothing is uploaded and no key or token is needed.
"""
import argparse
import hashlib
import os
import re
import shutil
import subprocess
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))

# (build.sh's output folder, the file name in the release)
BUILDS = [("arctolite-win-x64", "Arctolite-x64.exe"), ("arctolite-win-arm64", "Arctolite-ARM64.exe")]
# build.sh's portable zips (Arctolite.exe + portable.txt + README.txt in a folder), published under the same name
PORTABLE = ["Arctolite-Portable-x64.zip", "Arctolite-Portable-ARM64.zip"]
# Files the source zip must have at its root (onboarding for people and AI coding agents)
SOURCE_ROOT_FILES = ["AGENTS.md", "CLAUDE.md", "README.md", "docs/ARCHITECTURE.md"]


def source_zip(dst):
    """git archive of HEAD (committed files only) with AGENTS.md etc. at the zip's root. Returns an error or None."""
    import zipfile
    try:
        subprocess.run(["git", "-C", ROOT, "archive", "--format=zip", "-o", dst, "HEAD"], check=True,
                       stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    except (OSError, subprocess.CalledProcessError) as e:
        return "git archive failed: %s" % (getattr(e, "stderr", b"") or str(e))
    with zipfile.ZipFile(dst) as z:
        names = set(z.namelist())
    missing = [f for f in SOURCE_ROOT_FILES if f not in names]
    return ("source zip lacks " + ", ".join(missing) + " (commit them first)") if missing else None


def read(path):
    with open(path, encoding="utf-8") as f:
        return f.read()


def suite_version():
    m = re.search(r"<Version>([^<]+)</Version>", read(os.path.join(ROOT, "Directory.Build.props")))
    return m.group(1).strip() if m else "0.0.0"


def sha256(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def size_text(n):
    return "%.1f MB" % (n / 1048576.0)


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--repo", default=os.environ.get("ARCTOLITE_REPO", "arctolite/arctolite"), help="GitHub owner/name (default arctolite/arctolite)")
    ap.add_argument("--version", default=None, help="version (default: Directory.Build.props)")
    ap.add_argument("--prerelease", action="store_true", help="mark as a pre-release")
    ap.add_argument("--dist", default=os.path.join(ROOT, "dist"), help="where build.sh put the exes")
    ap.add_argument("--out", default=None, help="output folder (default dist/release/v<version>)")
    ap.add_argument("--notes", default=None, help="a Markdown file with this release's notes (default: the CHANGELOG section)")
    ap.add_argument("--no-source", action="store_true", help="don't add the source zip (git archive of HEAD)")
    args = ap.parse_args()

    if not re.match(r"^[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9._-]{1,100}$", args.repo):
        sys.exit("--repo must be owner/name")
    version = args.version or suite_version()
    tag = "v" + version
    out = os.path.abspath(args.out or os.path.join(args.dist, "release", tag))

    notes_text = ""
    if args.notes:
        notes_text = read(args.notes).strip()
    else:
        changelog = os.path.join(ROOT, "CHANGELOG.md")
        if os.path.exists(changelog):
            m = re.search(r"^## \[?" + re.escape(version) + r"\]?.*?$(.*?)(?=^## |\Z)", read(changelog), re.M | re.S)
            if m:
                notes_text = m.group(1).strip()

    files, missing = [], []
    for folder, name in BUILDS:
        src = os.path.join(args.dist, folder, "Arctolite.exe")
        if not os.path.exists(src):
            missing.append(os.path.relpath(src, ROOT))
            continue
        files.append((src, name))
    for name in PORTABLE:
        src = os.path.join(args.dist, name)
        if not os.path.exists(src):
            missing.append(os.path.relpath(src, ROOT))
            continue
        files.append((src, name))
    if not any(n.endswith(".exe") for _, n in files):
        sys.exit("No exes found under %s. Run ./build.sh first." % args.dist)

    os.makedirs(out, exist_ok=True)
    rows = []
    for src, name in files:
        dst = os.path.join(out, name)
        shutil.copyfile(src, dst)
        rows.append((name, os.path.getsize(dst), sha256(dst)))
    if not args.no_source:
        name = "Arctolite-%s-source.zip" % version
        dst = os.path.join(out, name)
        err = source_zip(dst)
        if err:
            if os.path.exists(dst):
                os.remove(dst)
            missing.append(name + " (" + err + ")")
        else:
            rows.append((name, os.path.getsize(dst), sha256(dst)))

    with open(os.path.join(out, "SHA256SUMS.txt"), "w", encoding="utf-8") as f:
        for name, _, digest in rows:
            f.write("%s  %s\n" % (digest, name))

    with open(os.path.join(out, "release-notes.md"), "w", encoding="utf-8") as f:
        f.write("# Arctolite %s\n\n" % version)
        if notes_text:
            f.write(notes_text + "\n\n")
        f.write("## Install\n\n")
        f.write("Download **Arctolite-x64.exe** (most PCs) or **Arctolite-ARM64.exe** (ARM PCs such as Snapdragon) and open it. "
                "Every Arctolite app is built in; it installs itself per user, without administrator rights.\n\n")
        f.write("Upgrading from Arctolite Launch: just open the new exe. It replaces ArctoliteLaunch.exe (your settings, "
                "pins and shortcuts carry over) and offers once to remove the separate app copies and Arctolite Home "
                "that earlier versions installed.\n\n")
        if any(n.startswith("Arctolite-Portable") for n, _, _ in rows):
            f.write("## Portable\n\n")
            f.write("**Arctolite-Portable-x64.zip** / **Arctolite-Portable-ARM64.zip**: unzip anywhere (a USB drive works) "
                    "and run Arctolite.exe. All settings and app data stay in the ArctoliteLaunchData folder beside it; it "
                    "never installs itself and never registers with Windows (no startup entry, shortcuts or default apps). "
                    "Keep portable.txt next to the exe. To update, replace Arctolite.exe with the newer one.\n\n")
        if any(n.endswith("-source.zip") for n, _, _ in rows):
            f.write("## Source\n\n")
            f.write("**Arctolite-%s-source.zip** is the source code. Start with README.md; AGENTS.md (and docs/ARCHITECTURE.md) "
                    "explain the layout, build and conventions for anyone, people or AI coding agents, adding or "
                    "changing features.\n\n" % version)
        f.write("## Downloads\n\n| File | Size | SHA-256 |\n|---|---|---|\n")
        for name, size, digest in rows:
            f.write("| %s | %s | `%s` |\n" % (name, size_text(size), digest))
        f.write("\nThe checksums are also in `SHA256SUMS.txt`.\n")

    print("Release %s for %s: %d file(s) -> %s" % (tag, args.repo, len(rows), out))
    if missing:
        print("\nNot built (skipped): " + ", ".join(missing))
    print("""
Upload it (GitHub's website; nothing here needs a token):
  1. Open https://github.com/{repo}/releases/new
  2. "Choose a tag": type {tag} and pick "Create new tag: {tag} on publish" (target: main).
  3. Release title: Arctolite {version}
  4. Description: paste the contents of
       {out}/release-notes.md
  5. Drag every file from {out} into "Attach binaries":
       {names} and SHA256SUMS.txt
  6. {pre}
  7. Click "Publish release". Arctolite's "Check for updates" now sees {version}.

With the GitHub CLI instead (once installed and signed in with `gh auth login`):
  gh release create {tag} --repo {repo} --title "Arctolite {version}" --notes-file "{out}/release-notes.md"{preflag} "{out}"/*.exe "{out}"/*.zip "{out}/SHA256SUMS.txt"
""".format(
        repo=args.repo, tag=tag, version=version, out=out, names=", ".join(r[0] for r in rows),
        pre='Tick "Set as a pre-release".' if args.prerelease else 'Leave "Set as a pre-release" unticked ("Set as the latest release" stays ticked).',
        preflag=" --prerelease" if args.prerelease else ""))


if __name__ == "__main__":
    main()
