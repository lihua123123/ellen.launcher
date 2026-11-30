// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Model.Entity;
using Ellen.Launcher.Service.Cultivation.Offline;
using Ellen.Launcher.Web.Hoyolab.Takumi.Event.ZZZCalculate;
using Ellen.Launcher.Web.Hoyolab.Takumi.GameRecord.ZZZ;
using System.Collections.Immutable;
using CalculateItem = Ellen.Launcher.Web.Hoyolab.Takumi.Event.Calculate.Item;

namespace Ellen.Launcher.Service.Cultivation;

public interface IZZZCultivationMetadataService
{
    ValueTask<ImmutableArray<ZZZCalculateAvatarBasic>> GetAvatarListAsync(CancellationToken token = default);

    ValueTask<(bool Succeed, ImmutableArray<CalculateItem> Items)> CalcAvatarAsync(uint avatarId, CancellationToken token = default);

    /// <summary>
    /// 自定义代理人材料计划：用参考代理人 + 用户模板调云端 avatar_calc，再按所选材料族重映射消耗。
    /// </summary>
    ValueTask<(bool Succeed, ImmutableArray<CalculateItem> Items)> CalcCustomAvatarPlanAsync(ZZZCustomMaterialPlanResult.AvatarPlan plan, CancellationToken token = default);

    /// <summary>
    /// 自定义音擎材料计划：avatar 消耗置零 + 参考音擎 weapon_info 调云端 avatar_calc，再按所选组件族重映射消耗。
    /// </summary>
    ValueTask<(bool Succeed, ImmutableArray<CalculateItem> Items)> CalcCustomWeaponPlanAsync(ZZZCustomMaterialPlanResult.WeaponPlan plan, CancellationToken token = default);

    ValueTask<ZZZCultivationMetadataContext> GetContextAsync(CancellationToken token = default);

    ValueTask SyncInventoryAsync(CultivateProject project, CancellationToken token = default);

    /// <summary>
    /// 收割「我的角色→养成计算」直连计算器链路的 avatar_calc 消耗（代理人/音擎/技能材料）
    /// 与音擎展示信息（游戏记录 weapon 对象），落盘到养成材料缓存。
    /// 该链路不经过 <see cref="CalcAvatarAsync"/>，必须显式收割，否则条目卡材料显示「？？？」。
    /// </summary>
    ValueTask HarvestMaterialsAsync(ZZZAvatarCalcConsumption consumption, ZZZWeapon? weapon = null, CancellationToken token = default);
}
