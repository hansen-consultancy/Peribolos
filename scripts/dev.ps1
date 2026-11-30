# Builds Peribolos from this checkout and runs it, without a release: an unsigned, framework-dependent
# build in publish\dev-<arch>, with MXC's wxc-exec.exe fetched (and checked) as release.yml does.
# Everything after the script's own parameters goes to Peribolos.exe:
#
#   ./scripts/dev.ps1 launch linqpad9
#   ./scripts/dev.ps1 render linqpad9
#   ./scripts/dev.ps1 denials linqpad9
#
# It shares %LOCALAPPDATA%\Peribolos (your own definitions, policies, container data) with an
# installed copy, and an installed tray keeps badging. Run it from your own terminal: inside a
# packaged app (Claude desktop, say) Windows redirects AppData writes, so what it tests isn't real.
[CmdletBinding(PositionalBinding = $false)]
param(
    [ValidateSet('x64', 'arm64')][string]$Arch = $(if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'arm64' } else { 'x64' }),
    [Parameter(ValueFromRemainingArguments)][string[]]$Arguments
)
$ErrorActionPreference = 'Stop'

# The redirect can't be asked about (such a shell may report no package), so it is looked for: a
# file written to LocalAppData that lands in some package's LocalCache was redirected.
$probe = "peribolos-dev-probe-$PID.txt"
$probePath = Join-Path $env:LOCALAPPDATA $probe
Set-Content $probePath ''
try {
    $redirected = Get-ChildItem (Join-Path $env:LOCALAPPDATA 'Packages') -Directory -ErrorAction SilentlyContinue |
        Where-Object { Test-Path (Join-Path $_.FullName "LocalCache/Local/$probe") } | Select-Object -First 1
}
finally {
    Remove-Item $probePath -ErrorAction SilentlyContinue
}
if ($redirected) {
    throw "This shell's AppData writes are redirected into $($redirected.FullName). Run dev.ps1 from your own terminal."
}

$root = Split-Path $PSScriptRoot
$out = Join-Path $root "publish/dev-$Arch"
dotnet publish (Join-Path $root 'src/Peribolos') -c Debug -r "win-$Arch" --self-contained false -o $out --nologo -v quiet
if ($LASTEXITCODE) { throw "dotnet publish failed ($LASTEXITCODE)." }
if (-not (Test-Path (Join-Path $out 'mxc/wxc-exec.exe'))) {
    & (Join-Path $root '.github/scripts/fetch-mxc.ps1') -Arch $Arch -OutDir (Join-Path $out 'mxc') | Out-Null
}

$exe = Join-Path $out 'Peribolos.exe'
if ($Arguments) { & $exe @Arguments } else { & $exe }
exit $LASTEXITCODE
