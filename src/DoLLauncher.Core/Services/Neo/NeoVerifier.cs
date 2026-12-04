using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DoLLauncher.Services.Neo;

/// <summary>落盘前的自检结果。</summary>
public sealed class NeoVerifyResult
{
    public Dictionary<string, bool> Checks { get; } = new();

    public bool Ok => Checks.Values.All(v => v);

    /// <summary>失败项（键名，逗号分隔）。</summary>
    public string FailedText => string.Join(", ", Checks.Where(kv => !kv.Value).Select(kv => kv.Key));

    public void Add(string key, bool ok) => Checks[key] = ok;
}

/// <summary>
/// 注入后的十项自检。任何一项失败都不得替换原文件。
/// </summary>
public static class NeoVerifier
{
    private static readonly Regex AnchorRe = new(
        "<script[^>]*id=\"script-libraries\"", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex EngineRe = new(
        "<script[^>]*\\bid=[\"']script-sugarcube[\"']", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <param name="patched">注入前的文本（已完成补丁与启动体适配）。</param>
    /// <param name="output">注入后的文本。</param>
    /// <param name="anchorIndex">注入位置。</param>
    /// <param name="injectedLength">注入文本的字符长度。</param>
    /// <param name="expectedGameVersion">注入前探测到的游戏版本。</param>
    /// <param name="storageEnabled">是否写了存储隔离标签。</param>
    /// <param name="packCount">写入的 UI 包数量，0 表示没有 pack 段。</param>
    public static NeoVerifyResult Verify(
        string patched,
        string output,
        int anchorIndex,
        int injectedLength,
        string? expectedGameVersion,
        bool storageEnabled,
        int packCount)
    {
        var result = new NeoVerifyResult();

        // 前后缀逐字符相同：只允许锚点处多出注入段
        result.Add("prefixIntact",
            anchorIndex <= patched.Length &&
            output.Length >= anchorIndex + injectedLength &&
            string.CompareOrdinal(output, 0, patched, 0, anchorIndex) == 0);

        result.Add("suffixIntact",
            anchorIndex <= patched.Length &&
            output.Length >= anchorIndex + injectedLength &&
            string.CompareOrdinal(output, anchorIndex + injectedLength, patched, anchorIndex, patched.Length - anchorIndex) == 0);

        result.Add("anchorOnce", AnchorRe.Matches(output).Count == 1);
        result.Add("loaderOnce", NeoHtmlDetector.CountOf(output, "id=\"neo-loader\"") == 1);
        result.Add("storageOnce", !storageEnabled || NeoHtmlDetector.CountOf(output, "id=\"neo-storage\"") == 1);
        result.Add("engineOnce", EngineRe.Matches(output).Count == 1);

        var detected = NeoHtmlDetector.DetectGameVersion(output).Version;
        result.Add("versionUnchanged", string.Equals(detected, expectedGameVersion ?? string.Empty, StringComparison.Ordinal));

        result.Add("bootHook",
            output.Contains("// inject ModLoader on there", StringComparison.Ordinal) &&
            output.Contains("window.mainStart()", StringComparison.Ordinal));

        result.Add("i10nPresent", NeoHtmlDetector.HasI10n(output));
        result.Add("packParsed", packCount <= 0 || CountPackItems(output) == packCount);

        var expectedDelta = Encoding.UTF8.GetByteCount(output) - Encoding.UTF8.GetByteCount(patched);
        var injectedBytes = Encoding.UTF8.GetByteCount(output.Substring(anchorIndex, injectedLength));
        result.Add("lengthConsistent", expectedDelta == injectedBytes);

        return result;
    }

    /// <summary>解析页面里 window.modDataValueZipList 的条目数；解析失败返回 -1。</summary>
    public static int CountPackItems(string text)
    {
        var loc = NeoHtmlDetector.LocatePack(text);
        if (loc == null) return -1;

        var body = loc.Body.Trim();
        var at = body.IndexOf('=');
        if (at < 0) return -1;

        var array = body[(at + 1)..].Trim();
        if (array.EndsWith(';')) array = array[..^1].Trim();

        try
        {
            using var doc = JsonDocument.Parse(array);
            return doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.GetArrayLength() : -1;
        }
        catch
        {
            return -1;
        }
    }
}
