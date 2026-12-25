using DoLLauncher.Core.Import;
using DoLLauncher.Models;
using DoLLauncher.Maui.Controls;
using DoLLauncher.Maui.Platform;
using DoLLauncher.Platform;
using DoLLauncher.Services;
using DoLLauncher.Services.Neo;
using Microsoft.Maui.ApplicationModel.DataTransfer;

namespace DoLLauncher.Maui;

public partial class VersionDetailPage : ContentPage
{
    private readonly VersionInfo _version;
    private readonly List<ProblemItem> _problems = new();
    private bool _busy;
    private bool _checking;
    private string _runLog = string.Empty;
    private NeoVersionStatus? _neoStatus;

    public VersionDetailPage(VersionInfo version)
    {
        InitializeComponent();
        ModalShield.BlockInput(BusyOverlay);
        ModalShield.BlockInput(ExportOverlay);
        _version = version;
        Title = version.DisplayName;
        NameLabel.Text = version.DisplayName;
        SubLabel.Text = version.Folder;
        PathLabel.Text = version.FullPath;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        // 从游戏页 / 存档助手返回后可能已停服或端口变化，重新取一次状态。
        RefreshStatus();
        _ = CheckProblemsAsync();
        _ = LoadRunLogAsync();
        _ = RefreshNeoAsync();
    }

    /// <summary>读取启动器日志末尾作为「运行记录」预览，完整内容在独立查看界面打开。</summary>
    private async Task LoadRunLogAsync()
    {
        try
        {
            _runLog = await Task.Run(() => ReadTail(LogService.FilePath, 200));
            if (string.IsNullOrWhiteSpace(_runLog))
            {
                RunLogPreview.Text = "暂无运行记录。";
                return;
            }
            // 预览只渲染末尾几行，完整内容在独立界面查看，避免大段文本拖慢详情页。
            var lines = _runLog.Replace("\r\n", "\n").Split('\n');
            RunLogPreview.Text = string.Join("\n", lines.TakeLast(8));
        }
        catch (Exception ex)
        {
            LogService.Error("读取运行记录失败", ex);
            RunLogPreview.Text = "读取运行记录失败：" + ex.Message;
        }
    }

    private async void OnOpenRunLogClicked(object? sender, TappedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_runLog)) await LoadRunLogAsync();
        await TextViewerPage.ShowAsync("运行记录", _runLog, _version.DisplayName);
    }

    /// <summary>读取文件末尾内容，限制行数，避免大日志拖慢界面。</summary>
    private static string ReadTail(string path, int maxLines)
    {
        if (!File.Exists(path)) return string.Empty;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var length = stream.Length;
            if (length == 0) return string.Empty;
            var window = (int)Math.Min(length, 256 * 1024);
            stream.Position = length - window;
            var buffer = new byte[window];
            var read = stream.Read(buffer, 0, window);
            var text = System.Text.Encoding.UTF8.GetString(buffer, 0, read);
            var lines = text.Replace("\r\n", "\n").Split('\n');
            if (window < length && lines.Length > 1) lines = lines[1..];
            if (lines.Length > maxLines) lines = lines[^maxLines..];
            return string.Join("\n", lines).TrimEnd();
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>供关页检测等外部动作刷新「运行中 / 未运行」状态。</summary>
    internal void RefreshStatus()
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(RefreshStatus);
            return;
        }
        var running = ServerManager.IsRunning(_version.Folder);
        var helperOnly = running && ServerManager.IsHelperOnly(_version.Folder);

        GameVersionLabel.Text = string.IsNullOrWhiteSpace(_version.GameVersion) ? "未知" : _version.GameVersion;
        ModeLabel.Text = _version.IsFileMode ? "file（共享 origin）" : "http（本地服务器）";
        PortLabel.Text = _version.Port > 0 ? $"127.0.0.1:{_version.Port}" : "未分配";
        LegacyBadge.IsVisible = !_version.IsFileMode && !VersionAge.FolderSupportsModLoader(_version.Folder);

        StatusLabel.Text = running ? (helperOnly ? "运行中（存档助手）" : "运行中") : "未运行";
        StatusLabel.TextColor = running ? Color.FromArgb("#2E7D32") : Color.FromArgb("#808080");

        // 与 WPF 一致：仅当游戏本体已启动时才显示「打开游戏页面」。
        LaunchButton.Text = running && !helperOnly ? "打开游戏页面" : "启动游戏";
        StopButton.IsEnabled = running && !_busy;
        StopButton.Opacity = running ? 1 : 0.4;
        LaunchButton.IsEnabled = !_busy;
        HelperButton.IsEnabled = !_busy;
        ExportButton.IsEnabled = !_busy;
        IntegrityButton.IsEnabled = !_busy && !_version.IsFileMode;
        DeleteButton.IsEnabled = !_busy;
        NeoInjectButton.IsEnabled = !_busy && _neoStatus?.CanInject == true;
        NeoRestoreButton.IsEnabled = !_busy && _neoStatus?.HasOriginal == true;
    }

    /// <summary>该详情页是否对应指定版本目录。</summary>
    internal bool MatchesFolder(string folder) =>
        string.Equals(_version.Folder, folder, StringComparison.OrdinalIgnoreCase);

    private async Task CheckProblemsAsync()
    {
        if (_checking) return;
        _checking = true;
        try
        {
            var problems = await Task.Run(CollectProblems);
            ApplyProblems(problems);
        }
        catch (Exception ex)
        {
            LogService.Error("检查版本问题失败", ex);
        }
        finally
        {
            _checking = false;
        }
    }

    private void ApplyProblems(List<ProblemItem> problems)
    {
        _problems.Clear();
        _problems.AddRange(problems);

        ProblemButton.Text = problems.Count == 0 ? "未发现问题" : $"可能存在问题 {problems.Count}";
        ProblemButton.IsEnabled = problems.Count > 0 && !_busy;

        if (problems.Count == 0) ProblemPanel.IsVisible = false;
        else if (ProblemPanel.IsVisible) RenderProblems();
    }

    /// <summary>汇总缺前置、版本不匹配（含运行日志）、重复模组，口径与 WPF 一致。</summary>
    private List<ProblemItem> CollectProblems()
    {
        var result = new List<ProblemItem>();
        var mods = ModService.Load(_version.FullPath);
        var cfg = AppConfig.Load();
        var threshold = ProblemService.NormalizeThreshold(cfg.General.VersionGapThreshold);

        // 声明式冲突依赖市场索引；Android 端市场在后续阶段接入，
        // 此处与 WPF「索引尚未加载」时一致，不计入冲突。
        var embeddedNames = mods.Count > 0 && LyraPackService.IsLyraPackName(_version.Folder)
            ? LyraPackService.EmbeddedModNames(_version.FullPath)
            : new List<string>();
        foreach (var missing in ProblemService.MissingDependencies(mods, embeddedNames))
            result.Add(new ProblemItem(missing.Title, missing.Detail));

        var embeddedKeys = embeddedNames
            .Select(ModService.NormalizeModName)
            .Where(k => k.Length > 0)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var mod in mods.Where(m => m.Enabled))
        {
            var key = ModService.NormalizeModName(mod.Name);
            if (key.Length == 0 || !embeddedKeys.Contains(key)) continue;
            result.Add(new ProblemItem("重复加载内置模组",
                $"{mod.Name} 已内置在整合包 HTML 中，磁盘版会重复加载。"));
        }

        var mismatches = ProblemService.VersionMismatches(mods, _version.GameVersion, threshold);
        foreach (var issue in RuntimeIssueScanner.Scan(_version.FullPath, mods, _version.GameVersion))
        {
            // boot.json 已报过的模组不再重复列一条。
            var duplicate = issue.ModFile.Length > 0
                ? mismatches.Any(m => string.Equals(m.ModFile, issue.ModFile, StringComparison.OrdinalIgnoreCase))
                : mismatches.Any(m => m.ModFile.Length == 0 &&
                    string.Equals(m.ModName, issue.ModName, StringComparison.OrdinalIgnoreCase));
            if (!duplicate) mismatches.Add(issue);
        }

        var ignored = new HashSet<string>(
            cfg.Versions.FirstOrDefault(v => v.Folder == _version.Folder)?.IgnoredVersionIssues
                ?? new List<string>(),
            StringComparer.OrdinalIgnoreCase);
        foreach (var issue in mismatches)
        {
            issue.Ignored = ignored.Contains(issue.Key);
            if (!issue.Ignored) result.Add(new ProblemItem(issue.Title, issue.Detail));
        }

        foreach (var duplicate in ProblemService.Duplicates(mods))
            result.Add(new ProblemItem(duplicate.Title, duplicate.Detail));

        return result;
    }

    private void RenderProblems()
    {
        ProblemList.Children.Clear();
        foreach (var item in _problems)
        {
            var detail = new Label
            {
                Text = item.Detail,
                FontSize = 12,
                LineBreakMode = LineBreakMode.CharacterWrap,
            };
            detail.SetAppThemeColor(Label.TextColorProperty,
                Color.FromArgb("#606060"), Color.FromArgb("#B0B0B0"));

            var block = new VerticalStackLayout { Spacing = 2 };
            block.Children.Add(new Label
            {
                Text = item.Title,
                FontSize = 13,
                FontAttributes = FontAttributes.Bold,
                LineBreakMode = LineBreakMode.CharacterWrap,
            });
            block.Children.Add(detail);
            ProblemList.Children.Add(block);
        }
    }

    private async void OnLaunchClicked(object? sender, EventArgs e) => await LaunchAsync();

    /// <summary>启动当前版本（美化包脚本也会调用）。</summary>
    internal async Task LaunchAsync()
    {
        if (_busy) return;
        SetBusy(true, "正在启动…");
        try
        {
            if (!File.Exists(_version.HtmlPath))
            {
                await PlatformServices.Dialogs.WarnAsync("这个版本目录里找不到游戏本体 HTML，无法启动。");
                return;
            }

            // file:// 版本：先说明 Android 端限制，用户仍可尝试（WebView 已放开文件访问）。
            if (_version.IsFileMode)
            {
                LogService.Append($"版本 {_version.Folder} 为 file:// 模式，准备用 WebView 直接打开。");
                if (!await PlatformServices.Dialogs.ConfirmAsync(
                        "这个版本是 file:// 模式（直接打开本地 HTML）。\n\n" +
                        "Android 的 WebView 对本地文件限制较多，部分资源可能无法加载。\n" +
                        "若页面空白，请转为 http 版本（导入 zip 版本包或重新下载）。\n\n仍要尝试打开吗？",
                        "文件模式", "仍然打开"))
                    return;

                // file:// 版本不走本地服务器：直接把本地 HTML 交给 WebView。
                var fileUrl = new Uri(_version.HtmlPath).AbsoluteUri;
                LogService.Append($"file:// 版本直接打开：{fileUrl}");
                await Navigation.PushAsync(new GamePage(_version, fileUrl));
                return;
            }

            // 游戏还在后台运行：直接回到同一个游戏页，进度不丢。
            if (GameSurface.HasSession(_version.Folder) && ServerManager.IsRunning(_version.Folder))
            {
                var running = ServerManager.EnsureStarted(_version);
                await Navigation.PushAsync(new GamePage(_version, running.GameUrl));
                return;
            }

            // 每次启动前重新核对；有问题时由用户决定是否仍然启动。
            var problems = await Task.Run(CollectProblems);
            ApplyProblems(problems);
            if (problems.Count > 0 && !await ConfirmLaunchAsync(problems)) return;

            if (!await ConfirmHeavyModsAsync()) return;

            // 服务器已停但旧画面还在：先销毁，避免复用一个已经断开的页面。
            GameSurface.CloseFor(_version.Folder);

            await TryAutoBackupAsync();

            var server = await Task.Run(() =>
            {
                ModService.Apply(_version.FullPath);
                return ServerManager.EnsureStarted(_version);
            });

            LogService.Append($"已启动 {_version.DisplayName}：{server.GameUrl}");
            LauncherStatusService.Sync();
            RefreshStatus();
            await Navigation.PushAsync(new GamePage(_version, server.GameUrl));
        }
        catch (Exception ex)
        {
            LogService.Error($"启动版本 {_version.Folder} 失败", ex);
            await PlatformServices.Dialogs.ErrorAsync("启动失败：" + ex.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>启动前按间隔补一次自动备份；未到间隔时 Core 会直接跳过。</summary>
    private async Task TryAutoBackupAsync()
    {
        if (!AppConfig.Load().Backup.Enabled) return;
        try
        {
            await Task.Run(() => BackupService.AutoBackup(_version,
                msg => LogService.Append("[自动备份] " + msg)));
        }
        catch (Exception ex)
        {
            // 自动备份失败不影响启动。
            LogService.Error("启动前自动备份失败", ex);
        }
    }

    private static async Task<bool> ConfirmLaunchAsync(List<ProblemItem> problems)
    {
        var lines = problems.Take(5).Select(p => "· " + p.Title);
        var message = $"检测到 {problems.Count} 个可能影响运行的问题：\n\n{string.Join("\n", lines)}";
        if (problems.Count > 5) message += $"\n…另有 {problems.Count - 5} 项";
        message += "\n\n仍要启动吗？";

        return await PlatformServices.Dialogs.ConfirmAsync(message, "可能存在问题", "仍然启动");
    }

    // Android WebView 渲染进程的 JS 堆上限约 256MB，超大模组在加载阶段就会把游戏撑崩。
    // 实测 50MB 的模组必崩，30MB 以内的组合（汉化 + 图片包 + 小模组）可以稳定运行。
    private const long HeavyModSingleBytes = 20L * 1024 * 1024;
    private const long HeavyModTotalBytes = 40L * 1024 * 1024;

    /// <summary>
    /// 启动前检查启用模组的体积。Android 的 WebView 内存上限远小于桌面浏览器，
    /// 体积过大的模组会让渲染进程内存耗尽，表现出来就是游戏打不开。
    /// </summary>
    private async Task<bool> ConfirmHeavyModsAsync()
    {
        if (!OperatingSystem.IsAndroid()) return true;

        var sized = ModService.Load(_version.FullPath)
            .Where(m => m.Enabled)
            .Select(m => (Mod: m, Size: SafeLength(m.FilePath)))
            .OrderByDescending(x => x.Size)
            .ToList();
        if (sized.Count == 0) return true;

        var total = sized.Sum(x => x.Size);
        if (total < HeavyModTotalBytes && sized[0].Size < HeavyModSingleBytes) return true;

        // 优先列出单个就超标的模组；只是总量超标时取最大的几个。
        var heavy = sized.Where(x => x.Size >= HeavyModSingleBytes).ToList();
        if (heavy.Count == 0) heavy = sized.Take(3).ToList();

        var lines = heavy.Take(5)
            .Select(x => $"· {x.Mod.FileName}（{x.Size / 1024d / 1024d:0.0} MB）");
        var message = "检测到体积较大的模组：\n" + string.Join("\n", lines) +
                      "\n\nAndroid WebView 的内存上限约 256MB，加载这些模组后渲染进程可能因内存耗尽而退出（游戏白屏或闪退）。\n" +
                      "是否暂时禁用它们再启动？";

        var choice = await DolDialog.ChooseAsync("大体积模组", message,
            new[] { "禁用这些模组并启动", "仍然启动", "取消" },
            DolDialogKind.Warning, primaryIndex: 0);

        if (choice == 0)
        {
            var names = heavy.Select(x => x.Mod.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var mods = ModService.Load(_version.FullPath);
            foreach (var mod in mods)
            {
                if (names.Contains(mod.FileName)) mod.Enabled = false;
            }
            ModService.Save(_version.FullPath, mods);
            LogService.Append($"检测到大体积模组，已禁用：{string.Join(", ", names)}");
            return true;
        }

        if (choice == 1)
        {
            LogService.Append($"继续带大体积模组启动：{string.Join(", ", heavy.Select(x => x.Mod.FileName))}");
            return true;
        }

        return false;
    }

    private static long SafeLength(string path)
    {
        try { return new FileInfo(path).Length; } catch { return 0; }
    }

    private async void OnStopClicked(object? sender, EventArgs e)
    {
        if (_busy) return;
        try
        {
            GameSurface.CloseFor(_version.Folder);
            ServerManager.Stop(_version.Folder);
            LauncherStatusService.Sync();
            LogService.Append($"已停止：{_version.DisplayName}");
        }
        catch (Exception ex)
        {
            LogService.Error("停止版本失败", ex);
            await PlatformServices.Dialogs.ErrorAsync("停止失败：" + ex.Message);
        }
        RefreshStatus();
    }

    private void OnProblemClicked(object? sender, EventArgs e)
    {
        if (_problems.Count == 0) return;
        ProblemPanel.IsVisible = !ProblemPanel.IsVisible;
        if (ProblemPanel.IsVisible) RenderProblems();
    }

    /// <summary>与 WPF 的「完整性检查」一致：检查模组并重新生成 modList.json。</summary>
    private async void OnIntegrityClicked(object? sender, EventArgs e)
    {
        if (_busy || _version.IsFileMode) return;
        SetBusy(true, "正在检查…");
        try
        {
            var lines = await Task.Run(() =>
            {
                var result = ModService.Check(_version);
                ModService.Apply(_version.FullPath);
                return result;
            });

            foreach (var line in lines) LogService.Append(line);
            LogService.Append("已重新生成 modList.json。");

            var text = lines.Count == 0
                ? "未发现问题，已重新生成 modList.json。"
                : string.Join("\n", lines.Take(20)) +
                  (lines.Count > 20 ? $"\n…共 {lines.Count} 条，详见运行记录。" : string.Empty);
            await PlatformServices.Dialogs.InfoAsync(text, "完整性检查");
        }
        catch (Exception ex)
        {
            LogService.Error("完整性检查失败", ex);
            await PlatformServices.Dialogs.ErrorAsync("完整性检查失败：" + ex.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void OnHelperClicked(object? sender, EventArgs e)
    {
        if (_busy) return;
        SetBusy(true, "正在打开存档助手…");
        try
        {
            var server = await Task.Run(() => ServerManager.EnsureStarted(_version, saveHelperOnly: true));
            LauncherStatusService.Sync();
            await Navigation.PushAsync(new SaveHelperPage(_version, server.SaveHelperUrl));
        }
        catch (Exception ex)
        {
            LogService.Error("打开存档助手失败", ex);
            await PlatformServices.Dialogs.ErrorAsync("无法打开存档助手：" + ex.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    // ---------- 导出版本包 ----------

    private void OnExportClicked(object? sender, EventArgs e)
    {
        if (_busy) return;
        ExportInfoLabel.Text = $"{_version.DisplayName}（{_version.Folder}）· 游戏版本 " +
            (string.IsNullOrWhiteSpace(_version.GameVersion) ? "未知" : _version.GameVersion);
        ExportOverlay.IsVisible = true;
    }

    private void OnExportCancelClicked(object? sender, EventArgs e) => ExportOverlay.IsVisible = false;

    /// <summary>点遮罩只消费触摸，不关闭导出选项，避免误触丢失已填备注。</summary>
    private void OnExportOverlayTapped(object? sender, TappedEventArgs e)
    {
    }

    private async void OnExportConfirmClicked(object? sender, EventArgs e)
    {
        if (_busy) return;
        var includeGame = ExportIncludeGameCheck.IsChecked;
        ExportOverlay.IsVisible = false;

        var noteResult = await DolDialog.ShowAsync("导出备注",
            "可留空；备注会写进版本包 manifest，导入时能看见。",
            new[] { "跳过", "确定" }, DolDialogKind.Info, primaryIndex: 1, allowDismiss: true,
            inputPlaceholder: "例如：带几个常用模组的整合包", maxLength: 200);
        var note = noteResult.Index == 1 ? noteResult.Input ?? string.Empty : string.Empty;

        var dir = Path.Combine(FileSystem.CacheDirectory, "export");
        var name = string.IsNullOrWhiteSpace(_version.Folder) ? _version.DisplayName : _version.Folder;
        var path = Path.Combine(dir, name + ".dolpack");

        SetBusy(true, "正在导出…", "正在收集版本文件", 0);
        try
        {
            Directory.CreateDirectory(dir);
            LogService.Append($"[导出] 开始导出 {_version.DisplayName} → {path}");
            await Task.Run(() => PackService.Export(_version, includeGame, path, note,
                msg => LogService.Append("[导出] " + msg),
                p => BusyDetailText("正在写入版本包", p)));
            LogService.Append("[导出] 完成：" + path);

            // 优先用系统「保存到文件」；不支持时退回收起面板让用户另存。
            var result = await SaveFileHelper.SaveAsync(path, Path.GetFileName(path));
            switch (result)
            {
                case SaveFileResult.Saved:
                    await PlatformServices.Dialogs.InfoAsync("版本包已保存。", "导出版本包");
                    break;
                case SaveFileResult.Canceled:
                    await PlatformServices.Dialogs.InfoAsync(
                        "已取消保存。\n\n导出的缓存副本仍保留在：\n" + path, "导出版本包");
                    break;
                default:
                    await Share.RequestAsync(new ShareFileRequest
                    {
                        Title = "导出版本包",
                        File = new ShareFile(path),
                    });
                    await PlatformServices.Dialogs.InfoAsync(
                        "已打开系统分享面板，可另存为文件。\n\n缓存位置：\n" + path, "导出版本包");
                    break;
            }
        }
        catch (Exception ex)
        {
            LogService.Error("导出版本包失败", ex);
            TryDeleteExport(path);
            await PlatformServices.Dialogs.ErrorAsync("导出失败：" + ex.Message, "导出版本包");
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>导出失败时清掉半成品，避免下次导出读到残缺包。</summary>
    private static void TryDeleteExport(string path)
    {
        foreach (var candidate in new[] { path, path + ".tmp" })
        {
            try { if (File.Exists(candidate)) File.Delete(candidate); } catch { }
        }
    }

    private async void OnDeleteClicked(object? sender, EventArgs e)
    {
        if (_busy) return;

        if (!await PlatformServices.Dialogs.ConfirmAsync(
                $"确定删除版本「{_version.DisplayName}」吗？\n\n目录：{_version.FullPath}\n\n" +
                "该目录下的游戏本体和全部模组都会被永久删除。",
                "删除版本", "删除", danger: true))
            return;

        var tracker = new WorkProgress();
        using var watcher = new Controls.ProgressWatcher(tracker.Snapshot,
            (text, percent) => BusyDetailText(text, percent));
        tracker.Stage("正在清理版本缓存", 0, 0, 0);
        SetBusy(true, "正在删除版本…", "正在清理版本缓存", 0);
        try
        {
            GameSurface.CloseFor(_version.Folder);
            ServerManager.Stop(_version.Folder);
            // 逐文件删除并回报进度；删上万个文件在 Android 上很慢，需要可见进度
            await Task.Run(() => VersionService.DeleteVersionDirectory(_version.FullPath,
                msg => LogService.Append(msg), tracker));

            // 与 WPF 删除流程一致：留下该端口的待清理标记，下次任何版本占用这个端口时
            // 先清空旧 origin 的 IndexedDB / localStorage / 缓存，避免新版本读到旧存档。
            // 清理属于附加动作，失败不应让删除整体报错。
            try
            {
                await Task.Run(() =>
                {
                    BrowserDataCleaner.CleanVersion(_version, msg => LogService.Append(msg));
                    LauncherStatusService.Sync();
                });
            }
            catch (Exception ex)
            {
                LogService.Error("清理浏览器数据失败", ex);
            }

            VersionService.RemoveEntry(_version.Folder);
            LogService.Append("已删除：" + _version.FullPath);
            await Navigation.PopAsync();
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void OnCopyPathClicked(object? sender, EventArgs e)
    {
        try
        {
            await Clipboard.SetTextAsync(_version.FullPath);
            await PlatformServices.Dialogs.InfoAsync("已复制版本目录路径。");
        }
        catch (Exception ex)
        {
            LogService.Error("复制版本目录失败", ex);
            await PlatformServices.Dialogs.ErrorAsync("复制失败：" + ex.Message);
        }
    }

    /// <summary>用系统「打开方式」选择器打开版本目录（需文件管理器自行具备存储权限）。</summary>
    private async void OnOpenFolderClicked(object? sender, EventArgs e)
    {
        if (AndroidFolderOpener.TryOpen(_version.FullPath)) return;
        await PlatformServices.Dialogs.InfoAsync(
            "没有应用能打开这个文件夹。\n\n" +
            "可以先用「复制」拿到路径，再到具备存储权限的文件管理器（如 MT 管理器）里打开。",
            "打开文件夹");
    }

    // ---------- ModLoader Neo ----------

    /// <summary>探测当前版本是否已带加载器，决定按钮与徽标（读大文件放后台）。</summary>
    private async Task RefreshNeoAsync()
    {
        NeoVersionStatus status;
        try
        {
            status = await Task.Run(() => NeoInstallService.GetStatus(_version));
        }
        catch (Exception ex)
        {
            LogService.Error("检测 ModLoader 状态失败", ex);
            NeoVersionLabel.Text = "检测失败";
            return;
        }

        _neoStatus = status;
        NeoBadge.IsVisible = status.HasLoader;
        NeoVersionLabel.Text = status.HasLoader
            ? (string.IsNullOrWhiteSpace(status.LoaderNeoVersion) ? "ModLoader Neo" : "ModLoader Neo " + status.LoaderNeoVersion)
            : status.HasLegacyLoader
                ? "ModLoader (JML)"
                : _version.IsFileMode ? "file:// 模式不支持注入" : "未注入";
        NeoInjectButton.IsVisible = status.CanInject;
        NeoRestoreButton.IsVisible = status.HasOriginal;
        RefreshStatus();
    }

    private async void OnNeoInjectClicked(object? sender, EventArgs e)
    {
        if (_busy) return;
        if (ServerManager.IsRunning(_version.Folder))
        {
            await PlatformServices.Dialogs.WarnAsync(NeoErrorText.Describe(NeoErrorCode.Busy));
            return;
        }

        var isolate = AppConfig.Load().General.NeoIsolateStorage;

        SetBusy(true, "正在分析游戏 HTML…");
        NeoInstallPlan plan;
        try
        {
            plan = await Task.Run(() => NeoInstallService.Plan(_version, isolate));
        }
        catch (NeoException ex)
        {
            SetBusy(false);
            await PlatformServices.Dialogs.ErrorAsync(ex.Message);
            return;
        }
        catch (Exception ex)
        {
            SetBusy(false);
            LogService.Error("ModLoader 注入预览失败", ex);
            await PlatformServices.Dialogs.ErrorAsync("预览失败：" + ex.Message);
            return;
        }
        SetBusy(false);

        if (!plan.Checks.Ok)
        {
            await PlatformServices.Dialogs.ErrorAsync(
                "注入前自检未通过：" + plan.Checks.FailedText + "\n已中止，原文件未改动。");
            return;
        }

        if (!await PlatformServices.Dialogs.ConfirmAsync(NeoPresenter.Plan(plan), "注入 ModLoader Neo", "开始注入"))
            return;

        var tracker = new WorkProgress();
        using var watcher = new Controls.ProgressWatcher(tracker.Snapshot,
            (text, percent) => BusyDetailText(text, percent));

        SetBusy(true, "正在注入 ModLoader Neo…", "正在生成注入内容", 0);
        NeoInstallResult result;
        try
        {
            result = await Task.Run(() => NeoInstallService.Execute(_version, isolate, null, tracker));
        }
        catch (NeoException ex)
        {
            SetBusy(false);
            await PlatformServices.Dialogs.ErrorAsync(ex.Message + "\n原文件未改动。");
            return;
        }
        catch (Exception ex)
        {
            SetBusy(false);
            LogService.Error("ModLoader 注入失败", ex);
            await PlatformServices.Dialogs.ErrorAsync("注入失败：" + ex.Message);
            return;
        }
        finally
        {
            SetBusy(false);
        }

        await RefreshNeoAsync();

        var detail = NeoPresenter.Result(result) + "\n\n" + string.Join("\n", NeoPresenter.PlanDetails(plan));
        await TextViewerPage.ShowAsync("注入结果", detail, _version.DisplayName);
    }

    private async void OnNeoRestoreClicked(object? sender, EventArgs e)
    {
        if (_busy) return;
        if (ServerManager.IsRunning(_version.Folder))
        {
            await PlatformServices.Dialogs.WarnAsync(NeoErrorText.Describe(NeoErrorCode.Busy));
            return;
        }

        if (!await PlatformServices.Dialogs.ConfirmAsync(
                "将用注入前保留的原始 HTML 覆盖当前文件，当前版本会失去 ModLoader Neo 与内置 Mod 管理器。\n存档与磁盘模组不受影响。",
                "恢复原版", "恢复", danger: true))
            return;

        var tracker = new WorkProgress();
        using var watcher = new Controls.ProgressWatcher(tracker.Snapshot,
            (text, percent) => BusyDetailText(text, percent));

        SetBusy(true, "正在恢复原版…", "正在恢复原版 HTML", 0);
        try
        {
            await Task.Run(() => NeoInstallService.Restore(_version, null, tracker));
            await PlatformServices.Dialogs.InfoAsync("已恢复原版 HTML。", "恢复完成");
        }
        catch (NeoException ex)
        {
            await PlatformServices.Dialogs.ErrorAsync(ex.Message);
        }
        catch (Exception ex)
        {
            LogService.Error("恢复原版失败", ex);
            await PlatformServices.Dialogs.ErrorAsync("恢复失败：" + ex.Message);
        }
        finally
        {
            SetBusy(false);
        }

        await RefreshNeoAsync();
    }

    private void SetBusy(bool busy, string message = "处理中…", string? detail = null, double? percent = null)
    {
        _busy = busy;
        BusyLabel.Text = message;
        BusyOverlay.IsVisible = busy;
        Controls.BusyUi.ShowDetail(BusyDetail, busy, detail, percent);
        RefreshStatus();
        if (!busy) ApplyProblems(_problems);
        else ProblemButton.IsEnabled = false;
    }

    /// <summary>从后台线程更新遮罩上的进度文案。</summary>
    private void BusyDetailText(string text, double? percent = null) =>
        MainThread.BeginInvokeOnMainThread(() =>
            Controls.BusyUi.ShowDetail(BusyDetail, BusyOverlay.IsVisible, text, percent));

    private sealed record ProblemItem(string Title, string Detail);
}
