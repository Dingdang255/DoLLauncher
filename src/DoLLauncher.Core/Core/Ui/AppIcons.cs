namespace DoLLauncher.Core.Ui;

/// <summary>
/// Fluent System Icons（MIT）字形常量：WPF 与 Android 两端共用同一套码位，
/// 字体为随包分发的 FluentSystemIcons-Regular.ttf（字体族名 FluentSystemIcons-Regular）。
/// 只收录本应用实际用到的图标，避免到处写裸码位。
/// 每个码位都对应字体里的 <c>ic_fluent_*_24_regular</c> 字形（注释里标注了字形名）。
/// </summary>
public static class AppIcons
{
    // ── 播放 / 运行 ──
    /// <summary>ic_fluent_play_24_regular</summary>
    public const string Play = "\uF606";
    /// <summary>ic_fluent_stop_24_regular</summary>
    public const string Stop = "\uF72B";

    // ── 增删与关闭 ──
    /// <summary>ic_fluent_add_24_regular</summary>
    public const string Add = "\uF10A";
    /// <summary>ic_fluent_add_circle_24_regular</summary>
    public const string AddCircle = "\uF10D";
    /// <summary>ic_fluent_dismiss_24_regular（关闭）</summary>
    public const string Dismiss = "\uF36A";
    /// <summary>ic_fluent_delete_24_regular</summary>
    public const string Delete = "\uF34D";
    /// <summary>ic_fluent_subtract_24_regular（减号 / 移除）</summary>
    public const string Subtract = "\uEBD1";

    // ── 状态 ──
    /// <summary>ic_fluent_checkmark_circle_24_regular（成功）</summary>
    public const string CheckmarkCircle = "\uF299";
    /// <summary>ic_fluent_error_circle_24_regular（错误）</summary>
    public const string ErrorCircle = "\uF3F2";
    /// <summary>ic_fluent_warning_24_regular（警告）</summary>
    public const string Warning = "\uF86A";
    /// <summary>ic_fluent_info_24_regular（信息）</summary>
    public const string Info = "\uF4A4";
    /// <summary>ic_fluent_question_circle_24_regular</summary>
    public const string QuestionCircle = "\uF63E";

    // ── 箭头 / 方向 ──
    /// <summary>ic_fluent_chevron_down_24_regular</summary>
    public const string ChevronDown = "\uF2A4";
    /// <summary>ic_fluent_chevron_up_24_regular</summary>
    public const string ChevronUp = "\uF2B7";
    /// <summary>ic_fluent_chevron_left_24_regular</summary>
    public const string ChevronLeft = "\uF2AB";
    /// <summary>ic_fluent_chevron_right_24_regular</summary>
    public const string ChevronRight = "\uF2B1";
    /// <summary>ic_fluent_arrow_download_24_regular</summary>
    public const string ArrowDownload = "\uF151";
    /// <summary>ic_fluent_arrow_import_24_regular</summary>
    public const string ArrowImport = "\uF15A";
    /// <summary>ic_fluent_arrow_export_ltr_24_regular（导出）</summary>
    public const string ArrowExport = "\uE0C8";
    /// <summary>ic_fluent_arrow_clockwise_24_regular（刷新）</summary>
    public const string ArrowClockwise = "\uF13E";
    /// <summary>ic_fluent_arrow_undo_24_regular（撤销 / 还原）</summary>
    public const string ArrowUndo = "\uF19A";
    /// <summary>ic_fluent_arrow_autofit_width_24_regular（适应窗口）</summary>
    public const string ArrowAutofitWidth = "\uF8CE";

    // ── 设置 / 管理 ──
    /// <summary>ic_fluent_settings_24_regular</summary>
    public const string Settings = "\uF6AA";
    /// <summary>ic_fluent_window_24_regular</summary>
    public const string Window = "\uEE5E";
    /// <summary>ic_fluent_archive_24_regular（备份）</summary>
    public const string Archive = "\uF13A";
    /// <summary>ic_fluent_box_24_regular（整合包 / 整包）</summary>
    public const string Box = "\uE1BC";
    /// <summary>ic_fluent_save_24_regular</summary>
    public const string Save = "\uF680";
    /// <summary>ic_fluent_more_horizontal_24_regular</summary>
    public const string MoreHorizontal = "\uE825";

    // ── 文件与目录 ──
    /// <summary>ic_fluent_folder_24_regular</summary>
    public const string Folder = "\uF419";
    /// <summary>ic_fluent_folder_open_24_regular</summary>
    public const string FolderOpen = "\uF42F";
    /// <summary>ic_fluent_document_24_regular</summary>
    public const string Document = "\uF379";
    /// <summary>ic_fluent_image_24_regular</summary>
    public const string Image = "\uF489";

    // ── 功能页 ──
    /// <summary>ic_fluent_book_24_regular（剧情）</summary>
    public const string Book = "\uF8FE";
    /// <summary>ic_fluent_bug_24_regular（诊断）</summary>
    public const string Bug = "\uE207";
    /// <summary>ic_fluent_globe_24_regular（网络 / 网页）</summary>
    public const string Globe = "\uF45B";
    /// <summary>ic_fluent_link_24_regular</summary>
    public const string Link = "\uF4E5";
    /// <summary>ic_fluent_puzzle_piece_24_regular（模组）</summary>
    public const string PuzzlePiece = "\uE9EA";
    /// <summary>ic_fluent_developer_board_24_regular（加载器 / 注入）</summary>
    public const string DeveloperBoard = "\uF35C";
    /// <summary>ic_fluent_beaker_24_regular</summary>
    public const string Beaker = "\uF1D8";

    // ── 通用工具 ──
    /// <summary>ic_fluent_copy_24_regular</summary>
    public const string Copy = "\uF32C";
    /// <summary>ic_fluent_edit_24_regular</summary>
    public const string Edit = "\uF3DE";
    /// <summary>ic_fluent_list_24_regular</summary>
    public const string List = "\uF4EE";
    /// <summary>ic_fluent_share_24_regular</summary>
    public const string Share = "\uF6B0";
    /// <summary>ic_fluent_shield_24_regular</summary>
    public const string Shield = "\uF6BF";
    /// <summary>ic_fluent_shield_checkmark_24_regular（完整性检查）</summary>
    public const string ShieldCheckmark = "\uEAC9";
    /// <summary>ic_fluent_gauge_24_regular</summary>
    public const string Gauge = "\uF4C8";
    /// <summary>ic_fluent_wrench_24_regular</summary>
    public const string Wrench = "\uF8C1";
    /// <summary>ic_fluent_paint_brush_24_regular（外观 / 美化）</summary>
    public const string PaintBrush = "\uF593";
    /// <summary>ic_fluent_person_24_regular</summary>
    public const string Person = "\uF5BE";
    /// <summary>ic_fluent_clock_24_regular</summary>
    public const string Clock = "\uF2DE";
    /// <summary>ic_fluent_storage_24_regular</summary>
    public const string Storage = "\uF72C";
    /// <summary>ic_fluent_database_24_regular</summary>
    public const string Database = "\uE467";
    /// <summary>ic_fluent_notebook_24_regular</summary>
    public const string Notebook = "\uF570";
    /// <summary>ic_fluent_apps_24_regular</summary>
    public const string Apps = "\uF134";
}
