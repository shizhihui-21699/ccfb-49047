namespace GeneralAverage.Core;

/// <summary>
/// 金额工具：共同海损理算以人民币元为单位，所有中间计算使用 <see cref="decimal"/>，
/// 仅在落账/展示时按货币分位四舍五入。
/// </summary>
public static class Money
{
    /// <summary>按两位小数（分）四舍五入，采用 AwayFromZero（中文财务习惯，正负对称）。</summary>
    public static decimal Round2(decimal value) =>
        Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>元转分（四舍五入到整数分）。</summary>
    public static long ToCents(decimal value) =>
        (long)Math.Round(value * 100m, MidpointRounding.AwayFromZero);

    /// <summary>分转元。</summary>
    public static decimal FromCents(long cents) => cents / 100m;

    /// <summary>金额格式化（千分位、两位小数）。</summary>
    public static string Fmt(decimal value) => value.ToString("N2", System.Globalization.CultureInfo.InvariantCulture);
}
