# Steam Workshop Uploader

A lightweight, general-purpose Windows tool for uploading and updating Steam Workshop mods directly through your logged-in desktop Steam client — **no SteamCMD login required**, with both a **standalone GUI** and **AI-ready CLI / MCP Server**.

一个轻量、通用的 Steam 创意工坊上传工具：通过本地已登录的 Steam 客户端直接上传与更新模组，**无需反复登录 SteamCMD**，同时提供 **免安装单文件 GUI** 和 **供 AI / 脚本直接调用的 CLI + MCP Server**。

---

## 直接下载使用 (GitHub Releases)

前往本仓库右侧 **[Releases](https://github.com/Hastur0451/SteamWorkshopUploader/releases)** 页面下载最新版本的独立单文件程序（Windows x64，**无需安装 .NET Runtime**）：

- **`SteamWorkshopUploader.exe`**：图形界面上传器，双击直接启动。
- **`swu.exe`**：无头命令行工具 + 内置 MCP Server（供 AI Agent / 自动化脚本调用）。
- **`SteamWorkshopUploader-vX.Y.Z-win-x64.zip`**：包含上述两个 exe、`README.md`、`LICENSE` 与 AI 技能说明 `skills/steam-workshop-uploader/SKILL.md`。

> 唯一前提：运行前请确保桌面版 **Steam 客户端已启动并处于登录状态**。

---

## 功能特性 (简体中文)

- **免登录直连 Steam**：基于 `Steamworks.NET.AnyCPU` 与本地 Steam 客户端通信，无需 SteamCMD 账号密码或令牌验证。
- **独立单文件运行**：发布版自包含 .NET 运行时与原生 `steam_api64.dll`，下载单个 `.exe` 即可运行。
- **多游戏 AppID 支持**：
  - 自动扫描本机所有 Steam 库目录（注册表、`libraryfolders.vdf`、`appmanifest_*.acf`）。
  - 支持下拉选择已安装游戏、手动输入任意 AppID、保留最近记录，并按游戏分别记忆目录、封面图与工坊 ID。
  - 切换已连接的游戏时自动保存配置并重启进程以重新绑定 AppID（Steamworks SDK 单进程限制）。
- **上传新模组 / 增量更新已有模组**：
  - 支持按需勾选更新项（标题、简介、封面图、可见性、标签），避免误覆盖线上内容。
  - 支持查询任意工坊 ID 的线上完整标题、简介、可见性与标签，并一键回填表单。
- **通用模组目录检查**：
  - 不强依赖特定游戏的 `manifest.xml`，非空目录即可上传；自动统计文件数与总体积。
  - 自动尝试识别 `manifest.xml`、`About\About.xml`、`manifest.json`、`mod.json`、`info.json`、`modinfo.json`。
  - 纯托管解析 PNG/JPEG/GIF/BMP 封面图尺寸并校验 **1 MB** 限制；提醒疑似源码/调试/临时文件。
- **AI Agent 直接调用支持（CLI + MCP Server + Skill）**：
  - `swu.exe` 提供全流程 `--json` 结构化输出，进度信息仅走 `stderr`，便于脚本和 AI 解析。
  - `swu.exe mcp` 内置 stdio JSON-RPC 2.0 MCP Server，通过子进程隔离执行 Steamworks 调用，可在一个 MCP 会话中自由操作多个不同 AppID 的游戏。
  - 附带即用型 Agent 技能文件 [SKILL.md](skills/steam-workshop-uploader/SKILL.md)。

---

## AI 调用方式 (CLI & MCP Server)

### 1. 作为 MCP Server 接入 AI 工具（推荐）

在 Claude Code / Cursor / Antigravity / Codex 等支持 MCP 的工具配置中添加：

```json
{
  "mcpServers": {
    "steam-workshop-uploader": {
      "command": "C:\\path\\to\\swu.exe",
      "args": ["mcp"]
    }
  }
}
```

内置 7 个 MCP 工具：
- `scan_steam_games`：扫描本机已安装的 Steam 游戏及 AppID
- `inspect_mod_folder`：检查模组文件夹体积、元数据、封面图 1 MB 限制及可疑文件（无需启动 Steam）
- `list_workshop_items`：列出当前账号在指定游戏下已发布的工坊条目
- `get_workshop_item`：读取指定工坊 ID 的实时标题、简介、可见性与标签
- `list_workshop_tags`：拉取指定游戏创意工坊已有标签
- `upload_workshop_mod`：创建并上传新模组（默认 `private`）
- `update_workshop_mod`：增量更新已有模组（仅修改传入字段）

### 2. 通过 CLI 直接调用（JSON 输出）

```powershell
# 扫描本机 Steam 游戏
swu.exe games --json

# 上传前检查模组目录（无需 Steam 运行）
swu.exe inspect --folder "C:\path\to\mod" --json

# 列出已发布模组
swu.exe list --appid <APP_ID> --json

# 查询指定条目详情
swu.exe info --appid <APP_ID> --item-id <ITEM_ID> --json

# 获取工坊已有标签
swu.exe tags --appid <APP_ID> --json

# 上传新模组（默认 private）
swu.exe upload --appid <APP_ID> --folder "C:\path\to\mod" --title "My Mod" --desc-file "desc.txt" --preview "preview.png" --visibility private --tags "Gameplay,QoL" --note "Initial release" --json

# 增量更新已有模组（未传入字段保持不变）
swu.exe update --appid <APP_ID> --item-id <ITEM_ID> --folder "C:\path\to\mod" --note "v1.1.0" --json
```

退出码：`0` 成功，`1` 运行/Steam 错误，`2` 参数错误。

---

## 本地构建与打包 (From Source)

需要 Windows 10/11 (x64) 与 [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)：

```powershell
# 构建整个解决方案
dotnet build SteamWorkshopUploader.sln -c Release

# 运行图形界面
dotnet run --project src\SteamWorkshopUploader\SteamWorkshopUploader.csproj -c Release

# 一键打包免安装单文件 EXE 到 publish\（也可直接双击 publish.bat）
publish.bat
```

推送形如 `v1.1.0` 的 Git 标签时，GitHub Actions（`.github/workflows/release.yml`）会自动构建并发布包含单文件 `SteamWorkshopUploader.exe`、`swu.exe` 和压缩包的 Release。

---

## English Overview

Download prebuilt **self-contained single-file Windows x64 executables** directly from **[Releases](https://github.com/Hastur0451/SteamWorkshopUploader/releases)** (no .NET Runtime required):

- **`SteamWorkshopUploader.exe`** — GUI uploader (double-click to run).
- **`swu.exe`** — Headless CLI (`--json`) and built-in stdio **MCP Server** (`swu.exe mcp`) for AI agents.

### Prerequisites
- Windows 10/11 (x64)
- Desktop Steam client running and signed in (not required for `games` / `inspect`).

### AI / MCP Quick Setup

```json
{
  "mcpServers": {
    "steam-workshop-uploader": {
      "command": "C:\\path\\to\\swu.exe",
      "args": ["mcp"]
    }
  }
}
```

See [skills/steam-workshop-uploader/SKILL.md](skills/steam-workshop-uploader/SKILL.md) for the complete AI agent workflow and CLI reference.

## Project Layout

- `src/SteamWorkshopUploader.Core` — Shared library (Steam library scanner, pure-managed mod/image inspector, settings store, headless Steamworks client).
- `src/SteamWorkshopUploader` — Windows Forms GUI (`SteamWorkshopUploader.exe`).
- `src/SteamWorkshopUploader.Cli` — Headless CLI & MCP stdio server (`swu.exe`).
- `skills/steam-workshop-uploader/SKILL.md` — Agent skill guide.
- `.github/workflows/release.yml` — Automated GitHub Release workflow for `v*` tags.

## License

This project is licensed under the [MIT License](LICENSE).
