using GeneralAverage.Core.Models;

namespace GeneralAverage.Core.Classification;

/// <summary>类别规则：默认入池性质、法律/规则依据、认定理由、默认归属方。</summary>
public sealed record CategoryRule(
    GaPoolKind DefaultPoolKind,
    string Basis,
    string DefaultReason,
    InterestType? DefaultBearer);

/// <summary>
/// 共同海损分类器。
/// <para>核心规则（《海商法》第 193 条）：共同海损是同一海上航程中，船舶、货物和其他财产
/// 遭遇共同危险，为了共同安全，<b>有意地、合理地</b>采取措施所直接造成的<b>特殊牺牲</b>、
/// 支付的<b>特殊费用</b>。航程迟延的船期、行市等间接损失不得列入。</para>
/// <para>分类采用"类别默认规则 + 事实闸门"：类别只给出推定，
/// 录入的 <see cref="LossItemInput.VoluntaryForCommonSafety"/> /
/// <see cref="LossItemInput.Extraordinary"/> 事实认定能否定推定；
/// <see cref="LossCategory.Other"/> 必须凭事实 flag 才能入算。</para>
/// </summary>
public static class GaClassifier
{
    private static readonly Dictionary<LossCategory, CategoryRule> Rules = new()
    {
        [LossCategory.JettisonCargo] = new(
            GaPoolKind.GaSacrifice,
            "《海商法》第193条；约克-安特卫普规则 规则二（抛货）",
            "为解除船货共同危险而有意抛货，属共同海损牺牲",
            InterestType.Cargo),

        [LossCategory.JettisonShipProperty] = new(
            GaPoolKind.GaSacrifice,
            "《海商法》第193条；约克-安特卫普规则 规则二",
            "为共同安全有意抛弃船用物料/设备，属共同海损牺牲",
            InterestType.Ship),

        [LossCategory.FireExtinguishingDamage] = new(
            GaPoolKind.GaSacrifice,
            "约克-安特卫普规则 规则三（灭火损害）；《海商法》第193条",
            "为扑灭危及船货的火灾而灌水/灭火直接造成的损害，属共同海损牺牲",
            null),

        [LossCategory.RefloatingMachineryDamage] = new(
            GaPoolKind.GaSacrifice,
            "约克-安特卫普规则 规则七（脱浅）；《海商法》第193条",
            "为使搁浅船舶脱浅而有意超负荷使用机器造成的损坏，属共同海损牺牲",
            InterestType.Ship),

        [LossCategory.IntentionalStranding] = new(
            GaPoolKind.GaSacrifice,
            "约克-安特卫普规则 规则五（有意坐滩）；《海商法》第193条",
            "为避免碰撞/沉没、保全船货而有意坐滩造成的损坏，属共同海损牺牲",
            InterestType.Ship),

        [LossCategory.LostFreight] = new(
            GaPoolKind.GaSacrifice,
            "约克-安特卫普规则 规则十七（分摊价值含牺牲加回）；《海商法》第199条",
            "GA 抛货/牺牲导致承运人承担风险的到付运费无法收取，属运费共同海损牺牲",
            InterestType.Freight),

        [LossCategory.PortOfRefugeCharges] = new(
            GaPoolKind.GaExpense,
            "《海商法》第194条",
            "船舶因意外/特殊情况损坏，为安全完成航程驶入避难港而支付的港口费、引航、拖轮、停泊等费用，属共同海损费用",
            InterestType.Ship),

        [LossCategory.CargoHandlingAtRefuge] = new(
            GaPoolKind.GaExpense,
            "《海商法》第194条",
            "为修理船舶等共同安全需要，在避难港卸载、储存、重装、搬移货物所支付的费用，属共同海损费用",
            InterestType.Ship),

        [LossCategory.CrewWagesAndMaintenance] = new(
            GaPoolKind.GaExpense,
            "《海商法》第194条；约克-安特卫普规则 规则十一",
            "船舶在避难港停留期间（停航段）的船员工资、伙食、给养，属共同海损费用",
            InterestType.Ship),

        [LossCategory.ExtraFuelAndStores] = new(
            GaPoolKind.GaExpense,
            "《海商法》第194条；约克-安特卫普规则 规则九",
            "因绕航避难、停航作业而额外消耗的燃料、物料，属共同海损费用",
            InterestType.Ship),

        [LossCategory.TemporaryRepair] = new(
            GaPoolKind.GaExpense,
            "《海商法》第194条",
            "为使船舶能安全完成本航程而在避难港进行的临时修理费用，属共同海损费用",
            InterestType.Ship),

        [LossCategory.SalvageReward] = new(
            GaPoolKind.GaExpense,
            "《海商法》第175–190条（海难救助）；约克-安特卫普规则 规则六",
            "对遭遇共同危险的船货进行救助所支付的救助报酬，属共同海损费用",
            InterestType.Ship),

        [LossCategory.OrdinaryWearAndTear] = new(
            GaPoolKind.Excluded,
            "《海商法》第193条",
            "船舶自然磨损、正常保养维修，与共同安全措施无直接因果，属单独海损，不摊",
            InterestType.Ship),

        [LossCategory.OrdinaryRepair] = new(
            GaPoolKind.Excluded,
            "《海商法》第193条",
            "非因 GA 措施直接造成的常规修理（如航程结束后的永久修理），属单独海损，不摊",
            InterestType.Ship),

        [LossCategory.MachineryOwnDefect] = new(
            GaPoolKind.Excluded,
            "《海商法》第193条",
            "机器自身缺陷/故障的修理费用由船东自行承担，属单独海损；但因此驶入避难港引发的、为共同安全的特殊费用另按 GA 认定",
            InterestType.Ship),

        [LossCategory.CargoInherentVice] = new(
            GaPoolKind.Excluded,
            "《海商法》第193条",
            "货物固有缺陷、自然损耗或包装不良所致损失，由货主自行承担，属单独海损，不摊",
            InterestType.Cargo),

        [LossCategory.CollisionDamage] = new(
            GaPoolKind.Excluded,
            "《海商法》第193条",
            "碰撞等意外事故造成的损失并非为共同安全有意作出的牺牲，属单独海损（责任认定另案处理）",
            null),

        [LossCategory.DelayLoss] = new(
            GaPoolKind.Excluded,
            "《海商法》第193条第2款",
            "无论在航程中或结束后发生的迟延损失（船期损失、租金损失、行市损失等间接损失），均不得列入共同海损",
            null),

        [LossCategory.RoutinePortCall] = new(
            GaPoolKind.Excluded,
            "《海商法》第193条",
            "按原定运输合同正常挂靠中途港发生的费用，不具有特殊性，不属共同海损",
            null),

        [LossCategory.Other] = new(
            GaPoolKind.Excluded,
            "《海商法》第193条",
            "未归入已知 GA 类别的项目，须有事实认定证明其为共同安全有意作出的特殊牺牲/费用，否则不得入算",
            null)
    };

    /// <summary>对单笔损失明细作出分类。纯函数，无副作用。</summary>
    public static ClassificationResult Classify(LossItemInput item)
    {
        ArgumentNullException.ThrowIfNull(item);

        var rule = Rules.TryGetValue(item.Category, out var r) ? r : Rules[LossCategory.Other];
        var poolKind = rule.DefaultPoolKind;
        var reason = rule.DefaultReason;

        // 事实闸门 1：牺牲必须是"为共同安全有意作出"。
        if (poolKind == GaPoolKind.GaSacrifice && item.VoluntaryForCommonSafety == false)
        {
            poolKind = GaPoolKind.Excluded;
            reason = "该牺牲经查明并非为共同安全有意、合理地采取，不满足共同海损构成要件，按单独海损处理";
        }

        // 事实闸门 2：费用必须是"特殊费用"而非常态营运开支。
        if (poolKind == GaPoolKind.GaExpense && item.Extraordinary == false)
        {
            poolKind = GaPoolKind.Excluded;
            reason = "该费用属于正常营运开支，不具有特殊性，不列入共同海损";
        }

        // Other 类别：事实 flag 是入算的唯一依据。
        if (item.Category == LossCategory.Other)
        {
            if (item.VoluntaryForCommonSafety == true)
            {
                poolKind = GaPoolKind.GaSacrifice;
                reason = "经理算认定，该项是为共同安全有意、合理采取措施直接造成的特殊牺牲";
            }
            else if (item.Extraordinary == true)
            {
                poolKind = GaPoolKind.GaExpense;
                reason = "经理算认定，该项是为共同安全支付的特殊费用";
            }
            else
            {
                poolKind = GaPoolKind.Excluded;
                reason = "缺少“为共同安全有意作出/特殊费用”的事实认定，不能列入共同海损";
            }
        }

        var allowed = Money.Round2(item.AllowedAmount ?? item.Amount);
        var bearer = item.Bearer ?? rule.DefaultBearer;

        return new ClassificationResult(item, poolKind, allowed, bearer, reason, rule.Basis);
    }

    /// <summary>全部类别规则（供文档/诊断使用）。</summary>
    public static IReadOnlyDictionary<LossCategory, CategoryRule> AllRules => Rules;
}

/// <summary>分类内部结果。</summary>
public sealed record ClassificationResult(
    LossItemInput Item,
    GaPoolKind PoolKind,
    decimal AllowedAmount,
    InterestType? ResolvedBearer,
    string Reason,
    string Basis)
{
    public bool Included => PoolKind != GaPoolKind.Excluded;
}
