using GeneralAverage.Core.Models;
using GeneralAverage.Core.Solver;
using GeneralAverage.Core.Valuation;

namespace GeneralAverage.Tests;

/// <summary>迭代试算器与分位平衡的单元测试。</summary>
public class TrialApportionmentSolverTests
{
    private static ContributoryParty Party(string id, decimal input, decimal baseValue) =>
        new(InterestType.Cargo, id, id, input, 0m, 0m, baseValue, null);

    [Fact]
    public void Closed_Form_Rate_Is_Pool_Over_TotalBase_And_Iteration_Converges()
    {
        var parties = new List<ContributoryParty>
        {
            Party("S", input: 1000m, baseValue: 100m),
            Party("C1", input: 500m, baseValue: 300m)
        };

        var sol = TrialApportionmentSolver.Run(parties, poolTotal: 40m, new AdjustmentRules());

        Assert.True(sol.Converged);
        Assert.Equal(2, sol.RoundCount); // 首轮猜测 → 加回基数重算 → 次轮收敛
        Assert.Equal(0.1m, sol.FinalRate);
        Assert.Equal(40m / 1500m, sol.InitialGuessRate); // 仅按申报价值的粗糙初值
        Assert.Equal(10m, sol.RawContributions[0]);
        Assert.Equal(30m, sol.RawContributions[1]);
        Assert.Equal(40m, sol.RoundDetails[^1].SumTrialContribution);
    }

    [Fact]
    public void Tight_Tolerance_Still_Converges_In_Two_Rounds()
    {
        var parties = new List<ContributoryParty>
        {
            Party("A", 10m, 123_456.78m),
            Party("B", 20m, 234_567.89m),
            Party("C", 30m, 345_678.90m)
        };
        var rules = new AdjustmentRules { RateTolerance = 0.000000000001m, MaxIterations = 50 };
        var sol = TrialApportionmentSolver.Run(parties, 1_000_000m, rules);
        Assert.True(sol.Converged);
        Assert.Equal(1_000_000m / parties.Sum(p => p.Base), sol.FinalRate);
    }

    [Fact]
    public void Zero_Base_Throws()
    {
        var parties = new List<ContributoryParty> { Party("Z", 100m, 0m) };
        Assert.Throws<InvalidOperationException>(() =>
            TrialApportionmentSolver.Run(parties, 10m, new AdjustmentRules()));
    }

    [Fact]
    public void BalanceToCents_Distributes_Rounding_Residual_By_Largest_Remainder()
    {
        var parties = new List<ContributoryParty>
        {
            Party("A", 0, 1), Party("B", 0, 1), Party("C", 0, 1)
        };
        // 原始分摊 1.004 / 1.004 / 0.992，合计 3.000；目标池 3.00 元 = 300 分。
        var raw = new[] { 1.004m, 1.004m, 0.992m };

        var balanced = TrialApportionmentSolver.BalanceToCents(parties, raw, 3.00m);

        Assert.Equal(3.00m, balanced.Sum());
        Assert.Equal(new[] { 1.01m, 1.00m, 0.99m }, balanced); // 最大余数方 A 多分 1 分
        Assert.All(balanced, c => Assert.Equal(0m, c % 0.01m)); // 均为整分
    }

    [Fact]
    public void BalanceToCents_Never_Drifts_From_Pool_On_Demo_Shaped_Data()
    {
        var parties = Enumerable.Range(0, 7)
            .Select(i => Party($"P{i}", i * 1000m, 1_000_000m + i * 137_333m))
            .ToList();
        decimal pool = 1_087_224.50m;
        decimal rate = pool / parties.Sum(p => p.Base);
        var raw = parties.Select(p => p.Base * rate).ToArray();

        var balanced = TrialApportionmentSolver.BalanceToCents(parties, raw, pool);
        Assert.Equal(pool, balanced.Sum());
        Assert.All(balanced, c => Assert.Equal(0m, c - Math.Round(c, 2)));
    }
}
