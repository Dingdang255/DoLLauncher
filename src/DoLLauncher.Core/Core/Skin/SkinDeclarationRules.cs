using System.Collections.Generic;

namespace DoLLauncher.Core.Skin;

/// <summary>
/// 美化包「状态规则如何生效、transition 如何收集」的平台无关部分。
/// WPF 与 MAUI 两端的控件 API 不同，但 CSS 语义一致，统一放在这里避免各写一遍。
/// </summary>
public static class SkinRuleState
{
    /// <summary>规则在当前激活状态集合下是否生效；不含状态伪类的规则恒生效。</summary>
    public static bool IsActiveForStates(SkinStyleRule rule, HashSet<string> activeStates)
    {
        foreach (var selector in rule.Selectors)
        {
            if (!selector.HasStates) return true;
            if (selector.States.All(activeStates.Contains)) return true;
        }
        return false;
    }

    /// <summary>当前激活的状态规则里是否有 animation 声明（含 <c>animation: none</c>）。</summary>
    public static bool DeclaresAnimation(IReadOnlyList<SkinStyleRule> stateRules, HashSet<string> activeStates)
    {
        foreach (var rule in stateRules)
        {
            if (!IsActiveForStates(rule, activeStates)) continue;

            foreach (var declaration in rule.Declarations)
            {
                var property = declaration.Property.Trim().ToLowerInvariant();
                if (property is "animation" or "animation-name" or "animation-duration" or "animation-delay"
                    or "animation-timing-function" or "animation-iteration-count"
                    or "animation-direction" or "animation-fill-mode") return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 收集基础规则与当前激活状态规则里的过渡声明：简写逐条解析，
    /// 长写（property / duration / delay / timing-function）拼成一条。
    /// </summary>
    public static SkinTransitionPlan BuildTransitions(IReadOnlyList<SkinStyleRule> baseRules,
        IReadOnlyList<SkinStyleRule> stateRules, HashSet<string> activeStates)
    {
        var plan = new SkinTransitionPlan();
        var accumulator = new SkinTransitionAccumulator();

        foreach (var rule in baseRules) Collect(rule, accumulator, plan);
        foreach (var rule in stateRules)
        {
            if (!IsActiveForStates(rule, activeStates)) continue;
            Collect(rule, accumulator, plan);
        }

        accumulator.TryAdd(plan);
        return plan;
    }

    private static void Collect(SkinStyleRule rule, SkinTransitionAccumulator accumulator, SkinTransitionPlan plan)
    {
        foreach (var declaration in rule.Declarations)
        {
            var property = declaration.Property.Trim().ToLowerInvariant();
            var value = declaration.Value.Trim();

            switch (property)
            {
                case "transition":
                    if (SkinTransitionSpec.TryParse(value, out var spec)) plan.Add(spec);
                    break;
                case "transition-property":
                    accumulator.Properties.AddRange(SkinValueSyntax.SplitTokens(value));
                    break;
                case "transition-duration":
                    if (SkinCss.TryParseTime(value, out var duration))
                    {
                        accumulator.DurationMs = duration;
                        accumulator.HasDuration = true;
                    }
                    break;
                case "transition-delay":
                    if (SkinCss.TryParseTime(value, out var delay)) accumulator.DelayMs = delay;
                    break;
                case "transition-timing-function":
                    accumulator.Timing = value;
                    break;
            }
        }
    }

    /// <summary>把 <c>bg</c> / <c>foreground</c> 等别名归一成过渡查询使用的属性名。</summary>
    public static string NormalizeProperty(string? property) => (property ?? string.Empty)
        .Trim().ToLowerInvariant() switch
        {
            "background-color" or "bg" => "background",
            "foreground" => "color",
            "border-radius" or "radius" => "corner-radius",
            var text => text,
        };
}

/// <summary>某个元素上的过渡计划，按 CSS 属性名查询，<c>all</c> 兜底。</summary>
public sealed class SkinTransitionPlan
{
    private readonly List<SkinTransitionSpec> _specs = new();

    public bool IsEmpty => _specs.Count == 0;

    public void Add(SkinTransitionSpec spec)
    {
        if (spec.DurationMs > 0) _specs.Add(spec);
    }

    public SkinTransitionSpec? For(string property)
    {
        var normalized = SkinRuleState.NormalizeProperty(property);
        foreach (var spec in _specs)
        {
            foreach (var candidate in spec.Properties)
            {
                var name = SkinRuleState.NormalizeProperty(candidate);
                if (name == "all" || name == normalized) return spec;
            }
        }
        return null;
    }
}

/// <summary>transition 长写的累加器，最后由 <see cref="TryAdd"/> 拼成一条过渡。</summary>
public sealed class SkinTransitionAccumulator
{
    public List<string> Properties { get; } = new();
    public double DurationMs { get; set; }
    public double DelayMs { get; set; }
    public string Timing { get; set; } = "ease";
    public bool HasDuration { get; set; }

    public void TryAdd(SkinTransitionPlan plan)
    {
        if (!HasDuration || DurationMs <= 0) return;
        plan.Add(new SkinTransitionSpec
        {
            Properties = Properties.Count == 0 ? new[] { "all" } : Properties.ToArray(),
            DurationMs = DurationMs,
            DelayMs = DelayMs,
            TimingFunction = Timing,
        });
    }
}

/// <summary>两端共用的 CSS 值文本解析（与控件类型无关的部分）。</summary>
public static class SkinValueSyntax
{
    /// <summary>按空白与逗号切分成 token。</summary>
    public static List<string> SplitTokens(string? text) =>
        (text ?? string.Empty)
        .Split(new[] { ' ', '\t', '\r', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries)
        .ToList();

    /// <summary>解析 <c>time</c>（ms / s），供动画与过渡共用。</summary>
    public static bool TryParseTime(string? text, out double milliseconds) =>
        SkinCss.TryParseTime(text, out milliseconds);

    /// <summary>解析 <c>var(--name, fallback)</c>。</summary>
    public static bool TryParseVariable(string raw, out string name, out string? fallback)
    {
        name = string.Empty;
        fallback = null;
        if (!raw.StartsWith("var(", StringComparison.OrdinalIgnoreCase)) return false;

        var open = raw.IndexOf('(');
        var close = raw.LastIndexOf(')');
        if (open < 0 || close <= open) return false;

        var body = raw[(open + 1)..close];
        var comma = body.IndexOf(',');
        name = (comma >= 0 ? body[..comma] : body).Trim();
        if (name.StartsWith("--", StringComparison.Ordinal)) name = name[2..].Trim();
        if (comma >= 0) fallback = body[(comma + 1)..].Trim();
        return name.Length > 0;
    }

    /// <summary>解析 <c>url(...)</c>，返回去掉引号后的相对路径。</summary>
    public static bool TryReadUrl(string raw, out string path)
    {
        path = string.Empty;
        var index = raw.IndexOf("url(", StringComparison.OrdinalIgnoreCase);
        if (index < 0) return false;

        var start = index + 4;
        var end = raw.IndexOf(')', start);
        if (end < 0) return false;

        path = raw[start..end].Trim().Trim('"', '\'').Trim();
        return path.Length > 0;
    }
}
