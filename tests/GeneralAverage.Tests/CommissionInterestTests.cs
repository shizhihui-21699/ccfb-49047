using GeneralAverage.Core.Finance;
using GeneralAverage.Core.Models;
using GeneralAverage.Core.Samples;

namespace GeneralAverage.Tests;

/// <summary>垫付款佣金与利息测试：201 条豁免类别 + 停航区间天数钳制 + 演示案例精确数值。</summary>
public class CommissionInterestTests
{
    private static readonly AdjustmentRules Rules = new()
    {
        CommissionRate = 0.02m,
        InterestAnnualRate = 0.07m,
        DaysPerYear = 365
    };

    [Theory]
    [InlineData(DisbursementKind.CrewWages, false)]
    [InlineData(DisbursementKind.Provisions, false)]
    [InlineData(DisbursementKind.FuelStores, false)]
    [InlineData(DisbursementKind.PortCharges, true)]
    [InlineData(DisbursementKind.CargoHandling, true)]
    [InlineData(DisbursementKind.Repair, true)]
    [InlineData(DisbursementKind.Salvage, true)]
    [InlineData(DisbursementKind.PilotTugBerth, true)]
    [InlineData(DisbursementKind.Other, true)]
    public void Commissionable_Follows_Article201_Exclusions(DisbursementKind kind, bool expected)
    {
        Assert.Equal(expected, CommissionInterestCalculator.IsCommissionableByLaw(kind));
    }

    [Fact]
    public void Demo_Finance_Charges_Match_Hand_Calculation()
    {
        var req = DemoVoyage.Create();
        var calc = CommissionInterestCalculator.Calculate(req.Disbursements, req.Detention, Rules);

        // 可计佣本金 = 128000 + 96000 + 150000 + 80000 = 454000
        Assert.Equal(454_000m, calc.CommissionablePrincipal);
        // 佣金 = 2% × 454000 = 9080
        Assert.Equal(9_080.00m, calc.Commission);

        Assert.Equal(11, calc.DetentionDays);

        var byId = calc.Lines.ToDictionary(l => l.Disbursement.Id);

        // D01 03-10 支付，停航 03-10~03-21 → 11 天：128000*7%*11/365 = 270.03
        Assert.Equal(11, byId["D01"].InterestDays);
        Assert.Equal(270.03m, byId["D01"].Interest);
        Assert.Equal(2_560.00m, byId["D01"].Commission); // 128000*2%

        // D02 03-12 → 9 天：96000*7%*9/365 = 165.70；佣金 1920
        Assert.Equal(9, byId["D02"].InterestDays);
        Assert.Equal(165.70m, byId["D02"].Interest);
        Assert.Equal(1_920.00m, byId["D02"].Commission);

        // D03 船员工资：法定不计佣金；03-21 结束日支付 → 0 天利息
        Assert.False(byId["D03"].Commissionable);
        Assert.Equal(0m, byId["D03"].Commission);
        Assert.Equal(0, byId["D03"].InterestDays);
        Assert.Equal(0m, byId["D03"].Interest);

        // D04 燃料：不计佣金；03-11 → 10 天：28000*7%*10/365 = 53.70
        Assert.False(byId["D04"].Commissionable);
        Assert.Equal(10, byId["D04"].InterestDays);
        Assert.Equal(53.70m, byId["D04"].Interest);

        // D05 修理 03-18 → 3 天：150000*7%*3/365 = 86.30；佣金 3000
        Assert.Equal(3, byId["D05"].InterestDays);
        Assert.Equal(86.30m, byId["D05"].Interest);
        Assert.Equal(3_000.00m, byId["D05"].Commission);

        // D06 救助 03-10 → 11 天：80000*7%*11/365 = 168.77；佣金 1600
        Assert.Equal(11, byId["D06"].InterestDays);
        Assert.Equal(168.77m, byId["D06"].Interest);
        Assert.Equal(1_600.00m, byId["D06"].Commission);

        // 利息合计（逐笔分位后相加）= 270.03+165.70+0+53.70+86.30+168.77 = 744.50
        Assert.Equal(744.50m, calc.Interest);
    }

    [Fact]
    public void Interest_Days_Are_Clamped_Into_Detention_Window()
    {
        var detention = new DetentionPeriod
        {
            Start = new DateOnly(2026, 3, 10),
            End = new DateOnly(2026, 3, 20) // 10 天
        };

        // 支付早于停航开始 → 自开始日起算，10 天。
        var early = new DisbursementInput { Id = "X", Amount = 100_000m, PaidOn = new DateOnly(2026, 3, 1) };
        Assert.Equal(10, CommissionInterestCalculator.InterestDaysOverDetention(early, detention));

        // 支付晚于停航结束 → 0 天。
        var late = new DisbursementInput { Id = "Y", Amount = 100_000m, PaidOn = new DateOnly(2026, 3, 25) };
        Assert.Equal(0, CommissionInterestCalculator.InterestDaysOverDetention(late, detention));

        // 无支付日 → 整段停航天数。
        var undated = new DisbursementInput { Id = "Z", Amount = 100_000m };
        Assert.Equal(10, CommissionInterestCalculator.InterestDaysOverDetention(undated, detention));

        // 无停航期间 → 0 天（利息为 0，由校验器告警）。
        Assert.Equal(0, CommissionInterestCalculator.InterestDaysOverDetention(undated, null));
    }

    [Fact]
    public void Explicit_Days_Override_And_Commission_Override_Are_Respected()
    {
        var req = new AdjustmentRequest
        {
            Detention = new DetentionPeriod { Start = new DateOnly(2026, 1, 1), End = new DateOnly(2026, 1, 10) },
            Disbursements =
            {
                new DisbursementInput
                {
                    Id = "D", Kind = DisbursementKind.CrewWages, Amount = 10_000m,
                    InterestDaysOverride = 30, CommissionableOverride = true
                }
            }
        };
        var calc = CommissionInterestCalculator.Calculate(req.Disbursements, req.Detention, Rules);
        var line = calc.Lines[0];
        Assert.True(line.Commissionable);           // 显式覆盖法定豁免
        Assert.Equal(200.00m, line.Commission);      // 10000*2%
        Assert.Equal(30, line.InterestDays);
        Assert.Equal(10000m * 0.07m * 30 / 365m, line.Interest, 2); // 容差到分
    }
}
