# UEAndroidSDKMannager · 全新安装设计

**Windows 单文件 EXE ｜ 评审稿 02 ｜ 尚未实施**

由用户选择组件存放根目录，默认使用 EXE 所在目录。管理器从空库开始，**按组件版本安装一次，按引擎安装目录分别配置**。UE 官方版、源码版和 PICO 版可共用工具，也可各自指定版本。

**范围。** 首次使用不读取或迁移历史下载记录，不搜索电脑上已有的 Android 工具链，不依赖原安装脚本或目录结构。旧文件原样保留。引擎发现、配置差异预览和备份仍会读取选中引擎的配置，但不会据此导入软件包。

## 1　从零开始配置三套引擎

下图采用本机引擎名称和示例存放目录 `D:\UEAndroid`，展示连续三次操作。图中的安装、验证和应用状态是设计示例。

### 第一次 · 为 UE 5.6 准备环境

![首次安装](UEAndroidSDKMannager-界面设计.png)

1. 双击 EXE。顶部可更改存放目录，右上角独立管理全局 UserEngine.ini 保护。左侧自动列出引擎，可手动添加。**未绑定**表示当前引擎尚未由本管理器应用配置。
2. 选择 `UE_5.6`，默认显示官方推荐。查看安装计划、所需磁盘空间、许可和 INI 差异。新库中每个必需组件都标记为待下载，完整计划包括基础工具。
3. 点击「安装并应用」。管理器准备并校验组件，备份并写入该引擎的 `BaseEngine.ini`。若文件已有设置，先展示待替换值。扫描、切换引擎和编辑草稿都不触发安装或写入。

### 第二次 · 为 UE 5.7 补一个平台

![UE 5.6 和 UE 5.7 共用组件](UEAndroidSDKMannager-组件库设计.png)

假设基础工具和其余组件要求相同，UE 5.6 已安装 API 34，UE 5.7 只需要补装 API 35。打开「组件库」可按版本检查安装位置、校验状态与引用引擎。选择 NDK r27c 会看到两套引擎都引用同一目录。

### 第三次 · 为 PICO 5.6 自定义编译 API

![PICO 5.6 独立选择 API 35](UEAndroidSDKMannager-自定义设计.png)

选择 `UnrealEngine-PICO-5.6`，在「自定义」中把编译 API 从 34 调到 35。两次安装已备齐示例所需组件，此时只需预览差异并应用。官方版 `UE_5.6` 仍使用 34。可复制一套管理器内的引擎方案作为独立草稿，或恢复官方推荐。

| 引擎 | 编译 API | Build Tools | NDK | JDK | 本次新增下载 |
|---|---|---|---|---|---|
| UE_5.6 | 34 | 35.0.1 | r27c | 21.0.3 | 首套组件和基础工具 |
| UE_5.7 | 35 | 35.0.1 | r27c | 21.0.3 | 仅 android-35 |
| UnrealEngine-PICO-5.6 | 35，自定义 | 35.0.1 | r27c | 21.0.3 | 无 |

## 2　单文件发布与目录布局

建议使用 C# / WPF 自包含发布 Windows x64 单文件 EXE，内置运行时和版本规则。新电脑无需预装 Java、Android Studio 或命令行工具。首次安装需要联网。更新 EXE 时保留组件库。

存放根目录默认按 EXE 的实际位置解析，快捷方式的工作目录不影响结果。也可以选择固定目录，例如 `E:\DevTools`。管理器统一使用根目录下的 `Toolchains` 子目录，避免与 EXE 旁边的其他文件混在一起。

```text
D:\UEAndroid\
├── UEAndroidSDKMannager.exe
└── Toolchains\
    ├── library.json                  组件库标识、格式版本和已验证的包清单
    ├── sdk\                          标准 Android SDK 根目录
    │   ├── cmdline-tools\
    │   ├── platform-tools\
    │   ├── platforms\
    │   │   ├── android-34\
    │   │   └── android-35\
    │   ├── build-tools\35.0.1\
    │   ├── ndk\27.2.12479018\
    │   ├── cmake\3.22.1\
    │   └── licenses\
    ├── jdk\21.0.3\                   每个完整版本独立存放
    ├── cache\                        管理器下载并校验过的归档
    └── staging\                      未完成的下载与安装任务
```

| 选择场景 | 处理方式 |
|---|---|
| 新目录 | 应用前检查可写性和剩余空间。首次安装时创建组件库，单纯浏览不会创建。 |
| EXE 旁边有其他文件 | 只访问约定的组件库入口。若 `Toolchains` 非空且没有有效库标识，提示选择其他目录，不接管、不覆盖。 |
| 选择管理器创建的组件库 | 按标识打开，核对清单与实际文件。清单损坏时提示修复，禁止当作空库覆盖。 |
| 更换存放根目录或移动 EXE | 显示将使用的新库和受影响的引擎。原有绑定保持不变，用户可预览后批量重新绑定。不同库之间不自动复制组件。 |
| 自定义外部路径 | 可对单套引擎明确指定标准 SDK、NDK 或 JDK 目录。只验证并引用所选路径，不自动查找、复制、更新或卸载其中的文件。 |

在 `%LOCALAPPDATA%\UEAndroidSDKMannager\` 保存目录偏好、手动引擎、每套引擎的版本选择和库标识、备份与保护状态。基本功能无需注册系统服务，不改全局 `ANDROID_HOME`、`NDKROOT`、`JAVA_HOME` 或 `PATH`。

## 3　发现引擎

本机只读核对发现 **14 套有效引擎，另有 1 条失效记录**。引擎列表来自本机注册与手动记录，与组件库是否为空无关。

| 来源 | 读取和处理 |
|---|---|
| 当前用户注册表 | `HKCU\SOFTWARE\Epic Games\Unreal Engine\Builds` 下的所有路径值，包括 GUID 和版本号命名的项 |
| 计算机注册表 | `HKLM\SOFTWARE\EpicGames\Unreal Engine\<版本>\InstalledDirectory`，检查 32 位和 64 位视图 |
| 启动器与手动补充 | 可读取 Epic 启动器安装清单。可选择引擎根目录或其 Engine 子目录，手动项下次启动仍保留 |

由 `Engine/Build/Build.version` 取得真实主、次、补丁版本，检查 `Engine/Config/BaseEngine.ini`。解析路径别名，按实际安装根目录去重，保留所有来源。若多个目录最终指向同一份配置文件，标明共享风险，禁止把不同配置写进同一文件。版本不明时允许手动确认，禁止按相近版本静默套用。

本机 `UE_5.8` 与 `UE_5.8.4_Downgrader` 都是 5.8.4，应分别列出。不存在的 `D:\Epic Games\UE_5.2` 不参与应用，也不修改注册表。移除手动记录只影响管理器列表。

## 4　官方规则和本机差异

版本库随 EXE 离线提供，记录适用的 UE 补丁范围、推荐值、最低要求、来源链接和核对日期。规则更新先显示差异，不改已应用的配置。以下为初始设计基线，编译 API、项目 Target SDK 和设备最低 API 分开处理。

| UE | 编译 SDK 建议 | Build Tools | NDK | Java 主版本 | 选择依据 |
|---|---|---|---|---|---|
| 4.27.2 | 28 | 28.0.3 | r21e | 8 | [4.27 发布说明](https://dev.epicgames.com/documentation/zh-cn/unreal-engine/unreal-engine-4.27-release-notes?application_version=4.27) 与本机 SetupAndroid.bat |
| 5.0 | 读取引擎 | 读取引擎 | r21e | 8 | [5.0 手册](https://dev.epicgames.com/documentation/en-us/unreal-engine/android-development-requirements-for-unreal-engine?application_version=5.0) 只给出最低 SDK 23，不据此安装编译平台 |
| 5.1 / 5.2 | 32 | 读取引擎 | r25b | 8 | [5.1 手册](https://dev.epicgames.com/documentation/en-us/unreal-engine/android-development-requirements-for-unreal-engine?application_version=5.1)、[5.2 手册](https://dev.epicgames.com/documentation/en-us/unreal-engine/android-development-requirements-for-unreal-engine?application_version=5.2) 及 [Java 版本迁移说明](https://dev.epicgames.com/documentation/en-us/unreal-engine/how-to-set-up-android-sdk-and-ndk-for-your-unreal-engine-development-environment?application_version=5.3) |
| 5.3 | 33 | 33.0.1 | r25b | 17 | [5.3 手册](https://dev.epicgames.com/documentation/en-us/unreal-engine/android-development-requirements-for-unreal-engine?application_version=5.3) |
| 5.4.0–5.4.3 | 33 | 读取引擎 | r25b | 17 | [历史版本表](https://dev.epicgames.com/documentation/en-us/unreal-engine/android-development-requirements-for-unreal-engine)，与 5.4.4 分开处理 |
| 5.4.4 | 34 | 34.0.0 | r25b | 17 | [5.4.4 手册](https://dev.epicgames.com/documentation/en-us/unreal-engine/android-development-requirements-for-unreal-engine?application_version=5.4)，提示本机安装脚本仍给出 33 |
| 5.5 | 34 | 34.0.0 | r25b | 21 | [5.5 发布说明](https://dev.epicgames.com/documentation/en-us/unreal-engine/unreal-engine-5-5-release-notes) |
| 5.6 | 34 | 35.0.1 | r27c | 21 | [版本历史](https://dev.epicgames.com/documentation/en-us/unreal-engine/android-development-requirements-for-unreal-engine) 与本机 Android_SDK.json，Java 沿用 21 系列 |
| 5.7 | 35 | 35.0.1 | r27c | 21 | [5.7 手册](https://dev.epicgames.com/documentation/en-us/unreal-engine/android-development-requirements-for-unreal-engine?application_version=5.7) |
| 本机 5.8.4 | 36 | 36.0.0 | r27c | 21 | [汇总手册](https://dev.epicgames.com/documentation/en-us/unreal-engine/android-development-requirements-for-unreal-engine) 与本机编译要求存在差异，见下文 |
| 5.9 | 36 | 36.0.0 | r27c | 21 | [5.9 发布说明](https://dev.epicgames.com/documentation/unreal-engine/unreal-engine-5-9-release-notes) 与本机 Android_SDK.json |

**选择顺序。** 先匹配 Epic 同版本手册和发布说明，再用该安装目录中的 `Engine/Config/Android/Android_SDK.json`、`Engine/Extras/Android/SetupAndroid.bat` 和可识别的 UBT 构建约束做校验。只解析数据，不执行引擎脚本。缺少可信版本时显示“待确认”，可手动指定。手册与明确的构建下限冲突时，说明原因、展示可满足约束的方案，未经预览不自动应用。

**本机 5.8.4 的例子。** 汇总手册给出推荐目标 SDK 35。该引擎 `Engine/Source/Programs/UnrealBuildTool/Platform/Android/UEDeployAndroid.cs` 中的 `MinimumSDKLevel` 为 36。`Android_SDK.json` 指定编译平台 36 和 Build Tools 36.0.0，随附脚本则写了 36.1.0。优先预览 JSON 的组合，标出所有差异。这个判断只用于对应安装实例。

NDK 按完整包号匹配，例如 r21e 对应 `21.4.7075529`、r25b 对应 `25.1.8937393`、r26c 对应 `26.2.11394342`、r27c 对应 `27.2.12479018`。Java 默认允许同主版本、满足最低要求的库内补丁，显示实际版本，支持固定精确版本。

## 5　下载、共享与版本隔离

1. **计算需求。** 从选中引擎的推荐或自定义方案列出编译平台、Build Tools、NDK、JDK、基础工具和必要的 CMake。按包类型、精确版本、供应商、系统和架构合并任务，批量配置时先求并集。计划中分别列出需下载、库内复用、外部指定和受阻项。
2. **空库启动。** 使用 EXE 自带的下载能力先获取运行安装工具所需的 Java 与 Android 命令行工具，校验来源与摘要。若安装工具和 UE 构建可用同一 JDK，则共用一份。配置老引擎时允许安装工具使用更高版本 Java，只在子进程内设置环境。
3. **按缺项安装。** 展示待接受的许可证。通过 [Android sdkmanager](https://developer.android.com/tools/sdkmanager) 指定当前库的 SDK 根目录，按精确包名安装缺项。JDK 按发行版和具体构建校验，示例按版本展示目录，同版本不同构建用供应商和构建号区分。库内安装串行执行，相同包请求共用一次任务。
4. **校验再登记。** 清单与包元数据、关键文件都符合时才标记已安装。检查 android.jar、adb、aapt、zipalign、apksigner、NDK 编译器、java 与 javac。损坏时先用可用缓存修复，否则只重下损坏的包。中断保留已验证的组件，重试时重新求差集。安装未完成前不改引擎配置。
5. **保持版本独立。** 共享 SDK 中允许多个 platform、Build Tools 和 NDK 并存。每套引擎固定编译 API、NDK 和 JDK 路径，支持时固定 Build Tools。不能固定 Build Tools 且会自动选到错误版本的引擎，按所需工具组合建立隔离的 SDK 目录，从库内已校验文件生成，预览额外磁盘占用，无需再次下载。
6. **卸载保护。** 卸载仅针对本库管理的组件，先复核所有已绑定引擎的引用关系。有引用或无法确认时列出相关引擎并阻止卸载。切换引擎配置不会自动删除组件。清理下载缓存与卸载已安装版本分开操作。

同一组件库内，完整且已通过校验的相同版本只下载一次。多个库彼此独立。项目自身的 Gradle 或插件下载不属于管理器的去重范围。

## 6　写入和回滚

只写选定引擎的 `Engine/Config/BaseEngine.ini`。下面是首次安装界面 的预览示例，尚未写入。各字段归属以本机引擎源码为准。

```ini
[/Script/AndroidPlatformEditor.AndroidSDKSettings]
SDKPath=(Path="D:/UEAndroid/Toolchains/sdk")
NDKPath=(Path="D:/UEAndroid/Toolchains/sdk/ndk/27.2.12479018")
JavaPath=(Path="D:/UEAndroid/Toolchains/jdk/21.0.3")
SDKAPILevel=android-34

[/Script/AndroidRuntimeSettings.AndroidRuntimeSettings]
BuildToolsOverride=35.0.1
```

- 本机引擎读取 `JavaPath`。显式设置 `SDKAPILevel`，避免共享 SDK 新增平台后 `latest` 跟着变化。仅在该分支支持时写 `BuildToolsOverride`。`NDKAPILevel` 与 NDK 包版本不同，默认保留原值，例如本机 5.6 的 `android-27`。
- 写入前再次核对引擎路径、编辑器运行状态、文件权限和预览时的文件摘要。运行中的引擎优先提示关闭后应用，不自动结束进程。文件已改变则重新生成差异。目标不可写时不修改权限。
- 按节更新受管键，保留编码、换行、注释和其他配置。备份原文件后使用同目录临时文件原子替换，再读回核对，失败回滚。内容一致时不写入，也不重复备份。
- 升级、源码切换或启动器修复后，重新扫描并提示配置漂移。回滚前检查后续更改，优先只还原管理器改过的键。可选指定项目，检查更高优先级的配置覆盖。区分“已写入”“组件验证通过”“UE 构建验证通过”。

## 7　UserEngine.ini 全局写入保护

保护目标为 `%LOCALAPPDATA%\Unreal Engine\Engine\Config\UserEngine.ini`。示例文件为 **0 字节、已有只读属性**，没有管理器设置的拒写规则。

根据 [Epic 配置层级](https://dev.epicgames.com/documentation/en-us/unreal-engine/configuration-files-in-unreal-engine)，用户配置可以覆盖 BaseEngine.ini。本机引擎的 `AndroidSDKSettings.h` 也声明了 `globaluserconfig`。因此保护入口适用于所有引擎，单独显示在窗口顶部。

| 操作 | 行为 |
|---|---|
| 检查 | 分别显示文件属性、实际写权限、是否存在覆盖项和保护状态。已有只读属性时显示“只读”，不宣称完成强保护。 |
| 首次启用 | 提示锁定会影响该文件内所有设置。备份内容、属性和原始访问控制信息。若已有 Android SDK 覆盖项，先展示差异，经确认只移除这些键。其他配置保留。 |
| 持久保护 | 对此文件保留读取，设置只读属性并为当前用户增加最小必要的拒写权限。不锁父目录，不影响其他 INI。用不截断文件的方式验证写入权限，失败时显示真实状态。 |
| 严格保护 | 可选让同一 EXE 驻留托盘，持有允许读取、禁止写入和删除共享的句柄，防止编辑器通过临时文件替换。句柄占用或退出时明确显示保护降级。 |
| 解除与恢复 | 释放句柄，仅撤销工具添加的规则，恢复此前的属性。此机原本只读，解除工具保护后仍为只读。恢复旧文件内容为独立操作，防止重新引入全局 SDK 路径。 |

文件级权限有边界。父目录的删除子项权限可能影响替换行为，详见 [Microsoft 文件访问权限](https://learn.microsoft.com/en-us/windows/win32/fileio/file-access-rights-constants)。持久保护与严格保护需分别验证直接写入和临时文件替换。保护生效后，编辑器可能提示无法保存全局设置。若用户在已打开的编辑器内修改设置，仍可能影响该次会话，重启后再核对实际路径。

## 8　首版验收标准

| 场景 | 用户能看到的结果 |
|---|---|
| 双击 EXE，首次扫描 | 默认根目录等于 EXE 所在目录。当前机器列出 14 个安装实例和一条失效记录，不下载、不写引擎。 |
| 从零安装 | 无预装 Android SDK、JDK、命令行工具时，能完成安装和验证。EXE 旁存在其他目录时计划相同，不导入其他文件。 |
| 依次配置 5.6、5.7、PICO 5.6 | 按示例执行，第二次只补 API 35，第三次无下载。三套引擎引用同一 NDK，普通版 5.6 保持 API 34。 |
| 切换库和卸载 | 切回原库能识别已安装版本，其他目录未被改写。有引擎使用的 NDK 不可卸载。 |
| 添加未注册源码版并重启 | 手动添加项仍存在，重复选择同一目录不会产生两个条目。 |
| 选中两套 5.6，重复应用两次 | 相同的包最多下载一次。第二次没有新网络下载、INI 改写或重复备份。 |
| 只修改 PICO 5.6 | 官方 5.6 配置文件摘要不变。两套引擎重新打开后的实际 SDK、NDK、Java 与各自预览一致。 |
| 权限不足、下载中断或配置被外部修改 | 显示具体失败位置，原 INI 内容完整。修复后只重试未完成部分。 |
| 启用全局保护 | 分别在两版编辑器中尝试保存设置并重启，核对文件内容、写入权限与各自生效路径。验证解除后属性和权限可恢复。 |
| 构建验证 | 对代表性的 4.27、5.6、5.8.4 及 PICO 分支检查 UBT / UAT 日志中的实际工具路径、版本和编译 API，并完成最小 Android 项目打包。 |

以上均为后续实施时的验收目标。三张图均为静态设计，未执行下载、安装、INI 写入或权限变更。
