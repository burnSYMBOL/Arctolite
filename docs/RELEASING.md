# Releasing Arctolite

Arctolite is one exe, `Arctolite.exe`, with every Arctolite app built in. A release is that exe for x64 and ARM64, the portable zips, a source zip, their checksums and the release notes, published as a **GitHub release**. Arctolite's optional update check (*Settings › Advanced*) reads the newest release's tag; updating is opening the newer exe (it replaces the installed copy and keeps every setting).

## 1. Bump the version

- `<Version>` in `Directory.Build.props` (and `AppVersion` in `installer/Arctolite.iss` if you use the classic installer).
- Add a `## <version>` section to `CHANGELOG.md` (it becomes the release notes).

## 2. Build

```bash
./build.sh
```

Runs the tests, then writes:

| Output | What it is |
|---|---|
| `dist/arctolite-win-x64/Arctolite.exe`, `dist/arctolite-win-arm64/Arctolite.exe` | The exe (self-contained, single file) |
| `dist/arctolite-portable-win-x64/`, `dist/arctolite-portable-win-arm64/` | The same exe with `portable.txt` and `README.txt` beside it (from `installer/portable/`) |
| `dist/Arctolite-Portable-x64.zip`, `dist/Arctolite-Portable-ARM64.zip` | Those folders zipped (one folder `Arctolite-Portable-<arch>/` inside); needs `python3`, `python` or `zip` |

### Portable builds

A portable copy is the normal exe with a `portable.txt` marker beside it — no separate build. Detection is in
`src/Arctolite.Core/Install/PortableMode.cs` (tested in `tests/Arctolite.Tests/PortableModeTests.cs`); a copy is portable when:

- `portable.txt` (also `portable` or `portable.txt.txt`, or the older `ArctoliteLaunch.portable`) sits beside the exe, or
- an `ArctoliteLaunchData` folder already sits beside it (a portable copy that has run before), or
- the exe's name contains "portable" (`Arctolite-Portable.exe`), so the exe alone works too.

The installed copy (`%LOCALAPPDATA%\Programs\ArctoliteLaunch`) is never portable. A portable copy keeps its settings in
`ArctoliteLaunchData\` and the apps' data in `ArctoliteLaunchData\Apps\` beside the exe, never installs itself, never
adds a startup entry, Start menu or desktop shortcuts, taskbar pins, default-app or Open-with registrations, and its
*Reset everything* only removes its own folders, so it can run from a USB drive without touching the PC.

## 3. Make the release folder

```bash
python3 tools/Release/make_release.py --repo owner/name            # stable
python3 tools/Release/make_release.py --repo owner/name --prerelease # pre-release
```

Options: `--version 3.0.0` (default: `Directory.Build.props`), `--notes file.md` (default: that version's `CHANGELOG.md` section), `--dist`, `--out` and `--no-source`. Python 3.8+, standard library only; nothing is uploaded and no token is needed.

It writes `dist/release/v<version>/`:

| File | What it is |
|---|---|
| `Arctolite-x64.exe`, `Arctolite-ARM64.exe` | The exe for each processor, renamed for the release |
| `Arctolite-Portable-x64.zip`, `Arctolite-Portable-ARM64.zip` | The portable zips from `build.sh` |
| `Arctolite-<version>-source.zip` | `git archive` of `HEAD` (committed files only): `AGENTS.md`, `CLAUDE.md`, `README.md` and `docs/` at its root, so whoever gets the zip — a person or an AI coding agent — can find their way. The script checks they're there; commit first |
| `SHA256SUMS.txt` | The SHA-256 of every file above |
| `release-notes.md` | The release description: the changelog section, how to install or upgrade, sizes and checksums |

…and prints the exact upload steps.

## 4. Upload

1. Open `https://github.com/<owner>/<name>/releases/new`.
2. **Choose a tag:** type `v<version>` and pick *Create new tag on publish*.
3. **Title:** `Arctolite <version>`. **Description:** paste `release-notes.md`.
4. **Attach binaries:** both exes, both portable zips, the source zip and `SHA256SUMS.txt`.
5. **Pre-release:** tick *Set as a pre-release* only for `--prerelease` builds.
6. **Publish release.**

With the GitHub CLI (once installed and signed in), the script also prints the equivalent `gh release create …` line.

## Upgrading from 2.x

Up to 2.5 the launcher was **Arctolite Launch** (`ArctoliteLaunch.exe`), and each app was also released as its own exe, installed by Arctolite Home's app manager from an `arctolite-manifest.json`. 3.0 has neither the separate apps, nor Arctolite Home, nor a manifest. Opening `Arctolite.exe` on a PC with 2.x:

- closes the running `ArctoliteLaunch.exe`, installs `Arctolite.exe` in the same folder (`%LOCALAPPDATA%\Programs\ArctoliteLaunch`), moves the startup entry, Start menu and desktop shortcuts, taskbar pins, the apps' `arctolite-…:` links (notifications) and Open-with file types over to it, then deletes `ArctoliteLaunch.exe`;
- keeps the id `ArctoliteLaunch` for the data folder, single-instance lock, taskbar identity and registry entries, so settings and pins carry over;
- offers once to remove the separate apps in `%LOCALAPPDATA%\Programs\Arctolite\<App>` and Arctolite Home in `%LOCALAPPDATA%\Programs\ArctoliteHome` (their files, shortcuts and Apps & features entries; never their data).

The pure logic for this is in `src/Arctolite.Core/Install/LegacyInstalls.cs`, tested in `tests/Arctolite.Tests/LegacyInstallsTests.cs`.
