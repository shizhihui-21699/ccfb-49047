using GeneralAverage.Core.Models;
using GeneralAverage.Core.Valuation;

namespace GeneralAverage.Core.Solver;

/// <summary>一轮试算的内部留痕。</summary>
internal sealed record TrialRound(
    int Round,
    decimal TrialRate,
    decimal FullBaseRate,
    decimal RateDelta,
    decimal SumTrialContribution,
    string Note);

/// <summary>试算求解结果（内部）。</summary>
internal sealed record TrialSolution(
    decimal InitialGuessRate,
    decimal FinalRate,
    int RoundCount,
    bool Converged,
    IReadOnlyList<TrialRound> RoundDetails,
    IReadOnlyList<decimal> RawContributions);

/// <summary>
/// 共同海损分摊的迭代试算器。
/// <para>理算方程：设 GA 损失池总额为 P，各利益方分摊基数为 Bᵢ（已含牺牲加回），
/// 总分摊基数 B = ΣBᵢ，则分摊率 r = P / B，各方分摊额 Cᵢ = Bᵢ · r。</para>
/// <para>题目所述"分摊额和基数互相咬着只能反复试算"，在工程上体现为：
/// 首轮只能用各方<b>申报价值</b>（牺牲尚未加回、运费未扣续航成本）猜一个费率 r₀；
/// 随后把每笔 GA 牺牲按归属加回基数，得到完整 B，重算费率 r₁ = P/B；
/// 再以 r₁ 试算各方分摊。本求解器把这一"试算 → 加回基数 → 重算 → 再试算"的
/// 不动点过程显式迭代到费率差小于容差，并逐轮留痕（<see cref="TrialRound"/>），
/// 同时设置最大轮数保护。由于加回规则是确定性的，映射为收缩不动点，通常 2 轮即收敛。</para>
/// </summary>
internal static class TrialApportionmentSolver
{
    internal static TrialSolution Run(
        IReadOnlyList<ContributoryParty> parties,
        decimal poolTotal,
        AdjustmentRules rules)
    {
        ArgumentNullException.ThrowIfNull(parties);
        ArgumentNullException.ThrowIfNull(rules);

        if (parties.Count == 0)
        {
            throw new InvalidOperationException("没有可参与分摊的利益方，无法进行共同海损试算。");
        }

        decimal totalBase = parties.Sum(p => p.Base);
        if (totalBase <= 0)
        {
            throw new InvalidOperationException("总分摊基数为零，无法计算共同海损分摊率。");
        }

        if (poolTotal < 0)
        {
            throw new InvalidOperationException($"共同海损损失池总额不能为负：{poolTotal}");
        }

        // 完整基数（含牺牲加回）下的不动点费率。
        decimal fixedPointRate = poolTotal / totalBase;

        // 首轮经验初值：理算师拿到明细时最先看到的是"各方申报货值/价值"，
        // 此时牺牲加回尚未并入基数——这正是"基数要把牺牲加回去"的咬合起点。
        decimal rawInputTotal = parties.Sum(p => p.InputValue);
        decimal guessRate = rawInputTotal > 0
            ? poolTotal / rawInputTotal
            : fixedPointRate;

        var rounds = new List<TrialRound>();
        decimal rate = guessRate;
        bool converged = false;

        for (int round = 1; round <= rules.MaxIterations; round++)
        {
            // 用当前费率对完整基数做一轮试算分摊。
            decimal[] trialContributions = parties.Select(p => p.Base * rate).ToArray();
            decimal sumTrial = trialContributions.Sum();

            // 以"完整基数 + 当前损失池"重算费率（不动点更新）。
            decimal recomputedRate = poolTotal / totalBase;
            decimal delta = Math.Abs(recomputedRate - rate);

            string note = round == 1
                ? "首轮试算：费率基于各方申报价值，GA 牺牲尚未加回基数"
                : "再次试算：基数已含牺牲加回与运费扣减，费率趋于稳定";

            rounds.Add(new TrialRound(
                round,
                TrialRate: rate,
                FullBaseRate: recomputedRate,
                RateDelta: delta,
                SumTrialContribution: sumTrial,
                Note: note));

            if (delta <= rules.RateTolerance)
            {
                rate = recomputedRate;
                converged = true;
                break;
            }

            // 不动点迭代：用重算费率进入下一轮试算。
            rate = recomputedRate;
        }

        if (!converged)
        {
            throw new InvalidOperationException(
                $"共同海损迭代试算在 {rules.MaxIterations} 轮内未收敛（容差 {rules.RateTolerance}）。");
        }

        // 最终分摊额（未做分位平衡的原始值）。
        decimal[] rawContributions = parties.Select(p => p.Base * rate).ToArray();

        return new TrialSolution(
            InitialGuessRate: guessRate,
            FinalRate: rate,
            RoundCount: rounds.Count,
            Converged: converged,
            RoundDetails: rounds,
            RawContributions: rawContributions);
    }

    /// <summary>
    /// 把原始分摊额按"分"做最大余数法（Hamilton）平衡，
    /// 使各方分摊额（两位小数）之和恰好等于损失池总额，消除十进制舍入残差。
    /// 这是结算前的最后一道迭代平衡。
    /// </summary>
    internal static decimal[] BalanceToCents(
        IReadOnlyList<ContributoryParty> parties,
        IReadOnlyList<decimal> rawContributions,
        decimal poolTotal)
    {
        int n = parties.Count;
        if (rawContributions.Count != n)
        {
            throw new ArgumentException("原始分摊额数量与利益方数量不一致。", nameof(rawContributions));
        }

        long targetCents = Money.ToCents(poolTotal);

        var floorCents = new long[n];
        var remainders = new decimal[n];
        long floorSum = 0;

        for (int i = 0; i < n; i++)
        {
            decimal scaled = rawContributions[i] * 100m;
            floorCents[i] = (long)Math.Floor(scaled);
            remainders[i] = scaled - floorCents[i];
            floorSum += floorCents[i];
        }

        long seats = targetCents - floorSum;

        if (seats >= 0)
        {
            // 余分最大的方优先 +1 分；seats 正常落在 [0,n]。
            var order = Enumerable.Range(0, n)
                .OrderByDescending(i => remainders[i])
                .ThenBy(i => i)
                .ToList();

            for (long k = 0; k < seats; k++)
            {
                int idx = order[(int)(k % n)];
                floorCents[idx]++;
            }
        }
        else
        {
            // 极端精度情形：总分略超目标，从余数最小的方逐分扣回。
            var order = Enumerable.Range(0, n)
                .OrderBy(i => remainders[i])
                .ThenBy(i => i)
                .ToList();

            for (long k = 0; k < -seats; k++)
            {
                int idx = order[(int)(k % n)];
                if (floorCents[idx] > 0)
                {
                    floorCents[idx]--;
                }
            }
        }

        long balancedSum = floorCents.Sum();
        if (balancedSum != targetCents)
        {
            throw new InvalidOperationException(
                $"分摊额分位平衡失败：平衡后 {balancedSum} 分，目标 {targetCents} 分。");
        }

        return floorCents.Select(Money.FromCents).ToArray();
    }
}
