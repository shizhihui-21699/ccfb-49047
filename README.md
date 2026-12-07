# 共同海损理算服务（General Average Adjustment）

用 C# / .NET 实现的共同海损（General Average, GA）理算服务：输入一个航次的
**损失明细、垫付款记录、停航期间和船 / 货 / 运费各方价值**，自动完成
**GA 与单独海损甄别 → 牺牲/费用池归集 → 垫款佣金与停航利息 → 含牺牲加回的分摊基数构建
→ 迭代试算分摊率 → 各方分摊与收付结算**，输出每一方该摊多少、该受偿多少，
并保证结算双分录平衡。

- 语言/框架：C# 14 / .NET 11（`net11.0`，仅用 BCL + ASP.NET Core + xUnit，无第三方业务依赖）
- 形态：领域类库 `GeneralAverage.Core` + 命令行 `ga` + ASP.NET Core 最小 API + xUnit 测试
- 法律口径：《中华人民共和国海商法》第十章（第 193、194、199、201 条）与约克-安特卫普规则原则

---

## 一、题目难点与本服务的对应实现

| 题目要求 / 难点 | 实现位置 | 处理方式 |
|---|---|---|
| **只有为共同安全主动做出的牺牲才入算，各自单独损失不摊** | `Classification/GaClassifier.cs` | 20 类损失的"类别默认规则 + 事实闸门"分类器：抛货、灭火损害、脱浅机损、有意坐滩、运费牺牲等认定为 **GA 牺牲**；避难港费用、货物卸载重装、停航工资给养、额外燃物料、临时修理、救助报酬认定为 **GA 费用**；自然磨损、常规修理、机器自身故障、货物固有缺陷、碰撞、**迟延/船期/行市等间接损失**（海商法 193 条第 2 款）、正常中途港费用一律 **排除**。录入项的 `voluntaryForCommonSafety=false` / `extraordinary=false` 可否定类别推定；`Other` 类别必须凭事实 flag 入算。每笔结论都带理由与法条/规则依据，在结果 `classifiedLosses` 中逐笔留痕。 |
| **分摊基数要把牺牲本身加回去** | `Valuation/ContributoryValueBuilder.cs` | 严格按海商法第 199 条：船舶基数 = 航程终止实际价值 + 船舶 GA 牺牲；运费基数 = 承担风险的到付运费 − 事故后续航营运费用 + 运费 GA 牺牲；货物基数 = 货物价值（目的港净值 / 装船 CIF / 卸载港净值 / 出售净得）+ 归属该货主的 GA 牺牲。加回额与损失池中的牺牲额逐笔勾稽（测试断言 `Σ sacrificeAddBack == sacrificeTotal`）。 |
| **分摊额和基数互相咬，只能反复试算** | `Solver/TrialApportionmentSolver.cs` | 显式**不动点迭代试算**：首轮只能用各方申报价值猜费率 r₀ = P / Σ输入价值；随后把牺牲加回基数得到完整 B，重算 r₁ = P / ΣB；再以 r₁ 试算各方分摊并收敛到 `r* = P/B`（容差 + 最大轮数保护）。每一轮的费率、费率差、试算分摊合计、说明都写入结果 `trial.roundDetails`，可审计。最终分摊额再经**最大余数法按分平衡**，使 Σ 分摊额严格等于损失池。 |
| **垫付款的佣金和利息按停航那段算** | `Finance/CommissionInterestCalculator.cs` | 佣金 = 可计费垫款本金 × 佣金率（默认 2%）；依海商法第 201 条但书，**船员工资、伙食给养、燃料物料三类垫款不计佣金**（可显式覆盖）。利息 = Σ 每笔垫款本金 × 年利率（默认 7%）× 落在 `detention` 停航区间内的天数 / 365：支付日早于停航开始从开始日起算，晚于结束不计息，未给支付日按整段停航天数；每笔利息按分四舍五入后合计。 |
| **中途卸下的货摊不摊（授权实现方决定）** | `Models/Enums.cs` + `ContributoryValueBuilder` + `GeneralAverageAdjuster.MidCargoPolicyDecision` | 见下节决策。默认 **`includeGaDischarged`**：按"角色 + 受益/因果"区别对待，而非一刀切。另提供 `excludeGaDischarged` 保守政策开关，测试覆盖两种口径的数值差异。 |

### 中途卸货货物的处理决策（本服务的理算立场）

题目把这个判断留给实现方，本服务采取**受益原则 + 因果原则**的三分法，并在报告与 API
`/api/general-average/rules` 中公开该立场：

1. **为共同安全在避难港卸下的货 → 参与分摊。** 卸载、储存、重装本身是海商法第 194 条的 GA 费用
   （已进入损失池），货物正是该 GA 措施的直接保全对象；若不让它分摊，等于让它搭其他利益方
   牺牲与费用的便车。其基数按**卸载港当时净价值**（或理算师在输入中指定的口径）计列，
   并加回该货自身的 GA 牺牲。演示案例中的 `C04 恒泰建材`（舟山港卸下后货主提取）即属此类，
   基数 420,000 元，分摊 34,350.45 元。
2. **GA 事故发生前已按运输合同在预定中途港正常交付的货 → 不分摊。** 共同危险发生时该货已不在
   同一海上航程中、未遭遇危险也非 GA 受益方。演示案例中的 `C06 甬江百货`（03-09 上午宁波正常交付，
   当晚出事）被列入 `excludedInterests` 并说明理由，其 200,000 元货值不进入基数。
3. **抵达目的港前售出的货 → 依法分摊。** 海商法第 199 条明确按**出售净得 + GA 牺牲加回**确定基数。
   演示案例中的 `C05 岛海生鲜`（避难港售出，净得 120,000 元）即属此类。

> 若理算合同/理算规则要求更保守的口径，把 `rules.midVoyageCargoPolicy` 改为
> `excludeGaDischarged`，则第 1 类 GA 卸货货也排除（第 2、3 类处理不变）；
> 演示案例总分摊基数相应由 13,293,400 变为 12,873,400，全部测试与结算平衡仍然成立。

---

## 二、理算公式与结算恒等式

设损失池总额

```
P = Σ GA牺牲(核定) + Σ GA费用(核定) + 垫款佣金 + 垫款利息
```

各利益方分摊基数 `Bᵢ`（均含牺牲加回，规则见上表），`B = Σ Bᵢ`，分摊率

```
r = P / B
Cᵢ = round-to-cent(Bᵢ · r)，再用最大余数法把舍入残差分到分，保证 Σ Cᵢ = P
```

结算（演示采用"船东统一垫付全部 GA 费用"的典型安排，垫款记录 `advancerId` 默认 `SHIP`）：

```
净结算 Nᵢ = Cᵢ − 该方GA牺牲补偿 Aᵢ −（仅船舶方）垫款费用返还 E + 佣金 C + 利息 I
```

于是双分录恒等：

```
Σ Nᵢ = Σ Cᵢ − Σ Aᵢ − (E + 佣金 + 利息) = P − 牺牲总额 − 费用总额 − 佣金 − 利息 = 0
```

`AdjustmentResult.settlement.balanced` 与 `netSum` 即该恒等式的机器校验；CLI 退出码
`0` 也以平衡为前提。净结算为正表示该方应向理算基金付款，为负表示应受偿
（被抛货的货主通常是最大受偿方）。

---

## 三、快速开始

环境要求：.NET 11 SDK（本机已验证 `11.0.100`；项目目标框架 `net11.0`）。

```bash
# 1. 构建整个解决方案（0 警告 0 错误）
dotnet build GeneralAverage.sln

# 2. 运行 46 个测试
dotnet test GeneralAverage.sln
# 或：./scripts/run-tests.sh

# 3. 运行内置演示航次，终端打印完整中文理算报告
dotnet run --project src/GeneralAverage.Cli -- demo
# 或：./scripts/run-demo.sh

# 4. 用 JSON 文件理算（样例输入已随仓库提供）
dotnet run --project src/GeneralAverage.Cli -- adjust \
  --input  samples/demo-voyage.json \
  --output samples/demo-result.json

# 5. 启动 HTTP 服务（默认端口由 ASP.NET 决定，可加 --urls）
dotnet run --project src/GeneralAverage.Api --urls http://127.0.0.1:5199
```

### HTTP API

```bash
# 健康检查 / 默认规则与法律依据 / 演示输入
curl http://127.0.0.1:5199/health
curl http://127.0.0.1:5199/api/general-average/rules
curl http://127.0.0.1:5199/api/general-average/demo

# 理算（请求体即 samples/demo-voyage.json）
curl -X POST http://127.0.0.1:5199/api/general-average/adjust \
  -H 'Content-Type: application/json' \
  --data-binary @samples/demo-voyage.json
```

- 成功返回 `200` + `AdjustmentResult`；输入校验失败返回 `400` 与 `issues[]`
  （每条含 `severity/code/message`），CLI 对应退出码 `2`。

### 作为类库调用

```csharp
using GeneralAverage.Core;
using GeneralAverage.Core.Models;

var adjuster = new GeneralAverageAdjuster();          // 无状态，可注册为单例
AdjustmentResult result = adjuster.Adjust(request);   // request 见 samples/demo-voyage.json
```

JSON 序列化统一使用 `GeneralAverage.Core.GaJson.Options`（camelCase、枚举字符串、中文直出 UTF-8）。

---

## 四、输入契约（`AdjustmentRequest` 摘要）

完整可运行样例：[`samples/demo-voyage.json`](samples/demo-voyage.json)
（由 `ga export-sample` 从 `GeneralAverage.Core.Samples.DemoVoyage` 导出，
测试保证其 JSON 往返后理算结果一致）。

| 字段 | 说明 |
|---|---|
| `voyageId / vesselName / voyageRoute / refugePort / adjuster` | 航次与理算标识 |
| `rules.commissionRate` | 垫款佣金率，默认 `0.02`（2%） |
| `rules.interestAnnualRate` / `daysPerYear` | 垫款年利率默认 `0.07`、年天数 `365` |
| `rules.rateTolerance` / `maxIterations` | 迭代收敛容差 `1e-7`、最大轮数 `100` |
| `rules.midVoyageCargoPolicy` | `includeGaDischarged`（默认）/ `excludeGaDischarged` |
| `detention.start / end / daysOverride` | 停航区间（演示为 2026-03-10 ~ 03-21，11 天） |
| `losses[]` | 损失明细：`id, description, category(20 类枚举), amount, bearer(ship/freight/cargo), cargoOwnerId, voluntaryForCommonSafety, extraordinary, occurredOn, allowedAmount` |
| `disbursements[]` | 垫付款：`id, kind(9 类), amount, paidOn, advancerId, interestDaysOverride, commissionableOverride` |
| `ship` | `id, name, actualValueAtVoyageEnd`（航程终止实际价值，必填） |
| `freight` | `grossFreightAtRisk`（到付运费）、`postGaCompletionCosts`（后续航营运扣减） |
| `cargo[]` | `ownerId, ownerName, cargoDescription, value, valueBasis, dischargeStatus`（四种状态） |

校验器（`Validation/RequestValidator.cs`）对负金额、非法费率、停航区间倒置、
GA 牺牲无法归属、货主不存在、运费扣减超过总额、缺船舶方、空明细等给出 Error；
对垫款与 GA 费用合计不一致、缺停航期间、非 SHIP 垫付方等给出 Warning 并随结果返回。

---

## 五、演示案例结果（M/V 海澜号，2026-03，上海→鹿特丹，宁波舟山港避难）

案例剧情：03-09 夜遇大风浪，船长为共同安全下令抛货（华鑫钢铁钢材 48 万）并抛弃船用物料
（3.5 万），抛掉的到付运费损失 3.84 万；03-10~03-21 在舟山避难 11 天，发生港口/救助/
卸货重装/停航工资/额外燃物料/临时修理等费用 52.4 万；另有常规修理 6 万、茶叶行市损失 2.5 万、
冷冻货固有缺陷 1.8 万、船期损失 30 万四笔**单独海损/间接损失被排除**。

理算结果（金额单位：元，费率 r = 1,087,224.50 / 13,293,400 = **8.178679%**，2 轮收敛）：

| 利益方 | 分摊基数 Bᵢ | 应摊分摊额 | 牺牲补偿 | 垫款/佣金/利息返还 | 净结算（+付/−受） |
|---|---:|---:|---:|---:|---:|
| 船 `SHIP` | 9,035,000.00 | 738,943.64 | 35,000.00 | 533,824.50 | **+170,119.14** |
| 运费 `FREIGHT` | 1,088,400.00 | 89,016.74 | 38,400.00 | — | **+50,616.74** |
| 货 `C01` 华鑫钢铁（被抛货主） | 1,680,000.00 | 137,401.81 | 480,000.00 | — | **−342,598.19** |
| 货 `C02` 宁波茶业 | 600,000.00 | 49,072.07 | — | — | **+49,072.07** |
| 货 `C03` 鲜达冷链 | 350,000.00 | 28,625.38 | — | — | **+28,625.38** |
| 货 `C04` 恒泰建材（避难港 GA 卸货） | 420,000.00 | 34,350.45 | — | — | **+34,350.45** |
| 货 `C05` 岛海生鲜（避难港售出） | 120,000.00 | 9,814.41 | — | — | **+9,814.41** |
| **合计** | **13,293,400.00** | **1,087,224.50** | **553,400.00** | **533,824.50** | **0.00（平衡 ✔）** |

损失池构成：GA 牺牲 553,400.00 + GA 费用 524,000.00 + 佣金 9,080.00（计佣本金 454,000×2%）
+ 利息 744.50（六笔垫款按停航天数 11/9/0/10/3/1 天折算）= **1,087,224.50**。

完整机器可读结果见 [`samples/demo-result.json`](samples/demo-result.json)，
终端报告见 `ga demo` 输出（含分类理由、逐笔佣金利息、试算轮次、宽字符对齐表格）。

---

## 六、项目结构

```
workspace/
├── GeneralAverage.sln                 # 经典解决方案（4 项目）
├── Directory.Build.props             # nullable / implicit usings / 版本
├── README.md
├── samples/
│   ├── demo-voyage.json               # 演示输入（可直接 POST / CLI）
│   └── demo-result.json               # 对应的完整理算输出
├── scripts/
│   ├── run-demo.sh                    # 构建 + 演示报告
│   └── run-tests.sh                   # 构建 + 全部测试
├── src/
│   ├── GeneralAverage.Core/           # 领域服务（无第三方依赖）
│   │   ├── Models/                    # 请求/结果/枚举
│   │   ├── Classification/GaClassifier.cs   # GA vs 单独海损规则分类器
│   │   ├── Finance/CommissionInterestCalculator.cs  # 佣金 + 停航利息
│   │   ├── Valuation/ContributoryValueBuilder.cs   # 分摊基数 + 牺牲加回 + 卸货政策
│   │   ├── Solver/TrialApportionmentSolver.cs      # 迭代试算 + 分位平衡
│   │   ├── Validation/RequestValidator.cs           # 输入校验
│   │   ├── GeneralAverageAdjuster.cs   # 理算编排（服务入口）
│   │   ├── GaJson.cs / Money.cs
│   │   └── Samples/DemoVoyage.cs       # 演示航次单一数据源
│   ├── GeneralAverage.Cli/             # `ga` 命令行（demo / adjust / export-sample）
│   │   ├── Program.cs
│   │   └── ReportPrinter.cs            # 中文终端报告
│   └── GeneralAverage.Api/             # ASP.NET Core 最小 API
│       └── Program.cs                  # /health、/rules、/demo、POST /adjust
└── tests/GeneralAverage.Tests/         # xUnit 46 用例
    ├── GaClassifierTests.cs            # GA/单独海损分类规则
    ├── CommissionInterestTests.cs     # 佣金豁免与停航利息精确值
    ├── TrialApportionmentSolverTests.cs# 迭代收敛与分位平衡
    └── AdjusterEndToEndTests.cs       # 演示案例端到端、基数政策、校验、JSON 往返
```

## 七、测试覆盖（`dotnet test`，46 passed）

- 分类：20 类别的入算/排除映射、事实闸门（非自愿抛货排除、非常特殊费用排除、Other 需 flag）、
  核定金额舍入、演示案例精确的 3 牺牲 / 6 费用 / 4 排除计数；
- 财务：第 201 条三类佣金豁免、演示案例六笔垫款的佣金/计息天数/利息逐分精确值、
  停航窗口钳制（早付/晚付/无支付日）、显式覆盖；
- 基数与政策：七方基数精确值、牺牲加回勾稽、C06 排除、`excludeGaDischarged` 下 C04+C06 排除
  且基数变为 12,873,400；
- 求解：闭式费率与迭代收敛、首轮猜测≠最终费率、零基数异常、最大余数法分位平衡、
  演示形态数据不漂移；
- 端到端：损失池四项精确手算值、费率公式、分摊额=Round2(B·r)、逐行净结算公式、
  结算代数和为 0、关键结算方向（C01 受偿 / 船东净付）、四类校验异常码、缺停航告警、
  JSON 往返结果一致、空请求拒绝。

## 八、边界与可扩展点（如实说明）

- 本服务实现的是**理算核心分摊引擎**，默认假设全部 GA 费用由船东统一垫付
  （`disbursements[].advancerId` 非 `SHIP` 时给告警，未拆分多垫付方返还）；
  多垫付方结算、对 GA 牺牲本身计利息（海商法 201 条同时要求）、共同海损与救助/保险
  代位的衔接、外币折算与利率按理算规则分段等，可在现有模型上扩展。
- 佣金率 2%、年利率 7%、365 天为可配置的实务默认值，非法律硬性固定值；
  生产使用应以适用的理算规则（如北京理算规则 / 约克-安特卫普规则版本）和当事人约定为准。
- 所有金额用 `decimal` 计算、仅在分位落账；报告与 JSON 中的时间戳为运行时生成。

> 免责声明：本软件输出为理算试算结果，供理算师复核，不构成最终共同海损理算书或法律意见。
