// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Core;
using Ellen.Launcher.Service.Game.FileSystem;
using Ellen.Launcher.Service.Game.Scheme;
using Ellen.Launcher.Web.Hoyolab.HoyoPlay.Connect.Branch;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using static Ellen.Launcher.Service.Game.GameConstants;

namespace Ellen.Launcher.Service.Game.Package;

public sealed class PackageConverterContext
{
    private readonly AsyncKeyedLock<string> chunkLocks = new();

    public PackageConverterContext(LaunchScheme currentScheme, LaunchScheme targetScheme, IGameFileSystem fileSystem)
    {
        CurrentScheme = currentScheme;
        TargetScheme = targetScheme;
        GameFileSystem = fileSystem;

        ParallelOptions = new() { MaxDegreeOfParallelism = Environment.ProcessorCount, };

        ServerCacheFolder = EllenRuntime.GetDataServerCacheDirectory();
        ServerCacheChunksFolder = Path.Combine(ServerCacheFolder, "Chunks");

        string serverCacheOversea = Path.Combine(ServerCacheFolder, "Oversea");
        string serverCacheChinese = Path.Combine(ServerCacheFolder, "Chinese");

        (ServerCacheBackupFolder, ServerCacheTargetFolder) = targetScheme.IsOversea
            ? (serverCacheChinese, serverCacheOversea)
            : (serverCacheOversea, serverCacheChinese);

        (FromDataFolderName, ToDataFolderName) = targetScheme.IsOversea
            ? (YuanShenData, GenshinImpactData)
            : (GenshinImpactData, YuanShenData);

        FromDataFolder = Path.Combine(fileSystem.GameDirectory, FromDataFolderName);
        ToDataFolder = Path.Combine(fileSystem.GameDirectory, ToDataFolderName);
    }

    public ParallelOptions ParallelOptions { get; }

    public string ServerCacheFolder { get; }

    public string ServerCacheChunksFolder { get; }

    public ConcurrentDictionary<string, Void> DuplicatedChunkNames { get; } = [];

    public string ServerCacheBackupFolder { get; }

    public string ServerCacheTargetFolder { get; }

    public string FromDataFolderName { get; }

    public string ToDataFolderName { get; }

    public string FromDataFolder { get; }

    public string ToDataFolder { get; }

    public LaunchScheme CurrentScheme { get; }

    public LaunchScheme TargetScheme { get; }

    public IGameFileSystem GameFileSystem { get; }

    public required HttpClient HttpClient { get; init; }

    public required IProgress<PackageConvertStatus> Progress { get; init; }

    /// <summary>
    /// 可选取消令牌；目前启动流程不提供用户级取消，保留给后续调用方传入。
    /// </summary>
    public CancellationToken Token { get; init; }

    public BranchWrapper? CurrentBranch { get; init; }

    public BranchWrapper? TargetBranch { get; init; }

    public string GetServerCacheBackupFilePath(string filePath)
    {
        return Path.Combine(ServerCacheBackupFolder, filePath);
    }

    public string GetServerCacheTargetFilePath(string filePath)
    {
        return Path.Combine(ServerCacheTargetFolder, filePath);
    }

    public string GetGameFolderFilePath(string filePath)
    {
        return Path.Combine(GameFileSystem.GameDirectory, filePath);
    }

    [SuppressMessage("", "SH003")]
    public Task<AsyncKeyedLock<string>.Releaser> ExclusiveProcessChunkAsync(string chunkName, CancellationToken token = default)
    {
        return chunkLocks.LockAsync(chunkName);
    }
}