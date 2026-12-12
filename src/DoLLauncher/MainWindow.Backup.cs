using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Shapes = System.Windows.Shapes;
using DoLLauncher.Controls;
using DoLLauncher.Core.Browser;
using DoLLauncher.Core.Search;
using DoLLauncher.Core.Theme;
using DoLLauncher.Core.Versions;
using DoLLauncher.Models;
using DoLLauncher.Platform;
using DoLLauncher.Services;
using SubtitleTextHelper = DoLLauncher.Core.Ui.SubtitleText;

namespace DoLLauncher;

public partial class MainWindow
{
    // ---------- 备份 / 诊断 ----------

    private void SyncBackupTarget()
    {
        var current = (BackupTargetBox.SelectedItem as VersionVm)?.Info.Folder;
        if (current != null && _targets.Any(v => v.Info.Folder == current)) return;
        var preferred = _selected?.Info.Folder;
        BackupTargetBox.SelectedItem =
            _targets.FirstOrDefault(v => v.Info.Folder == preferred) ?? _targets.FirstOrDefault();
        RefreshBackups();
    }

    private VersionInfo? BackupVersion()
    {
        var vm = BackupTargetBox.SelectedItem as VersionVm;
        return vm == null || vm.Info.IsFileMode ? null : vm.Info;
    }

    private void BackupTarget_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshBackups();

    private void SyncDiagTarget()
    {
        var current = (DiagTargetBox.SelectedItem as VersionVm)?.Info.Folder;
        if (current != null && _targets.Any(v => v.Info.Folder == current)) return;
        var preferred = _selected?.Info.Folder;
        DiagTargetBox.SelectedItem =
            _targets.FirstOrDefault(v => v.Info.Folder == preferred) ?? _targets.FirstOrDefault();
    }

    private VersionInfo? DiagVersion()
    {
        var vm = DiagTargetBox.SelectedItem as VersionVm;
        return vm == null || vm.Info.IsFileMode ? null : vm.Info;
    }

    /// <summary>诊断页上的「本次会话日志上报状态」，逻辑在 GameLogService，这里只展示。</summary>
    private void RefreshGameLogStatus()
    {
        if (GameLogStatusText == null) return;
        try
        {
            var version = DiagVersion();
            GameLogStatusText.Text = version == null
                ? "最近一次日志：选择 http 版本后显示上报状态。"
                : GameLogService.StatusSummary(version.FullPath);
        }
        catch (Exception ex)
        {
            GameLogStatusText.Text = "日志上报状态读取失败：" + ex.Message;
        }
    }

    private void LoadBackupSettings()
    {
        _loadingBackupSettings = true;
        try
        {
            var cfg = AppConfig.Load();
            AutoBackupCheck.IsChecked = cfg.Backup.Enabled;
            AutoSaveCheck.IsChecked = cfg.Backup.SaveAuto;

            var keep = Math.Max(1, cfg.Backup.Keep);
            foreach (var item in BackupKeepBox.Items.OfType<ComboBoxItem>())
            {
                if (item.Content?.ToString() == keep.ToString())
                {
                    BackupKeepBox.SelectedItem = item;
                    break;
                }
            }
            if (BackupKeepBox.SelectedItem == null) BackupKeepBox.SelectedIndex = 1;

            var logKeep = Math.Max(1, cfg.General.GameLogKeep);
            foreach (var item in GameLogKeepBox.Items.OfType<ComboBoxItem>())
            {
                if (item.Content?.ToString() == logKeep.ToString())
                {
                    GameLogKeepBox.SelectedItem = item;
                    break;
                }
            }
            if (GameLogKeepBox.SelectedItem == null) GameLogKeepBox.SelectedIndex = 2;

            var maxMb = Math.Max(0, cfg.General.GameLogMaxMb);
            GameLogMaxBox.SelectedIndex = maxMb <= 0 ? 0 : maxMb <= 10 ? 1 : maxMb <= 30 ? 2 : 3;
            GameLogOverflowBox.SelectedIndex =
                string.Equals(cfg.General.GameLogOverflow, "stop", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            LogVerbosityBox.SelectedIndex = LogService.IsDetailed(cfg.General.LogVerbosity) ? 1 : 0;
            ShowLogBallCheck.IsChecked = cfg.General.ShowGameLogBall;

            LogQueueSlider.Value = Math.Clamp(cfg.General.LogQueueKb, 1, 64);
            LogFlushSlider.Value = Math.Clamp(cfg.General.LogFlushMs, 200, 5000);
            UpdateLogUploadTexts();
        }
        finally
        {
            _loadingBackupSettings = false;
        }
    }

    private void SaveBackupSettings()
    {
        if (_loadingBackupSettings) return;
        try
        {
            var cfg = AppConfig.Load();
            cfg.Backup.Enabled = AutoBackupCheck.IsChecked == true;
            cfg.Backup.SaveAuto = AutoSaveCheck.IsChecked == true;
            var text = (BackupKeepBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "5";
            if (int.TryParse(text, out var keep)) cfg.Backup.Keep = Math.Max(1, keep);

            var logKeepText = (GameLogKeepBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "20";
            if (int.TryParse(logKeepText, out var logKeep)) cfg.General.GameLogKeep = Math.Max(1, logKeep);

            cfg.General.GameLogMaxMb = GameLogMaxBox.SelectedIndex switch
            {
                0 => 0,
                1 => 10,
                2 => 30,
                3 => 100,
                _ => cfg.General.GameLogMaxMb,
            };
            cfg.General.GameLogOverflow = GameLogOverflowBox.SelectedIndex == 1 ? "stop" : "newfile";
            AppConfig.Save(cfg);
        }
        catch (Exception ex)
        {
            LogError("保存备份设置失败", ex);
        }
    }

    private void AutoBackup_Checked(object sender, RoutedEventArgs e) => SaveBackupSettings();

    private void AutoSave_Checked(object sender, RoutedEventArgs e) => SaveBackupSettings();

    private void BackupKeep_Changed(object sender, SelectionChangedEventArgs e) => SaveBackupSettings();

    private void GameLogKeep_Changed(object sender, SelectionChangedEventArgs e) => SaveBackupSettings();

    // ---------- 设置：日志上报队列与合并间隔 ----------

    private bool LogUploadControlsReady =>
        LogQueueSlider != null && LogFlushSlider != null && LogQueueText != null && LogFlushText != null;

    private void LogUpload_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingBackupSettings || !LogUploadControlsReady) return;
        UpdateLogUploadTexts();
        if (LogQueueSlider.IsMouseCaptureWithin || LogFlushSlider.IsMouseCaptureWithin) return;
        SaveLogUpload();
    }

    private void LogUpload_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_loadingBackupSettings || !LogUploadControlsReady) return;
        SaveLogUpload();
    }

    private void UpdateLogUploadTexts()
    {
        if (!LogUploadControlsReady) return;
        LogQueueText.Text = (int)Math.Round(LogQueueSlider.Value) + " KB";
        LogFlushText.Text = (int)Math.Round(LogFlushSlider.Value) + " 毫秒";
    }

    private void SaveLogUpload()
    {
        if (!LogUploadControlsReady) return;
        try
        {
            var cfg = AppConfig.Load();
            var queue = (int)Math.Round(LogQueueSlider.Value);
            var flush = (int)Math.Round(LogFlushSlider.Value);
            if (cfg.General.LogQueueKb == queue && cfg.General.LogFlushMs == flush) return;
            cfg.General.LogQueueKb = queue;
            cfg.General.LogFlushMs = flush;
            AppConfig.Save(cfg);
            Log($"设置：日志上报队列 {queue} KB / 合并间隔 {flush} 毫秒");
        }
        catch (Exception ex)
        {
            LogError("保存日志上报设置失败", ex);
        }
    }

    private void GameLogMax_Changed(object sender, SelectionChangedEventArgs e) => SaveBackupSettings();

    private void GameLogOverflow_Changed(object sender, SelectionChangedEventArgs e) => SaveBackupSettings();

    private void LogVerbosity_Changed(object sender, SelectionChangedEventArgs e)
    {
        // XAML 初始化时的默认选中也会触发该事件，此时不能拿它覆盖已保存的设置
        if (_loadingBackupSettings || !LogVerbosityBox.IsLoaded) return;
        try
        {
            var cfg = AppConfig.Load();
            var detailed = LogVerbosityBox.SelectedIndex == 1;
            var value = detailed ? "detailed" : "standard";
            if (string.Equals(cfg.General.LogVerbosity, value, StringComparison.OrdinalIgnoreCase)) return;
            cfg.General.LogVerbosity = value;
            AppConfig.Save(cfg);
            LogService.Configure(value);
            Log(detailed
                ? "设置：日志详细度改为详细（错误附完整堆栈，日志体积会变大）"
                : "设置：日志详细度改为标准（错误只记消息）");
        }
        catch (Exception ex)
        {
            LogService.Error("保存日志详细度失败", ex);
        }
    }

    /// <summary>游戏页面是否显示日志悬浮球；日志采集与上报本身不受影响。</summary>
    private void ShowLogBall_Checked(object sender, RoutedEventArgs e)
    {
        if (_loadingBackupSettings || !ShowLogBallCheck.IsLoaded) return;
        try
        {
            var cfg = AppConfig.Load();
            var on = ShowLogBallCheck.IsChecked == true;
            if (cfg.General.ShowGameLogBall == on) return;
            cfg.General.ShowGameLogBall = on;
            AppConfig.Save(cfg);
            Log(on
                ? "设置：游戏页面显示日志悬浮球（重新打开游戏页面后生效）"
                : "设置：游戏页面不再显示日志悬浮球，日志仍会采集（重新打开游戏页面后生效）");
        }
        catch (Exception ex)
        {
            LogService.Error("保存悬浮球设置失败", ex);
        }
    }

    private async void AnalyzeLog_Click(object sender, RoutedEventArgs e)
    {
        if (_analyzingLogs) return;
        var version = DiagVersion();
        if (version == null) return;

        // 实时诊断下，「分析」等同于立即刷新一次统计与诊断
        if (DiagLiveMode)
        {
            RefreshLiveDiagnostics();
            return;
        }

        var path = (DiagLogFileBox.SelectedItem as ComboBoxItem)?.Tag as string;
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            AppDialog.Warn("请先在顶部选择一个日志文件。", "分析日志");
            return;
        }

        RefreshGameLogStatus();
        _analyzingLogs = true;
        DiagBox.Clear();
        try
        {
            // 流式追加：先出头部，再一组一组补上，避免一次性塞入超长文本卡住界面
            await GameLogAnalysis.AnalyzeFileStreamAsync(version, path, block =>
            {
                DiagBox.AppendText(block + Environment.NewLine);
                DiagBox.ScrollToEnd();
            });
            Log("游戏日志分析完成：" + Path.GetFileName(path));
        }
        catch (Exception ex)
        {
            DiagBox.AppendText("分析失败：" + ex.Message);
            LogService.Error("分析游戏日志失败", ex);
        }
        finally
        {
            _analyzingLogs = false;
        }
    }

    private bool _analyzingLogs;

    // ---------- 日志分析模式（手动 / 实时） ----------

    private DispatcherTimer? _diagLiveTimer;
    private bool _loadingDiagFiles;

    private bool DiagLiveMode => DiagModeBox != null && DiagModeBox.SelectedIndex == 1;

    private void DiagMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (DiagModeBox == null || DiagLogFileBox == null) return;
        UpdateDiagModeUi();
    }

    /// <summary>切换模式时同步控件可见性与刷新逻辑。</summary>
    private void UpdateDiagModeUi()
    {
        if (DiagModeBox == null || DiagLogFileBox == null) return;
        var live = DiagLiveMode;

        DiagLogFileBox.Visibility = live ? Visibility.Collapsed : Visibility.Visible;
        DiagLiveHint.Visibility = live ? Visibility.Visible : Visibility.Collapsed;

        if (live)
        {
            if (DiagnosticPage.Visibility == Visibility.Visible) StartDiagLiveTimer();
            RefreshLiveDiagnostics();
        }
        else
        {
            StopDiagLiveTimer();
            DiagLiveHint.Text = string.Empty;
            RefreshDiagLogFiles();
        }
    }

    private void StartDiagLiveTimer()
    {
        var timer = _diagLiveTimer;
        if (timer == null)
        {
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += (_, _) => RefreshLiveDiagnostics();
            _diagLiveTimer = timer;
        }
        timer.Start();
    }

    private void StopDiagLiveTimer() => _diagLiveTimer?.Stop();

    private void DiagLogFile_DropDownOpened(object sender, EventArgs e) => RefreshDiagLogFiles();

    private void DiagTarget_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || DiagnosticPage == null || DiagnosticPage.Visibility != Visibility.Visible) return;
        RefreshGameLogStatus();
        if (DiagLiveMode) RefreshLiveDiagnostics();
        else RefreshDiagLogFiles();
    }

    /// <summary>加载当前版本 logs 目录下的日志文件；文件集合没变时不重建，避免下拉框被关闭。</summary>
    private void RefreshDiagLogFiles()
    {
        if (DiagLogFileBox == null || _loadingDiagFiles) return;

        var version = DiagVersion();
        var previous = (DiagLogFileBox.SelectedItem as ComboBoxItem)?.Tag as string;

        List<FileInfo> files = new();
        if (version != null)
        {
            var dir = GameLogService.Dir(version.FullPath);
            try
            {
                if (Directory.Exists(dir))
                {
                    files = new DirectoryInfo(dir).GetFiles()
                        .OrderByDescending(f => f.LastWriteTime)
                        .ToList();
                }
            }
            catch (Exception ex)
            {
                LogService.Error("读取日志目录失败", ex);
            }
        }

        var current = DiagLogFileBox.Items.OfType<ComboBoxItem>()
            .Select(i => i.Content?.ToString() ?? string.Empty)
            .ToList();
        if (current.SequenceEqual(files.Select(f => f.Name), StringComparer.OrdinalIgnoreCase)) return;

        _loadingDiagFiles = true;
        try
        {
            DiagLogFileBox.Items.Clear();
            foreach (var file in files)
            {
                DiagLogFileBox.Items.Add(new ComboBoxItem
                {
                    Content = file.Name,
                    Tag = file.FullName,
                    ToolTip = $"{file.LastWriteTime:yyyy-MM-dd HH:mm} · {file.Length / 1024.0:0.#} KB",
                });
            }

            DiagLogFileBox.IsEnabled = files.Count > 0;
            var restore = DiagLogFileBox.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(i => string.Equals(i.Tag as string, previous, StringComparison.OrdinalIgnoreCase));
            DiagLogFileBox.SelectedItem = restore ?? DiagLogFileBox.Items.Cast<object>().FirstOrDefault();
        }
        finally
        {
            _loadingDiagFiles = false;
        }
    }

    /// <summary>实时诊断：只在游戏运行期间展示当前浏览器实例的统计与原因分析，不输出原始日志。</summary>
    private void RefreshLiveDiagnostics()
    {
        if (!DiagLiveMode || DiagnosticPage == null || DiagnosticPage.Visibility != Visibility.Visible) return;
        if (_analyzingLogs) return;

        var version = DiagVersion();
        if (version == null)
        {
            DiagLiveHint.Text = "未选择 http 版本";
            SetDiagText("实时诊断需要先选择一个非 file 模式的版本。");
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine("== 实时诊断 ==");
        sb.AppendLine($"版本：{version.DisplayName}（{version.Folder}）");

        if (!ServerManager.IsRunning(version.Folder))
        {
            DiagLiveHint.Text = "游戏未运行";
            sb.AppendLine("状态：游戏未运行");
            sb.AppendLine();
            sb.AppendLine("启动该版本后，这里会自动统计当前浏览器实例的日志（每 2 秒刷新），");
            sb.AppendLine("并针对 warning / error / fatal 级别的条目生成诊断分析。");
            SetDiagText(sb.ToString());
            return;
        }

        var live = GameLogService.GetLive(version.FullPath);
        DiagLiveHint.Text = live == null ? "游戏运行中 · 等待日志上报" : "游戏运行中 · 每 2 秒刷新";
        sb.AppendLine("状态：游戏运行中（只统计当前浏览器实例，不展示原始日志）");
        sb.AppendLine();

        if (live == null)
        {
            sb.AppendLine("当前浏览器实例还没有日志上报：游戏页刚打开或控制台暂无输出。");
        }
        else
        {
            sb.AppendLine($"日志文件：{live.File}");
            sb.AppendLine($"最近写入：{live.LastWriteAt?.ToString("HH:mm:ss") ?? "—"}");
            if (live.Stopped) sb.AppendLine("注意：浏览器端已停止日志上报，统计可能不再增长。");
            sb.AppendLine();
            sb.AppendLine("== 统计 ==");
            sb.AppendLine($"Information：{live.Information} 条");
            sb.AppendLine($"Warning：{live.Warning} 条");
            sb.AppendLine($"Error：{live.Error} 条");
            sb.AppendLine($"Fatal：{live.Fatal} 条");
            sb.AppendLine();
            sb.AppendLine("== 诊断分析 ==");
            if (live.Findings.Count == 0)
            {
                sb.AppendLine("当前实例没有 warning / error / fatal 级别的异常条目。");
            }
            else
            {
                var index = 0;
                foreach (var finding in live.Findings)
                {
                    index++;
                    var span = finding.First == finding.Last
                        ? finding.First.ToString("HH:mm:ss")
                        : $"{finding.First:HH:mm:ss} ~ {finding.Last:HH:mm:ss}";
                    sb.AppendLine($"--- 问题 {index}（{finding.Level}，{finding.Count} 次，{span}）---");
                    if (finding.Hints.Count == 0)
                    {
                        sb.AppendLine("可能原因：没有匹配到已知模式，请结合日志上下文判断。");
                    }
                    else
                    {
                        foreach (var hint in finding.Hints) sb.AppendLine("可能原因：" + hint);
                    }
                    sb.AppendLine();
                }
            }
        }

        SetDiagText(sb.ToString());
    }

    /// <summary>内容没变时不重设文本，避免每 2 秒刷新导致滚动位置与选区被打断。</summary>
    private void SetDiagText(string text)
    {
        if (DiagBox.Text != text) DiagBox.Text = text;
    }

    private void ClearIdbCaches_Click(object sender, RoutedEventArgs e)
    {
        var version = DiagVersion();
        if (version == null)
        {
            AppDialog.Warn("请选择一个 http 版本；file 版本不支持此操作。", "清空 Mod 缓存");
            return;
        }

        if (!AppDialog.Confirm(
                "将删除该版本除存档库（saves/details）以外的所有 IndexedDB：\n\n- Mod 图片缓存、翻译缓存、模组包缓存\n- Mod 的本地设置与缓存\n\n存档不会被删除，但此操作不可撤销。\n\n继续？",
                "清空 Mod 缓存（第 1 次确认）", "继续", true)) return;
        if (!AppDialog.Confirm(
                "再次确认：确定清空 Mod 缓存吗？\n\n建议先关闭正在运行的游戏页面；清空会在下次启动该版本时自动执行，并自动重新加载一次页面。",
                "清空 Mod 缓存（第 2 次确认）", "确认清空", true)) return;

        try
        {
            DoLLauncher.Core.Data.SlotSaveStore.RequestCacheClear(version.FullPath);
            Log("已登记清空 Mod 缓存（保留存档库）：" + version.Folder);
            AppDialog.Info(
                "已登记。\n\n下次启动该版本时会先清空除存档库以外的 IndexedDB，然后自动重新加载页面。\n如果游戏正在运行，请先关闭再重新启动。",
                "清空 Mod 缓存");
        }
        catch (Exception ex)
        {
            LogService.Error("登记清空 Mod 缓存失败", ex);
            AppDialog.Error("登记失败：" + ex.Message, "清空 Mod 缓存");
        }
    }

    private void RefreshBackups()
    {
        var version = BackupVersion();
        _backupEntries.Clear();
        if (version == null)
        {
            BackupCountText.Text = "请选择一个磁盘版本";
            if (BackupMirrorText != null) BackupMirrorText.Text = string.Empty;
            return;
        }

        foreach (var entry in BackupService.List(version.Folder)) _backupEntries.Add(entry);
        BackupCountText.Text = $"{_backupEntries.Count} 项";
        if (BackupMirrorText != null) BackupMirrorText.Text = BackupService.DescribeMirror(version.Folder);
        RestoreBackupBtn.IsEnabled = false;
        DeleteBackupBtn.IsEnabled = false;
    }

    private void BackupList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var has = BackupList.SelectedItem is BackupEntry;
        RestoreBackupBtn.IsEnabled = has;
        DeleteBackupBtn.IsEnabled = has;
    }

    private void RefreshBackup_Click(object sender, RoutedEventArgs e) => RefreshBackups();

    private void BackupOpenSaves_Click(object sender, RoutedEventArgs e) => OpenSavesPage(false);

    /// <summary>静默备份：直接使用页面写回的磁盘镜像，不打开任何浏览器窗口。</summary>
    private void BackupSavesNow_Click(object sender, RoutedEventArgs e)
    {
        var version = BackupVersion();
        if (version == null) return;
        try
        {
            var name = BackupService.BackupSavesFromMirror(version.Folder, out var reason);
            if (name == null)
            {
                AppDialog.Info(reason, "立即备份存档");
                return;
            }
            Log("已静默备份存档：" + name);
            RefreshBackups();
        }
        catch (Exception ex)
        {
            LogError("静默备份存档失败", ex);
            AppDialog.Error("备份失败：" + ex.Message, "立即备份存档");
        }
    }

    private void OpenSavesPage(bool autoBackup)
    {
        var version = BackupVersion();
        if (version == null) return;
        try
        {
            var server = ServerManager.EnsureStarted(version, saveHelperOnly: true);
            RefreshListStates();
            BrowserService.OpenHelper(version,
                autoBackup ? server.SaveHelperUrl + "?auto=1" : server.SaveHelperUrl);
            Log(autoBackup ? "已打开自动存档备份页，完成后可关闭。" : "已打开存档助手。");
        }
        catch (Exception ex)
        {
            AppDialog.Error("打开存档助手失败：" + ex.Message);
        }
    }

    private void ExportModsConfig_Click(object sender, RoutedEventArgs e)
    {
        var version = BackupVersion();
        if (version == null) return;
        try
        {
            var path = BackupService.ExportModsConfig(version);
            Log("已导出模组配置：" + path);
            RefreshBackups();
            ToastService.Show("模组配置已导出", Path.GetFileName(path), ToastTone.Success, null, null,
                null, new ToastAction { Text = "打开目录", Invoke = () => OpenContainingFolder(path) });
        }
        catch (Exception ex)
        {
            AppDialog.Error("导出失败：" + ex.Message, "导出模组配置");
        }
    }

    private void RestoreModsConfig_Click(object sender, RoutedEventArgs e)
    {
        var version = BackupVersion();
        if (version == null) return;

        var path = PlatformServices.FilePicker.PickFile(
            "选择模组配置", "模组配置 (*.json)|*.json|所有文件 (*.*)|*.*");
        if (path == null) return;

        if (!AppDialog.Confirm("将用这个文件里的顺序与启停覆盖当前模组列表，继续吗？",
                "还原模组配置", "覆盖")) return;

        try
        {
            BackupService.RestoreModsConfig(version.FullPath, path, Log);
            LoadMods(version);
            RefreshMarketStatus();
        }
        catch (Exception ex)
        {
            AppDialog.Error("还原失败：" + ex.Message, "还原模组配置");
        }
    }

    private async void CreateSnapshot_Click(object sender, RoutedEventArgs e)
    {
        var version = BackupVersion();
        if (version == null) return;

        var includeGame = SnapshotGameCheck.IsChecked == true;
        if (!AppDialog.Confirm(
                $"为版本「{version.DisplayName}」创建快照？\n" +
                (includeGame ? "包含游戏本体，体积较大。\n" : "只包含模组与配置，体积较小。\n") +
                "快照保存在启动器的 backups 目录。",
                "创建快照", "创建")) return;

        CreateSnapshotBtn.IsEnabled = false;
        try
        {
            Log("正在创建快照…");
            var path = await Task.Run(() => BackupService.CreateSnapshot(version, includeGame, Log));
            Log("快照完成：" + path);
            RefreshBackups();
        }
        catch (Exception ex)
        {
            LogError("创建快照失败", ex);
            AppDialog.Error("创建快照失败：" + ex.Message, "快照");
        }
        finally
        {
            CreateSnapshotBtn.IsEnabled = true;
        }
    }

    private void BackupList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => RestoreBackup_Click(sender, e);

    private async void RestoreBackup_Click(object sender, RoutedEventArgs e)
    {
        var version = BackupVersion();
        if (version == null) return;
        if (BackupList.SelectedItem is not BackupEntry entry) return;

        if (entry.IsSaves)
        {
            if (!AppDialog.Confirm(
                    $"会用「{entry.FileName}」覆盖该版本下次打开游戏时的存档库。\n\n" +
                    "不会立即打开浏览器；下次启动游戏页时自动导入。继续吗？",
                    "还原存档", "还原")) return;
            try
            {
                BackupService.QueueSavesRestore(version.Folder, entry.FullPath);
                Log("已排队还原存档：" + entry.FileName);
                ToastService.Show("已加入还原队列", "下次启动这个版本时会自动导入存档。", ToastTone.Info);
            }
            catch (Exception ex)
            {
                LogError("还原存档失败", ex);
                AppDialog.Error("还原失败：" + ex.Message, "还原存档");
            }
            return;
        }

        if (entry.IsModsConfig)
        {
            if (!AppDialog.Confirm($"将按「{entry.FileName}」还原模组顺序与启停，继续吗？",
                    "还原模组配置", "覆盖")) return;
            try
            {
                BackupService.RestoreModsConfig(version.FullPath, entry.FullPath, Log);
                LoadMods(version);
                RefreshMarketStatus();
            }
            catch (Exception ex)
            {
                AppDialog.Error("还原失败：" + ex.Message, "还原模组配置");
            }
            return;
        }

        if (!entry.IsSnapshot) return;

        var inspection = PackService.Inspect(entry.FullPath);
        if (inspection.IsUnknown)
        {
            AppDialog.Warn($"「{entry.FileName}」不是可识别的版本包或模组包，无法还原。", "还原快照");
            return;
        }

        var hasGame = inspection.IsGame;
        var message = hasGame
            ? inspection.Game.Kind == PackGameKind.SingleHtml
                ? $"「{entry.FileName}」里没有找到 Degrees of Lewdity.html，只找到一个 HTML。\n" +
                  "该包可能不是可用的DoL版本，确定导入吗？"
                : $"「{entry.FileName}」含游戏本体，将作为新版本导入到 versions 目录。继续吗？"
            : $"「{entry.FileName}」只含模组，将导入到版本「{version.DisplayName}」，同名模组会被覆盖。继续吗？";
        if (!AppDialog.Confirm(message, "还原快照", "还原")) return;

        try
        {
            Log("正在还原快照：" + entry.FileName);
            var targetPath = hasGame ? null : version.FullPath;
            var result = await Task.Run(() => PackService.Import(entry.FullPath, inspection, targetPath, Log));
            if (result.NewVersionFolder != null)
            {
                ReloadVersions(result.NewVersionFolder);
                Log($"快照已导入为新版本：{result.NewVersionFolder}");
            }
            else
            {
                LoadMods(version);
                RefreshMarketStatus();
                RefreshBackups();
                Log($"快照已还原到版本「{version.DisplayName}」。");
            }
        }
        catch (Exception ex)
        {
            LogError("还原快照失败", ex);
            AppDialog.Error("还原失败：" + ex.Message, "还原快照");
        }
    }

    private void DeleteBackup_Click(object sender, RoutedEventArgs e)
    {
        var version = BackupVersion();
        if (version == null) return;
        if (BackupList.SelectedItem is not BackupEntry entry) return;

        if (!AppDialog.Confirm($"确定删除备份「{entry.FileName}」吗？",
                "删除备份", "删除", danger: true)) return;
        try
        {
            BackupService.Delete(version.Folder, entry.FileName, entry.IsSaves);
            Log("已删除备份：" + entry.FileName);
            RefreshBackups();
        }
        catch (Exception ex)
        {
            AppDialog.Error("删除失败：" + ex.Message, "删除备份");
        }
    }

    private void OpenBackupFolder_Click(object sender, RoutedEventArgs e)
    {
        var version = BackupVersion();
        if (version == null) return;
        var dir = BackupService.VersionDir(version.Folder);
        Directory.CreateDirectory(dir);
        ServerManager.OpenFolder(dir);
    }

    private void CompatCheck_Click(object sender, RoutedEventArgs e)
    {
        var version = DiagVersion();
        if (version == null) return;
        try
        {
            DiagBox.Text = string.Join(Environment.NewLine, DiagnosticService.Compatibility(version));
            DiagBox.ScrollToHome();
            Log("兼容性检查完成。");
        }
        catch (Exception ex)
        {
            DiagBox.Text = "检查失败：" + ex.Message;
        }
    }

    private async void NetworkDiag_Click(object sender, RoutedEventArgs e)
    {
        NetworkDiagBtn.IsEnabled = false;
        SetDiagText("正在执行网络诊断…依次检测 DNS、TCP 443 与 TLS/HTTP，最长约十几秒。");
        try
        {
            var report = await NetworkDiagnosticsService.RunAsync();
            SetDiagText(report.Text);
            DiagBox.ScrollToHome();
            Log($"[网络诊断] {report.Reachable}/{report.Total} 条线路可达。");
            ToastService.Show(report.HasFailure ? "网络诊断：部分线路不可达" : "网络诊断：线路正常",
                $"{report.Reachable}/{report.Total} 条线路可达 · 点卡片查看报告",
                report.HasFailure ? ToastTone.Warning : ToastTone.Success, null, 6,
                () => ShowNetworkReportPanel("网络诊断", report));
        }
        catch (Exception ex)
        {
            LogService.Error("网络诊断失败", ex);
            SetDiagText("网络诊断失败：" + ex.Message);
            ToastService.Show("网络诊断失败", ex.Message, ToastTone.Error, null, 6);
        }
        finally
        {
            NetworkDiagBtn.IsEnabled = true;
        }
    }

    private async void ExportDiag_Click(object sender, RoutedEventArgs e)
    {
        var version = DiagVersion();
        if (version == null) return;

        var target = PlatformServices.FilePicker.PickSaveFile(
            "保存诊断包", "Zip 压缩包 (*.zip)|*.zip",
            $"dol-diagnostic-{version.Folder}-{DateTime.Now:yyyyMMdd-HHmm}.zip", ".zip");
        if (target == null) return;

        ExportDiagBtn.IsEnabled = false;
        try
        {
            var path = await Task.Run(() => DiagnosticService.ExportPackage(version, target, Log));
            Log("诊断包已导出：" + path);
            ToastService.Show("诊断包已导出", Path.GetFileName(path), ToastTone.Success, null, null,
                null, new ToastAction { Text = "打开目录", Invoke = () => OpenContainingFolder(path) });
        }
        catch (Exception ex)
        {
            LogService.Error("导出诊断包失败", ex);
            AppDialog.Error("导出失败：" + ex.Message, "导出诊断包");
        }
        finally
        {
            ExportDiagBtn.IsEnabled = true;
        }
    }

    private void ViewLauncherLog_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!File.Exists(LogService.FilePath))
            {
                AppDialog.Info("还没有启动器日志文件。", "启动器日志");
                return;
            }
            PlatformServices.Links.OpenPath(LogService.FilePath);
        }
        catch (Exception ex)
        {
            AppDialog.Error("打开日志失败：" + ex.Message, "启动器日志");
        }
    }

    private void OpenGameLog_Click(object sender, RoutedEventArgs e)
    {
        var version = DiagVersion();
        if (version == null) return;
        try
        {
            var log = DiagnosticService.FindLatestLog(version.FullPath);
            if (log == null)
            {
                AppDialog.Info("还没有游戏日志。\n启动一次游戏后，日志会写到版本目录的 logs\\game-日期.log。", "游戏日志");
                return;
            }
            PlatformServices.Links.OpenPath(log);
        }
        catch (Exception ex)
        {
            AppDialog.Error("打开游戏日志失败：" + ex.Message, "游戏日志");
        }
    }

}
