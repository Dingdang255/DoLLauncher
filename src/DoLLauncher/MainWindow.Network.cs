using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Windows;
using System.Windows.Controls;
using DoLLauncher.Services;

namespace DoLLauncher;

/// <summary>
/// 网络相关失败的统一提示：错误浮窗 + 点卡片运行分层网络诊断（环境 → DNS → TCP 443 → TLS/HTTP）。
/// 网络诊断本身只读，不修改任何设置。
/// </summary>
public partial class MainWindow
{
    /// <summary>异常是否属于网络类（含内层异常）。</summary>
    private static bool IsNetworkError(Exception ex)
    {
        for (var current = ex; current != null; current = current.InnerException)
        {
            if (current is HttpRequestException or SocketException or AuthenticationException
                or TimeoutException or TaskCanceledException) return true;
            if (current is IOException io && io.InnerException is SocketException) return true;
            if (LooksLikeNetworkText(current.Message)) return true;
        }
        return false;
    }

    /// <summary>从文本里判断像不像网络错误（下载任务只保留失败文本，拿不到异常对象）。</summary>
    private static bool LooksLikeNetworkText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        string[] markers =
        {
            "超时", "timed out", "timeout", "连接", "网络", "actively refused", "refused",
            "SSL", "TLS", "DNS", "resolve", "Name or service not known", "无法解析",
            "远程服务器返回错误", "connection", "socket", "代理", "proxy",
        };
        foreach (var marker in markers)
            if (text.Contains(marker, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>把异常压成一句可读的原因。</summary>
    private static string DescribeNetworkError(Exception ex)
    {
        for (var current = ex; current != null; current = current.InnerException)
        {
            switch (current)
            {
                case TaskCanceledException or TimeoutException or OperationCanceledException:
                    return "请求超时";
                case AuthenticationException:
                    return "TLS 握手失败，检查系统时间、安全软件或代理证书";
                case SocketException socket:
                    return socket.SocketErrorCode switch
                    {
                        SocketError.HostNotFound => "域名无法解析，检查 DNS 或切换网络",
                        SocketError.ConnectionRefused => "连接被拒绝，线路可能被拦截",
                        SocketError.TimedOut => "连接超时",
                        SocketError.NetworkUnreachable or SocketError.HostUnreachable => "网络不可达",
                        _ => "网络错误：" + socket.SocketErrorCode,
                    };
            }
        }

        var message = (ex.Message ?? string.Empty).Trim();
        if (message.Length > 90) message = message[..90] + "…";
        return message.Length == 0 ? "未知错误" : message;
    }

    /// <summary>网络类失败统一入口：错误浮窗，点卡片跑一次网络诊断；非网络错误只报原因。</summary>
    private void ShowNetworkFailureToast(string operation, Exception ex)
    {
        if (IsNetworkError(ex))
        {
            ToastService.Show(operation + "失败",
                DescribeNetworkError(ex) + " · 点卡片运行网络诊断",
                ToastTone.Error, null, 8,
                () => _ = ShowNetworkDiagnosisAsync(operation));
            return;
        }

        ToastService.Show(operation + "失败", DescribeNetworkError(ex), ToastTone.Error, null, 6);
    }

    /// <summary>高层下载 / 安装失败：任务条目本身已经报过失败就不再重复弹一条。</summary>
    private void ReportDownloadFailure(string operation, Exception ex)
    {
        if (DownloadService.DownloadTasks.Any(t => t.State.StartsWith("失败", StringComparison.Ordinal)))
            return;
        ShowNetworkFailureToast(operation, ex);
    }

    /// <summary>跑一次分层网络诊断，结果放进全屏面板。</summary>
    private async Task ShowNetworkDiagnosisAsync(string operation)
    {
        ToastService.Show("正在运行网络诊断", "依次检测环境、DNS、TCP 443 与 TLS/HTTP，约十几秒。",
            ToastTone.Info, null, 6);
        try
        {
            var report = await NetworkDiagnosticsService.RunAsync();
            ShowNetworkReportPanel(operation, report);
        }
        catch (Exception ex)
        {
            LogError("网络诊断失败", ex);
            ToastService.Show("网络诊断失败", ex.Message, ToastTone.Error, null, 6);
        }
    }

    /// <summary>把已完成的诊断报告放进全屏面板，附一句按可达条数给出的建议。</summary>
    private void ShowNetworkReportPanel(string operation, NetworkDiagnosticsService.Report report)
    {
        var adviceText = report.Reachable > 0
            ? $"共 {report.Reachable}/{report.Total} 条线路可达：说明本机网络基本正常，可在「设置 → 网络下载」切换接口线路后重试；若仍失败，多半是上游临时故障。"
            : "所有线路都不可达：优先检查 DNS / 系统代理 / 安全软件，或换一个网络（如手机热点）后重试；这类情况通常数小时到两天自行恢复。";

        var advise = new TextBlock
        {
            Text = adviceText,
            TextWrapping = TextWrapping.Wrap,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 10),
        };
        advise.SetResourceReference(TextBlock.ForegroundProperty,
            report.Reachable > 0 ? "WarnBrush" : "DangerBrush");

        var detail = new TextBlock
        {
            Text = report.Text,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12.5,
            LineHeight = 20,
        };
        detail.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

        var content = new StackPanel();
        content.Children.Add(advise);
        content.Children.Add(detail);
        ToastService.ShowPanel(operation + " · 网络诊断", content, 620);
    }
}
