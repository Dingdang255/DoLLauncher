using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using DoLLauncher.Core.Data;
using DoLLauncher.Core.Import;
using DoLLauncher.Core.Versions;
using DoLLauncher.Models;

namespace DoLLauncher.Services;

/// <summary>扫描 versions 目录，维护「版本 ↔ 端口」映射，并提供游戏版本号识别。</summary>
public static class VersionService
{
    /// <summary>旧的 file:// 直开数据在启动器里的伪版本标识。</summary>
    public const string LegacyFileFolder = "__legacy_file__";

    private static readonly Dictionary<string, (DateTime WriteTime, string? Version)> VersionCache = new();

    public static List<VersionInfo> Scan()
    {
        var cfg = AppConfig.Load();
        var list = new List<VersionInfo>();

        CleanupTrashOnce();

        var dirs = Directory.Exists(Paths.VersionsDir)
            ? Directory.GetDirectories(Paths.VersionsDir).ToList()
            : new List<string>();
        // .trash-* 是等待后台删除的目录，不能当成版本列出来
        dirs.RemoveAll(d => Path.GetFileName(d).StartsWith('.'));

        var changed = false;

        var candidates = new List<(string Dir, string Html, string Folder, string? Version)>();
        foreach (var dir in dirs)
        {
            var html = FindHtml(dir);
            if (html == null) continue;
            var folder = Path.GetFileName(dir);
            candidates.Add((dir, html, folder, DetectGameVersion(dir, folder)));
        }

        // 游戏版本号从大到小
        candidates.Sort((a, b) =>
        {
            var cmp = VersionUtil.Compare(b.Version ?? "0", a.Version ?? "0");
            return cmp != 0 ? cmp : string.Compare(b.Folder, a.Folder, StringComparison.OrdinalIgnoreCase);
        });

        foreach (var candidate in candidates)
        {
            var entry = AppConfig.GetOrAdd(cfg, candidate.Folder);
            if (entry.Port <= 0)
            {
                entry.Port = AppConfig.AllocatePort(cfg.Versions);
                changed = true;
            }
            entry.Mode = "http";

            list.Add(new VersionInfo
            {
                Folder = candidate.Folder,
                FullPath = candidate.Dir,
                HtmlPath = candidate.Html,
                Mode = "http",
                Port = entry.Port,
                GameVersion = candidate.Version,
                DisplayName = Prettify(candidate.Folder, candidate.Version),
            });
        }

        // 端口必须唯一：历史配置或手工改端口会让两个版本共用同一端口，
        // 而同一端口等于同一浏览器 origin，切换版本时会互相清空浏览器数据。
        // 冲突时优先保留端口归属记录里的版本，其余重新分配。
        foreach (var group in cfg.Versions.Where(v => v.Port > 0).GroupBy(v => v.Port).Where(g => g.Count() > 1))
        {
            var owner = IdbMirrorStore.ReadPortOwner(group.Key);
            var keep = group.FirstOrDefault(v =>
                           string.Equals(v.Folder, owner, StringComparison.OrdinalIgnoreCase))
                       ?? group.First();

            foreach (var entry in group.Where(v => !ReferenceEquals(v, keep)))
            {
                var oldPort = entry.Port;
                entry.Port = AppConfig.AllocatePort(cfg.Versions, entry.Folder);
                changed = true;
                foreach (var info in list.Where(v => v.Folder == entry.Folder))
                {
                    info.Port = entry.Port;
                }
                Log($"端口冲突已修正：{entry.Folder} 从 {oldPort} 改为 {entry.Port}");
            }
        }

        // 旧的 file:// 数据条目：共享浏览器 origin，单独列出以便管理
        if (list.Count > 0)
        {
            var chosen = list.FirstOrDefault(v => v.Folder == cfg.General.LegacyFolder) ?? list[0];
            list.Add(new VersionInfo
            {
                Folder = LegacyFileFolder,
                FullPath = string.Empty,
                HtmlPath = chosen.HtmlPath,
                Mode = "file",
                Port = 0,
                GameVersion = chosen.GameVersion,
                DisplayName = "旧版 file:// 数据",
            });
        }

        // 清理配置里已经不存在的目录
        var alive = list.Where(v => v.Mode == "http").Select(v => v.Folder).ToHashSet();
        var before = cfg.Versions.Count;
        cfg.Versions.RemoveAll(v => !alive.Contains(v.Folder));
        if (cfg.Versions.Count != before) changed = true;

        if (changed) AppConfig.Save(cfg);
        return list;
    }

    public static void RemoveEntry(string folder)
    {
        var cfg = AppConfig.Load();
        cfg.Versions.RemoveAll(v => v.Folder == folder);
        AppConfig.Save(cfg);
    }

    private static int _trashCleanupDone;

    /// <summary>
    /// 删除版本目录：先把目录改名成 <c>.trash-*</c>（同一卷上是瞬时操作）让界面立刻返回，
    /// 真正的递归删除交给后台线程，避免几百 MB 的小文件删除把界面卡住。
    /// 改名失败（被占用 / 跨卷）时退回后台直接删除。
    /// </summary>
    public static void DeleteVersionDirectory(string folderPath, Action<string>? log = null,
        WorkProgress? progress = null)
    {
        var parent = Path.GetDirectoryName(folderPath);
        if (string.IsNullOrEmpty(parent) || !Directory.Exists(folderPath))
        {
            progress?.Report(1, "正在删除版本文件");
            return;
        }

        var trash = Path.Combine(parent, $".trash-{DateTime.Now:HHmmss}-{Path.GetFileName(folderPath)}");

        // 网页可能还在读 HTML、杀毒/索引也可能短暂占用，改名失败先重试几次再退回直接删除
        Exception? lastError = null;
        for (var attempt = 0; attempt < 6; attempt++)
        {
            try
            {
                Directory.Move(folderPath, trash);
                lastError = null;
                break;
            }
            catch (Exception ex)
            {
                lastError = ex;
                if (attempt < 5) Thread.Sleep(150);
            }
        }

        if (lastError != null)
        {
            log?.Invoke($"目录改名失败，改为直接删除：{lastError.Message}");
            if (progress == null) Task.Run(() => TryDeleteTree(folderPath, log));
            else DeleteTreeWithProgress(folderPath, log, progress);
            return;
        }

        if (progress == null) Task.Run(() => TryDeleteTree(trash, log));
        else DeleteTreeWithProgress(trash, log, progress);
    }

    /// <summary>逐文件删除并回报进度；Android 上删除上万个文件很慢，需要可见进度。</summary>
    private static void DeleteTreeWithProgress(string path, Action<string>? log, WorkProgress progress)
    {
        var files = new List<string>();
        try
        {
            files = Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).ToList();
        }
        catch (Exception ex)
        {
            log?.Invoke($"枚举待删除文件失败：{ex.Message}");
        }

        progress.Stage("正在删除版本文件", files.Count, 0, 0.95);
        foreach (var file in files)
        {
            progress.Advance();
            try
            {
                File.Delete(file);
            }
            catch
            {
                // 只读属性或被短暂占用：清掉只读再试一次，仍失败留给最后统一清理。
                try
                {
                    var attrs = File.GetAttributes(file);
                    if ((attrs & FileAttributes.ReadOnly) != 0)
                        File.SetAttributes(file, attrs & ~FileAttributes.ReadOnly);
                    File.Delete(file);
                }
                catch
                {
                }
            }
        }

        progress.Report(0.97, "正在清理版本目录");
        var error = TryDeleteDirectory(path, 3);
        if (error != null) log?.Invoke($"清理目录失败（下次启动会重试）：{error}");
        progress.Report(1, "正在清理版本目录");
    }

    private static void TryDeleteTree(string path, Action<string>? log)
    {
        var error = TryDeleteDirectory(path, 3);
        if (error != null) log?.Invoke($"清理目录失败（下次启动会重试）：{error}");
    }

    /// <summary>递归删除，失败时清掉只读属性并重试；成功返回 null，失败返回最后一次错误。</summary>
    private static string? TryDeleteDirectory(string path, int attempts)
    {
        string? error = null;
        for (var i = 0; i < attempts; i++)
        {
            try
            {
                Directory.Delete(path, recursive: true);
                return null;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                ClearReadOnly(path);
                if (i < attempts - 1) Thread.Sleep(200);
            }
        }

        return error;
    }

    /// <summary>把目录树里的只读属性清掉；都失败也不影响后续重试。</summary>
    private static void ClearReadOnly(string path)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                try
                {
                    var attrs = File.GetAttributes(file);
                    if ((attrs & FileAttributes.ReadOnly) != 0)
                        File.SetAttributes(file, attrs & ~FileAttributes.ReadOnly);
                }
                catch
                {
                }
            }

            foreach (var dir in Directory.EnumerateDirectories(path, "*", SearchOption.AllDirectories))
            {
                try
                {
                    var attrs = File.GetAttributes(dir);
                    if ((attrs & FileAttributes.ReadOnly) != 0)
                        File.SetAttributes(dir, attrs & ~FileAttributes.ReadOnly);
                }
                catch
                {
                }
            }
        }
        catch
        {
        }
    }

    /// <summary>清一次上次没删完的 <c>.trash-*</c> 目录；由 <see cref="Scan"/> 在启动后触发一次。</summary>
    private static void CleanupTrashOnce()
    {
        if (Interlocked.Exchange(ref _trashCleanupDone, 1) == 1) return;
        Task.Run(() =>
        {
            try
            {
                if (!Directory.Exists(Paths.VersionsDir)) return;
                foreach (var dir in Directory.GetDirectories(Paths.VersionsDir, ".trash-*"))
                    TryDeleteTree(dir, null);
            }
            catch
            {
                // 清理失败不影响启动
            }
        });
    }

    public static void UpdatePort(string folder, int port)
    {
        var cfg = AppConfig.Load();
        var entry = AppConfig.GetOrAdd(cfg, folder);
        entry.Port = port;
        AppConfig.Save(cfg);
    }

    public static string? FindHtml(string versionDir)
    {
        var standard = Path.Combine(versionDir, Paths.HtmlName);
        if (File.Exists(standard)) return standard;

        var htmls = Directory.GetFiles(versionDir, "*.html")
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (htmls.Count == 0) return null;

        return htmls.FirstOrDefault(IsGameHtmlName) ?? htmls[0];
    }

    /// <summary>
    /// 文件名是否是游戏本体：<c>Degrees of Lewdity.html</c>，或 <c>Degrees of Lewdity &lt;版本号&gt;.html</c>。
    /// 版本号只允许数字与点，分隔用空格 / 连字符 / 下划线，避免把 readme、攻略页误判成本体。
    /// </summary>
    public static bool IsGameHtmlName(string path)
    {
        var name = (Path.GetFileNameWithoutExtension(path) ?? string.Empty).Trim();
        const string prefix = "Degrees of Lewdity";
        if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;

        var rest = name[prefix.Length..].Trim();
        if (rest.Length == 0) return true;

        return rest.All(c => char.IsDigit(c) || c == '.' || c == ' ' || c == '-' || c == '_');
    }

    /// <summary>优先从目录名取版本号；目录名不含版本时扫描 HTML 内的 version: "x.y.z"。</summary>
    public static string? DetectGameVersion(string versionDir, string? folderName = null)
    {
        var folder = folderName ?? Path.GetFileName(versionDir);
        // Neo 目录名里是加载器版本（如 Neo-1.0.4），真实游戏版本只写在 HTML 里。
        // 扫描 60MB+ 的 HTML 很慢，所以识别一次后缓存到版本目录的小文件里。
        if (IsNeoFolder(folder))
        {
            var html = FindHtml(versionDir);
            if (html == null) return null;
            return DetectGameVersionFromHtml(versionDir, html);
        }

        var fromFolder = VersionUtil.FromFolderName(folder);
        if (fromFolder != null) return fromFolder;

        var standardHtml = FindHtml(versionDir);
        if (standardHtml == null) return null;

        try
        {
            var info = new FileInfo(standardHtml);
            var cached = VersionCache.GetValueOrDefault(standardHtml);
            if (cached.WriteTime == info.LastWriteTimeUtc) return cached.Version;

            var version = ScanHtmlVersion(standardHtml);
            VersionCache[standardHtml] = (info.LastWriteTimeUtc, version);
            return version;
        }
        catch
        {
            return null;
        }
    }

    private const string NeoVersionCacheFile = ".dol-gameversion";

    /// <summary>扫描 HTML 里的游戏版本并缓存到版本目录；HTML 改动后缓存自动失效。</summary>
    public static string? DetectGameVersionFromHtml(string versionDir, string htmlPath)
    {
        try
        {
            var stamp = new FileInfo(htmlPath).LastWriteTimeUtc.Ticks.ToString();
            var cacheFile = Path.Combine(versionDir, NeoVersionCacheFile);
            if (File.Exists(cacheFile))
            {
                var parts = File.ReadAllText(cacheFile).Split('|');
                if (parts.Length == 2 && parts[1] == stamp && parts[0].Length > 0) return parts[0];
            }

            var version = ScanHtmlVersion(htmlPath);
            if (version != null) File.WriteAllText(cacheFile, version + "|" + stamp);
            return version;
        }
        catch
        {
            return null;
        }
    }

    private static readonly Regex VersionRegex =
        new(@"version\s*:\s*""([0-9]+\.[0-9]+\.[0-9]+(?:\.[0-9]+)?)""", RegexOptions.Compiled);

    /// <summary>扫描 HTML 内的 version: "x.y.z"；Neo 单 HTML 安装时用来确定游戏版本。</summary>
    public static string? ScanHtmlVersion(string html)
    {
        using var stream = new FileStream(html, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var read = 0L;
        while (read < 40L * 1024 * 1024)
        {
            var line = reader.ReadLine();
            if (line == null) break;
            read += line.Length + 1;
            var m = VersionRegex.Match(line);
            if (m.Success) return m.Groups[1].Value;
        }
        return null;
    }

    public static string Prettify(string folder, string? gameVersion)
    {
        if (LyraPackName.TryParse(folder, out var lyra))
        {
            var game = string.IsNullOrEmpty(lyra.GameVersion) ? gameVersion : lyra.GameVersion;
            return string.IsNullOrEmpty(game)
                ? $"Lyra {lyra.ComboLabel} ({lyra.ChsVersion})"
                : $"DoL {game} · Lyra {lyra.ComboLabel} ({lyra.ChsVersion})";
        }

        var neo = Regex.Match(folder, @"^Neo-(.+)$", RegexOptions.IgnoreCase);
        if (neo.Success)
        {
            var loader = neo.Groups[1].Value;
            return gameVersion != null ? $"DoL {gameVersion} · Neo {loader}" : $"ModLoader Neo {loader}";
        }

        var m = Regex.Match(folder, @"^([0-9]+\.[0-9]+\.[0-9]+(?:\.[0-9]+)?)-v([0-9]+\.[0-9]+(?:\.[0-9]+)?)");
        if (m.Success) return $"DoL {m.Groups[1].Value} · ModLoader {m.Groups[2].Value}";
        if (gameVersion != null) return $"DoL {gameVersion}";
        return folder;
    }

    private static bool IsNeoFolder(string folder) =>
        folder.StartsWith("Neo-", StringComparison.OrdinalIgnoreCase);

    private static void Log(string message)
    {
        try { LogService.Append("[版本] " + message); } catch { }
    }
}
