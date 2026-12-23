// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Ellen.Launcher.Service.Game.QuickLaunch;

/// <summary>
/// 绝区零国服官服 ↔ B服 的渠道叠加层转换（纯文件操作，不依赖 WinUI）。
/// B服 = 国服资源 + PCGameSDK.dll + sdk_pkg_version + BLPlatform64 登录窗；
/// 进入 B服 叠加并改 config.ini，离开 B服 删除叠加文件并恢复官方 config.ini 字段。
/// </summary>
public static class ZzzBilibiliChannelConverter
{
    public const string ManifestFileName = "BilibiliOverlay.json";
    private const string ZzzDataFolder = "ZenlessZoneZero_Data";
    private const string ZzzSdkRelativePath = @"ZenlessZoneZero_Data\Plugins\x86_64\PCGameSDK.dll";
    private const string ZzzPlatformRelativePath = @"ZenlessZoneZero_Data\Plugins\x86_64\BLPlatform64\PCGamePlatform.exe";
    private const string ZzzPlatformDirRelativePath = @"ZenlessZoneZero_Data\Plugins\x86_64\BLPlatform64";
    private const string MarkerFileName = ".ready";
    private const string OfficialSnapshotFileName = "official-config.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public static string GetPcGameSdkPath(string gameDirectory)
    {
        return Path.Combine(gameDirectory, ZzzSdkRelativePath);
    }

    public static string GetPlatformPath(string gameDirectory)
    {
        return Path.Combine(gameDirectory, ZzzPlatformRelativePath);
    }

    public static bool IsConverted(string gameDirectory, GameServerType target)
    {
        string configPath = Path.Combine(gameDirectory, "config.ini");
        Dictionary<string, string> ini = GameChannelConfig.ReadGeneral(configPath);
        ini.TryGetValue("channel", out string? channel);
        bool hasSdk = File.Exists(GetPcGameSdkPath(gameDirectory));
        bool hasPlatform = File.Exists(GetPlatformPath(gameDirectory));
        bool hasSdkVersion = File.Exists(Path.Combine(gameDirectory, "sdk_pkg_version"));

        if (target is GameServerType.Bilibili)
        {
            return channel == "14" && hasSdk && hasPlatform && hasSdkVersion;
        }

        return channel == "1" && !hasSdk && !hasPlatform && !hasSdkVersion;
    }

    public static void Convert(
        string gameDirectory,
        GameServerType target,
        string resourceDirectory,
        string cacheRoot,
        Action<string, double?>? report = null,
        CancellationToken token = default)
    {
        ZzzOverlayManifest manifest = LoadManifest(resourceDirectory);
        string configPath = Path.Combine(gameDirectory, "config.ini");
        string snapshotPath = Path.Combine(Path.GetDirectoryName(cacheRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? cacheRoot, OfficialSnapshotFileName);

        if (target is GameServerType.Bilibili)
        {
            report?.Invoke("正在准备绝区零 B服渠道组件…", 0);
            EnsureExtracted(manifest, resourceDirectory, cacheRoot, report, token);
            ApplyBilibiliOverlay(cacheRoot, gameDirectory, manifest, report, token);

            Dictionary<string, string> existing = GameChannelConfig.ReadGeneral(configPath);
            bool isOfficial = !existing.TryGetValue("channel", out string? channel) || channel != "14";
            if (isOfficial)
            {
                GameChannelConfig.SaveOfficialSnapshotIfOfficial(configPath, snapshotPath, true);
            }

            Dictionary<string, string> ini = manifest.ToBilibili.Ini;
            GameChannelConfig.Patch(configPath, new Dictionary<string, string?>
            {
                ["channel"] = ini.GetValueOrDefault("channel", "14"),
                ["sub_channel"] = ini.GetValueOrDefault("sub_channel", "0"),
                ["cps"] = ini.GetValueOrDefault("cps", "zzz_bilibili_pc"),
                ["uapc"] = ini.GetValueOrDefault("uapc", "{\"hyp\":{\"uapc\":\"\"},\"nap_cn\":{\"uapc\":\"\"}}"),
            });
            return;
        }

        report?.Invoke("正在清理绝区零 B服渠道组件…", 20);
        CleanupBilibiliOverlay(gameDirectory, manifest, report, token);

        Dictionary<string, string> restored = GameChannelConfig.LoadOfficialWithDefaults(snapshotPath, new Dictionary<string, string>
        {
            ["channel"] = "1",
            ["sub_channel"] = "1",
            ["cps"] = "hyp_mihoyo",
        });
        GameChannelConfig.Patch(configPath, new Dictionary<string, string?>
        {
            ["channel"] = restored["channel"],
            ["sub_channel"] = restored["sub_channel"],
            ["cps"] = restored["cps"],
            ["uapc"] = null,
        });
    }

    private static ZzzOverlayManifest LoadManifest(string resourceDirectory)
    {
        string path = Path.Combine(resourceDirectory, ManifestFileName);
        if (!File.Exists(path))
        {
            throw new InvalidOperationException($"缺少绝区零 B服叠加层清单：{path}");
        }

        ZzzOverlayManifest? manifest = JsonSerializer.Deserialize<ZzzOverlayManifest>(File.ReadAllText(path, Encoding.UTF8), JsonOptions);
        if (manifest is null || manifest.ToBilibili.Files.Length == 0)
        {
            throw new InvalidOperationException("绝区零 B服叠加层清单为空");
        }

        return manifest;
    }

    private static void EnsureExtracted(
        ZzzOverlayManifest manifest,
        string resourceDirectory,
        string cacheRoot,
        Action<string, double?>? report,
        CancellationToken token)
    {
        string zipPath = Path.Combine(resourceDirectory, manifest.OverlayZip);
        if (!File.Exists(zipPath))
        {
            throw new InvalidOperationException($"缺少绝区零 B服渠道组件包：{zipPath}");
        }

        string markerPath = Path.Combine(cacheRoot, MarkerFileName);
        if (File.Exists(markerPath)
            && File.ReadAllText(markerPath, Encoding.UTF8).Trim() == manifest.OverlayZipSha256
            && manifest.ToBilibili.Files.All(f => File.Exists(GetSafeCombinedPath(cacheRoot, f.Target))))
        {
            return;
        }

        report?.Invoke("正在校验绝区零 B服渠道组件包…", 5);
        string zipHash = HashFileHex(zipPath);
        if (!zipHash.Equals(manifest.OverlayZipSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("绝区零 B服渠道组件包校验失败（SHA-256 不一致）");
        }

        if (Directory.Exists(cacheRoot))
        {
            try
            {
                Directory.Delete(cacheRoot, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                /* 删除旧缓存失败时直接覆盖写入，稍后逐文件校验 */
            }
        }

        Directory.CreateDirectory(cacheRoot);
        using ZipArchive archive = ZipFile.OpenRead(zipPath);
        int index = 0;
        foreach (ZzzOverlayFile file in manifest.ToBilibili.Files)
        {
            token.ThrowIfCancellationRequested();
            index++;
            report?.Invoke($"正在解压渠道组件 {index}/{manifest.ToBilibili.Files.Length}…", 10 + 40.0 * index / manifest.ToBilibili.Files.Length);

            string wanted = file.Archive.Replace('\\', '/');
            ZipArchiveEntry? entry = archive.Entries.FirstOrDefault(e =>
                e.FullName.Replace('\\', '/').Equals(wanted, StringComparison.OrdinalIgnoreCase));
            if (entry is null)
            {
                throw new InvalidOperationException($"渠道组件包缺少条目：{file.Archive}");
            }
            string targetPath = GetSafeCombinedPath(cacheRoot, file.Target);
            string? targetDir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(targetDir))
            {
                Directory.CreateDirectory(targetDir);
            }

            using (Stream input = entry.Open())
            using (FileStream output = File.Create(targetPath))
            {
                input.CopyTo(output);
            }

            if (new FileInfo(targetPath).Length != file.Length
                || !HashFileHex(targetPath).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"渠道组件条目校验失败：{file.Target}");
            }
        }

        File.WriteAllText(markerPath, manifest.OverlayZipSha256, new UTF8Encoding(false));
    }

    private static void ApplyBilibiliOverlay(
        string cacheRoot,
        string gameDirectory,
        ZzzOverlayManifest manifest,
        Action<string, double?>? report,
        CancellationToken token)
    {
        int index = 0;
        foreach (ZzzOverlayFile file in manifest.ToBilibili.Files)
        {
            token.ThrowIfCancellationRequested();
            index++;
            report?.Invoke($"正在安装渠道组件 {index}/{manifest.ToBilibili.Files.Length}…", 60 + 35.0 * index / manifest.ToBilibili.Files.Length);

            string sourcePath = GetSafeCombinedPath(cacheRoot, file.Target);
            string targetPath = GetSafeCombinedPath(gameDirectory, file.Target);
            string? targetDir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(targetDir))
            {
                Directory.CreateDirectory(targetDir);
            }

            File.Copy(sourcePath, targetPath, true);
        }
    }

    private static void CleanupBilibiliOverlay(
        string gameDirectory,
        ZzzOverlayManifest manifest,
        Action<string, double?>? report,
        CancellationToken token)
    {
        ZzzOverlayFile[] files = manifest.ToBilibili.Files;
        int index = 0;
        foreach (ZzzOverlayFile file in files)
        {
            token.ThrowIfCancellationRequested();
            index++;
            report?.Invoke($"正在清理渠道组件 {index}/{files.Length}…", 20 + 50.0 * index / files.Length);
            string targetPath = GetSafeCombinedPath(gameDirectory, file.Target);
            if (File.Exists(targetPath))
            {
                File.Delete(targetPath);
            }
        }

        DeleteEmptyDirectories(GetSafeCombinedPath(gameDirectory, ZzzPlatformDirRelativePath));
    }

    private static void DeleteEmptyDirectories(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        try
        {
            foreach (string sub in Directory.GetDirectories(directory))
            {
                DeleteEmptyDirectories(sub);
            }

            if (!Directory.EnumerateFileSystemEntries(directory).Any())
            {
                Directory.Delete(directory);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            /* 清理空目录失败不影响启动；下次转换还会再清 */
        }
    }

    public static string GetSafeCombinedPath(string root, string relative)
    {
        string normalizedRoot = Path.GetFullPath(root);
        string rootWithSeparator = normalizedRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string combined = Path.GetFullPath(Path.Combine(normalizedRoot, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!combined.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"非法的渠道文件路径：{relative}");
        }

        return combined;
    }

    public static string HashFileHex(string path)
    {
        using FileStream stream = File.OpenRead(path);
        using SHA256 sha = SHA256.Create();
        return System.Convert.ToHexString(sha.ComputeHash(stream));
    }

    private sealed class ZzzOverlayManifest
    {
        public string OverlayZip { get; set; } = string.Empty;

        public string OverlayZipSha256 { get; set; } = string.Empty;

        public ZzzOverlayDirection ToBilibili { get; set; } = new();
    }

    private sealed class ZzzOverlayDirection
    {
        public ZzzOverlayFile[] Files { get; set; } = [];

        public Dictionary<string, string> Ini { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class ZzzOverlayFile
    {
        public string Archive { get; set; } = string.Empty;

        public string Target { get; set; } = string.Empty;

        public long Length { get; set; }

        public string Sha256 { get; set; } = string.Empty;
    }
}
