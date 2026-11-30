// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Core.ExceptionService;
using Ellen.Launcher.Model.Metadata.Avatar;
using Ellen.Launcher.Model.Primitive;
using Ellen.Launcher.Web.Hoyolab.Takumi.GameRecord.Avatar;
using System.Collections.Frozen;
using System.Collections.Immutable;

namespace Ellen.Launcher.Service.AvatarInfo;

/// <summary>
/// 命座带来的天赋等级加成折算（3 命 +3 元素战技、5 命 +3 元素爆发、达达利亚固有天赋 +1 普攻）。
/// <para>
/// 战绩接口给的天赋等级是<b>含加成</b>的显示值：「我的角色」页展示成「基础 + 加成」两段，
/// 养成消耗只认基础等级。两处共用同一份折算，避免各算各的口径。
/// </para>
/// </summary>
public static class ConstellationExtraLevels
{
    /// <summary>达达利亚（公子）固有天赋「永无谢幕」的 group id：普攻技能等级 +1。</summary>
    private const uint TartagliaInherentGroupId = 3323U;

    /// <summary>
    /// 计算已激活命座与对应的天赋加成等级。
    /// 元数据命座数与战绩数据不一致（如旅行者占位）时返回 <see langword="false"/>，
    /// 且只给出固有天赋带来的加成，调用方据此决定是报错还是按「无加成」继续。
    /// </summary>
    public static bool TryCompute(
        SkillDepot depot,
        ImmutableArray<Constellation> dataConstellations,
        out FrozenSet<SkillId> activatedConstellationIds,
        out FrozenDictionary<SkillId, SkillLevel> extraLevels)
    {
        HashSet<SkillId> constellationIds = [];
        Dictionary<SkillId, SkillLevel> levels = [];

        // 达达利亚天赋：普攻技能等级+1
        if (depot.Inherents is [_, _, { } inherent]
            && inherent.GroupId == TartagliaInherentGroupId
            && depot.CompositeSkillsNoInherents.Length > 0)
        {
            levels.Add(depot.CompositeSkillsNoInherents[0].Id, 1);
        }

        bool aligned = depot.Talents.Length == dataConstellations.Length;
        if (aligned)
        {
            foreach ((Model.Metadata.Avatar.Skill metaConstellation, Constellation dataConstellation) in depot.Talents.Zip(dataConstellations))
            {
                // 命座按顺序激活：当前命座未激活时，后续命座也不会激活。
                if (!dataConstellation.IsActived)
                {
                    break;
                }

                constellationIds.Add(dataConstellation.Id);

                if (metaConstellation.ExtraLevel is { } extraLevel)
                {
                    int index = extraLevel.Index switch
                    {
                        ExtraLevelIndexKind.NormalAttack => 0,
                        ExtraLevelIndexKind.ElementalSkill => 1,
                        ExtraLevelIndexKind.ElementalBurst => 2,
                        _ => throw EllenException.NotSupported("Unexpected extra level index."),
                    };

                    if (index < depot.CompositeSkillsNoInherents.Length)
                    {
                        levels[depot.CompositeSkillsNoInherents[index].Id] = extraLevel.Level;
                    }
                }
            }
        }

        activatedConstellationIds = constellationIds.ToFrozenSet();
        extraLevels = levels.ToFrozenDictionary();
        return aligned;
    }
}
