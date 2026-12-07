using GeneralAverage.Core;
using GeneralAverage.Core.Models;
using GeneralAverage.Core.Samples;
using GeneralAverage.Core.Validation;

namespace GeneralAverage.Tests;

/// <summary>演示航次端到端理算：锁定手算的池构成、基数、结算恒等式。</summary>
public class AdjusterEndToEndTests
{
    private readonly GeneralAverageAdjuster _adjuster = new();

    private AdjustmentResult RunDemo() => _adjuster.Adjust(DemoVoyage.Create());

    [Fact]
    public void Demo_Pool_Components_Are_Exactly_Hand_Calculated()
    {
        var r = RunDemo();

        // GA 牺牲：L01 抛货 480000 + L02 抛船物料 35000 + L03 运费牺牲 38400 = 553400
        Assert.Equal(553_400.00m, r.Pool.SacrificeTotal);
        // GA 费用：128000+96000+42000+28000+150000+80000 = 524000
        Assert.Equal(524_000.00m, r.Pool.ExpenseTotal);
        Assert.Equal(9_080.00m, r.Pool.Commission);
        Assert.Equal(744.50m, r.Pool.Interest);
        // P = 553400 + 524000 + 9080 + 744.50 = 1087224.50
        Assert.Equal(1_087_224.50m, r.Pool.Total);
    }

    [Fact]
    public void Demo_Contributory_Bases_Include_Sacrifice_AddBack_And_MidCargo_Policy()
    {
        var r = RunDemo();
        var byId = r.Interests.ToDictionary(i => i.PartyId);

        Assert.Equal(9_035_000m, byId["SHIP"].ContributoryBase);       // 9,000,000 + 35,000
        Assert.Equal(1_088_400m, byId["FREIGHT"].ContributoryBase);    // 1,100,000 - 50,000 + 38,400
        Assert.Equal(1_680_000m, byId["C01"].ContributoryBase);        // 1,200,000 + 480,000
        Assert.Equal(600_000m, byId["C02"].ContributoryBase);
        Assert.Equal(350_000m, byId["C03"].ContributoryBase);
        Assert.Equal(420_000m, byId["C04"].ContributoryBase);         // 避难港 GA 卸货，按卸载净值
        Assert.Equal(120_000m, byId["C05"].ContributoryBase);         // 中途售出净得

        // C06 事故前正常中途交付 → 排除
        Assert.DoesNotContain(r.Interests, i => i.PartyId == "C06");
        var excluded = Assert.Single(r.ExcludedInterests);
        Assert.Equal("C06", excluded.PartyId);

        decimal totalBase = r.Interests.Sum(i => i.ContributoryBase);
        Assert.Equal(13_293_400m, totalBase);

        // 牺牲加回总额必须等于 GA 牺牲池总额（加回的钱从哪来、回哪去，勾稽一致）
        Assert.Equal(r.Pool.SacrificeTotal, r.Interests.Sum(i => i.SacrificeAddBack));
    }

    [Fact]
    public void Demo_Rate_Is_Pool_Over_TotalBase_And_Trial_Converged()
    {
        var r = RunDemo();
        decimal totalBase = r.Interests.Sum(i => i.ContributoryBase);
        decimal expectedRate = r.Pool.Total / totalBase;

        Assert.True(r.Trial.Converged);
        Assert.True(r.Trial.RoundCount >= 2);
        Assert.Equal(expectedRate, r.ApportionmentRate);
        Assert.Equal(expectedRate, r.Trial.FinalRate);

        // 首轮猜测基于申报价值合计 12,790,000，与含加回的最终费率不同——
        // 这正是"基数要把牺牲加回去、只能反复试算"的咬合点。
        Assert.NotEqual(r.Trial.InitialGuessRate, r.Trial.FinalRate);
        Assert.Equal(1_087_224.50m / 12_790_000m, r.Trial.InitialGuessRate);

        // 最后一轮费率差已收敛到容差内。
        Assert.True(r.Trial.RoundDetails[^1].RateDelta <= 0.0000001m);
    }

    [Fact]
    public void Demo_Contributions_Balance_To_Pool_And_Settlement_Nets_Sum_Zero()
    {
        var r = RunDemo();

        // 分位平衡后分摊额合计严格等于损失池。
        Assert.Equal(r.Pool.Total, r.Settlement.TotalContributions);
        Assert.Equal(r.Pool.Total, r.Interests.Sum(i => i.Contribution));

        // 每个方的分摊额 ≈ 基数 × 费率（误差仅分位舍入）。
        foreach (var p in r.Interests)
        {
            decimal expected = Money.Round2(p.ContributoryBase * r.ApportionmentRate);
            Assert.Equal(expected, p.Contribution);
            Assert.Equal(Money.Round2(p.BaseShare), Money.Round2(p.ContributoryBase / r.Interests.Sum(x => x.ContributoryBase)));
        }

        // 逐行净结算公式。
        foreach (var p in r.Interests)
        {
            decimal expectedNet = Money.Round2(p.Contribution - p.SacrificeAllowance - p.AdvanceReimbursement);
            Assert.Equal(expectedNet, p.NetSettlement);
        }

        // 双分录平衡：Σ净结算 = 0。
        Assert.True(r.Settlement.Balanced);
        Assert.Equal(0m, r.Settlement.NetSum);

        // 关键结算方向：抛货货主 C01 是最大受偿方；船东净支付（承担分摊并收回垫款）。
        var c01 = r.Interests.Single(i => i.PartyId == "C01");
        Assert.Equal(480_000m, c01.SacrificeAllowance);
        Assert.True(c01.NetSettlement < 0, $"抛货货主应净受偿，实际净结算 {c01.NetSettlement}");

        var ship = r.Interests.Single(i => i.PartyId == "SHIP");
        Assert.Equal(35_000m, ship.SacrificeAllowance);
        Assert.Equal(533_824.50m, ship.AdvanceReimbursement); // 524000 费用 + 9080 佣金 + 744.50 利息
        Assert.True(ship.NetSettlement > 0, $"船东扣除垫款返还后应净支付，实际 {ship.NetSettlement}");

        var freight = r.Interests.Single(i => i.PartyId == "FREIGHT");
        Assert.Equal(38_400m, freight.SacrificeAllowance);
        Assert.True(freight.NetSettlement > 0);

        // 无牺牲的纯受益货主均为净支付。
        foreach (var id in new[] { "C02", "C03", "C04", "C05" })
        {
            Assert.True(r.Interests.Single(i => i.PartyId == id).NetSettlement > 0,
                $"纯受益货主 {id} 应净支付");
        }
    }

    [Fact]
    public void ExcludeGaDischarged_Policy_Keeps_Routine_Exclusion_And_Drops_C04_Base()
    {
        var request = DemoVoyage.Create();
        request.Rules.MidVoyageCargoPolicy = MidVoyageCargoPolicy.ExcludeGaDischarged;

        var r = _adjuster.Adjust(request);

        Assert.DoesNotContain(r.Interests, i => i.PartyId == "C04");
        var excludedIds = r.ExcludedInterests.Select(e => e.PartyId).OrderBy(id => id).ToList();
        Assert.Equal(new[] { "C04", "C06" }, excludedIds);

        decimal totalBase = r.Interests.Sum(i => i.ContributoryBase);
        Assert.Equal(12_873_400m, totalBase); // 13,293,400 - 420,000
        Assert.True(r.Settlement.Balanced);
        Assert.Equal(MidVoyageCargoPolicy.ExcludeGaDischarged, r.AppliedMidCargoPolicy);
        Assert.Contains("保守口径", r.MidCargoPolicyDecision);
    }

    [Fact]
    public void Validation_Errors_Are_Thrown_With_Issue_Codes()
    {
        var badAmount = DemoVoyage.Create();
        badAmount.Losses[0].Amount = -1m;
        var ex1 = Assert.Throws<AdjustmentValidationException>(() => _adjuster.Adjust(badAmount));
        Assert.Contains(ex1.Issues, i => i.Code.StartsWith("LOSS_NEGATIVE_AMOUNT_"));

        var noShip = DemoVoyage.Create();
        noShip.Ship = null;
        var ex2 = Assert.Throws<AdjustmentValidationException>(() => _adjuster.Adjust(noShip));
        Assert.Contains(ex2.Issues, i => i.Code == "SHIP_MISSING");

        var badOwner = DemoVoyage.Create();
        badOwner.Losses.Single(l => l.Id == "L01").CargoOwnerId = "C99";
        var ex3 = Assert.Throws<AdjustmentValidationException>(() => _adjuster.Adjust(badOwner));
        Assert.Contains(ex3.Issues, i => i.Code == "CARGO_OWNER_NOT_FOUND_L01");

        var badRate = DemoVoyage.Create();
        badRate.Rules.CommissionRate = 2m;
        Assert.Throws<AdjustmentValidationException>(() => _adjuster.Adjust(badRate));
    }

    [Fact]
    public void Missing_Detention_Produces_Warning_And_Zero_Interest()
    {
        var request = DemoVoyage.Create();
        request.Detention = null;
        var r = _adjuster.Adjust(request);

        Assert.Contains(r.Warnings, w => w.Contains("停航期间"));
        Assert.Equal(0m, r.Finance.Interest);
        Assert.Equal(0m, r.Pool.Interest);
        Assert.True(r.Settlement.Balanced);
    }

    [Fact]
    public void Json_Contract_RoundTrip_Produces_Same_Adjustment()
    {
        var request = DemoVoyage.Create();
        var json = GaJson.Serialize(request);
        var restored = GaJson.Deserialize<AdjustmentRequest>(json);
        Assert.NotNull(restored);

        var r1 = _adjuster.Adjust(request);
        var r2 = _adjuster.Adjust(restored!);

        Assert.Equal(r1.Pool.Total, r2.Pool.Total);
        Assert.Equal(r1.ApportionmentRate, r2.ApportionmentRate);

        var m1 = r1.Interests.ToDictionary(i => i.PartyId);
        var m2 = r2.Interests.ToDictionary(i => i.PartyId);
        Assert.Equal(m1.Keys.OrderBy(k => k), m2.Keys.OrderBy(k => k));
        foreach (var key in m1.Keys)
        {
            Assert.Equal(m1[key].Contribution, m2[key].Contribution);
            Assert.Equal(m1[key].ContributoryBase, m2[key].ContributoryBase);
        }
    }

    [Fact]
    public void Empty_Request_With_No_Losses_Fails_Validation()
    {
        var req = new AdjustmentRequest
        {
            VoyageId = "EMPTY",
            Ship = new ShipInterestInput { ActualValueAtVoyageEnd = 1_000_000m }
        };
        var ex = Assert.Throws<AdjustmentValidationException>(() => _adjuster.Adjust(req));
        Assert.Contains(ex.Issues, i => i.Code == "NO_LOSS_DETAIL");
    }
}
