# Harmony Enhanced (Playnite Toolkit)

[English](CUSTOM_CHANGELOG.md) | **简体中文**

基于原版 [Harmony](https://github.com/darklinkpower/Harmony) 2.74（已完成 Playnite Achievements 主题迁移）独立分支的开源增强桌面主题。采用独立主题 ID，避免与原版 Harmony 更新互相覆盖。

## 主要增强项

1. **PlayStation & Xbox 平台角标（`DerivedStyles/DetailsViewItemTemplate.xaml`）**
   - `DuplicateHider_SourceSelector` 常驻显示，悬停保留简洁高亮，移除展开文字动画。
   - 在每个商店图标右下角叠加高对比度平台角标：
     - **PlayStation**：PS5 白底黑字 `5` / PS4 蓝底白字 `4` / PlayStation PC 深灰 `PC`
     - **Xbox**：Xbox Play Anywhere（PC + 主机）青绿 `XPA` / 纯 Xbox PC 深灰 `PC` / Xbox Series（含双世代）白底深绿 `X|S` / 纯 Xbox One 绿底白字 `One` / Xbox 360 草绿 `360`
   - Steam 图标保持干净不加角标；左侧列表与详情标题栏自动同步。

2. **官方 PlayStation Plus 矢量图标（`Constants.xaml`、`DerivedStyles/*`、`Views/DetailsViewGameOverview.xaml`）**
   - 内置冻结矢量路径 `PsPlusOfficialGeometry`，覆盖左侧列表、封面左上角与详情页标题栏。
   - 配合 `PlayniteToolkit` 支持合并组共享显示（首选 Steam/Xbox 时只要组内含 PS+ 副本亦可显示）。

3. **详情页成就信息栏与通关徽章（`Constants.xaml`、`Views/DetailsViewGameOverview.xaml`）**
   - 进度条右侧直接展示通用完成百分比，100% 时高亮显示：
     - **PlayStation**：白金 / 金 / 银 / 铜杯已解锁数与总数（总数为 0 自动隐藏）。
     - **Steam**：100% 全成就显示蓝丝带「完美游戏」徽章及 4 档稀有度统计。
     - **Xbox / 其他平台**：绿圈 `G` Gamerscore 点数、100%「神话成就（Mythic）」徽章与 4 档稀有度统计。
   - 所有成就文案与提示均通过 `LOCPlayniteToolkit_Theme_*` / `LOCPlayAch_*` 支持多语言本地化。
   - 接入 `PlayniteToolkit` 的翡翠绿「已通关」旗帜徽章（`WinCondition` 或本体主线 `Progression` 全解锁点亮）与同平台副本 SKU / 区域 / 系统差异胶囊。

4. **多语言双标题集成（`Views/*`、`DerivedStyles/*`）**
   - 非英语界面下展示「英文主标题 + 当前 Playnite 语言副标题」，覆及详情页、左侧列表与网格视图（英语界面自动隐藏副标题）。
   - 未安装或禁用 `PlayniteToolkit` 插件时自动无缝回退 Playnite 原生标题。

5. **WPF 4K 渲染性能优化（`Constants.xaml`、`Views/DetailsViewGameOverview.xaml`、`Views/Library.xaml`、`Views/Sidebar.xaml`）**
   - 启用低开销模糊背景，移除离屏 `VisualBrush` 遮罩、平铺噪点图与重阴影，降低 `SourceUpdateDelay` 至 `0ms`。
   - 保留小图标与封面的 `Fant` 高质量缩放，确保高分屏下清晰锐利。
