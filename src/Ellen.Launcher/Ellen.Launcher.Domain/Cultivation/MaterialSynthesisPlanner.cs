using System;
using System.Collections.Generic;
using System.Linq;

namespace Ellen.Launcher.Domain.Cultivation;

public enum MaterialSynthesisCategory : byte
{
    None = 0,
    ElementalCrystal,
    CharacterTalent,
    WeaponAscension,
    CharacterAndWeaponEnhancement,

    /// <summary>
    /// 绝区零材料 3合1/1分3（丁尼定价 100/300）。
    /// 与原神类别不同：允许按缺口方向逆向拆解（1分3），费用与正向合成相同。
    /// </summary>
    ZzzStandard,
}

public readonly record struct MaterialSynthesisStock(
    uint ItemId,
    uint SeriesId,
    uint RequiredCount,
    uint CurrentCount);

public readonly record struct MaterialSynthesisRecipe(
    uint ResultId,
    uint MaterialId,
    uint MaterialCount,
    uint ResultCount,
    uint MoraCost,
    MaterialSynthesisCategory Category);

public sealed class MaterialSynthesisPreview
{
    internal MaterialSynthesisPreview(Dictionary<uint, uint> currentCounts, ulong moraCost)
    {
        CurrentCounts = currentCounts;
        MoraCost = moraCost;
    }

    public IReadOnlyDictionary<uint, uint> CurrentCounts { get; }

    public ulong MoraCost { get; }
}

public static class MaterialSynthesisPlanner
{
    public static MaterialSynthesisPreview CreatePreview(
        IEnumerable<MaterialSynthesisStock> stocks,
        IEnumerable<MaterialSynthesisRecipe> recipes)
    {
        ArgumentNullException.ThrowIfNull(stocks);
        ArgumentNullException.ThrowIfNull(recipes);

        Dictionary<uint, StockState> stockById = [];
        foreach (MaterialSynthesisStock stock in stocks)
        {
            stockById[stock.ItemId] = new(stock);
        }

        Dictionary<uint, MaterialSynthesisRecipe> candidatesByResult = [];
        HashSet<uint> ambiguousResults = [];
        foreach (MaterialSynthesisRecipe recipe in recipes)
        {
            // An ambiguous result is safer to leave unchanged than to synthesize using an arbitrary recipe.
            if (ambiguousResults.Contains(recipe.ResultId))
            {
                continue;
            }

            if (!candidatesByResult.TryAdd(recipe.ResultId, recipe))
            {
                candidatesByResult.Remove(recipe.ResultId);
                ambiguousResults.Add(recipe.ResultId);
            }
        }

        Dictionary<uint, MaterialSynthesisRecipe> validRecipes = [];
        foreach ((uint resultId, MaterialSynthesisRecipe recipe) in candidatesByResult)
        {
            if (!IsStructurallyValid(recipe, stockById)
                || recipe.Category is MaterialSynthesisCategory.None
                || !TryGetSynthesisDepth(recipe.ResultId, recipe.Category, candidatesByResult, stockById, [], out int depth)
                || !IsMoraCostValid(recipe.Category, depth, recipe.MoraCost))
            {
                continue;
            }

            validRecipes[resultId] = recipe;
        }

        // 绝区零 1分3：把「3 低 → 1 高」配方按原料档位反向索引，供主循环在正向合成
        // 不可行（低档原料不足且无法再生产）时，逆向消耗高档富余拆出低档。
        // 仅 ZzzStandard 类别登记；原神配方不在此表，逆向路径完全不触发，行为零变化。
        Dictionary<uint, MaterialSynthesisRecipe> decompositionsByMaterialId = [];
        foreach (MaterialSynthesisRecipe recipe in validRecipes.Values)
        {
            if (recipe.Category is MaterialSynthesisCategory.ZzzStandard)
            {
                decompositionsByMaterialId.TryAdd(recipe.MaterialId, recipe);
            }
        }

        ulong totalMora = 0;
        HashSet<uint> recursionPath = [];
        foreach (StockState target in stockById.Values
            .OrderByDescending(item => GetSynthesisDepth(item.Stock.ItemId, validRecipes, stockById))
            .ThenBy(static item => item.Stock.ItemId))
        {
            if (target.CurrentCount < target.Stock.RequiredCount
                && TryGetRecipe(target.Stock.ItemId, validRecipes, stockById, out MaterialSynthesisRecipe recipe, out StockState ingredient))
            {
                ulong shortage = target.Stock.RequiredCount - target.CurrentCount;
                ulong batchesNeeded = DivideRoundUp(shortage, recipe.ResultCount);
                batchesNeeded = Math.Min(batchesNeeded, uint.MaxValue - target.CurrentCount);

                ulong availableIngredient = EnsureFreeIngredients(
                    ingredient,
                    batchesNeeded * recipe.MaterialCount,
                    validRecipes,
                    stockById,
                    recursionPath,
                    ref totalMora);
                ulong batches = Math.Min(batchesNeeded, availableIngredient / recipe.MaterialCount);
                if (batches > 0)
                {
                    ingredient.CurrentCount -= (uint)(batches * recipe.MaterialCount);
                    target.CurrentCount += (uint)(batches * recipe.ResultCount);
                    totalMora = AddMoraCost(totalMora, batches, recipe.MoraCost);
                }
            }

            if (target.CurrentCount < target.Stock.RequiredCount
                && decompositionsByMaterialId.TryGetValue(target.Stock.ItemId, out MaterialSynthesisRecipe decompose)
                && stockById.TryGetValue(decompose.ResultId, out StockState? decomposeSource))
            {
                ulong shortage = target.Stock.RequiredCount - target.CurrentCount;
                // 逆向使用「3 低 → 1 高」配方：每批消耗 ResultCount(=1) 个高档，产出 MaterialCount(=3) 个低档。
                // 超出缺口的余数会留在库存中（游戏内 1分3 固定产出 3 个，无法只拆一半）。
                ulong batchesNeeded = DivideRoundUp(shortage, decompose.MaterialCount);
                batchesNeeded = Math.Min(batchesNeeded, uint.MaxValue - target.CurrentCount);

                ulong availableSource = EnsureDecomposableCounts(
                    decomposeSource,
                    batchesNeeded * decompose.ResultCount,
                    decompositionsByMaterialId,
                    stockById,
                    recursionPath,
                    ref totalMora);
                ulong batches = Math.Min(batchesNeeded, availableSource / decompose.ResultCount);
                if (batches > 0)
                {
                    decomposeSource.CurrentCount -= (uint)(batches * decompose.ResultCount);
                    target.CurrentCount += (uint)(batches * decompose.MaterialCount);
                    totalMora = AddMoraCost(totalMora, batches, decompose.MoraCost);
                }
            }
        }

        Dictionary<uint, uint> results = [];
        foreach ((uint itemId, StockState stock) in stockById)
        {
            results[itemId] = stock.CurrentCount;
        }

        return new(results, totalMora);
    }

    private static bool IsStructurallyValid(
        MaterialSynthesisRecipe recipe,
        Dictionary<uint, StockState> stocks)
    {
        return recipe.ResultCount is 1
            && recipe.MaterialCount is 3
            && recipe.MoraCost > 0
            && stocks.TryGetValue(recipe.ResultId, out StockState? result)
            && stocks.TryGetValue(recipe.MaterialId, out StockState? material)
            && (result.Stock.SeriesId is 0
                || material.Stock.SeriesId is 0
                || result.Stock.SeriesId == material.Stock.SeriesId);
    }

    private static bool TryGetSynthesisDepth(
        uint resultId,
        MaterialSynthesisCategory expectedCategory,
        Dictionary<uint, MaterialSynthesisRecipe> recipes,
        Dictionary<uint, StockState> stocks,
        HashSet<uint> recursionPath,
        out int depth)
    {
        depth = 0;
        if (!recipes.TryGetValue(resultId, out MaterialSynthesisRecipe recipe)
            || !IsStructurallyValid(recipe, stocks)
            || recipe.Category != expectedCategory
            || !recursionPath.Add(resultId))
        {
            return false;
        }

        try
        {
            depth = 1;
            if (recipes.ContainsKey(recipe.MaterialId))
            {
                if (!TryGetSynthesisDepth(recipe.MaterialId, expectedCategory, recipes, stocks, recursionPath, out int sourceDepth))
                {
                    depth = 0;
                    return false;
                }

                depth += sourceDepth;
            }

            return true;
        }
        finally
        {
            recursionPath.Remove(resultId);
        }
    }

    private static ulong EnsureFreeIngredients(
        StockState item,
        ulong requiredFree,
        Dictionary<uint, MaterialSynthesisRecipe> recipes,
        Dictionary<uint, StockState> stocks,
        HashSet<uint> recursionPath,
        ref ulong totalMora)
    {
        ulong free = item.CurrentCount > item.Stock.RequiredCount
            ? item.CurrentCount - item.Stock.RequiredCount
            : 0;
        if (free >= requiredFree
            || !TryGetRecipe(item.Stock.ItemId, recipes, stocks, out MaterialSynthesisRecipe recipe, out StockState ingredient)
            || !recursionPath.Add(item.Stock.ItemId))
        {
            return free;
        }

        try
        {
            ulong ownShortage = item.Stock.RequiredCount > item.CurrentCount
                ? item.Stock.RequiredCount - item.CurrentCount
                : 0;
            ulong outputsToCreate = ownShortage + requiredFree - free;
            ulong batchesNeeded = DivideRoundUp(outputsToCreate, recipe.ResultCount);
            batchesNeeded = Math.Min(batchesNeeded, uint.MaxValue - item.CurrentCount);

            ulong availableIngredient = EnsureFreeIngredients(
                ingredient,
                batchesNeeded * recipe.MaterialCount,
                recipes,
                stocks,
                recursionPath,
                ref totalMora);
            ulong batches = Math.Min(batchesNeeded, availableIngredient / recipe.MaterialCount);
            if (batches > 0)
            {
                ingredient.CurrentCount -= (uint)(batches * recipe.MaterialCount);
                item.CurrentCount += (uint)(batches * recipe.ResultCount);
                totalMora = AddMoraCost(totalMora, batches, recipe.MoraCost);
            }

            return item.CurrentCount > item.Stock.RequiredCount
                ? item.CurrentCount - item.Stock.RequiredCount
                : 0;
        }
        finally
        {
            recursionPath.Remove(item.Stock.ItemId);
        }
    }

    /// <summary>
    /// 为逆向拆解凑够 <paramref name="item"/> 的富余数量（仅消耗自身需求之外的存量），
    /// 富余不足时递归拆解更高档补足。只产出、不消耗 <paramref name="item"/> 自身的应需数量。
    /// </summary>
    private static ulong EnsureDecomposableCounts(
        StockState item,
        ulong requiredFree,
        Dictionary<uint, MaterialSynthesisRecipe> decompositionsByMaterialId,
        Dictionary<uint, StockState> stocks,
        HashSet<uint> recursionPath,
        ref ulong totalMora)
    {
        ulong free = item.CurrentCount > item.Stock.RequiredCount
            ? item.CurrentCount - item.Stock.RequiredCount
            : 0;
        if (free >= requiredFree
            || !decompositionsByMaterialId.TryGetValue(item.Stock.ItemId, out MaterialSynthesisRecipe decompose)
            || !stocks.TryGetValue(decompose.ResultId, out StockState? source)
            || !recursionPath.Add(item.Stock.ItemId))
        {
            return free;
        }

        try
        {
            ulong batchesNeeded = DivideRoundUp(requiredFree - free, decompose.MaterialCount);
            batchesNeeded = Math.Min(batchesNeeded, uint.MaxValue - item.CurrentCount);

            ulong availableSource = EnsureDecomposableCounts(
                source,
                batchesNeeded * decompose.ResultCount,
                decompositionsByMaterialId,
                stocks,
                recursionPath,
                ref totalMora);
            ulong batches = Math.Min(batchesNeeded, availableSource / decompose.ResultCount);
            if (batches > 0)
            {
                source.CurrentCount -= (uint)(batches * decompose.ResultCount);
                item.CurrentCount += (uint)(batches * decompose.MaterialCount);
                totalMora = AddMoraCost(totalMora, batches, decompose.MoraCost);
            }

            return item.CurrentCount > item.Stock.RequiredCount
                ? item.CurrentCount - item.Stock.RequiredCount
                : 0;
        }
        finally
        {
            recursionPath.Remove(item.Stock.ItemId);
        }
    }

    private static bool TryGetRecipe(
        uint resultId,
        Dictionary<uint, MaterialSynthesisRecipe> recipes,
        Dictionary<uint, StockState> stocks,
        out MaterialSynthesisRecipe recipe,
        out StockState ingredient)
    {
        recipe = default;
        ingredient = default!;

        if (!recipes.TryGetValue(resultId, out MaterialSynthesisRecipe candidate)
            || !stocks.TryGetValue(candidate.MaterialId, out StockState? source)
            || !stocks.TryGetValue(candidate.ResultId, out StockState? result)
            || (result.Stock.SeriesId is not 0
                && source.Stock.SeriesId is not 0
                && result.Stock.SeriesId != source.Stock.SeriesId))
        {
            return false;
        }

        recipe = candidate;
        ingredient = source;
        return true;
    }

    private static int GetSynthesisDepth(
        uint resultId,
        Dictionary<uint, MaterialSynthesisRecipe> recipes,
        Dictionary<uint, StockState> stocks)
    {
        return recipes.TryGetValue(resultId, out MaterialSynthesisRecipe recipe)
            && recipe.Category is not MaterialSynthesisCategory.None
            && TryGetSynthesisDepth(resultId, recipe.Category, recipes, stocks, [], out int depth)
                ? depth
                : 0;
    }

    private static bool IsMoraCostValid(MaterialSynthesisCategory category, int depth, uint moraCost)
    {
        /* 角色与武器培养素材在游戏内有两套费用表：普通怪物掉落为 25/50（深度 1/2），
           精英怪物掉落为 50/125；四阶家族（深度 3）均为 125。
           因此按深度校验时允许对应档位的两个合法取值，其余类别费用唯一。 */
        return (category, depth) switch
        {
            (MaterialSynthesisCategory.ElementalCrystal, 1) => moraCost is 300,
            (MaterialSynthesisCategory.ElementalCrystal, 2) => moraCost is 900,
            (MaterialSynthesisCategory.ElementalCrystal, 3) => moraCost is 2700,
            (MaterialSynthesisCategory.CharacterTalent, 1) => moraCost is 175,
            (MaterialSynthesisCategory.CharacterTalent, 2) => moraCost is 550,
            (MaterialSynthesisCategory.WeaponAscension, 1) => moraCost is 125,
            (MaterialSynthesisCategory.WeaponAscension, 2) => moraCost is 350,
            (MaterialSynthesisCategory.WeaponAscension, 3) => moraCost is 1075,
            (MaterialSynthesisCategory.CharacterAndWeaponEnhancement, 1) => moraCost is 25 or 50,
            (MaterialSynthesisCategory.CharacterAndWeaponEnhancement, 2) => moraCost is 50 or 125,
            (MaterialSynthesisCategory.CharacterAndWeaponEnhancement, 3) => moraCost is 125,
            (MaterialSynthesisCategory.ZzzStandard, 1) => moraCost is 100,
            (MaterialSynthesisCategory.ZzzStandard, 2) => moraCost is 300,
            _ => false,
        };
    }

    private static ulong AddMoraCost(ulong current, ulong batches, uint unitCost)
    {
        ulong cost = batches * unitCost;
        return ulong.MaxValue - current < cost ? ulong.MaxValue : current + cost;
    }

    private static ulong DivideRoundUp(ulong value, uint divisor)
    {
        return (value + divisor - 1) / divisor;
    }

    private sealed class StockState(MaterialSynthesisStock stock)
    {
        public MaterialSynthesisStock Stock { get; } = stock;

        public uint CurrentCount { get; set; } = stock.CurrentCount;
    }
}
