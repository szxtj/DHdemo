[CmdletBinding()]
param(
  [ValidateSet('Debug','Release')]
  # 默认用 Release：与安装包/发布输出一致，避免 Debug 版依赖 Avalonia.Diagnostics 导致目标机崩溃
  [string]$Configuration = 'Release',

  [string]$Framework = 'net8.0',

  # Where to place plugin zip packages
  [string]$PkgsDir = '',
  
  # Which plugins to package (project paths relative to repo root)
  [string[]]$PluginProjects = @(
    'src/DH.SamplePlugin/DH.SamplePlugin.csproj',
    'src/DH.GuiDesignerPlugin/DH.GuiDesignerPlugin.csproj',
    'src/DH.CppCompilerPlugin/DH.CppCompilerPlugin.csproj'
  )
)

$ErrorActionPreference = 'Stop'

$repoRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..')

if ([string]::IsNullOrWhiteSpace($PkgsDir)) {
  $PkgsDir = Join-Path $repoRoot 'pkgs'
}

if ($PluginProjects.Count -eq 0) {
  throw 'No PluginProjects specified.'
}

Write-Host "RepoRoot:   $repoRoot"
Write-Host "PkgsDir:    $PkgsDir"
Write-Host "Config:     $Configuration"
Write-Host "Framework:  $Framework"

New-Item -ItemType Directory -Force -Path $PkgsDir | Out-Null


foreach ($projRel in $PluginProjects) {
  $projPath = Join-Path $repoRoot $projRel
  if (-not (Test-Path $projPath)) {
    throw "Plugin project not found: $projRel"
  }

  Write-Host "Building: $projRel"
  dotnet build $projPath -c $Configuration | Out-Host

  $projDir = Split-Path -Parent $projPath
  $manifestPath = Join-Path $projDir 'plugin.json'
  if (-not (Test-Path $manifestPath)) {
    throw "plugin.json not found next to project: $projRel"
  }

  $manifest = Get-Content -Raw -Path $manifestPath | ConvertFrom-Json
  $id = [string]$manifest.id
  $version = [string]$manifest.version
  if ([string]::IsNullOrWhiteSpace($id)) {
    throw "plugin.json missing 'id' for project: $projRel"
  }
  if ([string]::IsNullOrWhiteSpace($version)) { $version = '0.0.0' }

  $outDir = Join-Path $projDir (Join-Path 'bin' (Join-Path $Configuration $Framework))
  $dllPath = Join-Path $outDir ("{0}.dll" -f $id)
  if (-not (Test-Path $dllPath)) {
    # Fallback: some projects might not name dll exactly like id
    $dllPath = Get-ChildItem -Path $outDir -Filter '*.dll' | Where-Object { $_.Name -notmatch '^Avalonia\\.' } | Select-Object -First 1 | ForEach-Object FullName
  }
  if (-not (Test-Path $dllPath)) {
    throw "Built dll not found under: $outDir"
  }

  $tempRoot = Join-Path ([IO.Path]::GetTempPath()) (Join-Path 'DH.PluginPkgs' ([Guid]::NewGuid().ToString('n')))
  $tempPluginDir = Join-Path $tempRoot $id
  New-Item -ItemType Directory -Force -Path $tempPluginDir | Out-Null

  try {
    Copy-Item -Force $manifestPath (Join-Path $tempPluginDir 'plugin.json')
    Copy-Item -Force $dllPath $tempPluginDir

    $pdb = [IO.Path]::ChangeExtension($dllPath, '.pdb')
    if (Test-Path $pdb) { Copy-Item -Force $pdb $tempPluginDir }

    # Copy plugin dependencies.
    # Notes:
    # - We intentionally do NOT include Avalonia.* by default to avoid type-identity conflicts
    #   (host and plugin must share Avalonia assemblies).
    # - However Debug builds may reference Avalonia.Diagnostics; if you package Debug plugin
    #   and install into a Release host that trims Avalonia.Diagnostics, it can crash.
    #   For Debug packages we include Avalonia.Diagnostics / Avalonia.Remote.* if present.

    $allDlls = @(Get-ChildItem -Path $outDir -Filter '*.dll' | Where-Object {
      $_.Name -notmatch '^(System\.|Microsoft\.|Avalonia\.|netstandard|mscorlib)'
    })

    # Do not package assemblies that are intentionally shared from the host's default ALC.
    # Packaging these can cause stale copies to be loaded and lead to runtime failures.
    $allDlls = @($allDlls | Where-Object {
      $_.Name -notin @(
        'DH.Extensibility.dll',
        'DH.Contracts.dll',
        'NewAvalonia.dll',
        'AlgorithmModule.dll'
      )
    })

    if ($Configuration -eq 'Debug') {
      Write-Warning "Packaging Debug plugins. Ensure host has matching Avalonia version; including Avalonia.Diagnostics/Remote.* if present."
      $allDlls += @(Get-ChildItem -Path $outDir -Filter 'Avalonia.Diagnostics*.dll' -ErrorAction SilentlyContinue)
      $allDlls += @(Get-ChildItem -Path $outDir -Filter 'Avalonia.Remote.*.dll' -ErrorAction SilentlyContinue)
    }

    $allDlls = @($allDlls | Sort-Object -Property FullName -Unique)
    foreach ($dll in $allDlls) {
      if ($dll.FullName -ne $dllPath) {
        Copy-Item -Force $dll.FullName $tempPluginDir
        $depPdb = [IO.Path]::ChangeExtension($dll.FullName, '.pdb')
        if (Test-Path $depPdb) { Copy-Item -Force $depPdb $tempPluginDir }
      }
    }

    $zipName = "{0}-{1}.zip" -f $id, $version
    $zipPath = Join-Path $PkgsDir $zipName
    if (Test-Path $zipPath) { Remove-Item -Force $zipPath }

    Write-Host "Packaging: $id ($version) -> $zipPath"
    Compress-Archive -Path (Join-Path $tempRoot $id) -DestinationPath $zipPath
  }
  finally {
    try { Remove-Item -Recurse -Force $tempRoot } catch { }
  }
}

Write-Host "Done. Packages are in: $PkgsDir"
