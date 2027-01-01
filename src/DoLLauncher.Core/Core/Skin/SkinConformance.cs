using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DoLLauncher.Core.Skin;

/// <summary>单个 CSS 属性在两端样式器里的实现情况。</summary>
public enum SkinCoverage
{
    /// <summary>两端都实现。</summary>
    Both = 0,

    /// <summary>只有 WPF 端实现，Android 端会忽略。</summary>
    WpfOnly = 1,

    /// <summary>只有 Android（MAUI）端实现，WPF 端会忽略。</summary>
    MauiOnly = 2,

    /// <summary>两端都没实现：基本是拼写错误或尚未支持的属性。</summary>
    Unknown = 3,
}

/// <summary>一条声明的检查结果。</summary>
public sealed record SkinConformanceEntry(string Rule, string Property, SkinCoverage Coverage, string? Problem);

/// <summary>
/// 美化包声明一致性检查：把 skin.css 的每条声明按「两端都实现 / 只有一端实现 / 两端都没实现」归类，
/// 并用两端共用的解析器校验 animation / transform / transition 的值。
/// 两端的控件 API 不同，但 CSS 语义应当一致；出现 WpfOnly / MauiOnly 就说明同一份皮肤
/// 在 Windows 与 Android 上的表现会不一样，Unknown 基本是拼写错误或还没实现的属性。
/// 属性清单与两端的样式器实现一一对应，任一端新增属性时必须同步这里。
/// </summary>
public static class SkinConformance
{
    /// <summary>属性名按 <see cref="SkinRuleState.NormalizeProperty"/> 归一后的形态参与比对。</summary>
    private static readonly HashSet<string> Shared = new(StringComparer.Ordinal)
    {
        "background", "background-image", "color", "border-color", "corner-radius",
        "border", "border-width", "opacity", "transform", "letter-spacing",
        "gap", "row-gap", "column-gap", "stroke",
        "font-size", "font-weight", "font-style", "font-family",
        "padding", "margin", "width", "height",
        "min-width", "max-width", "min-height", "max-height", "text-align",
        "transition", "transition-property", "transition-duration", "transition-delay",
        "transition-timing-function",
        "animation", "animation-name", "animation-duration", "animation-delay",
        "animation-timing-function", "animation-iteration-count",
        "animation-direction", "animation-fill-mode",
    };

    private static readonly HashSet<string> WpfOnly = new(StringComparer.Ordinal)
    {
        "background-size", "background-repeat", "box-shadow", "shadow",
        "fill", "border-thickness", "flex-direction", "align-items", "order", "z-index",
        "white-space", "overflow-wrap", "word-break", "text-overflow",
        "overflow", "overflow-x", "overflow-y",
        "border-left", "border-right", "border-top", "border-bottom",
        "border-left-width", "border-right-width", "border-top-width", "border-bottom-width",
        "border-left-color", "border-right-color", "border-top-color", "border-bottom-color",
        "font-stretch", "line-height", "text-decoration", "cursor",
        "display", "visibility", "horizontal-align", "vertical-align",
    };

    private static readonly HashSet<string> MauiOnly = new(StringComparer.Ordinal)
    {
        "animation-play-state",
    };

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>判断某个 CSS 属性在两端样式器里的实现情况。</summary>
    public static SkinCoverage Classify(string property)
    {
        var key = SkinRuleState.NormalizeProperty(property);
        if (Shared.Contains(key)) return SkinCoverage.Both;
        if (WpfOnly.Contains(key)) return SkinCoverage.WpfOnly;
        if (MauiOnly.Contains(key)) return SkinCoverage.MauiOnly;
        return SkinCoverage.Unknown;
    }

    /// <summary>只列出有问题的声明：一端独有的属性、两端都不支持的属性、值无法解析的声明。</summary>
    public static List<SkinConformanceEntry> Inspect(SkinStyleSheet sheet)
    {
        var entries = new List<SkinConformanceEntry>();
        foreach (var rule in sheet.Rules)
        {
            var label = string.IsNullOrWhiteSpace(rule.Source) ? "(未命名规则)" : rule.Source;
            foreach (var declaration in rule.Declarations)
            {
                // 自定义属性（--xxx）是变量声明，不参与实现情况统计
                if (declaration.Property.TrimStart().StartsWith("--", StringComparison.Ordinal)) continue;

                var coverage = Classify(declaration.Property);
                var problem = ValidateValue(declaration.Property, declaration.Value);
                if (coverage == SkinCoverage.Both && problem == null) continue;

                entries.Add(new SkinConformanceEntry(label, declaration.Property.Trim().ToLowerInvariant(),
                    coverage, problem));
            }
        }
        return entries;
    }

    /// <summary>一行摘要，供两端加载皮肤时写入日志。</summary>
    public static string BuildSummary(SkinStyleSheet sheet)
    {
        var counts = Count(sheet, out var wpfNames, out var mauiNames, out var unknownNames, out var problems);

        var builder = new StringBuilder();
        builder.Append("美化包一致性：").Append(sheet.Rules.Count).Append(" 条规则 / ")
            .Append(counts.Total).Append(" 条声明；两端均支持 ").Append(counts.Both);

        if (counts.WpfOnly > 0)
            builder.Append("，仅 WPF ").Append(counts.WpfOnly).Append("（").Append(Top(wpfNames)).Append('）');
        if (counts.MauiOnly > 0)
            builder.Append("，仅 Android ").Append(counts.MauiOnly).Append("（").Append(Top(mauiNames)).Append('）');
        if (counts.Unknown > 0)
            builder.Append("，两端都未实现 ").Append(counts.Unknown).Append("（").Append(Top(unknownNames)).Append('）');
        if (problems > 0)
            builder.Append("，值无效 ").Append(problems).Append(" 条");

        return builder.ToString();
    }

    /// <summary>完整报告（JSON），排查「同一份皮肤两端表现不一致」时用。</summary>
    public static string BuildJson(SkinStyleSheet sheet)
    {
        var counts = Count(sheet, out var wpfNames, out var mauiNames, out var unknownNames, out var problems);
        var payload = new
        {
            rules = sheet.Rules.Count,
            declarations = counts.Total,
            coverage = new
            {
                both = counts.Both,
                wpfOnly = counts.WpfOnly,
                mauiOnly = counts.MauiOnly,
                unknown = counts.Unknown,
            },
            variables = sheet.Variables.Count,
            keyframes = sheet.Keyframes.Count,
            wpfOnly = Pairs(wpfNames),
            mauiOnly = Pairs(mauiNames),
            unknown = Pairs(unknownNames),
            valueProblems = Inspect(sheet)
                .Where(entry => entry.Problem != null)
                .Select(entry => new { rule = entry.Rule, property = entry.Property, problem = entry.Problem })
                .ToArray(),
        };
        return JsonSerializer.Serialize(payload, JsonOpts);
    }

    private static (int Total, int Both, int WpfOnly, int MauiOnly, int Unknown) Count(SkinStyleSheet sheet,
        out Dictionary<string, int> wpfNames, out Dictionary<string, int> mauiNames,
        out Dictionary<string, int> unknownNames, out int problems)
    {
        var total = 0;
        var both = 0;
        var wpfOnly = 0;
        var mauiOnly = 0;
        var unknown = 0;
        problems = 0;
        wpfNames = new Dictionary<string, int>(StringComparer.Ordinal);
        mauiNames = new Dictionary<string, int>(StringComparer.Ordinal);
        unknownNames = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var rule in sheet.Rules)
        {
            foreach (var declaration in rule.Declarations)
            {
                // 自定义属性（--xxx）是变量声明，不参与实现情况统计
                if (declaration.Property.TrimStart().StartsWith("--", StringComparison.Ordinal)) continue;

                total++;
                var name = SkinRuleState.NormalizeProperty(declaration.Property);
                switch (Classify(declaration.Property))
                {
                    case SkinCoverage.Both:
                        both++;
                        break;
                    case SkinCoverage.WpfOnly:
                        wpfOnly++;
                        Bump(wpfNames, name);
                        break;
                    case SkinCoverage.MauiOnly:
                        mauiOnly++;
                        Bump(mauiNames, name);
                        break;
                    default:
                        unknown++;
                        Bump(unknownNames, name);
                        break;
                }

                if (ValidateValue(declaration.Property, declaration.Value) != null) problems++;
            }
        }

        return (total, both, wpfOnly, mauiOnly, unknown);
    }

    private static void Bump(Dictionary<string, int> counts, string name)
    {
        counts.TryGetValue(name, out var current);
        counts[name] = current + 1;
    }

    private static string Top(Dictionary<string, int> counts)
    {
        return string.Join("、", counts
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .Take(4)
            .Select(pair => pair.Value > 1 ? pair.Key + "×" + pair.Value : pair.Key));
    }

    private static object[] Pairs(Dictionary<string, int> counts) => counts
        .OrderByDescending(pair => pair.Value)
        .ThenBy(pair => pair.Key, StringComparer.Ordinal)
        .Select(pair => (object)new { property = pair.Key, count = pair.Value })
        .ToArray();

    /// <summary>用两端共享的解析器校验值；只有能确定对错的写法才检查，避免误报。</summary>
    private static string? ValidateValue(string property, string value)
    {
        var key = SkinRuleState.NormalizeProperty(property);
        var text = (value ?? string.Empty).Trim();
        if (text.Length == 0) return "值为空";

        switch (key)
        {
            case "animation":
                return SkinAnimationSpec.TryParse(text, out _) ? null : "无法解析 animation";
            case "transform":
                return SkinTransformSpec.TryParse(text, out _) ? null : "无法解析 transform";
            case "transition":
                return SkinTransitionSpec.TryParse(text, out _) ? null : "无法解析 transition";
            case "animation-duration":
            case "animation-delay":
            case "transition-duration":
            case "transition-delay":
                return SkinCss.TryParseTime(text, out _) ? null : "时间值无效（需要 ms 或 s）";
            default:
                return null;
        }
    }
}
