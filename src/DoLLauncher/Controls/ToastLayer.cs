using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DoLLauncher.Services;
using AppIcons = DoLLauncher.Core.Ui.AppIcons;

namespace DoLLauncher.Controls;

/// <summary>
/// 消息浮窗宿主：叠在主窗口最上层，按栈方式摆放多条浮窗，负责入栈 / 出栈动画、倒计时进度条
/// 与可选的操作按钮、详情面板。空白区域不拦截鼠标，只有浮窗和面板本身可点。
/// </summary>
public sealed class ToastLayer : Canvas
{
    private const double CardWidth = 340;
    private const double EdgeMargin = 18;
    private const double Gap = 10;
    private const double EnterOffset = 24;

    /// <summary>一条浮窗的运行时状态。</summary>
    private sealed class Entry
    {
        public Border Card = null!;
        public TranslateTransform Slide = null!;
        public Border Fill = null!;
        public double Total;
        public double Remaining;
        public double Height;
        public bool Closing;
    }

    private readonly List<Entry> _entries = new();
    private bool _frameHooked;
    private DateTime _lastFrame;
    private string _position = "rightBottom";
    private int _maxCount = 6;
    private double _defaultSeconds = 4;
    private Grid? _panel;

    public ToastLayer()
    {
        Background = null;
        ClipToBounds = false;
        // 空白处没有背景画刷，命中测试会穿透到下层界面
        SizeChanged += (_, _) =>
        {
            UpdatePanelBounds();
            Relayout(false);
        };
    }

    // ---------- 对外入口 ----------

    /// <summary>进栈一条浮窗；相同标题 + 副标题的重复消息只重置倒计时，不再叠加。</summary>
    public void Enqueue(ToastRequest request)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.InvokeAsync(() => Enqueue(request));
            return;
        }

        ReadSettings();

        // 超出上限时先淘汰最早的一条（离屏幕边缘最远的那条）
        while (_entries.Count >= _maxCount && _entries.Count > 0)
            Dismiss(_entries[0], true);

        var seconds = Math.Clamp(request.Seconds ?? (int)Math.Round(_defaultSeconds), 1, 30);
        var entry = Build(request, seconds);
        Children.Add(entry.Card);

        entry.Card.Measure(new Size(CardWidth, double.PositiveInfinity));
        entry.Height = entry.Card.DesiredSize.Height;
        _entries.Add(entry);

        // 新卡片直接落到最靠近屏幕边缘的一格，再滑入；已有卡片动画上移
        Relayout(true);
        PlayEnter(entry);
        HookFrame();

        // 首次显示时窗口可能还没完成布局，等一帧再摆一次位置
        if (ActualHeight <= 0) Dispatcher.InvokeAsync(() => Relayout(false));
    }

    /// <summary>重新读取配置（位置、条数上限、默认停留时长）并立即重排已有浮窗。</summary>
    public void ReloadSettings()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.InvokeAsync(ReloadSettings);
            return;
        }
        ReadSettings();
        Relayout(true);
    }

    /// <summary>清空全部浮窗与详情面板。</summary>
    public void Clear()
    {
        foreach (var entry in _entries.ToList()) Dismiss(entry, false);
        ClosePanel();
    }

    /// <summary>全屏遮罩 + 居中面板，用于浮窗按钮打开「详情」这类内容。</summary>
    public void ShowPanel(string title, UIElement content, double width = 560)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.InvokeAsync(() => ShowPanel(title, content, width));
            return;
        }

        ClosePanel();
        if (ActualWidth <= 0 || ActualHeight <= 0) return;

        var overlay = new Grid
        {
            Width = ActualWidth,
            Height = ActualHeight,
            Background = Brushes.Transparent,
            Focusable = true,
        };

        var dim = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)),
        };
        overlay.Children.Add(dim);

        var titleText = new TextBlock
        {
            Text = title,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        titleText.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

        var header = new Grid { Margin = new Thickness(18, 14, 12, 10) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(titleText);

        var closeHolder = MakeGlyphTarget(AppIcons.Dismiss, "关闭", ClosePanel);
        Grid.SetColumn(closeHolder, 1);
        header.Children.Add(closeHolder);

        var separator = new Border { Height = 1 };
        separator.SetResourceReference(Border.BackgroundProperty, "BorderBrush");

        var body = new ScrollViewer
        {
            Content = content,
            Padding = new Thickness(18, 12, 18, 16),
            MaxHeight = Math.Max(160, ActualHeight * 0.62),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        // 内容本身可以滚动查看全文，不要再挂「显示不全」悬停提示，否则提示会盖住正文
        TextToolTip.SetDisabled(body, true);

        var stack = new StackPanel();
        stack.Children.Add(header);
        stack.Children.Add(separator);
        stack.Children.Add(body);

        var card = new Border
        {
            Width = Math.Min(width, Math.Max(280, ActualWidth - 80)),
            MaxHeight = Math.Max(200, ActualHeight - 96),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            Child = stack,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        card.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        var skin = SkinService.DialogBackgroundBrush;
        if (skin != null) card.Background = skin;
        else card.SetResourceReference(Border.BackgroundProperty, "CardBrush");
        overlay.Children.Add(card);

        Canvas.SetLeft(overlay, 0);
        Canvas.SetTop(overlay, 0);
        Children.Add(overlay);
        _panel = overlay;

        dim.MouseLeftButtonUp += (_, _) => ClosePanel();
        overlay.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            ClosePanel();
            e.Handled = true;
        };

        // 键盘焦点给面板，Esc 才能生效
        overlay.Focus();

        if (UiAnimations.Active)
        {
            overlay.BeginAnimation(UIElement.OpacityProperty, FadeIn(0, 1, 140, EasingMode.EaseOut));
            card.Opacity = 1;
            card.BeginAnimation(UIElement.OpacityProperty, FadeIn(0, 1, 160, EasingMode.EaseOut));
        }
    }

    /// <summary>关闭详情面板。</summary>
    public void ClosePanel()
    {
        var panel = _panel;
        if (panel == null) return;
        _panel = null;

        if (!UiAnimations.Active)
        {
            Children.Remove(panel);
            return;
        }

        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(140))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
        };
        fade.Completed += (_, _) => RemovePanel(panel);
        panel.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private void RemovePanel(Grid panel)
    {
        try { Children.Remove(panel); } catch { }
    }

    private void UpdatePanelBounds()
    {
        if (_panel == null) return;
        _panel.Width = Math.Max(0, ActualWidth);
        _panel.Height = Math.Max(0, ActualHeight);
    }

    // ---------- 配置 ----------

    private void ReadSettings()
    {
        var general = AppConfig.Load().General;
        _position = NormalizePosition(general.ToastPosition);
        _maxCount = Math.Clamp(general.ToastMax, 3, 8);
        _defaultSeconds = Math.Clamp(general.ToastSeconds, 2, 10);
    }

    private static string NormalizePosition(string? value) => (value ?? string.Empty).Trim() switch
    {
        "leftTop" => "leftTop",
        "topCenter" => "topCenter",
        "rightTop" => "rightTop",
        "leftBottom" => "leftBottom",
        "bottomCenter" => "bottomCenter",
        _ => "rightBottom",
    };

    /// <summary>是否靠上排布：靠上时新卡片贴顶、已有卡片整体下移。</summary>
    private bool IsTop => _position is "leftTop" or "topCenter" or "rightTop";

    // ---------- 卡片构建 ----------

    private Entry Build(ToastRequest request, double seconds)
    {
        var entry = new Entry { Total = seconds, Remaining = seconds };

        var toneKey = ToneBrush(request.Tone);
        var glyph = string.IsNullOrWhiteSpace(request.Glyph) ? DefaultGlyph(request.Tone) : request.Glyph!;

        var icon = new TextBlock
        {
            Text = glyph,
            FontFamily = IconFont.Family,
            FontSize = 17,
            Margin = new Thickness(0, 2, 10, 0),
            VerticalAlignment = VerticalAlignment.Top,
        };
        icon.SetResourceReference(TextBlock.ForegroundProperty, toneKey);

        var texts = new StackPanel
        {
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var title = new TextBlock
        {
            Text = request.Title,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        texts.Children.Add(title);

        if (!string.IsNullOrWhiteSpace(request.Subtitle))
        {
            var subtitle = new TextBlock
            {
                Text = request.Subtitle,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxHeight = 34,
                Margin = new Thickness(0, 3, 0, 0),
            };
            subtitle.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            texts.Children.Add(subtitle);
        }

        var side = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Top,
        };
        if (request.Actions != null)
        {
            foreach (var action in request.Actions)
                side.Children.Add(MakeActionChip(action, () => Dismiss(entry, true)));
        }
        side.Children.Add(MakeGlyphTarget(AppIcons.Dismiss, "关闭", () => Dismiss(entry, true)));

        var content = new Grid { Margin = new Thickness(13, 11, 9, 9) };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.Children.Add(icon);
        Grid.SetColumn(texts, 1);
        content.Children.Add(texts);
        Grid.SetColumn(side, 2);
        content.Children.Add(side);

        var fill = new Border
        {
            CornerRadius = new CornerRadius(1),
            RenderTransformOrigin = new Point(0, 0.5),
            RenderTransform = new ScaleTransform(1, 1),
        };
        fill.SetResourceReference(Border.BackgroundProperty, toneKey);
        entry.Fill = fill;

        var track = new Border
        {
            Height = 2,
            Margin = new Thickness(13, 0, 13, 10),
            CornerRadius = new CornerRadius(1),
            Child = fill,
        };
        track.SetResourceReference(Border.BackgroundProperty, "ProgressTrackBrush");

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.Children.Add(content);
        Grid.SetRow(track, 1);
        root.Children.Add(track);

        var slide = new TranslateTransform();
        var press = new ScaleTransform(1, 1);
        entry.Slide = slide;

        var card = new Border
        {
            Width = CardWidth,
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Child = root,
            RenderTransform = new TransformGroup { Children = { press, slide } },
            RenderTransformOrigin = new Point(0.5, 0.5),
            // 不用 DropShadowEffect：WPF 的位图效果会把整张卡片（含文字）降采样再模糊，
            // 看起来就是「糊」；改用描边 + 实心卡片底来表现层次。
            SnapsToDevicePixels = true,
            UseLayoutRounding = true,
        };
        card.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        var skin = SkinService.DialogBackgroundBrush;
        if (skin != null) card.Background = skin;
        else card.SetResourceReference(Border.BackgroundProperty, "CardBrush");
        // Ideal 排版在 100% 缩放下会让小字号发虚，浮窗文字改用 Display
        TextOptions.SetTextFormattingMode(card, TextFormattingMode.Display);
        card.MouseLeave += (_, _) => AnimatePress(press, 1, 150);
        card.PreviewMouseLeftButtonDown += (_, _) => AnimatePress(press, 0.985, 110);
        card.PreviewMouseLeftButtonUp += (_, _) => AnimatePress(press, 1, 150);

        // 点卡片主体 = 这条浮窗的默认动作（可为空）；关闭按钮与操作按钮已各自处理，不会冒泡到这里
        if (request.OnClick != null)
        {
            card.Cursor = Cursors.Hand;
            card.MouseLeftButtonUp += (_, e) =>
            {
                var onClick = request.OnClick;
                if (onClick == null) return;
                e.Handled = true;
                try { onClick(); }
                catch (Exception ex) { LogService.Error("消息浮窗点击动作执行失败", ex); }
                Dismiss(entry, true);
            };
        }

        entry.Card = card;
        return entry;
    }

    private static string ToneBrush(ToastTone tone) => tone switch
    {
        ToastTone.Success => "SuccessBrush",
        ToastTone.Warning => "WarnBrush",
        ToastTone.Error => "DangerBrush",
        _ => "AccentBrush",
    };

    private static string DefaultGlyph(ToastTone tone) => tone switch
    {
        ToastTone.Success => AppIcons.CheckmarkCircle,
        ToastTone.Warning => AppIcons.Warning,
        ToastTone.Error => AppIcons.ErrorCircle,
        _ => AppIcons.Info,
    };

    /// <summary>浮窗右上角的图标按钮（关闭等）。</summary>
    private static Border MakeGlyphTarget(string glyph, string tooltip, Action onClick)
    {
        var icon = new TextBlock
        {
            Text = glyph,
            FontFamily = IconFont.Family,
            FontSize = 13,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        icon.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");

        var host = new Border
        {
            Width = 22,
            Height = 22,
            Margin = new Thickness(2, 0, 0, 0),
            CornerRadius = new CornerRadius(6),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            ToolTip = tooltip,
            Child = icon,
        };
        host.MouseEnter += (_, _) => icon.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        host.MouseLeave += (_, _) => icon.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        host.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            onClick();
        };
        return host;
    }

    /// <summary>浮窗上的文字按钮，默认走主题色。</summary>
    private static Border MakeActionChip(ToastAction action, Action onClick)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };

        if (!string.IsNullOrWhiteSpace(action.Glyph))
        {
            var glyph = new TextBlock
            {
                Text = action.Glyph,
                FontFamily = IconFont.Family,
                FontSize = 12,
                Margin = new Thickness(0, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            glyph.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            row.Children.Add(glyph);
        }

        var text = new TextBlock
        {
            Text = action.Text,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
        };
        text.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        row.Children.Add(text);

        var chip = new Border
        {
            Padding = new Thickness(8, 3, 8, 3),
            Margin = new Thickness(4, 0, 0, 0),
            CornerRadius = new CornerRadius(6),
            Cursor = Cursors.Hand,
            Child = row,
            VerticalAlignment = VerticalAlignment.Center,
        };
        chip.SetResourceReference(Border.BackgroundProperty, "AccentPaleBrush");
        chip.MouseEnter += (_, _) => chip.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
        chip.MouseLeave += (_, _) => chip.SetResourceReference(Border.BackgroundProperty, "AccentPaleBrush");
        chip.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            try { action.Invoke?.Invoke(); }
            catch (Exception ex) { LogService.Error("消息浮窗按钮执行失败", ex); }
            onClick();
        };
        return chip;
    }

    // ---------- 布局 ----------

    private void Relayout(bool animate)
    {
        if (_entries.Count == 0 || ActualHeight <= 0) return;

        var top = IsTop;
        var y = top ? EdgeMargin : ActualHeight - EdgeMargin;
        // 倒序摆放：最新的一条最贴近所贴的边（底部位置贴底，顶部位置贴顶）
        for (var i = _entries.Count - 1; i >= 0; i--)
        {
            var entry = _entries[i];
            entry.Card.Measure(new Size(CardWidth, double.PositiveInfinity));
            entry.Height = entry.Card.DesiredSize.Height;
            if (top)
            {
                Place(entry.Card, LeftFor(CardWidth), y, animate);
                y += entry.Height + Gap;
            }
            else
            {
                y -= entry.Height;
                Place(entry.Card, LeftFor(CardWidth), y, animate);
                y -= Gap;
            }
        }
    }

    private double LeftFor(double width) => _position switch
    {
        "leftTop" or "leftBottom" => EdgeMargin,
        "topCenter" or "bottomCenter" => Math.Max(EdgeMargin, (ActualWidth - width) / 2),
        _ => Math.Max(EdgeMargin, ActualWidth - width - EdgeMargin),
    };

    private static void Place(FrameworkElement card, double left, double top, bool animate)
    {
        // 位置取整到整像素，否则文字落在半像素上会被重采样发虚
        left = Math.Round(left);
        top = Math.Round(top);

        var current = Canvas.GetTop(card);
        Canvas.SetLeft(card, left);
        card.BeginAnimation(Canvas.TopProperty, null);
        Canvas.SetTop(card, top);

        if (!animate || !UiAnimations.Active || double.IsNaN(current) || Math.Abs(current - top) < 0.5)
            return;

        card.BeginAnimation(Canvas.TopProperty, new DoubleAnimation(current, top,
            TimeSpan.FromMilliseconds(260))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop,
        });
    }

    // ---------- 入栈 / 出栈动画 ----------

    private void PlayEnter(Entry entry)
    {
        var card = entry.Card;
        var slide = entry.Slide;

        // 基准值即最终状态，动画只做过渡；这样动画结束后不会回弹
        card.Opacity = 1;
        slide.X = 0;
        slide.Y = 0;
        if (!UiAnimations.Active) return;

        card.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1,
            TimeSpan.FromMilliseconds(200))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop,
        });

        if (_position == "bottomCenter")
        {
            slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(EnterOffset, 0,
                TimeSpan.FromMilliseconds(280))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop,
            });
            return;
        }

        if (_position == "topCenter")
        {
            slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-EnterOffset, 0,
                TimeSpan.FromMilliseconds(280))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop,
            });
            return;
        }

        var fromLeft = _position is "leftTop" or "leftBottom";
        var offset = fromLeft ? -(CardWidth + EnterOffset) : CardWidth + EnterOffset;
        slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(offset, 0,
            TimeSpan.FromMilliseconds(320))
        {
            // 「位置弹跳缓出」：收尾时轻微过冲再回位
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.25 },
            FillBehavior = FillBehavior.Stop,
        });
    }

    private void Dismiss(Entry entry, bool animate)
    {
        if (entry.Closing) return;
        entry.Closing = true;
        _entries.Remove(entry);
        Relayout(animate);

        if (!animate || !UiAnimations.Active)
        {
            Children.Remove(entry.Card);
            return;
        }

        // 透明度用 EaseOut 并在开头就把不透明度压下去，肉眼看消失得更快
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(150))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
        };
        fade.Completed += (_, _) =>
        {
            try { Children.Remove(entry.Card); } catch { }
        };
        entry.Card.BeginAnimation(UIElement.OpacityProperty, fade);
        // 贴底的栈向上收拢，贴顶的栈向下收拢
        entry.Slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, IsTop ? 14 : -14,
            TimeSpan.FromMilliseconds(200))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
        });
    }

    private static void AnimatePress(ScaleTransform scale, double target, int milliseconds)
    {
        if (!UiAnimations.Active)
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            scale.ScaleX = target;
            scale.ScaleY = target;
            return;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(milliseconds);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(target, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(target, duration) { EasingFunction = ease });
    }

    private static DoubleAnimation FadeIn(double from, double to, int milliseconds, EasingMode mode) =>
        new(from, to, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = new CubicEase { EasingMode = mode },
        };

    // ---------- 倒计时 ----------

    /// <summary>逐帧驱动进度条：比 DispatcherTimer 更顺滑，没有明显的一格一格变短。</summary>
    private void HookFrame()
    {
        if (_frameHooked) return;
        _frameHooked = true;
        _lastFrame = DateTime.UtcNow;
        CompositionTarget.Rendering += OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = DateTime.UtcNow;
        var delta = (now - _lastFrame).TotalSeconds;
        _lastFrame = now;
        if (delta <= 0) return;
        if (delta > 0.25) delta = 0.25;

        for (var i = _entries.Count - 1; i >= 0; i--)
        {
            var entry = _entries[i];
            if (entry.Closing) continue;
            entry.Remaining -= delta;

            var ratio = entry.Total <= 0 ? 0 : Math.Clamp(entry.Remaining / entry.Total, 0, 1);
            if (entry.Fill.RenderTransform is ScaleTransform scale) scale.ScaleX = ratio;

            if (entry.Remaining <= 0) Dismiss(entry, true);
        }

        if (_entries.Count == 0 && _panel == null)
        {
            CompositionTarget.Rendering -= OnFrame;
            _frameHooked = false;
        }
    }
}
