using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DoLLauncher.Services.Neo;

/// <summary>版本目录内的注入清单，用于诊断、恢复与后续升级判断。</summary>
public sealed class NeoManifest
{
    public string Schema { get; set; } = "neo-install/1";
    public string GeneratedAt { get; set; } = string.Empty;
    public NeoManifestTool Tool { get; set; } = new();
    public NeoManifestBase Base { get; set; } = new();
    public NeoManifestSpec VersionSpec { get; set; } = new();
    public NeoManifestEngine Engine { get; set; } = new();
    public NeoManifestI10n I10n { get; set; } = new();
    public NeoManifestStorage Storage { get; set; } = new();
    public NeoManifestPack Pack { get; set; } = new();
    public NeoManifestLoader Loader { get; set; } = new();
    public NeoManifestAnchor Anchor { get; set; } = new();
    public NeoManifestOutput Output { get; set; } = new();
    public Dictionary<string, bool> Checks { get; set; } = new();
}

public sealed class NeoManifestTool
{
    public string Name { get; set; } = "DoLLauncher";
    public string Version { get; set; } = string.Empty;
}

public sealed class NeoManifestBase
{
    public string File { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    public long Size { get; set; }
    public string GameVersion { get; set; } = string.Empty;
    public string VersionName { get; set; } = string.Empty;
    public string EngineVersion { get; set; } = string.Empty;
}

public sealed class NeoManifestSpec
{
    public string File { get; set; } = string.Empty;
    public bool Verified { get; set; }
    public bool Generic { get; set; }
    public string EngineVersion { get; set; } = string.Empty;
    public List<Dictionary<string, object?>> Patches { get; set; } = new();
    public NeoManifestIntegrate Integrate { get; set; } = new();
}

public sealed class NeoManifestIntegrate
{
    public string Selector { get; set; } = "script-sugarcube";
    public string Mode { get; set; } = string.Empty;
    public string Pattern { get; set; } = string.Empty;
    public string I10n { get; set; } = string.Empty;
}

public sealed class NeoManifestEngine
{
    public string Mode { get; set; } = string.Empty;
    public string Pattern { get; set; } = string.Empty;
    public string I10n { get; set; } = string.Empty;
    public string BeforeSha { get; set; } = string.Empty;
    public string AfterSha { get; set; } = string.Empty;
    /// <summary>引擎正文的字符数变化。</summary>
    public int BodyDelta { get; set; }
    /// <summary>i10n 段插入位置的字符偏移。</summary>
    public int I10nOffset { get; set; } = -1;
}

public sealed class NeoManifestI10n
{
    public string File { get; set; } = NeoAssets.I10nFile;
    public string Sha256 { get; set; } = string.Empty;
    public int Size { get; set; }
    public bool Present { get; set; }
}

public sealed class NeoManifestStorage
{
    /// <summary>isolated / shared。</summary>
    public string Mode { get; set; } = "isolated";
    public string Namespace { get; set; } = string.Empty;
}

public sealed class NeoManifestPack
{
    /// <summary>injected / none。</summary>
    public string Mode { get; set; } = "none";
    public int Count { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public List<string> Files { get; set; } = new();
}

public sealed class NeoManifestLoader
{
    public string File { get; set; } = NeoAssets.LoaderFile;
    public string Sha256 { get; set; } = string.Empty;
    public int Size { get; set; }
    public NeoManifestLoaderVersion Version { get; set; } = new();
}

public sealed class NeoManifestLoaderVersion
{
    public string Neo { get; set; } = string.Empty;
    public string Internal { get; set; } = string.Empty;
}

public sealed class NeoManifestAnchor
{
    public string Strategy { get; set; } = string.Empty;
    public int Offset { get; set; }
    public bool Warning { get; set; }
}

public sealed class NeoManifestOutput
{
    public string File { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    public long Size { get; set; }
}

/// <summary>清单读写。</summary>
public static class NeoManifestStore
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static string PathFor(string versionDir) =>
        System.IO.Path.Combine(versionDir, NeoTableStore.ManifestFileName);

    public static void Save(string versionDir, NeoManifest manifest)
    {
        var path = PathFor(versionDir);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(manifest, JsonOpts) + "\n", new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }

    public static NeoManifest? Load(string versionDir)
    {
        try
        {
            var path = PathFor(versionDir);
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<NeoManifest>(File.ReadAllText(path), JsonOpts);
        }
        catch
        {
            return null;
        }
    }

    public static void Delete(string versionDir)
    {
        var path = PathFor(versionDir);
        if (File.Exists(path)) File.Delete(path);
    }
}
