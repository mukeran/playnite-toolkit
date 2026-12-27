# Playnite Toolkit & Harmony Enhanced

[![Playnite](https://img.shields.io/badge/Playnite-10.x%20Desktop-2f6fe4)](https://playnite.link/)
[![Target](https://img.shields.io/badge/.NET%20Framework-4.6.2-512bd4)](https://dotnet.microsoft.com/)
[![Build](https://img.shields.io/badge/Build-MSBuild%20%2B%20NuGet%20CPM-0e7490)](PlayniteToolkit.sln)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

[English](README.md) | **简体中文**

一套面向 **Playnite 10 Desktop** 的开源增强套件，采用标准 **.NET SDK-style 工程、NuGet Central Package Management、xUnit + WPF STA 单元测试、Playnite 官方 `Toolbox.exe` 打包与 GitHub Actions CI/CD** 构建：

1. **`PlayniteToolkit`**：模块化原生 C# 通用插件（8 大模块独立可开关，完整适配 Playnite 全部 38 种官方界面语言，Playnite 原生主题自适应 + 虚拟化流畅 UI）；
2. **`Harmony Enhanced`**：基于 [darklinkpower/Harmony](https://github.com/darklinkpower/Harmony) 增强的桌面主题，集成多语言双标题、PS/Xbox 平台精细角标、PS+ 合并组徽标、成就栏统计增强与 4K WPF 渲染优化。

> 两者可独立安装。即使单独使用 `PlayniteToolkit` 配合 Playnite 默认主题或任意第三方深/浅色主题，所有界面均自动匹配当前主题配色。

---

## 界面预览

### 详情视图（Harmony Enhanced + 平台与 PS+ 角标 + 双语标题 + 成就信息栏）
![详情视图](docs/screenshots/zh-CN/details-view.png)

### PS5 远程控制与存储管理
![PS5 控制台与安装管理](docs/screenshots/zh-CN/ps5-console.png)

### 跨平台合并管理
![跨平台合并管理](docs/screenshots/zh-CN/merge-manager.png)

### 多语言全局搜索（`m` 前缀）
![多语言全局搜索](docs/screenshots/zh-CN/multilingual-search.png)

### 模块化设置页（Playnite 原生主题自适应）
![Playnite Toolkit 设置](docs/screenshots/zh-CN/settings.png)

---

## 功能概览

### 一、PlayniteToolkit 插件（8 大模块，均可在扩展设置中独立开关）

| 模块 | 核心能力 |
| :--- | :--- |
| **1. 多语言名称与搜索（全 38 语种）** | 完整适配 Playnite 全部 38 种官方界面语言；非英语界面自动展示「英文主标题 + 当前语言副标题」（英语界面自动隐藏副标题）；启动、点选与刷新库时自动从 Steam / Wikidata 补全当前语言译名；可选规范化 CJK 主名为英文以便排序与合并；支持 `Ctrl+F` 全局搜索（`m` 前缀，支持英文、本地化译名、首字母与自定义别名）。 |
| **2. 跨平台合并管理** | 深度联动 DuplicateHider，基于词元与语义相似度后台异步识别跨平台副本（内置续作编号、Demo/DLC 与同平台防误合规则），虚拟化侧边栏管理页支持手动合并、拆组、忽略恢复，实时生效无需重启。 |
| **3. PSN 奖杯严格匹配** | 禁用 PlayniteAchievements 的 PSN 名称模糊回退，强制精确 `npTitleId` 匹配，杜绝 PS4/PS5 跨世代未游玩副本误绑奖杯进度。 |
| **4. WinCondition 自动通关与徽章** | 只读监听 PlayniteAchievements 成就缓存，解锁 `WinCondition` 成就（或本体主线 `Progression` 全解锁兜底）时自动标记为「已通关」（永不降级 `Completed`），支持跨平台合并组同步与详情页翡翠绿通关徽章。 |
| **5. 完成状态分组自定义排序** | 在不修改状态名称的前提下自由调整「按完成状态分组」顺序，完全兼容第三方成就插件，保存后主视图实时重排。 |
| **6. TrueGaming 请求限流与范围优化** | 对 TrueTrophies / TrueSteamAchievements 请求进行单站串行节流、429 指数退避重试与冷却控制，支持跳过 0 解锁或已 100% 游戏、跳过 TrueAchievements 及优先 TrueTrophies 主栈（不干预 Cloudflare 验证）。 |
| **7. 库清理与平台图标增强** | 自动识别并清理 Demo / 试玩版 / 数字画集等附赠 App 并写入 Playnite 排除列表；同平台多版本副本在详情页展示 SKU / 区域 / 系统差异胶囊；合并组共享金色 PS+ 徽标；同生态平台图标相邻分组；支持禁用双击平台图标误触启动游戏。 |
| **8. PS5 远程控制与存储管理** | 零重复登录复用官方 PlayStation 扩展登录态，接管 Playnite 原生「安装 / 卸载 / 游玩」按钮：支持远程推送下载、机身 + M.2 SSD 剩余空间与已安装游戏同步、云端远程卸载、云端「在主机上游玩」、云端开机/待机休眠、局域网 UDP 9302 唤醒与 Chiaki-ng / PS Remote Play 串流时长记录。 |

### 二、Harmony Enhanced 桌面主题

详见 [CUSTOM_CHANGELOG.zh-CN.md](themes/Harmony_Custom_a8c4e219-7b3d-4f6a-9c12-6e5f8a2d4b01/CUSTOM_CHANGELOG.zh-CN.md)：

- **PlayStation & Xbox 商店角标**：PS5 `5` / PS4 `4` / PS `PC`；Xbox `XPA` / `X|S` / `One` / `360` / `PC`。
- **索尼官方 PlayStation Plus 矢量徽标**：覆盖列表、网格封面与详情标题栏，支持合并组共享显示。
- **详情页成就信息栏增强**：通用完成度百分比、PSN 白金/金/银/铜杯、Steam 100% 蓝丝带「完美游戏」与 4 档稀有度统计、Xbox Gamerscore & 神话成就（Mythic）、WinCondition 通关旗帜徽章，全部支持多语言本地化。
- **双语标题集成与回退**与 **4K WPF 渲染性能优化**。

---

## 安装方式

### 普通用户（推荐）

从 [Releases](../../releases) 下载或本地运行 `dotnet build -c Release -p:PackAddons=true` 生成：
- `PlayniteToolkit_v<version>.pext`
- `Harmony_Enhanced_v<version>.pthm`（可选）

双击或拖入 Playnite 窗口确认安装并重启即可。

### 开发者构建、测试、打包与部署

**环境要求**：[.NET 8.0+ SDK](https://dotnet.microsoft.com/download)（可通过 `winget install -e --id Microsoft.DotNet.SDK.8` 安装；无需安装 Visual Studio，也无需本机安装 Playnite 即可完成编译、单测与打包）。

```powershell
# 1. NuGet 还原并编译（自动从 NuGet 拉取 PlayniteSDK 6.20.0、Lib.Harmony 2.2.2 与 net462 参考程序集）
dotnet build -c Release

# 2. 运行 xUnit + WPF STA 自动化测试（x86 net462）
dotnet test -c Release
# 仅跑离线单元测试（CI 模式，不访问本机 Playnite 插件/会话）
dotnet test -c Release --filter "Category!=Live"

# 3. 打包官方 .pext 插件包与 .pthm 主题包 + SHA256SUMS.txt（输出至 dist/）
#    本机检测到 Playnite Toolbox.exe 时自动调用官方 Toolbox.exe pack，CI 环境自动回退 MSBuild ZipDirectory
dotnet build -c Release -p:PackAddons=true

# 4. 本地开发一键部署到 Playnite（部署插件前请先退出 Playnite）
dotnet build -c Release -p:DeployToPlaynite=true
# 仅部署主题（Playnite 运行时也可执行）
dotnet build -c Release -p:DeployToPlaynite=true -p:DeployPlugin=false
# 仅部署插件
dotnet build -c Release -p:DeployToPlaynite=true -p:DeployTheme=false
```

> 便携版 Playnite 可附加 `-p:PlayniteDataDir=<数据目录>` 与 `-p:PlayniteInstallDir=<安装目录>`。

---

## 目录结构

```text
.
├── PlayniteToolkit.sln               # 标准 .NET 解决方案
├── Directory.Build.props             # 全局版本号、确定性构建与 /warnaserror 配置
├── Directory.Build.targets           # 挂载 Playnite 打包与部署 MSBuild 目标
├── Directory.Packages.props          # NuGet Central Package Management (CPM)
├── global.json                       # .NET SDK 版本策略 (8.0+)
├── build/
│   └── PlayniteAddons.targets        # MSBuild Pack (.pext/.pthm + Toolbox.exe) 与 DeployLocal 目标
├── .github/workflows/
│   ├── ci.yml                        # GitHub Actions CI（编译 + xUnit STA 测试 + 打包产物）
│   └── release.yml                   # GitHub Actions CD（v* Tag 自动发布 Release）
├── plugins/
│   └── PlayniteToolkit/
│       ├── PlayniteToolkit.csproj    # SDK-style net462 WPF 项目
│       ├── extension.yaml            # Playnite 扩展清单
│       ├── Localization/             # 全部 38 种 Playnite 官方语言字典 (*.xaml)
│       ├── Ui/                       # Playnite 原生主题缓存与虚拟化控件 (ToolkitUi)
│       ├── Modules/                  # 8 个解耦功能模块源码
│       └── PlayniteToolkitPlugin.cs  # 插件主入口
├── tests/
│   └── PlayniteToolkit.Tests/        # xUnit + Xunit.StaFact (x86 net462) 自动化测试工程
└── themes/
    └── Harmony_Custom_a8c4e219-7b3d-4f6a-9c12-6e5f8a2d4b01/
        ├── theme.yaml
        ├── CUSTOM_CHANGELOG.md
        └── Constants.xaml, DerivedStyles/, Views/, ...
```

---

## 隐私与安全说明

- **零明文凭证存储**：可选的手动 NPSSO 与局域网唤醒凭证仅使用 Windows **DPAPI (`DataProtectionScope.CurrentUser`)** 加密后保存在本机扩展数据目录的 `ps5_secrets.dat`，绝不写入明文 `config.json` 或日志。
- **复用官方登录态**：PS5 控制模块默认只读复用 Playnite 官方 `PlayStationLibrary` 扩展已加密保存的本地会话，无任何第三方中转服务器，所有 PSN 请求直连索尼官方端点。
- **零外部文件修改**：对 DuplicateHider、PlayniteAchievements、PSNLibrary 的增强全部通过运行时内存拦截实现，关闭对应开关或卸载插件即完整还原。

## 可选联动插件

- [DuplicateHider](https://github.com/felixkmh/DuplicateHider)
- [PlayniteAchievements](https://github.com/eFMann/playnite-achievements)
- [Playnite PlayStation Library](https://github.com/JosefNemec/PlayniteExtensions)

## 参与贡献与开源协议

- 贡献规范见 [CONTRIBUTING.zh-CN.md](CONTRIBUTING.zh-CN.md)，更新日志见 [CHANGELOG.zh-CN.md](CHANGELOG.zh-CN.md)。
- 采用 [MIT License](LICENSE) 开源；桌面主题衍生自 [darklinkpower/Harmony](https://github.com/darklinkpower/Harmony)（MIT）。
