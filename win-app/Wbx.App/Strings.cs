namespace Wbx.App;

/// <summary>
/// Chuỗi UI song ngữ Việt–Anh (P0 #5). Mặc định tiếng Việt (người dùng chính: giáo viên VN),
/// lựa chọn lưu ở lang.txt.
/// shortcut: bảng chuỗi C# thay .resw — app unpackaged không cần MRT/resources.pri; chuyển .resw khi có >2 ngôn ngữ hoặc dịch giả ngoài.
/// </summary>
public static class L
{
    public static bool Vi { get; private set; } = true;
    private static string? _file;

    private static readonly Dictionary<string, (string Vi, string En)> T_ = new()
    {
        ["pen"] = ("Bút · P", "Pen · P"),
        ["highlighter"] = ("Bút dạ quang · H", "Highlighter · H"),
        ["eraser"] = ("Tẩy · E", "Eraser · E"),
        ["undo"] = ("Hoàn tác · Ctrl+Z", "Undo · Ctrl+Z"),
        ["redo"] = ("Làm lại · Ctrl+Y", "Redo · Ctrl+Y"),
        ["clear"] = ("Xoá bảng (hoàn tác được)", "Clear board (undoable)"),
        ["export"] = ("Xuất PNG · Ctrl+E", "Export PNG · Ctrl+E"),
        ["cBlack"] = ("Đen", "Black"),
        ["cRed"] = ("Đỏ", "Red"),
        ["cBlue"] = ("Xanh dương", "Blue"),
        ["cGreen"] = ("Xanh lá", "Green"),
        ["cOrange"] = ("Cam", "Orange"),
        ["cPurple"] = ("Tím", "Purple"),
        ["width"] =("Cỡ nét", "Width"),
        ["fit"] = ("Vừa khung", "Fit"),
        ["fitTip"] = ("Vừa khung · Shift+1", "Fit to screen · Shift+1"),
        ["resetTip"] = ("Về 100% · Shift+0", "Reset to 100% · Shift+0"),
        ["langBtn"] = ("EN", "VI"),
        ["langTip"] = ("Switch to English", "Chuyển sang tiếng Việt"),
        ["autosave"] = ("Lưu tự động", "Autosave"),
        ["editing"] = ("Sửa…", "Editing…"),
        ["saved"] = ("Đã lưu · {0}", "Saved · {0}"),
        ["reloaded"] = ("Đã nạp bản mới hơn từ đĩa", "Loaded newer version from disk"),
        ["saveErr"] = ("Lỗi lưu — bấm Ctrl+S để thử lại", "Save failed — press Ctrl+S to retry"),
        ["newBoard"] = ("Bảng mới {0}", "New board {0}"),
        ["exported"] = ("Đã xuất: {0}", "Exported: {0}"),
        ["exportEmpty"] = ("Bảng trống — không có gì để xuất", "Board is empty — nothing to export"),
        ["exportErr"] = ("Lỗi xuất PNG", "PNG export failed"),
        ["help"] = (
            "P/H/E công cụ · [ ] cỡ nét · Ctrl+Z/Y · Ctrl+S lưu · Ctrl+E xuất PNG · Space+kéo / chuột phải: pan · Ctrl+cuộn: zoom · Shift+1: vừa khung",
            "P/H/E tools · [ ] width · Ctrl+Z/Y · Ctrl+S save · Ctrl+E export PNG · Space+drag / right-drag: pan · Ctrl+wheel: zoom · Shift+1: fit"),
    };

    public static string T(string key) => T_.TryGetValue(key, out var s) ? (Vi ? s.Vi : s.En) : key;
    public static string T(string key, object arg) => string.Format(T(key), arg);

    public static void Init(string dir)
    {
        _file = Path.Combine(dir, "lang.txt");
        try { if (File.Exists(_file)) Vi = File.ReadAllText(_file).Trim() != "en"; }
        catch { /* thiếu/hỏng file → giữ mặc định */ }
    }

    public static void Toggle()
    {
        Vi = !Vi;
        try { if (_file is not null) File.WriteAllText(_file, Vi ? "vi" : "en"); }
        catch { /* không lưu được lựa chọn — vẫn đổi trong phiên */ }
    }
}
