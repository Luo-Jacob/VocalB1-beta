using System.Globalization;
using System.Text;

namespace VocalB1.Core.Models;

/// <summary>Parsed entry from a UTAU <c>oto.ini</c> voicebank timing configuration.</summary>
public sealed class OtoEntry
{
    public string FileName { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public string Alias { get; set; } = string.Empty;
    public double OffsetMs { get; set; }
    public double ConsonantMs { get; set; }
    public double CutoffMs { get; set; }
    public double PreutteranceMs { get; set; }
    public double OverlapMs { get; set; }
}

/// <summary>Parses standard UTAU <c>oto.ini</c> files (UTF-8, Shift-JIS, or GBK).</summary>
public static class OtoIniParser
{
    public static List<OtoEntry> ParseFile(string otoIniPath)
    {
        if (string.IsNullOrWhiteSpace(otoIniPath) || !File.Exists(otoIniPath))
            return [];

        var dir = Path.GetDirectoryName(otoIniPath) ?? string.Empty;
        var text = ReadTextAutoEncoding(otoIniPath);
        return ParseText(text, dir);
    }

    public static List<OtoEntry> ParseText(string text, string baseDirectory)
    {
        var results = new List<OtoEntry>();
        if (string.IsNullOrWhiteSpace(text))
            return results;

        var lines = text.Split(["\r\n", "\n", "\r"], StringSplitOptions.RemoveEmptyEntries);
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';'))
                continue;

            var eqIdx = line.IndexOf('=');
            if (eqIdx <= 0)
                continue;

            var fileName = line[..eqIdx].Trim();
            var rest = line[(eqIdx + 1)..];
            var parts = rest.Split(',');
            if (parts.Length < 6)
                continue;

            var alias = parts[0].Trim();
            if (string.IsNullOrEmpty(alias))
                alias = Path.GetFileNameWithoutExtension(fileName);

            _ = double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var offsetMs);
            _ = double.TryParse(parts[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var consonantMs);
            _ = double.TryParse(parts[3].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var cutoffMs);
            _ = double.TryParse(parts[4].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var preMs);
            _ = double.TryParse(parts[5].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var overlapMs);

            var fullPath = string.IsNullOrWhiteSpace(baseDirectory)
                ? fileName
                : Path.Combine(baseDirectory, fileName);

            results.Add(new OtoEntry
            {
                FileName = fileName,
                FullPath = fullPath,
                Alias = alias,
                OffsetMs = offsetMs,
                ConsonantMs = consonantMs,
                CutoffMs = cutoffMs,
                PreutteranceMs = preMs,
                OverlapMs = overlapMs,
            });
        }

        return results;
    }

    public static void SaveFile(string otoIniPath, IEnumerable<OtoEntry> entries)
    {
        var dir = Path.GetDirectoryName(otoIniPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        var sb = new StringBuilder();
        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.FileName))
                continue;
            var fileName = entry.FileName.Trim();
            var alias = (entry.Alias ?? string.Empty).Trim();
            sb.Append(fileName).Append('=')
              .Append(alias).Append(',')
              .Append(entry.OffsetMs.ToString("0.##", CultureInfo.InvariantCulture)).Append(',')
              .Append(entry.ConsonantMs.ToString("0.##", CultureInfo.InvariantCulture)).Append(',')
              .Append(entry.CutoffMs.ToString("0.##", CultureInfo.InvariantCulture)).Append(',')
              .Append(entry.PreutteranceMs.ToString("0.##", CultureInfo.InvariantCulture)).Append(',')
              .Append(entry.OverlapMs.ToString("0.##", CultureInfo.InvariantCulture))
              .AppendLine();
        }

        File.WriteAllText(otoIniPath, sb.ToString(), new UTF8Encoding(false));
    }

    public static List<string> FindOtoFiles(string voicebankRoot)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(voicebankRoot) || !Directory.Exists(voicebankRoot))
            return list;

        var rootOto = Path.Combine(voicebankRoot, "oto.ini");
        if (File.Exists(rootOto))
            list.Add(rootOto);

        foreach (var subDir in Directory.GetDirectories(voicebankRoot))
        {
            var subOto = Path.Combine(subDir, "oto.ini");
            if (File.Exists(subOto))
                list.Add(subOto);
        }

        return list;
    }

    private static string ReadTextAutoEncoding(string filePath)
    {
        var raw = File.ReadAllBytes(filePath);
        try
        {
            return new UTF8Encoding(false, true).GetString(raw);
        }
        catch
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(932).GetString(raw);
        }
    }
}
