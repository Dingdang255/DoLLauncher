namespace DoLLauncher.Services;

/// <summary>
/// 操作方维护的进度来源：记录当前子操作与完成比例，由旁路线程轮询读取。
/// </summary>
public sealed class WorkProgress
{
    private readonly object _gate = new();
    private string _stage = string.Empty;
    private long _done;
    private long _total;
    private double _start;
    private double _span;

    /// <summary>切换到新的子操作；start / span 是它在总进度中占的区间。</summary>
    public void Stage(string stage, long total = 0, double start = 0, double span = 1)
    {
        lock (_gate)
        {
            _stage = stage;
            _done = 0;
            _total = total;
            _start = start;
            _span = span;
        }
    }

    /// <summary>当前子操作内已完成的数量。</summary>
    public void Advance(long count = 1)
    {
        lock (_gate) _done += count;
    }

    /// <summary>直接给出总完成度（0~1），用于底层只能回调整体比例的场景。</summary>
    public void Report(double fraction, string? stage = null)
    {
        lock (_gate)
        {
            if (!string.IsNullOrEmpty(stage)) _stage = stage;
            _done = 0;
            _total = 0;
            _start = Math.Clamp(fraction, 0, 1);
            _span = 0;
        }
    }

    /// <summary>当前子操作与总完成度，供旁路线程采样。</summary>
    public (string Stage, double Fraction) Snapshot()
    {
        lock (_gate)
        {
            var ratio = _total > 0 ? Math.Clamp(_done / (double)_total, 0, 1) : 0;
            return (_stage, Math.Clamp(_start + _span * ratio, 0, 1));
        }
    }
}
