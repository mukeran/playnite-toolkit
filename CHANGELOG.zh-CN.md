# 更新日志

[English](CHANGELOG.md) | **简体中文**

本文档记录 **Playnite Toolkit** 与 **Harmony Enhanced** 的所有主要变更。

## [2.1.0] - 2026-12-27

### 新增与改进
- **现代化 .NET 构建、包管理与 CI/CD**：
  - 迁移至标准 `PlayniteToolkit.sln`、SDK-style `net462` WPF `.csproj`、`Directory.Build.props`、`Directory.Build.targets` 与 NuGet Central Package Management（`Directory.Packages.props`，引入官方 `PlayniteSDK 6.20.0`、`Lib.Harmony 2.2.2` 与 `Microsoft.NETFramework.ReferenceAssemblies.net462`）。
  - 新增 xUnit（x86 `net462` + WPF STA 运行器）自动化测试工程（`tests/PlayniteToolkit.Tests/`），覆盖核心模块、WPF STA 视图、虚拟化与可选的本机 Playnite 集成测试。
  - 新增 MSBuild `PackPlayniteAddons`（`-p:PackAddons=true`）目标，优先调用官方 Playnite `Toolbox.exe pack`（CI 环境自动回退 MSBuild `ZipDirectory`）并生成 `SHA256SUMS.txt`；新增本地开发一键部署目标 `DeployLocal`（`-p:DeployToPlaynite=true`）。
  - 新增 GitHub Actions CI（`.github/workflows/ci.yml`）与基于 `v*` 标签的自动发布工作流（`.github/workflows/release.yml`）。
- **PS5 云端与局域网全功能控制（模块 8）**：
  - 零重复登录复用官方 PlayStation 扩展的 PSN OAuth 会话，并注入稳定的 Web Apps 客户端 DUID（满足 `initiateDownload` 与 `cloudAssistedNavigation` V2 的 `device_type=WEB APPS` 校验）。
  - 原生接管 Playnite 安装 / 卸载 / 游玩操作，支持机身 + M.2 SSD 剩余空间统计与已安装游戏同步、云端远程卸载、云端「在主机上游玩」、云端唤醒/待机休眠、局域网 UDP 9302 唤醒兜底，以及 Chiaki-ng / PS Remote Play 串流启动。
- **Playnite 原生虚拟化 UI（`ToolkitUi`）与交互精简**：
  - 缓存 Playnite 主题调色板（`ToolkitThemePalette`），自动适配默认主题、Harmony 以及第三方深/浅色主题。
  - 紧凑 4 标签页 `ToolkitSettingsView`（支持侧边栏显隐保存即刻生效，无需重启）；全虚拟化（`VirtualizingStackPanel` + `Recycling` + `ScrollUnit.Pixel`）、异步加载的 `MergeManagerView`、`Ps5ManagerView`（含游戏图标）与 `BeatenAuditView`；分组扩展菜单与侧边栏视图实例复用。
- **全部 38 语种完整国际化与动态多语言译名**：
  - 补全 Playnite 支持的全部 38 种官方界面语言字典（`Localization/*.xaml`，每份 594 键，由 WPF `XamlReader.Parse` 单元测试全量校验）。
  - 双语游戏标题自动跟随 Playnite 当前语言（英文主标题 + 当前语言副标题；英语界面自动隐藏副标题），支持启动后台自动拉取与点选游戏即时补全。
  - 完整本地化 `Harmony Enhanced` 主题内的成就徽章与悬停提示（含「完美游戏」、「神话成就」与「已通关」）。

### 移除
- 移除早期原始 `csc.exe` 与手写 zip 脚本（`build.ps1`、`verify.ps1`、`deploy.ps1`、`package.ps1`、`scripts/restore-deps.ps1`）及已合并的旧插件目录。

## [2.0.0] - 2026-12-26

### 新增
- 将全部 Playnite 增强模块整合为统一的 `PlayniteToolkit`（多语言名称与搜索、跨平台合并管理、PSN 奖杯严格匹配、WinCondition 自动通关追踪与徽章、完成状态分组自定义排序、TrueGaming 请求限流、Demo 自动清理、同平台副本差异与合并组 PS+ 徽标、平台图标分组与防双击误触），并与 `Harmony Enhanced` 主题协同发布。
