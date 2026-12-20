@echo off
rem 启动「大肥鱼桌宠」：后台服务 + 透明置顶的桌宠窗口（首次会自动构建）
start "" powershell -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "%~dp0scripts\start_pet.ps1" %*
exit /b 0
