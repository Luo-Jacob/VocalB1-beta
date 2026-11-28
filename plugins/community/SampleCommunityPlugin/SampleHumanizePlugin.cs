using VocalB1.PluginSdk;

namespace SampleCommunityPlugin;

/// <summary>
/// Minimal C# community plugin starter template for VocalB1.
/// </summary>
public sealed class SampleHumanizePlugin : IScoreProcessorPlugin
{
    public string Id => "community.sample.humanize";
    public string Name => "社区示例：人声自然化工具";
    public string Version => "1.0.0";
    public string Author => "Community";
    public string Description => "为当前歌词音符批量微调气声与起音过渡，演示 IScoreProcessorPlugin 用法。";
    public PluginOrigin Origin => PluginOrigin.Community;

    public void Initialize(IPluginHostContext host)
    {
        host.Log("info", "SampleHumanizePlugin 已加载。");
    }

    public void Shutdown()
    {
    }

    public IReadOnlyList<ScoreActionDescriptor> GetScoreActions() =>
    [
        new ScoreActionDescriptor
        {
            Id = "soften_breath",
            Title = "长音自然气声增强",
            Category = "社区示例插件",
            Description = "将长度 >= 1.5 拍的音符气声增益温和提升至 0.25，过渡时间设为 0.15 拍。"
        }
    ];

    public void ExecuteScoreAction(string actionId, IPluginHostContext host)
    {
        if (actionId != "soften_breath" || host.SelectedLyric is null)
            return;

        var lyricId = host.SelectedLyric.Id;
        host.CommitProjectEdit("社区示例：长音自然气声增强", project =>
        {
            var lyric = project.FindLyric(lyricId);
            if (lyric is null) return;

            foreach (var seg in lyric.Segments)
            {
                if (seg.BeatEnd - seg.BeatStart >= 1.5)
                {
                    seg.BreathyThr = Math.Max(seg.BreathyThr ?? 0.0, 0.25);
                    seg.Transition = Math.Max(seg.Transition, 0.15);
                }
            }
        });
    }
}
