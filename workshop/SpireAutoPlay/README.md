# 尖塔全自动爬塔 · Spire AutoPlay —— Steam 创意工坊工作区

- 游戏：《杀戮尖塔 2》（Slay the Spire 2，AppID 2868840）
- 创意工坊物品 ID：`3859516332`（`mod_id.txt`，不要手动改动）
- 物品链接：https://steamcommunity.com/sharedfiles/filedetails/?id=3859516332
- 来源项目：`SpireAutoPlay/`（独立版自动爬塔 Mod，不含大肥鱼 / 桌宠 / 投喂内容）
- 离线安装包：`dist/SpireAutoPlay-v1.0.0.zip`（也可由 `release/SpireAutoPlay/` 重新打包）
- 上传工具：Mega Crit 官方 `ModUploader` v0.4.0（https://github.com/MegaCrit/sts2-mod-uploader/releases）
- 提交时间：2026-12-20 16:19（首次上传；Mega Crit 审核通过前玩家无法下载）

## 目录说明

| 路径 | 说明 |
| --- | --- |
| `content/` | 会上传到创意工坊的 Mod 文件：`SpireAutoPlay.dll` + `SpireAutoPlay.json` |
| `workshop.json` | 工坊条目设置：标题「尖塔全自动爬塔 · Spire AutoPlay」、可见性 `public`、标签 `Utility`、更新说明；无依赖、无内容分级 |
| `description.txt` | 工坊页面说明（存在此文件时忽略 `workshop.json` 的 `description` 字段） |
| `image.png` | 工坊封面（512×512 尖塔剪影，无任何大肥鱼素材，须小于 1MB） |
| `release/SpireAutoPlay/` | 手动安装包内容：`SpireAutoPlay.dll`、`SpireAutoPlay.json`、`README.txt` |
| `mod_id.txt` / `uploaded_content.txt` | 上传器生成，更新与查询审核状态需要，保留 |

## 上传记录

- 2026-12-20 16:17 首次上传：条目 `3859516332` 已创建，但在预览图阶段遇到 `k_EResultTimeout`（`uploaded_content.txt` 未落盘）。
- 2026-12-20 16:19 用 `-i 3859516332` 对同一物品重试更新：成功提交（`Successfully uploaded ... with id 3859516332`）。

## 更新已发布的 Mod

1. 修改 `SpireAutoPlay/` 源码并构建部署（构建会自动复制到游戏 `mods\SpireAutoPlay\`；本地桌宠联调用的是 `mods\Dafeiyu\`，测试独立版时注意二者不要同时留在游戏 `mods\` 里）。
2. 把新的 `SpireAutoPlay.dll`、`SpireAutoPlay.json` 复制到本目录 `content/`（并同步 `release/SpireAutoPlay/`，重新压缩 `dist/SpireAutoPlay-v1.0.0.zip`）；如有变化，更新 `workshop.json` 里的 `changeNote`、`description.txt` 与 `content/SpireAutoPlay.json` 版本号。
3. 运行上传器（Steam 客户端需保持登录，且本机命令行需走代理 `http://127.0.0.1:65532`）：

```powershell
$env:HTTP_PROXY='http://127.0.0.1:65532'; $env:HTTPS_PROXY='http://127.0.0.1:65532'
& 'ModUploader.exe' upload -w 'F:\Code\dsh-dafeiyu\workshop\SpireAutoPlay'
& 'ModUploader.exe' status -w 'F:\Code\dsh-dafeiyu\workshop\SpireAutoPlay'
```

`status` 返回 `Not seen yet` 表示刚上传、审核系统还没同步到；`Waiting to be checked` 表示已在审核队列；`Approved` 即玩家可下载；若被拒会给出违反的规则（见 https://megacrit.com/sts2-mod-rules/）。`ModUploader.exe` 可从官方 Releases 重新下载 `ModUploader-win-x64.zip` 解压获得（`app/` 目录）。

## 工坊规则备忘（新提交适用）

- 只允许 C# / GDScript 代码：不得包含原生 exe/非 .NET dll，不得 `DllImport` / P-Invoke，不得动态生成或加载代码；当前 Mod 无上述内容。
- 不得启动或停止任何程序、不得下载/加载运行时 DLL 或 pck。
- 代码不得混淆/加密；每个账号 24 小时内最多新建 20 个工坊物品。
