using GeneralAverage.Core.Models;

namespace GeneralAverage.Core.Samples;

/// <summary>
/// 内置演示航次：M/V 海澜号 上海→鹿特丹，2026-03-09 夜航遇大风浪，
/// 船长为共同安全下令抛货，随后驶入宁波舟山港避难 11 天（03-10 ~ 03-21）修理。
/// 该案例同时用于 CLI `demo`、API `/api/general-average/demo` 与端到端测试，
/// 也是 samples/demo-voyage.json 的数据源。
/// </summary>
public static class DemoVoyage
{
    public static AdjustmentRequest Create()
    {
        var request = new AdjustmentRequest
        {
            VoyageId = "GA-2026-SHL-031",
            VesselName = "海澜号 M/V HAILAN",
            VoyageRoute = "上海 → 鹿特丹（2026-03 宁波舟山港避难）",
            RefugePort = "宁波舟山港",
            Adjuster = "共同海损理算服务 · 演示理算单",
            Rules = new AdjustmentRules
            {
                CommissionRate = 0.02m,
                InterestAnnualRate = 0.07m,
                DaysPerYear = 365,
                MidVoyageCargoPolicy = MidVoyageCargoPolicy.IncludeGaDischarged
            },
            Detention = new DetentionPeriod
            {
                Start = new DateOnly(2026, 3, 10),
                End = new DateOnly(2026, 3, 21)
            },

            // ── 损失明细：GA 与单独海损混列，由分类器甄别 ─────────────
            Losses =
            {
                // ① GA 牺牲：抛货（华鑫钢铁的部分热轧钢材）
                new LossItemInput
                {
                    Id = "L01",
                    Description = "大风浪中船舶稳性不足，船长下令将甲板装载的华鑫钢铁热轧钢材抛海 320 吨",
                    Category = LossCategory.JettisonCargo,
                    Amount = 480_000m,
                    Bearer = InterestType.Cargo,
                    CargoOwnerId = "C01",
                    VoluntaryForCommonSafety = true,
                    OccurredOn = new DateOnly(2026, 3, 9)
                },
                // ② GA 牺牲：抛弃船用旧锚链与备件以减轻船舶
                new LossItemInput
                {
                    Id = "L02",
                    Description = "为减轻船重、改善稳性，抛弃船用旧锚链及损坏备件一批",
                    Category = LossCategory.JettisonShipProperty,
                    Amount = 35_000m,
                    Bearer = InterestType.Ship,
                    VoluntaryForCommonSafety = true,
                    OccurredOn = new DateOnly(2026, 3, 9)
                },
                // ③ GA 牺牲：抛掉的钢材为到付运费货，承运人损失对应运费
                new LossItemInput
                {
                    Id = "L03",
                    Description = "L01 抛货致使华鑫钢铁该批到付运费无法收取（运费率约货值 8%）",
                    Category = LossCategory.LostFreight,
                    Amount = 38_400m,
                    Bearer = InterestType.Freight,
                    OccurredOn = new DateOnly(2026, 3, 9)
                },

                // ④ GA 费用：避难港港口/引航/拖轮/停泊
                new LossItemInput
                {
                    Id = "L10",
                    Description = "宁波舟山港避难：港口费、引航费、拖轮费、停泊/锚地费",
                    Category = LossCategory.PortOfRefugeCharges,
                    Amount = 128_000m,
                    Bearer = InterestType.Ship,
                    Extraordinary = true,
                    OccurredOn = new DateOnly(2026, 3, 10)
                },
                // ⑤ GA 费用：为检修船体而卸载、仓储、重装货物
                new LossItemInput
                {
                    Id = "L11",
                    Description = "为进坞检修船体裂缝，在舟山港卸载货物、入库仓储及修后重装的费用",
                    Category = LossCategory.CargoHandlingAtRefuge,
                    Amount = 96_000m,
                    Bearer = InterestType.Ship,
                    Extraordinary = true,
                    OccurredOn = new DateOnly(2026, 3, 12)
                },
                // ⑥ GA 费用：停航 11 天船员工资伙食
                new LossItemInput
                {
                    Id = "L12",
                    Description = "避难停航期间（03-10 至 03-21）全体船员工资、伙食及给养",
                    Category = LossCategory.CrewWagesAndMaintenance,
                    Amount = 42_000m,
                    Bearer = InterestType.Ship,
                    Extraordinary = true,
                    OccurredOn = new DateOnly(2026, 3, 21)
                },
                // ⑦ GA 费用：绕航/停航额外消耗燃油物料
                new LossItemInput
                {
                    Id = "L13",
                    Description = "绕航避难及停航作业额外消耗的燃油、机油与物料",
                    Category = LossCategory.ExtraFuelAndStores,
                    Amount = 28_000m,
                    Bearer = InterestType.Ship,
                    Extraordinary = true,
                    OccurredOn = new DateOnly(2026, 3, 11)
                },
                // ⑧ GA 费用：避难港临时修理（船体裂缝临时焊补，续航后再永久修理）
                new LossItemInput
                {
                    Id = "L14",
                    Description = "舟山船厂对船体裂缝及受损舷侧进行临时修理，使船舶能安全续航",
                    Category = LossCategory.TemporaryRepair,
                    Amount = 150_000m,
                    Bearer = InterestType.Ship,
                    Extraordinary = true,
                    OccurredOn = new DateOnly(2026, 3, 18)
                },
                // ⑨ GA 费用：救助拖轮报酬
                new LossItemInput
                {
                    Id = "L15",
                    Description = "风浪中救助拖轮协助控制船位并拖带至舟山锚地的救助报酬",
                    Category = LossCategory.SalvageReward,
                    Amount = 80_000m,
                    Bearer = InterestType.Ship,
                    Extraordinary = true,
                    OccurredOn = new DateOnly(2026, 3, 10)
                },

                // ── 单独海损 / 间接损失：必须被分类器排除，不参与分摊 ─────
                new LossItemInput
                {
                    Id = "L20",
                    Description = "船舶常规坞修保养项目（除锈油漆、正常检修），与本次 GA 措施无直接因果",
                    Category = LossCategory.OrdinaryRepair,
                    Amount = 60_000m,
                    Bearer = InterestType.Ship
                },
                new LossItemInput
                {
                    Id = "L21",
                    Description = "宁波茶叶 C02 因航程迟延错过销售季的行市下跌损失（间接损失）",
                    Category = LossCategory.DelayLoss,
                    Amount = 25_000m,
                    Bearer = InterestType.Cargo,
                    CargoOwnerId = "C02"
                },
                new LossItemInput
                {
                    Id = "L22",
                    Description = "鲜达冷链 C03 冷冻水产因货主自有冷藏箱温控故障变质（货物固有缺陷）",
                    Category = LossCategory.CargoInherentVice,
                    Amount = 18_000m,
                    Bearer = InterestType.Cargo,
                    CargoOwnerId = "C03"
                },
                new LossItemInput
                {
                    Id = "L23",
                    Description = "停航 11 天导致的船舶期租租金/船期损失（间接损失）",
                    Category = LossCategory.DelayLoss,
                    Amount = 300_000m,
                    Bearer = InterestType.Ship
                }
            },

            // ── 船东垫付款记录（佣金/利息本金；与 GA 费用一一对应）──────
            Disbursements =
            {
                new DisbursementInput
                {
                    Id = "D01", Description = "垫付港口/引航/拖轮/停泊费", Kind = DisbursementKind.PortCharges,
                    Amount = 128_000m, PaidOn = new DateOnly(2026, 3, 10), AdvancerId = "SHIP"
                },
                new DisbursementInput
                {
                    Id = "D02", Description = "垫付货物卸载/仓储/重装费", Kind = DisbursementKind.CargoHandling,
                    Amount = 96_000m, PaidOn = new DateOnly(2026, 3, 12), AdvancerId = "SHIP"
                },
                new DisbursementInput
                {
                    Id = "D03", Description = "垫付停航期间船员工资伙食", Kind = DisbursementKind.CrewWages,
                    Amount = 42_000m, PaidOn = new DateOnly(2026, 3, 21), AdvancerId = "SHIP"
                },
                new DisbursementInput
                {
                    Id = "D04", Description = "垫付额外燃油物料款", Kind = DisbursementKind.FuelStores,
                    Amount = 28_000m, PaidOn = new DateOnly(2026, 3, 11), AdvancerId = "SHIP"
                },
                new DisbursementInput
                {
                    Id = "D05", Description = "垫付舟山船厂临时修理费", Kind = DisbursementKind.Repair,
                    Amount = 150_000m, PaidOn = new DateOnly(2026, 3, 18), AdvancerId = "SHIP"
                },
                new DisbursementInput
                {
                    Id = "D06", Description = "垫付救助拖轮报酬", Kind = DisbursementKind.Salvage,
                    Amount = 80_000m, PaidOn = new DateOnly(2026, 3, 10), AdvancerId = "SHIP"
                }
            },

            // ── 各方分摊价值基础数据 ────────────────────────────────────
            Ship = new ShipInterestInput
            {
                Id = "SHIP",
                Name = "海澜号（船舶）",
                ActualValueAtVoyageEnd = 9_000_000m
            },
            Freight = new FreightInterestInput
            {
                Id = "FREIGHT",
                Name = "承运人到付运费",
                GrossFreightAtRisk = 1_100_000m,
                PostGaCompletionCosts = 50_000m
            },
            Cargo =
            {
                // C01：抛货货主；幸存钢材 120 万抵达鹿特丹，另有 48 万牺牲加回。
                new CargoInterestInput
                {
                    OwnerId = "C01",
                    OwnerName = "华鑫钢铁有限公司",
                    CargoDescription = "热轧钢材（幸存部分抵达目的港）",
                    Value = 1_200_000m,
                    ValueBasis = CargoValueBasis.DestinationNet,
                    DischargeStatus = CargoDischargeStatus.ThroughToDestination
                },
                // C02：全程茶叶；其 2.5 万行市损失已被分类排除，货值 60 万为实际到货净值。
                new CargoInterestInput
                {
                    OwnerId = "C02",
                    OwnerName = "宁波茶业进出口公司",
                    CargoDescription = "盒装茶叶",
                    Value = 600_000m,
                    ValueBasis = CargoValueBasis.DestinationNet,
                    DischargeStatus = CargoDischargeStatus.ThroughToDestination
                },
                // C03：冷冻水产；1.8 万固有缺陷损失已排除，35 万为到货实际净值。
                new CargoInterestInput
                {
                    OwnerId = "C03",
                    OwnerName = "鲜达冷链物流",
                    CargoDescription = "冷冻水产",
                    Value = 350_000m,
                    ValueBasis = CargoValueBasis.DestinationNet,
                    DischargeStatus = CargoDischargeStatus.ThroughToDestination
                },
                // C04：为修船在舟山港卸下的建材，货主在避难港提取自行转运——
                // 本服务默认政策：GA 卸货受益方，按卸载港净价值 42 万参与分摊。
                new CargoInterestInput
                {
                    OwnerId = "C04",
                    OwnerName = "恒泰建材有限公司",
                    CargoDescription = "建筑建材（舟山港卸下后货主提取）",
                    Value = 420_000m,
                    ValueBasis = CargoValueBasis.DischargePortNet,
                    DischargeStatus = CargoDischargeStatus.DischargedForGaAtRefuge
                },
                // C05：易腐生鲜，在避难港提前售出，按出售净得 12 万分摊（海商法199条）。
                new CargoInterestInput
                {
                    OwnerId = "C05",
                    OwnerName = "岛海生鲜合作社",
                    CargoDescription = "易腐生鲜（舟山港提前售出）",
                    Value = 120_000m,
                    ValueBasis = CargoValueBasis.NetSaleProceeds,
                    DischargeStatus = CargoDischargeStatus.SoldBeforeDestination
                },
                // C06：日用百货，03-09 上午按原订船期在宁波港正常交付，
                // 当晚事故发生时该货已不在船上——默认政策下不参与分摊。
                new CargoInterestInput
                {
                    OwnerId = "C06",
                    OwnerName = "甬江百货贸易",
                    CargoDescription = "日用百货（事故前宁波港正常交付）",
                    Value = 200_000m,
                    ValueBasis = CargoValueBasis.DestinationNet,
                    DischargeStatus = CargoDischargeStatus.RoutineDischargeBeforeCasualty
                }
            }
        };

        return request;
    }
}
