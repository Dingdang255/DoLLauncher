using System.Text.Json;
using DoLLauncher.Models;

namespace DoLLauncher.Services.Neo;

/// <summary>版本表来源，决定界面上的可信度提示。</summary>
public enum NeoTableSource
{
    /// <summary>用户放在 cache/neo/versions-local 的补充表，优先级最高。</summary>
    Local,
    /// <summary>远端缓存表（一期不写入，只读）。</summary>
    Remote,
    /// <summary>随启动器打包的内置表。</summary>
    Builtin,
    /// <summary>通用回退表，恒为未验证。</summary>
    Generic,
}

/// <summary>选中的版本表与它的出处。</summary>
public sealed class NeoTableEntry
{
    public NeoVersionSpec Spec { get; init; } = new();
    public NeoTableSource Source { get; init; }
    /// <summary>可读出处：磁盘路径，或「内置:versions/xxx.json」。</summary>
    public string Path { get; init; } = string.Empty;

    public bool Generic => Source == NeoTableSource.Generic;

    /// <summary>只有专属表且上游标记 verified 才算已验证。</summary>
    public bool Verified => !Generic && Spec.Verified;

    public string SourceText => Source switch
    {
        NeoTableSource.Local => "本地补充表",
        NeoTableSource.Remote => "远端表缓存",
        NeoTableSource.Builtin => "内置表",
        _ => "通用回退表",
    };

    public string FileName => System.IO.Path.GetFileName(Path);
}

/// <summary>
/// 版本表加载：本地补充 → 远端缓存 → 内置（专属版本号，其次同系列）→ 通用回退。只读，不写盘。
/// </summary>
public static class NeoTableStore
{
    internal static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    /// <summary>本地补充表目录，优先级最高。</summary>
    public static string LocalDir => System.IO.Path.Combine(Paths.Root, "cache", "neo", "versions-local");

    /// <summary>远端表缓存目录（一期不写入）。</summary>
    public static string RemoteDir => System.IO.Path.Combine(Paths.Root, "cache", "neo", "versions");

    /// <summary>版本目录内的注入清单文件名。</summary>
    public const string ManifestFileName = "neo-install.manifest.json";

    /// <summary>按优先级取表：专属表 → 同系列表（0.5.14.7 用 0.5.json）→ 通用表。</summary>
    public static NeoTableEntry? Load(string? gameVersion)
    {
        var version = NormalizeVersion(gameVersion);

        if (version.Length > 0)
        {
            var exact = TryLoad(version);
            if (exact != null) return exact;

            var family = FamilyKey(version);
            if (family.Length > 0)
            {
                var series = TryLoad(family);
                if (series != null) return series;
            }
        }

        if (TryReadText(NeoAssets.VersionResource(NeoAssets.GenericVersionFile), out var generic))
            return Make(generic, NeoTableSource.Generic, "内置:versions/" + NeoAssets.GenericVersionFile);

        return null;
    }

    /// <summary>按 本地补充 → 远端缓存 → 内置 取一个表名（完整版本号或系列键）。</summary>
    private static NeoTableEntry? TryLoad(string key)
    {
        var local = System.IO.Path.Combine(LocalDir, key + ".json");
        if (TryReadFile(local, out var spec)) return Make(spec, NeoTableSource.Local, local);

        var remote = System.IO.Path.Combine(RemoteDir, key + ".json");
        if (TryReadFile(remote, out spec)) return Make(spec, NeoTableSource.Remote, remote);

        var resource = NeoAssets.VersionResource(key + ".json");
        if (TryReadText(resource, out spec))
            return Make(spec, NeoTableSource.Builtin, "内置:versions/" + key + ".json");

        return null;
    }

    /// <summary>系列键：0.5.14.7 → 0.5；不足三段（没有补丁号）时返回空串。</summary>
    public static string FamilyKey(string? version)
    {
        var text = NormalizeVersion(version);
        if (text.Length == 0) return string.Empty;

        var parts = text.Split('.');
        return parts.Length >= 3 ? parts[0] + "." + parts[1] : string.Empty;
    }

    private static NeoTableEntry Make(NeoVersionSpec spec, NeoTableSource source, string path) =>
        new() { Spec = spec, Source = source, Path = path };

    /// <summary>版本号只取 x.y.z(x) 形式，其余字符一律丢弃，避免拼出非法路径。</summary>
    public static string NormalizeVersion(string? gameVersion)
    {
        var raw = (gameVersion ?? string.Empty).Trim();
        if (raw.Length == 0) return string.Empty;
        var chars = raw.Where(c => char.IsDigit(c) || c == '.').ToArray();
        var text = new string(chars).Trim('.');
        return text.Contains('.') ? text : string.Empty;
    }

    private static bool TryReadFile(string path, out NeoVersionSpec spec)
    {
        spec = new NeoVersionSpec();
        try
        {
            if (!File.Exists(path)) return false;
            var parsed = JsonSerializer.Deserialize<NeoVersionSpec>(File.ReadAllText(path), JsonOpts);
            if (parsed == null) return false;
            spec = parsed;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryReadText(string resource, out NeoVersionSpec spec)
    {
        spec = new NeoVersionSpec();
        try
        {
            var text = NeoAssets.TryReadText(resource);
            if (string.IsNullOrWhiteSpace(text)) return false;
            var parsed = JsonSerializer.Deserialize<NeoVersionSpec>(text, JsonOpts);
            if (parsed == null) return false;
            spec = parsed;
            return true;
        }
        catch
        {
            return false;
        }
    }
}
