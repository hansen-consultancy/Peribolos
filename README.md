# Peribolos

*Peribolos* (Greek): the wall around a sacred enclosure.

Peribolos runs desktop apps you don't fully trust, such as LINQPad with third-party NuGet packages
and plugins, inside a [Microsoft MXC](https://github.com/microsoft/mxc) process container, and
marks every contained window so you can tell it apart from the normal copy.

- **Launcher.** `Peribolos.exe launch linqpad9` starts the app through MXC's `wxc-exec.exe` with
  that app's policy: which folders it may read, which it may write, what its environment is.
- **Badge.** A tray app gives every contained window a soft green glow, adds ` [contained]` to its
  title, swaps its icon for the app's icon with a green dot, and gives it its own taskbar button.
  Pin that button and it relaunches the contained copy.
- **Shortcut.** `Peribolos.exe shortcut linqpad9` adds *LINQPad 9 (contained)* to the Start menu.
  Updates and reinstalls keep it.
- **Updates itself.** The tray looks for a new release at start and every six hours and downloads
  it. It installs when Peribolos exits, or from the tray menu's *Restart to update*, but never while
  a contained app runs: updating would stop it.

Whether a window is contained is read from its process token (`TokenIsAppContainer`), never from
how it was started. An uncontained copy of the same program gets no glow, however it was launched.

Windows 11, x64 and Arm64. MXC's `wxc-exec.exe` ships inside the package with Microsoft's own
signature; the release pipeline checks the archive's pinned SHA-256 and that signature before it
packs it.

## Commands

| Command | What it does |
|---|---|
| `Peribolos.exe` | Starts the badge in the tray (once per session). |
| `Peribolos.exe launch <app> [file...]` | Starts `<app>` contained, and the badge if it isn't running. Files named are granted to that launch only and passed to the app. |
| `Peribolos.exe shortcut <app>` | Adds `<app> (contained)` to the Start menu and says where. |
| `Peribolos.exe shortcut <app> --remove` | Removes it, so updates don't bring it back. |
| `Peribolos.exe list` | Prints the visible windows and whether each is contained. |

`<app>` is an app definition's id, name or program name.

### Writing and troubleshooting definitions

These print to the console (JSON with `--json`, errors on stderr) and exit 0 when done, 1 when
something failed and 2 when the command wasn't understood. A person or a coding agent can drive them.

| Command | What it does |
|---|---|
| `apps [--json]` | Lists every definition, shipped or yours, with its file. |
| `render <app>` | Prints the policy `launch` would run for you, plus the folders it creates and the files it writes and copies. Launches nothing. |
| `check <file>` | Parses a definition and renders it for you, or says what is wrong. |
| `new <id> --exe <path> [--name <name>]` | Writes a starting definition to `%LOCALAPPDATA%\Peribolos\apps\<id>.json`: the program may read its install folder and nothing else, connect out, and its refusals are logged. |
| `denials <app> [--all] [--json]` | Summarises the app's newest denial log, grouped by folder: what no grant covers first, then writes refused inside a read-only grant. `--all` adds the noise (PATH probes, drive roots, folders above a grant) and denials no file grant can fix. |

The loop for a new app: `new`, `launch`, use the app and close it (MXC writes the denial log on
exit), `denials`, add the grants it really needs, `check`, again. Grant the narrowest folder that
works; `denials` only says what was refused, not what is safe to allow.

Peribolos is a Windows program, not a console one, so PowerShell doesn't wait for it: pipe it
(`Peribolos.exe apps | Out-String`) to get its output in order.

> [!WARNING]
> An agent running inside the Claude desktop app works under its app-package (MSIX) file-system
> virtualization: what it writes under `%LOCALAPPDATA%` or `%APPDATA%`, and every program it
> starts, lands in `%LOCALAPPDATA%\Packages\Claude_<id>\LocalCache` instead of your profile. An
> install or a `launch` it runs tests that copy, not yours, and its `new` writes a definition you
> won't see. Let the agent read (`apps`, `render`, `check`, `denials`) and edit files in the
> repository; install, `launch` and `new` from your own terminal.

## App definitions

Each app is one JSON file: its id, display name, program, the folders it may be installed in, and
its MXC policy. Shipped definitions are in the install folder's `apps\`; put your own in
`%LOCALAPPDATA%\Peribolos\apps\`. One with the same id replaces the shipped one.

Paths are resolved for the user who runs it, at launch: `%VAR%` is read from the environment,
`{install}` is the first install folder that exists, `{data}` is that app's container-only
folder, `%LOCALAPPDATA%\Peribolos\containers\<id>`, and `{documents}` is your Documents folder
wherever it is redirected (to OneDrive, say). A read-only grant naming an unset variable is left
out, like a read-only folder that doesn't exist. `files` lists files written under `{data}`
before every launch, so a change the contained app made to them does not survive it.

The container's own LocalAppData is not yours: Windows gives every launch a new, empty profile
(`%LOCALAPPDATA%\Packages\sandbox.{guid}\AC`) and removes it afterwards. Nothing an app keeps there
survives a restart, and granting your real LocalAppData folder doesn't change where the app looks.
`profileFiles` maps a path inside that profile to a host file Peribolos copies there the moment the
profile appears, racing the app's startup; a missing host file is skipped. A `*` segment in the
host path matches folder names generated per user (.NET's `IsolatedStorage`, say): every match is
copied, and the target's `*` segments, in the same order, take the names matched.

`openFiles` says what a launch may do with the files named after `launch <app>`: `"read"` (the
default) or `"readwrite"`. Each file, not its folder, is granted to that launch only and appended
to the app's command line.

Peribolos refuses a policy that grants its own install folder, anything in its state folder
(`%LOCALAPPDATA%\Peribolos` — definitions, policies, icons, other apps' containers, or `{data}`
itself) outside subfolders of that app's own `{data}`, or any folder above them. A container that
could rewrite its own policy, its relaunch icon or the program that launches it would not be
contained.

### LINQPad 9

The shipped `linqpad9` definition:

- **reads** `C:\Program Files\LINQPad9`, `%DOTNET_ROOT%` when set (a per-user .NET), and
  `Documents\LINQPad Plugins` and `Documents\LINQPad Snippets`, so a contained copy can't plant
  code your uncontained LINQPad would run;
- **writes** LINQPad's roaming settings (`%APPDATA%\LINQPad`) and `Documents\LINQPad Queries`;
- gets a **copy of your licence**, the three files activation writes (`license.xml` and `CacheToken`
  in `%LOCALAPPDATA%\LINQPad`, and LINQPad's file in `%LOCALAPPDATA%\IsolatedStorage`), and
  nothing else of those folders: not your saved passwords, not your local options. Local options it
  changes are lost when it closes;
- sets `APPDATA` and NuGet's package and cache folders to container-only folders, with a
  `NuGet.Config` listing nuget.org only. NuGet finds its config through `APPDATA`, LINQPad finds
  its settings through the Windows known-folder API, so LINQPad keeps its settings while NuGet
  never sees your real `NuGet.Config` and the private feed credentials in it. `LOCALAPPDATA` is
  not redirected: Windows puts the container's temp folder under the real one;
- never gets the shared NuGet packages folder (`%USERPROFILE%\.nuget\packages`, where it could
  plant packages your own builds then use), `C:\ProgramData\LINQPad` (the update cache your
  uncontained LINQPad installs from) or a Dev Drive compile folder;
- may connect out; nothing may connect in, including from the host's loopback.

### Notepad++

The shipped `notepadpp` definition **reads** `C:\Program Files\Notepad++` (its plugins included, so
none can be added from inside), **writes** its settings (`%APPDATA%\Notepad++`) and your Documents,
and has **no network**. A file outside Documents opens only when named at launch
(`launch notepadpp <file>`), which also lets it save that file; dragging one in doesn't work. The
Plugins Admin and the updater can't change the install folder: update Notepad++ uncontained. Because
all of Documents is writable, subfolders where uncontained tools load code (such as PowerShell
profiles or LINQPad plugins) are writable from Notepad++ too.

### Apps that don't run contained yet

**Electron apps** (Beeper, for one) exit during startup inside the process container, before they
write a log, whatever the policy grants. No definition ships for them until that is understood.

## What it protects, and what it doesn't

Peribolos narrows what a misbehaving plugin, package or query can reach. It is not a VM.

- **Grants are the boundary.** The contained app can read and write what its policy grants, and
  nothing else of yours on disk. It still runs **as you**: data that Windows protects for your
  account (DPAPI), and that the container can read, it can also decrypt. LINQPad's saved connection
  passwords are in its settings folder, which the policy grants, so a contained plugin can read
  them. Keep secrets that LINQPad doesn't need out of the folders you grant it.
- **What the container writes, an uncontained program may later run.** Queries (including *My
  Extensions*) and LINQPad's own caches are code or data that LINQPad loads. If you also run
  LINQPad uncontained, the uncontained copy picks up whatever the contained one wrote there. Run
  LINQPad only through Peribolos, or grant those folders read-only. Plugins are read-only for this
  reason.
- **The network is open outward.** The LINQPad policy allows outbound connections, so anything it
  can read it can send. Nothing can connect in.
- **The host can't connect into the container.** A server the contained app starts (a web app
  run from a query, say) can't be reached from your browser. MXC lists this as unresolved.
- **The glow is a convenience, not proof.** Any program on your desktop can draw a green border.
  It tells you which windows Peribolos found to be contained; it does not stop a program from
  pretending.
- **The clipboard is shared** in both directions, and the contained app shows windows like any
  other. It can't inject input into other windows (`ui.injection: false`).

## Building

```powershell
dotnet build Peribolos.slnx
dotnet test src/Peribolos.Tests/Peribolos.Tests.csproj
```

To try a change without a release, `scripts/dev.ps1` builds this checkout into
`publish\dev-<arch>`, fetches MXC's `wxc-exec.exe` next to it (hash and signer checked) and passes
the rest of its arguments to Peribolos:

```powershell
./scripts/dev.ps1 launch notepadpp
./scripts/dev.ps1 denials notepadpp
```

It shares `%LOCALAPPDATA%\Peribolos` with an installed copy, so a definition you put in
`%LOCALAPPDATA%\Peribolos\apps\` is what both launch. Run it from your own terminal: a shell inside
a packaged app sees redirected AppData, and the script refuses to run there.

Releases: [docs/releasing.md](docs/releasing.md).

## Licence

MIT, see [LICENSE](LICENSE). MXC is © Microsoft Corporation, MIT
([third-party/MXC-LICENSE.md](third-party/MXC-LICENSE.md)).
