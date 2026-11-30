using System;

namespace Ellen.Launcher.Domain.Cultivation;

/// <summary>
/// 绝区零技能等级折算规则。
/// <para>
/// 战绩接口（以及游戏内界面）返回的技能等级是<b>含影画加成</b>的显示值，非核心技按影画层数
/// +2（≥3 层）/ +4（≥5 层），核心技不受影画影响。养成计划只认基础等级（上限 12 / 核心技 7）：
/// 拿显示值当当前等级会出现「当前 13 → 目标 12」的降级假象，材料也会被算成 0。
/// </para>
/// <para>折算规则与官方养成计算器前端一致，avatar_calc 的 init_level 亦按同一口径接收。</para>
/// </summary>
public static class ZzzSkillLevelRules
{
    /// <summary>核心技的 skill_type。</summary>
    public const uint CoreSkillType = 5;

    /// <summary>普攻 / 闪避 / 支援技 / 特殊技 / 连携技的等级上限。</summary>
    public const uint MaxSkillLevel = 12;

    /// <summary>核心技的等级上限。</summary>
    public const uint MaxCoreSkillLevel = 7;

    /// <summary>按 skill_type 取等级上限。</summary>
    public static uint MaxLevel(uint skillType)
    {
        return skillType == CoreSkillType ? MaxCoreSkillLevel : MaxSkillLevel;
    }

    /// <summary>影画层数带来的非核心技等级加成。</summary>
    public static uint CinemaBonus(int rank)
    {
        return rank >= 5 ? 4U : rank >= 3 ? 2U : 0U;
    }

    /// <summary>把游戏记录的显示等级折算成基础等级（去掉影画加成并限幅到 1..上限）。</summary>
    public static uint ToBaseLevel(uint skillType, int displayLevel, int rank)
    {
        if (displayLevel <= 0)
        {
            return 1U;
        }

        uint display = (uint)displayLevel;
        if (skillType == CoreSkillType)
        {
            return Math.Clamp(display, 1U, MaxCoreSkillLevel);
        }

        // 先比较再相减：无符号相减在 display < bonus 时会回绕成天文数字，被限幅误判成满级。
        uint bonus = CinemaBonus(rank);
        return display > bonus ? Math.Clamp(display - bonus, 1U, MaxSkillLevel) : 1U;
    }
}
