# VocalB1-beta

[English](README.md) | **中文** | [日本語](README.ja.md)

离线轻量化歌声合成器与 Pro DAW 桌面工作站 —— 歌词 / 参数 / 歌手三库对象化管理，共振峰目标由歌词驱动，
零预训练，支持 UTAU 声库接入、**C11/AVX2 原生加速引擎** 与 **.NET 9 插件生态**。

> 本项目 Fork 自 [cc-shortwave/vocalb1-v1](https://github.com/cc-shortwave/vocalb1-v1)，在 **GNU GPL-3.0** 协议下持续演进（上游 MIT 版权声明保留于 [NOTICE.md](NOTICE.md)）。

---

## 核心特性

- **VB.NET Pro DAW 桌面界面（`VocalB1.App`）** —— 无边框现代工作站外壳，支持**深浅色双主题与自定义外观**、动效过渡、可折叠卡片式侧栏、钢琴卷帘、共振峰与 X-Y-Z 空间轨迹编辑器
- **双引擎架构（C11/AVX2 原生 + Python）** —— `native/vocalb1_native` 提供零 Python 依赖的 C11/AVX2 高速合成与声库分析 DLL（`vocalb1_native.dll`），支持与 Python 后端一键切换
- **三库对象化管理** —— **歌词**（完整乐谱与 F1~F7 共振峰目标）、**参数**（Blender 风格节点图）、**歌手**（声库 + 歌词 + 参数 + 歌手叠加图），支持引用计数、伪用户与孤立数据清理
- **完整插件体系（`VocalB1.PluginSdk`）** —— 支持官方插件包（`VocalB1.Plugin.OfficialPack`）与社区插件（`plugins/community/`），涵盖乐谱批处理、自定义节点、音频效果器、虚拟乐器、工作区扩展视图，以及 **UTAU `.ust` / 标准 MIDI `.mid` / `.vbn.json`** 导入导出
- **零预训练、完全离线** —— 纯信号处理算法，无模型权重、无需 GPU，所有数据不出本机
- **支持 UTAU 単独音 声库** —— 支持 142 个基本假名，内存实时分解共振峰 / F0 / 气声

---

## 目录结构

```text
.
├── native/vocalb1_native/    # C11 / AVX2 原生 DSP 与合成 DLL
├── ui/
│   ├── VocalB1.UI.sln        # .NET 9 解决方案（VB.NET 界面 + C# 核心/引擎/插件 SDK）
│   ├── src/
│   │   ├── VocalB1.App/      # VB.NET Pro DAW 桌面主程序
│   │   ├── VocalB1.Core/     # 三库数据模型、音高数学、空间解算、节点图求值
│   │   ├── VocalB1.Engine/   # 原生 C11 与 Python 可切换渲染引擎
│   │   ├── VocalB1.PluginSdk/# .NET 9 插件开发契约
│   │   └── VocalB1.PluginHost# 插件加载与生命周期管理
│   ├── plugins/              # 官方扩展插件包源码
│   └── tests/                # VocalB1.SelfTest 与 VocalB1.StartupTest
├── plugins/                  # 官方与社区插件包及开发模板
├── scripts/                  # 原生编译、Release 打包与快捷方式脚本
├── vocal_lib/                # Python F0 / 共振峰 / 气声 / 声门底层库
├── languages/                # 多语言界面包（en / ja / zh）
└── voicebank/                # 声库存放目录（仓库不含音频）
```

---

## 快速构建与运行（Windows x64）

### 环境要求

- Windows 10 / 11 (x64)
- [.NET 9.0 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)
- MSVC（Visual Studio C++ 工具链）或 `gcc` / `clang`（用于编译 `vocalb1_native.dll`）
- 可选：Python 3.10+（仅在使用 Python 合成后端时运行 `pip install -r requirements.txt`）

### 编译与启动

```powershell
# 1. 编译 C11/AVX2 原生引擎 DLL
.\scripts\build-native.ps1 -Configuration Release

# 2. 构建 .NET 9 UI、官方插件与测试套件
dotnet build ui\VocalB1.UI.sln -c Release

# 3. 运行底层自检
dotnet run --project ui\tests\VocalB1.SelfTest\VocalB1.SelfTest.csproj -c Release

# 4. 启动 VocalB1 Studio
dotnet run --project ui\src\VocalB1.App\VocalB1.App.vbproj -c Release
```

### 添加声库

启动 VocalB1 Studio 后，直接将 UTAU **単独音** 声库文件夹（内含 `.wav` 与 `icon.jpg`）拖入窗口，或手动放入 `voicebank/<名字>/`。详见 [voicebank/README.md](voicebank/README.md)。

---

## 插件开发与格式互通

请参考 [plugins/README.md](plugins/README.md) 以及 [plugins/community/](plugins/community/) 中的社区插件模板来编写 VB.NET 或 C# 插件。

内置 `VocalB1.Plugin.OfficialPack` 已支持以下格式的导入与导出：
- **UTAU 工程文件（`.ust`）**
- **标准 MIDI 文件（`.mid`）**
- **VocalB1 音符简表（`.vbn.json`）**

---

## 开源协议

本项目采用 **GNU General Public License v3.0** 协议开源，详见 [LICENSE](LICENSE)。
上游项目的 MIT 版权声明保留于 [NOTICE.md](NOTICE.md)。
