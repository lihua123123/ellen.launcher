// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using CommunityToolkit.WinUI.Collections;
using System.Collections.Immutable;

namespace Ellen.Launcher.ViewModel.AvatarProperty;

[SuppressMessage("", "SA1202")]
public static class AvatarPropertySortDescriptions
{
    private static readonly SortDescription LevelNumber = new(nameof(AvatarView.LevelNumber), SortDirection.Descending);
    private static readonly SortDescription Quality = new(nameof(AvatarView.Quality), SortDirection.Descending);
    private static readonly SortDescription Element = new(nameof(AvatarView.Element), SortDirection.Descending);
    private static readonly SortDescription Id = new(nameof(AvatarView.Id), SortDirection.Descending);
    private static readonly SortDescription ActivatedConstellationCount = new(nameof(AvatarView.ActivatedConstellationCount), SortDirection.Descending);
    private static readonly SortDescription ZZZRank = new(nameof(AvatarView.ZZZRank), SortDirection.Descending);
    private static readonly SortDescription FetterLevel = new(nameof(AvatarView.FetterLevel), SortDirection.Descending);
    private static readonly SortDescription MaxHp = new(nameof(AvatarView.MaxHp), SortDirection.Descending);
    private static readonly SortDescription CurAttack = new(nameof(AvatarView.CurAttack), SortDirection.Descending);
    private static readonly SortDescription CurDefense = new(nameof(AvatarView.CurDefense), SortDirection.Descending);
    private static readonly SortDescription ElementMastery = new(nameof(AvatarView.ElementMastery), SortDirection.Descending);

    // 旅行者（空/荧 × 7 元素共 14 个条目）钉在列表最末尾：升序使 false（非旅行者）在前。
    // 仅加到显式排序数组；Default 模式保持空（源顺序在 SummaryFactory 里已置底），
    // 因为单 bool 键走 AdvancedCollectionView 的不稳定排序会打乱其余角色的相对顺序。
    // ZZZ 代理人该值恒为 false，共用数组不改变绝区零排序；ZZZ 专用数组不带这一键。
    private static readonly SortDescription TravelerLast = new(nameof(AvatarView.IsTraveler), SortDirection.Ascending);

    private static readonly ImmutableArray<SortDescription> DefaultSortDescriptions = [];

    private static readonly ImmutableArray<SortDescription> LevelNumberSortDescriptions =
    [
        TravelerLast,
        LevelNumber,
        Quality,
        Element,
        Id
    ];

    private static readonly ImmutableArray<SortDescription> QualitySortDescriptions =
    [
        TravelerLast,
        Quality,
        LevelNumber,
        Element,
        Id
    ];

    private static readonly ImmutableArray<SortDescription> ActivatedConstellationCountSortDescriptions =
    [
        TravelerLast,
        ActivatedConstellationCount,
        LevelNumber,
        Quality,
        Element,
        Id
    ];

    private static readonly ImmutableArray<SortDescription> ZZZRankSortDescriptions =
    [
        ZZZRank,
        LevelNumber,
        Quality,
        Element,
        Id
    ];

    private static readonly ImmutableArray<SortDescription> FetterLevelSortDescriptions =
    [
        TravelerLast,
        FetterLevel,
        LevelNumber,
        Quality,
        Element,
        Id
    ];

    private static readonly ImmutableArray<SortDescription> MaxHpSortDescriptions =
    [
        TravelerLast,
        MaxHp,
        LevelNumber,
        Quality,
        Element,
        Id
    ];

    private static readonly ImmutableArray<SortDescription> CurAttackSortDescriptions =
    [
        TravelerLast,
        CurAttack,
        LevelNumber,
        Quality,
        Element,
        Id
    ];

    private static readonly ImmutableArray<SortDescription> CurDefenseSortDescriptions =
    [
        TravelerLast,
        CurDefense,
        LevelNumber,
        Quality,
        Element,
        Id
    ];

    private static readonly ImmutableArray<SortDescription> ElementMasterySortDescriptions =
    [
        TravelerLast,
        ElementMastery,
        LevelNumber,
        Quality,
        Element,
        Id
    ];

    public static ImmutableArray<SortDescription> Get(AvatarPropertySortDescriptionKind kind)
    {
        return kind switch
        {
            AvatarPropertySortDescriptionKind.LevelNumber => LevelNumberSortDescriptions,
            AvatarPropertySortDescriptionKind.Quality => QualitySortDescriptions,
            AvatarPropertySortDescriptionKind.ActivatedConstellationCount => ActivatedConstellationCountSortDescriptions,
            AvatarPropertySortDescriptionKind.FetterLevel => FetterLevelSortDescriptions,
            AvatarPropertySortDescriptionKind.MaxHp => MaxHpSortDescriptions,
            AvatarPropertySortDescriptionKind.CurAttack => CurAttackSortDescriptions,
            AvatarPropertySortDescriptionKind.CurDefense => CurDefenseSortDescriptions,
            AvatarPropertySortDescriptionKind.ElementMastery => ElementMasterySortDescriptions,
            AvatarPropertySortDescriptionKind.ZZZActivatedConstellationCount => ZZZRankSortDescriptions,
            AvatarPropertySortDescriptionKind.ZZZElementMastery => ElementMasterySortDescriptions,
            _ => DefaultSortDescriptions,
        };
    }
}