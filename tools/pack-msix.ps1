# Viblyy Desktop as an MSIX package — the Microsoft Store build (D7b).
#
# Publishes the app self-contained (the .NET runtime inside, so nobody has to install it),
# lays out the package next to desktop/Package/AppxManifest.xml and its logos, and packs it
# with makeappx when the Windows SDK is there (CI has it). The package is not signed: the
# Store signs what it certifies.
#
# To try the layout on this machine without packing or signing, developer mode on:
#   powershell -File tools/pack-msix.ps1 -Register
# That registers the laid-out folder as an installed app. Take it away again with
#   Get-AppxPackage Viblyy.Dev | Remove-AppxPackage
#
# The identity defaults are placeholders for a local install, and install beside the Store
# app rather than over it. -Store packs with the identity Partner Center gave the reserved
# name (Product identity, 2026-09-21; Store ID 9MZ572TK9D35), which is what gets uploaded.
# Those values are not secret: every installed copy carries them in its manifest.

param(
    [string] $Version = '1.0.1.0',
    [string] $IdentityName = 'Viblyy.Dev',
    [string] $Publisher = 'CN=Viblyy Dev',
    [string] $PublisherDisplayName = 'Viblyy (development)',
    [string] $Out = (Join-Path $PSScriptRoot '..\dist\msix'),
    [switch] $Store,
    [switch] $Register
)

if ($Store) {
    $IdentityName = 'Viblyy.Viblyy'
    $Publisher = 'CN=146D8B3E-D43A-4E38-AF1F-F619E805722F'
    $PublisherDisplayName = 'Viblyy'
}

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$package = Join-Path $root 'desktop\Package'
$layout = Join-Path $Out 'layout'

if ($Version -notmatch '^\d+\.\d+\.\d+\.0$') {
    throw "Version must be four numbers ending in .0 (the Store reserves the last one): $Version"
}

if (Test-Path $layout) { Remove-Item $layout -Recurse -Force }
New-Item -ItemType Directory -Force -Path $layout | Out-Null

dotnet publish (Join-Path $root 'desktop\Viblyy\Viblyy.csproj') -c Release -r win-x64 `
    --self-contained true -p:PublishSingleFile=false -o $layout
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

Copy-Item (Join-Path $package 'Assets') (Join-Path $layout 'Assets') -Recurse

$manifest = Get-Content (Join-Path $package 'AppxManifest.xml') -Raw
$values = @{
    'IdentityName' = $IdentityName
    'Publisher' = $Publisher
    'PublisherDisplayName' = $PublisherDisplayName
    'Version' = $Version
}
foreach ($name in $values.Keys) {
    $manifest = $manifest.Replace("`$($name)", [Security.SecurityElement]::Escape($values[$name]))
}
if ($manifest -match '\$\([A-Za-z]+\)') { throw "The manifest value $($Matches[0]) was left unfilled" }
Set-Content -Path (Join-Path $layout 'AppxManifest.xml') -Value $manifest -Encoding UTF8

if ($Register) {
    Add-AppxPackage -Register (Join-Path $layout 'AppxManifest.xml')
    Write-Host "Registered $IdentityName from $layout"
}

$makeappx = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\makeappx.exe" -ErrorAction SilentlyContinue |
    Sort-Object FullName -Descending | Select-Object -First 1
if ($makeappx) {
    $msix = Join-Path $Out ("Viblyy_${Version}_x64{0}.msix" -f $(if ($Store) { '' } else { '_dev' }))
    & $makeappx.FullName pack /d $layout /p $msix /o
    if ($LASTEXITCODE -ne 0) { throw 'makeappx failed' }
    Write-Host "Packed $msix"
} elseif (-not $Register) {
    Write-Warning 'makeappx not found (the Windows SDK is not installed); the layout is in place, no .msix was packed'
}
