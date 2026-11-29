# Contributing

Issues and pull requests are welcome.

- Run `dotnet test src/Peribolos.Tests/Peribolos.Tests.csproj` before opening a PR.
- Leave no build warnings: CI builds with warnings as errors.
- Keep decisions pure and tested (`AppDefinition`, `PolicyRenderer`) and the Win32 calls at the
  edges.
- Never commit a real secret, hostname, IP address or person's name, not even in a test. Use
  `example.com`, `203.0.113.x` and names like `alice`.
- Package versions live in `Directory.Packages.props` only.
- A change users will notice adds a line under `## [Unreleased]` in [CHANGELOG.md](CHANGELOG.md),
  in the same PR.
- Commits follow [Conventional Commits](https://www.conventionalcommits.org/): `type(scope): summary`.
  Types: `feat`, `fix`, `docs`, `test`, `refactor`, `perf`, `build`, `ci`, `chore`. Scopes:
  `badge`, `launcher`, `apps` (definitions), `release`.

## Adding an app

Definitions for widely used, publicly available apps are welcome in `src/Peribolos/apps/`. An
unused definition costs nothing: it is a small file, and `launch` is the only thing that reads it.
Keep definitions for in-house or personal tools in your own `%LOCALAPPDATA%\Peribolos\apps\`.

1. `Peribolos.exe new <id> --exe <path to the program>` writes a starting definition that grants
   only the install folder.
2. Try it with `./scripts/dev.ps1 launch <id>` from your own terminal, use the app, close it, then
   `./scripts/dev.ps1 denials <id>` lists what was refused. Grant the least that makes it work, and
   repeat. `render <id>` shows the policy as launched.
3. Copy the file into `src/Peribolos/apps/` and add tests in `PolicyRendererTests` of what it must
   get and what it must never get.
4. Add a short section to the README under "App definitions" and a CHANGELOG line.

Rules for what a definition grants:

- Program and plugin folders are **read-only**, so a contained copy can't plant code that an
  uncontained one runs later. That includes code folders under Documents or AppData.
- Never grant an updater, an update cache, a credential store (`.ssh`, `NuGet.Config`, browser
  profiles, cloud CLI folders), a whole drive, `%USERPROFILE%` or `%LOCALAPPDATA%`.
- Network: `deny` unless the app needs it. Ingress and `hostLoopback` stay `deny`.
- Say in the README what the app reaches, what it can't, and what that breaks (updates, opening
  files elsewhere).
