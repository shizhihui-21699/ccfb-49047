using GeneralAverage.Core.Models;

namespace GeneralAverage.Core.Finance;

/// <summary>单笔垫款的佣金/利息计算结果（内部）。</summary>
internal sealed record FinanceLine(
    DisbursementInput Disbursement,
    bool Commissionable,
    decimal Commission,
    int InterestDays,
    decimal Interest);

/// <summary>垫付款佣金与利息汇总（内部）。</summary>
internal sealed record FinanceCalculation(
    decimal CommissionablePrincipal,
    decimal Commission,
    decimal Interest,
    int DetentionDays,
    IReadOnlyList<FinanceLine> Lines);

/// <summary>
/// 垫付款佣金与利息计算。
/// <para>法律依据：《海商法》第 201 条——对共同海损特殊牺牲和垫付的共同海损特殊费用应当计算利息；
/// 对垫付的共同海损特殊费用，<b>除船员工资、给养和船舶消耗的燃料、物料外，应当计算手续费</b>。</para>
/// <para>期间口径（任务要求）：佣金按可计费垫款本金 × 佣金率；利息按每笔垫款在
/// <see cref="DetentionPeriod"/> 停航区间内实际占用的天数 × 年利率 / 年天数折算。
/// 支付日早于停航开始的，自停航开始日起算；支付日晚于停航结束的，不计息。</para>
/// </summary>
public static class CommissionInterestCalculator
{
    internal static FinanceCalculation Calculate(
        IReadOnlyList<DisbursementInput> disbursements,
        DetentionPeriod? detention,
        AdjustmentRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);

        var lines = new List<FinanceLine>(disbursements.Count);
        decimal commissionablePrincipal = 0m;
        decimal commissionTotal = 0m;
        decimal interestTotal = 0m;
        int detentionDays = detention?.EffectiveDays ?? 0;

        foreach (var d in disbursements)
        {
            if (d.Amount < 0)
            {
                throw new ArgumentException($"垫付款 {d.Id} 金额不能为负：{d.Amount}", nameof(disbursements));
            }

            bool commissionable = d.CommissionableOverride ?? IsCommissionableByLaw(d.Kind);
            decimal commission = commissionable
                ? Money.Round2(rules.CommissionRate * d.Amount)
                : 0m;

            if (commissionable)
            {
                commissionablePrincipal += d.Amount;
                commissionTotal += commission;
            }

            int interestDays = d.InterestDaysOverride ?? InterestDaysOverDetention(d, detention);
            decimal interest = interestDays > 0 && rules.InterestAnnualRate > 0 && rules.DaysPerYear > 0
                ? Money.Round2(d.Amount * rules.InterestAnnualRate * interestDays / rules.DaysPerYear)
                : 0m;

            interestTotal += interest;
            lines.Add(new FinanceLine(d, commissionable, commission, interestDays, interest));
        }

        return new FinanceCalculation(
            Money.Round2(commissionablePrincipal),
            Money.Round2(commissionTotal),
            Money.Round2(interestTotal),
            detentionDays,
            lines);
    }

    /// <summary>
    /// 《海商法》第 201 条但书：船员工资、给养（伙食）、船舶消耗的燃料、物料
    /// 三类垫付款不计佣金（手续费）；其余 GA 垫款计佣金。
    /// </summary>
    public static bool IsCommissionableByLaw(DisbursementKind kind) => kind switch
    {
        DisbursementKind.CrewWages
            or DisbursementKind.Provisions
            or DisbursementKind.FuelStores => false,
        _ => true
    };

    /// <summary>计算一笔垫款落在停航区间内的计息天数。</summary>
    public static int InterestDaysOverDetention(DisbursementInput d, DetentionPeriod? detention)
    {
        if (detention is null)
        {
            return 0;
        }

        DateOnly periodStart = detention.Start;
        DateOnly periodEnd = detention.End;

        if (d.PaidOn is { } paid)
        {
            var accrualStart = paid < periodStart ? periodStart : paid;
            if (accrualStart > periodEnd)
            {
                return 0;
            }

            return Math.Max(0, periodEnd.DayNumber - accrualStart.DayNumber);
        }

        // 未给支付日：视为整段停航期间均在垫付占用。
        return detention.EffectiveDays;
    }
}
