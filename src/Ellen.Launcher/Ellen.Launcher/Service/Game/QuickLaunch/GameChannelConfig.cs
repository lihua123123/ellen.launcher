// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using System.IO;
using System.Text;
using System.Text.Json;

namespace Ellen.Launcher.Service.Game.QuickLaunch;

/// <summary>
/// 游戏目录 config.ini 的渠道字段读写（保留其他段落与键，不整文件重写）。
/// 纯 System.IO 实现，便于脱离 WinUI 做独立验证。
/// </summary>
public static class GameChannelConfig
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    public static Dictionary<string, string> ReadGeneral(string path)
    {
        Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path))
        {
            return values;
        }

        string section = string.Empty;
        foreach (string raw in File.ReadLines(path))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] is ';' or '#')
            {
                continue;
            }

            if (line[0] is '[' && line[^1] is ']')
            {
                section = line[1..^1].Trim();
                continue;
            }

            if (section.Equals("General", StringComparison.OrdinalIgnoreCase))
            {
                int eq = line.IndexOf('=');
                if (eq > 0)
                {
                    values[line[..eq].Trim()] = line[(eq + 1)..].Trim();
                }
            }
        }

        return values;
    }

    public static void Patch(string configPath, IReadOnlyDictionary<string, string?> updates)
    {
        List<string> lines = File.Exists(configPath)
            ? File.ReadAllLines(configPath).ToList()
            : ["[General]"];

        int sectionStart = -1;
        int sectionEnd = lines.Count;
        for (int i = 0; i < lines.Count; i++)
        {
            string trimmed = lines[i].Trim();
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
            {
                if (sectionStart >= 0)
                {
                    sectionEnd = i;
                    break;
                }

                if (trimmed[1..^1].Trim().Equals("General", StringComparison.OrdinalIgnoreCase))
                {
                    sectionStart = i;
                }
            }
        }

        if (sectionStart < 0)
        {
            lines.Add("[General]");
            sectionStart = lines.Count - 1;
            sectionEnd = lines.Count;
        }

        foreach ((string key, string? value) in updates)
        {
            int found = -1;
            for (int i = sectionStart + 1; i < sectionEnd; i++)
            {
                string trimmed = lines[i].Trim();
                if (trimmed.Length == 0 || trimmed[0] is ';' or '#')
                {
                    continue;
                }

                int eq = trimmed.IndexOf('=');
                if (eq > 0 && trimmed[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    found = i;
                    break;
                }
            }

            if (value is null)
            {
                if (found >= 0)
                {
                    lines.RemoveAt(found);
                    sectionEnd--;
                }

                continue;
            }

            string newLine = $"{key}={value}";
            if (found >= 0)
            {
                lines[found] = newLine;
            }
            else
            {
                lines.Insert(sectionEnd, newLine);
                sectionEnd++;
            }
        }

        File.WriteAllLines(configPath, lines, new UTF8Encoding(false));
    }

    /// <summary>
    /// 只在当前是官服时保存官方渠道字段快照，供之后从 B服 切回官服时原样恢复。
    /// </summary>
    public static void SaveOfficialSnapshotIfOfficial(string configPath, string snapshotPath, bool isOfficial)
    {
        if (!isOfficial || File.Exists(snapshotPath))
        {
            return;
        }

        Dictionary<string, string> ini = ReadGeneral(configPath);
        Dictionary<string, string> snapshot = new(StringComparer.OrdinalIgnoreCase);
        foreach (string key in new[] { "channel", "sub_channel", "cps", "game_biz", "uapc" })
        {
            if (ini.TryGetValue(key, out string? value))
            {
                snapshot[key] = value;
            }
        }

        if (!snapshot.ContainsKey("channel") || !snapshot.ContainsKey("sub_channel"))
        {
            return;
        }

        string? dir = Path.GetDirectoryName(snapshotPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(snapshotPath, JsonSerializer.Serialize(snapshot, JsonOptions), new UTF8Encoding(false));
    }

    public static Dictionary<string, string> LoadOfficialWithDefaults(string snapshotPath, IReadOnlyDictionary<string, string> defaults)
    {
        Dictionary<string, string> restored = new(StringComparer.OrdinalIgnoreCase);
        foreach ((string key, string value) in defaults)
        {
            restored[key] = value;
        }

        try
        {
            if (File.Exists(snapshotPath))
            {
                Dictionary<string, string>? snapshot = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(snapshotPath, Encoding.UTF8));
                if (snapshot is not null)
                {
                    foreach ((string key, string value) in snapshot)
                    {
                        if (!string.IsNullOrEmpty(value))
                        {
                            restored[key] = value;
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            /* 快照损坏时退回官方默认值 */
        }

        return restored;
    }
}
