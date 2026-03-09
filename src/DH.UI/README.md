# DH.UI（NewAvalonia）— 独立子项目

本目录是 **DH.UI** 子项目，是一套基于 **Avalonia 11 + .NET 8** 的拖拽/组态设计器与 FlowEditor。  
该子项目**完全独立**，不依赖主解决方案（`DH.sln`）中的任何其他项目，可单独构建、运行，也可直接复制到新位置进行移植。

---

## 目录结构

```
DH.UI/
├── NewAvalonia.sln          # 独立解决方案（只含本项目 + AlgorithmModule）
├── NewAvalonia.csproj       # 主项目文件（可执行程序，WinExe）
├── NuGet.Config             # 独立 NuGet 配置（确保离开父仓库后仍可还原包）
├── AlgorithmModule/         # 算法模块子项目（IAlgorithm 接口 + 内置实现）
│   └── AlgorithmModule.csproj
├── Algorithms/              # 纯 C# 信号处理算法（移动平均、高斯、中值等）
├── CppAlgorithms/           # C++ 算法桥接（P/Invoke，含 C# 回退实现）
│   ├── signal_algorithms.h
│   ├── signal_algorithms.cpp
│   └── CppSignalAlgorithms.cs
├── Controls/                # 自定义 Avalonia 控件（波形画布等）
├── FlowEditor/              # 流程图编辑器（节点拖拽、连线、C++ 代码导出、运行时编译）
├── Interfaces/              # 波形显示接口定义
├── Models/                  # 领域模型（ControlInfo、ConnectionPoint、WorkingLogic 等）
├── NewAvalonia/             # 原生 DLL 接口与 AlgorithmManager 服务
├── Services/                # 业务服务（算法处理器、连接管理、加密等）
├── ViewModels/              # MVVM ViewModel 层
├── Views/                   # Avalonia 视图（AXAML + code-behind）
├── samples/                 # 示例工作流文件（.xtj / .xtjs）
├── app.manifest             # Windows 应用程序清单
├── run_with_env.bat         # Windows 快速启动脚本（自动检测 VS C++ 环境）
└── .gitignore               # 构建产物忽略规则
```

---

## 快速开始

### 先决条件

- **Windows 10 / 11**（Avalonia Desktop 目前主要针对 Windows 桌面运行）
- **.NET SDK 8.x**（[下载](https://dotnet.microsoft.com/download/dotnet/8.0)）
- （可选）**Visual Studio 2022** 或 **Rider**，用于在 IDE 中打开 `.sln`
- （可选）**MinGW-w64 / MSVC**，仅在需要编译 C++ 节点时使用

### 构建

```bash
# 进入本目录
cd src/DH.UI

# 还原 NuGet 包并构建
dotnet build NewAvalonia.sln
```

### 运行

```bash
dotnet run --project NewAvalonia.csproj
```

或者在 Windows 上双击 `run_with_env.bat`（会自动检测 Visual Studio C++ 环境后启动）。

### 发布（Windows 免装 .NET）

```bash
dotnet publish NewAvalonia.csproj \
  -c Release \
  -r win-x64 \
  --self-contained true \
  -p:PublishSingleFile=false \
  -o publish/win-x64
```

---

## 移植说明

若要将本子项目迁移到新仓库或新目录，只需：

1. **复制整个 `DH.UI/` 目录**（包含 `NewAvalonia.sln`、`NewAvalonia.csproj`、`AlgorithmModule/` 及所有源文件）到目标位置。
2. 在目标位置执行 `dotnet build NewAvalonia.sln` 即可，无需任何外部项目依赖。

> **提示**：本目录内的 `NuGet.Config` 确保包还原始终使用 `nuget.org`，不受父目录 NuGet 配置影响。

---

## 主要功能模块

### FlowEditor（流程图编辑器）

- 支持拖拽节点（信号源、算法、显示控件等）并连线
- 实时预览信号处理结果
- 将流程图导出为 C++ 代码，并通过 MinGW/MSVC 在运行时编译为原生 DLL
- 导出单节点算法 DLL（C ABI，`double* process(double*, int)`）

相关文件：
- `FlowEditor/FlowModels.cs` — 节点/连接数据模型
- `FlowEditor/FlowEditorControl.axaml[.cs]` — 编辑器 UI
- `FlowEditor/FlowGraphExporter.cs` — 多节点流程图 → C++ 代码
- `FlowEditor/SpecificAlgorithmDllGenerator.cs` — 单算法节点 → DLL
- `FlowEditor/CppCompiler.cs` — 调用 cl.exe / g++ 编译

### AlgorithmModule（算法插件接口）

- `IAlgorithm` 接口：`Name / Description / Version / Author / DefaultParameters / Process()`
- `AlgorithmFactory`：自动发现并注册程序集内的所有实现
- `SampleDllAlgorithm`：随包自带的简单移动平均示例

外部算法 DLL 只需实现 `IAlgorithm` 或提供静态 `Process(double[], IDictionary<string,object>?)` 方法即可被 `AlgorithmProcessor` 动态加载（`.xtj`/`.xtjs`/`.dll` 三种格式）。

### 信号处理算法

纯 C# 实现（`Algorithms/`）：
- `MovingAverageFilter`
- `GaussianFilter`
- `MedianFilter`
- `SignalSmoother`

可选 C++ 加速（`CppAlgorithms/`）：需要 `SignalAlgorithmsCpp.dll`（从 `signal_algorithms.cpp` 编译），未找到 DLL 时自动回退到 C# 实现，**不影响启动与运行**。

---

## 依赖项（NuGet 包）

| 包 | 版本 | 用途 |
|---|---|---|
| Avalonia | 11.3.8 | UI 框架核心 |
| Avalonia.Desktop | 11.3.8 | 桌面平台支持 |
| Avalonia.Skia | 11.3.8 | Skia 渲染后端 |
| Avalonia.Themes.Fluent | 11.3.8 | Fluent 主题 |
| Avalonia.Fonts.Inter | 11.3.8 | Inter 字体 |
| Avalonia.Controls.DataGrid | 11.3.8 | DataGrid 控件 |
| Avalonia.Diagnostics | 11.3.8 | 开发调试工具（Release 不打包）|
| OpenTK | 4.8.2 | OpenGL 渲染 |
| OpenTK.Graphics | 4.8.2 | OpenGL 图形 |
| Oxyplot.Avalonia | 2.1.0-Avalonia11 | 图表绘制 |
| MsBox.Avalonia | 3.0.0-rc2 | 消息对话框 |
| Microsoft.CodeAnalysis.CSharp | 4.10.0 | 运行时 C# 算法编译 |
| SkiaSharp | 3.119.1 | Skia 图形库 |
| CommunityToolkit.Mvvm | 8.2.1 | MVVM 工具包 |

以上包均可从 `nuget.org` 自动还原，无需手动下载。
