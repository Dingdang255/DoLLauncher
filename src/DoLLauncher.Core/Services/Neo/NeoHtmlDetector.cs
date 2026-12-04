using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace DoLLauncher.Services.Neo;

/// <summary>一段 &lt;script&gt; 在文本里的位置与正文。</summary>
public sealed class ScriptBlock
{
    /// <summary>&lt;script 的起始下标。</summary>
    public int Open { get; init; }
    /// <summary>起始标签 '&gt;' 的下标。</summary>
    public int Gt { get; init; }
    /// <summary>&lt;/script&gt; 的下标。</summary>
    public int Close { get; init; }
    /// <summary>结束标签之后的下标。</summary>
    public int End => Close + 9;
    public string Body { get; init; } = string.Empty;
}

/// <summary>页面里的加载器种类。</summary>
public enum NeoLoaderKind
{
    /// <summary>纯净原版，没有任何 ModLoader。</summary>
    None,
    /// <summary>游戏自带或旧式 JML（有 modSC2DataManager，但没有 Neo 版本号）。</summary>
    Legacy,
    /// <summary>ModLoader Neo。</summary>
    Neo,
}

/// <summary>游戏 HTML 的身份信息。</summary>
public sealed class NeoHtmlInfo
{
    public string GameVersion { get; init; } = string.Empty;
    public string VersionName { get; init; } = string.Empty;
    public string EngineVersion { get; init; } = string.Empty;
    public string StoryName { get; init; } = string.Empty;
    public NeoLoaderKind LoaderKind { get; init; }
    /// <summary>是否已带 ModLoader Neo（只有这种情况才拒绝注入）。</summary>
    public bool HasNeoLoader => LoaderKind == NeoLoaderKind.Neo;
    public string LoaderNeoVersion { get; init; } = string.Empty;
    public string LoaderInternalVersion { get; init; } = string.Empty;
}

/// <summary>游戏 HTML 的探测：版本、引擎、是否已带加载器、脚本定位。</summary>
public static class NeoHtmlDetector
{
    private const string LoaderMarker = "// webpackBootstrap";
    private const string LoaderTag = "id=\"neo-loader\"";

    private static readonly Regex GameVersionRe = new(
        "version\\s*:\\s*\"([0-9]+(?:\\.[0-9]+){2,3})\"\\s*,\\s*versionName\\s*:\\s*",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex VersionNameRe = new("^`?\"([^\"]+)\"", RegexOptions.CultureInvariant);

    private static readonly Regex FileVersionRe = new(
        "([0-9]+\\.[0-9]+\\.[0-9]+(?:\\.[0-9]+)?)", RegexOptions.CultureInvariant);

    private static readonly Regex FormatVersionRe = new(
        "format-version=\"([^\"]+)\"", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex StoryNameRe = new(
        "name=\"([^\"]*)\"", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex NeoVersionRe = new(
        "get\\s+neoVersion\\(\\)\\s*\\{\\s*return\\s*'([^']+)'", RegexOptions.CultureInvariant);

    private static readonly Regex NeoVersionLooseRe = new(
        "neoVersion[\\s\\S]{0,80}?return\\s*'([0-9][0-9.]*)'", RegexOptions.CultureInvariant);

    private static readonly Regex InternalVersionRe = new(
        "get\\s+version\\(\\)\\s*\\{\\s*return\\s*'([^']+)'", RegexOptions.CultureInvariant);

    /// <summary>按 UTF-8 读文本并剥离 BOM（BOM 由调用方在写回时还原）。</summary>
    public static string ReadText(byte[] bytes, out bool hasBom)
    {
        hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        var offset = hasBom ? 3 : 0;
        return Encoding.UTF8.GetString(bytes, offset, bytes.Length - offset);
    }

    /// <summary>从正文探测游戏版本；失败时回退到文件名里的版本号。</summary>
    public static (string Version, string VersionName) DetectGameVersion(string text, string? fileName = null)
    {
        var match = GameVersionRe.Match(text);
        if (match.Success)
        {
            var rest = text.Substring(match.Index + match.Length, Math.Min(80, text.Length - match.Index - match.Length));
            var name = VersionNameRe.Match(rest);
            return (match.Groups[1].Value, name.Success ? name.Groups[1].Value : string.Empty);
        }

        if (!string.IsNullOrEmpty(fileName))
        {
            var fromName = FileVersionRe.Match(System.IO.Path.GetFileName(fileName));
            if (fromName.Success) return (fromName.Groups[1].Value, string.Empty);
        }

        return (string.Empty, string.Empty);
    }

    /// <summary>从 &lt;tw-storydata&gt; 读取 SugarCube 引擎版本与故事名。</summary>
    public static (string Engine, string StoryName) DetectEngine(string text)
    {
        var at = text.IndexOf("<tw-storydata", StringComparison.OrdinalIgnoreCase);
        if (at < 0) return (string.Empty, string.Empty);

        var gt = text.IndexOf('>', at);
        var tag = gt < 0 ? text[at..] : text[at..(gt + 1)];
        var engine = FormatVersionRe.Match(tag);
        var name = StoryNameRe.Match(tag);
        return (engine.Success ? engine.Groups[1].Value : string.Empty,
                name.Success ? name.Groups[1].Value : string.Empty);
    }

    /// <summary>判定页面里的加载器种类；Neo 版本号一并返回（仅 Neo 有）。</summary>
    public static NeoLoaderKind DetectLoaderKind(string text, out string neoVersion)
    {
        neoVersion = string.Empty;

        var hasNeoTag = text.Contains(LoaderTag, StringComparison.Ordinal) ||
                        text.Contains("id='neo-loader'", StringComparison.Ordinal);
        var (neo, _) = ReadLoaderVersion(text);
        if (hasNeoTag || neo.Length > 0 || text.Contains("neoVersion", StringComparison.Ordinal))
        {
            neoVersion = neo;
            return NeoLoaderKind.Neo;
        }

        return HasLegacyLoader(text) ? NeoLoaderKind.Legacy : NeoLoaderKind.None;
    }

    /// <summary>页面里是否有 JML（sugarcube-2-ModLoader）的痕迹，内嵌或外链。纯原版这些标记都为 0。</summary>
    public static bool HasLegacyLoader(string text)
    {
        if (text.Contains("modSC2DataManager", StringComparison.Ordinal)) return true;
        if (text.Contains("jsPreloader", StringComparison.Ordinal)) return true;
        if (text.Contains("modLoaderKeyConfigWinHookFunction", StringComparison.Ordinal)) return true;
        return ExternalLoaderRe.IsMatch(text);
    }

    /// <summary>外链的加载器脚本，例如 &lt;script src="modloader.js"&gt;。</summary>
    private static readonly Regex ExternalLoaderRe = new(
        "<script[^>]+src\\s*=\\s*[\"'][^\"']*modloader[^\"']*[\"']",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>是否已有 i10n 补丁（tag 或 initI10n 定义）。</summary>
    public static bool HasI10n(string text) =>
        text.Contains("id=\"i10n-sc2patch\"", StringComparison.Ordinal) ||
        text.Contains("id='i10n-sc2patch'", StringComparison.Ordinal) ||
        Regex.IsMatch(text, "\\bwindow\\.initI10n\\s*=\\s*", RegexOptions.CultureInvariant);

    /// <summary>从加载器 bundle 中读出版本号。</summary>
    public static (string Neo, string Internal) ReadLoaderVersion(string bundle)
    {
        var neo = NeoVersionRe.Match(bundle);
        if (!neo.Success) neo = NeoVersionLooseRe.Match(bundle);
        var inner = InternalVersionRe.Match(bundle);
        return (neo.Success ? neo.Groups[1].Value : string.Empty,
                inner.Success ? inner.Groups[1].Value : string.Empty);
    }

    /// <summary>一次性汇总探测结果。</summary>
    public static NeoHtmlInfo Detect(string text, string? fileName = null)
    {
        var (version, versionName) = DetectGameVersion(text, fileName);
        var (engine, story) = DetectEngine(text);
        var kind = DetectLoaderKind(text, out var neo);
        var (_, internalVersion) = kind == NeoLoaderKind.Neo
            ? ReadLoaderVersion(text)
            : (string.Empty, string.Empty);
        return new NeoHtmlInfo
        {
            GameVersion = version,
            VersionName = versionName,
            EngineVersion = engine,
            StoryName = story,
            LoaderKind = kind,
            LoaderNeoVersion = neo,
            LoaderInternalVersion = internalVersion,
        };
    }

    /// <summary>按 id 定位 &lt;script&gt; 块。</summary>
    public static ScriptBlock? LocateScriptById(string text, string id)
    {
        var re = new Regex("<script[^>]*\\bid\\s*=\\s*[\"']" + Regex.Escape(id) + "[\"'][^>]*>",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var m = re.Match(text);
        if (!m.Success) return null;
        return BuildBlock(text, m.Index);
    }

    /// <summary>按正文特征定位 &lt;script&gt; 块（marker 出现在正文里）。</summary>
    public static ScriptBlock? LocateScriptByMarker(string text, string marker, Func<string, bool>? bodyTest)
    {
        var at = text.IndexOf(marker, StringComparison.Ordinal);
        if (at < 0) return null;

        var open = text.LastIndexOf("<script", at, StringComparison.OrdinalIgnoreCase);
        if (open < 0) return null;

        var gt = text.IndexOf('>', open);
        if (gt < 0 || gt > at) return null;

        var close = text.IndexOf("</script>", gt, StringComparison.OrdinalIgnoreCase);
        if (close < 0 || close < at) return null;

        var body = text[(gt + 1)..close];
        if (bodyTest != null && !bodyTest(body)) return null;
        return new ScriptBlock { Open = open, Gt = gt, Close = close, Body = body };
    }

    public static ScriptBlock? LocateLoader(string text) =>
        LocateScriptByMarker(text, LoaderMarker, body => body.Contains("modSC2DataManager", StringComparison.Ordinal));

    /// <summary>定位已有的 window.modDataValueZipList 声明。</summary>
    public static ScriptBlock? LocatePack(string text) =>
        LocateScriptByMarker(text, "window.modDataValueZipList",
            body => Regex.IsMatch(body, "^\\s*window\\.modDataValueZipList\\s*=", RegexOptions.CultureInvariant));

    /// <summary>注入锚点：Tweego 输出的 script-libraries 标签之前。返回插入下标与策略名。</summary>
    public static (int Index, string Strategy)? LocateAnchor(string text, bool allowHeadFallback = false)
    {
        var strategies = new (string How, string Pattern)[]
        {
            ("script-libraries", "<script\\s+id=\"script-libraries\"[^>]*>"),
            ("script-libraries-single-quote", "<script\\s+id='script-libraries'[^>]*>"),
            ("script-libraries-id-any-order", "<script[^>]*\\bid\\s*=\\s*[\"']script-libraries[\"'][^>]*>"),
        };

        foreach (var (how, pattern) in strategies)
        {
            var m = Regex.Match(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (m.Success) return (m.Index, how);
        }

        if (!allowHeadFallback) return null;
        var head = Regex.Match(text, "<head[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return head.Success ? (head.Index + head.Length, "head-fallback") : null;
    }

    /// <summary>子串出现次数。</summary>
    public static int CountOf(string haystack, string needle)
    {
        if (string.IsNullOrEmpty(needle)) return 0;
        var count = 0;
        var at = 0;
        while (true)
        {
            var hit = haystack.IndexOf(needle, at, StringComparison.Ordinal);
            if (hit < 0) return count;
            count++;
            at = hit + needle.Length;
        }
    }

    private static ScriptBlock? BuildBlock(string text, int open)
    {
        var gt = text.IndexOf('>', open);
        if (gt < 0) return null;
        var close = text.IndexOf("</script>", gt, StringComparison.OrdinalIgnoreCase);
        if (close < gt) return null;
        return new ScriptBlock { Open = open, Gt = gt, Close = close, Body = text[(gt + 1)..close] };
    }
}
