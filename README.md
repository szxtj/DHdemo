# DH

DH 是一个基于 .NET 8 + Avalonia 的 Windows 桌面应用解决方案，核心包含：

- **DH.Client.App**：主客户端（Avalonia UI）
- **DH.AppHost**：发布/运行用的“宿主入口”（最终发布用它）
- **TDMS/USI 支持**：随应用携带 NI TDMS 原生 DLL 与 USI DataModels（目标机无需安装 NI 组件）
- **运行时 C++ 编译**：支持在最终用户机器上通过随包 MinGW-w64（或系统 MSVC）编译 C++ 生成 DLL
- **插件机制**：提供 PluginHost/Extensibility/SamplePlugin 等扩展能力（可打包为 zip）

> 目标：让最终用户在 Windows 上“安装后即可用”，不需要额外安装 .NET / Visual Studio / NI 运行库。

---

## 目录

- [快速开始（开发运行）](#quickstart)
- [解决方案结构](#structure)
- [关键入口索引](#entrypoints)
- [关键运行机制](#runtime-mechanisms)
  - [TDMS/USI（nilibddc.dll 等）](#tdms-usi)
  - [运行时 C++ 编译（MinGW/MSVC）](#cpp-compile)
  - [插件（PluginHost）](#plugins)
- [插件开发与打包](#plugin-dev)
- [DH.UI / FlowEditor（导出、运行时编译、扩展节点）](#floweditor)
  - [导出产物与函数签名（C ABI）](#floweditor-export)
  - [如何新增一个 NodeType（接力开发）](#floweditor-extend)
- [外部 DLL 算法指南（托管/非托管）](#external-algorithms)
- [GPU 加速验证速记](#gpu-notes)
- [构建与发布（Windows）](#build-release)
  - [发布到 dist/windows（免装 .NET）](#publish-windows)
  - [发布目录结构示例](#publish-layout)
  - [生成真正安装包（Inno Setup）](#installer-inno)
  - [一键打包（双击）](#oneclick)
- [调试与排障](#troubleshooting)
- [开发约定](#conventions)

---

<a id="quickstart"></a>

## 快速开始（开发运行）

### 先决条件

- Windows 10/11
- .NET SDK 8.x（开发机需要；最终用户不需要）
- （可选）Visual Studio 2022（仅当你要在开发机用 MSVC 编译 C++）

### 运行主程序

推荐启动入口：`DH.AppHost`（它会直接调用 `DH.Client.App.Program.Main`）。

#### 方式 1：使用便捷脚本（推荐）

```powershell
.\run.ps1
```

#### 方式 2：命令行直接运行

```powershell
dotnet run --project DH.AppHost
```

说明：

- Debug 下为了便于查看日志，入口程序是控制台子系统（会带终端输出）。
- Release（安装包/发布）下入口程序是 Windows GUI 子系统（不弹终端窗口）。

Release 版日志：

- 程序仍会把关键日志写到本机用户目录：`%LocalAppData%\DH\logs\dh-*.log`
- 如需临时关闭文件日志（例如排除文件权限问题）：设置环境变量 `DH_DISABLE_FILE_LOG=1`

如果你需要在开发机使用 **MSVC**（`cl.exe`）编译 C++ 算法：

- 使用脚本启动（会调用 `vcvars64.bat`）：
  - 双击 `run_with_env_root.bat`

---

<a id="structure"></a>

## 解决方案结构

解决方案文件：`DH.sln`

核心项目：

- **DH.AppHost**：发布/运行入口（最终用户启动 exe）
- **DH.Client.App**：Avalonia 客户端（主 UI，基于插件架构的工作台窗口）
- **DH.UI**（`NewAvalonia.csproj`）：拖拽/组态设计器与 FlowEditor（包含运行时编译能力实现）
- **DH.Contracts**：跨模块契约（共享接口定义）
- **DH.Extensibility**：插件扩展 API（IPlugin 接口、贡献点定义）
- **DH.PluginHost**：插件加载器（shadow-copy、生命周期管理）
- **DH.SamplePlugin**：示例插件（演示插件开发规范）
- **DH.GuiDesignerPlugin**：GUI 设计器插件（将设计器功能封装为插件）

仓库里还有：

- `tdms/`：TDMS 相关示例与 **NI 官方依赖目录**（本仓库会从这里复制原生 DLL/DataModels 到发布输出）
- `build/`：发布与安装包脚本
- `installer/`：Inno Setup 脚本
- `samples/`、`tools/`：验证/工具项目（不影响主程序发布链路）
- `pkgs/`：插件打包输出目录

---

<a id="entrypoints"></a>

## 关键入口索引

接力开发最常用的“从哪里开始找代码”：

- 发布/运行入口（最终用户启动的 exe）：`DH.AppHost` → `DH.AppHost/Program.cs` → `DH.Client.App.Program.Main(args)`
- Avalonia 主程序：`src/DH.Client.App/Program.cs`
- TDMS/USI 环境准备：`src/DH.Client.App/Services/Storage/TdmsNative.cs`
- 运行时 C++ 编译：`src/DH.UI/FlowEditor/CppCompiler.cs`
- FlowEditor 导出 C++ / 编译 DLL：
  - 多节点流程导出：`src/DH.UI/FlowEditor/FlowGraphExporter.cs`
  - 单算法 DLL 生成：`src/DH.UI/FlowEditor/SpecificAlgorithmDllGenerator.cs`
  - UI 触发导出/编译：`src/DH.UI/FlowEditor/FlowEditorControl.axaml.cs`
- 插件系统：
  - 插件 API：`src/DH.Extensibility/IPlugin.cs`、`src/DH.Extensibility/Contributions.cs`
  - 插件加载/安装/卸载：`src/DH.PluginHost/PluginManager.cs`
  - 客户端插件 UI：`src/DH.Client.App/ViewModels/WorkbenchWindowViewModel.cs`
- 外部算法加载（.xtj/.xtjs/.dll）：`src/DH.UI/Services/AlgorithmProcessor.cs`

---

<a id="runtime-mechanisms"></a>

## 关键运行机制

<a id="tdms-usi"></a>

### TDMS/USI（nilibddc.dll 等）

目标：在 **没有安装 NI 软件** 的机器上也能读写 TDMS。

实现要点：

- `DH.Client.App` 的 csproj 会把以下内容复制到输出/发布目录：
  - `tdms/TDM C DLL[官方源文件]/dev/bin/64-bit/*.dll`
  - `tdms/TDM C DLL[官方源文件]/dev/bin/64-bit/DataModels/USI/**`（会被链接到 `DataModels_NI/USI/...`）
- 运行时由 `DH.Client.App.Services.Storage.TdmsNative` 负责：
  - 配置 DLL 搜索路径（`SetDllDirectory` / `AddDllDirectory` / `PATH`）
  - 准备 `USI_PLUGINSPATH`、`USI_LOGFILE` 等环境变量
  - 将 `DataModels_NI/USI` 镜像到应用目录的 `Shared/UsiCore/DataModels/USI` 和 `DataModels/USI`

常用环境变量（排障时很有用）：

- `TDMS_DLL_DIR`：可手动指定 `nilibddc.dll` 所在目录（当你不想用随包 DLL 时）
- `USI_PLUGINSPATH`：USI 插件搜索路径（应用会自动设置为应用目录及其 Plugins/Shared 路径）
- `USI_LOGFILE` / `USI_LOG_LEVEL`：USI 日志
- `USI_RESOURCEDIR` / `USICORERESOURCEDIR`：USI DataModels/核心资源路径

说明：

- 发布目录中若缺少 `nilibddc.dll` 或 DataModels，TDMS 功能会在运行时不可用。

<a id="cpp-compile"></a>

### 运行时 C++ 编译（MinGW/MSVC）

目标：最终用户机器上“不用装 VS/MinGW”，也能在应用内编译 C++ 代码生成 DLL。

实现位置：`src/DH.UI/FlowEditor/CppCompiler.cs`。

行为概要：

- 优先使用 MSVC（`cl.exe`）——如果系统上可用
- 否则使用 g++（MinGW-w64）
- 支持随包携带工具链：
  - 默认查找：`<AppBaseDir>/Toolchains/mingw64/bin/g++.exe`
  - 或设置环境变量：`DH_CPP_TOOLCHAIN_BIN=<包含 g++.exe 的 bin 目录>`
- 为了减少目标机缺少运行库导致的 DLL 加载失败，g++ 参数带：
  - `-static-libgcc -static-libstdc++`

<a id="plugins"></a>

### 插件（PluginHost）

DH 采用“宿主 + 插件”的方式来组织功能：主程序提供稳定的工作台（Workbench）与基础服务，功能模块通过插件贡献 View/Command。

核心组件：

- **插件 API（契约层）**：`DH.Extensibility`
  - `IPlugin`：插件入口接口（Register + Start/Stop 生命周期）
  - `ViewContribution` / `CommandContribution`：插件向宿主“贡献”的能力
- **插件加载器**：`DH.PluginHost`
  - 扫描插件目录、读取 `plugin.json`、shadow-copy、AssemblyLoadContext 隔离加载
- **客户端工作台**：`DH.Client.App`
  - UI 提供“视图列表/打开视图/插件管理”等入口（见 `WorkbenchWindowViewModel`）

插件根目录与 shadow-copy：

- 默认插件目录：`<AppBaseDir>/Plugins`
- 每个插件一个目录：`Plugins/<pluginId>/...`
- 为了避免 Windows 锁文件导致无法卸载/覆盖升级，插件会被复制到：
  - `Plugins/.shadow/<id>/<version>/<nonce>/...`
  - 实际加载发生在 shadow 目录

AssemblyLoadContext（ALC）与“类型一致性”（非常重要）：

- 插件在独立 ALC 中加载，用于隔离依赖、支持卸载、避免污染默认加载上下文。
- 代价是：**同名同版本的程序集，只要来自不同 ALC，也会被视为不同类型身份**。
  - 最典型问题是：插件里自带了一份 `DH.Extensibility.dll`，宿主也有一份；
    即使接口名字一样，`typeof(IPlugin)` 的判断也会失败。
- 当前实现采取的妥协：
  - **让插件与宿主共享 `DH.Extensibility` 程序集**（由宿主默认上下文提供），确保 `IPlugin`/贡献点类型身份一致。
  - 其余依赖仍由插件目录解析并加载，保持插件自包含。

仓库内提供插件打包脚本：

- `build/scripts/package-plugins.ps1`
  - 读取每个插件项目旁边的 `plugin.json`
  - 自动打包插件 DLL + 依赖 DLL（见下文“打包方法”）
  - 输出 `<id>-<version>.zip` 到 `pkgs/`

---

<a id="plugin-dev"></a>

## 插件开发与打包

本节给“接力开发”一个可直接照抄的插件规范：你可以把它理解为 DH 的“插件契约 + 工程约定 + 打包约定”。

### 1) 插件由什么构成

一个可安装插件本质是一份目录（或 zip），内容最少包含：

- `plugin.json`：插件清单（id/version/入口类型等）
- `*.dll`：至少包含入口程序集（`entryAssembly`），以及其运行时依赖

推荐插件目录结构（安装后的样子）：

```
Plugins/
  DH.GuiDesignerPlugin/
    plugin.json
    DH.GuiDesignerPlugin.dll
    NewAvalonia.dll
    AlgorithmModule.dll
    ...（其他依赖）
```

注意：插件加载会先 shadow-copy 到 `Plugins/.shadow/...`，因此插件目录里的文件不会被直接锁定。

### 2) plugin.json 规范（当前实现）

Manifest 类型定义：`src/DH.Extensibility/PluginManifest.cs`

当前字段（均为 string）：

```json
{
  "id": "DH.SamplePlugin",
  "name": "Sample Plugin",
  "version": "0.1.0",
  "entryAssembly": "DH.SamplePlugin.dll",
  "entryType": "DH.SamplePlugin.SamplePlugin"
}
```

字段含义：

- `id`
  - 插件唯一 ID（强约束：必须全局唯一）
  - 安装目录就是 `Plugins/<id>/`
  - 建议：稳定不变（升级也别改），否则会被宿主当作“新插件”
- `name`
  - UI 展示名称
- `version`
  - 用于展示 + shadow-cache 分层
  - 建议：语义化版本（SemVer），与打包文件名保持一致
- `entryAssembly`
  - 入口程序集文件名（相对插件目录）
- `entryType`
  - 入口类型全名
  - 必须实现 `DH.Extensibility.IPlugin`
  - 必须有无参构造（当前用 `Activator.CreateInstance`）

### 3) 插件入口开发规范（IPlugin）

参考：`src/DH.SamplePlugin/`、`src/DH.GuiDesignerPlugin/`。

#### Register：只做“声明/注册”，不要做“重活”

- `Register(IPluginRegistration registration)` 用于注册贡献点：
  - `AddView(new ViewContribution(...))`
  - `AddCommand(new CommandContribution(...))`
- 建议：Register 里只做**轻量的对象创建**（例如提供 `CreateView` 工厂），不要：
  - 访问磁盘/网络
  - 初始化大对象（GPU/数据库/线程）
  - 阻塞 UI

原因：宿主加载插件时会调用 Register 来收集视图列表；Register 过重会直接拖慢启动。

#### StartAsync / StopAsync：真正的生命周期

- `StartAsync`：需要后台任务/资源时在这里启动
- `StopAsync`：清理资源（定时器、线程、文件句柄等）
- 要求：可重复加载/卸载（插件升级/重载会发生）

#### UI 线程与依赖注入

- View 的创建通常发生在 UI 线程；不要在 View 构造里做耗时工作。
- `IPluginContext.Services` 提供宿主注册的服务（若未来引入更多 DI，这里是扩展点）。

### 4) 依赖与版本约束（必须读）

#### 为什么“接口明明实现了”却提示不实现 IPlugin？

这通常不是代码没实现，而是 **程序集身份不一致**：

- 插件在独立 AssemblyLoadContext 中加载。
- 如果插件目录里也带了一份 `DH.Extensibility.dll`，那么：
  - 插件入口类型实现的是“插件那份”的 `IPlugin`
  - 宿主检查的是“宿主那份”的 `IPlugin`
  - 结果就是 `typeof(IPlugin).IsAssignableFrom(type)` 为 false

当前加载器的处理方式：

- 插件加载上下文会**强制共享宿主的一组关键程序集**，确保类型一致且避免“插件自带旧 DLL 覆盖宿主”：
  - `DH.Extensibility`（插件契约层）
  - `DH.Contracts`（跨模块契约）
  - `NewAvalonia`、`AlgorithmModule`（设计器/UI 运行时核心）
- 仍建议：插件开发时只通过项目引用 `DH.Extensibility`，不要复制/私自改动其契约。

#### Avalonia / UI 依赖的现实约束

插件如果要提供 Avalonia 控件视图，几乎必然依赖 Avalonia 相关程序集。

- 当前策略：
  - **Avalonia.\* 依赖尽量由宿主统一提供**（避免同名程序集在不同 ALC 中造成类型冲突）。
  - 插件包中**禁止携带**宿主共享的核心 UI/契约程序集（见下文“zip 内容约定”）。
  - 仍需保证：插件与宿主使用同一套依赖版本（以仓库版本为准）。

### 5) 插件打包方法（zip / 目录）

#### 打包脚本

使用脚本：`build/scripts/package-plugins.ps1`

默认会把以下插件打包到 `pkgs/`：

- `src/DH.SamplePlugin/DH.SamplePlugin.csproj`
- `src/DH.GuiDesignerPlugin/DH.GuiDesignerPlugin.csproj`

命令（推荐用于安装包/正式环境）：

```powershell
pwsh -File build/scripts/package-plugins.ps1 -Configuration Release
```

输出示例：

- `pkgs/DH.SamplePlugin-0.1.0.zip`
- `pkgs/DH.GuiDesignerPlugin-0.1.0.zip`

#### zip 内容约定

打包脚本会：

1. `dotnet build` 插件项目
2. 把 `plugin.json` + 插件入口 DLL 拷贝到临时目录
3. **把插件输出目录中的依赖 DLL 一并拷贝进去**（减少“安装后找不到依赖”）
4. `Compress-Archive` 生成 zip

目前策略是“尽量自包含，但核心契约/UI 必须与宿主共享”：

- 插件包里**不要**包含下列 DLL（打包脚本也会自动排除）：
  - `DH.Extensibility.dll`
  - `DH.Contracts.dll`
  - `NewAvalonia.dll`
  - `AlgorithmModule.dll`
- 这些 DLL 会由宿主（默认 ALC）统一提供；插件加载时也会强制共享宿主版本。

#### Debug/Release 的一个坑（必须知道）

安装包一般来自 **Release publish**，而 Avalonia 的 `Avalonia.Diagnostics` 通常只在 Debug 输出中存在（Release 会被裁剪）。

- 如果你把 **Debug 构建**出来的设计器相关 DLL（例如 `NewAvalonia.dll`）打进插件包，然后把插件装到 **Release 安装版**：
  - 运行时可能会出现：`Could not load file or assembly 'Avalonia.Diagnostics'`

规避方式（当前已落地）：

- 正式分发/安装版场景：用 `-Configuration Release` 打包插件（脚本默认也是 Release）。
- Release 的宿主/UI 侧已关闭“自动 Attach DevTools”，不会再因为缺少 `Avalonia.Diagnostics.dll` 而在打开某些窗口时崩溃。
- 插件侧：打包脚本会避免把宿主共享 DLL（`NewAvalonia`/`AlgorithmModule` 等）塞进插件包，加载器也会强制共享宿主版本，避免“旧插件自带旧 UI DLL 覆盖宿主”导致的崩溃。

升级提示：如果你曾经安装过旧版插件（目录内残留了旧 DLL），建议在安装新 zip 前先卸载/删除该插件目录，再重新安装。

#### 安装/卸载规则

实现位置：`src/DH.PluginHost/PluginManager.cs`

- 从目录安装：要求目录根下就是 `plugin.json`
- 从 zip 安装：支持两种布局
  - `plugin.json` 在 zip 根目录
  - zip 根只有一个顶层文件夹，且该文件夹内有 `plugin.json`

建议：插件升级/覆盖时，尽量在 UI 中先停止/卸载再安装新版本。

### 6) 当前的权衡与妥协（为什么这么做）

为了“能用、可迭代、可卸载”，当前插件系统做了几项明确取舍：

1. **ALC 隔离 vs 共享程序集**
   - 目标：插件可卸载、依赖隔离
   - 代价：同名程序集在不同 ALC 会导致类型不一致

- 妥协：强制共享一组关键程序集（`DH.Extensibility`/`DH.Contracts`/`NewAvalonia`/`AlgorithmModule`），其余依赖尽量保持插件自包含

2. **自包含插件 vs 版本冲突风险**
   - 自包含让安装更省心（不靠宿主“顺便带着”的 DLL）
   - 代价是插件包体积更大，并且需要与宿主依赖版本保持一致（尤其 Avalonia）

3. **Manifest 简单 vs 能力有限**
   - `plugin.json` 目前只做最基础的入口描述
   - 暂时没有：依赖版本声明、最小宿主版本、权限/沙箱等更复杂机制

4. **安全与信任模型**
   - 插件本质是可执行代码（.NET 程序集），当前没有沙箱隔离
   - 默认假设：插件来自可信来源（内部/受控分发）
   - 若要面向不可信第三方，后续需要引入签名/白名单/权限等机制

---

<a id="floweditor"></a>

## DH.UI / FlowEditor（导出、运行时编译、扩展节点）

`DH.UI`（项目名 `NewAvalonia`）是一套拖拽/组态设计器 + FlowEditor。

开发时常见两种运行方式：

- 正常运行主程序（推荐）：`dotnet run --project DH.AppHost`
- 仅单独运行设计器（调试 UI/FlowEditor 时使用）：打开 `src/DH.UI/NewAvalonia.csproj` 并运行（或 `dotnet run --project src/DH.UI/NewAvalonia.csproj`）

如果你在开发机希望使用 MSVC（`cl.exe`）进行 C++ 编译：

- 通过脚本激活 VS 编译环境再运行（避免找不到 cl）：
  - 根目录脚本：`run_with_env_root.bat`
  - `DH.UI` 目录也有对应脚本：`src/DH.UI/run_with_env.bat`

---

<a id="floweditor-export"></a>

### 导出产物与函数签名（C ABI）

FlowEditor 支持把流程图导出为 C++，并在应用内 **运行时编译** 成 `.dll` 给算法系统加载。

关键实现：

- 多节点流程图导出：`src/DH.UI/FlowEditor/FlowGraphExporter.cs`
- 单节点算法导出（特定算法）：`src/DH.UI/FlowEditor/SpecificAlgorithmDllGenerator.cs`
- 导出/编译入口（UI 触发）：`src/DH.UI/FlowEditor/FlowEditorControl.axaml.cs`

导出的 C 风格入口函数签名（当前实现）：

```cpp
extern "C" {
  __declspec(dllexport) int process_signal(double* input, int length, double* output);
}
```

约定：

- `input/output` 视为长度为 `length` 的 `double` 数组
- 返回值：`0` 表示成功；非 `0` 表示失败

导出目录：UI 导出逻辑默认写到应用目录下的 `download/`（便于用户取走源码/产物）。

---

<a id="floweditor-extend"></a>

### 如何新增一个 NodeType（接力开发）

新增一个 FlowEditor 节点，通常至少要改这几处（按“从数据模型 → UI → 导出器”的顺序）：

1. 定义节点类型与默认参数

- `src/DH.UI/FlowEditor/FlowModels.cs`
  - `enum NodeType`：新增枚举值
  - `FlowNode` 的默认 `Parameters`：为新节点增加默认参数键（例如 `WindowSize`、`Sigma` 等）

2. 在 UI 中加一个可拖拽模板

- `src/DH.UI/FlowEditor/FlowEditorControl.axaml`：新增节点模板（如 `XXXNodeTemplate`）
- `src/DH.UI/FlowEditor/FlowEditorControl.axaml.cs`：在初始化里调用：
  - `SetupDraggableNodeTemplate("XXXNodeTemplate", NodeType.YourNewNode)`

3. 让导出器认识这个新节点

- 多节点导出：`src/DH.UI/FlowEditor/FlowGraphExporter.cs`
  - 在 `switch (node.Type)` 里补上 `case NodeType.YourNewNode:`，输出对应 C++ 代码
- 单节点导出：`src/DH.UI/FlowEditor/SpecificAlgorithmDllGenerator.cs`
  - 同样在 `switch` 中补齐实现（如果你希望单节点也能一键导出 DLL）

4. （可选）让算法加载器识别你导出的函数名

- 如果你导出的函数名不是 `process_signal`，而是自定义：
  - 需要与 `src/DH.UI/Services/AlgorithmProcessor.cs` 的“非托管 DLL 导出函数名探测”逻辑保持一致

建议：优先复用现有节点（Gaussian/Median/MovingAverage/SignalSmooth）的参数命名与边界处理方式，减少 UI/导出/运行时调用链上的不一致。

---

<a id="external-algorithms"></a>

## 外部 DLL 算法指南（托管/非托管）

除了已有的算法/脚本格式（`.xtj`/`.xtjs`），本项目也支持直接加载外部 `.dll` 算法（面向接力开发的最低成本扩展方式）。

实现位置：`src/DH.UI/Services/AlgorithmProcessor.cs`。

两种常见实现方式：

1. **实现接口**：实现 `AlgorithmModule.IAlgorithm`
2. **静态方法约定**：提供 `public static double[] Process(double[] input, IDictionary<string, object> parameters)`（或 `Dictionary<string, object>`）

另外也支持 **非托管 DLL（C 风格导出）**：

- 通过 `LoadLibrary/GetProcAddress` 检测导出函数
- 运行时调用约定（当前实现固定为 `cdecl`）：

```cpp
extern "C" __declspec(dllexport) int process(double* input, int length, double* output);
```

可被识别的函数名（当前代码会尝试一组候选名 + 基于文件名的拼接）：

- `gaussianfilter_process`、`medianfilter_process`、`movingaveragefilter_process`、`signalsmooth_process`
- `ProcessSignal`、`process`
- `<dll文件名>_process`（lowercase）与若干后缀组合

编译方式（示例）：

- `dotnet build -c Release`
- 产物一般在 `bin/Release/net8.0/` 下

排障建议：

- 只加载可信来源的 DLL（插件/算法属于“可执行代码”）
- 如果加载失败，先看控制台/日志输出，重点检查：依赖缺失、方法签名不匹配、运行时异常

---

<a id="gpu-notes"></a>

## GPU 加速验证速记

当你在排查渲染性能/卡顿时，可以用下面方式快速判断 GPU 加速是否生效：

- **任务管理器** → “性能” → “GPU”：运行应用并进行波形渲染时观察 GPU 使用率是否明显上升
- **调试输出**：相关控件在 OpenGL 初始化阶段会输出“GPU 上下文创建成功/启用 GPU 加速”等调试信息（具体看对应控件的 OpenGL Init 逻辑）
- **压测**：一次性添加大量波形/曲线，比较 CPU 占用与帧耗时变化

---

<a id="build-release"></a>

## 构建与发布（Windows）

<a id="publish-windows"></a>

### 发布到 dist/windows（免装 .NET）

脚本：`build/scripts/publish-windows.ps1`

它会执行：

- `dotnet publish`（RID 默认 `win-x64`）
- `--self-contained true`：最终用户无需安装 .NET Runtime
- 确保 TDMS/USI 原生依赖与 DataModels 在发布输出内

示例：

- 生成自包含发布目录：
  - `pwsh -File build/scripts/publish-windows.ps1 -Configuration Release -Runtime win-x64 -OutDir dist/windows`

#### Windows 7（实验性）

本项目基于 .NET 8。**Windows 7 不在 .NET 8 官方支持范围内**。

如果你使用 VxKex 等兼容层强行运行，可能会遇到类似报错：

- `Could not load ICU data. UErrorCode: 2`

这通常意味着运行时在初始化全球化（Globalization）时需要 ICU 数据，但在目标环境中无法加载。

一个“能跑起来优先”的规避方式是启用 Invariant Globalization（会牺牲部分区域性/排序/格式化能力）：

- `pwsh -File build/scripts/publish-windows.ps1 -Configuration Release -Runtime win-x64 -OutDir dist/windows7 -Win7Compat`

说明：

- 这只是尽量绕开 ICU 的第一关；Win7 上后续仍可能遇到其它 API/系统组件缺失问题。
- 如果你需要正式支持 Win7，请考虑整体降级到受支持的运行时/框架（需要单独评估 Avalonia/.NET 版本兼容性）。

可选：把 MinGW-w64 工具链一并复制到发布目录（供最终用户 C++ 编译使用）：

- `pwsh -File build/scripts/publish-windows.ps1 -Configuration Release -Runtime win-x64 -OutDir dist/windows -ToolchainDir "D:\msys64\mingw64\bin"`

<a id="publish-layout"></a>

### 发布目录结构示例

下面是一个典型的 `dist/windows` 结构（不同版本可能略有差异，以实际 publish 输出为准）：

```
dist/windows/
  DH.AppHost.exe
  *.dll
  nilibddc.dll
  usiPluginTDM.dll
  ... (NI TDMS/USI 相关原生依赖)
  DataModels_NI/
    USI/
      ...
  Toolchains/
    mingw64/
      bin/
        g++.exe
        ...
  Plugins/
    (可为空；应用会从这里加载插件)
```

说明：

- `Plugins/`：插件根目录（可空）；应用会从 `<AppBaseDir>/Plugins` 扫描插件
- `Toolchains/`：随包 C++ 编译工具链（可选）；安装包会写 `DH_CPP_TOOLCHAIN_BIN` 指向其 `bin`
- `DataModels_NI/USI`：TDMS/USI 数据模型资源；运行时会镜像到 `Shared/UsiCore/...`

<a id="installer-inno"></a>

### 生成真正安装包（Inno Setup）

脚本：`build/scripts/build-inno-installer.ps1`

构建机前置条件（仅构建时需要，最终用户不需要）：安装 Inno Setup 6（提供 `ISCC.exe`）。

- 推荐用 winget：
  - `winget install -e --id JRSoftware.InnoSetup --accept-source-agreements --accept-package-agreements`

默认行为：

1. 先调用 `publish-windows.ps1` 产出 `dist/windows`
2. 调用 `ISCC.exe` 编译 `installer/DH.iss`
3. 输出安装包到 `dist/`（默认 `dist/DH-Setup.exe`）

常用命令：

- 标准打包：
  - `pwsh -File build/scripts/build-inno-installer.ps1`

- 携带工具链（从外部目录复制进入 dist/windows/Toolchains/mingw64）：
  - `pwsh -File build/scripts/build-inno-installer.ps1 -ToolchainDir "D:\msys64\mingw64\bin"`

- 迭代加速：
  - `-UseExistingToolchain`：如果 `dist/windows/Toolchains/mingw64/bin/g++.exe` 已存在则复用
  - `-SkipPublish`：不重新 publish，直接对现有 `dist/windows` 打包
  - 示例：`pwsh -File build/scripts/build-inno-installer.ps1 -SkipPublish -UseExistingToolchain`

安装包行为（`installer/DH.iss`）：

- 递归复制 `dist/windows/*` 到 `{app}`
- 创建开始菜单与桌面快捷方式
- 写入用户级环境变量：
  - `DH_CPP_TOOLCHAIN_BIN={app}\Toolchains\mingw64\bin`

<a id="oneclick"></a>

### 一键打包（推荐）

- **Windows 11 / 10**（标准发布）：
  - 双击 `build/build-installer.cmd`
  - 产出：`dist/DH-Setup.exe`

- **Windows 7**（兼容模式）：
  - 双击 `build/build-installer-win7.cmd`
  - 产出：`dist/DH-Setup-win7.exe`
  - 启用 `-Win7Compat`（`InvariantGlobalization=true`）以规避 ICU 错误。

工具链自动检测（脚本会自动寻找 g++.exe）：

- 优先检测：`dist/windows/Toolchains/mingw64/bin`（已携带）
- 其次检测：`D:\mingw64\bin`（推荐安装位置）
- 再次检测：`D:\msys64\mingw64\bin`（MSYS2 默认位置）
- 若都未找到，脚本会提示错误。

### 插件打包

- 双击 `build/package-plugins.cmd`
- 产出：`pkgs/*.zip`（包含 SamplePlugin, GuiDesignerPlugin, CppCompilerPlugin）

<a id="troubleshooting"></a>

## 调试与排障

### 1) TDMS 不可用 / 找不到 nilibddc.dll

检查发布/运行目录是否包含：

- `nilibddc.dll`
- 以及一组依赖：`usiPluginTDM.dll`、`xerces-c_3_1_usi.dll` 等
- `DataModels_NI/USI/...`（发布时由 csproj 复制）

运行时日志关键字：`[TDMS]`（见 `TdmsNative` 控制台输出）。

### 2) C++ 编译失败（找不到 g++/cl）

优先确认：

- 安装目录是否存在：`Toolchains/mingw64/bin/g++.exe`
- 或者设置了环境变量：`DH_CPP_TOOLCHAIN_BIN`

开发机使用 MSVC 时：

- 通过 `run_with_env_root.bat` 启动，以确保 `cl.exe` 可用

### 3) 安装包像“解压运行”而不是安装

本仓库最终方案使用 Inno Setup；请确认你分发的是：

- `dist/DH-Setup.exe`

而不是其它自解压工具生成的产物。

---

<a id="conventions"></a>

## 开发约定

- 目标框架：`.NET 8`（`net8.0`）
- Windows 发布建议：`win-x64` + `self-contained`
- 大体分层：
  - `DH.Client.App`（UI/应用层）
  - `DH.Driver`/`DH.Datamanage`/`DH.Display`（业务与显示）
  - `DH.Contracts`（跨模块契约）
  - `DH.UI`（设计器/FlowEditor/算法编辑相关能力）

---

## 常用入口速查

- 运行：`dotnet run`
- 发布：`pwsh -File build/scripts/publish-windows.ps1 -Configuration Release -Runtime win-x64 -OutDir dist/windows`
- 打安装包：`pwsh -File build/scripts/build-inno-installer.ps1 -UseExistingToolchain`
- 一键打包：双击 `build/build-installer.cmd`
