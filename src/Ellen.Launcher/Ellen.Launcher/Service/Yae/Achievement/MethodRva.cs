// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Ellen.Launcher.Service.Yae.Achievement;

public sealed class MethodRva
{
    // 配置来自服务端，字段随游戏版本增删；全部改为非必需，缺字段按 0 处理，
    // 避免服务端改一个键名就导致整个特征配置反序列化失败（表现为 fieldId 为 null）。
    [JsonPropertyName("doCmd")]
    public uint DoCmd { get; init; }

    [JsonPropertyName("updateNormalProp")]
    public uint UpdateNormalProperty { get; init; }

    [JsonPropertyName("newString")]
    public uint NewString { get; init; }

    [JsonPropertyName("findGameObject")]
    public uint FindGameObject { get; init; }

    [JsonPropertyName("eventSystemUpdate")]
    public uint EventSystemUpdate { get; init; }

    [JsonPropertyName("simulatePointerClick")]
    public uint SimulatePointerClick { get; init; }

    /// <summary>
    /// 7.3 起原生钩子改为 ToUInt16，服务端配置键也从 toInt32 改名为 toUInt16（仍占用第 7 个 RVA 槽位）。
    /// </summary>
    [JsonPropertyName("toUInt16")]
    public uint ToUInt16 { get; init; }

    /// <summary>
    /// 旧版服务端配置使用的 toInt32 键，与新键 toUInt16 同义，保留兼容。
    /// </summary>
    [JsonPropertyName("toInt32")]
    public uint LegacyToInt32 { get; init; }

    [JsonIgnore]
    public uint SlotToUInt16 => ToUInt16 is not 0 ? ToUInt16 : LegacyToInt32;

    [JsonPropertyName("tcpStatePtr")]
    public uint TcpStatePtr { get; init; }

    [JsonPropertyName("sharedInfoPtr")]
    public uint SharedInfoPtr { get; init; }

    [JsonPropertyName("decompress")]
    public uint Decompress { get; init; }
}