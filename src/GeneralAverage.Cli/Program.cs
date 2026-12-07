using System.Text;
using GeneralAverage.Cli;
using GeneralAverage.Core;
using GeneralAverage.Core.Models;
using GeneralAverage.Core.Samples;
using GeneralAverage.Core.Validation;

// 中文终端输出
try { Console.OutputEncoding = Encoding.UTF8; } catch { /* 某些宿主不支持，忽略 */ }

if (args.Length == 0 || args[0] is "help" or "--help" or "-h" or "usage")
{
    PrintUsage();
    return 0;
}

var command = args[0].ToLowerInvariant();
var adjuster = new GeneralAverageAdjuster();

try
{
    switch (command)
    {
        case "demo":
        {
            var request = DemoVoyage.Create();
            var result = adjuster.Adjust(request);
            Console.WriteLine(ReportPrinter.Render(result));

            var jsonOut = GetOption(args, "--json");
            if (!string.IsNullOrWhiteSpace(jsonOut))
            {
                File.WriteAllText(Path.GetFullPath(jsonOut), GaJson.Serialize(result), new UTF8Encoding(false));
                Console.Error.WriteLine($"[ok] 完整 JSON 结果已写入：{Path.GetFullPath(jsonOut)}");
            }
            return result.Settlement.Balanced ? 0 : 3;
        }

        case "adjust":
        {
            var inputPath = GetOption(args, "--input") ?? GetOption(args, "-i");
            if (string.IsNullOrWhiteSpace(inputPath))
            {
                Console.Error.WriteLine("错误：adjust 需要 --input <请求JSON文件>。");
                PrintUsage();
                return 2;
            }

            var json = await File.ReadAllTextAsync(Path.GetFullPath(inputPath));
            var request = GaJson.Deserialize<AdjustmentRequest>(json)
                ?? throw new InvalidDataException("输入 JSON 无法反序列化为 AdjustmentRequest。");

            var result = adjuster.Adjust(request);

            var outputPath = GetOption(args, "--output") ?? GetOption(args, "-o");
            bool asJson = HasFlag(args, "--json");

            if (!string.IsNullOrWhiteSpace(outputPath))
            {
                File.WriteAllText(Path.GetFullPath(outputPath), GaJson.Serialize(result), new UTF8Encoding(false));
                Console.Error.WriteLine($"[ok] 理算结果 JSON 已写入：{Path.GetFullPath(outputPath)}");
            }

            if (asJson)
            {
                Console.WriteLine(GaJson.Serialize(result));
            }
            else if (string.IsNullOrWhiteSpace(outputPath))
            {
                Console.WriteLine(ReportPrinter.Render(result));
            }
            else
            {
                Console.WriteLine($"[ok] 航次 {result.VoyageId} 理算完成：损失池 {Money.Fmt(result.Pool.Total)} 元，"
                                  + $"分摊率 {result.ApportionmentRate:F8}，结算平衡 {(result.Settlement.Balanced ? "是" : "否")}。");
            }

            return result.Settlement.Balanced ? 0 : 3;
        }

        case "export-sample":
        {
            var outputPath = GetOption(args, "--output") ?? GetOption(args, "-o")
                ?? "samples/demo-voyage.json";
            var request = DemoVoyage.Create();
            File.WriteAllText(Path.GetFullPath(outputPath), GaJson.Serialize(request), new UTF8Encoding(false));
            Console.WriteLine($"[ok] 演示输入 JSON 已导出：{Path.GetFullPath(outputPath)}");
            return 0;
        }

        case "version":
            Console.WriteLine("GeneralAverage.Cli 1.0.0 (GeneralAverage.Core net11.0)");
            return 0;

        default:
            Console.Error.WriteLine($"未知命令：{command}");
            PrintUsage();
            return 2;
    }
}
catch (AdjustmentValidationException ex)
{
    Console.Error.WriteLine("理算输入校验失败：");
    foreach (var issue in ex.Issues)
    {
        Console.Error.WriteLine($"  [{issue.Severity}] {issue.Code}: {issue.Message}");
    }
    return 2;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"理算服务执行失败：{ex.GetType().Name}: {ex.Message}");
    return 1;
}

static string? GetOption(string[] args, string name)
{
    for (int i = 0; i < args.Length - 1; i++)
    {
        if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
        {
            return args[i + 1];
        }
    }
    return null;
}

static bool HasFlag(string[] args, string name) =>
    args.Any(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));

static void PrintUsage()
{
    Console.WriteLine("""
        共同海损理算服务 (General Average Adjustment)

        用法：
          ga demo [--json <结果输出.json>]
              运行内置演示航次（海澜号抛货+舟山避难），打印中文理算报告。

          ga adjust --input <请求.json> [--output <结果.json>] [--json]
              读取航次损失明细/垫付款/各方货值 JSON，输出理算报告或完整结果 JSON。

          ga export-sample [--output <路径>]
              导出演示航次的输入 JSON（默认 samples/demo-voyage.json）。

          ga version
              显示版本。

        输入 JSON 契约见 samples/demo-voyage.json 与 README.md。
        退出码：0 成功且结算平衡；2 输入校验失败；3 计算完成但结算不平衡（不应发生）；1 其他错误。
        """);
}
