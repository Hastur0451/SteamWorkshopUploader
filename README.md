# Steam Workshop Uploader

A lightweight, general-purpose Windows GUI tool for uploading and updating Steam Workshop mods directly through your logged-in desktop Steam client — no SteamCMD login required.

一个轻量、通用的 Windows 图形界面工具，通过本地已登录的 Steam 客户端直接上传与更新创意工坊模组，无需反复登录 SteamCMD。

---

## 功能特性 (简体中文)

- **免登录直连 Steam**：基于 `Steamworks.NET.AnyCPU` 与本地 Steam 客户端通信，无需 SteamCMD 账号密码或令牌验证。
- **多游戏 AppID 支持**：
  - 自动扫描本机所有 Steam 库目录（通过注册表与 `libraryfolders.vdf` / `appmanifest_*.acf`）。
  - 支持下拉选择已安装游戏、手动输入任意 AppID、保留最近使用记录。
  - 按游戏 AppID 分别记忆上次使用的模组文件夹、封面图路径与工坊 ID。
  - 切换目标游戏时会自动保存配置并重启进程以重新绑定 Steamworks AppID。
- **上传新模组 / 更新已有模组**：
  - 支持按需勾选更新项（标题、简介、封面图、可见性、标签），避免误覆盖线上内容。
  - 支持填写任意工坊 ID 点击 **“查询详情”** 读取线上完整标题、简介、可见性与标签，并可一键 **“填入标题/简介/可见性”**。
- **通用模组目录检查**：
  - 不强依赖特定游戏的 `manifest.xml`，空文件夹外均可直接上传。
  - 自动统计文件数量与总体积，并尝试识别常见元数据文件（`manifest.xml`、`About\About.xml`、`manifest.json`、`mod.json`、`info.json`、`modinfo.json`）。
  - 自动识别常见封面图文件名，显示图片尺寸与大小，并在超过 **1 MB**（Steam 封面图限制）时标红提示与确认。
  - 提示文件夹中疑似源码/调试/临时文件（如 `.cs`、`.csproj`、`.pdb`、`.git`、`obj` 等）。
- **工坊标签管理**：
  - 自动读取当前模组已有标签并勾选。
  - 从目标游戏的 Steam 创意工坊拉取前排模组已有标签（最多 2 页 / 100 条）。
  - 支持逗号分隔手动添加自定义标签。

### 环境要求

- Windows 10/11 (x64)
- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)（或运行 `publish.bat` 发布的框架依赖包需要 .NET 9 Desktop Runtime）
- 已启动并登录的桌面 Steam 客户端

### 构建与运行

```powershell
# 编译
dotnet build SteamWorkshopUploader.csproj -c Release

# 直接运行
dotnet run --project SteamWorkshopUploader.csproj -c Release

# 可选：指定初始 AppID 启动
dotnet run --project SteamWorkshopUploader.csproj -c Release -- --appid 480

# 发布可执行文件到 publish\ 目录（也可直接双击 publish.bat）
dotnet publish SteamWorkshopUploader.csproj -c Release -r win-x64 --self-contained false -o publish
```

### 注意事项

- **AppID 切换重启**：Steamworks SDK 限制单个进程只能绑定一个 AppID。因此在已连接一个游戏后切换到另一个游戏时，工具会保存当前配置并自动重启进程。
- **封面图 1 MB 限制**：Steam 创意工坊对封面图通常有 1 MB 上限。超过该大小时工具会标红提醒并在上传前二次确认。
- **首次创建协议**：若账号首次为某游戏上传工坊内容，Steam 可能会提示需前往网页端同意《Steam 创意工坊法律协议》后才会对外可见。
- **本地配置文件**：运行生成的 `steam_appid.txt` 与 `uploader_settings.json` 已加入 `.gitignore`，不会被提交到 Git 仓库。

---

## Features (English)

- **No SteamCMD Login Required**: Connects directly to your running desktop Steam client via `Steamworks.NET.AnyCPU`.
- **Multi-Game AppID Support**:
  - Automatically scans all local Steam library folders (`libraryfolders.vdf` & `appmanifest_*.acf`).
  - Pick an installed game from the dropdown or enter any Steam AppID manually, with recent-game history.
  - Saves separate profiles per AppID (last mod folder, preview image, and Workshop item ID).
  - Automatically saves state and relaunches the process when switching to a different AppID (required by Steamworks SDK).
- **Create & Update Modes**:
  - Selectively toggle title, description, preview image, visibility, and tags when updating existing items so untouched fields stay intact.
  - Query live details (title, long description, visibility, tags) for any Workshop ID and backfill them into the form with one click.
- **General-Purpose Mod Folder Inspection**:
  - Works with any game — does not require `manifest.xml`.
  - Reports file count and total size; best-effort metadata detection for `manifest.xml`, `About\About.xml`, `manifest.json`, `mod.json`, `info.json`, and `modinfo.json`.
  - Auto-detects common preview image filenames, shows image dimensions and size, and warns if the image exceeds Steam's **1 MB** preview limit.
  - Warns about common source/build/temp files (`.cs`, `.csproj`, `.pdb`, `.git`, `obj`, etc.) inside the upload folder.
- **Workshop Tag Management**:
  - Reads and checks existing tags of the selected Workshop item.
  - Fetches popular tags from the game's Steam Workshop (up to 2 pages / 100 items).
  - Supports adding comma-separated custom tags manually.

### Prerequisites

- Windows 10/11 (x64)
- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) (or .NET 9 Desktop Runtime when running a framework-dependent build)
- Desktop Steam client running and signed in

### Build, Run & Publish

```powershell
# Build
dotnet build SteamWorkshopUploader.csproj -c Release

# Run
dotnet run --project SteamWorkshopUploader.csproj -c Release

# Optional: launch directly with a specific AppID
dotnet run --project SteamWorkshopUploader.csproj -c Release -- --appid 480

# Publish to publish\ (or double-click publish.bat)
dotnet publish SteamWorkshopUploader.csproj -c Release -r win-x64 --self-contained false -o publish
```

### Notes

- **AppID Switching**: The Steamworks SDK binds one AppID per process. Switching games after connecting saves your settings and automatically relaunches with `--appid <id>`.
- **1 MB Preview Limit**: Steam Workshop enforces a 1 MB limit for preview images. Oversized images are highlighted and confirmed before uploading.
- **Ignored Runtime Files**: `steam_appid.txt` and `uploader_settings.json` are generated at runtime and excluded via `.gitignore`.

## License

This project is licensed under the [MIT License](LICENSE).
