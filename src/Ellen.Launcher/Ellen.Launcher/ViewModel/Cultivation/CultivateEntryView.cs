// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Domain.Cultivation;
using Ellen.Launcher.Model;
using Ellen.Launcher.Model.Calculable;
using Ellen.Launcher.Model.Entity;
using Ellen.Launcher.Model.Entity.Primitive;
using Ellen.Launcher.Model.Metadata.Item;
using Ellen.Launcher.Model.Primitive;
using Ellen.Launcher.UI.Xaml.Data;
using Microsoft.UI.Xaml;
using System.Collections.Immutable;
using System.Text;

namespace Ellen.Launcher.ViewModel.Cultivation;

public sealed partial class CultivateEntryView : Item, IPropertyValuesProvider
{
    // 自定义角色条目正面天赋行的文字替代（无真实天赋图标时使用）。
    private const string CultivateSkillFallbackNameA = "普攻";
    private const string CultivateSkillFallbackNameE = "战技";
    private const string CultivateSkillFallbackNameQ = "爆发";

    // 原神自定义角色条目翻面编辑的技能行名称（无真实天赋图标，与正面文字一致，保存时按名称读回）。
    public const string GenshinSkillNameA = "普攻";
    public const string GenshinSkillNameE = "战技";
    public const string GenshinSkillNameQ = "爆发";

    /// <summary>原神自定义技能等级上限（自定义计划按 1~10 计算）。</summary>
    private const uint GenshinCustomSkillMaxLevel = 10;

    // 绝区零条目六类技能名称（API 无技能图标，正面以占位圆 + 名称展示；翻面保存时按名称读回）。
    public const string ZzzSkillNameAttack = "普攻";
    public const string ZzzSkillNameDodge = "闪避";
    public const string ZzzSkillNameSupport = "支援技";
    public const string ZzzSkillNameSpecial = "特殊技";
    public const string ZzzSkillNameChain = "连携技";
    public const string ZzzSkillNameCore = "核心技";

    private CultivateEntryView(CultivateEntry entry, Item item, ImmutableArray<CultivateItemView> items)
    {
        Entry = entry;
        Id = entry.Id;
        EntryId = entry.InnerId;
        Name = item.Name;
        Icon = item.Icon;
        Badge = item.Badge;
        Quality = item.Quality;
        Items = items;
        Type = entry.Type;
        RenameVisibility = entry.Type is CultivateType.CustomAvatarMaterial or CultivateType.CustomWeaponMaterial
            or CultivateType.CustomZZZAvatarMaterial or CultivateType.CustomZZZWeaponMaterial
                ? Visibility.Visible
                : Visibility.Collapsed;

        Description = ParseDescription(entry);
        if (entry.Type is CultivateType.CustomAvatarMaterial or CultivateType.CustomWeaponMaterial
            or CultivateType.CustomZZZAvatarMaterial or CultivateType.CustomZZZWeaponMaterial)
        {
            Description = ParseCustomMaterialDescription(entry, items.Length);
        }

        (LevelFromText, LevelToText) = ParseLevelTexts(entry);

        IsToday = items.Any(i => i.IsToday);
        RotationalItemIds = [.. items.Where(i => i.DaysOfWeek is not DaysOfWeek.Any).Select(i => i.Inner.Id)];
        DaysOfWeek = MaterialIds.GetDaysOfWeek(RotationalItemIds.AsSpan());

        static string ParseDescription(CultivateEntry entry)
        {
            if (entry.LevelInformation is null)
            {
                return SH.ViewModelCultivationEntryViewDescriptionDefault;
            }

            CultivateEntryLevelInformation info = entry.LevelInformation;

            switch (entry.Type)
            {
                case CultivateType.AvatarAndSkill:
                    {
                        StringBuilder stringBuilder = new();

                        if (info.AvatarLevelFrom != info.AvatarLevelTo)
                        {
                            stringBuilder.Append("Lv.").Append(info.AvatarLevelFrom).Append(" → Lv.").Append(info.AvatarLevelTo).Append(' ');
                            stringBuilder.AppendLine();
                        }
                        else
                        {
                            if (info.AvatarIsPromoting)
                            {
                                stringBuilder.Append("Lv.").Append(info.AvatarLevelFrom).Append(" (").Append(SH.ViewModelCultivationEntryViewPromoteOnlyHint).Append(')');
                            }
                        }

                        if (info.SkillALevelFrom != info.SkillALevelTo)
                        {
                            stringBuilder.Append("A: ").Append(info.SkillALevelFrom).Append(" → ").Append(info.SkillALevelTo).Append(' ');
                        }

                        if (info.SkillELevelFrom != info.SkillELevelTo)
                        {
                            stringBuilder.Append("E: ").Append(info.SkillELevelFrom).Append(" → ").Append(info.SkillELevelTo).Append(' ');
                        }

                        if (info.SkillQLevelFrom != info.SkillQLevelTo)
                        {
                            stringBuilder.Append("Q: ").Append(info.SkillQLevelFrom).Append(" → ").Append(info.SkillQLevelTo).Append(' ');
                        }

                        return stringBuilder.ToStringTrimEndNewLine();
                    }

                case CultivateType.Weapon:
                    {
                        StringBuilder stringBuilder = new();

                        if (info.WeaponLevelFrom != info.WeaponLevelTo)
                        {
                            stringBuilder.Append("Lv.").Append(info.WeaponLevelFrom).Append(" → Lv.").Append(info.WeaponLevelTo);
                        }
                        else
                        {
                            if (info.WeaponIsPromoting)
                            {
                                stringBuilder.Append("Lv.").Append(info.WeaponLevelFrom).Append(" (").Append(SH.ViewModelCultivationEntryViewPromoteOnlyHint).Append(')');
                            }
                        }

                        return stringBuilder.ToString();
                    }

                case CultivateType.ZZZAvatar or CultivateType.CustomZZZAvatarMaterial:
                    {
                        // 正面技能行已展示六类技能数值，描述只拼等级行。
                        StringBuilder stringBuilder = new();

                        if (info.AvatarLevelFrom != info.AvatarLevelTo)
                        {
                            stringBuilder.Append("Lv.").Append(info.AvatarLevelFrom).Append(" → Lv.").Append(info.AvatarLevelTo);
                        }

                        return stringBuilder.ToString();
                    }

                case CultivateType.ZZZWeapon or CultivateType.CustomZZZWeaponMaterial:
                    {
                        // 音擎卡正面只有等级行（无技能行），背面正常展示材料。
                        StringBuilder stringBuilder = new();

                        if (info.WeaponLevelFrom != info.WeaponLevelTo)
                        {
                            stringBuilder.Append("Lv.").Append(info.WeaponLevelFrom).Append(" → Lv.").Append(info.WeaponLevelTo);
                        }

                        return stringBuilder.ToString();
                    }
            }

            return string.Empty;
        }

        static (string From, string To) ParseLevelTexts(CultivateEntry entry)
        {
            if (entry.LevelInformation is not { } info)
            {
                return (string.Empty, string.Empty);
            }

            // From 为空表示无等级变化（整行隐藏）；To 为空表示无目标值（仅突破提示等，隐藏箭头）。
            return entry.Type switch
            {
                CultivateType.AvatarAndSkill => info.AvatarLevelFrom != info.AvatarLevelTo
                    ? ($"Lv.{info.AvatarLevelFrom}", $"Lv.{info.AvatarLevelTo}")
                    : info.AvatarIsPromoting
                        ? ($"Lv.{info.AvatarLevelFrom} ({SH.ViewModelCultivationEntryViewPromoteOnlyHint})", string.Empty)
                        // 等级已追平目标（同步后等级达到计划目标）时仍显示当前等级，隐藏箭头与目标值。
                        : ($"Lv.{info.AvatarLevelFrom}", string.Empty),
                CultivateType.CustomAvatarMaterial => info.AvatarLevelFrom != info.AvatarLevelTo
                    ? ($"Lv.{info.AvatarLevelFrom}", $"Lv.{info.AvatarLevelTo}")
                    : info.AvatarIsPromoting
                        ? ($"Lv.{info.AvatarLevelFrom} ({SH.ViewModelCultivationEntryViewPromoteOnlyHint})", string.Empty)
                        : (string.Empty, string.Empty),
                CultivateType.Weapon or CultivateType.CustomWeaponMaterial => info.WeaponLevelFrom != info.WeaponLevelTo
                    ? ($"Lv.{info.WeaponLevelFrom}", $"Lv.{info.WeaponLevelTo}")
                    : info.WeaponIsPromoting
                        ? ($"Lv.{info.WeaponLevelFrom} ({SH.ViewModelCultivationEntryViewPromoteOnlyHint})", string.Empty)
                        : (string.Empty, string.Empty),
                CultivateType.ZZZAvatar or CultivateType.CustomZZZAvatarMaterial => info.AvatarLevelFrom != info.AvatarLevelTo
                    ? ($"Lv.{info.AvatarLevelFrom}", $"Lv.{info.AvatarLevelTo}")
                    // 绝区零等级行始终显示：等级无变化时只显示当前等级（隐藏箭头与目标值），
                    // 避免「无变化整行隐藏」的原神口径把 ZZZ 卡片的等级行整行藏掉。
                    : ("Lv." + info.AvatarLevelFrom, string.Empty),
                CultivateType.ZZZWeapon or CultivateType.CustomZZZWeaponMaterial => info.WeaponLevelFrom != info.WeaponLevelTo
                    ? ($"Lv.{info.WeaponLevelFrom}", $"Lv.{info.WeaponLevelTo}")
                    // 音擎卡同代理人口径：同步后等级追平目标时仍显示当前等级。
                    : ("Lv." + info.WeaponLevelFrom, string.Empty),
                _ => (string.Empty, string.Empty),
            };
        }

        static string ParseCustomMaterialDescription(CultivateEntry entry, int itemCount)
        {
            StringBuilder stringBuilder = new();
            stringBuilder.Append(SH.FormatViewModelCultivationCustomMaterialDescription(itemCount));

            if (entry.LevelInformation is not { } info)
            {
                return stringBuilder.ToString();
            }

            if (entry.Type is CultivateType.CustomAvatarMaterial)
            {
                if (info.AvatarLevelFrom != info.AvatarLevelTo)
                {
                    stringBuilder.Append(" · Lv.").Append(info.AvatarLevelFrom).Append(" → Lv.").Append(info.AvatarLevelTo);
                }

                stringBuilder.Append(" · A").Append(info.SkillALevelFrom).Append("→").Append(info.SkillALevelTo)
                    .Append(" E").Append(info.SkillELevelFrom).Append("→").Append(info.SkillELevelTo)
                    .Append(" Q").Append(info.SkillQLevelFrom).Append("→").Append(info.SkillQLevelTo);
            }
            else if (entry.Type is CultivateType.CustomZZZAvatarMaterial)
            {
                // 六类技能数值已在正面技能行展示，描述只拼等级行。
                if (info.AvatarLevelFrom != info.AvatarLevelTo)
                {
                    stringBuilder.Append(" · Lv.").Append(info.AvatarLevelFrom).Append(" → Lv.").Append(info.AvatarLevelTo);
                }
            }
            else if (info.WeaponLevelFrom != info.WeaponLevelTo)
            {
                stringBuilder.Append(" · Lv.").Append(info.WeaponLevelFrom).Append(" → Lv.").Append(info.WeaponLevelTo);
            }

            return stringBuilder.ToString();
        }
    }

    public CultivateEntry Entry { get; }

    public CalculableAvatar? Avatar { get; private set; }

    public CalculableWeapon? Weapon { get; private set; }

    public ImmutableArray<CultivateItemView> Items { get; set; }

    public ImmutableArray<MaterialId> RotationalItemIds { get; }

    public bool IsToday { get; }

    public DaysOfWeek DaysOfWeek { get; }

    public string Description { get; }

    // 卡片正面字段：等级行（FromText 为空 = 无等级变化整行隐藏；ToText 为空 = 无目标值，
    // 隐藏箭头，如仅突破提示）、A/E/Q 天赋只读展示，自定义条目无图标时以普攻/战技/爆发
    // 文字替代。均在构造/Create 时定格，见 CultivateSkillDisplay 的注释
    // （不绑 CalculableSkill 的 LocalSetting 回读属性）。
    public string LevelFromText { get; }

    public string LevelToText { get; }

    public IReadOnlyList<CultivateSkillDisplay>? SkillsDisplay { get; private set; }

    // ZZZ 条目翻面编辑：等级与六技能当前/目标值（Create 时从 LevelInformation 定格读入，保存时由 VM 读回）。
    public double ZzzLevelFrom { get; set; }

    public double ZzzLevelTo { get; set; }

    public IReadOnlyList<ZzzSkillEdit>? ZzzSkillEdits { get; private set; }

    /// <summary>绝区零条目（代理人/音擎，真实或自定义）可翻面编辑等级；代理人另有六技能行。</summary>
    public bool IsZzzEditable => Type is CultivateType.ZZZAvatar or CultivateType.CustomZZZAvatarMaterial
        or CultivateType.ZZZWeapon or CultivateType.CustomZZZWeaponMaterial;

    /// <summary>原神自定义材料计划条目（角色/武器）可翻面编辑等级与技能。</summary>
    public bool IsCustomAvatarEditable => Type is CultivateType.CustomAvatarMaterial;

    public bool IsCustomWeaponEditable => Type is CultivateType.CustomWeaponMaterial;

    public double CustomAvatarLevelFrom { get; set; }

    public double CustomAvatarLevelTo { get; set; }

    public double CustomWeaponLevelFrom { get; set; }

    public double CustomWeaponLevelTo { get; set; }

    public IReadOnlyList<ZzzSkillEdit>? CustomSkillEdits { get; private set; }

    public Guid EntryId { get; }

    public CultivateType Type { get; }

    /// <summary>自定义材料计划条目显示「重命名」按钮，其余条目隐藏。</summary>
    public Visibility RenameVisibility { get; }

    // 天赋数值行：当前值靠图标；目标值为空串表示无变化（隐藏箭头与目标值）。
    private static string LevelTargetText(uint from, uint to)
    {
        return from == to ? string.Empty : $"{to}";
    }

    private static IReadOnlyList<CultivateSkillDisplay>? ParseSkillsDisplay(CalculableAvatar avatar, CultivateEntryLevelInformation? levelInformation)
    {
        if (levelInformation is not { } info || avatar.Skills.Length < 3)
        {
            return default;
        }

        uint[] from = [info.SkillALevelFrom, info.SkillELevelFrom, info.SkillQLevelFrom];
        uint[] to = [info.SkillALevelTo, info.SkillELevelTo, info.SkillQLevelTo];
        List<CultivateSkillDisplay> displays = new(3);
        for (int i = 0; i < 3; i++)
        {
            if (avatar.Skills[i] is not CalculableSkill skill)
            {
                return default;
            }

            displays.Add(new CultivateSkillDisplay(skill.Icon, skill.Name, $"{from[i]}", LevelTargetText(from[i], to[i])));
        }

        return displays;
    }

    public static CultivateEntryView Create(CultivateEntry entry, Item item, ImmutableArray<CultivateItemView> items, CalculableAvatar? calculableAvatar = null, CalculableWeapon? calculableWeapon = null, ImmutableDictionary<uint, string>? zzzSkillIcons = null)
    {
        CultivateEntryView view = new(entry, item, items);
        view.Avatar = calculableAvatar;
        view.Weapon = calculableWeapon;

        if (calculableAvatar is not null && entry.Type is CultivateType.AvatarAndSkill)
        {
            view.SkillsDisplay = ParseSkillsDisplay(calculableAvatar, entry.LevelInformation);
        }

        // 自定义角色条目没有真实天赋图标：省略图标，以普攻/战技/爆发文字替代，数值布局与真实条目一致。
        if (entry.Type is CultivateType.CustomAvatarMaterial && entry.LevelInformation is { } customSkillInfo)
        {
            view.SkillsDisplay =
            [
                new(null, CultivateSkillFallbackNameA, $"{customSkillInfo.SkillALevelFrom}", LevelTargetText(customSkillInfo.SkillALevelFrom, customSkillInfo.SkillALevelTo)),
                new(null, CultivateSkillFallbackNameE, $"{customSkillInfo.SkillELevelFrom}", LevelTargetText(customSkillInfo.SkillELevelFrom, customSkillInfo.SkillELevelTo)),
                new(null, CultivateSkillFallbackNameQ, $"{customSkillInfo.SkillQLevelFrom}", LevelTargetText(customSkillInfo.SkillQLevelFrom, customSkillInfo.SkillQLevelTo)),
            ];
        }

        // 绝区零条目：正面六技能行取「我的角色」同款 wiki 技能图标（skill_type 对应：
        // 0 普攻 / 2 闪避 / 6 支援技 / 1 特殊技 / 3 连携技 / 5 核心技，与行序一致，
        // 见 ZZZAvatarViewFactory.BuildSkills）；无图标时维持占位圆展示。
        // 翻面编辑数据从 LevelInformation 定格读入，保存时由 VM 按名称读回。
        if (entry.Type is CultivateType.ZZZAvatar or CultivateType.CustomZZZAvatarMaterial && entry.LevelInformation is { } zzzInfo)
        {
            Uri? attackIcon = ResolveZzzSkillIcon(zzzSkillIcons, 0U);
            Uri? dodgeIcon = ResolveZzzSkillIcon(zzzSkillIcons, 2U);
            Uri? supportIcon = ResolveZzzSkillIcon(zzzSkillIcons, 6U);
            Uri? specialIcon = ResolveZzzSkillIcon(zzzSkillIcons, 1U);
            Uri? chainIcon = ResolveZzzSkillIcon(zzzSkillIcons, 3U);
            Uri? coreIcon = ResolveZzzSkillIcon(zzzSkillIcons, 5U);

            view.ZzzLevelFrom = zzzInfo.AvatarLevelFrom;
            view.ZzzLevelTo = zzzInfo.AvatarLevelTo;
            view.ZzzSkillEdits =
            [
                new(ZzzSkillNameAttack, zzzInfo.ZzzSkillAttackFrom, zzzInfo.ZzzSkillAttackTo, ZzzSkillLevelRules.MaxSkillLevel),
                new(ZzzSkillNameDodge, zzzInfo.ZzzSkillDodgeFrom, zzzInfo.ZzzSkillDodgeTo, ZzzSkillLevelRules.MaxSkillLevel),
                new(ZzzSkillNameSupport, zzzInfo.ZzzSkillSupportFrom, zzzInfo.ZzzSkillSupportTo, ZzzSkillLevelRules.MaxSkillLevel),
                new(ZzzSkillNameSpecial, zzzInfo.ZzzSkillSpecialFrom, zzzInfo.ZzzSkillSpecialTo, ZzzSkillLevelRules.MaxSkillLevel),
                new(ZzzSkillNameChain, zzzInfo.ZzzSkillChainFrom, zzzInfo.ZzzSkillChainTo, ZzzSkillLevelRules.MaxSkillLevel),
                new(ZzzSkillNameCore, zzzInfo.ZzzSkillCoreFrom, zzzInfo.ZzzSkillCoreTo, ZzzSkillLevelRules.MaxCoreSkillLevel),
            ];

            view.SkillsDisplay =
            [
                new(attackIcon, ZzzSkillNameAttack, $"{zzzInfo.ZzzSkillAttackFrom}", LevelTargetText(zzzInfo.ZzzSkillAttackFrom, zzzInfo.ZzzSkillAttackTo)) { PlaceholderIcon = attackIcon is null },
                new(dodgeIcon, ZzzSkillNameDodge, $"{zzzInfo.ZzzSkillDodgeFrom}", LevelTargetText(zzzInfo.ZzzSkillDodgeFrom, zzzInfo.ZzzSkillDodgeTo)) { PlaceholderIcon = dodgeIcon is null },
                new(supportIcon, ZzzSkillNameSupport, $"{zzzInfo.ZzzSkillSupportFrom}", LevelTargetText(zzzInfo.ZzzSkillSupportFrom, zzzInfo.ZzzSkillSupportTo)) { PlaceholderIcon = supportIcon is null },
                new(specialIcon, ZzzSkillNameSpecial, $"{zzzInfo.ZzzSkillSpecialFrom}", LevelTargetText(zzzInfo.ZzzSkillSpecialFrom, zzzInfo.ZzzSkillSpecialTo)) { PlaceholderIcon = specialIcon is null },
                new(chainIcon, ZzzSkillNameChain, $"{zzzInfo.ZzzSkillChainFrom}", LevelTargetText(zzzInfo.ZzzSkillChainFrom, zzzInfo.ZzzSkillChainTo)) { PlaceholderIcon = chainIcon is null },
                new(coreIcon, ZzzSkillNameCore, $"{zzzInfo.ZzzSkillCoreFrom}", LevelTargetText(zzzInfo.ZzzSkillCoreFrom, zzzInfo.ZzzSkillCoreTo)) { PlaceholderIcon = coreIcon is null },
            ];
        }

        // 绝区零音擎条目（真实/自定义）：只有等级行可编辑，复用同一组 ZzzLevelFrom/To 字段。
        if (entry.Type is CultivateType.ZZZWeapon or CultivateType.CustomZZZWeaponMaterial && entry.LevelInformation is { } zzzWeaponInfo)
        {
            view.ZzzLevelFrom = zzzWeaponInfo.WeaponLevelFrom;
            view.ZzzLevelTo = zzzWeaponInfo.WeaponLevelTo;
        }

        // 原神自定义角色条目：翻面编辑角色等级 + A/E/Q 天赋等级。
        if (entry.Type is CultivateType.CustomAvatarMaterial && entry.LevelInformation is { } customAvatarInfo)
        {
            view.CustomAvatarLevelFrom = customAvatarInfo.AvatarLevelFrom;
            view.CustomAvatarLevelTo = customAvatarInfo.AvatarLevelTo;
            view.CustomSkillEdits =
            [
                new(GenshinSkillNameA, customAvatarInfo.SkillALevelFrom, customAvatarInfo.SkillALevelTo, GenshinCustomSkillMaxLevel),
                new(GenshinSkillNameE, customAvatarInfo.SkillELevelFrom, customAvatarInfo.SkillELevelTo, GenshinCustomSkillMaxLevel),
                new(GenshinSkillNameQ, customAvatarInfo.SkillQLevelFrom, customAvatarInfo.SkillQLevelTo, GenshinCustomSkillMaxLevel),
            ];
        }

        // 原神自定义武器条目：翻面编辑武器等级。
        if (entry.Type is CultivateType.CustomWeaponMaterial && entry.LevelInformation is { } customWeaponInfo)
        {
            view.CustomWeaponLevelFrom = customWeaponInfo.WeaponLevelFrom;
            view.CustomWeaponLevelTo = customWeaponInfo.WeaponLevelTo;
        }

        if (calculableAvatar is not null && entry.LevelInformation is { } levelInfo)
        {
            calculableAvatar.LevelCurrent = levelInfo.AvatarLevelFrom;
            calculableAvatar.LevelTarget = levelInfo.AvatarLevelTo;
            calculableAvatar.IsPromoted = levelInfo.AvatarIsPromoting;

            if (calculableAvatar.Skills is [{ } skillA, { } skillE, { } skillQ, ..])
            {
                skillA.LevelCurrent = levelInfo.SkillALevelFrom;
                skillA.LevelTarget = levelInfo.SkillALevelTo;
                skillE.LevelCurrent = levelInfo.SkillELevelFrom;
                skillE.LevelTarget = levelInfo.SkillELevelTo;
                skillQ.LevelCurrent = levelInfo.SkillQLevelFrom;
                skillQ.LevelTarget = levelInfo.SkillQLevelTo;
            }
        }

        if (calculableWeapon is not null && entry.LevelInformation is { } weaponLevelInfo)
        {
            calculableWeapon.LevelCurrent = weaponLevelInfo.WeaponLevelFrom;
            calculableWeapon.LevelTarget = weaponLevelInfo.WeaponLevelTo;
            calculableWeapon.IsPromoted = weaponLevelInfo.WeaponIsPromoting;
        }

        return view;
    }

    /// <summary>按 skill_type 取绝区零技能图标；映射缺失或 URL 非法时返回 null（条目卡用占位圆）。</summary>
    private static Uri? ResolveZzzSkillIcon(ImmutableDictionary<uint, string>? skillIcons, uint skillType)
    {
        if (skillIcons is null || !skillIcons.TryGetValue(skillType, out string? icon) || string.IsNullOrEmpty(icon))
        {
            return null;
        }

        return Uri.TryCreate(icon, UriKind.Absolute, out Uri? uri) ? uri : null;
    }
}
