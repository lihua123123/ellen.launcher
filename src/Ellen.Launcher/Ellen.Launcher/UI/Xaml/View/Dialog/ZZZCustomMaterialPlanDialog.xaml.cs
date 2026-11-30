// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.UI.Xaml.Controls;
using Ellen.Launcher.Factory.ContentDialog;
using Ellen.Launcher.Model.Metadata.Item;
using Ellen.Launcher.Model.Primitive;
using Ellen.Launcher.Service.Cultivation;
using Ellen.Launcher.Service.Cultivation.Offline;
using Ellen.Launcher.ViewModel.Cultivation;
using System.Collections.Immutable;
using System.Collections.ObjectModel;

namespace Ellen.Launcher.UI.Xaml.View.Dialog;

/// <summary>
/// 绝区零自定义材料计划弹窗：
/// <para>代理人侧输入等级模板 + 六类技能等级（普攻/闪避/支援技/特殊技/连携技 max 12，核心技 max 7），</para>
/// <para>按属性芯片（1001xx）/ 职业认证章（1002xx）/ Boss 掉落（高维数据 1105xx）/ 周本材料（BOSS 专属掉落 1100xx）选择材料族；</para>
/// <para>音擎侧输入等级模板并选择组件族（1010xx）；</para>
/// <para>数量由云端 avatar_calc 消耗推导并重映射到所选族，绝区零没有地区特产与怪物掉落材料。</para>
/// </summary>
public sealed partial class ZZZCustomMaterialPlanDialog : ContentDialog
{
    private readonly IContentDialogFactory contentDialogFactory;
    private readonly IZZZCultivationMetadataService zzzCultivationMetadataService;

    [GeneratedConstructor(InitializeComponent = true)]
    public partial ZZZCustomMaterialPlanDialog(IServiceProvider serviceProvider);

    public int SelectedCategoryIndex { get; set; }

    public double AvatarLevelCurrent { get; set; } = 1;
    public double AvatarLevelTarget { get; set; } = 60;
    public double SkillAttackCurrent { get; set; } = 1;
    public double SkillAttackTarget { get; set; } = 12;
    public double SkillDodgeCurrent { get; set; } = 1;
    public double SkillDodgeTarget { get; set; } = 12;
    public double SkillSupportCurrent { get; set; } = 1;
    public double SkillSupportTarget { get; set; } = 12;
    public double SkillSpecialCurrent { get; set; } = 1;
    public double SkillSpecialTarget { get; set; } = 12;
    public double SkillChainCurrent { get; set; } = 1;
    public double SkillChainTarget { get; set; } = 12;
    public double SkillCoreCurrent { get; set; } = 1;
    public double SkillCoreTarget { get; set; } = 7;
    public double WeaponLevelCurrent { get; set; } = 1;
    public double WeaponLevelTarget { get; set; } = 60;

    public ObservableCollection<SeriesChoice> AttributeChoices { get; } = [];
    public ObservableCollection<SeriesChoice> ProfessionChoices { get; } = [];
    public ObservableCollection<MaterialChoice> BossChoices { get; } = [];
    public ObservableCollection<MaterialChoice> WeeklyBossChoices { get; } = [];
    public ObservableCollection<SeriesChoice> WeaponProfessionChoices { get; } = [];

    public SeriesChoice? SelectedAttribute { get; set; }
    public SeriesChoice? SelectedProfession { get; set; }
    public MaterialChoice? SelectedBoss { get; set; }
    public MaterialChoice? SelectedWeekly { get; set; }
    public SeriesChoice? SelectedWeaponProfession { get; set; }

    // 技能行标签与养成条目卡翻面编辑同名（保存路径按名称读回）。
    public string SkillAttackLabel => CultivateEntryView.ZzzSkillNameAttack;
    public string SkillDodgeLabel => CultivateEntryView.ZzzSkillNameDodge;
    public string SkillSupportLabel => CultivateEntryView.ZzzSkillNameSupport;
    public string SkillSpecialLabel => CultivateEntryView.ZzzSkillNameSpecial;
    public string SkillChainLabel => CultivateEntryView.ZzzSkillNameChain;
    public string SkillCoreLabel => CultivateEntryView.ZzzSkillNameCore;

    public async ValueTask<ValueResult<bool, ZZZCustomMaterialPlanResult>> SelectAsync()
    {
        ZZZCultivationMetadataContext context = await zzzCultivationMetadataService.GetContextAsync().ConfigureAwait(false);
        if (context.Materials.IsEmpty)
        {
            return new(false, default!);
        }

        await contentDialogFactory.TaskContext.SwitchToMainThreadAsync();
        InitializeChoices(context);
        Bindings.Update();

        if (await contentDialogFactory.EnqueueAndShowAsync(this).ShowTask.ConfigureAwait(false) is not ContentDialogResult.Primary)
        {
            return new(false, default!);
        }

        await contentDialogFactory.TaskContext.SwitchToMainThreadAsync();

        ZZZCustomMaterialPlanResult result = BuildResult();
        if (result.Avatar is null && result.Weapon is null)
        {
            return new(false, default!);
        }

        return new(true, result);
    }

    private ZZZCustomMaterialPlanResult BuildResult()
    {
        ZZZCustomMaterialPlanResult.AvatarPlan? avatar = null;
        if (SelectedAttribute is not null || SelectedProfession is not null || SelectedBoss is not null || SelectedWeekly is not null)
        {
            avatar = new ZZZCustomMaterialPlanResult.AvatarPlan
            {
                AvatarLevelFrom = Clamp(AvatarLevelCurrent, 1, 60),
                AvatarLevelTo = Clamp(AvatarLevelTarget, 1, 60),
                Skills = new ZzzSkillLevelValues
                {
                    AttackFrom = Clamp(SkillAttackCurrent, 1, 12),
                    AttackTo = Clamp(SkillAttackTarget, 1, 12),
                    DodgeFrom = Clamp(SkillDodgeCurrent, 1, 12),
                    DodgeTo = Clamp(SkillDodgeTarget, 1, 12),
                    SupportFrom = Clamp(SkillSupportCurrent, 1, 12),
                    SupportTo = Clamp(SkillSupportTarget, 1, 12),
                    SpecialFrom = Clamp(SkillSpecialCurrent, 1, 12),
                    SpecialTo = Clamp(SkillSpecialTarget, 1, 12),
                    ChainFrom = Clamp(SkillChainCurrent, 1, 12),
                    ChainTo = Clamp(SkillChainTarget, 1, 12),
                    CoreFrom = Clamp(SkillCoreCurrent, 1, 7),
                    CoreTo = Clamp(SkillCoreTarget, 1, 7),
                },
                AttributeMaterialId = SelectedAttribute?.Ids[0] ?? 0U,
                ProfessionMaterialId = SelectedProfession?.Ids[0] ?? 0U,
                BossMaterialId = SelectedBoss?.Id ?? 0U,
                WeeklyBossMaterialId = SelectedWeekly?.Id ?? 0U,
            };
        }

        ZZZCustomMaterialPlanResult.WeaponPlan? weapon = null;
        if (SelectedWeaponProfession is not null)
        {
            weapon = new ZZZCustomMaterialPlanResult.WeaponPlan
            {
                WeaponLevelFrom = Clamp(WeaponLevelCurrent, 1, 60),
                WeaponLevelTo = Clamp(WeaponLevelTarget, 1, 60),
                ProfessionMaterialId = SelectedWeaponProfession.Ids[0],
            };
        }

        return new(avatar, weapon);
    }

    private static uint Clamp(double value, uint min, uint max)
    {
        return (uint)Math.Clamp(value, min, max);
    }

    /// <summary>
    /// 构造候选。材料来源（id 结构：末位 = 属性/专精槽位，十位 = 品阶档位）：
    /// <para>- 属性：芯片 1001xx 按 (家族, 槽位) 分族；职业：认证章 1002xx；音擎：组件 1010xx；</para>
    /// <para>- Boss / 周本：1100xx / 1105xx 单品全量列出。</para>
    /// </summary>
    private void InitializeChoices(ZZZCultivationMetadataContext context)
    {
        AttributeChoices.Clear();
        ProfessionChoices.Clear();
        BossChoices.Clear();
        WeeklyBossChoices.Clear();
        WeaponProfessionChoices.Clear();

        // 族键 = (id/100)*10 + id%10，族内按 id 升序（品阶低 → 高）。
        SortedDictionary<uint, List<Material>> families = new();
        foreach (Material material in context.Materials)
        {
            uint id = (uint)material.Id;
            if (id / 100 is not (1001U or 1002U or 1010U))
            {
                continue;
            }

            uint familyKey = id / 100 * 10 + id % 10;
            if (!families.TryGetValue(familyKey, out List<Material>? family))
            {
                family = [];
                families[familyKey] = family;
            }

            family.Add(material);
        }

        foreach (List<Material> family in families.Values)
        {
            family.Sort(static (x, y) => x.Id.Value.CompareTo(y.Id.Value));
        }

        foreach ((uint familyKey, List<Material> materials) in families)
        {
            SeriesChoice choice = new([.. materials.Select(static material => new MaterialChoice(material))]);
            switch (familyKey / 10)
            {
                case 1001U: AttributeChoices.Add(choice); break;
                case 1002U: ProfessionChoices.Add(choice); break;
                case 1010U: WeaponProfessionChoices.Add(choice); break;
            }
        }

        foreach ((MaterialId id, Material material) in context.IdMaterialMap.OrderBy(static pair => (uint)pair.Key))
        {
            uint value = (uint)id;

            // Boss 掉落 = 高维数据（1105xx，周本恶名狩猎 BOSS 掉落）；周本材料 = 活态驱动等 BOSS 专属掉落（1100xx）。
            if (value is >= 110500U and <= 110599U)
            {
                BossChoices.Add(new(material));
            }
            else if (value is >= 110001U and <= 110099U)
            {
                WeeklyBossChoices.Add(new(material));
            }
        }
    }
}
