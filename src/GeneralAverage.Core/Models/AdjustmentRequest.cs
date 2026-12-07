namespace GeneralAverage.Core.Models;

/// <summary>理算参数：费率、收敛阈值与中途卸货政策，均有合理默认值。</summary>
public sealed class AdjustmentRules
{
    /// <summary>
    /// 垫付款佣金（手续费）率。理算实务通常按垫款本金的 2% 计收
    /// （《海商法》第 201 条确立了垫付费用应计手续费的规则，具体比例由理算规则/约定确定）。
    /// </summary>
    public decimal CommissionRate { get; set; } = 0.02m;

    /// <summary>
    /// 垫付款年利率。默认 7%（约克-安特卫普规则利息惯例水平），
    /// 可按理算规则或当事人约定调整。
    /// </summary>
    public decimal InterestAnnualRate { get; set; } = 0.07m;

    /// <summary>年计息天数（惯例 365）。</summary>
    public int DaysPerYear { get; set; } = 365;

    /// <summary>试算收敛容差（分摊率绝对差）。</summary>
    public decimal RateTolerance { get; set; } = 0.0000001m;

    /// <summary>迭代试算最大轮数（防死循环）。</summary>
    public int MaxIterations { get; set; } = 100;

    /// <summary>中途卸下货物的分摊政策。</summary>
    public MidVoyageCargoPolicy MidVoyageCargoPolicy { get; set; } = MidVoyageCargoPolicy.IncludeGaDischarged;
}

/// <summary>
/// 停航期间（船舶在避难港停留、无法营运的时间段）。
/// 垫付款的佣金按本金计；利息按每笔垫款实际落在该区间内的天数折算。
/// </summary>
public sealed class DetentionPeriod
{
    /// <summary>停航开始日（抵达避难港/开始避难作业之日）。</summary>
    public DateOnly Start { get; set; }

    /// <summary>停航结束日（恢复续航/离港之日）。</summary>
    public DateOnly End { get; set; }

    /// <summary>显式停航天数；提供时覆盖按日期差计算的结果。</summary>
    public int? DaysOverride { get; set; }

    /// <summary>停航天数（结束日 − 开始日，不含起止重复计数；可用 DaysOverride 覆盖）。</summary>
    public int EffectiveDays => DaysOverride ?? Math.Max(0, End.DayNumber - Start.DayNumber);
}

/// <summary>
/// 一笔航次损失明细（理算师录入的事实项）。分类器依据 <see cref="LossCategory"/>
/// 与事实 flag 决定其是否构成共同海损。
/// </summary>
public sealed class LossItemInput
{
    /// <summary>明细唯一编号（如 L01）。</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>损失描述。</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>事实类别。</summary>
    public LossCategory Category { get; set; }

    /// <summary>申报/发生金额（元）。</summary>
    public decimal Amount { get; set; }

    /// <summary>损失承受方；GA 牺牲必须能归属到船/货/运费之一。</summary>
    public InterestType? Bearer { get; set; }

    /// <summary>当 <see cref="Bearer"/>=<see cref="InterestType.Cargo"/> 时，对应货主 ID。</summary>
    public string? CargoOwnerId { get; set; }

    /// <summary>
    /// 事实认定：该措施/牺牲是否为了船货共同安全而有意作出。
    /// null 表示按类别默认规则认定；显式 false 会把通常入算的类别排除。
    /// </summary>
    public bool? VoluntaryForCommonSafety { get; set; }

    /// <summary>是否为不同于正常营运的特殊费用（null 按类别默认）。</summary>
    public bool? Extraordinary { get; set; }

    /// <summary>发生日期（用于利息/期间核对，可选）。</summary>
    public DateOnly? OccurredOn { get; set; }

    /// <summary>理算师核定的可入算金额；为空时按 <see cref="Amount"/>。</summary>
    public decimal? AllowedAmount { get; set; }

    /// <summary>备注/证据说明。</summary>
    public string? Note { get; set; }
}

/// <summary>
/// 一笔共同海损垫付款（通常由船舶所有人在避难港先行支付）。
/// 佣金与利息以此为本金、按停航期间计算。
/// </summary>
public sealed class DisbursementInput
{
    public string Id { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DisbursementKind Kind { get; set; }
    /// <summary>垫款本金（元）。</summary>
    public decimal Amount { get; set; }
    /// <summary>实际支付日；用于把利息天数钳制到停航区间内。</summary>
    public DateOnly? PaidOn { get; set; }
    /// <summary>垫付方 ID（默认船东 SHIP；当前版本按船东统一垫付结算）。</summary>
    public string? AdvancerId { get; set; } = "SHIP";
    /// <summary>显式计息天数（覆盖按日期推算）。</summary>
    public int? InterestDaysOverride { get; set; }
    /// <summary>是否计佣金的显式覆盖（null 按《海商法》第 201 条类别规则）。</summary>
    public bool? CommissionableOverride { get; set; }
}

/// <summary>船舶利益方（分摊价值基础数据）。</summary>
public sealed class ShipInterestInput
{
    public string Id { get; set; } = "SHIP";
    public string Name { get; set; } = "船舶";

    /// <summary>
    /// 船舶在航程终止时的实际价值（事故后、实际状态下的价值）。
    /// 分摊基数 = 该实际价值 + 归属船舶的 GA 牺牲金额（《海商法》第 199 条）。
    /// </summary>
    public decimal ActualValueAtVoyageEnd { get; set; }
}

/// <summary>运费利益方（仅承运人承担风险、航程终了有权收取的到付运费进入分摊）。</summary>
public sealed class FreightInterestInput
{
    public string Id { get; set; } = "FREIGHT";
    public string Name { get; set; } = "运费";

    /// <summary>承运人承担风险并于航程终止时有权收取的运费总额。</summary>
    public decimal GrossFreightAtRisk { get; set; }

    /// <summary>
    /// 共同海损事故发生后，为完成本航程而支付的营运费用
    /// （依法从运费分摊价值中减除）。
    /// </summary>
    public decimal PostGaCompletionCosts { get; set; }
}

/// <summary>一个货物利益方（货主/一批货）的价值与中途状态。</summary>
public sealed class CargoInterestInput
{
    /// <summary>货主/批次唯一 ID，须与损失明细中的 CargoOwnerId 对应。</summary>
    public string OwnerId { get; set; } = string.Empty;
    public string OwnerName { get; set; } = string.Empty;
    public string? CargoDescription { get; set; }

    /// <summary>
    /// 货物价值，口径由 <see cref="ValueBasis"/> 与 <see cref="DischargeStatus"/> 决定：
    /// 全程货为目的港净值（或装船 CIF）；GA 卸货为卸载港净价值；中途售出为出售净得。
    /// 分摊基数 = 该价值 + 归属该货主的 GA 牺牲加回。
    /// </summary>
    public decimal Value { get; set; }

    public CargoValueBasis ValueBasis { get; set; } = CargoValueBasis.DestinationNet;
    public CargoDischargeStatus DischargeStatus { get; set; } = CargoDischargeStatus.ThroughToDestination;
}

/// <summary>共同海损理算服务的完整输入：航次信息 + 损失明细 + 垫付款 + 各方价值。</summary>
public sealed class AdjustmentRequest
{
    public string VoyageId { get; set; } = string.Empty;
    public string VesselName { get; set; } = string.Empty;
    public string? VoyageRoute { get; set; }
    public string? RefugePort { get; set; }
    public string? Adjuster { get; set; }

    public AdjustmentRules Rules { get; set; } = new();
    public DetentionPeriod? Detention { get; set; }

    /// <summary>航次全部损失明细（GA 与单独海损混列，由服务分类）。</summary>
    public List<LossItemInput> Losses { get; set; } = new();

    /// <summary>GA 垫付款记录（佣金/利息的计算本金）。</summary>
    public List<DisbursementInput> Disbursements { get; set; } = new();

    public ShipInterestInput? Ship { get; set; }
    public FreightInterestInput? Freight { get; set; }

    /// <summary>各方货物价值（含中途卸货/售出/正常中途交付的货，由服务按政策甄别）。</summary>
    public List<CargoInterestInput> Cargo { get; set; } = new();
}
