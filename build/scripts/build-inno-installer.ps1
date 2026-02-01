[CmdletBinding()]
param(
  [ValidateSet('Debug','Release')]
  [string]$Configuration = 'Release',

  [string]$Runtime = 'win-x64',

  # Publish output directory
  [string]$SourceDir = 'dist/windows',

  # Where to put the resulting installer exe
  [string]$OutputDir = 'dist',

  [string]$OutputBaseName = 'DH-Setup',

  [string]$AppName = 'DH',

  # Optional: bundle MinGW toolchain into publish output. See publish-windows.ps1
  [string]$ToolchainDir,

  # Experimental: attempt to run on Windows 7 via compatibility layers.
  # Passed through to publish-windows.ps1.
  [switch]$Win7Compat,

  # Faster iteration:
  # -SkipPublish: don't run dotnet publish; package whatever is already in SourceDir
  # -UseExistingToolchain: if SourceDir/Toolchains/mingw64/bin/g++.exe exists, reuse it and don't require -ToolchainDir
  [switch]$SkipPublish,
  [switch]$UseExistingToolchain
)

$ErrorActionPreference = 'Stop'

$repoRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..')

function Resolve-AbsolutePath([string]$p) {
  if ([string]::IsNullOrWhiteSpace($p)) { return $p }
  if ([IO.Path]::IsPathRooted($p)) { return $p }
  return (Join-Path $repoRoot $p)
}

$src = Resolve-AbsolutePath $SourceDir
$out = Resolve-AbsolutePath $OutputDir

$bundledGpp = Join-Path $src 'Toolchains\mingw64\bin\g++.exe'

# 1) Publish
if (-not $SkipPublish) {
  $publishScript = Join-Path $repoRoot 'build\scripts\publish-windows.ps1'
  $publishArgs = @(
    '-NoProfile',
    '-ExecutionPolicy', 'Bypass',
    '-File', $publishScript,
    '-Configuration', $Configuration,
    '-Runtime', $Runtime,
    '-OutDir', $SourceDir
  )

  if ($Win7Compat) {
    $publishArgs += @('-Win7Compat')
  }

  if ($ToolchainDir) {
    $publishArgs += @('-ToolchainDir', $ToolchainDir)
  }
  elseif ($UseExistingToolchain -and (Test-Path $bundledGpp)) {
    Write-Host "Reusing bundled toolchain from: $bundledGpp"
  }
  elseif ($UseExistingToolchain) {
    Write-Warning "UseExistingToolchain was set but bundled toolchain not found at: $bundledGpp"
  }
  else {
    Write-Host "Note: no ToolchainDir provided; publish output will not include a toolchain unless it already exists under Toolchains/mingw64."
  }

  Write-Host "Publishing..."
  Write-Host "pwsh $($publishArgs -join ' ')"
  & pwsh @publishArgs
}
else {
  Write-Host "SkipPublish set; packaging existing files from: $src"
}

# 2) Find ISCC.exe
function Resolve-Iscc {
  $cmd = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue
  if ($cmd) { return $cmd.Source }

  $candidates = @()

  $pf86 = ${env:ProgramFiles(x86)}
  if (-not [string]::IsNullOrWhiteSpace($pf86)) {
    $candidates += (Join-Path -Path $pf86 -ChildPath 'Inno Setup 6\ISCC.exe')
  }

  $pf = $env:ProgramFiles
  if (-not [string]::IsNullOrWhiteSpace($pf)) {
    $candidates += (Join-Path -Path $pf -ChildPath 'Inno Setup 6\ISCC.exe')
  }

  $lap = $env:LOCALAPPDATA
  if (-not [string]::IsNullOrWhiteSpace($lap)) {
    $candidates += (Join-Path -Path $lap -ChildPath 'Programs\Inno Setup 6\ISCC.exe')
  }

  foreach ($c in $candidates) {
    if ($c -and (Test-Path $c)) { return $c }
  }
  return $null
}

$iscc = Resolve-Iscc
if (-not $iscc) {
  throw "ISCC.exe not found. Install Inno Setup 6 on the build machine (e.g. run: winget install -e --id JRSoftware.InnoSetup --accept-source-agreements --accept-package-agreements), or add ISCC.exe to PATH. Then rerun this script."
}

if (-not (Test-Path $src)) { throw "SourceDir not found: $src" }

$appExe = Join-Path $src 'DH.AppHost.exe'
if (-not (Test-Path $appExe)) {
  throw "Publish output missing DH.AppHost.exe at: $appExe (did publish run? Is SourceDir correct?)"
}

New-Item -ItemType Directory -Force -Path $out | Out-Null

$iss = Join-Path $repoRoot 'installer\DH.iss'
if (-not (Test-Path $iss)) { throw "Inno Setup script not found: $iss" }

# Try to infer a version (fallback to 0.0.0)
$version = '0.0.0'
try {
  if (Test-Path $appExe) {
    $v = (Get-Item $appExe).VersionInfo.ProductVersion
    if ($v) { $version = $v }
  }
} catch { }

# Toolchain sanity (optional)
if ($UseExistingToolchain -and (Test-Path $bundledGpp)) {
  Write-Host "Toolchain: bundled g++ detected at $bundledGpp"
}
elseif ($ToolchainDir) {
  # ToolchainDir means publish should have copied it; warn if missing
  if (-not (Test-Path $bundledGpp)) {
    Write-Warning "ToolchainDir was provided but bundled g++ was not found at: $bundledGpp"
  }
}

Write-Host "Building Inno Setup installer..."

$isccArgs = @(
  "/DMyAppName=$AppName",
  "/DMyAppVersion=$version",
  "/DMyPublisher=$AppName",
  "/DMySourceDir=$src",
  "/DMyExeName=DH.AppHost.exe",
  "/DMyOutputDir=$out",
  "/DMyOutputBaseName=$OutputBaseName",
  $iss
)

Write-Host "$iscc $($isccArgs -join ' ')"
& $iscc @isccArgs

if ($LASTEXITCODE -ne 0) {
  throw "ISCC.exe failed with exit code $LASTEXITCODE"
}

Write-Host "Done. Output directory: $out"
