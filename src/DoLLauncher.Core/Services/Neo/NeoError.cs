using System;

namespace DoLLauncher.Services.Neo;

/// <summary>注入流程的失败原因，与界面文案一一对应。</summary>
public enum NeoErrorCode
{
    Busy,
    NoHtml,
    FileTooLarge,
    VersionUnknown,
    AlreadyLoader,
    EngineMissing,
    EngineUnsupported,
    AnchorMissing,
    PatchMissing,
    PatchAmbiguous,
    I10nMissing,
    PackMissing,
    LoaderCorrupt,
    WriteFailed,
    VerifyFailed,
    RestoreMissing,
}

/// <summary>注入流程中止。Message 是可直接展示的中文文案。</summary>
public sealed class NeoException : Exception
{
    public NeoException(NeoErrorCode code, string? detail = null, Exception? inner = null)
        : base(NeoErrorText.Describe(code, detail), inner)
    {
        Code = code;
        Detail = detail ?? string.Empty;
    }

    public NeoErrorCode Code { get; }
    public string Detail { get; }

    /// <summary>错误码原名，写日志与 manifest 用。</summary>
    public string CodeName => NeoErrorText.Name(Code);
}

/// <summary>错误码与文案。</summary>
public static class NeoErrorText
{
    public static string Name(NeoErrorCode code) => code switch
    {
        NeoErrorCode.Busy => "BUSY",
        NeoErrorCode.NoHtml => "NO_HTML",
        NeoErrorCode.FileTooLarge => "FILE_TOO_LARGE",
        NeoErrorCode.VersionUnknown => "VERSION_UNKNOWN",
        NeoErrorCode.AlreadyLoader => "ALREADY_LOADER",
        NeoErrorCode.EngineMissing => "ENGINE_MISSING",
        NeoErrorCode.EngineUnsupported => "ENGINE_UNSUPPORTED",
        NeoErrorCode.AnchorMissing => "ANCHOR_MISSING",
        NeoErrorCode.PatchMissing => "PATCH_MISSING",
        NeoErrorCode.PatchAmbiguous => "PATCH_AMBIGUOUS",
        NeoErrorCode.I10nMissing => "I10N_MISSING",
        NeoErrorCode.PackMissing => "PACK_MISSING",
        NeoErrorCode.LoaderCorrupt => "LOADER_CORRUPT",
        NeoErrorCode.WriteFailed => "WRITE_FAILED",
        NeoErrorCode.VerifyFailed => "VERIFY_FAILED",
        NeoErrorCode.RestoreMissing => "RESTORE_MISSING",
        _ => code.ToString().ToUpperInvariant(),
    };

    public static string Describe(NeoErrorCode code, string? detail = null)
    {
        var extra = string.IsNullOrWhiteSpace(detail) ? string.Empty : "（" + detail + "）";
        return code switch
        {
            NeoErrorCode.Busy => "该版本正在运行，请先停止游戏再注入。",
            NeoErrorCode.NoHtml => "版本目录里没有找到 Degrees of Lewdity.html。",
            NeoErrorCode.FileTooLarge => "文件过大，可能不是游戏 HTML。",
            NeoErrorCode.VersionUnknown => "没能识别出游戏版本，无法选择适配规则。",
            NeoErrorCode.AlreadyLoader => "该版本已带 ModLoader，无需注入。",
            NeoErrorCode.EngineMissing => "没找到 script-sugarcube 引擎脚本，可能不是完整的游戏 HTML。",
            NeoErrorCode.EngineUnsupported => "该版本的启动体布局未被适配规则覆盖，为保证安全已中止（原文件未改动）。",
            NeoErrorCode.AnchorMissing => "没找到注入锚点（script-libraries），可能是非标准构建。",
            NeoErrorCode.PatchMissing => "必要补丁锚点缺失：" + (detail ?? "未知") + "。",
            NeoErrorCode.PatchAmbiguous => "必要补丁锚点命中多处：" + (detail ?? "未知") + "。",
            NeoErrorCode.I10nMissing => "缺少 i10n 补丁资源。",
            NeoErrorCode.PackMissing => "缺少 Mod 管理器 UI 包。",
            NeoErrorCode.LoaderCorrupt => "加载器资源异常，无法内嵌" + extra + "。",
            NeoErrorCode.WriteFailed => "写入失败：" + (detail ?? "未知原因") + "。",
            NeoErrorCode.VerifyFailed => "注入后校验未通过（" + (detail ?? "未知项") + "），已回滚。",
            NeoErrorCode.RestoreMissing => "没有找到可用于恢复的原始备份。",
            _ => "未知错误" + extra + "。",
        };
    }
}
