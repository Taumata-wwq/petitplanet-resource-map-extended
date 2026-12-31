# 构建说明（v1.1.2-6 非官方衍生版）

## 环境

- Windows 10 1903+ / Windows 11 x64
- 运行时：系统内置的 **.NET Framework 4.8**（Win10 1903+ 与 Win11 自带，无需单独安装 .NET 9）与 Microsoft Edge WebView2 Runtime（Windows 11 一般已自带，Win10 多随 Edge 更新安装）
- 重新编译启动器：.NET SDK 9 或更高；首次还原会从 NuGet 获取编译期参考程序集包 `Microsoft.NETFramework.ReferenceAssemblies`（仅编译期使用，不进入输出目录）

## 重新编译启动器

启动器源码在 `launcher-src/`（.NET Framework 4.8 WPF + WebView2），已内置 WebView2 托管库与加载器：

```powershell
cd launcher-src
dotnet build -c Release --nologo
```

将 `launcher-src/bin/Release/net48/` 下的以下文件复制到本目录覆盖即可：

- `PetitPlanetMap.exe`
- `PetitPlanetMap.exe.config`
- `Microsoft.Web.WebView2.Core.dll`
- `WebView2Loader.dll`

启动器清单 `launcher-src/app.manifest` 已设置 `requireAdministrator`，双击运行时由系统弹出 UAC 提权。

## 目录说明

- `runtime/`：Python 3.14 运行时与依赖（numpy / Pillow）。
- `snapshot_server.py` 等 `.py`：v1.1.2 抓取与服务端逻辑（含本地流式抓取与资源缓存优化）；`update_manager.py` 负责更新检查、补丁包下载与暂存。
- `snapshot_view.html`：地图页面（已移除公告、免责声明、源码地址等提示；采用顶部操作栏 + 中间纯地图 + 右侧生物筛选/图例/玩家信息栏布局，右侧栏内容超出时使用覆盖式滚动条，内置新旧快照对比与刷新提示）。
- `map-assets/`：贴图、hitmask、three.js、模型与站点数据。
- `icons/`：图标与 `manifest.json`（由 v1.0.6.3 兼容资源补齐）。
- `state/`：静态名称/品质/图鉴/菜谱数据、`schema-types.json.gz`；运行后生成的抓取缓存也在该目录。
- `launcher-src/`：启动器源码（WPF + WebView2，.NET Framework 4.8）。
- `docs/screenshots/`：README 界面截图，全部使用虚拟演示数据生成。
- `UPSTREAM.md`、`ASSETS.md`、`TAKEDOWN.md`、`THIRD_PARTY_NOTICES.md`：上游归属、素材边界与权利人下架说明。

## GitHub 仓库

仓库地址：<https://github.com/Taumata-wwq/petitplanet-resource-map-extended>

- 仓库只提交源码、静态资源、文档与虚拟演示截图；个人 `state/` 运行数据、日志、`__pycache__`、`launcher-src/bin/`、`launcher-src/obj/` 由 `.gitignore` 排除。
- 仓库中的 `state/terrain.json` 为仅保留名称映射的基准文件；本地运行产生的地形缓存不提交。
- 完整分享包通过 GitHub Releases 提供。

## 更新检查与补丁包

- 设置界面左下角“更新检查”默认不自动检查；勾选“启动时自动检查更新”后，启动/打开设置时会检查 GitHub 最新 Release。
- 检查逻辑读取仓库 `Taumata-wwq/petitplanet-resource-map-extended` 的 `/releases/latest`；当前版本为 `v1.1.2-6`，通过标签版本号比较判断是否有更新。
- 发布新版本时建议同时上传补丁包：`PetitPlanet-Resource-Map-vX.Y.Z-patch.zip`（优先使用）与完整包 `PetitPlanet-Resource-Map-vX.Y.Z-share.zip`（无补丁包时回退使用）。
- 补丁包内文件路径直接对应程序根目录（也兼容单个顶层文件夹包裹）；更新时只会覆盖包内文件，`state/` 下仅允许更新静态目录文件，个人设置、日志、快照、地形缓存等运行数据会被跳过，不会覆盖。
- 点击“下载并更新”后，本地服务下载并校验 SHA-256、解压到 `state/update/staging`，启动器随后退出，由 PowerShell 辅助进程替换文件并重新启动 `PetitPlanetMap.exe`；日志写入 `state/update/update.log`。
- 更新源可通过环境变量 `PP_UPDATE_REPO`、`PP_UPDATE_API_BASE` 覆盖，便于本地测试。

## 打包分享包

分享包目录结构为 `PetitPlanet-Resource-Map-v1.1.2-6-share/`，打包前先执行 `dotnet build -c Release --nologo` 并更新根目录启动器文件。

需要包含：

- 启动器与 WebView2 依赖：`PetitPlanetMap.exe`、`PetitPlanetMap.exe.config`、`Microsoft.Web.WebView2.Core.dll`、`WebView2Loader.dll`
- 顶层 `.py` 脚本与前端资源：`snapshot_view.html`、`snapshot_extras.js`、`snapshot_extras.css`、`handbook_data.json`、`sampling-policy.json`
- 文档与说明：`README.md`、`BUILD.md`、`UPSTREAM.md`、`ASSETS.md`、`TAKEDOWN.md`、`THIRD_PARTY_NOTICES.md`、`LICENSE`
- `docs/screenshots/`：README 引用的虚拟演示截图
- `icons/`、`map-assets/`、`runtime/`
- `launcher-src/`（不包含 `bin/`、`obj/`）
- `state/` 静态数据：`codex_catalog.json`、`recipe_catalog.json`、`collection_catalog.json`、`design_cards.json`、`museum_catalog.json`、`gelian_prices.json`、`habitat_catalog.json`、`blueprint_catalog.json`、`quality_by_config.json`、`quality_by_name.json`、`schema-audit.json`、`schema-types.json.gz`、`terrain_names.json`，以及仅保留 `names` / `names_by_config` / `official_names_by_config` / `official_names_by_stem` 的 `terrain.json` 基准文件

不要打包运行时生成的日志、缓存、账号进度、个人设置与本地地图/游戏数据：`state/live-latest.json`、`state/live-timeline.jsonl`、`state/star_map*.json`、`state/codex_objects.json`、`state/codex_variants.json`、`state/shop_daily.json`、`state/tvshop_daily.json`、`state/wildlife_history.json`、`state/capture-*.jsonl`、`state/capture-analysis.json`、`state/launcher_settings.json`、`state/launcher.log`、`state/theme.json`、`state/config.json`、`state/discovery.json`、`state/pointers.json`、`state/entity-pointers.json`、`state/static_entities.json`、`state/terrain_bg.png`、`state/terrain_hash.json`、`state/terrain_identity.json`、`state/world_identity.key`，以及 `.pyc`、`__pycache__/`、`launcher-src/bin/`、`launcher-src/obj/`、根目录 `*.old`。
