[CmdletBinding()]
param(
  [ValidateSet('Debug','Release')]
  [string]$Configuration = 'Release',

  [string]$Runtime = 'win-x64',

  # Output directory (repo-relative or absolute)
  [string]$OutDir = 'dist/windows',

  # Optional: bundle a MinGW-w64 toolchain so end users can compile C++ without installing VS/MinGW.
  # Can be either the toolchain root (contains bin/g++.exe) or the bin directory itself.
  [string]$ToolchainDir,

  # Experimental: attempt to run on Windows 7 via compatibility layers.
  # Enables invariant globalization to avoid ICU data dependency failures.
  # Trade-off: culture-specific collation/formatting becomes limited.
  [switch]$Win7Compat,

  # If set, also create a portable zip next to the output folder
  [switch]$Zip
)

$ErrorActionPreference = 'Stop'

$repoRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$outPath = $OutDir
if (-not [IO.Path]::IsPathRooted($outPath)) {
  $outPath = Join-Path $repoRoot $outPath
}

Write-Host "RepoRoot: $repoRoot"
Write-Host "OutDir:   $outPath"
Write-Host "Config:   $Configuration"
Write-Host "RID:      $Runtime"

New-Item -ItemType Directory -Force -Path $outPath | Out-Null

# Publish the single-entry host (which calls DH.Client.App.Program.Main)
$proj = Join-Path $repoRoot 'DH.AppHost.csproj'

$publishArgs = @(
  'publish', $proj,
  '-c', $Configuration,
  '-r', $Runtime,
  '--self-contained', 'true',
  '/p:PublishSingleFile=false',
  '/p:PublishTrimmed=false',
  '/p:DebugType=None',
  '-o', $outPath
)

if ($Win7Compat) {
  Write-Warning "Win7Compat enabled: publishing with InvariantGlobalization=true (experimental)."
  $publishArgs += '/p:InvariantGlobalization=true'
}

Write-Host "dotnet $($publishArgs -join ' ')"
dotnet @publishArgs | Out-Host

function Resolve-MingwRoot([string]$path) {
  if ([string]::IsNullOrWhiteSpace($path)) { return $null }
  $p = $path
  if (-not [IO.Path]::IsPathRooted($p)) { $p = Join-Path $repoRoot $p }
  if (-not (Test-Path $p)) { return $null }

  if (Test-Path (Join-Path $p 'g++.exe')) {
    # bin folder provided
    return (Resolve-Path (Join-Path $p '..')).Path
  }
  if (Test-Path (Join-Path $p 'bin\g++.exe')) {
    return (Resolve-Path $p).Path
  }
  return $null
}

# Optional: copy toolchain into publish output
$mingwRoot = Resolve-MingwRoot $ToolchainDir
if ($mingwRoot) {
  $toolchainDest = Join-Path $outPath 'Toolchains\mingw64'
  Write-Host "Bundling MinGW toolchain: $mingwRoot"
  Write-Host " -> $toolchainDest"
  New-Item -ItemType Directory -Force -Path $toolchainDest | Out-Null
  Copy-Item -Path (Join-Path $mingwRoot '*') -Destination $toolchainDest -Recurse -Force
}
elseif ($ToolchainDir) {
  Write-Warning "ToolchainDir was provided but not recognized as a MinGW-w64 toolchain (expected g++.exe or bin\\g++.exe): $ToolchainDir"
}
else {
  Write-Host "Note: no ToolchainDir provided; C++ compile feature will require an external compiler, or placing MinGW under Toolchains/mingw64 in the install folder."
}

# Sanity checks for native TDMS bits (copied via DH.Client.App.csproj)
$requiredDlls = @(
  'nilibddc.dll',
  'xerces-c_3_1_usi.dll',
  'Uds.dll',
  'usiPluginTDM.dll',
  'uspTdms.dll',
  'usiEx.dll',
  'tdms_ebd.dll',
  'dacasr.dll'
)

$missing = @()
foreach ($d in $requiredDlls) {
  if (-not (Test-Path (Join-Path $outPath $d))) { $missing += $d }
}

if ($missing.Count -gt 0) {
  Write-Warning "TDMS native dlls missing from publish output: $($missing -join ', ')"
  Write-Warning "Check src/DH.Client.App/DH.Client.App.csproj item includes and re-run."
}

$dm = Join-Path $outPath 'DataModels_NI\USI\1_0'
if (-not (Test-Path $dm)) {
  Write-Warning "USI DataModels not found at: $dm"
  Write-Warning "TDMS may fail on machines without NI installed."
}

if ($Zip) {
  $zipPath = Join-Path (Split-Path -Parent $outPath) ("DH-$Runtime-$Configuration.zip")
  if (Test-Path $zipPath) { Remove-Item -Force $zipPath }
  Write-Host "Creating zip: $zipPath"
  Compress-Archive -Path (Join-Path $outPath '*') -DestinationPath $zipPath
}

Write-Host "Done. Output: $outPath"