# Releasing

A `v*` tag runs [`release.yml`](../.github/workflows/release.yml): it tests, publishes Peribolos
self-contained for x64 and Arm64, adds Microsoft MXC's `wxc-exec.exe`, packs with Velopack, signs
with Azure Artifact Signing and publishes a GitHub release. The notes are the `CHANGELOG.md`
section whose heading is the version; the run fails if it is missing or empty.

## Steps

1. In `CHANGELOG.md`, move the lines under `## [Unreleased]` to `## [<version>] - <yyyy-MM-dd>` and
   leave an empty `## [Unreleased]` above. Merge that to `main`.
2. Tag `main`: `git tag v0.1.0 && git push origin v0.1.0`. A version with a `-` is a pre-release.
3. Check the run. **Verify signatures** lists each file and its signer: `Peribolos.exe` and the
   installers signed and timestamped by us, `wxc-exec.exe` still signed by Microsoft.
4. Check the release: per architecture an installer (`PeribolosApp-win-Setup.exe`,
   `PeribolosApp-win-arm64-Setup.exe`), a portable zip, the full (and later delta) packages and the
   `releases.<channel>.json` feed.

Releases are immutable: once published, nothing can be added and the tag can't be reused. A run that
fails at or after **Publish the release** spends that version.

## MXC

[`fetch-mxc.ps1`](../.github/scripts/fetch-mxc.ps1) pins the MXC release (tag and SHA-256 of
`mxc-release-binaries.zip`). It extracts only `<arch>/wxc-exec.exe`, which is all a
processcontainer needs, and fails unless the file is validly signed by Microsoft. To move to a new
MXC release, change the tag and digest together (the digest is on the release's asset list) and
run the LINQPad policy against it before tagging.

vpk signs unsigned binaries only, so `wxc-exec.exe` keeps Microsoft's signature; the verify step
fails the release if it doesn't.

## One-time signing setup

Peribolos signs with **the same Artifact Signing account and certificate profile as Tiresias**
(Tiresias's `docs/releasing.md` describes creating them). What Peribolos needs of its own:

1. **Federated credential.** On the app registration Tiresias's release signs in with, add a
   federated credential: scenario *GitHub Actions deploying Azure resources*, organization
   `hansen-consultancy` with its organization ID, repository `Peribolos` with its repository ID,
   entity type **Environment**, name `release`. Fill in both ID fields: this organization issues
   tokens in GitHub's immutable-ID subject format
   (`gh api repos/hansen-consultancy/Peribolos/actions/oidc/customization/sub` shows it), and empty
   ID fields make the sign-in fail.
2. **Environment.** In this repository's settings create the environment `release` and allow only
   tags matching `v*` to deploy to it.
3. **Variables** (not secrets), on the repository or the environment, with the same values as
   Tiresias's: `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`,
   `AZURE_SIGNING_ENDPOINT`, `AZURE_SIGNING_ACCOUNT`, `AZURE_SIGNING_PROFILE`.

Without them the run stops at **Check signing configuration** and names what is missing. It never
publishes an unsigned release.

Optionally add the `DENYLIST` secret (one name per line) that CI's denylist job checks every file
against.

Installed copies find a release through GitHub's latest (non-prerelease) release, in their own
architecture's channel, and update from the tray (`src/Peribolos/Updater.cs`). A release is
therefore live for everyone the moment it is published.

## Not covered yet

- winget.
