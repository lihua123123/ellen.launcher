// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Ellen.Launcher.Model.Entity.Primitive;

[ExtendedEnum]
public enum CultivateType
{
    None,

    [LocalizationKey(nameof(SH.ModelEntityPrimitiveCultivateTypeAvatarAndSkill))]
    AvatarAndSkill,

    [LocalizationKey(nameof(SH.ModelEntityPrimitiveCultivateTypeWeapon))]
    Weapon,

    [LocalizationKey(nameof(SH.ModelEntityPrimitiveCultivateTypeFurniture))]
    Furniture,

    /// <summary>
    /// 自定义材料计划：用户自行选择角色养成材料及数量。
    /// </summary>
    [LocalizationKey(nameof(SH.ModelEntityPrimitiveCultivateTypeCustomAvatarMaterial))]
    CustomAvatarMaterial,

    /// <summary>
    /// 自定义材料计划：用户自行选择武器养成材料及数量。
    /// </summary>
    [LocalizationKey(nameof(SH.ModelEntityPrimitiveCultivateTypeCustomWeaponMaterial))]
    CustomWeaponMaterial,

    /// <summary>
    /// 绝区零代理人养成条目：材料来自云端养成计算器。
    /// </summary>
    [LocalizationKey(nameof(SH.ModelEntityPrimitiveCultivateTypeZZZAvatar))]
    ZZZAvatar,

    /// <summary>
    /// 绝区零音擎养成条目：材料来自云端养成计算器的 weapon_info 消耗，与代理人条目分开成卡。
    /// </summary>
    [LocalizationKey(nameof(SH.ModelEntityPrimitiveCultivateTypeZZZWeapon))]
    ZZZWeapon,

    /// <summary>
    /// 绝区零自定义材料计划：用户自选属性/职业/Boss/周本材料族，消耗量由云端计算器推导。
    /// </summary>
    [LocalizationKey(nameof(SH.ModelEntityPrimitiveCultivateTypeCustomZZZAvatarMaterial))]
    CustomZZZAvatarMaterial,

    /// <summary>
    /// 绝区零自定义材料计划：用户自选音擎组件材料族，消耗量由云端计算器推导。
    /// </summary>
    [LocalizationKey(nameof(SH.ModelEntityPrimitiveCultivateTypeCustomZZZWeaponMaterial))]
    CustomZZZWeaponMaterial,
}