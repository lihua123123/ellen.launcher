// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Core.ExceptionService;
using Ellen.Launcher.Model;
using Ellen.Launcher.Model.Metadata;
using Ellen.Launcher.Model.Metadata.Item;
using Ellen.Launcher.Model.Primitive;
using System.Collections.Immutable;

namespace Ellen.Launcher.Service.Cultivation;

public interface IZZZCultivationMetadataContext : ICultivationMetadataContext
{
    /// <summary>skill_type（0 普攻 / 1 特殊 / 2 闪避 / 3 连携 / 5 核心 / 6 支援）→ 养成条目卡技能图标 URL；无来源时为空表（条目卡用占位圆）。</summary>
    ImmutableDictionary<uint, string> SkillTypeIconMap { get; set; }

    ZZZAvatarInfo? GetZZZAvatar(uint avatarId);

    /// <summary>音擎展示信息（养成条目卡 ZZZWeapon 分支用）；无来源时返回 null（回退分类名 + 分类图标）。</summary>
    ZZZWeaponInfo? GetZzzWeapon(uint weaponId);
}

/// <summary>
/// 绝区零代理人条目展示信息（来自 basic_list，无本地字典）。
/// </summary>
public sealed record ZZZAvatarInfo
{
    public required uint Id { get; init; }

    public required string Name { get; init; }

    public required string FullName { get; init; }

    public required string Icon { get; init; }

    public required string Rarity { get; init; }
}

/// <summary>绝区零音擎条目展示信息（来自游戏记录 avatar detail 的 weapon 对象，收割后落盘缓存）。</summary>
public sealed record ZZZWeaponInfo
{
    public required uint Id { get; init; }

    public required string Name { get; init; }

    public required string Icon { get; init; }

    public required string Rarity { get; init; }
}

public sealed class ZZZCultivationMetadataContext : IZZZCultivationMetadataContext
{
    public ImmutableArray<Material> Materials { get; set; }

    public ImmutableArray<GachaEvent> GachaEvents { get; set; } = [];

    public ImmutableDictionary<MaterialId, Material> IdMaterialMap { get; set; } = ImmutableDictionary<MaterialId, Material>.Empty;

    public ImmutableDictionary<AvatarId, Model.Metadata.Avatar.Avatar> IdAvatarMap { get; set; } = ImmutableDictionary<AvatarId, Model.Metadata.Avatar.Avatar>.Empty;

    public ImmutableDictionary<WeaponId, Model.Metadata.Weapon.Weapon> IdWeaponMap { get; set; } = ImmutableDictionary<WeaponId, Model.Metadata.Weapon.Weapon>.Empty;

    public ImmutableDictionary<MaterialId, Combine> ResultMaterialIdCombineMap { get; set; } = ImmutableDictionary<MaterialId, Combine>.Empty;

    public ImmutableDictionary<uint, ZZZAvatarInfo> ZZZAvatarMap { get; set; } = ImmutableDictionary<uint, ZZZAvatarInfo>.Empty;

    public ImmutableDictionary<uint, ZZZWeaponInfo> ZZZWeaponMap { get; set; } = ImmutableDictionary<uint, ZZZWeaponInfo>.Empty;

    public ImmutableDictionary<uint, string> SkillTypeIconMap { get; set; } = ImmutableDictionary<uint, string>.Empty;

    public ZZZAvatarInfo? GetZZZAvatar(uint avatarId)
    {
        return ZZZAvatarMap.TryGetValue(avatarId, out ZZZAvatarInfo? info) ? info : default;
    }

    public ZZZWeaponInfo? GetZzzWeapon(uint weaponId)
    {
        return ZZZWeaponMap.TryGetValue(weaponId, out ZZZWeaponInfo? info) ? info : default;
    }

    // 绝区零上下文不提供原神角色/武器元数据；养成条目构造走 ZZZAvatar 分支，不会走到这里。
    public Item GetAvatarItem(AvatarId avatarId)
    {
        throw EllenException.NotSupported();
    }

    public Item GetWeaponItem(WeaponId weaponId)
    {
        throw EllenException.NotSupported();
    }
}
