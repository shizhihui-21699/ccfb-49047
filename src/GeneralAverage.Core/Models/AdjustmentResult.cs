namespace GeneralAverage.Core.Models;

/// <summary>校验问题。Error 阻止理算；Warning 进入结果留痕。</summary>
public sealed record ValidationIssue(string Severity, string Code, string Message)
{
    public const string ErrorLevel = "Error";
    public const string WarningLevel = "Warning";

    public static ValidationIssue Error(string code, string message) => new(ErrorLevel, code, message);
    public static ValidationIssue Warning(string code, string message) => new(WarningLevel, code, message);
}

/// <summary>单笔损失的分类结果视图。</summary>
public sealed record ClassifiedLossView(
    string Id,
    string Description,
    LossCategory Category,
    decimal ClaimedAmount,
    decimal AllowedAmount,
    GaPoolKind PoolKind,
    InterestType? Bearer,
    string? CargoOwnerId,
    string Reason,
    string Basis);

/// <summary>单笔垫款的佣金/利息计算行。</summary>
public sealed record FinanceLineView(
    string DisbursementId,
    string Description,
    DisbursementKind Kind,
    decimal Principal,
    bool Commissionable,
    decimal Commission,
    int InterestDays,
    decimal Interest);

/// <summary>垫付款佣金与利息汇总。</summary>
public sealed record FinanceChargesView(
    decimal CommissionablePrincipal,
    decimal CommissionRate,
    decimal Commission,
    decimal InterestAnnualRate,
    int DaysPerYear,
    int DetentionDays,
    decimal Interest,
    IReadOnlyList<FinanceLineView> Lines);

/// <summary>共同海损损失池（待分摊总额）构成。</summary>
public sealed record PoolBreakdown(
    decimal SacrificeTotal,
    decimal ExpenseTotal,
    decimal Commission,
    decimal Interest,
    decimal Total,
    IReadOnlyList<ClassifiedLossView> GaItems);

/// <summary>一轮试算的留痕。</summary>
public sealed record TrialRoundView(
    int Round,
    decimal TrialRate,
    decimal FullBaseRate,
    decimal RateDelta,
    decimal SumTrialContribution,
    string Note);

/// <summary>迭代试算过程。</summary>
public sealed record TrialView(
    decimal InitialGuessRate,
    decimal FinalRate,
    int RoundCount,
    bool Converged,
    IReadOnlyList<TrialRoundView> RoundDetails);

/// <summary>
/// 单个利益方的理算结果。
/// 净结算 <see cref="NetSettlement"/> = 分摊额 − 牺牲补偿 − 垫款返还（仅船东）；
/// 正数为应向理算基金支付，负数为应从理算基金受偿。
/// </summary>
public sealed record InterestAdjustmentView(
    InterestType InterestType,
    string PartyId,
    string PartyName,
    decimal InputValue,
    decimal ValueDeduction,
    decimal SacrificeAddBack,
    decimal ContributoryBase,
    decimal BaseShare,
    decimal RawContribution,
    decimal Contribution,
    decimal SacrificeAllowance,
    decimal AdvanceReimbursement,
    decimal NetSettlement,
    string? Note);

/// <summary>被排除在分摊之外的利益方（如事故前正常中途交付的货）。</summary>
public sealed record ExcludedInterestView(
    string PartyId,
    string PartyName,
    string Reason);

/// <summary>结算平衡校验。</summary>
public sealed record SettlementTotals(
    decimal TotalContributions,
    decimal TotalSacrificeAllowances,
    decimal TotalAdvanceReimbursement,
    decimal NetSum,
    bool Balanced);

/// <summary>完整理算结果。</summary>
public sealed class AdjustmentResult
{
    public required string VoyageId { get; init; }
    public required string VesselName { get; init; }
    public string? VoyageRoute { get; init; }
    public string? RefugePort { get; init; }
    public string? Adjuster { get; init; }
    public DateTimeOffset CalculatedAt { get; init; }

    /// <summary>实际适用的中途卸货政策。</summary>
    public MidVoyageCargoPolicy AppliedMidCargoPolicy { get; init; }

    /// <summary>中途卸货决策的文字说明（任务授权的理算立场）。</summary>
    public required string MidCargoPolicyDecision { get; init; }

    /// <summary>最终分摊率（损失池 / 总分摊基数）。</summary>
    public required decimal ApportionmentRate { get; init; }

    public required PoolBreakdown Pool { get; init; }
    public required FinanceChargesView Finance { get; init; }
    public required TrialView Trial { get; init; }
    public required IReadOnlyList<ClassifiedLossView> ClassifiedLosses { get; init; }
    public required IReadOnlyList<InterestAdjustmentView> Interests { get; init; }
    public required IReadOnlyList<ExcludedInterestView> ExcludedInterests { get; init; }
    public required SettlementTotals Settlement { get; init; }
    public required IReadOnlyList<string> Warnings { get; init; }
}
