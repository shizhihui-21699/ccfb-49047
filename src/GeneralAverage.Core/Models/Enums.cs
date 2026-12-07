namespace GeneralAverage.Core.Models;

/// <summary>共同海损的三大受益/分摊利益方：船舶、货物、运费。</summary>
public enum InterestType
{
    Ship = 0,
    Freight = 1,
    Cargo = 2
}

/// <summary>
/// 损失明细的事实类别。分类器据此结合"是否为共同安全有意作出"的事实闸门，
/// 判定该笔损失属于共同海损牺牲、共同海损费用，还是应排除的单独海损。
/// </summary>
public enum LossCategory
{
    // ── 共同海损牺牲（GA Sacrifice）────────────────────────────
    /// <summary>为共同安全抛货。</summary>
    JettisonCargo = 10,
    /// <summary>抛弃船用物料、备件、设备。</summary>
    JettisonShipProperty = 11,
    /// <summary>灭火（灌水、蒸汽、泡沫）造成的船舶/货物损害。</summary>
    FireExtinguishingDamage = 12,
    /// <summary>脱浅时强行用车、超负荷运转造成的机器损坏。</summary>
    RefloatingMachineryDamage = 13,
    /// <summary>为避免碰撞/沉没有意坐滩造成的损坏。</summary>
    IntentionalStranding = 14,
    /// <summary>GA 牺牲（如抛货）导致承运人无法收取的到付运费。</summary>
    LostFreight = 15,

    // ── 共同海损费用（GA Expenditure）──────────────────────────
    /// <summary>避难港港口费、引航、拖轮、停泊、锚地等费用。</summary>
    PortOfRefugeCharges = 20,
    /// <summary>为修理船舶/共同安全在避难港卸载、储存、重装、搬移货物的费用。</summary>
    CargoHandlingAtRefuge = 21,
    /// <summary>船舶在避难港停航期间的船员工资、伙食、给养。</summary>
    CrewWagesAndMaintenance = 22,
    /// <summary>因绕航、避难、停航额外消耗的燃料、物料。</summary>
    ExtraFuelAndStores = 23,
    /// <summary>为安全完成本航程在避难港进行的临时修理费用。</summary>
    TemporaryRepair = 24,
    /// <summary>为船货共同安全支付的救助报酬。</summary>
    SalvageReward = 25,

    // ── 单独海损 / 不得列入共同海损 ────────────────────────────
    /// <summary>自然磨损、正常保养。</summary>
    OrdinaryWearAndTear = 30,
    /// <summary>非 GA 措施直接造成的常规/永久修理。</summary>
    OrdinaryRepair = 31,
    /// <summary>机器自身缺陷或故障的修理（原因损失属单独海损）。</summary>
    MachineryOwnDefect = 32,
    /// <summary>货物固有缺陷、自然损耗、包装不良。</summary>
    CargoInherentVice = 33,
    /// <summary>碰撞等意外事故造成的损失（非有意 GA 行为）。</summary>
    CollisionDamage = 34,
    /// <summary>航程迟延导致的船期损失、租金损失、行市损失（间接损失）。</summary>
    DelayLoss = 35,
    /// <summary>按运输合同正常挂靠中途港发生的作业费用。</summary>
    RoutinePortCall = 36,
    /// <summary>其他：必须由事实 flag 证明满足 GA 构成要件才可入算。</summary>
    Other = 99
}

/// <summary>分类结论：入池性质。</summary>
public enum GaPoolKind
{
    /// <summary>共同海损牺牲——计入损失池，并按归属加回分摊基数。</summary>
    GaSacrifice = 1,
    /// <summary>共同海损费用——计入损失池。</summary>
    GaExpense = 2,
    /// <summary>单独海损/间接损失/不满足要件——不摊，仅在分类清单中留痕。</summary>
    Excluded = 3
}

/// <summary>货物在航程中的位置/处置状态，决定其是否分摊及价值口径。</summary>
public enum CargoDischargeStatus
{
    /// <summary>全程货物，抵达目的港交付。</summary>
    ThroughToDestination = 0,
    /// <summary>为共同安全在避难港被卸下（GA 卸载），随后续运或在避难港提取。</summary>
    DischargedForGaAtRefuge = 1,
    /// <summary>在抵达目的港前于避难港/中途售出（如易腐货物）。</summary>
    SoldBeforeDestination = 2,
    /// <summary>GA 事故发生前，已按运输合同在预定中途港正常交付。</summary>
    RoutineDischargeBeforeCasualty = 3
}

/// <summary>货物价值口径（与中国《海商法》第 199 条的法定口径对应）。</summary>
public enum CargoValueBasis
{
    /// <summary>目的港净值（航程终止时实际/完好价值）。</summary>
    DestinationNet = 0,
    /// <summary>装船时价值加保险费加运费（CIF）。</summary>
    ShipmentCif = 1,
    /// <summary>卸载港当时的净价值（中途卸下货物）。</summary>
    DischargePortNet = 2,
    /// <summary>中途出售的净得金额。</summary>
    NetSaleProceeds = 3
}

/// <summary>垫付款类别；按《海商法》第 201 条，工资、给养、燃料物料不计佣金。</summary>
public enum DisbursementKind
{
    PortCharges = 0,
    PilotTugBerth = 1,
    CargoHandling = 2,
    Repair = 3,
    Salvage = 4,
    CrewWages = 5,
    Provisions = 6,
    FuelStores = 7,
    Other = 9
}

/// <summary>
/// 中途卸下货物的分摊政策。任务明确授权实现方拿主意，本服务采用
/// <see cref="IncludeGaDischarged"/> 作为默认理算立场，并保留保守口径供对照。
/// </summary>
public enum MidVoyageCargoPolicy
{
    /// <summary>
    /// 默认政策（按 GA 构成与受益原则区别对待）：
    /// 为共同安全在避难港卸下的货——参与分摊，按卸载港净价值（或理算师指定口径）
    /// 并加回其 GA 牺牲；事故前按合同正常中途交付的货——不摊；
    /// 中途售出的货——依《海商法》第 199 条按出售净得加回牺牲分摊。
    /// </summary>
    IncludeGaDischarged = 0,

    /// <summary>
    /// 保守替代口径：凡在避难港中途卸下的货物一律不参加分摊
    /// （事故前正常交付与 GA 卸载货均排除；中途售出仍依第 199 条处理）。
    /// </summary>
    ExcludeGaDischarged = 1
}
