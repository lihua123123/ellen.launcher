// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.UI.Xaml.Controls;
using Ellen.Launcher.Factory.ContentDialog;
using Ellen.Launcher.Model.Intrinsic;
using Ellen.Launcher.Service.Cultivation.Consumption;
using System.Collections.Immutable;
using System.Collections.ObjectModel;

namespace Ellen.Launcher.UI.Xaml.View.Dialog;

/// <summary>
/// 绝区零养成计算弹窗：当前等级/技能来自游戏记录（只读展示），目标等级可编辑，
/// 确认后由 ViewModel 调用云端养成计算器取消耗材料并保存 ZZZAvatar 条目。
/// </summary>
public sealed partial class ZZZCultivateDeltaDialog : ContentDialog
{
    private const uint ZzzSkillTypeAttack = 0;
    private const uint ZzzSkillTypeDodge = 2;
    private const uint ZzzSkillTypeSupport = 6;
    private const uint ZzzSkillTypeSpecial = 1;
    private const uint ZzzSkillTypeChain = 3;
    private const uint ZzzSkillTypeCore = 5;

    /// <summary>音擎行复用技能行模板，skill_type 4 在绝区零技能体系中不存在，仅作行标识。</summary>
    private const uint ZzzWeaponRowSkillType = 4;

    internal const uint ZzzAvatarMaxLevel = 60;

    internal const uint ZzzWeaponMaxLevel = 60;

    private readonly IContentDialogFactory contentDialogFactory;

    public ZZZCultivateDeltaDialog(IServiceProvider serviceProvider, ZZZCultivateDeltaOptions options)
    {
        InitializeComponent();

        contentDialogFactory = serviceProvider.GetRequiredService<IContentDialogFactory>();

        Options = options;
        LevelRow = new(options);
        if (options.Weapon is { } weapon)
        {
            WeaponRows.Add(new(new ZZZCultivateDeltaSkill
            {
                SkillType = ZzzWeaponRowSkillType,
                Name = weapon.Name,
                Icon = weapon.Icon,
                CurrentLevel = weapon.CurrentLevel,
                MaxLevel = ZzzWeaponMaxLevel,
            }));
        }
        foreach (ZZZCultivateDeltaSkill skill in options.Skills)
        {
            SkillRows.Add(new(skill));
        }
    }

    public ZZZCultivateDeltaOptions Options { get; }

    public ZZZCultivateDeltaLevelRow LevelRow { get; }

    public ObservableCollection<ZZZCultivateDeltaSkillRow> WeaponRows { get; } = [];

    public ObservableCollection<ZZZCultivateDeltaSkillRow> SkillRows { get; } = [];

    public async ValueTask<ValueResult<bool, ZZZCultivateDeltaResult>> GetZzzCultivateDeltaAsync()
    {
        if (await contentDialogFactory.EnqueueAndShowAsync(this).ShowTask.ConfigureAwait(false) is not ContentDialogResult.Primary)
        {
            return new(false, default!);
        }

        await contentDialogFactory.TaskContext.SwitchToMainThreadAsync();

        uint avatarLevelTarget = Math.Clamp(LevelRow.TargetLevel, LevelRow.CurrentLevel, LevelRow.MaxLevel);

        uint? weaponLevelTarget = WeaponRows.Count > 0
            ? Math.Clamp(WeaponRows[0].TargetLevel, WeaponRows[0].CurrentLevel, WeaponRows[0].MaxLevel)
            : null;

        return new(true, new(
            (ConsumptionSaveStrategyKind)SaveModeSelector.SelectedIndex,
            avatarLevelTarget,
            GetSkillTarget(ZzzSkillTypeAttack, 12),
            GetSkillTarget(ZzzSkillTypeDodge, 12),
            GetSkillTarget(ZzzSkillTypeSupport, 12),
            GetSkillTarget(ZzzSkillTypeSpecial, 12),
            GetSkillTarget(ZzzSkillTypeChain, 12),
            GetSkillTarget(ZzzSkillTypeCore, 7),
            weaponLevelTarget));
    }

    private uint GetSkillTarget(uint skillType, uint fallback)
    {
        return SkillRows.FirstOrDefault(row => row.SkillType == skillType) is { } row
            ? Math.Clamp(row.TargetLevel, row.CurrentLevel, row.MaxLevel)
            : fallback;
    }
}

/// <summary>弹窗入参：代理人展示信息 + 当前等级/技能/音擎（来自游戏记录，只读当前值）。</summary>
public sealed record ZZZCultivateDeltaOptions
{
    // XamlTypeInfo 会无参构造本类型，成员不能用 required（CS9035）。
    public string AvatarName { get; init; } = default!;

    public Uri? AvatarIcon { get; init; }

    public QualityType AvatarQuality { get; init; }

    public uint AvatarLevelCurrent { get; init; }

    /// <summary>当前装备音擎；未装备时为 null，弹窗不显示音擎行。</summary>
    public ZZZCultivateDeltaWeapon? Weapon { get; init; }

    public ImmutableArray<ZZZCultivateDeltaSkill> Skills { get; init; }
}

/// <summary>当前装备音擎的展示信息（当前等级来自游戏记录，目标等级 1-60）。</summary>
public sealed record ZZZCultivateDeltaWeapon
{
    public string Name { get; init; } = default!;

    public Uri? Icon { get; init; }

    public uint CurrentLevel { get; init; }
}

/// <summary>单个技能的展示信息（skill_type 与上限决定目标 NumberBox 的取值范围）。</summary>
public sealed record ZZZCultivateDeltaSkill
{
    public uint SkillType { get; init; }

    public string Name { get; init; } = default!;

    public Uri? Icon { get; init; }

    public uint CurrentLevel { get; init; }

    public uint MaxLevel { get; init; }
}

/// <summary>弹窗出参：保存策略 + 代理人等级目标、六技能目标等级与音擎目标等级（无音擎时为 null）。</summary>
public sealed record ZZZCultivateDeltaResult(
    ConsumptionSaveStrategyKind Strategy,
    uint AvatarLevelTarget,
    uint AttackTarget,
    uint DodgeTarget,
    uint SupportTarget,
    uint SpecialTarget,
    uint ChainTarget,
    uint CoreTarget,
    uint? WeaponLevelTarget = null);

public sealed class ZZZCultivateDeltaLevelRow
{
    public ZZZCultivateDeltaLevelRow(ZZZCultivateDeltaOptions options)
    {
        Name = options.AvatarName;
        Icon = options.AvatarIcon;
        Quality = options.AvatarQuality;
        CurrentLevel = Math.Clamp(options.AvatarLevelCurrent, 1, ZZZCultivateDeltaDialog.ZzzAvatarMaxLevel);
        MaxLevel = ZZZCultivateDeltaDialog.ZzzAvatarMaxLevel;
        TargetLevel = ZZZCultivateDeltaDialog.ZzzAvatarMaxLevel;
    }

    public string Name { get; }

    public Uri? Icon { get; }

    public QualityType Quality { get; }

    public uint CurrentLevel { get; }

    public uint MaxLevel { get; }

    public uint TargetLevel { get; set; }
}

public sealed class ZZZCultivateDeltaSkillRow
{
    public ZZZCultivateDeltaSkillRow(ZZZCultivateDeltaSkill skill)
    {
        SkillType = skill.SkillType;
        Name = skill.Name;
        Icon = skill.Icon;
        CurrentLevel = Math.Clamp(skill.CurrentLevel, 1, skill.MaxLevel);
        MaxLevel = skill.MaxLevel;
        TargetLevel = skill.MaxLevel;
    }

    public uint SkillType { get; }

    public string Name { get; }

    public Uri? Icon { get; }

    public uint CurrentLevel { get; }

    public uint MaxLevel { get; }

    public uint TargetLevel { get; set; }
}
