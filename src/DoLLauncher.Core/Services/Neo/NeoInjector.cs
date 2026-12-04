using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DoLLauncher.Services.Neo;

/// <summary>内置 UI mod 包的嵌入结果。</summary>
public sealed class NeoPackBuild
{
    public string Tag { get; init; } = string.Empty;
    public int Count { get; init; }
    public string Sha256 { get; init; } = string.Empty;
    public List<string> Files { get; init; } = new();
}

/// <summary>存储命名空间隔离标签。</summary>
public sealed class NeoStorageBuild
{
    public string Tag { get; init; } = string.Empty;
    public string Namespace { get; init; } = string.Empty;
}

/// <summary>
/// 把 i10n、存储命名空间、UI mod 包与加载器拼成注入文本。各段顺序与上游一致：
/// neo-storage → neo-mod-pack → neo-loader。
/// </summary>
public static class NeoInjector
{
    public const string I10nId = "i10n-sc2patch";
    public const string StorageId = "neo-storage";
    public const string PackId = "neo-mod-pack";
    public const string LoaderId = "neo-loader";

    private static readonly string[] StorageKeys =
    {
        "modDataLocalStorageZipList",
        "modDataLocalStorageZipPrefix",
        "ModLoader_IndexDBLoader",
        "modDataIndexDBZipList",
        "modDataIndexDBZipListHidden",
        "modDataIndexDBZipPrefix",
    };

    /// <summary>在 script-sugarcube 之前插入 i10n 补丁。</summary>
    public static string InsertI10n(string text, string? payload)
    {
        var loc = NeoHtmlDetector.LocateScriptById(text, "script-sugarcube");
        if (loc == null) throw new NeoException(NeoErrorCode.EngineMissing);
        if (string.IsNullOrEmpty(payload)) throw new NeoException(NeoErrorCode.I10nMissing);
        if (payload.Contains("</script", StringComparison.OrdinalIgnoreCase))
            throw new NeoException(NeoErrorCode.I10nMissing, "资源内含 </script");

        var tag = "<script id=\"" + I10nId + "\" type=\"text/javascript\">" + payload + "</script>\n";
        return text[..loc.Open] + tag + text[loc.Open..];
    }

    /// <summary>把内置 UI mod 包转成 base64 数组写入页面。</summary>
    public static NeoPackBuild BuildPack(IReadOnlyList<string> packFiles, Action<string>? warn = null)
    {
        var items = new List<string>();
        var used = new List<string>();

        foreach (var file in packFiles)
        {
            var bytes = NeoAssets.TryReadBytes(NeoAssets.PackResource(file));
            if (bytes == null)
            {
                warn?.Invoke("缺少内置 UI 包：" + file);
                continue;
            }

            if (bytes.Length < 4 || bytes[0] != 0x50 || bytes[1] != 0x4B || bytes[2] != 0x03 || bytes[3] != 0x04)
            {
                warn?.Invoke("内置 UI 包不是有效 zip：" + file);
                continue;
            }

            items.Add(Convert.ToBase64String(bytes));
            used.Add(file);
        }

        if (items.Count == 0) throw new NeoException(NeoErrorCode.PackMissing);

        var tag = "<script id=\"" + PackId + "\" type=\"text/javascript\">window.modDataValueZipList = [\"" +
                  string.Join("\",\"", items) + "\"];</script>";

        return new NeoPackBuild
        {
            Tag = tag,
            Count = items.Count,
            Sha256 = Sha256(string.Join("\n", items)),
            Files = used,
        };
    }

    /// <summary>加载器标签；bundle 里出现 &lt;/script 时无法内嵌。</summary>
    public static string BuildLoaderTag(string? bundle)
    {
        if (string.IsNullOrEmpty(bundle)) throw new NeoException(NeoErrorCode.LoaderCorrupt, "内置加载器资源缺失");
        if (bundle.Contains("</script", StringComparison.OrdinalIgnoreCase))
            throw new NeoException(NeoErrorCode.LoaderCorrupt, "加载器内含 </script");

        return "<script id=\"" + LoaderId + "\" type=\"text/javascript\">\n" + bundle + "\n</script>";
    }

    /// <summary>给该版本独立一份 ModLoader 存储命名空间，避免旧版残留模组串进来。</summary>
    public static NeoStorageBuild BuildStorage(string? gameVersion, string? loaderNeoVersion)
    {
        var raw = "NeoDoL-" +
                  (string.IsNullOrWhiteSpace(gameVersion) ? "unknown" : gameVersion.Trim()) + "-" +
                  (string.IsNullOrWhiteSpace(loaderNeoVersion) ? "tool" : loaderNeoVersion.Trim());
        var ns = Regex.Replace(raw, "[^0-9A-Za-z_.-]+", "_");

        var body = "(function(){var ns=" + JsonSerializer.Serialize(ns) +
                   ";var keys=" + JsonSerializer.Serialize(StorageKeys) +
                   ";window.modLoaderKeyConfigWinHookFunction=function(cfg){for(var i=0;i<keys.length;i++){cfg.config.set(keys[i],keys[i]+'-'+ns);}};})();";

        if (body.Contains("</script", StringComparison.OrdinalIgnoreCase))
            throw new NeoException(NeoErrorCode.LoaderCorrupt, "存储隔离标签内含 </script");

        return new NeoStorageBuild
        {
            Tag = "<script id=\"" + StorageId + "\" type=\"text/javascript\">" + body + "</script>",
            Namespace = ns,
        };
    }

    /// <summary>按 storage → pack → loader 拼接并插在锚点之前。</summary>
    public static string Compose(string text, int anchorIndex, NeoStorageBuild? storage, NeoPackBuild? pack, string loaderTag)
    {
        var injected = new StringBuilder();
        if (storage != null) injected.Append(storage.Tag).Append('\n');
        if (pack != null) injected.Append(pack.Tag).Append('\n');
        injected.Append(loaderTag);

        return text[..anchorIndex] + injected.ToString() + text[anchorIndex..];
    }

    public static string Sha256(string text) => Sha256(Encoding.UTF8.GetBytes(text));

    public static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}
