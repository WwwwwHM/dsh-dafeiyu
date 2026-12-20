# 直接启动《杀戮尖塔 2》（不构建；桌宠「对话 / 菜单打开游戏」用）
param([string]$GamePath = 'F:\SteamLibrary\steamapps\common\Slay the Spire 2')
$ErrorActionPreference = 'Stop'
$env:DAFEIYU_DATA_DIR = 'F:\Code\dsh-dafeiyu\data'
$exe = Join-Path $GamePath 'SlayTheSpire2.exe'
if (-not (Test-Path $exe)) {
    Write-Host "找不到杀戮尖塔 2：$exe"
    exit 1
}
$modDll = Join-Path $GamePath 'mods\Dafeiyu\Dafeiyu.dll'
if (-not (Test-Path $modDll)) {
    Write-Host '提示：还没有在 mods\Dafeiyu 里找到大肥鱼 Mod，先运行 scripts\dev_cycle.ps1 -NoLaunch 构建部署。'
}
Start-Process -FilePath $exe -WorkingDirectory $GamePath
Write-Host '已启动《杀戮尖塔 2》；鱼鱼会自动接着存档继续爬塔。'
