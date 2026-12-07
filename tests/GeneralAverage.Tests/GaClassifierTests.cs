using GeneralAverage.Core.Classification;
using GeneralAverage.Core.Models;
using GeneralAverage.Core.Samples;

namespace GeneralAverage.Tests;

/// <summary>GA 分类规则测试：只有为共同安全有意作出的牺牲/特殊费用才入算。</summary>
public class GaClassifierTests
{
    private static LossItemInput Item(LossCategory category, decimal amount = 1000m,
        bool? voluntary = null, bool? extraordinary = null, InterestType? bearer = null,
        string? owner = null) => new()
    {
        Id = "T1",
        Description = "test",
        Category = category,
        Amount = amount,
        VoluntaryForCommonSafety = voluntary,
        Extraordinary = extraordinary,
        Bearer = bearer,
        CargoOwnerId = owner
    };

    [Fact]
    public void JettisonCargo_Is_GaSacrifice_And_Defaults_To_Cargo()
    {
        var c = GaClassifier.Classify(Item(LossCategory.JettisonCargo, bearer: InterestType.Cargo, owner: "C1"));
        Assert.True(c.Included);
        Assert.Equal(GaPoolKind.GaSacrifice, c.PoolKind);
        Assert.Equal(InterestType.Cargo, c.ResolvedBearer);
        Assert.Contains("193", c.Basis);
    }

    [Fact]
    public void Jettison_Not_For_Common_Safety_Is_Excluded_As_Particular()
    {
        // 事实闸门：类别虽是抛货，但若查明并非为共同安全有意作出，仍排除。
        var c = GaClassifier.Classify(Item(LossCategory.JettisonCargo, voluntary: false,
            bearer: InterestType.Cargo, owner: "C1"));
        Assert.False(c.Included);
        Assert.Equal(GaPoolKind.Excluded, c.PoolKind);
        Assert.Contains("并非为共同安全", c.Reason);
    }

    [Theory]
    [InlineData(LossCategory.DelayLoss)]
    [InlineData(LossCategory.OrdinaryWearAndTear)]
    [InlineData(LossCategory.OrdinaryRepair)]
    [InlineData(LossCategory.MachineryOwnDefect)]
    [InlineData(LossCategory.CargoInherentVice)]
    [InlineData(LossCategory.CollisionDamage)]
    [InlineData(LossCategory.RoutinePortCall)]
    public void Particular_And_Indirect_Losses_Are_Excluded(LossCategory category)
    {
        var c = GaClassifier.Classify(Item(category));
        Assert.Equal(GaPoolKind.Excluded, c.PoolKind);
        Assert.False(c.Included);
    }

    [Fact]
    public void DelayLoss_Basis_Cites_Article_193_Paragraph2()
    {
        var c = GaClassifier.Classify(Item(LossCategory.DelayLoss, 300_000m));
        Assert.Contains("第193条第2款", c.Basis);
    }

    [Theory]
    [InlineData(LossCategory.PortOfRefugeCharges)]
    [InlineData(LossCategory.CargoHandlingAtRefuge)]
    [InlineData(LossCategory.CrewWagesAndMaintenance)]
    [InlineData(LossCategory.ExtraFuelAndStores)]
    [InlineData(LossCategory.TemporaryRepair)]
    [InlineData(LossCategory.SalvageReward)]
    public void Refuge_Expenses_Are_GaExpenses(LossCategory category)
    {
        var c = GaClassifier.Classify(Item(category, extraordinary: true));
        Assert.True(c.Included);
        Assert.Equal(GaPoolKind.GaExpense, c.PoolKind);
    }

    [Fact]
    public void Ordinary_Expense_Flag_Overrides_Ga_Category_To_Excluded()
    {
        var c = GaClassifier.Classify(Item(LossCategory.PortOfRefugeCharges, extraordinary: false));
        Assert.Equal(GaPoolKind.Excluded, c.PoolKind);
    }

    [Fact]
    public void Other_Category_Requires_Fact_Flags_To_Enter_Pool()
    {
        Assert.Equal(GaPoolKind.Excluded, GaClassifier.Classify(Item(LossCategory.Other)).PoolKind);

        var sacrifice = GaClassifier.Classify(Item(LossCategory.Other, voluntary: true));
        Assert.Equal(GaPoolKind.GaSacrifice, sacrifice.PoolKind);

        var expense = GaClassifier.Classify(Item(LossCategory.Other, extraordinary: true));
        Assert.Equal(GaPoolKind.GaExpense, expense.PoolKind);
    }

    [Fact]
    public void AllowedAmount_Overrides_Claimed_And_Is_Rounded()
    {
        // 未给 AllowedAmount 时按申报额 Round2（AwayFromZero → 100.01）。
        var c = GaClassifier.Classify(Item(LossCategory.JettisonShipProperty, 100.005m));
        Assert.Equal(100.01m, c.AllowedAmount);

        var item = Item(LossCategory.JettisonShipProperty, 1000m);
        item.AllowedAmount = 980.555m;
        Assert.Equal(980.56m, GaClassifier.Classify(item).AllowedAmount);
    }

    [Fact]
    public void Demo_Voyage_Classifies_Exactly_Three_Sacrifices_Six_Expenses_Four_Excluded()
    {
        var request = DemoVoyage.Create();
        var results = request.Losses.Select(GaClassifier.Classify).ToList();

        Assert.Equal(13, results.Count);
        Assert.Equal(3, results.Count(c => c.PoolKind == GaPoolKind.GaSacrifice));
        Assert.Equal(6, results.Count(c => c.PoolKind == GaPoolKind.GaExpense));
        Assert.Equal(4, results.Count(c => c.PoolKind == GaPoolKind.Excluded));

        // 被排除的正好是 L20-L23（常规修理、两笔迟延/行市、固有缺陷）。
        var excludedIds = results.Where(c => c.PoolKind == GaPoolKind.Excluded)
            .Select(c => c.Item.Id).OrderBy(id => id).ToList();
        Assert.Equal(new[] { "L20", "L21", "L22", "L23" }, excludedIds);
    }
}
