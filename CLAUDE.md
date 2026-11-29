# CLAUDE.md

Peribolos runs desktop apps in Microsoft MXC process containers. Start with
[README.md](README.md) (what it does and the protects/doesn't-protect section) and
[CONTRIBUTING.md](CONTRIBUTING.md) (rules, adding an app).

## Commands

```powershell
dotnet build Peribolos.slnx
dotnet test src/Peribolos.Tests/Peribolos.Tests.csproj
./scripts/dev.ps1 <peribolos args>   # build this checkout, fetch MXC, run it: launch/render/denials <id>
```

`render`, `check`, `apps`, `denials` and `new` take `--json`: use them instead of reading
the policy files by hand.

## Gotchas

- **Agent shells may be redirected.** Inside a packaged app (the Claude desktop app, for one), writes
  to `%LOCALAPPDATA%`/`%APPDATA%` from your shell and its children land in
  `%LOCALAPPDATA%\Packages\<package>\LocalCache\`, and reads see that copy first. A launch, an
  installed copy or an override made from there is not what the user sees. `dev.ps1` refuses to
  run there. Have the user run `launch` and use the app; you can read `denials` afterwards only
  from a shell that isn't redirected.
- **The container's LocalAppData is a new, empty profile every launch.** Granting the real folder
  does nothing. Use `profileFiles` for a file the app must find there.
- **A policy-only change needs no build.** Put the definition in `%LOCALAPPDATA%\Peribolos\apps\`
  (same id replaces the shipped one) and launch again.
- Updates from inside the container fail by design: install folders are read-only.

## Rules

- Public repository: never commit a real secret, hostname, IP, customer, project or person's name.
- Conventional Commits, squash merges. A user-visible change adds a CHANGELOG line in the same PR.
- A shipped definition change comes with tests of what it must and must never grant.
