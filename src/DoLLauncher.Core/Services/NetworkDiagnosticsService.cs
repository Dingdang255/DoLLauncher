using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using DoLLauncher.Models;

namespace DoLLauncher.Services;

/// <summary>
/// 分层网络诊断：环境 → DNS → TCP 443 → TLS/HTTP，分别计时并给出可操作的建议。
/// 只做只读探测，不修改任何网络设置；结果写入诊断包与启动器日志。
/// </summary>
public static class NetworkDiagnosticsService
{
    private static readonly TimeSpan DnsTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan TcpTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan HttpTimeout = TimeSpan.FromSeconds(8);

    private sealed record Target(string Host, string Url, string Label);

    private static readonly Target[] Targets =
    {
        new("api.github.com", "https://api.github.com/", "GitHub 接口（直连）"),
        new("gh-proxy.org", "https://gh-proxy.org/", "GH-Proxy 镜像"),
        new("raw.githubusercontent.com", "https://raw.githubusercontent.com/", "GitHub Raw（直连）"),
    };

    public sealed class Report
    {
        public DateTimeOffset Timestamp { get; init; }
        public string Text { get; init; } = "";
        public int Reachable { get; init; }
        public int Total { get; init; }
        public bool HasFailure => Reachable < Total;
    }

    /// <summary>供诊断包等同步场景使用；内部仍是同一套异步探测。</summary>
    public static string RunSync() => RunAsync().GetAwaiter().GetResult().Text;

    public static async Task<Report> RunAsync(CancellationToken ct = default)
    {
        var started = DateTimeOffset.Now;
        var sb = new StringBuilder();
        sb.AppendLine("== 网络诊断 ==");
        sb.AppendLine($"时间：{started:yyyy-MM-dd HH:mm:ss zzz}");
        sb.AppendLine($"启动器：{typeof(NetworkDiagnosticsService).Assembly.GetName().Version}");
        sb.AppendLine();

        AppendEnvironment(sb);
        sb.AppendLine();

        var results = new List<TargetResult>();
        foreach (var target in Targets)
        {
            ct.ThrowIfCancellationRequested();
            results.Add(await ProbeTargetAsync(target, ct));
        }

        foreach (var result in results)
        {
            sb.AppendLine($"[{result.Label}] {result.Host}");
            foreach (var step in result.Steps) sb.AppendLine("  " + step);
            sb.AppendLine($"  结论：{result.Verdict}");
            sb.AppendLine();
        }

        var reachable = results.Count(r => r.HttpStatus is >= 200 and < 500);
        AppendSuggestions(sb, results, reachable);

        sb.AppendLine();
        sb.AppendLine($"== 结论：{reachable}/{results.Count} 条线路可达 ==");
        var report = new Report
        {
            Timestamp = started,
            Text = sb.ToString().TrimEnd(),
            Reachable = reachable,
            Total = results.Count,
        };

        LogService.Append($"[网络诊断] {report.Reachable}/{report.Total} 条线路可达");
        return report;
    }

    private static void AppendEnvironment(StringBuilder sb)
    {
        sb.AppendLine("== 环境 ==");
        try
        {
            sb.AppendLine($"网络可用：{(NetworkInterface.GetIsNetworkAvailable() ? "是" : "否")}");
        }
        catch
        {
            sb.AppendLine("网络可用：未知");
        }

        try
        {
            var interfaces = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                            n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .Select(n => $"{n.Name}({DescribeType(n.NetworkInterfaceType)})")
                .Distinct()
                .ToList();
            sb.AppendLine($"活动接口：{(interfaces.Count == 0 ? "无" : string.Join("、", interfaces))}");

            var dns = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up)
                .SelectMany(n => n.GetIPProperties().DnsAddresses)
                .Select(a => a.ToString())
                .Distinct()
                .ToList();
            if (dns.Count > 0) sb.AppendLine($"DNS 服务器：{string.Join("、", dns)}");
        }
        catch (Exception ex)
        {
            sb.AppendLine($"网络接口信息读取失败：{ex.Message}");
        }

        sb.AppendLine($"系统代理：{DescribeProxy()}");
        sb.AppendLine($"接口线路设置：{SafeConfigValue(c => c.General.GithubApiSource)}");
    }

    private static async Task<TargetResult> ProbeTargetAsync(Target target, CancellationToken ct)
    {
        var result = new TargetResult(target.Label, target.Host);

        var dnsWatch = Stopwatch.StartNew();
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(DnsTimeout);
            var addresses = await Dns.GetHostAddressesAsync(target.Host, cts.Token);
            dnsWatch.Stop();
            result.DnsOk = addresses.Length > 0;
            result.Steps.Add(result.DnsOk
                ? $"DNS：{string.Join("、", addresses.Take(3).Select(a => a.ToString()))}（{dnsWatch.ElapsedMilliseconds} ms）"
                : "DNS：未解析到地址");
        }
        catch (Exception ex)
        {
            dnsWatch.Stop();
            result.Steps.Add($"DNS：失败（{DescribeException(ex)}，{dnsWatch.ElapsedMilliseconds} ms）");
            result.Verdict = "DNS 解析失败";
            return result;
        }

        var tcpWatch = Stopwatch.StartNew();
        try
        {
            using var client = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TcpTimeout);
            await client.ConnectAsync(target.Host, 443, cts.Token);
            tcpWatch.Stop();
            result.TcpOk = true;
            result.Steps.Add($"TCP 443：连接成功（{tcpWatch.ElapsedMilliseconds} ms）");
        }
        catch (Exception ex)
        {
            tcpWatch.Stop();
            result.Steps.Add($"TCP 443：失败（{DescribeException(ex)}，{tcpWatch.ElapsedMilliseconds} ms）");
            result.Verdict = "TCP 443 连接失败，可能被本地网络或运营商拦截";
            return result;
        }

        var httpWatch = Stopwatch.StartNew();
        try
        {
            using var handler = new SocketsHttpHandler
            {
                UseProxy = false,
                ConnectTimeout = TcpTimeout,
                AutomaticDecompression = DecompressionMethods.All,
            };
            using var http = new HttpClient(handler) { Timeout = HttpTimeout };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("DoLLauncher-Diagnostics/1.0");
            using var request = new HttpRequestMessage(HttpMethod.Get, target.Url);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            httpWatch.Stop();

            result.HttpStatus = (int)response.StatusCode;
            result.Steps.Add($"TLS/HTTP：{(int)response.StatusCode} {response.ReasonPhrase}（{httpWatch.ElapsedMilliseconds} ms）");
            result.Verdict = result.HttpStatus switch
            {
                401 or 403 or 429 => "可连通，但被限流或需要授权（稍后重试或切换镜像）",
                >= 500 => "可连通，但服务端返回错误",
                _ => "正常",
            };
        }
        catch (Exception ex)
        {
            httpWatch.Stop();
            result.Steps.Add($"TLS/HTTP：失败（{DescribeException(ex)}，{httpWatch.ElapsedMilliseconds} ms）");
            result.Verdict = ex is AuthenticationException
                ? "TLS 握手失败，检查系统时间、安全软件或代理证书"
                : "TLS/HTTP 阶段超时或被重置";
        }

        return result;
    }

    private static void AppendSuggestions(StringBuilder sb, List<TargetResult> results, int reachable)
    {
        sb.AppendLine("== 建议 ==");
        var suggestions = new List<string>();

        if (reachable > 0)
        {
            suggestions.Add("至少一条线路可达：若游戏内某个下载/更新失败，可在设置里切换接口或下载线路后重试。");
        }
        else
        {
            if (results.All(r => !r.DnsOk))
                suggestions.Add("所有目标都无法解析：优先检查 DNS，可改用 223.5.5.5、119.29.29.29 或 DoH。");
            else if (results.All(r => r.DnsOk && !r.TcpOk))
                suggestions.Add("域名能解析但 443 连不上：多为本地网络/运营商拦截，尝试切换 WiFi 与移动网络，或开启内置代理线路。");
            else if (results.Any(r => r.Steps.Any(s => s.Contains("TLS/HTTP：失败"))))
                suggestions.Add("TCP 可达但 TLS/HTTP 失败：检查系统时间、安全软件/防火墙以及代理证书。");
            else
                suggestions.Add("所有线路均不可达：可能是临时封锁或上游故障，通常数小时到两天恢复，可稍后重试。");
        }

        var proxy = DescribeProxy();
        if (proxy != "未配置" && !proxy.StartsWith("读取失败", StringComparison.Ordinal))
            suggestions.Add("检测到系统代理/VPN：如果直连正常但代理线路失败，请关闭系统代理后重试。");

        if (results.Any(r => r.HttpStatus is 403 or 429))
            suggestions.Add("接口返回 403/429：GitHub 限流，等待一段时间或切换到镜像线路。");

        foreach (var suggestion in suggestions.Distinct())
            sb.AppendLine("· " + suggestion);
    }

    private static string DescribeException(Exception ex)
    {
        if (ex is OperationCanceledException) return "超时";
        if (ex is SocketException socket)
            return socket.SocketErrorCode switch
            {
                SocketError.HostNotFound => "域名不存在",
                SocketError.ConnectionRefused => "连接被拒绝",
                SocketError.TimedOut => "连接超时",
                SocketError.NetworkUnreachable => "网络不可达",
                _ => socket.SocketErrorCode.ToString(),
            };
        if (ex is AuthenticationException) return "TLS 证书/握手错误";
        if (ex is HttpRequestException http && http.InnerException != null)
            return DescribeException(http.InnerException);
        return ex.Message.Length > 80 ? ex.Message[..80] : ex.Message;
    }

    private static string DescribeType(NetworkInterfaceType type) => type switch
    {
        NetworkInterfaceType.Wireless80211 => "WiFi",
        NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet => "有线",
        NetworkInterfaceType.Ppp => "拨号/VPN",
        NetworkInterfaceType.Tunnel => "隧道/VPN",
        NetworkInterfaceType.Wwanpp or NetworkInterfaceType.Wwanpp2 => "移动网络",
        _ => type.ToString(),
    };

    private static string DescribeProxy()
    {
        try
        {
            var uri = new Uri("https://api.github.com/");
            var proxy = HttpClient.DefaultProxy.GetProxy(uri);
            if (proxy == null || proxy == uri) return "未配置";

            var env = new[] { "HTTPS_PROXY", "https_proxy", "HTTP_PROXY", "http_proxy" }
                .Select(Environment.GetEnvironmentVariable)
                .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
            return env == null ? proxy.ToString() : $"{proxy}（环境变量 {env}）";
        }
        catch (Exception ex)
        {
            return $"读取失败（{ex.Message}）";
        }
    }

    private static string SafeConfigValue(Func<LauncherConfig, string?> selector)
    {
        try
        {
            return selector(AppConfig.Load()) ?? "未设置";
        }
        catch
        {
            return "读取失败";
        }
    }

    private sealed class TargetResult
    {
        public TargetResult(string label, string host)
        {
            Label = label;
            Host = host;
        }

        public string Label { get; }
        public string Host { get; }
        public List<string> Steps { get; } = new();
        public bool DnsOk { get; set; }
        public bool TcpOk { get; set; }
        public int? HttpStatus { get; set; }
        public string Verdict { get; set; } = "未知";
    }
}
