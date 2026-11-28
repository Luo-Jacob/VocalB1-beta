# VocalB1-beta

[English](README.md) | [中文](README.zh-CN.md) | **日本語**

オフライン軽量歌声合成エンジン＆ Pro DAW デスクトップスタジオ — 歌詞／パラメータ／歌手の3ライブラリをデータブロックとして管理し、
事前学習ゼロで UTAU 音源、**C11/AVX2 ネイティブエンジン**、**.NET 9 プラグインエコシステム**に対応します。

> [cc-shortwave/vocalb1-v1](https://github.com/cc-shortwave/vocalb1-v1) からフォークし、**GNU GPL-3.0** ライセンスの下で開発を継続しています（上流の MIT 著作権表示は [NOTICE.md](NOTICE.md) に保持されています）。

---

## 主な特長

- **VB.NET Pro DAW UI（`VocalB1.App`）** — ダーク／ライト両テーマと外観カスタマイズ、滑らかなアニメーション、折りたたみ可能なカード型サイドバー、ピアノロール、フォルマント・X-Y-Z 空間軌道エディタを搭載
- **デュアルエンジン（C11/AVX2 ネイティブ + Python）** — `native/vocalb1_native` による Python 不要の高速 C11/AVX2 合成・WAV 解析 DLL（`vocalb1_native.dll`）と Python バックエンドを切り替え可能
- **3ライブラリのデータブロック管理** — **歌詞**（楽譜・F1~F7 フォルマント目標）、**パラメータ**（Blender 風ノードグラフ）、**歌手**（音源＋歌詞＋パラメータ＋オーバーレイグラフ）
- **プラグイン機構（`VocalB1.PluginSdk`）** — 公式パック（`VocalB1.Plugin.OfficialPack`）およびコミュニティプラグイン（`plugins/community/`）に対応し、楽譜一括処理、カスタムノード、オーディオエフェクト、仮想楽器、**UTAU `.ust` / 標準 MIDI `.mid` / `.vbn.json`** 入出力をサポート
- **事前学習ゼロ・完全オフライン** — 純粋な信号処理のみで動作し、GPU もモデル重みも不要です
- **UTAU 単独音 音源対応** — 基本仮名 142 音のメモリ上リアルタイム分解

---

## ビルドと起動（Windows x64）

```powershell
# 1. C11/AVX2 ネイティブエンジン DLL をビルド
.\scripts\build-native.ps1 -Configuration Release

# 2. .NET 9 UI・プラグイン・テストをビルド
dotnet build ui\VocalB1.UI.sln -c Release

# 3. セルフテストを実行
dotnet run --project ui\tests\VocalB1.SelfTest\VocalB1.SelfTest.csproj -c Release

# 4. VocalB1 Studio を起動
dotnet run --project ui\src\VocalB1.App\VocalB1.App.vbproj -c Release
```

---

## ライセンス

本プロジェクトは **GNU General Public License v3.0** の下で公開されています（[LICENSE](LICENSE)）。
上流の MIT 著作権表示は [NOTICE.md](NOTICE.md) をご参照ください。
