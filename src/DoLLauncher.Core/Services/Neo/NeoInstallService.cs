using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using DoLLauncher.Models;

namespace DoLLauncher.Services.Neo;

/// <summary>版本当前的 ModLoader 注入状态，供界面决定按钮与徽标。</summary>
public sealed class NeoVersionStatus
{
    public string HtmlPath { get; init; } = string.Empty;
    public bool HasHtml => HtmlPath.Length > 0;
    public bool IsRunning { get; init; }
    public NeoLoaderKind LoaderKind { get; init; }
    /// <summary>已带 ModLoader Neo。</summary>
    public bool HasLoader => LoaderKind == NeoLoaderKind.Neo;
    /// <summary>游戏自带或旧式 JML（非 Neo）。</summary>
    public bool HasLegacyLoader => LoaderKind == NeoLoaderKind.Legacy;
    public string LoaderNeoVersion { get; init; } = string.Empty;
    public bool HasManifest { get; init; }
    public bool HasOriginal { get; init; }
    /// <summary>可以注入：有 HTML、未运行、且页面里没有任何加载器。</summary>
    public bool CanInject => HasHtml && !IsRunning && LoaderKind == NeoLoaderKind.None;
}

/// <summary>注入前预览（dry-run 结果）。</summary>
public sealed class NeoInstallPlan
{
    public string Folder { get; init; } = string.Empty;
    public string HtmlPath { get; init; } = string.Empty;
    public long BaseSize { get; init; }
    public string BaseSha256 { get; init; } = string.Empty;
    public string GameVersion { get; init; } = string.Empty;
    public string VersionName { get; init; } = string.Empty;
    public string EngineVersion { get; init; } = string.Empty;

    public NeoTableSource TableSource { get; init; }
    public string TablePath { get; init; } = string.Empty;
    public bool Verified { get; init; }
    public bool Generic { get; init; }

    /// <summary>refactored：改写了启动体；neo：原本就是 Neo 布局。</summary>
    public string BootMode { get; init; } = string.Empty;
    public string BootPattern { get; init; } = string.Empty;
    /// <summary>injected / present。</summary>
    public string I10nMode { get; init; } = string.Empty;

    public List<NeoPatchReport> Patches { get; init; } = new();
    public int PackCount { get; init; }
    public List<string> PackFiles { get; init; } = new();
    public bool IsolateStorage { get; init; }
    public string StorageNamespace { get; init; } = string.Empty;
    public string LoaderNeoVersion { get; init; } = string.Empty;
    public string LoaderInternalVersion { get; init; } = string.Empty;
    public string AnchorStrategy { get; init; } = string.Empty;
    public int AnchorOffset { get; init; }

    public long OutputSize { get; init; }
    public long DeltaSize => OutputSize - BaseSize;
    public NeoVerifyResult Checks { get; init; } = new();
    public List<string> Warnings { get; init; } = new();

    public string OriginalPath => HtmlPath + NeoInstallService.OrigSuffix;
    public string ManifestPath => NeoManifestStore.PathFor(Path.GetDirectoryName(HtmlPath) ?? string.Empty);

    public string TableSourceText => TableSource switch
    {
        NeoTableSource.Local => "本地补充表",
        NeoTableSource.Remote => "远端表缓存",
        NeoTableSource.Builtin => "内置表",
        _ => "通用回退表",
    };

    public bool IsVerified => !Generic && Verified;

    public string BootText => BootMode == "neo"
        ? "已是 Neo 启动体"
        : "启动体适配（" + BootPattern + "）";
}

/// <summary>注入执行结果。</summary>
public sealed class NeoInstallResult
{
    public string HtmlPath { get; init; } = string.Empty;
    public string OriginalPath { get; init; } = string.Empty;
    public string ManifestPath { get; init; } = string.Empty;
    public long OutputSize { get; init; }
    public long DurationMs { get; init; }
    public NeoManifest Manifest { get; init; } = new();
    public List<string> Warnings { get; init; } = new();
}

/// <summary>
/// 注入编排：Plan 只读不写盘，Execute 走 .orig → 临时文件 → 校验 → 原子替换 → manifest。
/// 任何失败都保证原文件字节不变。
/// </summary>
public static class NeoInstallService
{
    public const string OrigSuffix = ".orig";
    public const long MaxFileBytes = 80L * 1024 * 1024;
    public const string ToolVersion = "1.0.0";

    /// <summary>版本目录里的游戏 HTML；缺失时退到第一个 *.html。</summary>
    public static string ResolveHtml(VersionInfo version)
    {
        if (!string.IsNullOrWhiteSpace(version.HtmlPath) && File.Exists(version.HtmlPath)) return version.HtmlPath;

        var standard = Path.Combine(version.FullPath, Paths.HtmlName);
        if (File.Exists(standard)) return standard;

        try
        {
            return Directory.GetFiles(version.FullPath, "*.html").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>界面用的轻量状态探测。</summary>
    public static NeoVersionStatus GetStatus(VersionInfo version)
    {
        var html = ResolveHtml(version);
        var running = ServerManager.IsRunning(version.Folder);
        var manifest = NeoManifestStore.Load(version.FullPath);
        var orig = html.Length > 0 && File.Exists(html + OrigSuffix);

        if (html.Length == 0)
            return new NeoVersionStatus { IsRunning = running, HasManifest = manifest != null, HasOriginal = orig };

        var kind = NeoLoaderKind.None;
        var loaderVersion = string.Empty;
        try
        {
            var bytes = File.ReadAllBytes(html);
            var text = NeoHtmlDetector.ReadText(bytes, out _);
            kind = NeoHtmlDetector.DetectLoaderKind(text, out loaderVersion);
        }
        catch
        {
            // 读不到就当作未知，按钮仍可用，Plan 阶段会给出具体错误
        }

        if (kind == NeoLoaderKind.None && HasExternalLoaderFiles(version.FullPath))
            kind = NeoLoaderKind.Legacy;

        return new NeoVersionStatus
        {
            HtmlPath = html,
            IsRunning = running,
            LoaderKind = kind,
            LoaderNeoVersion = loaderVersion,
            HasManifest = manifest != null,
            // 只保留仍有意义的备份：已注入（可回退）或清单还在；早期还原残留的 .orig 不再显示恢复入口
            HasOriginal = orig && (manifest != null || kind == NeoLoaderKind.Neo),
        };
    }

    /// <summary>dry-run：完整跑一遍内存流程，返回可展示的预览，不写任何文件。</summary>
    public static NeoInstallPlan Plan(VersionInfo version, bool isolateStorage, Action<string>? log = null)
    {
        var stopwatch = Stopwatch.StartNew();
        var result = Transform(version, isolateStorage, log);

        var plan = new NeoInstallPlan
        {
            Folder = version.Folder,
            HtmlPath = result.HtmlPath,
            BaseSize = result.BaseSize,
            BaseSha256 = result.BaseSha256,
            GameVersion = result.Html.GameVersion,
            VersionName = result.Html.VersionName,
            EngineVersion = result.Html.EngineVersion,
            TableSource = result.Table.Source,
            TablePath = result.Table.Path,
            Verified = result.Table.Verified,
            Generic = result.Table.Generic,
            BootMode = result.BootMode,
            BootPattern = result.BootPattern,
            I10nMode = result.I10nMode,
            Patches = result.Patches,
            PackCount = result.Pack?.Count ?? 0,
            PackFiles = result.Pack?.Files ?? new List<string>(),
            IsolateStorage = isolateStorage,
            StorageNamespace = result.Storage?.Namespace ?? string.Empty,
            LoaderNeoVersion = result.LoaderNeoVersion,
            LoaderInternalVersion = result.LoaderInternalVersion,
            AnchorStrategy = result.AnchorStrategy,
            AnchorOffset = result.AnchorIndex,
            OutputSize = result.OutputSize,
            Checks = result.Verify,
            Warnings = result.Warnings,
        };

        Log(log, $"[neo] 预览 {version.Folder}：表={plan.TableSourceText}" +
                  $"{(plan.Generic ? "（通用回退）" : "")}，启动体={plan.BootText}，" +
                  $"补丁 {plan.Patches.Count} 条，pack {plan.PackCount} 个，输出 {plan.OutputSize / 1024} KB，" +
                  $"耗时 {stopwatch.ElapsedMilliseconds} ms");

        return plan;
    }

    /// <summary>执行注入。失败时原文件字节不变。</summary>
    public static NeoInstallResult Execute(VersionInfo version, bool isolateStorage, Action<string>? log = null,
        WorkProgress? progress = null)
    {
        var stopwatch = Stopwatch.StartNew();
        var versionDir = version.FullPath;
        progress?.Stage("正在生成注入内容", 0, 0, 0.12);
        var result = Transform(version, isolateStorage, log);

        if (!result.Verify.Ok)
        {
            Log(log, "[neo] 校验未通过：" + result.Verify.FailedText);
            throw new NeoException(NeoErrorCode.VerifyFailed, result.Verify.FailedText);
        }

        var html = result.HtmlPath;
        var orig = html + OrigSuffix;
        var tmp = html + ".tmp";
        string outputSha;

        try
        {
            if (!File.Exists(orig))
            {
                File.Copy(html, orig, overwrite: false);
                Log(log, "[neo] 已保留原始文件：" + Path.GetFileName(orig));
            }

            var bytes = BuildOutputBytes(result.OutputText, result.HasBom);
            progress?.Stage("正在写入 HTML", bytes.LongLength, 0.2, 0.7);
            using (var output = File.Create(tmp))
            {
                const int writeChunk = 1 << 20;
                for (var offset = 0; offset < bytes.Length; offset += writeChunk)
                {
                    var count = Math.Min(writeChunk, bytes.Length - offset);
                    output.Write(bytes, offset, count);
                    progress?.Advance(count);
                }
            }

            // 落盘后再自检一次长度，避免写入过程被截断
            var written = new FileInfo(tmp).Length;
            if (written != bytes.LongLength)
                throw new NeoException(NeoErrorCode.WriteFailed, $"临时文件长度 {written} 与预期 {bytes.LongLength} 不一致");

            ReplaceFile(tmp, html);

            progress?.Stage("正在计算校验值", bytes.LongLength, 0.92, 0.08);
            using var sha = System.Security.Cryptography.SHA256.Create();
            const int hashChunk = 1 << 20;
            for (var offset = 0; offset < bytes.Length; offset += hashChunk)
            {
                var count = Math.Min(hashChunk, bytes.Length - offset);
                sha.TransformBlock(bytes, offset, count, null, 0);
                progress?.Advance(count);
            }
            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            outputSha = Convert.ToHexString(sha.Hash!).ToLowerInvariant();
        }
        catch (NeoException)
        {
            TryDelete(tmp);
            throw;
        }
        catch (Exception ex)
        {
            TryDelete(tmp);
            LogService.Error("注入写盘失败", ex);
            throw new NeoException(NeoErrorCode.WriteFailed, ex.Message, ex);
        }

        var manifest = BuildManifest(result, outputSha, html);

        try
        {
            NeoManifestStore.Save(versionDir, manifest);
        }
        catch (Exception ex)
        {
            LogService.Error("写入 neo-install.manifest.json 失败", ex);
            Log(log, "[neo] 清单写入失败：" + ex.Message);
        }

        try
        {
            ModService.EnsureModList(versionDir);
        }
        catch (Exception ex)
        {
            LogService.Warn("重建 modList 失败：" + ex.Message);
        }

        // 页面已换成新内容，版本缓存按 HTML 的 mtime 自然失效，这里主动刷一次更稳妥
        try { VersionService.DetectGameVersionFromHtml(versionDir, html); } catch { }

        var done = new NeoInstallResult
        {
            HtmlPath = html,
            OriginalPath = orig,
            ManifestPath = NeoManifestStore.PathFor(versionDir),
            OutputSize = new FileInfo(html).Length,
            DurationMs = stopwatch.ElapsedMilliseconds,
            Manifest = manifest,
            Warnings = result.Warnings,
        };

        Log(log, $"[neo] 注入完成 {version.Folder}：{done.OutputSize / 1024} KB，耗时 {done.DurationMs} ms，清单 {Path.GetFileName(done.ManifestPath)}");
        return done;
    }

    /// <summary>从 .orig 恢复原版，并删除清单。</summary>
    public static void Restore(VersionInfo version, Action<string>? log = null, WorkProgress? progress = null)
    {
        var html = ResolveHtml(version);
        if (html.Length == 0) throw new NeoException(NeoErrorCode.NoHtml);

        if (ServerManager.IsRunning(version.Folder)) throw new NeoException(NeoErrorCode.Busy);

        var orig = html + OrigSuffix;
        if (!File.Exists(orig)) throw new NeoException(NeoErrorCode.RestoreMissing);

        var tmp = html + ".restore.tmp";
        progress?.Stage("正在恢复原版 HTML", 0, 0.05, 0.85);
        try
        {
            File.Copy(orig, tmp, overwrite: true);
            ReplaceFile(tmp, html);
            progress?.Report(0.95, "正在校验恢复结果");
        }
        catch (Exception ex)
        {
            TryDelete(tmp);
            throw new NeoException(NeoErrorCode.WriteFailed, ex.Message, ex);
        }

        try { NeoManifestStore.Delete(version.FullPath); } catch { }
        TryDelete(orig);
        try { VersionService.DetectGameVersionFromHtml(version.FullPath, html); } catch { }

        Log(log, "[neo] 已恢复原版并清理备份：" + Path.GetFileName(html));
    }

    /// <summary>版本目录里是否存在外置加载器脚本（只看根目录与一级子目录，避免扫整棵树）。</summary>
    private static bool HasExternalLoaderFiles(string versionDir)
    {
        try
        {
            if (Directory.EnumerateFiles(versionDir, "*modloader*.js").Any()) return true;
            foreach (var dir in Directory.GetDirectories(versionDir).Take(16))
            {
                if (Directory.EnumerateFiles(dir, "*modloader*.js").Any()) return true;
            }
        }
        catch
        {
            // 目录不可读时按没有处理
        }

        return false;
    }

    // ---------- 内部 ----------

    private sealed class TransformResult
    {
        public string HtmlPath = string.Empty;
        public long BaseSize;
        public string BaseSha256 = string.Empty;
        public bool HasBom;
        public NeoHtmlInfo Html = new();
        public NeoTableEntry Table = new();
        public string OutputText = string.Empty;
        public long OutputSize;
        public int AnchorIndex;
        public string AnchorStrategy = string.Empty;
        public string BootMode = string.Empty;
        public string BootPattern = string.Empty;
        public string I10nMode = string.Empty;
        public int I10nOffset = -1;
        public long BodyDelta;
        public string EngineBeforeSha = string.Empty;
        public string EngineAfterSha = string.Empty;
        public List<NeoPatchReport> Patches = new();
        public NeoPackBuild? Pack;
        public NeoStorageBuild? Storage;
        public string LoaderTag = string.Empty;
        public string LoaderNeoVersion = string.Empty;
        public string LoaderInternalVersion = string.Empty;
        public NeoVerifyResult Verify = new();
        public List<string> Warnings = new();
    }

    private static TransformResult Transform(VersionInfo version, bool isolateStorage, Action<string>? log)
    {
        if (ServerManager.IsRunning(version.Folder)) throw new NeoException(NeoErrorCode.Busy);

        var html = ResolveHtml(version);
        if (html.Length == 0) throw new NeoException(NeoErrorCode.NoHtml);

        var size = new FileInfo(html).Length;
        if (size > MaxFileBytes) throw new NeoException(NeoErrorCode.FileTooLarge, $"{size / 1024 / 1024} MB");

        var bytes = File.ReadAllBytes(html);
        var text = NeoHtmlDetector.ReadText(bytes, out var hasBom);
        var htmlInfo = NeoHtmlDetector.Detect(text, html);

        var kind = htmlInfo.LoaderKind;
        if (kind == NeoLoaderKind.None && HasExternalLoaderFiles(version.FullPath))
            kind = NeoLoaderKind.Legacy;

        // 已有任何加载器（Neo 或旧式）都不做二次注入，避免两套加载链打架
        if (kind != NeoLoaderKind.None) throw new NeoException(NeoErrorCode.AlreadyLoader);
        if (htmlInfo.GameVersion.Length == 0) throw new NeoException(NeoErrorCode.VersionUnknown);

        var table = NeoTableStore.Load(htmlInfo.GameVersion)
                    ?? throw new NeoException(NeoErrorCode.VersionUnknown, "没有可用的版本表");

        var result = new TransformResult
        {
            HtmlPath = html,
            BaseSize = bytes.LongLength,
            BaseSha256 = NeoInjector.Sha256(bytes),
            HasBom = hasBom,
            Html = htmlInfo,
            Table = table,
        };

        if (table.Generic)
            result.Warnings.Add("该版本未收录适配规则，使用的是通用规则，可能启动失败。");
        else if (table.Spec.GameVersion.EndsWith(".*", StringComparison.Ordinal))
            result.Warnings.Add("该版本没有逐版本适配表，使用的是「" +
                                table.Spec.GameVersion.Replace(".*", ".x") + "」系列规则，尚未逐版本验证。");

        // 1. 启动体适配
        var output = IntegrateEngine(text, table.Spec, result);

        // 2. i10n
        if (!NeoHtmlDetector.HasI10n(output))
        {
            var payload = NeoAssets.TryReadText(NeoAssets.I10nResource);
            var loc = NeoHtmlDetector.LocateScriptById(output, "script-sugarcube");
            output = NeoInjector.InsertI10n(output, payload);
            result.I10nMode = "injected";
            result.I10nOffset = loc?.Open ?? -1;
        }
        else
        {
            result.I10nMode = "present";
        }

        // 3. 文本补丁
        output = NeoPatcher.Apply(output, table.Spec.Patches, result.Patches);
        foreach (var patch in result.Patches)
        {
            if (patch.Status is NeoPatchStatus.Missing or NeoPatchStatus.Ambiguous)
                result.Warnings.Add("可选补丁未生效：" + patch.Id + "（" + patch.StatusText + "）");
        }

        // 4. UI mod 包（页面已自带列表时不再重复写入）
        if (NeoHtmlDetector.LocatePack(output) == null)
        {
            result.Pack = NeoInjector.BuildPack(NeoAssets.PackFiles, warn =>
            {
                result.Warnings.Add(warn);
                LogService.Warn("注入：" + warn);
            });
        }
        else
        {
            result.Warnings.Add("该版本页面里已有内置模组列表，本次未写入内置 UI 包。");
        }

        // 5. 存储命名空间
        result.Storage = isolateStorage
            ? NeoInjector.BuildStorage(htmlInfo.GameVersion, NeoInjectorVersionNeo())
            : null;

        // 6. 加载器
        var bundle = NeoAssets.TryReadText(NeoAssets.LoaderResource);
        result.LoaderTag = NeoInjector.BuildLoaderTag(bundle);
        (result.LoaderNeoVersion, result.LoaderInternalVersion) = NeoHtmlDetector.ReadLoaderVersion(bundle ?? string.Empty);

        // 7. 锚点与拼接
        var anchor = NeoHtmlDetector.LocateAnchor(output)
                     ?? throw new NeoException(NeoErrorCode.AnchorMissing);
        result.AnchorIndex = anchor.Index;
        result.AnchorStrategy = anchor.Strategy;

        result.OutputText = NeoInjector.Compose(output, result.AnchorIndex, result.Storage, result.Pack, result.LoaderTag);
        result.OutputSize = Encoding.UTF8.GetByteCount(result.OutputText) + (hasBom ? 3 : 0);

        // 8. 自检
        result.Verify = NeoVerifier.Verify(
            output,
            result.OutputText,
            result.AnchorIndex,
            result.OutputText.Length - output.Length,
            htmlInfo.GameVersion,
            isolateStorage,
            result.Pack?.Count ?? 0);

        return result;
    }

    private static string IntegrateEngine(string text, NeoVersionSpec spec, TransformResult result)
    {
        var loc = NeoHtmlDetector.LocateScriptById(text, "script-sugarcube");
        if (loc == null)
        {
            if (spec.Integrate != null) throw new NeoException(NeoErrorCode.EngineMissing);
            result.BootMode = "absent";
            return text;
        }

        var beforeBody = loc.Body;
        result.EngineBeforeSha = NeoInjector.Sha256(beforeBody);

        if (NeoBootAdapter.HasMainStart(beforeBody))
        {
            result.BootMode = "neo";
            result.EngineAfterSha = result.EngineBeforeSha;
            return text;
        }

        if (spec.Integrate == null || string.Equals(spec.Integrate.Mode, "none", StringComparison.OrdinalIgnoreCase))
            throw new NeoException(NeoErrorCode.EngineUnsupported);

        var refactored = NeoBootAdapter.TryRefactor(beforeBody, spec.Integrate.Patterns)
                         ?? throw new NeoException(NeoErrorCode.EngineUnsupported,
                             "tried: " + string.Join(", ", spec.Integrate.Patterns));

        result.BootMode = "refactored";
        result.BootPattern = refactored.Pattern;
        result.EngineAfterSha = NeoInjector.Sha256(refactored.Body);
        result.BodyDelta = refactored.Body.Length - beforeBody.Length;

        return text[..(loc.Gt + 1)] + refactored.Body + text[loc.Close..];
    }

    private static string NeoInjectorVersionNeo() => NeoAssets.ReadLoaderVersion().Neo;

    private static byte[] BuildOutputBytes(string text, bool hasBom)
    {
        var body = Encoding.UTF8.GetBytes(text);
        if (!hasBom) return body;

        var bytes = new byte[body.Length + 3];
        bytes[0] = 0xEF;
        bytes[1] = 0xBB;
        bytes[2] = 0xBF;
        Buffer.BlockCopy(body, 0, bytes, 3, body.Length);
        return bytes;
    }

    private static void ReplaceFile(string temp, string target)
    {
        try
        {
            File.Replace(temp, target, null);
        }
        catch (PlatformNotSupportedException)
        {
            File.Move(temp, target, overwrite: true);
        }
        catch (IOException)
        {
            File.Move(temp, target, overwrite: true);
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static NeoManifest BuildManifest(TransformResult result, string outputSha, string html)
    {
        var spec = result.Table.Spec;
        var loaderSize = NeoAssets.TryReadBytes(NeoAssets.LoaderResource)?.LongLength ?? 0;
        var i10nBytes = NeoAssets.TryReadBytes(NeoAssets.I10nResource);

        return new NeoManifest
        {
            Schema = "neo-install/1",
            GeneratedAt = DateTimeOffset.Now.ToString("o"),
            Tool = new NeoManifestTool { Name = "DoLLauncher", Version = BuildInfo.Tag + "/" + ToolVersion },
            Base = new NeoManifestBase
            {
                File = Path.GetFileName(html),
                Sha256 = result.BaseSha256,
                Size = result.BaseSize,
                GameVersion = result.Html.GameVersion,
                VersionName = result.Html.VersionName,
                EngineVersion = result.Html.EngineVersion,
            },
            VersionSpec = new NeoManifestSpec
            {
                File = result.Table.Path,
                Verified = result.Table.Verified,
                Generic = result.Table.Generic,
                EngineVersion = spec.EngineVersion,
                Patches = NeoPatcher.ToWire(result.Patches),
                Integrate = new NeoManifestIntegrate
                {
                    Mode = result.BootMode,
                    Pattern = result.BootPattern,
                    I10n = result.I10nMode,
                },
            },
            Engine = new NeoManifestEngine
            {
                Mode = result.BootMode,
                Pattern = result.BootPattern,
                I10n = result.I10nMode,
                BeforeSha = result.EngineBeforeSha,
                AfterSha = result.EngineAfterSha,
                BodyDelta = (int)result.BodyDelta,
                I10nOffset = result.I10nOffset,
            },
            I10n = new NeoManifestI10n
            {
                Sha256 = i10nBytes == null ? string.Empty : NeoInjector.Sha256(i10nBytes),
                Size = i10nBytes?.Length ?? 0,
                Present = NeoHtmlDetector.HasI10n(result.OutputText),
            },
            Storage = new NeoManifestStorage
            {
                Mode = result.Storage != null ? "isolated" : "shared",
                Namespace = result.Storage?.Namespace ?? string.Empty,
            },
            Pack = new NeoManifestPack
            {
                Mode = result.Pack != null ? "injected" : "none",
                Count = result.Pack?.Count ?? 0,
                Sha256 = result.Pack?.Sha256 ?? string.Empty,
                Files = result.Pack?.Files ?? new List<string>(),
            },
            Loader = new NeoManifestLoader
            {
                Sha256 = NeoInjector.Sha256(NeoAssets.TryReadBytes(NeoAssets.LoaderResource) ?? Array.Empty<byte>()),
                Size = (int)loaderSize,
                Version = new NeoManifestLoaderVersion
                {
                    Neo = result.LoaderNeoVersion,
                    Internal = result.LoaderInternalVersion,
                },
            },
            Anchor = new NeoManifestAnchor
            {
                Strategy = result.AnchorStrategy,
                Offset = result.AnchorIndex,
                Warning = result.AnchorStrategy == "head-fallback",
            },
            Output = new NeoManifestOutput
            {
                File = Path.GetFileName(html),
                Sha256 = outputSha,
                Size = new FileInfo(html).Length,
            },
            Checks = new Dictionary<string, bool>(result.Verify.Checks),
        };
    }

    private static void Log(Action<string>? log, string message)
    {
        LogService.Append(message);
        log?.Invoke(message);
    }
}
