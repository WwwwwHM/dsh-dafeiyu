param(
  [string]$Provider = 'opencode-go',
  [string]$BaseUrl = '',
  [string]$Model = '',
  [string]$ApiKey = '',
  [switch]$ClearKey
)
# 配置/清除桌宠聊天用的 OpenAI 兼容接口（等价于旧网页面板里的「配置 API Key」）
# 例：powershell -File scripts\set_llm_key.ps1 -Provider opencode-go -ApiKey oc_sk_xxx
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$body = @{ provider = $Provider }
if ($BaseUrl) { $body.baseUrl = $BaseUrl }
if ($Model) { $body.model = $Model }
if ($ApiKey) { $body.apiKey = $ApiKey }
if ($ClearKey) { $body.clearKey = $true }
$json = $body | ConvertTo-Json
try {
    $r = Invoke-RestMethod 'http://127.0.0.1:5188/api/llm' -Method Post -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes($json))
} catch {
    Write-Host "连接本地后台失败（请先启动桌宠，或运行 python fish_tank\server.py）：$($_.Exception.Message)"
    exit 1
}
if ($r.ok) {
    Write-Host '已保存聊天接口配置（只保存在本机 data\llm_config.json）：'
    $r.llm | Select-Object provider, baseUrl, model, hasKey, apiKeyMasked | Format-List
} else {
    Write-Host ($r | ConvertTo-Json -Depth 4)
}
