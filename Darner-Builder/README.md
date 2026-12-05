# Darner Builder (unofficial, experimental)

A portable Windows x64 launcher that downloads **Darner source** and builds it
on your PC. This is an independent integration, not the Darner project or a game
download. No game content, Darner engine binary, shader cache, console SDK or
preinstalled compiler is included. Experimental: successful builds do not imply
playable gameplay.

## Screenshots

The main launcher, with separate Darner engine and GitHub launcher updates:

![Darner Builder launcher](docs/images/launcher.png)

First-time setup lets you choose the project data folder on any drive:

![First-time setup with game EXE and project data folder selection](docs/images/first-time-setup.png)

## Install

1. Download `darner-builder-VERSION-win-x64.exe` from this repository's Releases,
   or extract `darner-builder-VERSION-win-x64.zip` and open **Darner Builder.exe**.
   Keep it in a writable folder on a drive with space. No commands or .NET
   installation are needed to open the launcher. Do not run inside the ZIP.
2. Select your game EXE (optional during setup) and a **new empty project data
   folder**, preferably on the game drive. Source, compilers, builds, caches,
   runtime downloads and saves stay there. This package does not reuse someone
   else's personal Darner directories.
3. Use **Prerequisites**. Install Git, Rust/rustup, Python and Visual Studio C++
   Build Tools with Windows SDK from the official links shown. Reopen afterward.
   Native builds require these tools even though the launcher is ready to run.
4. Choose **Restore source**, then **Build engine**. The first checkout uses the
   recorded revision in `Support/Darner/upstreams.json`. **Check updates** and
   **Update engine** fetch newer source from the fixed upstream and build locally.
5. **Launch game** uses native Darner startup and saved F1 settings.
   **Preload shaders + play** opens the installed build's native shader window;
   completing preparation or selecting Play now launches the game. Quit returns
   to this launcher. Stop cancels the worker tree and retains completed entries.

The upstream is [TrustNo1/Darner](https://git.gtahub.st/TrustNo1/Darner).
The initial source reference is `47d21cd3b9196f0d476217b954a10aa12f2bc726`.
Supply only game inputs you are entitled to use. Read upstream requirements and
its asset policy. This builder does not locate or download games.

## Portable layout and inspection

Use **Folders / paths** in the main launcher to reach game, project-data and
engine paths at any time. To relocate project data, Browse to an empty destination
and choose **Apply folder**. After confirmation the launcher closes, moves source,
engines, compiler files, caches, logs and saves, then reopens at the new location.
Same-drive moves avoid a second full copy; cross-drive copies are verified before
the original data is removed. Folder changes are blocked during active tasks.
Occupied destinations and project trees containing links are refused. First-run
setup remains a shortcut for choosing the initial location.

The EXE contains this launcher's support scripts. On first run it writes them
beside itself under `Support/VERSION/`; the ZIP supplies the same files already
extracted for inspection. Altered support scripts are detected; use a fresh
folder if you want to compare an edited copy. Full C# source and exact build
scripts are in the matching `source.zip` and Git tag.

`darner-project.json` beside the EXE records the selected data folder. Paths
inside the portable folder are recorded relatively; other drives use absolute
paths. Keep the data and location file when upgrading. Data folders have an
ownership marker; missing or unrelated directories are not silently replaced.
Normal Windows/.NET runtime and installed developer tools can still use system
temporary files; large game preparation output uses the selected data drive.

Only one launcher session can use a project at a time. Full process logs stay
local; on-screen output is bounded so Stop remains responsive. No telemetry or
automatic log uploads are provided. Do not delete project links while running.

## GitHub launcher updates (OTA)

Launcher updates and upstream engine updates are independent:

- **Check updates / Update engine** obtains upstream source and builds Darner.
- **Check launcher updates / Update launcher** obtains this launcher's EXE from
  `thyaguster/experimental-runtime-launchers` GitHub Releases. Checks happen on
  startup; installation occurs only when you choose Update launcher while idle.

The updater accepts non-draft `darner-vX.Y.Z` releases, including experimental
pre-releases, from that fixed repository. It refuses older/equal versions,
unexpected asset locations, missing GitHub SHA-256 digests, incorrect sizes,
hash mismatches and mismatched EXE versions. After download it exits, replaces
only its EXE, keeps `.previous` for manual rollback and restarts. Settings,
sources, engines, caches and saves are not replaced. Each release has its own
support-file folder and reattaches to the existing data folder.

GitHub digests protect transfer integrity; they are not an independent code
signature or a guarantee of harmless code. Releases are currently unsigned.
Review source and published checksums, and trust the publishing account before
using OTA. Nothing is installed if a check/download/verification fails. A failed
replacement leaves the existing launcher; failed process startup restores the
previous EXE. Startup failures after process creation can require manual rollback.

## Build and publish

Install the **.NET 10 SDK** and run:

```powershell
.\Build-Package.ps1 -Version 0.1.2 -OutputRoot E:\DarnerRelease
```

This builds the portable EXE, tests a clean package with synthetic data (including
output flooding and child-process cancellation), and generates the EXE, folder
ZIP, matching source ZIP and `SHA256SUMS.txt`. No upstream source/build is needed
to build the launcher. Only allowlisted source/scripts and fresh compiler output
are packaged; personal runtime directories are excluded.

Publish all four assets together from the matching source tag `darner-v0.1.2`.
Mark experimental releases as pre-releases. The dedicated GitHub Actions workflow
builds the package and creates a **draft** release for review. Draft releases are
not offered by OTA. No external build/upload is performed by running the launcher.

## License and attribution

This launcher/integration is **GPL-3.0-or-later**, with corresponding source
published alongside each binary. See [LICENSE](LICENSE) and
[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). Darner and downloaded tools retain
their own licenses and attribution. No affiliation or endorsement by Darner,
Microsoft, NVIDIA or game developers/publishers is implied. No warranty.
