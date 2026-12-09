// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Model.Entity.Abstraction;
using Ellen.Launcher.Model.Entity.Primitive;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Ellen.Launcher.Model.Entity;

[Table("cultivate_entries")]
public sealed class CultivateEntry : IAppDbEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public Guid InnerId { get; set; }

    public Guid ProjectId { get; set; }

    [ForeignKey(nameof(ProjectId))]
    public CultivateProject Project { get; set; } = default!;

    public CultivateEntryLevelInformation? LevelInformation { get; set; }

    public CultivateType Type { get; set; }

    public uint Id { get; set; }

    /// <summary>自定义条目的展示名称；null/空白时回退到分类名（仅自定义材料计划条目使用）。</summary>
    public string? CustomName { get; set; }

    /// <summary>
    /// 原神自定义材料计划创建时选定的材料种类（JSON，仅 CustomAvatarMaterial / CustomWeaponMaterial 使用）。
    /// 编辑等级/技能后需要按原选择离线复算材料，故持久化创建时的选择。
    /// </summary>
    public string? CustomSelectionJson { get; set; }

    // 绝区零自定义材料计划创建时选定的材料族（0 = 未选）。编辑等级/技能后需要按原族复算材料，
    // 云端 avatar_calc 只给通用材料 id，必须依靠这些族 id 重映射（见 ZZZCustomPlanCalculator）。
    public uint ZzzAttributeMaterialId { get; set; }

    public uint ZzzProfessionMaterialId { get; set; }

    public uint ZzzBossMaterialId { get; set; }

    public uint ZzzWeeklyBossMaterialId { get; set; }

    public uint ZzzComponentMaterialId { get; set; }

    public static CultivateEntry From(Guid projectId, CultivateType type, uint id)
    {
        return new()
        {
            ProjectId = projectId,
            Type = type,
            Id = id,
        };
    }
}