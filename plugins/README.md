# VocalB1 插件目录

VocalB1 支持加载 **官方插件** 与 **民间（社区）插件**（基于 .NET 9，可用 **VB.NET** 或 **C#** 编写）。

## 目录结构

```text
plugins/
├── official/                  # 官方插件目录（启动时自动扫描）
│   └── VocalB1.Plugin.OfficialPack/
│       ├── plugin.json
│       └── VocalB1.Plugin.OfficialPack.dll
└── community/                 # 民间/第三方插件目录（可在软件内“导入插件”或手动放入）
    └── <YourPlugin>/
        ├── plugin.json
        └── <YourPlugin>.dll
```

## 插件清单 `plugin.json` 示例

```json
{
  "id": "author.my_plugin",
  "name": "我的 VB.NET 插件",
  "version": "1.0.0",
  "author": "YourName",
  "description": "插件简介",
  "origin": "Community",
  "entryAssembly": "MyPlugin.dll",
  "entryType": "MyPlugin.MyPluginEntry",
  "minHostVersion": "2.1.0",
  "capabilities": ["ScoreProcessor", "AudioEffect", "VirtualInstrument", "WorkspaceView"]
}
```

## 可实现接口（引用 `VocalB1.Core` 与 `VocalB1.PluginSdk`）

- `IVocalPlugin`：插件基础元信息与初始化/卸载生命周期
- `IScoreProcessorPlugin`：乐谱 / 歌词 / 音高批处理（支持撤销/重做）
- `INodePlugin`：参数节点图自定义节点（逐帧求值）
- `IAudioEffectPlugin`：音频后处理效果器（作用于人声轨或总轨，含自定义 WPF 界面）
- `IInstrumentPlugin`：虚拟乐器轨（离线渲染立体声 PCM 与人声/BGM 混音，含自定义 WPF 界面）
- `IUiExtensionPlugin`：独立 WPF 工具窗口
- `IWorkspaceViewPlugin`：向主窗口工作区注入自定义选项卡/扩展 UI
- `IProjectImporterPlugin` / `IProjectExporterPlugin`：工程/歌词导入与导出格式扩展
