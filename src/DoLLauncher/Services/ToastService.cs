using System.Windows;
using DoLLauncher.Controls;

namespace DoLLauncher.Services;

/// <summary>浮窗语义：只影响图标与进度条颜色。</summary>
public enum ToastTone
{
    Info,
    Success,
    Warning,
    Error,
}

/// <summary>浮窗上的操作按钮；带图标时一般配在已有副标题的长浮窗上，避免与左侧小图标挤在一起。</summary>
public sealed class ToastAction
{
    public string Text { get; init; } = string.Empty;

    /// <summary>图标字形（Fluent System Icons，取 <see cref="DoLLauncher.Core.Ui.AppIcons"/> 里的常量，如 "\uF419"）；一般留空。</summary>
    public string? Glyph { get; init; }

    public Action? Invoke { get; init; }
}

/// <summary>一条消息浮窗的内容与时长。</summary>
public sealed class ToastRequest
{
    public string Title { get; init; } = string.Empty;

    public string? Subtitle { get; init; }

    public ToastTone Tone { get; init; } = ToastTone.Info;

    /// <summary>自定义图标；为空时按语义取默认图标。</summary>
    public string? Glyph { get; init; }

    /// <summary>停留秒数；为空时取设置里的默认值。</summary>
    public int? Seconds { get; init; }

    /// <summary>点击卡片主体的默认动作；为空表示卡片不可点。</summary>
    public Action? OnClick { get; init; }

    public IReadOnlyList<ToastAction>? Actions { get; init; }
}

/// <summary>
/// 消息浮窗入口：非阻断提示统一走这里，确认 / 输入 / 危险操作仍然用 AppDialog。
/// 需要在主窗口构造时调用 <see cref="Attach"/>。
/// </summary>
public static class ToastService
{
    private static ToastLayer? _host;

    public static void Attach(ToastLayer host) => _host = host;

    public static void Show(string title, string? subtitle = null, ToastTone tone = ToastTone.Info,
        string? glyph = null, int? seconds = null, Action? onClick = null,
        params ToastAction[] actions)
    {
        Show(new ToastRequest
        {
            Title = title,
            Subtitle = subtitle,
            Tone = tone,
            Glyph = glyph,
            Seconds = seconds,
            OnClick = onClick,
            Actions = actions.Length == 0 ? null : actions,
        });
    }

    public static void Show(ToastRequest request)
    {
        var host = _host;
        if (host == null)
        {
            // 主窗口还没构造完时的极少数提示：只记日志，不为了提示再弹窗打断启动
            LogService.Warn("消息浮窗宿主未就绪，已忽略：" + request.Title);
            return;
        }
        host.Enqueue(request);
    }

    /// <summary>浮窗按钮打开的全屏遮罩 + 面板。</summary>
    public static void ShowPanel(string title, UIElement content, double width = 560) =>
        _host?.ShowPanel(title, content, width);

    public static void ClosePanel() => _host?.ClosePanel();

    public static void Clear() => _host?.Clear();

    /// <summary>设置里的浮窗选项保存后调用，立即重排已有浮窗。</summary>
    public static void ReloadSettings() => _host?.ReloadSettings();
}
