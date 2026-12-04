using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DoLLauncher.Services.Neo;

/// <summary>两端的预览 / 结果文案，保证 WPF 与 Android 描述一致。</summary>
public static class NeoPresenter
{
    /// <summary>注入前的确认文案：版本、表来源、启动体、补丁、注入项、体积与原始备份文件名。</summary>
    public static string Plan(NeoInstallPlan plan)
    {
        var sb = new StringBuilder();
        sb.AppendLine("游戏版本 " + Short(plan.GameVersion) +
                      (plan.VersionName.Length > 0 ? "（" + plan.VersionName + "）" : string.Empty) +
                      " · 引擎 " + Short(plan.EngineVersion));
        sb.AppendLine("版本表 " + plan.TableSourceText + (plan.IsVerified ? "（已验证）" : "（未验证）") +
                      (plan.Generic ? " · 未收录，使用通用规则" : string.Empty));
        sb.AppendLine("启动体 " + plan.BootText + " · i10n " + (plan.I10nMode == "injected" ? "注入" : "已存在"));

        var applied = plan.Patches.Count(p => p.Status == NeoPatchStatus.Applied);
        var already = plan.Patches.Count(p => p.Status == NeoPatchStatus.Already);
        var skipped = plan.Patches.Count(p => p.Status is NeoPatchStatus.Missing or NeoPatchStatus.Ambiguous);
        sb.AppendLine("文本补丁 " + plan.Patches.Count + " 条（应用 " + applied + " / 已存在 " + already +
                      (skipped > 0 ? " / 跳过 " + skipped : string.Empty) + "）");

        sb.AppendLine("内置 UI 包 " + plan.PackCount + " 个 · 加载器 Neo " + Short(plan.LoaderNeoVersion) +
                      "（内部 " + Short(plan.LoaderInternalVersion) + "）");
        sb.AppendLine(plan.IsolateStorage
            ? "Mod 存储 独立命名空间 " + plan.StorageNamespace
            : "Mod 存储 与旧版共用（可能加载到旧版残留模组）");
        sb.AppendLine("输出 " + Size(plan.OutputSize) + "（" + Signed(plan.DeltaSize) + "）");
        sb.AppendLine("原始文件会保留为 " + Path.GetFileName(plan.OriginalPath) + "，可随时恢复原版。");

        foreach (var warning in plan.Warnings) sb.AppendLine("· " + warning);
        sb.AppendLine();
        sb.Append("注入后需要重启游戏才会生效，确定继续吗？");
        return sb.ToString().TrimEnd();
    }

    /// <summary>注入成功后的结果文案。</summary>
    public static string Result(NeoInstallResult result)
    {
        var sb = new StringBuilder();
        sb.AppendLine("已注入 ModLoader Neo。");
        sb.AppendLine("加载器 Neo " + Short(result.Manifest.Loader.Version.Neo) +
                      "（内部 " + Short(result.Manifest.Loader.Version.Internal) + "）");
        sb.AppendLine("输出 " + Size(result.OutputSize) + " · 耗时 " + (result.DurationMs / 1000.0).ToString("F1") + " 秒");
        sb.AppendLine("清单 " + Path.GetFileName(result.ManifestPath));
        sb.AppendLine("原始备份 " + Path.GetFileName(result.OriginalPath));
        foreach (var warning in result.Warnings) sb.AppendLine("· " + warning);
        sb.AppendLine();
        sb.Append("重启该版本即可在游戏内看到 Mod 管理器。");
        return sb.ToString().TrimEnd();
    }

    /// <summary>逐条补丁与自检明细，供长文本查看界面使用。</summary>
    public static IReadOnlyList<string> PlanDetails(NeoInstallPlan plan)
    {
        var lines = new List<string>
        {
            "版本表：" + plan.TablePath,
            "锚点：" + plan.AnchorStrategy + " @" + plan.AnchorOffset,
            "补丁明细：",
        };

        if (plan.Patches.Count == 0) lines.Add("  （无）");
        foreach (var patch in plan.Patches) lines.Add("  " + patch.Id + " = " + patch.StatusText);

        lines.Add("自检：");
        foreach (var check in plan.Checks.Checks) lines.Add("  " + check.Key + " = " + (check.Value ? "ok" : "failed"));
        return lines;
    }

    private static string Short(string? value) => string.IsNullOrWhiteSpace(value) ? "未知" : value!;

    private static string Size(long bytes) => bytes >= 1024 * 1024
        ? (bytes / 1024.0 / 1024.0).ToString("F1") + " MB"
        : (bytes / 1024.0).ToString("F0") + " KB";

    private static string Signed(long bytes) => (bytes >= 0 ? "+" : "-") + Size(System.Math.Abs(bytes));
}
