# VocalB1-beta

**English** | [中文](README.zh-CN.md) | [日本語](README.ja.md)

Offline lightweight singing synthesizer & Pro DAW Studio — lyrics / parameters / singers as managed data-blocks,
lyric-driven formant targets, zero pretraining, UTAU voicebank support, **C11/AVX2 native engine**, and **.NET 9 plugin ecosystem**.

> Forked from [cc-shortwave/vocalb1-v1](https://github.com/cc-shortwave/vocalb1-v1) and actively evolved under **GNU GPL-3.0** (upstream MIT attribution preserved in [NOTICE.md](NOTICE.md)).

---

## Highlights

- **VB.NET Pro DAW Studio (`VocalB1.App`)** — Borderless modern DAW shell with Dark & Light themes, customizable accent/layout appearance, smooth animations, collapsible card-based sidebars, piano roll, formant & spatial X-Y-Z trajectory editors
- **Dual-Engine Architecture (C11/AVX2 + Python)** — `native/vocalb1_native` provides a fast, zero-Python C11/AVX2 synthesis & WAV analysis DLL (`vocalb1_native.dll`), switchable with the Python DSP backend
- **Three Data-Block Libraries** — **Lyrics** (complete scores & F1~F7 formant targets), **Parameters** (Blender-style node graph), and **Singers** (voicebank + lyric + parameter + overlay graph), with reference counts, fake users, and orphan purge
- **Plugin Ecosystem (`VocalB1.PluginSdk`)** — Official (`VocalB1.Plugin.OfficialPack`) and community plugins (`plugins/community/`) supporting score processors, custom parameter nodes, stereo audio effects, virtual instruments, workspace views, and **UTAU `.ust` / Standard MIDI `.mid` / `.vbn.json`** import & export
- **Zero Pretraining & 100% Offline** — Pure signal processing; no model weights, no GPU, and nothing leaves your machine
- **UTAU 単独音 Voicebanks** — 142 basic kana with in-memory formant/F0/aperiodicity decomposition

---

## Repository Layout

```text
.
├── native/vocalb1_native/    # C11 / AVX2 native DSP & synthesis DLL
├── ui/
│   ├── VocalB1.UI.sln        # .NET 9 solution (VB.NET Studio + C# Core/Engine/PluginSdk)
│   ├── src/
│   │   ├── VocalB1.App/      # VB.NET Pro DAW desktop application
│   │   ├── VocalB1.Core/     # Data-block models, pitch math, spatial solver, node graph
│   │   ├── VocalB1.Engine/   # Native C11 & Python switchable render engine
│   │   ├── VocalB1.PluginSdk/# Public plugin contracts (.NET 9)
│   │   └── VocalB1.PluginHost# Plugin loader & lifecycle manager
│   ├── plugins/              # Official plugin pack source
│   └── tests/                # VocalB1.SelfTest & VocalB1.StartupTest
├── plugins/                  # Official & community plugin packages & templates
├── scripts/                  # Native build, release packaging & shortcut scripts
├── vocal_lib/                # Python F0, formant, breath, and glottal models
├── languages/                # UI language packs (en / ja / zh)
└── voicebank/                # Place UTAU voicebanks here (none bundled)
```

---

## Build & Quick Start (Windows x64)

### Prerequisites

- Windows 10 / 11 (x64)
- [.NET 9.0 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)
- MSVC (Visual Studio C++ tools) or `gcc` / `clang` (for `vocalb1_native.dll`)
- Optional: Python 3.10+ (`pip install -r requirements.txt`) if using the Python synthesis backend

### Build & Run

```powershell
# 1. Build the C11/AVX2 native engine DLL
.\scripts\build-native.ps1 -Configuration Release

# 2. Build the .NET 9 UI, plugins, and tests
dotnet build ui\VocalB1.UI.sln -c Release

# 3. Run the self-test suite
dotnet run --project ui\tests\VocalB1.SelfTest\VocalB1.SelfTest.csproj -c Release

# 4. Launch VocalB1 Studio
dotnet run --project ui\src\VocalB1.App\VocalB1.App.vbproj -c Release
```

### Add a Voicebank

Drag and drop a UTAU **単独音** voicebank folder (containing `.wav` samples and `icon.jpg`) onto the VocalB1 Studio window, or place it under `voicebank/<name>/`. See [voicebank/README.md](voicebank/README.md).

---

## Plugin Development & Interoperability

See [plugins/README.md](plugins/README.md) and the community starter template in [plugins/community/](plugins/community/) to build your own VB.NET or C# plugins.

The built-in `VocalB1.Plugin.OfficialPack` supports importing and exporting:
- **UTAU Sequence (`.ust`)**
- **Standard MIDI File (`.mid`)**
- **VocalB1 Note Sheet (`.vbn.json`)**

---

## License

This project is licensed under the **GNU General Public License v3.0** — see [LICENSE](LICENSE).
Upstream copyright notices are preserved in [NOTICE.md](NOTICE.md).
