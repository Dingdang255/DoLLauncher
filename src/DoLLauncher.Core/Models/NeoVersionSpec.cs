using System.Collections.Generic;

namespace DoLLauncher.Models;

/// <summary>上游 versions/&lt;版本&gt;.json 的映射。字段语义见上游 versions/README.md。</summary>
public sealed class NeoVersionSpec
{
    public string Schema { get; set; } = "neo-version/1";
    /// <summary>游戏版本；通用表为 *。</summary>
    public string GameVersion { get; set; } = "*";
    public string VersionName { get; set; } = string.Empty;
    public string EngineVersion { get; set; } = string.Empty;
    /// <summary>是否做过启动冒烟；false 时界面必须提示「未验证」。</summary>
    public bool Verified { get; set; }
    public NeoAnchorSpec Anchor { get; set; } = new();
    public NeoLoaderSpec Loader { get; set; } = new();
    public NeoIntegrateSpec Integrate { get; set; } = new();
    public List<NeoTextPatch> Patches { get; set; } = new();
    public List<string> Notes { get; set; } = new();
}

/// <summary>注入锚点策略。</summary>
public sealed class NeoAnchorSpec
{
    /// <summary>目前只有 script-libraries。</summary>
    public string Strategy { get; set; } = "script-libraries";
    /// <summary>锚点缺失时的回退位置，仅记录；启动器默认不允许回退。</summary>
    public string Fallback { get; set; } = "head";
    public string Note { get; set; } = string.Empty;
}

/// <summary>该表适配的加载器版本区间（仅展示与诊断用）。</summary>
public sealed class NeoLoaderSpec
{
    public string MinNeoVersion { get; set; } = string.Empty;
    public List<string> TestedWith { get; set; } = new();
}

/// <summary>SugarCube 启动体适配规则。</summary>
public sealed class NeoIntegrateSpec
{
    /// <summary>auto：已有 window.mainStart 就跳过；stock-boot：只接受 stock 启动体；none：不适配。</summary>
    public string Mode { get; set; } = "auto";
    /// <summary>sc2-minified / sc2-pretty，按顺序尝试。</summary>
    public List<string> Patterns { get; set; } = new();
    public string Note { get; set; } = string.Empty;
}

/// <summary>一条精确文本补丁。</summary>
public sealed class NeoTextPatch
{
    public string Id { get; set; } = "patch";
    /// <summary>true 时找不到锚点直接中止。</summary>
    public bool Required { get; set; }
    /// <summary>默认 true：命中多处视为异常。</summary>
    public bool Unique { get; set; } = true;
    public string Find { get; set; } = string.Empty;
    public string Replace { get; set; } = string.Empty;
    /// <summary>幂等标记：文本里已有它就跳过。</summary>
    public string Already { get; set; } = string.Empty;
    public string RevertFind { get; set; } = string.Empty;
    public string RevertReplace { get; set; } = string.Empty;
}
