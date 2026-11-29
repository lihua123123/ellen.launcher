// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Model.Metadata.Converter;
using Ellen.Launcher.Web.Hoyolab.Takumi.Event.Calculate;

namespace Ellen.Launcher.Service.Cultivation;

public sealed class LevelInformation
{
    public uint AvatarLevelFrom { get; private set; }

    public uint AvatarLevelTo { get; private set; }

    public bool AvatarIsPromoting { get; private set; }

    public uint SkillALevelFrom { get; private set; }

    public uint SkillALevelTo { get; private set; }

    public uint SkillELevelFrom { get; private set; }

    public uint SkillELevelTo { get; private set; }

    public uint SkillQLevelFrom { get; private set; }

    public uint SkillQLevelTo { get; private set; }

    // 绝区零代理人六类技能（显示顺序：普攻、闪避、支援技、特殊技、连携技、核心技），与原神 A/E/Q 技能独立记录。
    public uint ZzzSkillAttackFrom { get; private set; }

    public uint ZzzSkillAttackTo { get; private set; }

    public uint ZzzSkillDodgeFrom { get; private set; }

    public uint ZzzSkillDodgeTo { get; private set; }

    public uint ZzzSkillSupportFrom { get; private set; }

    public uint ZzzSkillSupportTo { get; private set; }

    public uint ZzzSkillSpecialFrom { get; private set; }

    public uint ZzzSkillSpecialTo { get; private set; }

    public uint ZzzSkillChainFrom { get; private set; }

    public uint ZzzSkillChainTo { get; private set; }

    public uint ZzzSkillCoreFrom { get; private set; }

    public uint ZzzSkillCoreTo { get; private set; }

    public uint WeaponLevelFrom { get; private set; }

    public uint WeaponLevelTo { get; private set; }

    public bool WeaponIsPromoting { get; private set; }

    public static LevelInformation From(AvatarPromotionDelta delta)
    {
        LevelInformation levelInformation = new();

        if (delta.AvatarId != 0U)
        {
            levelInformation.AvatarLevelFrom = delta.AvatarLevelCurrent;
            levelInformation.AvatarLevelTo = delta.AvatarLevelTarget;
            levelInformation.AvatarIsPromoting = !BaseValueInfoConverter.GetPromoted(delta.AvatarLevelCurrent, delta.AvatarPromoteLevel);
        }

        if (!delta.SkillList.IsDefaultOrEmpty && delta.SkillList is [{ } skillA, { } skillE, { } skillQ, ..])
        {
            levelInformation.SkillALevelFrom = skillA.LevelCurrent;
            levelInformation.SkillALevelTo = skillA.LevelTarget;
            levelInformation.SkillELevelFrom = skillE.LevelCurrent;
            levelInformation.SkillELevelTo = skillE.LevelTarget;
            levelInformation.SkillQLevelFrom = skillQ.LevelCurrent;
            levelInformation.SkillQLevelTo = skillQ.LevelTarget;
        }

        if (delta.Weapon is { } weapon)
        {
            levelInformation.WeaponLevelFrom = weapon.LevelCurrent;
            levelInformation.WeaponLevelTo = weapon.LevelTarget;
            levelInformation.WeaponIsPromoting = !BaseValueInfoConverter.GetPromoted(weapon.LevelCurrent, weapon.WeaponPromoteLevel);
        }

        return levelInformation;
    }

    /// <summary>绝区零代理人：等级行用参数填充，六类技能生成默认养成计划（普通攻击/闪避/支援技/特殊技/连携技 1→12，核心技 1→7）。</summary>
    public static LevelInformation FromZZZ(uint avatarLevelFrom, uint avatarLevelTo)
    {
        return new LevelInformation
        {
            AvatarLevelFrom = avatarLevelFrom,
            AvatarLevelTo = avatarLevelTo,
            ZzzSkillAttackFrom = 1,
            ZzzSkillAttackTo = 12,
            ZzzSkillDodgeFrom = 1,
            ZzzSkillDodgeTo = 12,
            ZzzSkillSupportFrom = 1,
            ZzzSkillSupportTo = 12,
            ZzzSkillSpecialFrom = 1,
            ZzzSkillSpecialTo = 12,
            ZzzSkillChainFrom = 1,
            ZzzSkillChainTo = 12,
            ZzzSkillCoreFrom = 1,
            ZzzSkillCoreTo = 7,
        };
    }

    /// <summary>绝区零音擎：等级行（当前→目标，列复用 WeaponLevelFrom/To）。</summary>
    public static LevelInformation FromZZZWeapon(uint weaponLevelFrom, uint weaponLevelTo)
    {
        return new LevelInformation
        {
            WeaponLevelFrom = weaponLevelFrom,
            WeaponLevelTo = weaponLevelTo,
        };
    }

    /// <summary>绝区零代理人：指定六技能当前/目标（用于「我的角色」养成计算，当前值来自游戏记录）。</summary>
    public static LevelInformation FromZZZ(uint avatarLevelFrom, uint avatarLevelTo, ZzzSkillLevelValues skills)
    {
        return new LevelInformation
        {
            AvatarLevelFrom = avatarLevelFrom,
            AvatarLevelTo = avatarLevelTo,
            ZzzSkillAttackFrom = skills.AttackFrom,
            ZzzSkillAttackTo = skills.AttackTo,
            ZzzSkillDodgeFrom = skills.DodgeFrom,
            ZzzSkillDodgeTo = skills.DodgeTo,
            ZzzSkillSupportFrom = skills.SupportFrom,
            ZzzSkillSupportTo = skills.SupportTo,
            ZzzSkillSpecialFrom = skills.SpecialFrom,
            ZzzSkillSpecialTo = skills.SpecialTo,
            ZzzSkillChainFrom = skills.ChainFrom,
            ZzzSkillChainTo = skills.ChainTo,
            ZzzSkillCoreFrom = skills.CoreFrom,
            ZzzSkillCoreTo = skills.CoreTo,
        };
    }
}

/// <summary>绝区零代理人六类技能的当前/目标等级（顺序：普攻、闪避、支援技、特殊技、连携技、核心技）。</summary>
public readonly record struct ZzzSkillLevelValues
{
    public uint AttackFrom { get; init; }

    public uint AttackTo { get; init; }

    public uint DodgeFrom { get; init; }

    public uint DodgeTo { get; init; }

    public uint SupportFrom { get; init; }

    public uint SupportTo { get; init; }

    public uint SpecialFrom { get; init; }

    public uint SpecialTo { get; init; }

    public uint ChainFrom { get; init; }

    public uint ChainTo { get; init; }

    public uint CoreFrom { get; init; }

    public uint CoreTo { get; init; }
}