// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Domain.Cultivation;
using Ellen.Launcher.Model.Intrinsic;
using Ellen.Launcher.Model.Metadata;
using Ellen.Launcher.Model.Metadata.Item;
using Ellen.Launcher.Model.Primitive;
using Ellen.Launcher.ViewModel.Cultivation;
using System.Collections;
using System.Collections.Immutable;
using System.Collections.ObjectModel;

namespace Ellen.Launcher.Service.Cultivation;

public sealed partial class StatisticsCultivateItemCollection : ICollection<StatisticsCultivateItem>
{
    // 绝区零丁尼（稀有度 B）：自动合成的转化消耗在没有摩拉条目时记在丁尼条目上。
    private const uint ZzzDennyItemId = 10U;

    private readonly List<StatisticsCultivateItem> items = [];
    private readonly Dictionary<uint, StatisticsCultivateItem> itemsById;

    public StatisticsCultivateItemCollection(Dictionary<uint, StatisticsCultivateItem> items)
    {
        itemsById = items;
        foreach ((_, StatisticsCultivateItem item) in items)
        {
            this.items.Add(item);
        }

        this.items.Sort(StatisticsCultivateItemComparer.Shared);
    }

    public ulong AutoSynthesize(ImmutableDictionary<MaterialId, Combine> combineMap)
    {
        ImmutableArray<MaterialSynthesisStock>.Builder stocks = ImmutableArray.CreateBuilder<MaterialSynthesisStock>(itemsById.Count);
        foreach (StatisticsCultivateItem item in itemsById.Values)
        {
            // 系列号用「Id ÷ 100」（与合成表构建的家族分组同一口径）：同族各档位才能通过
            // 规划器的同系列校验。此前误传稀有度 Rank——同族档位 Rank 必然不同（绿/蓝/紫/橙），
            // 导致所有 3合1 配方被跨系列判据作废，合成静默无效（原神与绝区零双双命中）。
            stocks.Add(new(item.Inner.Id, item.Inner.Id.Value / 100, item.Count, item.Current));
        }

        ImmutableArray<MaterialSynthesisRecipe>.Builder recipes = ImmutableArray.CreateBuilder<MaterialSynthesisRecipe>();
        foreach (Combine candidate in combineMap.Values)
        {
            if (candidate.RecipeType is RecipeType.RECIPE_TYPE_COMBINE && candidate.Materials.Length is 1)
            {
                // Prefer the result material's category; fall back to the ingredient's category so that
                // materials missing from the local metadata (e.g. newly added element gems) still synthesize.
                MaterialSynthesisCategory category = MapSynthesisCategory(GetTypeDescription(candidate.Result.Id))
                    ?? MapSynthesisCategory(GetTypeDescription(candidate.Materials[0].Id))
                    ?? MaterialSynthesisCategory.None;
                if (category is MaterialSynthesisCategory.CharacterAndWeaponEnhancement && candidate.Cost is 100U or 300U)
                {
                    // 绝区零 3合1/1分3 的丁尼定价（100/300）；原神「角色与武器培养素材」费用固定为
                    // 25/50/125，不会落入此判据。ZzzStandard 类别允许规划器按缺口方向逆向拆解（1分3）。
                    category = MaterialSynthesisCategory.ZzzStandard;
                }

                recipes.Add(new(
                    candidate.Result.Id,
                    candidate.Materials[0].Id,
                    candidate.Materials[0].Count,
                    candidate.Result.Count,
                    candidate.Cost,
                    category));
            }
        }

        MaterialSynthesisPreview preview = MaterialSynthesisPlanner.CreatePreview(stocks, recipes);
        foreach (StatisticsCultivateItem item in itemsById.Values)
        {
            if (preview.CurrentCounts.TryGetValue(item.Inner.Id, out uint currentCount))
            {
                item.Current = currentCount;
            }
        }

        if (preview.MoraCost > 0)
        {
            // 原神扣摩拉；绝区零没有摩拉条目，扣丁尼。
            uint costItemId = itemsById.ContainsKey(MaterialIds.Mora) ? MaterialIds.Mora : ZzzDennyItemId;
            if (itemsById.TryGetValue(costItemId, out StatisticsCultivateItem? costItem))
            {
                uint extraCost = preview.MoraCost > uint.MaxValue ? uint.MaxValue : (uint)preview.MoraCost;
                costItem.Count = extraCost >= uint.MaxValue - costItem.Count ? uint.MaxValue : costItem.Count + extraCost;
            }
        }

        return preview.MoraCost;
    }

    private string? GetTypeDescription(uint itemId)
    {
        return itemsById.TryGetValue(itemId, out StatisticsCultivateItem? item) ? item.Inner.TypeDescription : null;
    }

    private static MaterialSynthesisCategory? MapSynthesisCategory(string? typeDescription)
    {
        if (typeDescription is null)
        {
            return null;
        }

        // 原神元数据的 TypeDescription 恒为中文；绝区零收割材料写入的是本地化资源值
        // （HarvestMaterial 用 SH 键取值），且会随写入时的语言持久化在材料缓存里，
        // 因此除中文字面量外还要匹配资源值，否则非中文语言下配方全部失配、合成静默失效。
        if (typeDescription is "角色与武器培养素材"
            || string.Equals(typeDescription, SH.ModelMetadataMaterialCharacterAndWeaponEnhancementMaterial, StringComparison.Ordinal))
        {
            return MaterialSynthesisCategory.CharacterAndWeaponEnhancement;
        }

        return typeDescription switch
        {
            "角色突破素材" => MaterialSynthesisCategory.ElementalCrystal,
            "角色天赋素材" => MaterialSynthesisCategory.CharacterTalent,
            "武器突破素材" => MaterialSynthesisCategory.WeaponAscension,
            _ => null,
        };
    }

    public int Count
    {
        get => items.Count;
    }

    public bool IsReadOnly
    {
        get => ((ICollection<StatisticsCultivateItem>)items).IsReadOnly;
    }

    public void SortAsIncompleteFirst()
    {
        // .OrderBy(item => item.IsFinished)
        // .ThenByDescending(item => item.IsToday)
        // .ThenBy(item => item.Inner.Id, MaterialIdComparer.Shared)
        items.Sort(static (x, y) =>
        {
            int result = x.IsFinished.CompareTo(y.IsFinished);
            if (result is not 0)
            {
                return result;
            }

            result = y.IsToday.CompareTo(x.IsToday);
            if (result is not 0)
            {
                return result;
            }

            return MaterialIdComparer.Shared.Compare(x.Inner.Id, y.Inner.Id);
        });
    }

    public ObservableCollection<StatisticsCultivateItem> ToObservableCollection()
    {
        List<StatisticsCultivateItem> results = [];
        foreach (StatisticsCultivateItem item in items)
        {
            if (item.ExcludedFromPresentation)
            {
                continue;
            }

            results.Add(item);
        }

        return results.ToObservableCollection();
    }

    public IEnumerator<StatisticsCultivateItem> GetEnumerator()
    {
        return items.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return ((IEnumerable)items).GetEnumerator();
    }

    public void Add(StatisticsCultivateItem item)
    {
        items.Add(item);
    }

    public void Clear()
    {
        items.Clear();
    }

    public bool Contains(StatisticsCultivateItem item)
    {
        return items.Contains(item);
    }

    public void CopyTo(StatisticsCultivateItem[] array, int arrayIndex)
    {
        items.CopyTo(array, arrayIndex);
    }

    public bool Remove(StatisticsCultivateItem item)
    {
        return items.Remove(item);
    }
}