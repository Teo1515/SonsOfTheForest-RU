<#
  SonsOfTheForestRU - uninstall. Removes ONLY the files recorded in Mods\SonsOfTheForestRU\installed_files.json whose
  SHA-256 still matches (files changed by the user are kept and listed). Game files, saves and other mods are not touched.
  The settings file UserData\SonsOfTheForestRU.cfg is kept unless -RemoveConfig is given.

  .\uninstall.ps1 [-GameDir "D:\...\Sons Of The Forest"] [-RemoveConfig] [-DryRun]
#>
param(
    [string]$GameDir = "",
    [switch]$RemoveConfig,
    [switch]$DryRun
)
$ErrorActionPreference = "Stop"
$ModId = "SonsOfTheForestRU"
if (-not $GameDir) {
    $steam = (Get-ItemProperty -Path "HKCU:\Software\Valve\Steam" -Name SteamPath -ErrorAction SilentlyContinue).SteamPath
    $cands = @()
    if ($steam) {
        $vdf = Join-Path $steam "steamapps\libraryfolders.vdf"
        if (Test-Path $vdf) { foreach ($m in [regex]::Matches((Get-Content $vdf -Raw), '"path"\s+"([^"]+)"')) { $cands += (Join-Path ($m.Groups[1].Value -replace '\\\\', '\') "steamapps\common\Sons Of The Forest") } }
    }
    $GameDir = ($cands | Where-Object { Test-Path (Join-Path $_ "Mods\$ModId\installed_files.json") } | Select-Object -First 1)
}
if (-not $GameDir) { throw "Installation not found. Run: .\uninstall.ps1 -GameDir 'D:\path\to\Sons Of The Forest'" }
if (Get-Process -Name "SonsOfTheForest" -ErrorAction SilentlyContinue) { throw "Close the game before uninstalling." }
$modsDir = Join-Path $GameDir "Mods"
$recordPath = Join-Path $modsDir "$ModId\installed_files.json"
if (-not (Test-Path $recordPath)) { throw "No installation record at $recordPath - nothing removed." }
$rec = Get-Content $recordPath -Raw | ConvertFrom-Json
$removed = 0; $kept = @()
foreach ($f in $rec.files) {
    $p = Join-Path $modsDir $f.path
    if (-not (Test-Path -LiteralPath $p)) { continue }
    $sha = [System.Security.Cryptography.SHA256]::Create(); $fs = [System.IO.File]::OpenRead($p)
    try { $h = ([System.BitConverter]::ToString($sha.ComputeHash($fs)) -replace '-', '').ToLowerInvariant() } finally { $fs.Dispose(); $sha.Dispose() }
    if ($h -eq $f.sha256) {
        if (-not $DryRun) { Remove-Item -LiteralPath $p -Force }
        $removed++
    } else { $kept += $p }
}
if (-not $DryRun) {
    Remove-Item -LiteralPath $recordPath -Force
    $dir = Join-Path $modsDir $ModId
    if (Test-Path $dir) {
        Get-ChildItem -LiteralPath $dir -Recurse -Directory | Sort-Object { $_.FullName.Length } -Descending |
            Where-Object { -not (Get-ChildItem -LiteralPath $_.FullName -Force) } | Remove-Item -Force
        if (-not (Get-ChildItem -LiteralPath $dir -Force)) { Remove-Item -LiteralPath $dir -Force }
    }
    $cfg = Join-Path $GameDir "UserData\$ModId.cfg"
    if ($RemoveConfig -and (Test-Path $cfg)) { Remove-Item -LiteralPath $cfg -Force }
}
Write-Host ("{0} {1} file(s) of version {2}" -f ($(if ($DryRun) { "DRY RUN, would remove" } else { "Removed" })), $removed, $rec.version)
foreach ($k in $kept) { Write-Warning "Kept (changed after install): $k" }
