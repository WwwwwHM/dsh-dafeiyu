# 直接通过 SMAPI 启动《星露谷物语》（不构建，仅启动）
param([string]$GamePath = 'F:\SteamLibrary\steamapps\common\Stardew Valley')
$ErrorActionPreference = 'Stop'
$env:DAFEIYU_DATA_DIR = 'F:\Code\dsh-dafeiyu\data'
$exe = Join-Path $GamePath 'StardewModdingAPI.exe'
if (-not (Test-Path $exe)) {
    Write-Host "找不到 SMAPI：$exe"
    Write-Host '请先按 README 安装 SMAPI 4.5.x，或用 -GamePath 指定星露谷目录。'
    exit 1
}
if (-not (Test-Path (Join-Path $GamePath 'Mods\Dafeiyu.Stardew\Dafeiyu.Stardew.dll'))) {
    Write-Host '提示：还没有在 Mods\Dafeiyu.Stardew 里找到大肥鱼 Mod，先运行 scripts\dev_cycle_stardew.ps1 -NoLaunch 构建部署。'
}
Start-Process -FilePath $exe -WorkingDirectory $GamePath
Write-Host '已通过 SMAPI 启动星露谷；到标题界面后鱼鱼会自动读取名字带「大肥鱼 / 肥鱼」的存档。'
