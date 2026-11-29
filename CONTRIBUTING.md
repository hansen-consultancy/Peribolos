# Contributing

Issues and pull requests are welcome.

- Run `dotnet test src/Peribolos.Tests/Peribolos.Tests.csproj` before opening a PR.
- Leave no build warnings: CI builds with warnings as errors.
- Keep decisions pure and tested (`AppDefinition`, `PolicyRenderer`) and the Win32 calls at the
  edges. A change to a shipped app definition comes with a test of what it must and must never
  grant.
- Never commit a real secret, hostname, IP address or person's name, not even in a test. Use
  `example.com`, `203.0.113.x` and names like `alice`.
- Package versions live in `Directory.Packages.props` only.
- A change users will notice adds a line under `## [Unreleased]` in [CHANGELOG.md](CHANGELOG.md),
  in the same PR.
- Commits follow [Conventional Commits](https://www.conventionalcommits.org/): `type(scope): summary`.
  Types: `feat`, `fix`, `docs`, `test`, `refactor`, `perf`, `build`, `ci`, `chore`. Scopes:
  `badge`, `launcher`, `apps` (definitions), `release`.
