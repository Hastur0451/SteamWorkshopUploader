---
name: steam-workshop-uploader
description: Use the standalone Steam Workshop Uploader CLI (swu.exe) or its built-in MCP server (swu.exe mcp) to scan installed Steam games, inspect mod folders, read Workshop items/tags, upload new mods, and incrementally update existing Steam Workshop items without SteamCMD login.
---

# Steam Workshop Uploader (AI Agent Guide)

Use `swu.exe` (either via its **MCP stdio server** or directly via **CLI with `--json`**) to automate Steam Workshop operations through the user's running desktop Steam client — no SteamCMD credentials required.

## Option 1: MCP Server Configuration (Recommended)

Add the following entry to your MCP client config (Claude Code, Cursor, Antigravity, Codex, etc.):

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

### Exposed MCP Tools

| Tool | Required Args | Optional Args | Purpose |
| --- | --- | --- | --- |
| `scan_steam_games` | — | — | List locally installed Steam games and their AppIDs. |
| `inspect_mod_folder` | `folder` | `preview` | Check file count, size, metadata (xml/json), preview dimensions vs 1 MB limit, and suspicious dev/temp files. |
| `list_workshop_items` | `appId` | `pages` | List Workshop items published by the signed-in Steam user. |
| `get_workshop_item` | `appId`, `itemId` | — | Read live title, full description, visibility, tags, update time, and URL. |
| `list_workshop_tags` | `appId` | `pages` | Fetch existing Workshop tags from top-voted items for that game. |
| `upload_workshop_mod` | `appId`, `folder`, `title` | `description`, `preview`, `visibility`, `tags`, `changeNote`, `allowLargePreview` | Create and upload a **new** Workshop item (`visibility` defaults to `private`). |
| `update_workshop_mod` | `appId`, `itemId` | `folder`, `title`, `description`, `preview`, `visibility`, `tags`, `clearTags`, `changeNote`, `allowLargePreview` | **Incrementally update** an existing item (only supplied fields are modified). |

## Option 2: Headless CLI (`swu.exe`)

All commands emit UTF-8 JSON with `{ ok, command, errorCode, error, data }` when `--json` is passed, and write progress logs to `stderr` only.

- Exit codes: `0` = success, `1` = runtime/Steam error, `2` = invalid arguments.

```powershell
# 1. Scan installed Steam games
swu.exe games --json

# 2. Inspect mod folder before uploading (does not require Steam running)
swu.exe inspect --folder "C:\path\to\mod" --json

# 3. List your published Workshop items for a game
swu.exe list --appid <APP_ID> --json

# 4. Read live details for an existing Workshop item
swu.exe info --appid <APP_ID> --item-id <ITEM_ID> --json

# 5. Discover existing Workshop tags
swu.exe tags --appid <APP_ID> --json

# 6. Upload a NEW Workshop item (defaults to private visibility)
swu.exe upload --appid <APP_ID> --folder "C:\path\to\mod" --title "My Mod" --desc-file "desc.txt" --preview "preview.png" --visibility private --tags "Gameplay,QoL" --note "Initial release" --json

# 7. Incrementally UPDATE an existing item (only pass fields you want to change)
swu.exe update --appid <APP_ID> --item-id <ITEM_ID> --folder "C:\path\to\mod" --note "v1.1.0 bug fixes" --json
```

## Safe AI Workflow

1. **Always run `inspect_mod_folder` / `swu inspect` first**:
   - Confirm `report.exists == true` and `report.fileCount > 0`.
   - Warn the user if `report.suspiciousFiles` is non-empty (e.g. `.cs`, `.csproj`, `.pdb`, `.git`, `obj`).
   - Confirm preview image is within Steam's 1 MB limit (`preview.exceedsSteamLimit == false`) unless the user explicitly allows overriding it.
2. **Confirm target AppID and ItemID**:
   - Use `scan_steam_games` / `list_workshop_items` if uncertain.
   - Prefer `visibility: "private"` for brand-new uploads unless the user explicitly asks for `"public"`.
3. **Prefer incremental updates**:
   - When updating an existing Workshop item, pass **only** the fields the user asked to change so title, description, tags, visibility, and preview image are not accidentally overwritten.
4. **Desktop Steam prerequisite**:
   - If Steam returns `STEAM_INIT_FAILED`, remind the user to start and sign in to the desktop Steam client and retry.
