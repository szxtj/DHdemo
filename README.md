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

- 命令行：
  - `dotnet run --project DH.AppHost.csproj`

如果你需要在开发机使用 **MSVC**（`cl.exe`）编译 C++ 算法：

- 使用脚本启动（会调用 `vcvars64.bat`）：
  - 双击 `run_with_env_root.bat`

---

<a id="structure"></a>

## 解决方案结构

解决方案文件：`DH.sln`

核心项目（节选）：

- `DH.AppHost`：发布/运行入口（最终用户启动 exe）
- `DH.Client.App`：Avalonia 客户端（主 UI）
- `DH.UI`（`NewAvalonia.csproj`）：拖拽/组态设计器与 FlowEditor（包含运行时编译能力实现）
- `DH.Driver` / `DH.Datamanage` / `DH.Display` / `DH.Contracts`：驱动、数据管理与显示层
- `DH.Extensibility` / `DH.PluginHost` / `DH.SamplePlugin`：扩展与插件系统

仓库里还有：

- `tdms/`：TDMS 相关示例与 **NI 官方依赖目录**（本仓库会从这里复制原生 DLL/DataModels 到发布输出）
- `build/`：发布与安装包脚本
- `installer/`：Inno Setup 脚本
- `samples/`、`tools/`：验证/工具项目（不影响主程序发布链路）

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

仓库内提供插件打包脚本：

- `build/scripts/package-plugins.ps1`
  - 读取每个插件项目旁边的 `plugin.json`
  - 输出 `<id>-<version>.zip` 到 `pkgs/`

---

<a id="plugin-dev"></a>

## 插件开发与打包

### 插件目录与加载规则

- 客户端默认插件根目录：`<AppBaseDir>/Plugins`
  - 运行时路径来自 `AppContext.BaseDirectory`（见 `WorkbenchWindowViewModel`）
- 每个插件是一个独立文件夹：`Plugins/<pluginId>/...`
- 插件文件夹内必须包含：`plugin.json`
- 插件加载采用 **shadow-copy**：会复制到 `Plugins/.shadow/<id>/<version>/<nonce>/...` 再加载
  - 目的：避免 Windows 锁住已安装的 dll，便于卸载/覆盖升级

### plugin.json 规范（当前代码实现）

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

- `id`：插件唯一 ID；安装目录就是 `Plugins/<id>/`
- `name`：展示名称
- `version`：用于 shadow-cache 分层与显示
- `entryAssembly`：入口程序集文件名（相对插件目录）
- `entryType`：入口类型全名（必须实现 `DH.Extensibility.IPlugin`，且有无参构造）

### 插件代码结构（最小实践）

参考：`src/DH.SamplePlugin/`。

插件入口需要：

- `Register(PluginRegistry registry)`：注册 View/Command
- `StartAsync(...) / StopAsync(...)`：生命周期

### 插件安装/卸载（目录与 zip）

实现位置：`src/DH.PluginHost/PluginManager.cs`

- 从目录安装：要求 `sourceDir` 根下就是 `plugin.json`
- 从 zip 安装：支持两种布局
  - `plugin.json` 在 zip 根目录
  - zip 根只有一个顶层文件夹，且该文件夹内有 `plugin.json`

提示：插件升级/覆盖时，尽量先在 UI 中停止/卸载，避免业务层仍在引用旧对象。

---

<a id="floweditor"></a>

## DH.UI / FlowEditor（导出、运行时编译、扩展节点）

`DH.UI`（项目名 `NewAvalonia`）是一套拖拽/组态设计器 + FlowEditor。

开发时常见两种运行方式：

- 正常运行主程序（推荐）：`dotnet run --project DH.AppHost.csproj`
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

1) 定义节点类型与默认参数
- `src/DH.UI/FlowEditor/FlowModels.cs`
  - `enum NodeType`：新增枚举值
  - `FlowNode` 的默认 `Parameters`：为新节点增加默认参数键（例如 `WindowSize`、`Sigma` 等）

2) 在 UI 中加一个可拖拽模板
- `src/DH.UI/FlowEditor/FlowEditorControl.axaml`：新增节点模板（如 `XXXNodeTemplate`）
- `src/DH.UI/FlowEditor/FlowEditorControl.axaml.cs`：在初始化里调用：
  - `SetupDraggableNodeTemplate("XXXNodeTemplate", NodeType.YourNewNode)`

3) 让导出器认识这个新节点
- 多节点导出：`src/DH.UI/FlowEditor/FlowGraphExporter.cs`
  - 在 `switch (node.Type)` 里补上 `case NodeType.YourNewNode:`，输出对应 C++ 代码
- 单节点导出：`src/DH.UI/FlowEditor/SpecificAlgorithmDllGenerator.cs`
  - 同样在 `switch` 中补齐实现（如果你希望单节点也能一键导出 DLL）

4) （可选）让算法加载器识别你导出的函数名
- 如果你导出的函数名不是 `process_signal`，而是自定义：
  - 需要与 `src/DH.UI/Services/AlgorithmProcessor.cs` 的“非托管 DLL 导出函数名探测”逻辑保持一致

建议：优先复用现有节点（Gaussian/Median/MovingAverage/SignalSmooth）的参数命名与边界处理方式，减少 UI/导出/运行时调用链上的不一致。

---

<a id="external-algorithms"></a>

## 外部 DLL 算法指南（托管/非托管）

除了已有的算法/脚本格式（`.xtj`/`.xtjs`），本项目也支持直接加载外部 `.dll` 算法（面向接力开发的最低成本扩展方式）。

实现位置：`src/DH.UI/Services/AlgorithmProcessor.cs`。

两种常见实现方式：

1) **实现接口**：实现 `AlgorithmModule.IAlgorithm`
2) **静态方法约定**：提供 `public static double[] Process(double[] input, IDictionary<string, object> parameters)`（或 `Dictionary<string, object>`）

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

1) 先调用 `publish-windows.ps1` 产出 `dist/windows`
2) 调用 `ISCC.exe` 编译 `installer/DH.iss`
3) 输出安装包到 `dist/`（默认 `dist/DH-Setup.exe`）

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

### 一键打包（双击）

- 双击 `build/build-installer.cmd`

行为：

- 若已存在 `dist/windows/Toolchains/mingw64/bin/g++.exe`：直接 `-UseExistingToolchain`
- 否则尝试 MSYS2 默认路径：`D:\msys64\mingw64\bin`
- 若都没有：提示你传 `-ToolchainDir`

---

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

- 运行：`dotnet run --project DH.AppHost.csproj`
- 发布：`pwsh -File build/scripts/publish-windows.ps1 -Configuration Release -Runtime win-x64 -OutDir dist/windows`
- 打安装包：`pwsh -File build/scripts/build-inno-installer.ps1 -UseExistingToolchain`
- 一键打包：双击 `build/build-installer.cmd`
