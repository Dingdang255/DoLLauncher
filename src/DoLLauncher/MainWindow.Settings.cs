using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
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
    // ---------- 设置 ----------

    /// <summary>自定义预取顺序：game / market / pack。</summary>
    private readonly List<string> _prefetchOrder = new() { "game", "market", "pack" };

    private void LoadGeneralSettings()
    {
        _loadingGeneralSettings = true;
        try
        {
            var cfg = AppConfig.Load();
            WriteModMetaCheck.IsChecked = cfg.General.WriteModMetadata;
            NeoIsolateCheck.IsChecked = cfg.General.NeoIsolateStorage;

            // 旧值 modFirst / gameFirst 迁移到「自定义」并给出对应的初始顺序
            var prefetch = cfg.General.Prefetch;
            var orderText = cfg.General.PrefetchOrder;
            if (prefetch == "modFirst")
            {
                prefetch = "custom";
                orderText = "market,game,pack";
            }
            else if (prefetch == "gameFirst")
            {
                prefetch = "custom";
                orderText = "game,market,pack";
            }
            LoadPrefetchOrder(orderText);

            PrefetchBox.SelectedItem = PrefetchBox.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(i => (i.Tag as string) == prefetch);
            if (PrefetchBox.SelectedItem == null) PrefetchBox.SelectedIndex = 0;
            PrefetchOrderPanel.Visibility = prefetch == "custom" ? Visibility.Visible : Visibility.Collapsed;
            RefreshPrefetchOrderUi();

            MarketSourceBox.SelectedItem = MarketSourceBox.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(i => (i.Tag as string) == cfg.General.MarketSource);
            if (MarketSourceBox.SelectedItem == null) MarketSourceBox.SelectedIndex = 0;

            DownloadSourceBox.SelectedItem = DownloadSourceBox.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(i => (i.Tag as string) == cfg.General.ModDownloadSource);
            if (DownloadSourceBox.SelectedItem == null) DownloadSourceBox.SelectedIndex = 0;

            ApiSourceBox.SelectedItem = ApiSourceBox.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(i => (i.Tag as string) == cfg.General.GithubApiSource);
            if (ApiSourceBox.SelectedItem == null) ApiSourceBox.SelectedIndex = 0;

            VersionGapBox.SelectedItem = VersionGapBox.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(i => (i.Tag as string) == cfg.General.VersionGapThreshold.ToString());
            if (VersionGapBox.SelectedItem == null) VersionGapBox.SelectedIndex = 0;

            SelectComboTag(ListDisplayModeBox, ListDisplaySettings.NormalizeMode(cfg.General.ListDisplayMode));
            var listPageSize = ListDisplaySettings.ClampPageSize(cfg.General.ListPageSize).ToString();
            ListPageSizeBox.SelectedItem = ListPageSizeBox.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(i => (i.Tag as string) == listPageSize)
                ?? ListPageSizeBox.Items.OfType<ComboBoxItem>()
                    .FirstOrDefault(i => (i.Tag as string) == ListDisplaySettings.DefaultPageSize.ToString());
            if (ListPageSizeBox.SelectedItem == null) ListPageSizeBox.SelectedIndex = 0;
            UpdateListPageSizeState();


            var theme = ThemeService.Normalize(cfg.General.ThemeMode);
            ThemeBox.SelectedItem = ThemeBox.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(i => (i.Tag as string) == theme);
            if (ThemeBox.SelectedItem == null) ThemeBox.SelectedIndex = 0;

            AnimationCheck.IsChecked = cfg.General.ShowAnimations;
            UiAnimations.Enabled = cfg.General.ShowAnimations;

            var toastPosition = NormalizeToastPosition(cfg.General.ToastPosition);
            foreach (var tile in ToastPositionTiles.Children.OfType<System.Windows.Controls.Primitives.ToggleButton>())
                tile.IsChecked = (tile.Tag as string) == toastPosition;
            ToastSecondsSlider.Value = Math.Clamp(cfg.General.ToastSeconds, 2, 10);
            ToastMaxSlider.Value = Math.Clamp(cfg.General.ToastMax, 3, 8);
            UpdateToastValueText();

            AutoUpdateCheck.IsChecked = cfg.General.AutoCheckUpdate;
            UpdateAccentControls(cfg.General.ThemeAccentColor);
            LoadTimingControls(cfg.General);

            var subtitle = (cfg.General.Subtitle ?? string.Empty).Trim();
            SubtitleCustomBox.Text = subtitle;

            BrowserModeBox.SelectedItem = BrowserModeBox.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(i => (i.Tag as string) == NormalizeBrowserMode(cfg.General.BrowserMode));
            if (BrowserModeBox.SelectedItem == null) BrowserModeBox.SelectedIndex = 0;
            BrowserExeBox.Text = cfg.General.BrowserExecutable ?? string.Empty;
            BrowserArgsBox.Text = cfg.General.BrowserArguments ?? string.Empty;
            BrowserProfileCheck.IsChecked = cfg.General.BrowserUseProfile;
            var closePage = (cfg.General.ClosePageBehavior ?? string.Empty).Trim().ToLowerInvariant() == "ask"
                ? "ask"
                : "close";
            ClosePageBox.SelectedItem = ClosePageBox.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(i => (i.Tag as string) == closePage);
            if (ClosePageBox.SelectedItem == null) ClosePageBox.SelectedIndex = 0;
            UpdateBrowserCustomState();
            VersionInfoText.Text = BuildInfo.Display;
        }
        finally
        {
            _loadingGeneralSettings = false;
        }
    }

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        CheckUpdateBtn.IsEnabled = false;
        Log("检查更新：开始");
        try
        {
            var release = await UpdateService.CheckAsync();
            if (release.Tag.Length == 0)
            {
                ToastService.Show("没有可用的 Release", "仓库暂时没有可读取的发布信息。", ToastTone.Warning);
                return;
            }

            var hasUpdate = BuildInfo.Tag == "dev" || UpdateService.IsNewer(release.Tag, BuildInfo.Tag);
            if (hasUpdate)
            {
                Log("检查更新：发现新版本 " + release.Tag);
                ShowUpdateDialog(release);
            }
            else
            {
                Log("检查更新：已是最新版本");
                ToastService.Show("已是最新版本", $"当前 {BuildInfo.Tag}，没有发现更新的 Release。",
                    ToastTone.Success);
            }
        }
        catch (Exception ex)
        {
            LogError("检查更新失败", ex);
            if (ex.Message.Contains("404"))
                ToastService.Show("没有可用的 Release", "仓库还没有发布任何 Release。", ToastTone.Warning);
            else
                ShowNetworkFailureToast("检查更新", ex);
        }
        finally
        {
            CheckUpdateBtn.IsEnabled = true;
        }
    }

    private void Prefetch_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingGeneralSettings) return;
        var mode = (PrefetchBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "parallel";
        PrefetchOrderPanel.Visibility = mode == "custom" ? Visibility.Visible : Visibility.Collapsed;
        try
        {
            SavePrefetchConfig(mode);
        }
        catch (Exception ex)
        {
            LogError("保存设置失败", ex);
        }
    }

    private void SavePrefetchConfig(string mode)
    {
        var cfg = AppConfig.Load();
        cfg.General.Prefetch = mode;
        cfg.General.PrefetchOrder = string.Join(",", _prefetchOrder);
        AppConfig.Save(cfg);
        Log("设置：启动时预取索引 = " +
            ((PrefetchBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? mode));
    }

    private void PrefetchOrderUp_Click(object sender, RoutedEventArgs e) => MovePrefetchOrder(sender, -1);

    private void PrefetchOrderDown_Click(object sender, RoutedEventArgs e) => MovePrefetchOrder(sender, 1);

    private void MovePrefetchOrder(object sender, int delta)
    {
        if (_loadingGeneralSettings) return;
        if (sender is not Button { Tag: string tag } || !int.TryParse(tag, out var index)) return;
        var target = index + delta;
        if (target < 0 || target >= _prefetchOrder.Count) return;

        (_prefetchOrder[index], _prefetchOrder[target]) = (_prefetchOrder[target], _prefetchOrder[index]);
        RefreshPrefetchOrderUi();
        try
        {
            SavePrefetchConfig("custom");
        }
        catch (Exception ex)
        {
            LogError("保存设置失败", ex);
        }
    }

    private void LoadPrefetchOrder(string? value)
    {
        var known = new[] { "game", "market", "pack" };
        var parsed = (value ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(known.Contains)
            .Distinct()
            .ToList();

        foreach (var key in known)
            if (!parsed.Contains(key)) parsed.Add(key);

        _prefetchOrder.Clear();
        _prefetchOrder.AddRange(parsed);
    }

    private void RefreshPrefetchOrderUi()
    {
        var labels = new[] { PrefetchOrderLabel0, PrefetchOrderLabel1, PrefetchOrderLabel2 };
        for (var i = 0; i < labels.Length && i < _prefetchOrder.Count; i++)
            labels[i].Text = PrefetchName(_prefetchOrder[i]);
    }

    private static string PrefetchName(string key) => key switch
    {
        "market" => "模组市场",
        "pack" => "整合包",
        _ => "游戏本体",
    };

    private void MarketSource_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingGeneralSettings) return;
        var source = (MarketSourceBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "auto";
        try
        {
            var cfg = AppConfig.Load();
            cfg.General.MarketSource = source;
            AppConfig.Save(cfg);
            Log("设置：模组市场索引源 = " +
                ((MarketSourceBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? source));
        }
        catch (Exception ex)
        {
            LogError("保存设置失败", ex);
        }
    }

    private void ApiSource_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingGeneralSettings) return;
        var source = (ApiSourceBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "auto";
        try
        {
            var cfg = AppConfig.Load();
            cfg.General.GithubApiSource = source;
            AppConfig.Save(cfg);
            Log("设置：GitHub 接口源 = " +
                ((ApiSourceBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? source));
        }
        catch (Exception ex)
        {
            LogError("保存设置失败", ex);
        }
    }

    private void VersionGap_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingGeneralSettings) return;
        var raw = (VersionGapBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "1";
        var threshold = ProblemService.NormalizeThreshold(int.TryParse(raw, out var value) ? value : 1);
        try
        {
            var cfg = AppConfig.Load();
            cfg.General.VersionGapThreshold = threshold;
            AppConfig.Save(cfg);
            Log("设置：游戏版本差异告警阈值 = " + threshold);
            if (_selected != null) ApplyModIssues();
        }
        catch (Exception ex)
        {
            LogError("保存设置失败", ex);
        }
    }

    private void ListDisplay_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingGeneralSettings) return;
        var mode = ListDisplaySettings.NormalizeMode(TagOf(ListDisplayModeBox));
        try
        {
            var cfg = AppConfig.Load();
            cfg.General.ListDisplayMode = mode;
            AppConfig.Save(cfg);
            UpdateListPageSizeState();
            Log("设置：列表展示方式 = " + (mode == "all" ? "全部展示" : "分页展示"));
            ApplyListDisplaySettings();
        }
        catch (Exception ex)
        {
            LogError("保存设置失败", ex);
        }
    }

    private void ListPageSize_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingGeneralSettings) return;
        var raw = TagOf(ListPageSizeBox);
        var size = ListDisplaySettings.ClampPageSize(int.TryParse(raw, out var value) ? value : 20);
        try
        {
            var cfg = AppConfig.Load();
            cfg.General.ListPageSize = size;
            AppConfig.Save(cfg);
            Log("设置：列表每页条数 = " + size);
            ApplyListDisplaySettings();
        }
        catch (Exception ex)
        {
            LogError("保存设置失败", ex);
        }
    }

    private void UpdateListPageSizeState()
    {
        if (ListPageSizeCard == null) return;
        var isAll = ListDisplaySettings.NormalizeMode(TagOf(ListDisplayModeBox)) == "all";
        ListPageSizeCard.Visibility = isAll ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>列表展示设置改动后，立刻按新规则重绘下载中心已加载的列表。</summary>
    private void ApplyListDisplaySettings()
    {
        if (_gameAllReleases != null && !_gameLoading) _ = RefreshGameReleasesAsync(1);
        if (_marketAll.Count > 0) ApplyMarketFilter(resetPage: true);
        if (_packLoaded && !_packLoading) _ = RefreshPackAsync(forceReload: true, page: 1);
    }

    private void DownloadSource_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingGeneralSettings) return;
        var source = (DownloadSourceBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "auto";
        try
        {
            var cfg = AppConfig.Load();
            cfg.General.ModDownloadSource = source;
            AppConfig.Save(cfg);
            Log("设置：模组下载源 = " +
                ((DownloadSourceBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? source));
        }
        catch (Exception ex)
        {
            LogError("保存设置失败", ex);
        }
    }

    private void WriteModMeta_Checked(object sender, RoutedEventArgs e)
    {
        if (_loadingGeneralSettings) return;
        try
        {
            var cfg = AppConfig.Load();
            cfg.General.WriteModMetadata = WriteModMetaCheck.IsChecked == true;
            AppConfig.Save(cfg);
            Log("设置：补全信息写回模组包 = " + (cfg.General.WriteModMetadata ? "开" : "关"));
        }
        catch (Exception ex)
        {
            LogError("保存设置失败", ex);
        }
    }

    private void NeoIsolate_Checked(object sender, RoutedEventArgs e)
    {
        if (_loadingGeneralSettings) return;
        try
        {
            var cfg = AppConfig.Load();
            cfg.General.NeoIsolateStorage = NeoIsolateCheck.IsChecked == true;
            AppConfig.Save(cfg);
            Log("设置：注入 ModLoader 时隔离 Mod 存储 = " + (cfg.General.NeoIsolateStorage ? "开" : "关"));
        }
        catch (Exception ex)
        {
            LogError("保存设置失败", ex);
        }
    }

    // ---------- 设置分类导航 ----------

    /// <summary>进入某个设置分类；不传参数表示回到分类首页。路径可多级，用 / 分隔。</summary>
    private void NavigateSettings(params string[] path)
    {
        _settingsPath.Clear();
        if (path != null) _settingsPath.AddRange(path.Where(p => p.Length > 0));

        SettingsRootPanel.Visibility = Visibility.Collapsed;
        SettingsNetworkPanel.Visibility = Visibility.Collapsed;
        SettingsDataPanel.Visibility = Visibility.Collapsed;
        SettingsModInfoPanel.Visibility = Visibility.Collapsed;
        SettingsProblemPanel.Visibility = Visibility.Collapsed;
        SettingsBrowserPanel.Visibility = Visibility.Collapsed;
        SettingsAppearancePanel.Visibility = Visibility.Collapsed;
        SettingsListPanel.Visibility = Visibility.Collapsed;
        SettingsVersionPanel.Visibility = Visibility.Collapsed;

        var panel = SettingsPanelForPath();
        panel.Visibility = Visibility.Visible;
        BuildSettingsBreadcrumb();
        SettingsDescText.Text = SettingsDescription();
        SettingsScroll.ScrollToTop();

        if (_settingsPath.Count == 0) UiAnimations.Fade(SettingsRootPanel, 0.5, 1, 150);
        else UiAnimations.ShowPage(panel);
    }

    private FrameworkElement SettingsPanelForPath()
    {
        return string.Join("/", _settingsPath) switch
        {
            "网络下载" => SettingsNetworkPanel,
            "数据与索引" => SettingsDataPanel,
            "数据与索引/模组信息" => SettingsModInfoPanel,
            "界面与外观/列表与分页" => SettingsListPanel,
            "问题检查" => SettingsProblemPanel,
            "游戏浏览器" => SettingsBrowserPanel,
            "界面与外观" => SettingsAppearancePanel,
            "版本信息" => SettingsVersionPanel,
            _ => SettingsRootPanel,
        };
    }

    private string SettingsDescription()
    {
        var key = string.Join("/", _settingsPath);
        return key switch
        {
            "" => "选择一个分类查看相关设置。",
            "网络下载" => "下载安装包与访问 GitHub 接口时使用的线路，失败会自动回退。",
            "数据与索引" => "模组市场索引的拉取地址与时机，以及模组信息写回。",
            "数据与索引/模组信息" => "是否把索引里补全的作者 / 主页写回模组包。",
            "界面与外观/列表与分页" => "下载中心版本、整合包与模组市场列表的展示方式与每页条数，修改后立即生效。",
            "问题检查" => "「可能存在问题」里版本差异告警的敏感度。",
            "游戏浏览器" => "打开游戏页使用的浏览器与关页停服行为，修改后下次启动游戏生效。",
            "界面与外观" => "主题、主题色、玩家头像、UI 美化包、副标题、过渡动画与列表分页，修改后立即生效。",
            "版本信息" => "当前启动器的版本、提交与构建时间，以及启动时自动检测与手动检查更新。",
            _ => "",
        };
    }

    private void BuildSettingsBreadcrumb()
    {
        SettingsCrumbPanel.Children.Clear();

        if (_settingsPath.Count == 0)
        {
            SettingsCrumbPanel.Children.Add(new TextBlock
            {
                Text = "设置",
                FontSize = 17,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
            });
            return;
        }

        AddSettingsCrumb("设置", "", false);
        var prefix = new List<string>();
        for (var i = 0; i < _settingsPath.Count; i++)
        {
            prefix.Add(_settingsPath[i]);
            SettingsCrumbPanel.Children.Add(new TextBlock
            {
                Text = "›",
                Foreground = (Brush)FindResource("MutedBrush"),
                FontSize = 15,
                Margin = new Thickness(5, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
            AddSettingsCrumb(_settingsPath[i], string.Join("/", prefix), i == _settingsPath.Count - 1);
        }
    }

    private void AddSettingsCrumb(string text, string path, bool current)
    {
        var button = new Button
        {
            Content = text,
            Style = (Style)FindResource("LinkButton"),
            FontSize = 17,
            FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal,
            Tag = path,
            VerticalAlignment = VerticalAlignment.Center,
        };
        button.Click += SettingsCrumb_Click;
        SettingsCrumbPanel.Children.Add(button);
    }

    private void SettingsCrumb_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string raw) return;
        NavigateSettings(raw.Length == 0 ? Array.Empty<string>() : raw.Split('/'));
    }

    private void SettingsCategory_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string category || category.Length == 0) return;
        NavigateSettings(category.Split('/'));
    }

    private void Theme_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingGeneralSettings) return;
        var mode = (ThemeBox.SelectedItem as ComboBoxItem)?.Tag as string ?? ThemeService.ModeSystem;
        try
        {
            ThemeService.SetMode(mode);
            Log("设置：界面主题 = " +
                ((ThemeBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? mode));
        }
        catch (Exception ex)
        {
            LogError("切换主题失败", ex);
        }
    }

    private void Animation_Checked(object sender, RoutedEventArgs e)
    {
        if (_loadingGeneralSettings) return;
        var enabled = AnimationCheck.IsChecked == true;
        UiAnimations.Enabled = enabled;
        try
        {
            var cfg = AppConfig.Load();
            cfg.General.ShowAnimations = enabled;
            AppConfig.Save(cfg);
            Log("设置：界面过渡动画 = " + (enabled ? "开" : "关"));
        }
        catch (Exception ex)
        {
            LogError("保存设置失败", ex);
        }
    }

    // ---------- 设置：消息浮窗 ----------

    private static string NormalizeToastPosition(string? value) => (value ?? string.Empty).Trim() switch
    {
        "leftTop" => "leftTop",
        "topCenter" => "topCenter",
        "rightTop" => "rightTop",
        "leftBottom" => "leftBottom",
        "bottomCenter" => "bottomCenter",
        _ => "rightBottom",
    };

    private void UpdateToastValueText()
    {
        // XAML 初始化阶段滑块会先触发一次 ValueChanged，此时后面的文本框还没创建
        if (ToastSecondsText == null || ToastMaxText == null) return;
        ToastSecondsText.Text = (int)Math.Round(ToastSecondsSlider.Value) + " 秒";
        ToastMaxText.Text = (int)Math.Round(ToastMaxSlider.Value) + " 条";
    }

    private void ToastPosition_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Primitives.ToggleButton tile) return;
        if (!IsLoaded || _loadingGeneralSettings) return;

        // 六格互斥：点已选中的那格也保持选中
        foreach (var other in ToastPositionTiles.Children.OfType<System.Windows.Controls.Primitives.ToggleButton>())
            other.IsChecked = ReferenceEquals(other, tile);

        var position = NormalizeToastPosition(tile.Tag as string);
        try
        {
            var cfg = AppConfig.Load();
            if (cfg.General.ToastPosition == position) return;
            cfg.General.ToastPosition = position;
            AppConfig.Save(cfg);
            ToastService.ReloadSettings();
            Log("设置：消息浮窗位置 = " + position);
        }
        catch (Exception ex)
        {
            LogError("保存设置失败", ex);
        }
    }

    private void ToastSeconds_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateToastValueText();
        if (!IsLoaded || _loadingGeneralSettings) return;

        var seconds = (int)Math.Round(ToastSecondsSlider.Value);
        try
        {
            var cfg = AppConfig.Load();
            if (cfg.General.ToastSeconds == seconds) return;
            cfg.General.ToastSeconds = seconds;
            AppConfig.Save(cfg);
            ToastService.ReloadSettings();
            Log("设置：消息浮窗停留时长 = " + seconds + " 秒");
        }
        catch (Exception ex)
        {
            LogError("保存设置失败", ex);
        }
    }

    private void ToastMax_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateToastValueText();
        if (!IsLoaded || _loadingGeneralSettings) return;

        var max = (int)Math.Round(ToastMaxSlider.Value);
        try
        {
            var cfg = AppConfig.Load();
            if (cfg.General.ToastMax == max) return;
            cfg.General.ToastMax = max;
            AppConfig.Save(cfg);
            ToastService.ReloadSettings();
            Log("设置：消息浮窗同时显示条数 = " + max);
        }
        catch (Exception ex)
        {
            LogError("保存设置失败", ex);
        }
    }

    private void ToastPreview_Click(object sender, RoutedEventArgs e)
    {
        ToastService.Show("消息浮窗预览",
            "副标题最多显示两行，超出会省略；进度条随剩余时间匀速收缩，点卡片本身可打开详情面板。",
            ToastTone.Info, null, null, ShowToastPreviewDetail);
    }

    private void ShowToastPreviewDetail() =>
        ShowToastDetail("消息浮窗详情",
            "这里就是「详情」面板：浮窗上的按钮既可以把内容放到这层全屏遮罩里，"
            + "也可以像以前一样打开独立窗口。按 Esc 或点遮罩关闭。");

    /// <summary>把长文本放进浮窗的「详情」全屏面板。</summary>
    private static void ShowToastDetail(string title, string text)
    {
        var block = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13,
            LineHeight = 22,
        };
        block.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        ToastService.ShowPanel(title, block);
    }

    /// <summary>浮窗按钮用：打开文件所在目录。</summary>
    private static void OpenContainingFolder(string path)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            PlatformServices.Links.OpenPath(dir);
        }
        catch (Exception ex)
        {
            LogService.Error("打开目录失败", ex);
        }
    }

    private void AutoUpdateCheck_Checked(object sender, RoutedEventArgs e)
    {
        if (_loadingGeneralSettings) return;
        var enabled = AutoUpdateCheck.IsChecked == true;
        try
        {
            var cfg = AppConfig.Load();
            cfg.General.AutoCheckUpdate = enabled;
            AppConfig.Save(cfg);
            Log("设置：启动时自动检测更新 = " + (enabled ? "开" : "关"));
        }
        catch (Exception ex)
        {
            LogError("保存设置失败", ex);
        }
    }

    // ---------- 设置：启动器副标题 ----------

    private void SubtitleCustom_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loadingGeneralSettings) return;
        SaveSubtitle(SubtitleCustomBox.Text.Trim());
    }

    private void SaveSubtitle(string value)
    {
        try
        {
            var cfg = AppConfig.Load();
            cfg.General.Subtitle = value;
            AppConfig.Save(cfg);
            ApplySubtitle(value);
            Log("设置：启动器副标题 = " + (value.Length == 0 ? "（默认）" : value));
        }
        catch (Exception ex)
        {
            LogError("保存设置失败", ex);
        }
    }

    private void ApplySubtitle(string? value)
    {
        SubtitleText.Text = SubtitleTextHelper.Resolve(value);
        SubtitleText.Visibility = Visibility.Visible;
    }

    // ---------- 设置：主题色 ----------

    private void UpdateAccentControls(string? hex)
    {
        var cfg = AppConfig.Load();
        var rgb = ParseAccent(hex);
        var (h, _, l) = rgb.ToHsl();

        AccentHueSlider.Value = Math.Round(h);
        AccentLightnessSlider.Value = Math.Round(l * 100);
        AccentSaturationSlider.Value = Math.Clamp(cfg.General.ThemeAccentSaturation, 0, 100);
        UpdateAccentHslTexts();
        UpdateAccentPreview(hex, cfg.General.ThemeAccentSaturation);
    }

    private void UpdateAccentHslTexts()
    {
        AccentHueText.Text = (int)Math.Round(AccentHueSlider.Value) + "°";
        AccentSaturationText.Text = (int)Math.Round(AccentSaturationSlider.Value) + "%";
        AccentLightnessText.Text = (int)Math.Round(AccentLightnessSlider.Value) + "%";
    }

    /// <summary>按当前滑块组合生成主色：色相 / 亮度取滑块，基础饱和度沿用已存颜色的色相饱和度。</summary>
    private RgbColor AccentColorFromSliders()
    {
        var stored = ParseAccent(AppConfig.Load().General.ThemeAccentColor);
        var (_, s, _) = stored.ToHsl();
        return RgbColor.FromHsl(AccentHueSlider.Value, s, AccentLightnessSlider.Value / 100.0);
    }

    /// <summary>预览色块用最终强调色（含对比度与饱和度处理），与界面实际显示一致。</summary>
    private void UpdateAccentPreview(string? accentHex, int saturation)
    {
        var hex = accentHex ?? AppConfig.Load().General.ThemeAccentColor;
        var shown = ThemeService.PreviewAccent(hex, saturation);
        if (!RgbColor.TryParse(shown, out var rgb)) rgb = ParseAccent(hex);
        var brush = new SolidColorBrush(Color.FromRgb(rgb.R, rgb.G, rgb.B));
        AccentColorButton.Background = brush;
        AccentColorButton.BorderBrush = brush;
        AccentColorText.Text = rgb.ToArgbHex();
    }

    private static RgbColor ParseAccent(string? hex)
    {
        if (RgbColor.TryParse(hex, out var rgb)) return rgb;
        RgbColor.TryParse(ThemePaletteBuilder.DefaultAccentColor, out rgb);
        return rgb;
    }

    private void AccentColor_Click(object sender, RoutedEventArgs e)
    {
        if (_loadingGeneralSettings) return;
        var cfg = AppConfig.Load();
        var picked = AccentColorDialog.Show(Window.GetWindow(this), ParseAccent(cfg.General.ThemeAccentColor));
        if (picked == null) return;

        try
        {
            cfg = AppConfig.Load();
            cfg.General.ThemeAccentColor = picked.Value.ToArgbHex();
            // 新选的颜色按推荐的鲜艳度显示，滑块回到 100%
            cfg.General.ThemeAccentSaturation = 100;
            AppConfig.Save(cfg);
            UpdateAccentControls(cfg.General.ThemeAccentColor);
            ThemeService.Reapply();
            Log("设置：主题主色 = " + cfg.General.ThemeAccentColor);
        }
        catch (Exception ex)
        {
            LogError("保存主题主色失败", ex);
        }
    }

    /// <summary>恢复默认配色：清空自定义主色与饱和度。</summary>
    private void AccentReset_Click(object sender, RoutedEventArgs e)
    {
        if (_loadingGeneralSettings) return;
        try
        {
            var cfg = AppConfig.Load();
            cfg.General.ThemeAccentColor = string.Empty;
            cfg.General.ThemeAccentSaturation = 100;
            AppConfig.Save(cfg);
            UpdateAccentControls(string.Empty);
            ThemeService.Reapply();
            Log("设置：主题主色已恢复默认");
        }
        catch (Exception ex)
        {
            LogError("恢复默认主题色失败", ex);
        }
    }

    private void AccentHsl_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingGeneralSettings) return;
        UpdateAccentHslTexts();

        var dragging = AccentHueSlider.IsMouseCaptureWithin ||
                       AccentSaturationSlider.IsMouseCaptureWithin ||
                       AccentLightnessSlider.IsMouseCaptureWithin;

        // 饱和度滑块是独立的比例设置（100 = 推荐鲜艳度），不影响色相 / 亮度
        if (ReferenceEquals(sender, AccentSaturationSlider))
        {
            var percent = (int)Math.Round(AccentSaturationSlider.Value);
            UpdateAccentPreview(null, percent);
            if (!dragging) SaveAccentSaturation(percent);
            return;
        }

        var hex = AccentColorFromSliders().ToArgbHex();
        UpdateAccentPreview(hex, (int)Math.Round(AccentSaturationSlider.Value));
        if (!dragging) SaveAccentColor(hex);
    }

    private void AccentHsl_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_loadingGeneralSettings) return;
        if (ReferenceEquals(sender, AccentSaturationSlider)) SaveAccentSaturation((int)Math.Round(AccentSaturationSlider.Value));
        else SaveAccentColor(AccentColorFromSliders().ToArgbHex());
    }

    private void SaveAccentColor(string hex)
    {
        try
        {
            var cfg = AppConfig.Load();
            if (string.Equals(cfg.General.ThemeAccentColor, hex, StringComparison.OrdinalIgnoreCase)) return;
            cfg.General.ThemeAccentColor = hex;
            AppConfig.Save(cfg);
            ThemeService.Reapply();
            Log("设置：主题主色 = " + hex);
        }
        catch (Exception ex)
        {
            LogError("保存主题主色失败", ex);
        }
    }

    private void SaveAccentSaturation(int percent)
    {
        try
        {
            var cfg = AppConfig.Load();
            if (cfg.General.ThemeAccentSaturation == percent) return;
            cfg.General.ThemeAccentSaturation = percent;
            AppConfig.Save(cfg);
            ThemeService.Reapply();
            Log("设置：主题主色饱和度 = " + percent + "%");
        }
        catch (Exception ex)
        {
            LogError("保存主题主色饱和度失败", ex);
        }
    }

    // ---------- 设置：关页检测时间参数 ----------

    private void TimingSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        // XAML 加载阶段设置 Minimum 会把 Value 从 0 纠偏，此时其余控件还没创建
        if (_loadingGeneralSettings || !TimingControlsReady) return;
        UpdateTimingTexts();
        if (AnyTimingSliderDragging()) return;
        SaveTiming();
    }

    private void TimingSlider_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_loadingGeneralSettings || !TimingControlsReady) return;
        SaveTiming();
    }

    private bool TimingControlsReady =>
        HeartbeatIntervalSlider != null && HeartbeatTimeoutSlider != null &&
        FirstGraceSlider != null && CloseDebounceSlider != null &&
        HeartbeatIntervalText != null && HeartbeatTimeoutText != null &&
        FirstGraceText != null && CloseDebounceText != null;

    private bool AnyTimingSliderDragging() =>
        HeartbeatIntervalSlider.IsMouseCaptureWithin ||
        HeartbeatTimeoutSlider.IsMouseCaptureWithin ||
        FirstGraceSlider.IsMouseCaptureWithin ||
        CloseDebounceSlider.IsMouseCaptureWithin;

    private void UpdateTimingTexts()
    {
        if (!TimingControlsReady) return;
        HeartbeatIntervalText.Text = (int)Math.Round(HeartbeatIntervalSlider.Value) + " 秒";
        HeartbeatTimeoutText.Text = (int)Math.Round(HeartbeatTimeoutSlider.Value) + " 秒";
        FirstGraceText.Text = (int)Math.Round(FirstGraceSlider.Value) + " 秒";
        CloseDebounceText.Text = (int)Math.Round(CloseDebounceSlider.Value) + " 秒";
    }

    private void LoadTimingControls(GeneralSettings general)
    {
        HeartbeatIntervalSlider.Value = Math.Clamp(general.HeartbeatSeconds, 1, 30);
        HeartbeatTimeoutSlider.Value = Math.Clamp(general.HeartbeatTimeoutSeconds, 5, 180);
        FirstGraceSlider.Value = Math.Clamp(general.FirstHeartbeatGraceSeconds, 5, 600);
        CloseDebounceSlider.Value = Math.Clamp(general.CloseDebounceSeconds, 0, 60);
        UpdateTimingTexts();
    }

    private void SaveTiming()
    {
        if (!TimingControlsReady) return;
        try
        {
            var cfg = AppConfig.Load();
            var heartbeat = (int)Math.Round(HeartbeatIntervalSlider.Value);
            var timeout = (int)Math.Round(HeartbeatTimeoutSlider.Value);
            var grace = (int)Math.Round(FirstGraceSlider.Value);
            var debounce = (int)Math.Round(CloseDebounceSlider.Value);
            if (cfg.General.HeartbeatSeconds == heartbeat &&
                cfg.General.HeartbeatTimeoutSeconds == timeout &&
                cfg.General.FirstHeartbeatGraceSeconds == grace &&
                cfg.General.CloseDebounceSeconds == debounce) return;

            cfg.General.HeartbeatSeconds = heartbeat;
            cfg.General.HeartbeatTimeoutSeconds = timeout;
            cfg.General.FirstHeartbeatGraceSeconds = grace;
            cfg.General.CloseDebounceSeconds = debounce;
            AppConfig.Save(cfg);
            Log($"设置：关页检测 心跳 {heartbeat}s / 超时 {timeout}s / 宽限 {grace}s / 防抖 {debounce}s");
        }
        catch (Exception ex)
        {
            LogError("保存关页检测设置失败", ex);
        }
    }

    // ---------- 设置：游戏浏览器 ----------

    private void BrowserMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingGeneralSettings) return;
        var mode = (BrowserModeBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "profile";
        if (mode == "custom" && !IsBrowserPathValid(BrowserExeBox.Text))
        {
            // 先选「自定义浏览器」时还没有 exe：直接弹出选择框，避免和「浏览…」按钮互相卡住
            if (!PickBrowserExecutable())
            {
                RestoreBrowserModeSelection(AppConfig.Load().General.BrowserMode);
                return;
            }
        }

        try
        {
            var cfg = AppConfig.Load();
            cfg.General.BrowserMode = mode;
            AppConfig.Save(cfg);
            ToastService.Show("浏览器设置已保存", "下次启动游戏时生效。", ToastTone.Success);
            Log("设置：游戏浏览器承载方式 = " +
                ((BrowserModeBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? mode));
            UpdateBrowserCustomState();
        }
        catch (Exception ex)
        {
            LogError("保存设置失败", ex);
        }
    }

    private void ClosePage_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingGeneralSettings) return;
        var behavior = (ClosePageBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "close";
        try
        {
            var cfg = AppConfig.Load();
            cfg.General.ClosePageBehavior = behavior;
            AppConfig.Save(cfg);
            Log("设置：关闭游戏页面时 = " +
                ((ClosePageBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? behavior));
        }
        catch (Exception ex)
        {
            LogError("保存设置失败", ex);
        }
    }

    private void RestoreBrowserModeSelection(string? mode)
    {
        _loadingGeneralSettings = true;
        try
        {
            BrowserModeBox.SelectedItem = BrowserModeBox.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(i => (i.Tag as string) == NormalizeBrowserMode(mode));
            if (BrowserModeBox.SelectedItem == null) BrowserModeBox.SelectedIndex = 0;
        }
        finally
        {
            _loadingGeneralSettings = false;
        }
        UpdateBrowserCustomState();
    }

    private void BrowseBrowserExe_Click(object sender, RoutedEventArgs e)
    {
        PickBrowserExecutable();
    }

    /// <summary>弹出文件选择框；选中并保存后返回 true，取消返回 false。</summary>
    private bool PickBrowserExecutable()
    {
        var path = PlatformServices.FilePicker.PickFile(
            "选择浏览器可执行文件", "可执行文件 (*.exe)|*.exe|所有文件 (*.*)|*.*");
        if (path == null) return false;
        BrowserExeBox.Text = path;
        SaveBrowserExecutable(path);
        UpdateBrowserCustomState();
        return true;
    }

    private void BrowserExe_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loadingGeneralSettings) return;
        var path = BrowserExeBox.Text.Trim();
        if (path.Length > 0 && !File.Exists(path))
        {
            AppDialog.Warn("浏览器路径不存在：\n" + path + "\n\n请重新选择，或清空后改用其它承载方式。", "游戏浏览器");
            _loadingGeneralSettings = true;
            BrowserExeBox.Text = AppConfig.Load().General.BrowserExecutable ?? string.Empty;
            _loadingGeneralSettings = false;
            return;
        }
        SaveBrowserExecutable(path);
    }

    private void SaveBrowserExecutable(string path)
    {
        try
        {
            var cfg = AppConfig.Load();
            cfg.General.BrowserExecutable = path;
            AppConfig.Save(cfg);
            ToastService.Show("浏览器设置已保存", "下次启动游戏时生效。", ToastTone.Success);
            Log("设置：自定义浏览器路径 = " + (path.Length == 0 ? "（空）" : path));
        }
        catch (Exception ex)
        {
            LogError("保存设置失败", ex);
        }
    }

    private void BrowserArgs_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loadingGeneralSettings) return;
        try
        {
            var cfg = AppConfig.Load();
            cfg.General.BrowserArguments = BrowserArgsBox.Text.Trim();
            AppConfig.Save(cfg);
            ToastService.Show("浏览器设置已保存", "下次启动游戏时生效。", ToastTone.Success);
            Log("设置：自定义浏览器参数已更新");
        }
        catch (Exception ex)
        {
            LogError("保存设置失败", ex);
        }
    }

    private void BrowserProfile_Checked(object sender, RoutedEventArgs e)
    {
        if (_loadingGeneralSettings) return;
        try
        {
            var cfg = AppConfig.Load();
            cfg.General.BrowserUseProfile = BrowserProfileCheck.IsChecked == true;
            AppConfig.Save(cfg);
            Log("设置：自定义浏览器独立 Profile = " + (cfg.General.BrowserUseProfile ? "开" : "关"));
        }
        catch (Exception ex)
        {
            LogError("保存设置失败", ex);
        }
    }

    private void UpdateBrowserCustomState()
    {
        var custom = (BrowserModeBox.SelectedItem as ComboBoxItem)?.Tag as string == "custom";
        BrowserExeBox.IsEnabled = custom;
        BrowserArgsBox.IsEnabled = custom;
        BrowserProfileCheck.IsEnabled = custom;
        BrowseBrowserExeBtn.IsEnabled = custom;
    }

    private static bool IsBrowserPathValid(string? path) =>
        !string.IsNullOrWhiteSpace(path) && File.Exists(path.Trim());

    private static string NormalizeBrowserMode(string? mode) => (mode ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "default" => "default",
        "custom" => "custom",
        _ => "profile",
    };

    private void ResetLayout_Click(object sender, RoutedEventArgs e)
    {
        PaneSplitter.RestoreDefaults(this);
        Log("设置：已恢复默认界面布局尺寸");
        ToastService.Show("布局已恢复默认", "各分区回到设计比例，拖动结果已清除。", ToastTone.Success);
    }

}
