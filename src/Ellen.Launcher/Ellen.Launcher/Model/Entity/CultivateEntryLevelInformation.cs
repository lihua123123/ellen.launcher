// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Core.ExceptionService;
using Ellen.Launcher.Model.Entity.Primitive;
using Ellen.Launcher.Service.Cultivation;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Ellen.Launcher.Model.Entity;

[Table("cultivate_entry_level_informations")]
public sealed class CultivateEntryLevelInformation
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public Guid InnerId { get; set; }

    public Guid EntryId { get; set; }

    [ForeignKey(nameof(EntryId))]
    public CultivateEntry? Entry { get; set; }

    public uint AvatarLevelFrom { get; set; }

    public uint AvatarLevelTo { get; set; }

    public bool AvatarIsPromoting { get; set; }

    public uint SkillALevelFrom { get; set; }

    public uint SkillALevelTo { get; set; }

    public uint SkillELevelFrom { get; set; }

    public uint SkillELevelTo { get; set; }

    public uint SkillQLevelFrom { get; set; }

    public uint SkillQLevelTo { get; set; }

    // 绝区零代理人六类技能（显示顺序：普攻、闪避、支援技、特殊技、连携技、核心技），与原神 A/E/Q 技能独立记录。
    public uint ZzzSkillAttackFrom { get; set; }

    public uint ZzzSkillAttackTo { get; set; }

    public uint ZzzSkillDodgeFrom { get; set; }

    public uint ZzzSkillDodgeTo { get; set; }

    public uint ZzzSkillSupportFrom { get; set; }

    public uint ZzzSkillSupportTo { get; set; }

    public uint ZzzSkillSpecialFrom { get; set; }

    public uint ZzzSkillSpecialTo { get; set; }

    public uint ZzzSkillChainFrom { get; set; }

    public uint ZzzSkillChainTo { get; set; }

    public uint ZzzSkillCoreFrom { get; set; }

    public uint ZzzSkillCoreTo { get; set; }

    public uint WeaponLevelFrom { get; set; }

    public uint WeaponLevelTo { get; set; }

    public bool WeaponIsPromoting { get; set; }

    public static CultivateEntryLevelInformation From(Guid entryId, CultivateType type, LevelInformation source)
    {
        return type switch
        {
            CultivateType.AvatarAndSkill => new()
            {
                EntryId = entryId,
                AvatarLevelFrom = source.AvatarLevelFrom,
                AvatarLevelTo = source.AvatarLevelTo,
                AvatarIsPromoting = source.AvatarIsPromoting,
                SkillALevelFrom = source.SkillALevelFrom,
                SkillALevelTo = source.SkillALevelTo,
                SkillELevelFrom = source.SkillELevelFrom,
                SkillELevelTo = source.SkillELevelTo,
                SkillQLevelFrom = source.SkillQLevelFrom,
                SkillQLevelTo = source.SkillQLevelTo,
            },
            CultivateType.Weapon => new()
            {
                EntryId = entryId,
                WeaponLevelFrom = source.WeaponLevelFrom,
                WeaponLevelTo = source.WeaponLevelTo,
                WeaponIsPromoting = source.WeaponIsPromoting,
            },

            // 自定义材料计划不绑定具体角色/武器，但保留模板等级，便于条目描述展示。
            CultivateType.CustomAvatarMaterial => new()
            {
                EntryId = entryId,
                AvatarLevelFrom = source.AvatarLevelFrom,
                AvatarLevelTo = source.AvatarLevelTo,
                AvatarIsPromoting = source.AvatarIsPromoting,
                SkillALevelFrom = source.SkillALevelFrom,
                SkillALevelTo = source.SkillALevelTo,
                SkillELevelFrom = source.SkillELevelFrom,
                SkillELevelTo = source.SkillELevelTo,
                SkillQLevelFrom = source.SkillQLevelFrom,
                SkillQLevelTo = source.SkillQLevelTo,
            },
            CultivateType.CustomWeaponMaterial => new()
            {
                EntryId = entryId,
                WeaponLevelFrom = source.WeaponLevelFrom,
                WeaponLevelTo = source.WeaponLevelTo,
                WeaponIsPromoting = source.WeaponIsPromoting,
            },

            // 绝区零代理人：记录等级行与六类技能等级（普攻/闪避/支援技/特殊技/连携技/核心技），不映射原神 A/E/Q 技能。
            CultivateType.ZZZAvatar => new()
            {
                EntryId = entryId,
                AvatarLevelFrom = source.AvatarLevelFrom,
                AvatarLevelTo = source.AvatarLevelTo,
                ZzzSkillAttackFrom = source.ZzzSkillAttackFrom,
                ZzzSkillAttackTo = source.ZzzSkillAttackTo,
                ZzzSkillDodgeFrom = source.ZzzSkillDodgeFrom,
                ZzzSkillDodgeTo = source.ZzzSkillDodgeTo,
                ZzzSkillSupportFrom = source.ZzzSkillSupportFrom,
                ZzzSkillSupportTo = source.ZzzSkillSupportTo,
                ZzzSkillSpecialFrom = source.ZzzSkillSpecialFrom,
                ZzzSkillSpecialTo = source.ZzzSkillSpecialTo,
                ZzzSkillChainFrom = source.ZzzSkillChainFrom,
                ZzzSkillChainTo = source.ZzzSkillChainTo,
                ZzzSkillCoreFrom = source.ZzzSkillCoreFrom,
                ZzzSkillCoreTo = source.ZzzSkillCoreTo,
            },

            // 绝区零音擎：只记录武器等级行（当前→目标），列复用原神武器字段。
            CultivateType.ZZZWeapon => new()
            {
                EntryId = entryId,
                WeaponLevelFrom = source.WeaponLevelFrom,
                WeaponLevelTo = source.WeaponLevelTo,
            },

            // 绝区零自定义材料计划：等级信息与真实代理人/音擎条目同构，便于条目卡复用渲染。
            CultivateType.CustomZZZAvatarMaterial => new()
            {
                EntryId = entryId,
                AvatarLevelFrom = source.AvatarLevelFrom,
                AvatarLevelTo = source.AvatarLevelTo,
                ZzzSkillAttackFrom = source.ZzzSkillAttackFrom,
                ZzzSkillAttackTo = source.ZzzSkillAttackTo,
                ZzzSkillDodgeFrom = source.ZzzSkillDodgeFrom,
                ZzzSkillDodgeTo = source.ZzzSkillDodgeTo,
                ZzzSkillSupportFrom = source.ZzzSkillSupportFrom,
                ZzzSkillSupportTo = source.ZzzSkillSupportTo,
                ZzzSkillSpecialFrom = source.ZzzSkillSpecialFrom,
                ZzzSkillSpecialTo = source.ZzzSkillSpecialTo,
                ZzzSkillChainFrom = source.ZzzSkillChainFrom,
                ZzzSkillChainTo = source.ZzzSkillChainTo,
                ZzzSkillCoreFrom = source.ZzzSkillCoreFrom,
                ZzzSkillCoreTo = source.ZzzSkillCoreTo,
            },
            CultivateType.CustomZZZWeaponMaterial => new()
            {
                EntryId = entryId,
                WeaponLevelFrom = source.WeaponLevelFrom,
                WeaponLevelTo = source.WeaponLevelTo,
            },
            _ => throw EllenException.NotSupported($"不支持的养成类型{type}"),
        };
    }
}