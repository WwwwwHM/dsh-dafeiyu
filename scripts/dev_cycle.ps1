param([switch]$NoLaunch, [switch]$SkipKill)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$env:DAFEIYU_DATA_DIR = 'F:\Code\dsh-dafeiyu\data'
if (-not $SkipKill) {
    Get-Process SlayTheSpire2 -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Seconds 2
}
$env:DOTNET_ROOT = 'E:\Cache\dotnet'
$env:PATH = 'E:\Cache\dotnet;' + $env:PATH
Set-Location (Join-Path $root 'Dafeiyu')
& 'E:\Cache\dotnet\dotnet.exe' build Dafeiyu.csproj -v:minimal 2>&1 | Select-Object -Last 16
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
if (-not $NoLaunch) {
    $exe = 'F:\SteamLibrary\steamapps\common\Slay the Spire 2\SlayTheSpire2.exe'
    Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe)
    Write-Host 'Launched SlayTheSpire2'
}
