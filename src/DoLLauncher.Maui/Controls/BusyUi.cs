namespace DoLLauncher.Maui.Controls;

/// <summary>全屏遮罩里静态说明下方的动态进度文案。</summary>
public static class BusyUi
{
    /// <summary>更新进度文案；percent 为 0~1 时自动补上 (xx%)。</summary>
    public static void ShowDetail(Label? label, bool busy, string? text, double? percent)
    {
        if (label == null) return;
        if (!busy || string.IsNullOrWhiteSpace(text))
        {
            label.IsVisible = false;
            label.Text = string.Empty;
            return;
        }

        label.Text = percent is { } value
            ? $"{text} ({Math.Clamp((int)Math.Round(value * 100), 0, 100)}%)"
            : text;
        label.IsVisible = true;
    }
}
