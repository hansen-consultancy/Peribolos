# Changelog

What changed in each release of Peribolos, written for the people who use it. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/). Versions follow
[Semantic Versioning](https://semver.org/) and are tagged `v<version>`. Each release's notes on
GitHub are its section below.

## [Unreleased]

## [0.1.4] - 2026-11-30

### Fixed

- **Drive-root grants and host-only state checks.** `PolicyRenderer` now refuses a drive-root grant
  (such as `C:\`) on the drive holding Peribolos's folders, user definitions (`%LOCALAPPDATA%\Peribolos\apps`), other apps' container
  folders, and `captureDenials` paths targeting Peribolos's own folders.
- **Profile seeding and concurrent launches.** `launch` writes a per-launch policy file and ignores
  pre-existing sandboxes when copying `profileFiles`, so a launch no longer seeds an already running
  container's profile or rewrites another launch's policy. Two launches started at the same moment
  can still pick each other's profile.
- **Tray stability and idle CPU.** The WinEvent hook skips Peribolos's own glow windows and ignores
  unrelated window events, `Glow` handles empty/closing window bounds without crashing, and icons
  and process handles are disposed cleanly.
- **CLI and definition parsing.** `check` and `new` honour `--json`, malformed definitions with
  `null` or wrong-typed entries are skipped cleanly (including during install/update shortcut
  hooks), and `denials` classifies read denials inside read-only grants and nested read-write grants
  accurately.

## [0.1.3] - 2026-11-30

### Added

- **Peribolos updates itself.** The tray downloads a new release in the background and installs it
  when it exits, or from *Restart to update*; never while a contained app runs.
- **Shortcuts survive updates and reinstalls.** `shortcut <app> --remove` removes one for good.
- **`*` segments in `profileFiles`** host paths, for folder names generated per user.
- **`launch <app> <file...>`** opens files outside the app's grants: each is granted to that launch
  only, read-only unless the definition sets `"openFiles": "readwrite"`. Notepad++ does.

### Fixed

- **LINQPad 9 is licensed contained.** Your licence needs two more files than `license.xml`:
  its cache token and a file LINQPad keeps in .NET's IsolatedStorage. All three are copied in.

## [0.1.2] - 2026-11-29

### Added

- **Commands for writing and troubleshooting definitions**: `apps`, `render`, `check`, `new` and
  `denials`, in plain text or JSON, for you or a coding agent.
- **`profileFiles`** in app definitions: host files copied into the container's own LocalAppData,
  which is a new, empty profile every launch.
- **Notepad++** definition: edits your Documents, offline.

### Fixed

- **An invalid definition no longer stops Peribolos**: it is skipped, and named when you launch or
  run a command.
- **LINQPad 9 uses your licence**: it gets a copy of `license.xml` at launch.

### Changed

- **LINQPad 9 no longer reaches your real `%LOCALAPPDATA%\LINQPad`** (saved passwords included),
  nor the machine's hardware identity: neither helped it.

## [0.1.1] - 2026-11-29

### Fixed

- **LINQPad 9 starts contained.** It can read a per-user .NET (`%DOTNET_ROOT%`) and its snippets,
  finds your queries in a Documents folder redirected to OneDrive, and gets its temp folder.
- **LINQPad 9 may read the machine's hardware identity**, which its licence check needs.

## [0.1.0] - 2026-11-29

### Added

- **Run LINQPad 9 in a Microsoft MXC process container.** `Peribolos.exe launch linqpad9` starts
  it with its own settings and queries, but with NuGet pointed at nuget.org only and a package
  folder of its own: it never sees your real `NuGet.Config` or shared package cache.
- **See which windows are contained.** Contained windows glow green, say ` [contained]` in their
  title, carry the app's icon with a green dot and get their own taskbar button, which relaunches
  the contained copy when pinned.
- **A Start-menu shortcut** for the contained copy: `Peribolos.exe shortcut linqpad9`.
- **Your own apps** as JSON definitions in `%LOCALAPPDATA%\Peribolos\apps`.

[Unreleased]: https://github.com/hansen-consultancy/Peribolos/compare/v0.1.4...HEAD
[0.1.4]: https://github.com/hansen-consultancy/Peribolos/compare/v0.1.3...v0.1.4
[0.1.3]: https://github.com/hansen-consultancy/Peribolos/compare/v0.1.2...v0.1.3
[0.1.2]: https://github.com/hansen-consultancy/Peribolos/compare/v0.1.1...v0.1.2
[0.1.1]: https://github.com/hansen-consultancy/Peribolos/compare/v0.1.0...v0.1.1
[0.1.0]: https://github.com/hansen-consultancy/Peribolos/releases/tag/v0.1.0
