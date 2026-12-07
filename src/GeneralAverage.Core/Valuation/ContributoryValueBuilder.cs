using GeneralAverage.Core.Classification;
using GeneralAverage.Core.Models;

namespace GeneralAverage.Core.Valuation;

/// <summary>
/// 一个参与分摊的利益方（船/运费/一个货主）及其分摊基数。
/// 基数恒等式（《海商法》第 199 条）：
/// <list type="bullet">
/// <item>船舶基数 = 航程终止时实际价值 + 归属船舶的 GA 牺牲；</item>
/// <item>运费基数 = 承担风险的到付运费 − 事故后完成航程的营运费用 + 运费 GA 牺牲；</item>
/// <item>货物基数 = 货物价值（目的港净值/CIF/卸载港净值/出售净得）+ 归属该货主的 GA 牺牲。</item>
/// </list>
/// 牺牲之所以要加回基数，是因为被牺牲的财产本身也是共同安全的受益方，
/// 不能因财产已灭失就退出分摊——否则牺牲方只需拿补偿而不担分摊，循环利益失衡。
/// </summary>
internal sealed record ContributoryParty(
    InterestType InterestType,
    string PartyId,
    string PartyName,
    decimal InputValue,
    decimal ValueDeduction,
    decimal SacrificeAddBack,
    decimal Base,
    string? Note);

internal sealed record ContributoryBuildResult(
    IReadOnlyList<ContributoryParty> Parties,
    IReadOnlyList<ExcludedInterestView> ExcludedInterests,
    IReadOnlyList<string> Warnings);

/// <summary>
/// 分摊价值构建器：把分类后的 GA 牺牲按归属加回到各利益方基数，
/// 并按 <see cref="MidVoyageCargoPolicy"/> 处理中途卸下/售出/正常中途交付的货物。
/// </summary>
internal static class ContributoryValueBuilder
{
    public static ContributoryBuildResult Build(
        AdjustmentRequest request,
        IReadOnlyList<ClassificationResult> classifications)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(classifications);

        var warnings = new List<string>();
        var excluded = new List<ExcludedInterestView>();
        var parties = new List<ContributoryParty>();

        // ── 1. 汇总各方的 GA 牺牲（加回额）──────────────────────────
        decimal shipSacrifice = SumSacrifice(classifications, InterestType.Ship, ownerId: null);
        decimal freightSacrifice = SumSacrifice(classifications, InterestType.Freight, ownerId: null);

        var cargoSacrificeByOwner = classifications
            .Where(c => c.Included
                         && c.PoolKind == GaPoolKind.GaSacrifice
                         && c.ResolvedBearer == InterestType.Cargo)
            .GroupBy(c => c.Item.CargoOwnerId ?? string.Empty)
            .ToDictionary(g => g.Key, g => Money.Round2(g.Sum(c => c.AllowedAmount)));

        // 归属到不存在货主的牺牲（校验器通常已拦截，这里防御性告警）。
        foreach (var ownerId in cargoSacrificeByOwner.Keys)
        {
            if (!request.Cargo.Any(c => c.OwnerId == ownerId))
            {
                warnings.Add($"GA 牺牲归属货主 '{ownerId}' 在货物清单中不存在，该笔加回无法落到具体货主基数");
            }
        }

        // ── 2. 船舶 ────────────────────────────────────────────────
        if (request.Ship is { } ship)
        {
            decimal shipBase = ship.ActualValueAtVoyageEnd + shipSacrifice;
            parties.Add(new ContributoryParty(
                InterestType.Ship,
                ship.Id,
                ship.Name,
                ship.ActualValueAtVoyageEnd,
                ValueDeduction: 0m,
                SacrificeAddBack: shipSacrifice,
                Base: Money.Round2(shipBase),
                Note: shipSacrifice > 0
                    ? $"航程终止实际价值 {Money.Fmt(ship.ActualValueAtVoyageEnd)} + 船舶GA牺牲加回 {Money.Fmt(shipSacrifice)}"
                    : "航程终止时实际价值"));
        }

        // ── 3. 运费 ───────────────────────────────────────────────
        if (request.Freight is { } freight)
        {
            decimal netFreight = freight.GrossFreightAtRisk - freight.PostGaCompletionCosts;
            decimal freightBase = netFreight + freightSacrifice;
            parties.Add(new ContributoryParty(
                InterestType.Freight,
                freight.Id,
                freight.Name,
                freight.GrossFreightAtRisk,
                freight.PostGaCompletionCosts,
                freightSacrifice,
                Money.Round2(freightBase),
                $"到付运费 {Money.Fmt(freight.GrossFreightAtRisk)} − 续航营运费用 {Money.Fmt(freight.PostGaCompletionCosts)}"
                + (freightSacrifice > 0 ? $" + 运费牺牲加回 {Money.Fmt(freightSacrifice)}" : string.Empty)));
        }

        // ── 4. 货物（逐货主，适用中途卸货政策）──────────────────────
        foreach (var cargo in request.Cargo)
        {
            decimal sac = cargoSacrificeByOwner.GetValueOrDefault(cargo.OwnerId);

            switch (cargo.DischargeStatus)
            {
                case CargoDischargeStatus.RoutineDischargeBeforeCasualty:
                    excluded.Add(new ExcludedInterestView(
                        cargo.OwnerId,
                        cargo.OwnerName,
                        "该货在共同海损行为发生前已按运输合同在预定中途港正常交付，"
                        + "事故发生时不在船上、未遭遇共同危险、亦非 GA 措施受益方，依受益分摊原则不参与分摊"));
                    if (sac > 0)
                    {
                        warnings.Add($"货主 {cargo.OwnerId} 被标记为事故前正常中途交付，却存在归属其的 GA 牺牲 {Money.Fmt(sac)}，请核对明细归属");
                    }
                    break;

                case CargoDischargeStatus.DischargedForGaAtRefuge
                    when request.Rules.MidVoyageCargoPolicy == MidVoyageCargoPolicy.ExcludeGaDischarged:
                    excluded.Add(new ExcludedInterestView(
                        cargo.OwnerId,
                        cargo.OwnerName,
                        "适用 ExcludeGaDischarged 保守政策：在避难港中途卸下的货物一律不参与分摊"));
                    break;

                case CargoDischargeStatus.DischargedForGaAtRefuge:
                    parties.Add(new ContributoryParty(
                        InterestType.Cargo,
                        cargo.OwnerId,
                        cargo.OwnerName,
                        cargo.Value,
                        ValueDeduction: 0m,
                        SacrificeAddBack: sac,
                        Base: Money.Round2(cargo.Value + sac),
                        Note: "为共同安全在避难港卸下（GA 卸载/储存/重装措施的受益方），"
                              + "按卸载港净价值计列并加回自身 GA 牺牲；本服务默认政策：中途 GA 卸货货应摊"));
                    break;

                case CargoDischargeStatus.SoldBeforeDestination:
                    parties.Add(new ContributoryParty(
                        InterestType.Cargo,
                        cargo.OwnerId,
                        cargo.OwnerName,
                        cargo.Value,
                        ValueDeduction: 0m,
                        SacrificeAddBack: sac,
                        Base: Money.Round2(cargo.Value + sac),
                        Note: "抵达目的港前售出，依《海商法》第199条按出售净得计列并加回 GA 牺牲"));
                    break;

                default:
                    parties.Add(new ContributoryParty(
                        InterestType.Cargo,
                        cargo.OwnerId,
                        cargo.OwnerName,
                        cargo.Value,
                        ValueDeduction: 0m,
                        SacrificeAddBack: sac,
                        Base: Money.Round2(cargo.Value + sac),
                        Note: sac > 0 ? $"货物价值 {Money.Fmt(cargo.Value)} + GA牺牲加回 {Money.Fmt(sac)}" : null));
                    break;
            }
        }

        return new ContributoryBuildResult(parties, excluded, warnings);
    }

    private static decimal SumSacrifice(
        IReadOnlyList<ClassificationResult> classifications,
        InterestType bearer,
        string? ownerId)
    {
        var query = classifications.Where(c =>
            c.Included
            && c.PoolKind == GaPoolKind.GaSacrifice
            && c.ResolvedBearer == bearer);

        if (ownerId is not null)
        {
            query = query.Where(c => c.Item.CargoOwnerId == ownerId);
        }

        return Money.Round2(query.Sum(c => c.AllowedAmount));
    }
}
