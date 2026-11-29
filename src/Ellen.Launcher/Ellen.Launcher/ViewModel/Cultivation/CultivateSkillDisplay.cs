// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Ellen.Launcher.ViewModel.Cultivation;

// 养成卡片正面「天赋图标 + 数值」行的只读展示模型。
// 数值在 CultivateEntryView.Create 时从 CultivateEntryLevelInformation 一次性定格，
// 不绑 CalculableSkill.LevelCurrent/LevelTarget —— 它们的 getter 走全局 LocalSetting
// 键，多个条目会互相覆盖（最后创建的条目值会污染所有卡片）。
// Icon 为 null 且非占位时（自定义角色条目没有真实天赋图标），模板以 Name 文本（普攻/战技/爆发）替代图标；
// PlaceholderIcon 为 true 时（绝区零条目，API 无技能图标），模板以占位圆替代图标。
// LevelTo 为空串表示无等级变化（此时模板只显示 LevelFrom，不显示箭头与目标值）。
public sealed record CultivateSkillDisplay(Uri? Icon, string Name, string LevelFrom, string LevelTo)
{
    /// <summary>图标位置显示占位圆（绝区零条目：API 无技能图标）。</summary>
    public bool PlaceholderIcon { get; init; } = false;

    /// <summary>Icon 为 null 且非占位圆时以 Name 文本替代图标（自定义条目）。</summary>
    public bool ShowNameInsteadOfIcon => Icon is null && !PlaceholderIcon;
}
