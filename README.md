# Playnite Toolkit & Harmony Enhanced

[![Playnite](https://img.shields.io/badge/Playnite-10.x%20Desktop-2f6fe4)](https://playnite.link/)
[![.NET Framework](https://img.shields.io/badge/.NET%20Framework-4.6.2-512bd4)](https://dotnet.microsoft.com/)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

一套面向 **Playnite 10 Desktop** 的开源增强套件，包含：

1. **`PlayniteToolkit`**：零外部框架依赖的原生 C# 模块化通用插件（8 大模块独立可开关，Playnite 原生主题自适应 UI）；
2. **`Harmony Enhanced`**：基于 [darklinkpower/Harmony](https://github.com/darklinkpower/Harmony) 深度增强的桌面主题，集成多语言双标题、PS/Xbox 平台精细角标、PS+ 合并组徽标、成就栏统计增强与 4K WPF 渲染优化。

> 两者既可搭配使用以获得完整体验，也可完全独立安装——即使单独使用 `PlayniteToolkit` 配合 Playnite 默认主题或任意第三方主题，所有设置页与管理视图均会自动适配当前 Playnite 主题配色。

---

## 功能概览

### 一、PlayniteToolkit 插件（8 大模块，均可在扩展设置中独立开关）

| 模块 | 核心能力 |
| :--- | :--- |
| **1. 多语言名称与双语搜索** | 英文主标题 + 中文副标题展示；入库自动从 Steam / Wikidata 补全双语名；可选自动规范化中文主名为英文以便排序与合并；支持 `Ctrl+F` 全局搜索（`m` 前缀，支持中文、英文、拼音首字母与自定义别名）。 |
| **2. 跨平台合并管理** | 深度联动 DuplicateHider，基于词元与语义相似度智能发现跨平台副本（内置续作编号、Demo/DLC 与同平台防误合规则），提供侧边栏管理视图与手动合并、拆组、忽略恢复，实时生效无需重启。 |
| **3. PSN 奖杯严格匹配** | 禁用 PlayniteAchievements 的 PSN 名称模糊回退，强制精确 `npTitleId` 匹配，杜绝 PS4/PS5 跨世代未游玩副本误绑奖杯进度。 |
| **4. WinCondition 自动通关与徽章** | 只读监听 PlayniteAchievements 成就缓存，解锁 `WinCondition` 成就（或本体主线 `Progression` 全解锁兜底）时自动标记为「已通关」（永不降级 `Completed`），支持跨平台合并组同步与详情页翡翠绿通关徽章。 |
| **5. 完成状态分组自定义排序** | 在不修改状态名称的前提下自由调整「按完成状态分组」顺序，完全兼容第三方成就插件，保存后主视图实时重排。 |
| **6. TrueGaming 请求限流与范围优化** | 对 TrueTrophies / TrueSteamAchievements 请求进行单站串行节流、429 指数退避重试与冷却控制，支持跳过 0 解锁或已 100% 游戏、跳过 TrueAchievements 及优先 TrueTrophies 主栈（不干预任何 Cloudflare 人机验证）。 |
| **7. 库清理与平台图标增强** | 自动识别并清理 Demo / 试玩版 / 数字画集等附赠 App 并写入 Playnite 排除列表；同平台多版本副本在详情页展示 SKU / 区域 / 系统差异胶囊；合并组共享金色 PS+ 徽标；同生态平台图标相邻分组；支持禁用双击平台图标误触启动游戏。 |
| **8. PS5 远程控制与存储管理** | 零重复登录复用官方 PlayStation 扩展登录态，接管 Playnite 原生「安装 / 卸载 / 游玩」按钮：支持远程推送下载、机身 + M.2 SSD 剩余空间与已安装游戏同步、云端远程卸载、云端「在主机上游玩」、云端开机/待机休眠、局域网 UDP 9302 唤醒与 Chiaki-ng / PS Remote Play 串流时长记录。 |

### 二、Harmony Enhanced 桌面主题

详见 [CUSTOM_CHANGELOG.md](themes/Harmony_Custom_a8c4e219-7b3d-4f6a-9c12-6e5f8a2d4b01/CUSTOM_CHANGELOG.md)：

- **PlayStation & Xbox 商店角标**：在 DuplicateHider 图标右下角直接显示清晰角标（PS5 `5` / PS4 `4` / PS `PC`；Xbox `XPA` / `X|S` / `One` / `360` / `PC`）。
- **索尼官方 PlayStation Plus 矢量徽标**：覆盖列表、网格封面与详情标题栏，并支持合并组共享显示。
- **详情页成就信息栏增强**：通用完成度百分比、PSN 白金/金/银/铜杯统计、Steam 100% 蓝丝带「完美游戏」与 4 档稀有度统计、Xbox Gamerscore 与 Mythic、WinCondition 已通关旗帜徽章。
- **双语标题集成与回退**：接入 `PlayniteToolkit` 英文主标题 + 中文副标题，未安装或禁用插件时自动无缝回退原生标题。
- **4K WPF 切换性能优化**：移除离屏 `VisualBrush` 遮罩、平铺噪点图与重阴影，保留小图标与封面高质量 `Fant` 缩放。

---

## 安装方式

### 方式 A：使用打包产物直接安装（推荐普通用户）

1. 从 Releases 下载或本地运行 `.\package.ps1` 生成：
   - `PlayniteToolkit_v<version>.pext`（插件包）
   - `Harmony_Enhanced_v<version>.pthm`（主题包，可选）
2. 双击 `.pext` 与 `.pthm` 文件（或直接拖入 Playnite 窗口），按提示确认安装并重启 Playnite。
3. 在 **Playnite → 扩展设置 → 通用 → Playnite Toolkit** 中按需启用或微调模块。

### 方式 B：从源码编译、打包与本地部署（开发者）

**环境要求**：Windows 10/11（自带 .NET Framework 4.x `csc.exe`，无需安装 Visual Studio）与已安装的 Playnite 10 Desktop。

```powershell
# 1. 仅编译插件（首次编译会自动从 NuGet 拉取并校验 Lib.Harmony 2.2.2）
.\plugins\PlayniteToolkit\build.ps1 -NoDeploy

# 2. 运行 32 位 x86 自动化校验套件（支持 -SkipLive 仅跑离线单元测试）
.\plugins\PlayniteToolkit\verify.ps1
.\plugins\PlayniteToolkit\verify.ps1 -SkipLive

# 3. 打包可分发的 .pext 与 .pthm 安装包（输出至 dist/ 及 SHA256SUMS.txt）
.\package.ps1

# 4. 本地开发一键部署（部署插件 DLL 前请先退出 Playnite）
.\deploy.ps1
.\deploy.ps1 -ThemeOnly
.\deploy.ps1 -PluginOnly
```

> 若 Playnite 安装在非默认路径或便携版目录，所有脚本均支持 `-PlayniteDir <安装目录>` 与 `-PlayniteDataDir <数据目录>`（也可通过环境变量 `PLAYNITE_DIR` 指定）。

---

## 目录结构

```text
.
├── deploy.ps1                        # 本地一键构建并部署插件/主题
├── package.ps1                       # 打包官方 .pext 插件包与 .pthm 主题包到 dist/
├── scripts/
│   └── restore-deps.ps1              # 自动拉取并校验 SHA256 的 Lib.Harmony 2.2.2 依赖
├── plugins/
│   └── PlayniteToolkit/
│       ├── extension.yaml            # Playnite 扩展清单
│       ├── build.ps1                 # 无 IDE 依赖的 csc.exe 构建脚本
│       ├── verify.ps1                # 12 组 x86 STA 自动化验证脚本
│       ├── Ui/                       # Playnite 原生主题自适应控件工具 (ToolkitUi)
│       ├── Modules/                  # 8 个解耦功能模块源码
│       └── PlayniteToolkitPlugin.cs  # 插件主入口与生命周期管理
└── themes/
    └── Harmony_Custom_a8c4e219-7b3d-4f6a-9c12-6e5f8a2d4b01/
        ├── theme.yaml                # Playnite 桌面主题清单
        ├── CUSTOM_CHANGELOG.md       # 主题增强说明
        └── Constants.xaml, DerivedStyles/, Views/, ...
```

---

## 隐私与安全说明

- **零明文凭证存储**：可选的手动 NPSSO 与局域网唤醒凭证仅使用 Windows **DPAPI (`DataProtectionScope.CurrentUser`)** 加密后保存在本机扩展数据目录的 `ps5_secrets.dat`，绝不写入明文 `config.json` 或日志。
- **复用官方登录态**：PS5 控制模块默认只读复用 Playnite 官方 `PlayStationLibrary` 扩展已加密保存的本地会话，不要求第三方服务器中转，所有 PSN 请求直连索尼官方端点。
- **不修改外部插件文件**：对 DuplicateHider、PlayniteAchievements、PSNLibrary 的增强全部通过运行时内存拦截实现，关闭对应开关或卸载插件即完整还原。

## 可选联动插件

本套件不强制依赖任何第三方插件；若安装了以下插件，相关模块会自动激活联动：

- [DuplicateHider](https://github.com/felixkmh/DuplicateHider)（跨平台合并、平台角标分组、禁用双击启动）
- [PlayniteAchievements](https://github.com/eFMann/playnite-achievements)（WinCondition 通关追踪、PSN 严格匹配、TrueGaming 限流）
- [Playnite PlayStation Library](https://github.com/JosefNemec/PlayniteExtensions)（PS5 远程控制与存储同步）

## 参与贡献与开源协议

- 欢迎提交 Issue 与 Pull Request，贡献规范见 [CONTRIBUTING.md](CONTRIBUTING.md)，更新日志见 [CHANGELOG.md](CHANGELOG.md)。
- 本项目采用 [MIT License](LICENSE) 开源；桌面主题衍生自 [darklinkpower/Harmony](https://github.com/darklinkpower/Harmony)（MIT）。
