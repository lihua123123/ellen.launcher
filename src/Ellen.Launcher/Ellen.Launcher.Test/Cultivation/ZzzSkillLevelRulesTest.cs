using Ellen.Launcher.Domain.Cultivation;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ellen.Launcher.Test.Cultivation;

[TestClass]
public class ZzzSkillLevelRulesTest
{
    [TestMethod]
    public void CinemaBonusFollowsRankTiers()
    {
        // 影画 3、5 各给全部非核心技 +2（官方影画文案），核心技不受影响。
        Assert.AreEqual(0U, ZzzSkillLevelRules.CinemaBonus(0));
        Assert.AreEqual(0U, ZzzSkillLevelRules.CinemaBonus(2));
        Assert.AreEqual(2U, ZzzSkillLevelRules.CinemaBonus(3));
        Assert.AreEqual(2U, ZzzSkillLevelRules.CinemaBonus(4));
        Assert.AreEqual(4U, ZzzSkillLevelRules.CinemaBonus(5));
        Assert.AreEqual(4U, ZzzSkillLevelRules.CinemaBonus(6));
    }

    [TestMethod]
    public void DisplayLevelIsStrippedToBaseLevel()
    {
        // 3 影画：普攻显示 13 = 基础 11 + 2；闪避显示 9 = 基础 7 + 2。
        Assert.AreEqual(11U, ZzzSkillLevelRules.ToBaseLevel(0, 13, 3));
        Assert.AreEqual(7U, ZzzSkillLevelRules.ToBaseLevel(2, 9, 3));
        Assert.AreEqual(7U, ZzzSkillLevelRules.ToBaseLevel(6, 9, 3));

        // 5 影画：显示 13 = 基础 9 + 4。
        Assert.AreEqual(9U, ZzzSkillLevelRules.ToBaseLevel(1, 13, 5));

        // 核心技不参与影画折算。
        Assert.AreEqual(2U, ZzzSkillLevelRules.ToBaseLevel(5, 2, 6));
    }

    [TestMethod]
    public void BaseLevelIsClampedToSkillCaps()
    {
        // 无影画加成时，超过上限的显示值按上限处理（上限 12 / 核心技 7）。
        Assert.AreEqual(12U, ZzzSkillLevelRules.ToBaseLevel(0, 14, 2));
        Assert.AreEqual(7U, ZzzSkillLevelRules.ToBaseLevel(5, 9, 0));

        // 异常数据（0 级）与折算后低于 1 的情况都收敛到 1。
        Assert.AreEqual(1U, ZzzSkillLevelRules.ToBaseLevel(0, 0, 3));
        Assert.AreEqual(1U, ZzzSkillLevelRules.ToBaseLevel(0, 2, 5));
    }
}
