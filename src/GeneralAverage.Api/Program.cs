using System.Text.Json;
using GeneralAverage.Core;
using GeneralAverage.Core.Models;
using GeneralAverage.Core.Samples;
using GeneralAverage.Core.Validation;

var builder = WebApplication.CreateBuilder(args);

// 统一 JSON 契约：camelCase + 枚举字符串。
builder.Services.Configure<Microsoft.AspNetCore.Http.Json.JsonOptions>(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.SerializerOptions.WriteIndented = false;
    options.SerializerOptions.Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
    options.SerializerOptions.Converters.Add(
        new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
});

builder.Services.AddSingleton<GeneralAverageAdjuster>();

var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new
{
    status = "ok",
    service = "general-average-adjustment",
    version = "1.0.0",
    time = DateTimeOffset.Now
}));

/// <summary>默认理算规则与中途卸货政策说明（供调用方了解契约默认值）。</summary>
app.MapGet("/api/general-average/rules", () => Results.Ok(new
{
    defaultRules = new AdjustmentRules(),
    midVoyageCargoDecision = GeneralAverageAdjuster.MidCargoDecisionText(
        MidVoyageCargoPolicy.IncludeGaDischarged),
    legalBasis = new[]
    {
        "《中华人民共和国海商法》第193条：共同海损的构成与间接损失排除",
        "《中华人民共和国海商法》第194条：避难港费用、卸载仓储重装、船员工资给养等列入共同海损",
        "《中华人民共和国海商法》第199条：船/货/运费分摊价值的确定与牺牲加回",
        "《中华人民共和国海商法》第201条：牺牲与垫付款利息；垫付款（工资、给养、燃料物料除外）手续费",
        "约克-安特卫普规则（York-Antwerp Rules）相关原则"
    }
}));

/// <summary>内置演示航次输入（可直接 POST 到 /api/general-average/adjust）。</summary>
app.MapGet("/api/general-average/demo", () => Results.Ok(DemoVoyage.Create()));

/// <summary>
/// 共同海损理算：POST 完整航次请求，返回分类、损失池、佣金利息、迭代试算、
/// 各方分摊与净结算。校验失败返回 400 与问题清单。
/// </summary>
app.MapPost("/api/general-average/adjust", (AdjustmentRequest request, GeneralAverageAdjuster adjuster) =>
{
    try
    {
        var result = adjuster.Adjust(request);
        return Results.Ok(result);
    }
    catch (AdjustmentValidationException ex)
    {
        return Results.BadRequest(new
        {
            error = "VALIDATION_FAILED",
            message = ex.Message,
            issues = ex.Issues
        });
    }
});

app.MapFallback(() => Results.Redirect("/health"));

app.Run();
