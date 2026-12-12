using DoLLauncher.Core.Ui;

namespace DoLLauncher.Maui;

/// <summary>
/// Fluent System Icons（MIT）字形常量，配合 FluentIcons 字体在 Label 上显示图标。
/// 码位统一由 <see cref="AppIcons"/> 维护，WPF 与 Android 共用同一份清单；
/// 这里保留原类名与常量名，供现有 XAML 的 <c>{x:Static local:IconGlyph.Xxx}</c> 继续使用。
/// </summary>
public static class IconGlyph
{
    public const string Play = AppIcons.Play;
    public const string Stop = AppIcons.Stop;
    public const string Add = AppIcons.Add;
    public const string AddCircle = AppIcons.AddCircle;
    public const string Dismiss = AppIcons.Dismiss;
    public const string CheckmarkCircle = AppIcons.CheckmarkCircle;
    public const string ArrowDownload = AppIcons.ArrowDownload;
    public const string ArrowImport = AppIcons.ArrowImport;
    public const string ArrowClockwise = AppIcons.ArrowClockwise;
    public const string Settings = AppIcons.Settings;
    public const string Archive = AppIcons.Archive;
    public const string Box = AppIcons.Box;
    public const string Bug = AppIcons.Bug;
    public const string DeveloperBoard = AppIcons.DeveloperBoard;
    public const string Book = AppIcons.Book;
    public const string Delete = AppIcons.Delete;
    public const string Copy = AppIcons.Copy;
    public const string FolderOpen = AppIcons.FolderOpen;
    public const string Folder = AppIcons.Folder;
    public const string PuzzlePiece = AppIcons.PuzzlePiece;
    public const string Save = AppIcons.Save;
    public const string Info = AppIcons.Info;
    public const string Warning = AppIcons.Warning;
    public const string ChevronRight = AppIcons.ChevronRight;
    public const string Apps = AppIcons.Apps;
    public const string Window = AppIcons.Window;
    public const string Storage = AppIcons.Storage;
    public const string Database = AppIcons.Database;
    public const string Notebook = AppIcons.Notebook;
    public const string PaintBrush = AppIcons.PaintBrush;
    public const string QuestionCircle = AppIcons.QuestionCircle;
    public const string Shield = AppIcons.Shield;
    public const string Share = AppIcons.Share;
    public const string Gauge = AppIcons.Gauge;
    public const string Wrench = AppIcons.Wrench;
    public const string Globe = AppIcons.Globe;
    public const string Person = AppIcons.Person;
    public const string Clock = AppIcons.Clock;
    public const string ErrorCircle = AppIcons.ErrorCircle;
    public const string Beaker = AppIcons.Beaker;
    public const string Document = AppIcons.Document;
    public const string List = AppIcons.List;
    public const string Edit = AppIcons.Edit;
}
