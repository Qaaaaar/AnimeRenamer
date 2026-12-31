# 番序安装说明与许可

在 [GitHub 发布页](https://github.com/Qaaaaar/AnimeRenamer/releases/latest) 下载 **AnimeRenamer-Setup.exe**。安装包面向 64 位 Windows 10 / 11，使用管理员权限为本机所有用户安装。安装前请先完成正在进行的整理任务并退出番序。

## 安装顺序

1. 安装程序按照[微软的版本检测方法](https://learn.microsoft.com/zh-cn/dotnet/framework/install/how-to-determine-which-versions-are-installed)读取注册表中的 Release 值。达到 528040 即跳过运行环境安装，包括已安装 4.8.1 的电脑。
2. 如缺少运行环境，先运行包内的 [Microsoft .NET Framework 4.8 离线安装程序](https://dotnet.microsoft.com/zh-cn/download/dotnet-framework/net48)。若这一步失败，番序不会继续安装。请查看安装日志中的错误码，按提示处理后重试。
3. 番序安装到 `%ProgramFiles%\AnimeRenamer`，并添加开始菜单快捷方式。如系统提示需要重启，请保存工作并重启后再打开番序。

在 Windows 设置的“应用”列表中找到“番序 AnimeRenamer”即可卸载。卸载时保留系统共享的 .NET Framework 和用户配置。此前手动下载的免安装版文件也会保留。

## 软件许可

- 番序源代码和主程序采用 [MIT 许可证](../LICENSE)，安装目录附有 `LICENSE.txt`。
- Microsoft .NET Framework 4.8 由 Microsoft 提供，适用其随附的微软软件许可条款。请参阅[微软下载页](https://dotnet.microsoft.com/zh-cn/download/dotnet-framework/net48)与[开发人员部署指南](https://learn.microsoft.com/zh-cn/dotnet/framework/deployment/deployment-guide-for-developers)。
- 安装程序使用 [WiX Toolset 3.14.1](https://github.com/wixtoolset/wix3/tree/wix3141rtm) 的 Burn 引擎和标准安装界面。Copyright (c) .NET Foundation and contributors. 适用 [Microsoft Reciprocal License](https://opensource.org/license/ms-rl)，安装目录附有 `WiX-LICENSE.txt`。

## 从源码构建

在项目根目录运行 PowerShell 命令 `.\installer\Build.ps1`。首次下载的依赖缓存于 `build\setup-cache`，可用 `-Cache` 指定已有缓存目录。脚本校验下载文件的 SHA-256 及微软运行环境签名，编译主程序和 x64 MSI，再将两个安装文件嵌入独立安装包。

成品位于 `dist\`。构建过程会自动运行 `.\installer\Test.ps1`，可在构建后单独重跑。此检查只解包核对安装清单、签名、语言资源和程序文件，不会执行安装或卸载。
