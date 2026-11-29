using System.Globalization;
using System.Text;
using VocalB1.Core.Models;

namespace VocalB1.Core.Serialization;

/// <summary>
/// Exports timed lyric lines from a <see cref="LyricDocument"/> as standard LRC or SRT subtitle files.
/// </summary>
public static class SubtitleExporter
{
    public sealed record TimedLine(double StartSec, double EndSec, string Text);

    public static List<TimedLine> BuildTimedLines(LyricDocument lyric, double bpm, double lineGapSeconds = 0.85)
    {
        var lines = new List<TimedLine>();
        if (lyric is null || lyric.Segments.Count == 0)
            return lines;

        var secPerBeat = 60.0 / Math.Max(1.0, bpm);
        var ordered = lyric.Segments.OrderBy(s => s.BeatStart).ToList();

        double curStart = 0.0;
        double curEnd = 0.0;
        var tokens = new List<string>();

        void Flush()
        {
            if (tokens.Count == 0)
                return;
            var text = string.Join(" ", tokens).Trim();
            if (!string.IsNullOrEmpty(text))
                lines.Add(new TimedLine(curStart, Math.Max(curStart + 0.1, curEnd), text));
            tokens.Clear();
        }

        foreach (var seg in ordered)
        {
            var startSec = Math.Max(0.0, (seg.BeatStart - 1.0) * secPerBeat);
            var endSec = Math.Max(startSec + 0.05, (seg.BeatEnd - 1.0) * secPerBeat);
            var token = (seg.Lyric ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(token) || token == "(空)")
                continue;

            if (tokens.Count == 0)
            {
                curStart = startSec;
                curEnd = endSec;
                tokens.Add(token);
            }
            else if (startSec - curEnd > lineGapSeconds || tokens.Count >= 16)
            {
                Flush();
                curStart = startSec;
                curEnd = endSec;
                tokens.Add(token);
            }
            else
            {
                curEnd = Math.Max(curEnd, endSec);
                tokens.Add(token);
            }
        }

        Flush();
        return lines;
    }

    public static string ToLrc(LyricDocument lyric, double bpm)
    {
        var lines = BuildTimedLines(lyric, bpm);
        var sb = new StringBuilder();
        sb.AppendLine($"[ti:{lyric.Name}]");
        sb.AppendLine("[re:VocalB1-beta]");
        foreach (var line in lines)
        {
            var totalCs = Math.Max(0, (int)Math.Round(line.StartSec * 100.0));
            var minutes = totalCs / 6000;
            var seconds = (totalCs % 6000) / 100;
            var centis = totalCs % 100;
            sb.Append('[')
              .Append(minutes.ToString("00", CultureInfo.InvariantCulture)).Append(':')
              .Append(seconds.ToString("00", CultureInfo.InvariantCulture)).Append('.')
              .Append(centis.ToString("00", CultureInfo.InvariantCulture)).Append(']')
              .AppendLine(line.Text);
        }
        return sb.ToString();
    }

    public static string ToSrt(LyricDocument lyric, double bpm)
    {
        var lines = BuildTimedLines(lyric, bpm);
        var sb = new StringBuilder();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            sb.AppendLine((i + 1).ToString(CultureInfo.InvariantCulture));
            sb.Append(FormatSrtTime(line.StartSec))
              .Append(" --> ")
              .AppendLine(FormatSrtTime(line.EndSec));
            sb.AppendLine(line.Text);
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static string FormatSrtTime(double seconds)
    {
        var totalMs = Math.Max(0, (long)Math.Round(seconds * 1000.0));
        var hours = totalMs / 3_600_000;
        var mins = (totalMs % 3_600_000) / 60_000;
        var secs = (totalMs % 60_000) / 1000;
        var ms = totalMs % 1000;
        return string.Create(CultureInfo.InvariantCulture, $"{hours:00}:{mins:00}:{secs:00},{ms:000}");
    }
}
