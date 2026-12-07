using GeneralAverage.Core.Classification;
using GeneralAverage.Core.Finance;
using GeneralAverage.Core.Models;
using GeneralAverage.Core.Solver;
using GeneralAverage.Core.Valuation;
using GeneralAverage.Core.Validation;

namespace GeneralAverage.Core;

/// <summary>
/// 共同海损理算服务（核心）。
/// <para>输入航次损失明细、垫付款记录与船/货/运费各方价值，输出：</para>
/// <list type="number">
/// <item>逐笔损失的 GA/单独海损分类与理由；</item>
/// <item>按停航期间计算的垫付款佣金与利息；</item>
/// <item>含牺牲加回的各方分摊基数；</item>
/// <item>迭代试算过程与最终分摊率；</item>
/// <item>各方分摊额、牺牲补偿、垫款返还与净结算（收付平衡恒等式）。</item>
/// </list>
/// 线程安全：无实例可变状态，可注册为单例供 API/CLI 复用。
/// </summary>
public sealed class GeneralAverageAdjuster
{
    /// <summary>
    /// 执行完整理算。输入非法（Error 级校验问题）时抛出
    /// <see cref="AdjustmentValidationException"/>；Warning 级问题随结果返回。
    /// </summary>
    public AdjustmentResult Adjust(AdjustmentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var issues = RequestValidator.Validate(request);
        var errors = issues.Where(i => i.Severity == ValidationIssue.ErrorLevel).ToList();
        if (errors.Count > 0)
        {
            throw new AdjustmentValidationException(errors);
        }

        var warnings = issues
            .Where(i => i.Severity == ValidationIssue.WarningLevel)
            .Select(i => i.Message)
            .ToList();

        var rules = request.Rules;

        // ── 1. 分类：只有为共同安全有意作出的牺牲/特殊费用入算 ──────────
        var classifications = request.Losses
            .Select(GaClassifier.Classify)
            .ToList();

        var classifiedViews = classifications
            .Select(c => new ClassifiedLossView(
                c.Item.Id,
                c.Item.Description,
                c.Item.Category,
                c.Item.Amount,
                c.AllowedAmount,
                c.PoolKind,
                c.ResolvedBearer,
                c.Item.CargoOwnerId,
                c.Reason,
                c.Basis))
            .ToList();

        // ── 2. 垫付款佣金与利息（按停航段）────────────────────────────
        var finance = CommissionInterestCalculator.Calculate(
            request.Disbursements, request.Detention, rules);

        var financeView = new FinanceChargesView(
            finance.CommissionablePrincipal,
            rules.CommissionRate,
            finance.Commission,
            rules.InterestAnnualRate,
            rules.DaysPerYear,
            finance.DetentionDays,
            finance.Interest,
            finance.Lines.Select(l => new FinanceLineView(
                l.Disbursement.Id,
                l.Disbursement.Description,
                l.Disbursement.Kind,
                l.Disbursement.Amount,
                l.Commissionable,
                l.Commission,
                l.InterestDays,
                l.Interest)).ToList());

        // ── 3. 分摊基数：牺牲加回 + 中途卸货政策 ──────────────────────
        var build = ContributoryValueBuilder.Build(request, classifications);
        warnings.AddRange(build.Warnings);

        decimal sacrificeTotal = Money.Round2(
            classifications.Where(c => c.Included && c.PoolKind == GaPoolKind.GaSacrifice)
                           .Sum(c => c.AllowedAmount));
        decimal expenseTotal = Money.Round2(
            classifications.Where(c => c.Included && c.PoolKind == GaPoolKind.GaExpense)
                           .Sum(c => c.AllowedAmount));

        decimal commission = finance.Commission;
        decimal interest = finance.Interest;

        // ── 4. 损失池 P = GA牺牲 + GA费用 + 佣金 + 利息 ──────────────
        decimal poolTotal = Money.Round2(sacrificeTotal + expenseTotal + commission + interest);

        if (build.Parties.Count == 0 || build.Parties.Sum(p => p.Base) <= 0)
        {
            throw new AdjustmentValidationException(new[]
            {
                ValidationIssue.Error("NO_CONTRIBUTORY_BASE",
                    "没有可参与分摊的利益方，或分摊基数合计为零（可能所有货物均被政策排除）。")
            });
        }

        // ── 5. 迭代试算：费率与含加回基数反复咬合至收敛 ───────────────
        var trial = TrialApportionmentSolver.Run(build.Parties, poolTotal, rules);

        // ── 6. 分位平衡：各方分摊额之和严格等于损失池 ──────────────────
        decimal[] balancedContributions = TrialApportionmentSolver.BalanceToCents(
            build.Parties, trial.RawContributions, poolTotal);

        decimal totalBase = build.Parties.Sum(p => p.Base);

        // ── 7. 逐方结算：分摊 − 牺牲补偿 − 垫款/佣金/利息返还 ─────────
        var interestViews = new List<InterestAdjustmentView>(build.Parties.Count);

        for (int i = 0; i < build.Parties.Count; i++)
        {
            var p = build.Parties[i];
            decimal contribution = balancedContributions[i];

            // 牺牲补偿：该方被列入 GA 的牺牲全额（加回基数的同一笔金额）。
            decimal sacrificeAllowance = p.SacrificeAddBack;

            // 垫款返还：当前版本假定全部 GA 费用由船东（SHIP 方）统一垫付，
            // 船东还应收回佣金与利息——它们本身也是损失池的组成部分。
            decimal advanceReimbursement = p.InterestType == InterestType.Ship
                ? Money.Round2(expenseTotal + commission + interest)
                : 0m;

            decimal net = Money.Round2(contribution - sacrificeAllowance - advanceReimbursement);
            decimal baseShare = totalBase == 0 ? 0m : p.Base / totalBase;

            interestViews.Add(new InterestAdjustmentView(
                p.InterestType,
                p.PartyId,
                p.PartyName,
                Money.Round2(p.InputValue),
                Money.Round2(p.ValueDeduction),
                Money.Round2(p.SacrificeAddBack),
                Money.Round2(p.Base),
                baseShare,
                trial.RawContributions[i],
                contribution,
                Money.Round2(sacrificeAllowance),
                advanceReimbursement,
                net,
                p.Note));
        }

        decimal totalContributions = Money.Round2(interestViews.Sum(v => v.Contribution));
        decimal totalAllowances = Money.Round2(interestViews.Sum(v => v.SacrificeAllowance));
        decimal totalReimbursements = Money.Round2(interestViews.Sum(v => v.AdvanceReimbursement));
        decimal netSum = Money.Round2(interestViews.Sum(v => v.NetSettlement));

        var settlement = new SettlementTotals(
            TotalContributions: totalContributions,
            TotalSacrificeAllowances: totalAllowances,
            TotalAdvanceReimbursement: totalReimbursements,
            NetSum: netSum,
            Balanced: netSum == 0m && totalContributions == poolTotal);

        var pool = new PoolBreakdown(
            SacrificeTotal: sacrificeTotal,
            ExpenseTotal: expenseTotal,
            Commission: commission,
            Interest: interest,
            Total: poolTotal,
            GaItems: classifiedViews.Where(v => v.PoolKind != GaPoolKind.Excluded).ToList());

        var trialView = new TrialView(
            InitialGuessRate: trial.InitialGuessRate,
            FinalRate: trial.FinalRate,
            RoundCount: trial.RoundCount,
            Converged: trial.Converged,
            RoundDetails: trial.RoundDetails.Select(r => new TrialRoundView(
                r.Round,
                r.TrialRate,
                r.FullBaseRate,
                r.RateDelta,
                r.SumTrialContribution,
                r.Note)).ToList());

        return new AdjustmentResult
        {
            VoyageId = request.VoyageId,
            VesselName = request.VesselName,
            VoyageRoute = request.VoyageRoute,
            RefugePort = request.RefugePort,
            Adjuster = request.Adjuster,
            CalculatedAt = DateTimeOffset.Now,
            AppliedMidCargoPolicy = rules.MidVoyageCargoPolicy,
            MidCargoPolicyDecision = MidCargoDecisionText(rules.MidVoyageCargoPolicy),
            ApportionmentRate = trial.FinalRate,
            Pool = pool,
            Finance = financeView,
            Trial = trialView,
            ClassifiedLosses = classifiedViews,
            Interests = interestViews,
            ExcludedInterests = build.ExcludedInterests,
            Settlement = settlement,
            Warnings = warnings
        };
    }

    /// <summary>中途卸货政策的理算立场说明（任务授权"你拿主意"的落账文本）。</summary>
    public static string MidCargoDecisionText(MidVoyageCargoPolicy policy) => policy switch
    {
        MidVoyageCargoPolicy.IncludeGaDischarged =>
            "本服务立场（受益原则 + 因果原则）：①为共同安全在避难港卸下的货物是 GA 措施的直接受益方，"
            + "其卸载/仓储/重装费用已入 GA 池，故该货必须分摊，按卸载港净价值（或理算师指定口径）并加回自身 GA 牺牲；"
            + "②GA 事故发生前已按运输合同在预定中途港正常交付的货物，危险发生时已不在共同航程中，不分摊；"
            + "③抵达目的港前售出的货物，依《海商法》第199条按出售净得加回 GA 牺牲分摊。",
        MidVoyageCargoPolicy.ExcludeGaDischarged =>
            "适用保守口径：凡在避难港中途卸下的货物一律不参与分摊；事故前正常中途交付的货物同样排除；"
            + "中途售出的货物仍依《海商法》第199条按出售净得加回牺牲分摊。",
        _ => string.Empty
    };
}
