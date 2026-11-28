# Contributing to VocalB1-beta

感谢你对 **VocalB1-beta** 的关注与贡献！本项目基于 **GNU GPL-3.0** 协议开源。

## 开发环境要求

- **Windows 10 / 11 (x64)**
- **.NET 9.0 SDK**（用于构建 VB.NET / C# UI、插件系统与测试）
- **C11 编译器**（MSVC `cl.exe` / Visual Studio C++ 工具链，或 `gcc` / `clang`，用于编译 `native/vocalb1_native`）
- **Python 3.10+**（可选，仅在使用 Python 后端合成时需 `pip install -r requirements.txt`）

## 本地构建与自检

1. 编译 C11 / AVX2 原生引擎：
   ```powershell
   .\scripts\build-native.ps1 -Configuration Release
   ```
2. 构建 UI 解决方案与官方插件包：
   ```powershell
   dotnet build ui\VocalB1.UI.sln -c Release
   ```
3. 运行底层自检：
   ```powershell
   dotnet run --project ui\tests\VocalB1.SelfTest\VocalB1.SelfTest.csproj -c Release
   ```

## 提交规范

- 提交前请确保 `VocalB1.SelfTest` 通过且无新增编译错误。
- 请勿将个人音库音频（`voicebank/*`）、`.wav` 产物或 `ui/engine.settings.json` 本机路径提交到仓库。
- 欢迎通过 Issue 反馈 Bug 或提交社区插件模板至 `plugins/community/`。
