# 参与贡献（Playnite Toolkit & Harmony Enhanced）

[English](CONTRIBUTING.md) | **简体中文**

感谢你为本项目做出贡献！本仓库采用标准的 .NET SDK 工具链（`dotnet` CLI、MSBuild、NuGet Central Package Management 与 xUnit）。

## 环境准备

- [.NET 8.0+ SDK](https://dotnet.microsoft.com/download)（可通过 `winget install -e --id Microsoft.DotNet.SDK.8` 安装）
- Windows 10/11（WPF `net462` 编译与 STA 单元测试依赖）
- Visual Studio、Rider 或 VS Code（可选；完整流程均可直接通过命令行完成）

## 编码规范

1. **零警告（`TreatWarningsAsErrors=true`）**：所有工程在 `Directory.Build.props` 中强制启用 `/warn:4` 并将警告视为错误。
2. **Playnite 原生主题自适应与虚拟化 UI**：使用 `ToolkitUi`（`Ui/PlayniteThemeHelper.cs`）进行主题色缓存，所有动态列表/集合视图必须使用 `CreateVirtualizedList`，避免阻塞 WPF UI 线程。
3. **集中包管理（CPM）**：在 `Directory.Packages.props` 中统一管理 NuGet 依赖版本；宿主已提供的依赖（`PlayniteSDK`、`Newtonsoft.Json`）在 `PlayniteToolkit.csproj` 中必须保持 `ExcludeAssets="runtime"`。
4. **多语言字典同步**：新增或修改任何 `LOCPlayniteToolkit_*` 键时，需同步更新 `Localization/en_US.xaml` 及全部 38 份语言字典，确保 `LocalizationTests` 通过。
5. **保持扩展与主题 ID 不变**：切勿修改 `PlayniteToolkit_a1f4d82c-9e3b-4c71-8a52-6d1e9b4f3c80` 或 `Harmony_Custom_a8c4e219-7b3d-4f6a-9c12-6e5f8a2d4b01`。
6. **隐私与安全**：严禁提交个人主机名、IP、PSN 令牌、Cookie、NPSSO 或本地数据库文件；运行时敏感凭证必须使用 Windows DPAPI（`DataProtectionScope.CurrentUser`）加密存储。

## Pull Request 检查清单

```powershell
# 1. Release 零警告编译
dotnet build -c Release

# 2. 运行离线单元测试与 WPF STA 测试
dotnet test -c Release --filter "Category!=Live"

# 3. 验证官方 .pext 与 .pthm 打包
dotnet build -c Release -p:PackAddons=true
```
