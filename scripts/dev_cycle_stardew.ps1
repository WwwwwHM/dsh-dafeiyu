param([switch]$NoLaunch, [switch]$SkipKill)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$env:DAFEIYU_DATA_DIR = 'F:\Code\dsh-dafeiyu\data'
if (-not $SkipKill) {
    Get-Process StardewModdingAPI -ErrorAction SilentlyContinue | Stop-Process -Force
    Get-Process 'Stardew Valley' -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Seconds 2
}
$env:DOTNET_ROOT = 'E:\Cache\dotnet'
$env:PATH = 'E:\Cache\dotnet;' + $env:PATH
Set-Location (Join-Path $root 'Dafeiyu.Stardew')
& 'E:\Cache\dotnet\dotnet.exe' build Dafeiyu.Stardew.csproj -c Release -v:minimal 2>&1 | Select-Object -Last 16
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
if (-not $NoLaunch) {
    $game = 'F:\SteamLibrary\steamapps\common\Stardew Valley'
    Start-Process -FilePath (Join-Path $game 'StardewModdingAPI.exe') -WorkingDirectory $game
    Write-Host 'Launched Stardew Valley via SMAPI'
}
