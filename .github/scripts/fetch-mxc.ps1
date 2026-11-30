# Puts Microsoft MXC's wxc-exec.exe for one architecture into <OutDir>, from the pinned release.
# Fails unless the download has the pinned SHA-256 and the program carries a valid Microsoft
# Authenticode signature. To move to a new MXC release, change $Tag and $Sha256 together (the
# digest is on the release's asset list), then test the LINQPad policy against it.
# Only wxc-exec.exe is taken: a processcontainer needs nothing else from the 500 MB archive.
param(
    [Parameter(Mandatory)][ValidateSet('x64', 'arm64')][string]$Arch,
    [Parameter(Mandatory)][string]$OutDir,
    [string]$Cache = (Join-Path ([IO.Path]::GetTempPath()) 'peribolos-mxc')
)
$ErrorActionPreference = 'Stop'
$Tag = 'v1.1.0'
$Sha256 = '31a44963e288e3af23bc2e7e350608ed28f7c76b922ee7a7f1758a486dda37b3'
$Asset = 'mxc-release-binaries.zip'

New-Item -ItemType Directory -Force $Cache, $OutDir | Out-Null
$zip = Join-Path $Cache "$Tag-$Asset"
if (-not (Test-Path $zip) -or (Get-FileHash $zip -Algorithm SHA256).Hash -ne $Sha256) {
    Invoke-WebRequest "https://github.com/microsoft/mxc/releases/download/$Tag/$Asset" -OutFile $zip
}
$actual = (Get-FileHash $zip -Algorithm SHA256).Hash
if ($actual -ne $Sha256) { throw "MXC $Tag download has SHA-256 $actual, expected $Sha256." }

Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($zip)
try {
    $entry = $archive.GetEntry("$Arch/wxc-exec.exe")
    if (-not $entry) { throw "MXC $Tag has no $Arch/wxc-exec.exe." }
    $target = Join-Path $OutDir 'wxc-exec.exe'
    [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $target, $true)
}
finally { $archive.Dispose() }

$sig = Get-AuthenticodeSignature $target
if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch '^CN=Microsoft Corporation, O=Microsoft Corporation,') {
    throw "wxc-exec.exe ($Arch) is not validly signed by Microsoft: $($sig.Status) $($sig.SignerCertificate.Subject)"
}
Copy-Item (Join-Path $PSScriptRoot '../../third-party/MXC-LICENSE.md') (Join-Path $OutDir 'MXC-LICENSE.md')
"wxc-exec.exe ($Arch, MXC $Tag): $($sig.SignerCertificate.Subject)"
