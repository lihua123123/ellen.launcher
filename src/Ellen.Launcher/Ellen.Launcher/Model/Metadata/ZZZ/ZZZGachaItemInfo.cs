// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Model.Intrinsic;

namespace Ellen.Launcher.Model.Metadata.ZZZ;

/// <summary>
/// 绝区零调频物品元数据（图标、名称、稀有度、类型）。
/// 数据由 <c>tools/ZZZGachaInfoGen/generate.py</c> 从 Starward 公共元数据镜像生成，
/// 随应用发布为 <c>Resource/Metadata/ZZZ/GachaItem.json</c>，运行期不发起元数据请求。
/// </summary>
public sealed class ZZZGachaItemInfo
{
    [JsonPropertyName("id")]
    public uint Id { get; init; }

    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// 图标地址。图片本体不随包发布，由 <c>CachedImage</c> 运行期下载并缓存。
    /// </summary>
    [JsonPropertyName("icon")]
    public string Icon { get; init; } = string.Empty;

    /// <summary>
    /// 绝区零稀有度：4 = S，3 = A，2 = B
    /// </summary>
    [JsonPropertyName("rarity")]
    public int Rarity { get; init; }

    /// <summary>
    /// <c>agent</c> / <c>wengine</c> / <c>bangboo</c>
    /// </summary>
    [JsonPropertyName("type")]
    public string Type { get; init; } = string.Empty;

    [JsonIgnore]
    public QualityType Quality
    {
        get => Rarity switch
        {
            4 => QualityType.QUALITY_ORANGE,
            3 => QualityType.QUALITY_PURPLE,
            2 => QualityType.QUALITY_BLUE,
            _ => QualityType.QUALITY_NONE,
        };
    }

    [JsonIgnore]
    public Uri? IconUri => string.IsNullOrEmpty(Icon) ? null : Icon.ToUri();

    [JsonIgnore]
    public bool IsAgent => Type is "agent";

    [JsonIgnore]
    public bool IsBangboo => Type is "bangboo";

    /// <summary>
    /// 绝区零代理人头像的官方静态地址格式（按角色 id 可直接访问，不依赖随包元数据）。
    /// </summary>
    private const string AgentAvatarIconUrlFormat = "https://act-webstatic.mihoyo.com/game_record/zzzv2/role_square_avatar/role_square_avatar_{0}.png";

    /// <summary>
    /// 代理人 id 段（1000–1999）。音擎为 12xxx/13xxx、邦布为 54xxx。
    /// </summary>
    public static bool IsAgentId(uint itemId) => itemId is >= 1000 and < 2000;

    public static Uri? AgentIconUriFor(uint itemId)
    {
        return IsAgentId(itemId)
            ? new Uri(string.Format(System.Globalization.CultureInfo.InvariantCulture, AgentAvatarIconUrlFormat, itemId))
            : null;
    }

    /// <summary>
    /// 解析图标：优先随包/远程元数据；元数据滞后（新版本刚上线）的代理人用官方头像地址兜底。
    /// 音擎 / 邦布的图标 hash 无法推断，保持返回 null，由调用方退回占位图。
    /// </summary>
    public static Uri? ResolveIconUri(uint itemId, ZZZGachaItemInfo? info)
    {
        return info?.IconUri ?? AgentIconUriFor(itemId);
    }
}

/// <summary>
/// <c>Resource/Metadata/ZZZ/GachaItem.json</c> 的根节点。
/// </summary>
public sealed class ZZZGachaItemInfoDataset
{
    [JsonPropertyName("source")]
    public string Source { get; init; } = string.Empty;

    [JsonPropertyName("game")]
    public string Game { get; init; } = string.Empty;

    [JsonPropertyName("lang")]
    public string Lang { get; init; } = string.Empty;

    [JsonPropertyName("items")]
    public List<ZZZGachaItemInfo> Items { get; init; } = [];
}
