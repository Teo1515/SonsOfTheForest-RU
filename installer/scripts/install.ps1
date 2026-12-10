<#
  SonsOfTheForestRU - install / update the Russian voice-over (RedLoader mod).
  Copies ONLY the files of the package into <game>\Mods. Game files, saves and other mods are never touched.
  A record of every installed file (size + SHA-256) is written to Mods\SonsOfTheForestRU\installed_files.json,
  so uninstall/update remove exactly what was installed and nothing that was changed by the user.

  .\install.ps1 [-GameDir "D:\...\Sons Of The Forest"] [-DryRun]
#>
param(
    [string]$GameDir = "",
    [string]$PackageDir = "",
    [switch]$DryRun
)
$ErrorActionPreference = "Stop"
$ModId = "SonsOfTheForestRU"
if (-not $PackageDir) { $PackageDir = Join-Path $PSScriptRoot "package" }

function Find-Game {
    $candidates = @()
    $steam = (Get-ItemProperty -Path "HKCU:\Software\Valve\Steam" -Name SteamPath -ErrorAction SilentlyContinue).SteamPath
    if ($steam) {
        $vdf = Join-Path $steam "steamapps\libraryfolders.vdf"
        if (Test-Path $vdf) {
            foreach ($m in [regex]::Matches((Get-Content $vdf -Raw), '"path"\s+"([^"]+)"')) {
                $candidates += (Join-Path ($m.Groups[1].Value -replace '\\\\', '\') "steamapps\common\Sons Of The Forest")
            }
        }
        $candidates += (Join-Path $steam "steamapps\common\Sons Of The Forest")
    }
    foreach ($c in $candidates) { if (Test-Path (Join-Path $c "SonsOfTheForest.exe")) { return $c } }
    return $null
}

function Get-Sha256([string]$Path) {
    # .NET directly: Get-FileHash is not always loadable (e.g. Windows PowerShell started from PowerShell 7)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $fs = [System.IO.File]::OpenRead($Path)
    try { return ([System.BitConverter]::ToString($sha.ComputeHash($fs)) -replace '-', '').ToLowerInvariant() }
    finally { $fs.Dispose(); $sha.Dispose() }
}

if (-not $GameDir) { $GameDir = Find-Game }
if (-not $GameDir -or -not (Test-Path (Join-Path $GameDir "SonsOfTheForest.exe"))) {
    throw "Sons of the Forest not found. Run: .\install.ps1 -GameDir 'D:\path\to\Sons Of The Forest'"
}
if (-not (Test-Path (Join-Path $GameDir "_Redloader"))) { throw "RedLoader is not installed in $GameDir (folder _Redloader is missing)." }
if (Get-Process -Name "SonsOfTheForest" -ErrorAction SilentlyContinue) { throw "Close the game before installing." }
if (-not (Test-Path (Join-Path $PackageDir "Mods\$ModId.dll"))) { throw "Package is incomplete: $PackageDir\Mods\$ModId.dll is missing." }

$pkgInfo = Get-Content (Join-Path $PackageDir "package.json") -Raw | ConvertFrom-Json
$modsDir = Join-Path $GameDir "Mods"
$recordPath = Join-Path $modsDir "$ModId\installed_files.json"
$previous = @{}
if (Test-Path $recordPath) {
    $rec = Get-Content $recordPath -Raw | ConvertFrom-Json
    foreach ($f in $rec.files) { $previous[$f.path] = $f.sha256 }
    Write-Host "Update: installed version $($rec.version) -> package version $($pkgInfo.version)"
} else {
    Write-Host "Install: version $($pkgInfo.version) into $modsDir"
}

$pkgMods = Join-Path $PackageDir "Mods"
$newFiles = @()
# Enumerate through one DirectoryInfo so every FullName shares the root's exact prefix: with an 8.3 short path
# (a folder name like RUNNER~1) Get-ChildItem returns long names and the relative path broke silently (found by CI).
$rootInfo = New-Object System.IO.DirectoryInfo($pkgMods)
$rootLen = $rootInfo.FullName.TrimEnd('\').Length + 1
foreach ($src in $rootInfo.GetFiles('*', [System.IO.SearchOption]::AllDirectories)) {
    $rel = $src.FullName.Substring($rootLen)
    $dst = Join-Path $modsDir $rel
    if ((Test-Path -LiteralPath $dst) -and -not $previous.ContainsKey($rel)) {
        throw "Refusing to overwrite a file that does not belong to this mod: $dst"
    }
    $newFiles += [pscustomobject]@{ path = $rel; size = $src.Length; sha256 = (Get-Sha256 $src.FullName) }
    if (-not $DryRun) {
        New-Item -ItemType Directory -Force -Path (Split-Path $dst) | Out-Null
        Copy-Item -LiteralPath $src.FullName -Destination $dst -Force
    }
}
# files of the previous version that are no longer in the package: remove only if unchanged
$newSet = @{}; foreach ($f in $newFiles) { $newSet[$f.path] = $true }
$kept = @()
foreach ($old in $previous.Keys) {
    if ($newSet.ContainsKey($old)) { continue }
    $p = Join-Path $modsDir $old
    if (Test-Path -LiteralPath $p) {
        if ((Get-Sha256 $p) -eq $previous[$old]) { if (-not $DryRun) { Remove-Item -LiteralPath $p -Force } }
        else { $kept += $old; Write-Warning "Kept (changed by user): $p" }
    }
}
$record = [pscustomobject]@{ mod = $ModId; version = $pkgInfo.version; installed = (Get-Date).ToString("s"); files = $newFiles; kept_changed = $kept }
if (-not $DryRun) {
    New-Item -ItemType Directory -Force -Path (Split-Path $recordPath) | Out-Null
    $record | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $recordPath -Encoding UTF8
}
Write-Host ("{0}: {1} file(s){2}" -f ($(if ($DryRun) { "DRY RUN, would install" } else { "Installed" })), $newFiles.Count, $(if ($kept.Count) { ", $($kept.Count) changed file(s) kept" } else { "" }))
Write-Host "Turn the Russian voice-over off without uninstalling: <game>\UserData\$ModId.cfg -> enabled = false"
