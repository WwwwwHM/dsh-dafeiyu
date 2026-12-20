param([switch]$Build, [switch]$Restart)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$env:DAFEIYU_DATA_DIR = 'F:\Code\dsh-dafeiyu\data'
$petDir = Join-Path $root 'desktop_pet'
$exe = Join-Path $petDir 'bin\Release\net9.0-windows\DafeiyuPet.exe'
$frames = Join-Path $petDir 'assets\frames\frames.json'

# 1) 帧序列不存在时先用 Python 从 webm 提取
if (-not (Test-Path $frames)) {
    Write-Host '未找到桌宠帧序列，正在从 webm 提取（scripts\extract_pet_frames.py）…'
    & python (Join-Path $root 'scripts\extract_pet_frames.py')
}

# 2) 需要时构建桌宠程序
if ($Build -or -not (Test-Path $exe)) {
    $env:DOTNET_ROOT = 'E:\Cache\dotnet'
    $env:PATH = 'E:\Cache\dotnet;' + $env:PATH
    Write-Host '正在构建大肥鱼桌宠…'
    & 'E:\Cache\dotnet\dotnet.exe' build (Join-Path $petDir 'DafeiyuPet.csproj') -c Release -v:minimal | Select-Object -Last 3
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

# 3) 确保本地后台服务在运行（桌宠自己也会尝试拉起，这里先起好）
$needServer = $true
try {
    $r = Invoke-WebRequest 'http://127.0.0.1:5188/api/health' -UseBasicParsing -TimeoutSec 2
    if ($r.StatusCode -eq 200) { $needServer = $false }
} catch { }
if ($needServer) {
    Start-Process -FilePath 'python' -ArgumentList (Join-Path $root 'fish_tank\server.py'), '--port', '5188' -WorkingDirectory $root -WindowStyle Hidden
    Start-Sleep -Milliseconds 800
}

# 4) 启动桌宠（已在运行时可加 -Restart 重启）
$running = Get-Process DafeiyuPet -ErrorAction SilentlyContinue
if ($running -and -not $Restart) {
    Write-Host '大肥鱼桌宠已经在运行啦～（右键桌宠可以投喂 / 暂停种田 / 结束游戏 / 聊天 / 退出）'
    exit 0
}
if ($running -and $Restart) {
    $running | Stop-Process -Force
    Start-Sleep -Milliseconds 600
}
Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe)
Write-Host '大肥鱼桌宠已启动：她会一直置顶在屏幕上，左键摸摸、拖拽移动、右键菜单可以投喂 / 暂停 / 结束游戏 / 聊天。'
