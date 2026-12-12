using System;
using System.Windows;
using System.Windows.Media;

namespace DoLLauncher.Controls;

/// <summary>
/// 图标字体：随包分发的 Fluent System Icons（MIT），与 Android 端 <c>FluentSystemIcons-Regular.ttf</c> 同一份字体。
/// XAML 里用 <c>{DynamicResource IconFont}</c>，C# 里用 <see cref="Family"/>；字形码位见 <see cref="DoLLauncher.Core.Ui.AppIcons"/>。
/// </summary>
public static class IconFont
{
    private static FontFamily? _family;

    /// <summary>
    /// 图标字体族。优先复用 Theme.xaml 里的 <c>IconFont</c> 资源（由 BAML 按所在程序集解析，
    /// 一定能找到内嵌字体）；只有在资源尚未就绪时才自己按 component 限定 URI 构造。
    /// 直接写 <c>pack://application:,,,/Assets/#…</c> 会去入口 exe 找资源，找不到会静默退回系统字体、
    /// 专有区字形全变方框，所以这里必须先走资源。
    /// </summary>
    public static FontFamily Family
    {
        get
        {
            if (_family != null) return _family;

            var fromResources = Application.Current?.TryFindResource("IconFont") as FontFamily;
            if (fromResources != null &&
                fromResources.Source.Contains("FluentSystemIcons", StringComparison.OrdinalIgnoreCase))
                return _family = fromResources;

            return _family = new FontFamily(
                new Uri("pack://application:,,,/DoLLauncher;component/Assets/"), "./#FluentSystemIcons-Regular");
        }
    }
}
