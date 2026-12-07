using System.Text;
using GeneralAverage.Core;
using GeneralAverage.Core.Models;

namespace GeneralAverage.Cli;

/// <summary>把理算结果渲染为中文终端报告（宽字符对齐、box 表格）。</summary>
public static class ReportPrinter
{
    public static string Render(AdjustmentResult r)
    {
        var sb = new StringBuilder();
        var line = new string('=', 96);
        var thin = new string('-', 96);

        sb.AppendLine(line);
        sb.AppendLine($"  共同海损理算报告  航次 {r.VoyageId}  {r.VesselName}");
        if (!string.IsNullOrWhiteSpace(r.VoyageRoute)) sb.AppendLine($"  航线：{r.VoyageRoute}");
        if (!string.IsNullOrWhiteSpace(r.RefugePort)) sb.AppendLine($"  避难港：{r.RefugePort}");
        if (!string.IsNullOrWhiteSpace(r.Adjuster)) sb.AppendLine($"  理算方：{r.Adjuster}");
        sb.AppendLine($"  出具时间：{r.CalculatedAt:yyyy-MM-dd HH:mm:ss zzz}");
        sb.AppendLine(line);

        // ── 0. 中途卸货政策决策 ──
        sb.AppendLine();
        sb.AppendLine("【中途卸下货物的处理决策】");
        sb.AppendLine(Wrap(r.MidCargoPolicyDecision, 94));

        // ── 1. 损失分类 ──
        sb.AppendLine();
        sb.AppendLine("一、损失明细分类（只有为共同安全有意作出的牺牲/特殊费用入算）");
        sb.AppendLine(thin);
        var classRows = r.ClassifiedLosses
            .Where(v => v.PoolKind != GaPoolKind.Excluded)
            .Select(v => new[]
            {
                v.Id,
                CategoryLabel(v.Category),
                Money.Fmt(v.ClaimedAmount),
                PoolLabel(v.PoolKind),
                Truncate(v.Reason, 46)
            }).ToList();
        foreach (var v in r.ClassifiedLosses.Where(v => v.PoolKind == GaPoolKind.Excluded))
        {
            classRows.Add(new[]
            {
                v.Id, CategoryLabel(v.Category), Money.Fmt(v.ClaimedAmount),
                PoolLabel(v.PoolKind), Truncate(v.Reason, 46)
            });
        }
        sb.Append(Table(new[] { "编号", "类别", "申报金额", "结论", "认定理由" }, classRows));

        // ── 2. 佣金与利息 ──
        sb.AppendLine();
        sb.AppendLine("二、垫付款佣金与利息（按停航期间计算；《海商法》第201条）");
        sb.AppendLine(thin);
        var finRows = r.Finance.Lines.Select(l => new[]
        {
            l.DisbursementId,
            DisbKindLabel(l.Kind),
            Money.Fmt(l.Principal),
            l.Commissionable ? "是" : "否(法定豁免)",
            Money.Fmt(l.Commission),
            l.InterestDays.ToString(),
            Money.Fmt(l.Interest)
        }).ToList();
        sb.Append(Table(new[] { "垫款", "类别", "本金", "计佣金", "佣金", "计息天", "利息" }, finRows));
        sb.AppendLine($"  停航天数：{r.Finance.DetentionDays} 天；佣金率 {Pct(r.Finance.CommissionRate)}；"
                      + $"年利率 {Pct(r.Finance.InterestAnnualRate)}（按 {r.Finance.DaysPerYear} 天折算）");
        sb.AppendLine($"  计佣本金合计：{Money.Fmt(r.Finance.CommissionablePrincipal)}；"
                      + $"佣金合计：{Money.Fmt(r.Finance.Commission)}；利息合计：{Money.Fmt(r.Finance.Interest)}");

        // ── 3. 损失池 ──
        sb.AppendLine();
        sb.AppendLine("三、共同海损损失池（待分摊总额 P）");
        sb.AppendLine(thin);
        sb.AppendLine($"  GA 牺牲合计        {Money.Fmt(r.Pool.SacrificeTotal),16}");
        sb.AppendLine($"  GA 费用合计        {Money.Fmt(r.Pool.ExpenseTotal),16}");
        sb.AppendLine($"  垫款佣金           {Money.Fmt(r.Pool.Commission),16}");
        sb.AppendLine($"  垫款利息           {Money.Fmt(r.Pool.Interest),16}");
        sb.AppendLine($"  ─────────────────────────────────────────");
        sb.AppendLine($"  损失池总额 P       {Money.Fmt(r.Pool.Total),16}");

        // ── 4. 分摊基数 ──
        sb.AppendLine();
        sb.AppendLine("四、各方分摊基数（牺牲本身加回基数；《海商法》第199条）");
        sb.AppendLine(thin);
        var baseRows = r.Interests.Select(v => new[]
        {
            PartyLabel(v.InterestType, v.PartyId),
            v.PartyName,
            Money.Fmt(v.InputValue),
            v.ValueDeduction == 0 ? "-" : Money.Fmt(v.ValueDeduction),
            v.SacrificeAddBack == 0 ? "-" : "+" + Money.Fmt(v.SacrificeAddBack),
            Money.Fmt(v.ContributoryBase),
            Pct(v.BaseShare)
        }).ToList();
        sb.Append(Table(new[] { "方", "名称", "输入价值", "扣减", "牺牲加回", "分摊基数 Bᵢ", "基数占比" }, baseRows));
        foreach (var v in r.Interests.Where(v => !string.IsNullOrWhiteSpace(v.Note)))
        {
            sb.AppendLine($"  · {v.PartyName}：{Wrap(v.Note!, 88).Replace("\n", "\n    ")}");
        }
        if (r.ExcludedInterests.Count > 0)
        {
            sb.AppendLine("  未纳入分摊的利益方：");
            foreach (var e in r.ExcludedInterests)
            {
                sb.AppendLine($"    - {e.PartyName}（{e.PartyId}）：{Wrap(e.Reason, 82).Replace("\n", "\n      ")}");
            }
        }

        // ── 5. 迭代试算 ──
        sb.AppendLine();
        sb.AppendLine("五、迭代试算过程（费率与含加回基数反复咬合至收敛）");
        sb.AppendLine(thin);
        sb.AppendLine($"  首轮猜测费率（仅按申报价值）：{Rate(r.Trial.InitialGuessRate)}");
        var trialRows = r.Trial.RoundDetails.Select(t => new[]
        {
            t.Round.ToString(),
            Rate(t.TrialRate),
            Rate(t.FullBaseRate),
            t.RateDelta.ToString("F10"),
            Money.Fmt(t.SumTrialContribution),
            Truncate(t.Note, 40)
        }).ToList();
        sb.Append(Table(new[] { "轮次", "本轮试算费率", "完整基数费率", "费率差", "试算分摊合计", "说明" }, trialRows));
        sb.AppendLine($"  收敛：{(r.Trial.Converged ? "是" : "否")}，共 {r.Trial.RoundCount} 轮；"
                      + $"最终分摊率 r = {Rate(r.ApportionmentRate)}（P / ΣB = {Money.Fmt(r.Pool.Total)} / {Money.Fmt(r.Interests.Sum(i => i.ContributoryBase))}）");

        // ── 6. 分摊与结算 ──
        sb.AppendLine();
        sb.AppendLine("六、分摊额与净结算（净结算 = 分摊额 − 牺牲补偿 − 垫款/佣金/利息返还；正为应付，负为应受偿）");
        sb.AppendLine(thin);
        var settleRows = r.Interests.Select(v => new[]
        {
            PartyLabel(v.InterestType, v.PartyId),
            v.PartyName,
            Money.Fmt(v.ContributoryBase),
            Money.Fmt(v.Contribution),
            v.SacrificeAllowance == 0 ? "-" : Money.Fmt(v.SacrificeAllowance),
            v.AdvanceReimbursement == 0 ? "-" : Money.Fmt(v.AdvanceReimbursement),
            (v.NetSettlement >= 0 ? "+" : "") + Money.Fmt(v.NetSettlement)
        }).ToList();
        sb.Append(Table(new[] { "方", "名称", "基数", "应摊分摊额", "牺牲补偿", "垫款返还", "净结算" }, settleRows));

        sb.AppendLine();
        sb.AppendLine($"  分摊额合计：{Money.Fmt(r.Settlement.TotalContributions)}（= 损失池 P {Money.Fmt(r.Pool.Total)}）");
        sb.AppendLine($"  牺牲补偿合计：{Money.Fmt(r.Settlement.TotalSacrificeAllowances)}；"
                      + $"垫款/佣金/利息返还合计：{Money.Fmt(r.Settlement.TotalAdvanceReimbursement)}");
        sb.AppendLine($"  各方净结算代数和：{Money.Fmt(r.Settlement.NetSum)}  →  结算平衡：{(r.Settlement.Balanced ? "是 ✔" : "否 ✘")}");

        // ── 7. 告警 ──
        if (r.Warnings.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("七、核对告警");
            foreach (var w in r.Warnings) sb.AppendLine($"  ! {Wrap(w, 92)}");
        }

        sb.AppendLine();
        sb.AppendLine(line);
        sb.AppendLine("  本报告由 GeneralAverage.Core 按《中华人民共和国海商法》第十章及约克-安特卫普规则原则自动试算，");
        sb.AppendLine("  供理算师复核；最终共同海损理算书以理算师审核与当事人确认/仲裁裁决为准。");
        sb.AppendLine(line);

        return sb.ToString();
    }

    // ── 表格与宽字符工具 ────────────────────────────────────────────

    private static string Table(IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        int cols = headers.Count;
        var widths = new int[cols];
        for (int c = 0; c < cols; c++) widths[c] = DisplayWidth(headers[c]);
        foreach (var row in rows)
        {
            for (int c = 0; c < cols && c < row.Count; c++)
            {
                widths[c] = Math.Max(widths[c], DisplayWidth(row[c]));
            }
        }

        var sb = new StringBuilder();
        sb.Append("  ┌");
        for (int c = 0; c < cols; c++) sb.Append(new string('─', widths[c] + 2) + (c + 1 < cols ? "┬" : "┐"));
        sb.AppendLine();

        sb.Append("  │");
        for (int c = 0; c < cols; c++) sb.Append(" " + Pad(headers[c], widths[c]) + " │");
        sb.AppendLine();

        sb.Append("  ├");
        for (int c = 0; c < cols; c++) sb.Append(new string('─', widths[c] + 2) + (c + 1 < cols ? "┼" : "┤"));
        sb.AppendLine();

        foreach (var row in rows)
        {
            sb.Append("  │");
            for (int c = 0; c < cols; c++)
            {
                string cell = c < row.Count ? row[c] : string.Empty;
                sb.Append(" " + Pad(cell, widths[c]) + " │");
            }
            sb.AppendLine();
        }

        sb.Append("  └");
        for (int c = 0; c < cols; c++) sb.Append(new string('─', widths[c] + 2) + (c + 1 < cols ? "┴" : "┘"));
        sb.AppendLine();
        return sb.ToString();
    }

    private static int DisplayWidth(string s)
    {
        int w = 0;
        foreach (char c in s) w += CharWidth(c);
        return w;
    }

    private static int CharWidth(char c)
    {
        if (c >= 0x1100 && (
                c <= 0x115F ||
                (c >= 0x2E80 && c <= 0x303E) ||
                (c >= 0x3041 && c <= 0x33FF) ||
                (c >= 0x3400 && c <= 0x4DBF) ||
                (c >= 0x4E00 && c <= 0x9FFF) ||
                (c >= 0xA000 && c <= 0xA4CF) ||
                (c >= 0xAC00 && c <= 0xD7A3) ||
                (c >= 0xF900 && c <= 0xFAFF) ||
                (c >= 0xFE30 && c <= 0xFE4F) ||
                (c >= 0xFF00 && c <= 0xFF60) ||
                (c >= 0xFFE0 && c <= 0xFFE6)))
        {
            return 2;
        }
        return 1;
    }

    private static string Pad(string s, int width)
    {
        int pad = width - DisplayWidth(s);
        return pad > 0 ? s + new string(' ', pad) : s;
    }

    private static string Truncate(string s, int maxWidth)
    {
        if (DisplayWidth(s) <= maxWidth) return s;
        var sb = new StringBuilder();
        int w = 0;
        foreach (char c in s)
        {
            int cw = CharWidth(c);
            if (w + cw > maxWidth - 1) break;
            sb.Append(c);
            w += cw;
        }
        return sb.ToString() + "…";
    }

    private static string Wrap(string text, int maxWidth)
    {
        // 按显式换行与宽度折行（中文按字符宽度）。
        var result = new StringBuilder();
        foreach (var rawLine in text.Split('\n'))
        {
            int w = 0;
            foreach (char c in rawLine)
            {
                int cw = CharWidth(c);
                if (w + cw > maxWidth)
                {
                    result.AppendLine();
                    w = 0;
                }
                result.Append(c);
                w += cw;
            }
            result.AppendLine();
        }
        return result.ToString().TrimEnd('\r', '\n');
    }

    private static string Pct(decimal rate) => (rate * 100m).ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + "%";

    private static string Rate(decimal rate) => rate.ToString("F8", System.Globalization.CultureInfo.InvariantCulture);

    private static string PoolLabel(GaPoolKind kind) => kind switch
    {
        GaPoolKind.GaSacrifice => "GA牺牲·入算",
        GaPoolKind.GaExpense => "GA费用·入算",
        _ => "单独海损·排除"
    };

    private static string CategoryLabel(LossCategory c) => c switch
    {
        LossCategory.JettisonCargo => "抛货",
        LossCategory.JettisonShipProperty => "抛船用物料",
        LossCategory.FireExtinguishingDamage => "灭火损害",
        LossCategory.RefloatingMachineryDamage => "脱浅机损",
        LossCategory.IntentionalStranding => "有意坐滩",
        LossCategory.LostFreight => "运费牺牲",
        LossCategory.PortOfRefugeCharges => "避难港费用",
        LossCategory.CargoHandlingAtRefuge => "货物卸载重装",
        LossCategory.CrewWagesAndMaintenance => "停航工资给养",
        LossCategory.ExtraFuelAndStores => "额外燃料物料",
        LossCategory.TemporaryRepair => "临时修理",
        LossCategory.SalvageReward => "救助报酬",
        LossCategory.OrdinaryWearAndTear => "自然磨损",
        LossCategory.OrdinaryRepair => "常规修理",
        LossCategory.MachineryOwnDefect => "机器自身故障",
        LossCategory.CargoInherentVice => "货物固有缺陷",
        LossCategory.CollisionDamage => "碰撞损失",
        LossCategory.DelayLoss => "迟延/间接损失",
        LossCategory.RoutinePortCall => "正常中途港",
        LossCategory.Other => "其他",
        _ => c.ToString()
    };

    private static string DisbKindLabel(DisbursementKind k) => k switch
    {
        DisbursementKind.PortCharges => "港务费",
        DisbursementKind.PilotTugBerth => "引航拖轮",
        DisbursementKind.CargoHandling => "货物作业",
        DisbursementKind.Repair => "修理费",
        DisbursementKind.Salvage => "救助费",
        DisbursementKind.CrewWages => "船员工资",
        DisbursementKind.Provisions => "伙食给养",
        DisbursementKind.FuelStores => "燃料物料",
        DisbursementKind.Other => "其他",
        _ => k.ToString()
    };

    private static string PartyLabel(InterestType t, string id) => t switch
    {
        InterestType.Ship => $"船[{id}]",
        InterestType.Freight => $"运费[{id}]",
        _ => $"货[{id}]"
    };
}
