// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using System.Collections.Immutable;

namespace Ellen.Launcher.Web.Hoyolab.Takumi.GameRecord.ZZZ;

/// <summary>
/// 米游社绝区零抽卡记录（gacha_record）分页响应。
/// 与游戏内网页 authkey 接口（getGachaLog）相比：每页 20 条、带 has_more、按 end_id 游标翻页。
/// </summary>
public sealed class ZZZGachaRecordData
{
    [JsonPropertyName("gacha_item_list")]
    public ImmutableArray<ZZZGachaRecordItem> GachaItemList { get; set; } = [];

    [JsonPropertyName("has_more")]
    public bool HasMore { get; set; }
}

public sealed class ZZZGachaRecordItem
{
    [JsonPropertyName("id")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)]
    public long Id { get; set; }

    /// <summary>ITEM_TYPE_AVATAR / ITEM_TYPE_WEAPON / ITEM_TYPE_BANGBOO</summary>
    [JsonPropertyName("item_type")]
    public string ItemType { get; set; } = string.Empty;

    [JsonPropertyName("item_id")]
    public uint ItemId { get; set; }

    [JsonPropertyName("item_name")]
    public string ItemName { get; set; } = string.Empty;

    /// <summary>S / A / B</summary>
    [JsonPropertyName("rarity")]
    public string Rarity { get; set; } = string.Empty;

    [JsonPropertyName("date")]
    public Ellen.Launcher.Web.Hoyolab.Takumi.GameRecord.DateTime Date { get; set; } = new();
}
