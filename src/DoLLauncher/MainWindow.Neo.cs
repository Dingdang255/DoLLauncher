using System;
using System.Threading.Tasks;
using System.Windows;
using DoLLauncher.Models;
using DoLLauncher.Services;
using DoLLauncher.Services.Neo;

namespace DoLLauncher;

/// <summary>ModLoader Neo 注入：按钮状态、预览、执行与恢复。</summary>
public partial class MainWindow
{
    /// <summary>版本详情刷新后异步探测当前版本的加载器状态（读大文件不放 UI 线程）。</summary>
    private async Task NeoRefreshStatusAsync(VersionInfo? version)
    {
        NeoLoaderBadge.Visibility = Visibility.Collapsed;
        NeoInjectBtn.Visibility = Visibility.Collapsed;
        NeoInjectBtn.IsEnabled = false;
        NeoRestoreBtn.Visibility = Visibility.Collapsed;
        UpdateNeoActionGroup();

        if (version == null || version.IsFileMode) return;

        NeoVersionStatus? status = null;
        try
        {
            status = await Task.Run(() => NeoInstallService.GetStatus(version));
        }
        catch (Exception ex)
        {
            LogError("检测 ModLoader 状态失败", ex);
            return;
        }

        // 探测期间用户切走了：丢弃这次结果
        if (_selected?.Info.Folder != version.Folder) return;

        if (status.LoaderKind != NeoLoaderKind.None)
        {
            if (status.HasLoader)
            {
                NeoLoaderBadgeText.Text = string.IsNullOrEmpty(status.LoaderNeoVersion)
                    ? "ModLoader Neo"
                    : "ModLoader Neo " + status.LoaderNeoVersion;
                NeoLoaderBadge.ToolTip = "该版本已内置 ModLoader Neo，无需再注入";
            }
            else
            {
                NeoLoaderBadgeText.Text = "ModLoader (JML)";
                NeoLoaderBadge.ToolTip = "该版本使用 JML（sugarcube-2-ModLoader，Lyoko-Jeremie），不是 ModLoader Neo";
            }
            NeoLoaderBadge.Visibility = Visibility.Visible;
        }

        NeoInjectBtn.Visibility = status.CanInject ? Visibility.Visible : Visibility.Collapsed;
        NeoInjectBtn.IsEnabled = status.CanInject;
        NeoRestoreBtn.Visibility = status.HasOriginal ? Visibility.Visible : Visibility.Collapsed;
        NeoRestoreBtn.IsEnabled = status.HasOriginal && !status.IsRunning;
        UpdateNeoActionGroup();
    }

    /// <summary>加载器分组只在有可注入 / 可恢复的按钮时显示。</summary>
    private void UpdateNeoActionGroup()
    {
        NeoActionGroup.Visibility =
            NeoInjectBtn.Visibility == Visibility.Visible || NeoRestoreBtn.Visibility == Visibility.Visible
                ? Visibility.Visible
                : Visibility.Collapsed;
    }

    private async void NeoInject_Click(object sender, RoutedEventArgs e)
    {
        var version = _selected?.Info;
        if (version == null || version.IsFileMode) return;

        if (ServerManager.IsRunning(version.Folder))
        {
            AppDialog.Warn(NeoErrorText.Describe(NeoErrorCode.Busy));
            return;
        }

        NeoInjectBtn.IsEnabled = false;
        try
        {
            var isolate = AppConfig.Load().General.NeoIsolateStorage;

            NeoInstallPlan plan;
            try
            {
                plan = await Task.Run(() => NeoInstallService.Plan(version, isolate));
            }
            catch (NeoException ex)
            {
                AppDialog.Error(ex.Message);
                return;
            }
            catch (Exception ex)
            {
                LogError("ModLoader 注入预览失败", ex);
                AppDialog.Error("预览失败：" + ex.Message);
                return;
            }

            if (!plan.Checks.Ok)
            {
                AppDialog.Error("注入前自检未通过：" + plan.Checks.FailedText + "\n已中止，原文件未改动。");
                return;
            }

            if (!AppDialog.Confirm(NeoPresenter.Plan(plan), "注入 ModLoader Neo", "开始注入")) return;

            NeoInstallResult result;
            try
            {
                result = await Task.Run(() => NeoInstallService.Execute(version, isolate));
            }
            catch (NeoException ex)
            {
                AppDialog.Error(ex.Message + "\n原文件未改动。");
                return;
            }
            catch (Exception ex)
            {
                LogError("ModLoader 注入失败", ex);
                AppDialog.Error("注入失败：" + ex.Message);
                return;
            }

            var summary = NeoPresenter.Result(result);
            ToastService.Show("ModLoader Neo 注入完成", "重启该版本即可在游戏内看到 Mod 管理器；点击浮窗可查看注入结果。",
                ToastTone.Success, null, null, () => ShowToastDetail("注入结果", summary));
        }
        finally
        {
            NeoInjectBtn.IsEnabled = true;
            await NeoRefreshStatusAsync(_selected?.Info);
        }
    }

    private async void NeoRestore_Click(object sender, RoutedEventArgs e)
    {
        var version = _selected?.Info;
        if (version == null || version.IsFileMode) return;

        if (ServerManager.IsRunning(version.Folder))
        {
            AppDialog.Warn(NeoErrorText.Describe(NeoErrorCode.Busy));
            return;
        }

        if (!AppDialog.Confirm(
                "将用注入前保留的原始 HTML 覆盖当前文件，当前版本会失去 ModLoader Neo 与内置 Mod 管理器。\n存档与磁盘模组不受影响。",
                "恢复原版", "恢复", danger: true))
            return;

        NeoRestoreBtn.IsEnabled = false;
        try
        {
            await Task.Run(() => NeoInstallService.Restore(version));
            ToastService.Show("已恢复原版 HTML",
                "ModLoader Neo 与内置 Mod 管理器已移除，存档与磁盘模组不受影响。", ToastTone.Success);
        }
        catch (NeoException ex)
        {
            AppDialog.Error(ex.Message);
        }
        catch (Exception ex)
        {
            LogError("恢复原版失败", ex);
            AppDialog.Error("恢复失败：" + ex.Message);
        }
        finally
        {
            NeoRestoreBtn.IsEnabled = true;
            await NeoRefreshStatusAsync(_selected?.Info);
        }
    }
}
