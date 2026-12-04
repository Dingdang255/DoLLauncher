using System;
using System.Collections.Generic;
using System.Text.Json;
using DoLLauncher.Models;

namespace DoLLauncher.Services.Neo;

/// <summary>单条补丁的执行结果。</summary>
public enum NeoPatchStatus
{
    /// <summary>命中并替换。</summary>
    Applied,
    /// <summary>文本里已有幂等标记，跳过。</summary>
    Already,
    /// <summary>锚点缺失（可选补丁只告警）。</summary>
    Missing,
    /// <summary>锚点命中多处（可选补丁只告警）。</summary>
    Ambiguous,
}

/// <summary>补丁执行报告，写日志与 manifest。</summary>
public sealed class NeoPatchReport
{
    public string Id { get; init; } = string.Empty;
    public NeoPatchStatus Status { get; init; }
    public int Offset { get; init; } = -1;

    public string StatusText => Status switch
    {
        NeoPatchStatus.Applied => "已应用",
        NeoPatchStatus.Already => "已存在",
        NeoPatchStatus.Missing => "锚点缺失",
        NeoPatchStatus.Ambiguous => "锚点不唯一",
        _ => Status.ToString(),
    };

    public string WireName => Status switch
    {
        NeoPatchStatus.Applied => "applied",
        NeoPatchStatus.Already => "already",
        NeoPatchStatus.Missing => "missing",
        NeoPatchStatus.Ambiguous => "ambiguous",
        _ => "unknown",
    };
}

/// <summary>按版本表逐条应用精确文本替换。语义与上游 neo-install.cjs 一致。</summary>
public static class NeoPatcher
{
    public static string Apply(string text, IReadOnlyList<NeoTextPatch>? patches, List<NeoPatchReport> report)
    {
        if (patches == null || patches.Count == 0) return text;

        foreach (var patch in patches)
        {
            var id = string.IsNullOrWhiteSpace(patch.Id) ? "patch" : patch.Id;

            if (patch.Already.Length > 0 && text.Contains(patch.Already, StringComparison.Ordinal))
            {
                report.Add(new NeoPatchReport { Id = id, Status = NeoPatchStatus.Already, Offset = text.IndexOf(patch.Already, StringComparison.Ordinal) });
                continue;
            }

            if (patch.Find.Length == 0)
            {
                if (patch.Required) throw new NeoException(NeoErrorCode.PatchMissing, id);
                report.Add(new NeoPatchReport { Id = id, Status = NeoPatchStatus.Missing });
                continue;
            }

            var at = text.IndexOf(patch.Find, StringComparison.Ordinal);
            if (at < 0)
            {
                if (patch.Required) throw new NeoException(NeoErrorCode.PatchMissing, id);
                report.Add(new NeoPatchReport { Id = id, Status = NeoPatchStatus.Missing });
                continue;
            }

            var second = text.IndexOf(patch.Find, at + patch.Find.Length, StringComparison.Ordinal);
            if (second >= 0 && patch.Unique)
            {
                if (patch.Required) throw new NeoException(NeoErrorCode.PatchAmbiguous, id);
                report.Add(new NeoPatchReport { Id = id, Status = NeoPatchStatus.Ambiguous });
                continue;
            }

            text = text[..at] + patch.Replace + text[(at + patch.Find.Length)..];
            report.Add(new NeoPatchReport { Id = id, Status = NeoPatchStatus.Applied, Offset = at });
        }

        return text;
    }

    /// <summary>把报告序列化成 manifest 里的形态。</summary>
    public static List<Dictionary<string, object?>> ToWire(List<NeoPatchReport> report)
    {
        var list = new List<Dictionary<string, object?>>();
        foreach (var item in report)
        {
            var entry = new Dictionary<string, object?>
            {
                ["id"] = item.Id,
                ["status"] = item.WireName,
            };
            if (item.Offset >= 0) entry["offset"] = item.Offset;
            list.Add(entry);
        }
        return list;
    }
}
