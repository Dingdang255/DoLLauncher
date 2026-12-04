namespace DoLLauncher.Maui.Controls;

/// <summary>
/// 旁路线程轮询操作方给出的进度来源，把「子操作 + 百分比」实时推给遮罩。
/// </summary>
public sealed class ProgressWatcher : IDisposable
{
    private readonly Func<(string Stage, double Fraction)> _sample;
    private readonly Action<string, double> _update;
    private readonly System.Threading.Timer _timer;
    private string _lastStage = string.Empty;
    private double _lastValue = -1;

    public ProgressWatcher(Func<(string Stage, double Fraction)> sample, Action<string, double> update,
        int intervalMs = 120)
    {
        _sample = sample;
        _update = update;
        _timer = new System.Threading.Timer(_ => Poll(), null, intervalMs, intervalMs);
    }

    private void Poll()
    {
        try
        {
            var (stage, fraction) = _sample();
            if (string.IsNullOrEmpty(stage)) return;
            if (stage == _lastStage && Math.Abs(fraction - _lastValue) < 0.004) return;

            _lastStage = stage;
            _lastValue = fraction;
            MainThread.BeginInvokeOnMainThread(() => _update(stage, fraction));
        }
        catch
        {
            // 采样期间操作对象可能已被释放，忽略即可。
        }
    }

    public void Dispose() => _timer.Dispose();
}
