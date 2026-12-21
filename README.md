# UEAndroidSDKMannager

在 Windows x64 上为不同版本的 Unreal Engine 配置 Android SDK、NDK、JDK 和 CMake。可按引擎选择版本，共享已下载的组件，预览配置差异并恢复备份。首次安装工具链需要网络和足够的解压空间。

## 下载

| 发行文件 | 使用方式 |
| --- | --- |
| [中文安装包 MSI](https://github.com/HowardXue7790/UEAndroidSDKMannager/releases/latest/download/UEAndroidSDKMannager-Setup-x64.msi) | 按向导安装，在开始菜单启动 |
| [单文件便携版 EXE](https://github.com/HowardXue7790/UEAndroidSDKMannager/releases/latest/download/UEAndroidSDKMannager.exe) | 放到可写目录后双击运行，无需另装 .NET |

[发行说明与历史版本](https://github.com/HowardXue7790/UEAndroidSDKMannager/releases) · [SHA-256 校验值](https://github.com/HowardXue7790/UEAndroidSDKMannager/releases/latest/download/SHA256SUMS.txt)

## 应用更新

从 v1.1.0 开始，启动时在后台检查一次 GitHub 正式版。发现新版后右上角显示目标版本，也可点击「检查更新」。网络失败会记入运行日志，不影响本地配置。旧版用户请先手动下载一次对应的发行文件。

1. 确认版本和包大小，点击「下载更新」。从 v1.1.3 起，窗口会列出本次更新内容。已是最新正式版时，点击「检查更新」也能回看本版说明。下载期间可取消，组件安装和程序更新不能同时进行。严格保护开启时，请先在「管理保护」中切换到「二级 · 持久保护」，更新期间仍可保留文件拒写权限。
2. 文件大小和 SHA-256 校验通过后，再次确认退出。请先处理未应用的草稿。MSI 用户按安装向导完成升级，便携版会在原路径替换 EXE 并重启，启动进程失败时还原原文件。
3. 组件库、配置与备份保留。之前使用严格保护的用户可在更新后重新启用。下载文件暂存于 `%LOCALAPPDATA%\UEAndroidSDKMannager\Updates`，启动时清理超过一天的旧包。

应用从本仓库最新 Release 的 `update.json` 读取版本、更新说明、大小与 SHA-256，随后按固定的版本标签和文件名下载。校验值和安装包来自同一发布渠道，文件暂未进行代码签名。

## 问题反馈与建议

本项目由 AI Agent 维护。每天早上，Agent 会进行一轮问题修复和代码审查。

点击「检查更新」旁的「反馈」，在弹窗中选择「前往 GitHub 选择表单」，即可[选择合适的表单并提交 Issue](https://github.com/HowardXue7790/UEAndroidSDKMannager/issues/new/choose)。取消或关闭弹窗不会打开浏览器。报告异常时请提供管理器版本、UE 版本和复现步骤。可按 Ctrl+L 查看日志，公开提交前请隐去个人信息、密钥和项目机密。

| 提交内容 | 自动标签 |
|---|---|
| 缺陷报告 | `bug` |
| 新功能建议 | `feat` |
| 现有功能改进 | `enhancement` |
| 使用咨询 | `question` |

新建、编辑或重新打开 Issue 时，[分类规则](.github/scripts/issue-labels.mjs)会根据标题和正文追加相关模块标签。没有类型标签时也会尝试识别类型。规则只追加标签，分类有误时可由维护者手动调整。

## 中文安装包

双击 `UEAndroidSDKMannager-Setup-x64.msi`。在「目标文件夹」页面点击「更改」即可选择任意当前用户可写的本地目录，支持中文和空格。默认安装到当前用户的 `%LOCALAPPDATA%\Programs\UEAndroidSDKMannager`。安装后通过开始菜单启动，SDK 默认跟随程序目录，也能在应用中单独更改。

从 Windows「设置 → 应用 → 已安装的应用」卸载。卸载只移除受管程序、安装记录和快捷方式，保留组件库、用户配置与备份。若启用了 UserEngine.ini 写保护且希望恢复，请先在程序中解除保护再卸载。

## 第一次使用

1. 将 EXE 放到可写目录，或点击「更改」选择存放根目录。默认跟随 EXE，在根目录下的 `Toolchains` 建立独立组件库。选择根目录时无需额外拼接 Toolchains。不会自动导入历史安装脚本、下载记录、外部 SDK 或全局 Java。
2. 左侧列出用户和计算机注册表、Epic Launcher 记录的引擎。支持搜索、手动添加根目录或 Engine 子目录。按 Ctrl 或 Shift 多选，按各引擎自己的方案合并安装。真实版本来自 Build.version。
3. 「官方推荐」展示建议组合和版本依据。切换到「自定义」可手输或选择版本，可单独浏览外部 SDK、NDK、JDK。输入后点「更新预览」。外部目录只验证，不写入、不导入。外部 SDK 缺少非必需 CMake 时可清空 CMake。NDK API 留空保留引擎原值。
4. 关闭目标引擎编辑器。核对差异、包清单和许可，点击「安装并应用」。安装中断可重试，已经校验并登记的版本会跳过。安装前请预留磁盘空间，尤其是 NDK 解压和缓存。首次使用不需要 Android Studio 或预装 Java。
5. 点击「验证环境」核对关键文件及 INI，再从引擎实际构建一次 Android 项目，检查 UBT / UAT 日志。项目配置、AutoSDK、Gradle 和插件仍可能影响最终结果。不会修改项目的 Min SDK、Target SDK 或系统环境变量。
6. 「组件库」按 SDK 平台、Build Tools、NDK、JDK、CMake、Platform Tools、命令行工具分组，组内按版本号降序排列。点击组名可折叠，顶部支持全部展开或折叠。各组显示已安装的版本数量和待修复项。仅允许卸载当前库无管理器引用的包。外部项目直接使用库内文件的情况无法自动识别。缓存可单独清理。

## JDK 下载与续传

从 v1.1.2 起，管理器仍向 Adoptium 查询 Windows x64 Temurin 的构建版本、文件大小和 SHA-256。需要下载 ZIP 时，依次尝试[南京大学镜像](https://mirrors.nju.edu.cn/adoptium/)、[清华大学镜像](https://mirrors.tuna.tsinghua.edu.cn/Adoptium/)和 Adoptium 在 GitHub 上发布的原包。镜像尚未同步、连接失败、传输停滞或校验失败时会自动重试或切换来源。按 Ctrl+L 查看本次使用的站点和切换原因。

支持分段的站点最多使用 4 个并发连接。取消或中断后，再次安装同一构建会复用已下载的分段。站点只返回完整文件时会改用单连接从头下载。合并后按官方大小和 SHA-256 校验，通过后才解压。「组件库 → 清理缓存」也会清除未完成的 JDK 分段。已安装的 JDK 可继续使用，Android SDK、NDK 和程序更新沿用原下载源。

## 1.0.2 弹窗与运行日志

点击底部「运行日志」或按 Ctrl+L 展开和收起日志抽屉。折叠时保留单行状态和任务按钮。切换引擎、组件库或操作记录不会关闭已展开的抽屉。

抽屉显示本次运行的最近 500 条记录，下载百分比按时间抽样。可暂停「跟随最新」阅读旧消息，点击「复制日志」复制全部可见记录，或选中文本按 Ctrl+C。清空仅影响本次窗口，不删除磁盘上的历史记录。查看日志时可以继续操作主界面。

应用内对话框与主界面共享深色主题，支持拖动标题区、调整大小和按 Esc 取消。Windows 文件夹选择器仍使用系统界面。

## 1.0.1 安装期间的操作

安装时可继续搜索和切换引擎、查看组件库和操作记录、编辑配置草稿。任务始终使用启动时的目标和方案。底部状态栏显示任务进度，可在任意页面取消。任务完成、失败或取消后点击「查看结果」了解详情。许可证和配置变更仍需确认。

同一时间只运行一个安装任务。任务期间暂停切换存放目录、更改全局保护、卸载组件、清理缓存和还原备份，以避免同时改动同一文件。

## 全局保护和恢复

「管理保护」作用于当前用户的 `%LOCALAPPDATA%\Unreal Engine\Engine\Config\UserEngine.ini`。首次启动不改文件。每个选项均需单独确认，取消后保留原状态。确认启用前会预览需要清理的全局 Android SDK 覆盖项。保护影响整个文件，其他全局设置也可能无法保存。

| 操作 | 效果 |
|---|---|
| 一级 · 只读保护 | 仅设置文件只读属性。程序可清除此属性。 |
| 二级 · 持久保护 | 只读并对当前用户设置文件拒写权限，退出后仍生效。 |
| 三级 · 严格保护 | 在持久保护上持有只读共享句柄，防止文件被替换。关闭窗口后驻留托盘。退出程序后保留二级保护。 |
| 解除保护 | 释放严格锁并恢复最初权限和属性，保留当前内容。 |
| 解除并还原内容 | 同时恢复首次备份的文件内容，可能重新引入全局 SDK 覆盖项。 |

可直接选择新等级。等级切换保留首次备份。遇到权限冲突时先核对文件。启用前已经只读的文件在解除后仍为只读。

用户设置、手动添加的引擎、绑定关系和备份存放在 `%LOCALAPPDATA%\UEAndroidSDKMannager`。启用保护时请保留该目录。操作记录提供当前 INI 摘要匹配的备份，外部修改后的文件不会被直接覆盖。未绑定表示管理器没有保存过这套引擎的绑定，并不表示 INI 为空。

## 实现与构建

- [Engines.cs](Engines.cs) 负责发现与版本规则。规则依据和历史版本差异见 [设计文档](docs/UEAndroidSDKMannager-设计方案.md)。无法识别的引擎版本需要自定义。
- [Library.cs](Library.cs) 和 [Downloads.cs](Downloads.cs) 管理版本与缓存。通过 Google Android 仓库 XML 取得稳定通道包、大小、发布方摘要和许可，直接校验解压并生成 SDK 元数据。通过 Adoptium 获取所选主版本的 Windows x64 Temurin JDK，用 SHA-256 校验。无需调用旧批处理。JDK 按主版本存放，安装后固定该构建，不自动升级。如需另一精确补丁可指定外部 JDK。
- [Configuration.cs](Configuration.cs) 管理 INI 修改、备份、并发变化检测和全局保护。若引擎无法固定 Build Tools，使用库内文件复制出隔离 SDK，额外占用磁盘。
- [MainWindow.xaml](MainWindow.xaml) 和 [MainWindow.xaml.cs](MainWindow.xaml.cs) 为 WPF 界面。docs 下的图是设计稿，实际以发布程序为准。
- [AppUpdates.cs](AppUpdates.cs) 处理版本、下载校验和便携版替换，[UpdateWindow.cs](UpdateWindow.cs) 负责更新提示和任务互斥。

使用 Windows 和支持 .NET 8 目标框架的 .NET SDK。在项目目录执行以下命令，脚本会生成自包含 EXE、运行自测、构建 WiX 安装包并生成更新清单及校验值。

```powershell
.\scripts\Build-Release.ps1
Get-Content .\test-result.txt
```

自测在临时目录模拟安装、配置变更、回滚、保护与更新，并只读扫描真实引擎。单独运行 EXE 的 `--self-test --catalog` 会联网检查所需包的可用性，不接受许可也不安装真实工具链。自测不覆盖 UE 项目打包。

### 发布新正式版

递增项目文件的三段式 `Version`，保持 MSI 的 `UpgradeCode` 不变。构建前在 `docs/releases/<版本号>.md` 写入 UTF-8 更新说明，使用纯文本或简短列表。构建脚本会将说明写入更新清单的 `notes` 字段。提交到 `main`，构建完成后用 GitHub CLI 发布。先在草稿中上传全部四个附件，再将该版本设为 Latest。更新清单必须和包来自同一次构建。

```powershell
$version = (Get-Content -Raw -Encoding UTF8 .\dist\update.json | ConvertFrom-Json).version
$tag = "v$version"
git tag $tag
git push origin $tag
gh release create $tag --draft --verify-tag --title $tag --notes-file ".\docs\releases\$version.md" `
  .\dist\UEAndroidSDKMannager.exe .\dist\UEAndroidSDKMannager-Setup-x64.msi `
  .\dist\update.json .\dist\SHA256SUMS.txt
gh release edit $tag --draft=false --latest
Start-Process .\dist\UEAndroidSDKMannager.exe -ArgumentList '--self-test','--release' -Wait -WindowStyle Hidden
Get-Content .\test-result.txt
```

发布后自测会读取线上最新清单，核对版本及本地两种发行文件的大小与摘要。
