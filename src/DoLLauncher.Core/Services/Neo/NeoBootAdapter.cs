using System;
using System.Collections.Generic;

namespace DoLLauncher.Services.Neo;

/// <summary>启动体适配结果：命中的规则名与改写后的 SugarCube 正文。</summary>
public sealed class NeoBootResult
{
    public string Pattern { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
}

/// <summary>
/// SugarCube 启动体适配：把 stock 的立即启动包装改写成 window.mainStart，
/// 并把加载器初始化链插在启动之前。只改启动包装，不动引擎正文。
/// </summary>
public static class NeoBootAdapter
{
    /// <summary>
    /// 启动 hook 原文，与 versions/*.json 里 boot-hook-modloader 的 replace 必须保持同一份内容。
    /// 改这里就要同步改补丁表，否则落盘校验的 bootHook 检查会不通过。
    /// </summary>
    public const string Hook =
        "\n// inject ModLoader on there\n" +
        "if (typeof window.modSC2DataManager !== 'undefined') {\n" +
        "window.modSC2DataManager.startInit().then(() => window.jsPreloader.startLoad()).then(() => {window.mainStart();window.initI10n(l10nStrings);}).catch(err => {console.error(err);});}else {window.mainStart();window.initI10n(l10nStrings);\n" +
        "}";

    public const string PatternMinified = "sc2-minified";
    public const string PatternPretty = "sc2-pretty";

    /// <summary>正文里是否已经有 window.mainStart（Neo 构建或已适配过的构建）。</summary>
    public static bool HasMainStart(string body) => body.Contains("window.mainStart", StringComparison.Ordinal);

    /// <summary>按顺序尝试适配规则；全部不命中返回 null。</summary>
    public static NeoBootResult? TryRefactor(string body, IReadOnlyList<string>? patterns)
    {
        if (patterns == null) return null;

        foreach (var pattern in patterns)
        {
            var next = pattern switch
            {
                PatternMinified => RefactorMinified(body),
                PatternPretty => RefactorPretty(body),
                _ => null,
            };
            if (next != null) return new NeoBootResult { Pattern = pattern, Body = next };
        }

        return null;
    }

    private static string? RefactorMinified(string body)
    {
        const string start = "jQuery((()=>{try{const lockId=LoadScreen.lock();";
        const string replacement = "window.mainStart=((()=>{try{const lockId=LoadScreen.lock();";
        const string end = "})(window,window.document,jQuery);}";

        if (NeoHtmlDetector.CountOf(body, start) != 1 || NeoHtmlDetector.CountOf(body, end) != 1) return null;

        var at = body.IndexOf(start, StringComparison.Ordinal);
        var next = body[..at] + replacement + body[(at + start.Length)..];

        var endAt = next.LastIndexOf(end, StringComparison.Ordinal);
        if (endAt < 0) return null;
        return next[..endAt] + Hook + next[endAt..];
    }

    private static string? RefactorPretty(string body)
    {
        const string start = "jQuery(() => {";
        const string end = "\n});\n\n})(window, window.document, jQuery);";

        if (NeoHtmlDetector.CountOf(body, start) != 1 || NeoHtmlDetector.CountOf(body, end) != 1) return null;

        var at = body.IndexOf(start, StringComparison.Ordinal);
        var next = body[..at] + "window.mainStart = () => {" + body[(at + start.Length)..];

        var endAt = next.IndexOf(end, StringComparison.Ordinal);
        if (endAt < 0) return null;

        var replaced = "\n};\n" + Hook + "\n})(window, window.document, jQuery);";
        return next[..endAt] + replaced + next[(endAt + end.Length)..];
    }
}
