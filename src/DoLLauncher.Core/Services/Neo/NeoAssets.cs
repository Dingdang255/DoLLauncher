using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace DoLLauncher.Services.Neo;

/// <summary>
/// ModLoader Neo 注入资产的唯一入口。全部来自嵌入资源（MIT，上游 SayakoFurry/ModLoader-Neo），
/// 不依赖运行目录里的散落文件。
/// </summary>
public static class NeoAssets
{
    private const string Prefix = "DoLLauncher.neo.";
    private const string VersionPrefix = Prefix + "versions.";

    public const string GenericVersionFile = "_generic.json";
    public const string LoaderFile = "modloader-neo.slim.js";
    public const string I10nFile = "i10n-sc2patch.js";

    /// <summary>默认随注入写入的 Mod 管理器 UI 包（缺一个只告警，两个都缺则拒绝）。</summary>
    public static readonly string[] PackFiles = { "ModLoaderGui.mod.zip", "ModLoaderNeoUI.mod.zip" };

    private static readonly Assembly Self = typeof(NeoAssets).Assembly;
    private static readonly object Sync = new();
    private static readonly Dictionary<string, byte[]> ByteCache = new();
    private static readonly Dictionary<string, string> TextCache = new();

    /// <summary>内置版本表文件名（如 0.5.13.8.json、_generic.json）。</summary>
    public static IReadOnlyList<string> BuiltinVersionFiles =>
        Self.GetManifestResourceNames()
            .Where(n => n.StartsWith(VersionPrefix, System.StringComparison.Ordinal))
            .Select(n => n[VersionPrefix.Length..])
            .Where(n => n.EndsWith(".json", System.StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n, System.StringComparer.Ordinal)
            .ToList();

    public static string VersionResource(string fileName) => VersionPrefix + fileName;

    public static string LoaderResource => Prefix + "dist." + LoaderFile;

    public static string I10nResource => Prefix + "dist." + I10nFile;

    public static string PackResource(string fileName) => Prefix + "packs." + fileName;

    public static bool Exists(string resourceName) =>
        Self.GetManifestResourceStream(resourceName) != null;

    public static Stream? GetStream(string resourceName) => Self.GetManifestResourceStream(resourceName);

    /// <summary>读取资产字节；缺失时返回 null（由调用方决定告警还是中止）。</summary>
    public static byte[]? TryReadBytes(string resourceName)
    {
        lock (Sync)
        {
            if (ByteCache.TryGetValue(resourceName, out var cached)) return cached;
        }

        using var stream = GetStream(resourceName);
        if (stream == null) return null;

        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        var bytes = memory.ToArray();
        lock (Sync) ByteCache[resourceName] = bytes;
        return bytes;
    }

    public static byte[] ReadBytes(string resourceName) =>
        TryReadBytes(resourceName) ?? throw new InvalidOperationException("启动器缺少内置资源：" + resourceName);

    /// <summary>读取文本资产（UTF-8，无 BOM）；缺失时返回 null。</summary>
    public static string? TryReadText(string resourceName)
    {
        lock (Sync)
        {
            if (TextCache.TryGetValue(resourceName, out var cached)) return cached;
        }

        var bytes = TryReadBytes(resourceName);
        if (bytes == null) return null;

        var text = Encoding.UTF8.GetString(bytes);
        if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
        lock (Sync) TextCache[resourceName] = text;
        return text;
    }

    public static string ReadText(string resourceName) =>
        TryReadText(resourceName) ?? throw new InvalidOperationException("启动器缺少内置资源：" + resourceName);

    /// <summary>从加载器 bundle 里读出版本号：Neo 版本与内部版本。</summary>
    public static (string Neo, string Internal) ReadLoaderVersion(string? bundle = null)
    {
        bundle ??= TryReadText(LoaderResource) ?? string.Empty;
        return NeoHtmlDetector.ReadLoaderVersion(bundle);
    }
}
