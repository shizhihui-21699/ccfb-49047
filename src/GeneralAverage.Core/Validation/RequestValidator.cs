using GeneralAverage.Core.Classification;
using GeneralAverage.Core.Models;

namespace GeneralAverage.Core.Validation;

/// <summary>理算请求校验失败异常（携带全部问题，便于 API 返回 400、CLI 报错）。</summary>
public sealed class AdjustmentValidationException : Exception
{
    public IReadOnlyList<ValidationIssue> Issues { get; }

    public AdjustmentValidationException(IEnumerable<ValidationIssue> issues)
        : base("共同海损理算请求校验失败，请根据 Issues 修正输入。")
    {
        Issues = issues.ToList();
    }
}

/// <summary>
/// 输入校验：硬性错误（金额非法、归属缺失、法定分摊方缺失等）阻止理算；
/// 软性问题（垫款与费用合计不一致、缺停航期间等）作为告警返回。
/// </summary>
public static class RequestValidator
{
    public static List<ValidationIssue> Validate(AdjustmentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var issues = new List<ValidationIssue>();

        if (request.Rules is null)
        {
            issues.Add(ValidationIssue.Error("RULES_NULL", "缺少理算参数 Rules。"));
            return issues;
        }

        var rules = request.Rules;
        if (rules.CommissionRate < 0 || rules.CommissionRate > 1)
            issues.Add(ValidationIssue.Error("BAD_COMMISSION_RATE", $"佣金率应在 0~1 之间，当前 {rules.CommissionRate}。"));
        if (rules.InterestAnnualRate < 0 || rules.InterestAnnualRate > 1)
            issues.Add(ValidationIssue.Error("BAD_INTEREST_RATE", $"年利率应在 0~1 之间，当前 {rules.InterestAnnualRate}。"));
        if (rules.DaysPerYear <= 0)
            issues.Add(ValidationIssue.Error("BAD_DAYS_PER_YEAR", "年计息天数必须为正。"));
        if (rules.MaxIterations <= 0)
            issues.Add(ValidationIssue.Error("BAD_MAX_ITERATIONS", "最大试算轮数必须为正。"));
        if (rules.RateTolerance <= 0)
            issues.Add(ValidationIssue.Error("BAD_TOLERANCE", "收敛容差必须为正。"));

        // 停航期间
        if (request.Detention is { } det)
        {
            if (det.End < det.Start)
                issues.Add(ValidationIssue.Error("BAD_DETENTION_RANGE", $"停航结束日 {det.End} 早于开始日 {det.Start}。"));
            if (det.DaysOverride is < 0)
                issues.Add(ValidationIssue.Error("BAD_DETENTION_DAYS", "停航天数覆盖值不能为负。"));
        }

        // 航次标识
        if (string.IsNullOrWhiteSpace(request.VoyageId))
            issues.Add(ValidationIssue.Warning("NO_VOYAGE_ID", "未提供航次号 VoyageId，结果报告将无法标识航次。"));

        // 损失明细
        var lossIds = new HashSet<string>();
        foreach (var loss in request.Losses)
        {
            if (string.IsNullOrWhiteSpace(loss.Id))
                issues.Add(ValidationIssue.Error("LOSS_ID_EMPTY", "存在没有编号的损失明细项。"));
            else if (!lossIds.Add(loss.Id))
                issues.Add(ValidationIssue.Error("DUP_LOSS_ID", $"损失明细编号重复：{loss.Id}。"));

            if (loss.Amount < 0)
                issues.Add(ValidationIssue.Error($"LOSS_NEGATIVE_AMOUNT_{loss.Id}", $"损失 {loss.Id} 金额为负：{loss.Amount}。"));
            if (loss.AllowedAmount is < 0)
                issues.Add(ValidationIssue.Error($"LOSS_NEGATIVE_ALLOWED_{loss.Id}", $"损失 {loss.Id} 核定金额为负。"));
            if (loss.AllowedAmount.HasValue && loss.AllowedAmount.Value > loss.Amount)
                issues.Add(ValidationIssue.Warning($"ALLOWED_EXCEEDS_CLAIMED_{loss.Id}",
                    $"损失 {loss.Id} 核定金额 {loss.AllowedAmount} 大于申报金额 {loss.Amount}，请确认。"));

            // 用分类器做归属一致性检查。
            var classified = GaClassifier.Classify(loss);
            if (classified.Included && classified.PoolKind == GaPoolKind.GaSacrifice)
            {
                if (classified.ResolvedBearer is null)
                {
                    issues.Add(ValidationIssue.Error($"SACRIFICE_NO_BEARER_{loss.Id}",
                        $"GA 牺牲 {loss.Id}（{loss.Description}）无法归属到船/货/运费，必须指定 Bearer。"));
                }
                else if (classified.ResolvedBearer == InterestType.Cargo)
                {
                    if (string.IsNullOrWhiteSpace(loss.CargoOwnerId))
                    {
                        issues.Add(ValidationIssue.Error($"CARGO_SACRIFICE_NO_OWNER_{loss.Id}",
                            $"货物 GA 牺牲 {loss.Id} 缺少 CargoOwnerId。"));
                    }
                    else if (!request.Cargo.Any(c => c.OwnerId == loss.CargoOwnerId))
                    {
                        issues.Add(ValidationIssue.Error($"CARGO_OWNER_NOT_FOUND_{loss.Id}",
                            $"损失 {loss.Id} 归属货主 '{loss.CargoOwnerId}' 不在 Cargo 清单中。"));
                    }
                }
            }
        }

        // 垫付款
        var disbIds = new HashSet<string>();
        foreach (var d in request.Disbursements)
        {
            if (string.IsNullOrWhiteSpace(d.Id))
                issues.Add(ValidationIssue.Error("DISB_ID_EMPTY", "存在没有编号的垫付款记录。"));
            else if (!disbIds.Add(d.Id))
                issues.Add(ValidationIssue.Error("DUP_DISB_ID", $"垫付款编号重复：{d.Id}。"));

            if (d.Amount < 0)
                issues.Add(ValidationIssue.Error($"DISB_NEGATIVE_{d.Id}", $"垫付款 {d.Id} 金额为负：{d.Amount}。"));
            if (d.InterestDaysOverride is < 0)
                issues.Add(ValidationIssue.Error($"DISB_BAD_DAYS_{d.Id}", $"垫付款 {d.Id} 计息天数为负。"));
            if (!string.IsNullOrEmpty(d.AdvancerId) && d.AdvancerId != "SHIP")
                issues.Add(ValidationIssue.Warning($"NON_SHIP_ADVANCER_{d.Id}",
                    $"垫款 {d.Id} 的垫付方为 '{d.AdvancerId}'；当前版本按船东统一垫付处理结算，未单独拆分该垫付方返还。"));
        }

        // 船舶是法定分摊方，必须提供。
        if (request.Ship is null)
        {
            issues.Add(ValidationIssue.Error("SHIP_MISSING", "船舶是共同海损法定分摊方，必须提供 Ship 价值数据。"));
        }
        else if (request.Ship.ActualValueAtVoyageEnd <= 0)
        {
            issues.Add(ValidationIssue.Error("BAD_SHIP_VALUE", $"船舶航程终止实际价值必须为正，当前 {request.Ship.ActualValueAtVoyageEnd}。"));
        }

        // 运费
        if (request.Freight is { } freight)
        {
            if (freight.GrossFreightAtRisk < 0)
                issues.Add(ValidationIssue.Error("BAD_FREIGHT_GROSS", $"运费总额不能为负：{freight.GrossFreightAtRisk}。"));
            if (freight.PostGaCompletionCosts < 0)
                issues.Add(ValidationIssue.Error("BAD_FREIGHT_COSTS", $"运费扣减营运费用不能为负：{freight.PostGaCompletionCosts}。"));
            if (freight.PostGaCompletionCosts > freight.GrossFreightAtRisk)
                issues.Add(ValidationIssue.Error("FREIGHT_DEDUCTION_EXCEEDS_GROSS",
                    $"运费续航营运费用 {freight.PostGaCompletionCosts} 超过到付运费总额 {freight.GrossFreightAtRisk}。"));
        }

        // 货物清单
        var ownerIds = new HashSet<string>();
        foreach (var c in request.Cargo)
        {
            if (string.IsNullOrWhiteSpace(c.OwnerId))
                issues.Add(ValidationIssue.Error("CARGO_OWNER_ID_EMPTY", "存在没有 OwnerId 的货物利益方。"));
            else if (!ownerIds.Add(c.OwnerId))
                issues.Add(ValidationIssue.Error("DUP_CARGO_OWNER", $"货主 ID 重复：{c.OwnerId}。"));

            if (c.Value < 0)
                issues.Add(ValidationIssue.Error($"BAD_CARGO_VALUE_{c.OwnerId}", $"货主 {c.OwnerId} 货物价值不能为负：{c.Value}。"));
        }

        // 没有任何损失明细时无法构成 GA。
        if (request.Losses.Count == 0 && request.Disbursements.Count == 0)
            issues.Add(ValidationIssue.Error("NO_LOSS_DETAIL", "损失明细与垫付款均为空，无共同海损可理算。"));

        // 告警：垫款本金合计 vs 入算 GA 费用合计（正常应一致，因为费用通常由垫款支付）。
        var gaExpenseTotal = request.Losses
            .Select(GaClassifier.Classify)
            .Where(c => c.Included && c.PoolKind == GaPoolKind.GaExpense)
            .Sum(c => c.AllowedAmount);
        var disbursementTotal = request.Disbursements.Sum(d => d.Amount);

        if (request.Disbursements.Count > 0 && gaExpenseTotal > 0
            && Money.Round2(disbursementTotal) != Money.Round2(gaExpenseTotal))
        {
            issues.Add(ValidationIssue.Warning("DISB_EXPENSE_MISMATCH",
                $"垫付款本金合计 {Money.Fmt(disbursementTotal)} 与入算 GA 费用合计 {Money.Fmt(gaExpenseTotal)} 不一致；"
                + "佣金/利息按垫款记录计算，费用池按损失明细计算，请核对二者对应关系。"));
        }

        if (request.Detention is null && request.Disbursements.Count > 0)
        {
            issues.Add(ValidationIssue.Warning("NO_DETENTION_PERIOD",
                "提供了垫付款但未提供停航期间 Detention，垫款利息将按 0 计算；请补充停航起止日期。"));
        }

        return issues;
    }
}
