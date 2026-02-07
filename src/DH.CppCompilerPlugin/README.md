# DH.CppCompilerPlugin

This plugin provides runtime C++ compilation and execution capabilities within the DH Workbench.

## Features

- **Code Editor**: Syntax-highlighted C++ editor.
- **Runtime Compilation**:
  - Compile to DLL (for algorithm injection).
  - Compile to EXE (standalone executable).
- **One-Click Run**: Compile and run C++ code directly in the integrated terminal.
- **Integrated Terminal**: embedded `cmd.exe` terminal with ANSI color support.

## Requirements

- **Compiler Toolchain**: Requires MinGW-w64 (`g++.exe`) or MSVC (`cl.exe`).
  - The main DH application bundles MinGW in `Toolchains/mingw64`.
  - Can also use system-installed toolchains (checked via `DH_CPP_TOOLCHAIN_BIN` or standard paths).

## Usage

1. Open the "C++ Compiler" view.
2. Write standard C++ code (e.g., `int main() { ... }`).
3. Click **Run EXE** to compile and execute immediately in the terminal.
