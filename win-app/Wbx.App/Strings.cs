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
        // Thanh công cụ
        ["pen"] = ("Bút · P", "Pen · P"),
        ["highlighter"] = ("Bút dạ quang · H", "Highlighter · H"),
        ["eraser"] = ("Tẩy · E", "Eraser · E"),
        ["select"] = ("Chọn và di chuyển · V", "Select and move · V"),
        ["pickName"] = ("Đã chọn {0} mục", "{0} items selected"),
        ["hand"] = ("Di chuyển bảng · Q", "Pan board · Q"),
        ["style"] = ("Màu và cỡ nét: {0}, {1} pt · M", "Color and size: {0}, {1} pt · M"),
        ["undo"] = ("Hoàn tác · Ctrl+Z", "Undo · Ctrl+Z"),
        ["redo"] = ("Làm lại · Ctrl+Y", "Redo · Ctrl+Y"),
        ["more"] = ("Thêm: bảng, xuất, AI, phím tắt", "More: boards, export, AI, shortcuts"),
        ["exitPresent"] = ("Thoát trình chiếu · F", "Exit presentation · F"),
        ["toolbar"] = ("Công cụ", "Tools"),
        ["selected"] = ("đang chọn", "selected"),

        // Bảng màu & cỡ nét
        ["inkColor"] = ("Màu mực", "Ink color"),
        ["width"] = ("Cỡ nét", "Stroke size"),
        ["eraserWidth"] = ("Cỡ tẩy", "Eraser size"),
        ["sizePt"] = ("Cỡ {0} pt", "Size {0} pt"),
        ["sizeNow"] = ("Cỡ hiện tại: {0} pt", "Current size: {0} pt"),
        ["cBlack"] = ("Đen", "Black"),
        ["cRed"] = ("Đỏ", "Red"),
        ["cBlue"] = ("Xanh dương", "Blue"),
        ["cGreen"] = ("Xanh lá", "Green"),
        ["cOrange"] = ("Cam", "Orange"),
        ["cPurple"] = ("Tím", "Purple"),

        // Menu Thêm
        ["boards"] = ("Danh sách bảng", "Boards"),
        ["newBoardCmd"] = ("Bảng mới", "New board"),
        ["exportCmd"] = ("Xuất PNG", "Export PNG"),
        ["clearCmd"] = ("Xoá bảng", "Clear board"),
        ["recognize"] = ("Nhận diện công thức", "Recognize formula"),
        ["solve"] = ("Giải / tính công thức", "Solve / calculate"),
        ["solid"] = ("Khối 3D", "3D solid"),
        ["sPyrTri"] = ("Chóp tam giác S.ABC", "Triangular pyramid S.ABC"),
        ["sPyrTriSa"] = ("Chóp S.ABC, SA ⊥ đáy, vuông tại B", "Pyramid S.ABC, SA ⊥ base, right at B"),
        ["sPyrTriReg"] = ("Chóp tam giác đều S.ABC", "Regular triangular pyramid S.ABC"),
        ["sTetraReg"] = ("Tứ diện đều ABCD", "Regular tetrahedron ABCD"),
        ["sTetraRight"] = ("Tứ diện vuông O.ABC", "Trirectangular tetrahedron O.ABC"),
        ["sPyrSqReg"] = ("Chóp tứ giác đều S.ABCD", "Regular square pyramid S.ABCD"),
        ["sPyrSqSa"] = ("Chóp S.ABCD đáy vuông, SA ⊥ đáy", "Pyramid S.ABCD, square base, SA ⊥ base"),
        ["sPyrRectSa"] = ("Chóp S.ABCD đáy chữ nhật, SA ⊥ đáy", "Pyramid S.ABCD, rectangle base, SA ⊥ base"),
        ["sPyrRhombus"] = ("Chóp S.ABCD đáy thoi", "Pyramid S.ABCD, rhombus base"),
        ["sPyrTrapSa"] = ("Chóp S.ABCD đáy thang, SA ⊥ đáy", "Pyramid S.ABCD, trapezoid base, SA ⊥ base"),
        ["sPrismTriReg"] = ("Lăng trụ tam giác đều ABC.A'B'C'", "Regular triangular prism ABC.A'B'C'"),
        ["sPrismTri"] = ("Lăng trụ đứng ABC.A'B'C'", "Right prism ABC.A'B'C'"),
        ["sCube"] = ("Hình lập phương ABCD.A'B'C'D'", "Cube ABCD.A'B'C'D'"),
        ["sBox"] = ("Hình hộp chữ nhật ABCD.A'B'C'D'", "Cuboid ABCD.A'B'C'D'"),
        ["base_triangle"] = ("tam giác", "triangle"),
        ["base_equilateral"] = ("tam giác đều", "equilateral triangle"),
        ["base_rightTriangle"] = ("tam giác vuông", "right triangle"),
        ["base_square"] = ("hình vuông", "square"),
        ["base_rectangle"] = ("hình chữ nhật", "rectangle"),
        ["base_rhombus"] = ("hình thoi", "rhombus"),
        ["base_trapezoid"] = ("hình thang", "trapezoid"),
        ["solidPyramid"] = ("Hình chóp {0}, đáy {1}", "Pyramid {0}, {1} base"),
        ["solidPrism"] = ("Lăng trụ đứng {0}, đáy {1}", "Right prism {0}, {1} base"),
        ["solidFootCenter"] = ("Chân đường cao từ {0} là tâm đáy", "The height from {0} meets the base at its centre"),
        ["solidFootVertex"] = ("{0}{1} vuông góc với đáy", "{0}{1} is perpendicular to the base"),
        ["solidHidden"] = ("Cạnh khuất: {0}", "Hidden edges: {0}"),
        ["solidNoHidden"] = ("Không có cạnh khuất", "No hidden edges"),
        ["solidLeft"] = ("Xoay trái", "Rotate left"),
        ["solidRight"] = ("Xoay phải", "Rotate right"),
        ["solidUp"] = ("Xoay lên", "Rotate up"),
        ["solidDown"] = ("Xoay xuống", "Rotate down"),
        ["solidResetBtn"] = ("Góc SGK", "Textbook view"),
        ["solidReset"] = ("Về góc nhìn SGK", "Back to textbook view"),
        ["system"] = ("Hệ thống", "System"),
        ["shortcuts"] = ("Phím tắt", "Shortcuts"),
        ["fullscreen"] = ("Toàn màn hình", "Fullscreen"),

        // Nhận diện công thức
        ["selectHint"] = ("Kéo khung quanh công thức · Esc huỷ", "Drag a box around the formula · Esc to cancel"),
        ["selectEmpty"] = ("Không có nét bút nào trong khung — kéo lại, hoặc Esc để huỷ",
                           "No pen ink in that box — drag again, or Esc to cancel"),
        ["recognizing"] = ("Đang nhận diện…", "Recognizing…"),
        ["suggestion"] = ("Gợi ý công thức: {0}", "Formula suggestion: {0}"),
        ["accept"] = ("Chấp nhận", "Accept"),
        ["edit"] = ("Sửa", "Edit"),
        ["dismiss"] = ("Bỏ qua · Esc", "Dismiss · Esc"),
        ["save"] = ("Lưu", "Save"),
        ["editLatex"] = ("Sửa LaTeX", "Edit LaTeX"),
        ["deleteObj"] = ("Xoá", "Delete"),
        ["aiEmpty"] = ("Không đọc được công thức trong khung này", "Couldn't read a formula in that box"),
        ["aiStale"] = ("Nét đã thay đổi — hãy nhận diện lại", "The ink changed — recognize it again"),
        ["aiUnavailable"] = ("Không chạy được AI nhận diện. Nét vẽ vẫn còn nguyên.",
                             "Recognition AI couldn't start. Your ink is unchanged."),
        ["aiTimeout"] = ("Nhận diện quá lâu — thử lại. Nét vẽ vẫn còn nguyên.",
                         "Recognition took too long — try again. Your ink is unchanged."),
        ["aiFailed"] = ("Không nhận diện được — thử lại. Nét vẽ vẫn còn nguyên.",
                        "Recognition failed — try again. Your ink is unchanged."),

        // Giải công thức
        ["solveBtn"] = ("Giải", "Solve"),
        ["solving"] = ("Đang tính…", "Calculating…"),
        ["resultName"] = ("Kết quả: {0}", "Result: {0}"),
        ["solvePick"] = ("Chạm vào một công thức trên bảng rồi bấm S", "Tap a formula on the board, then press S"),
        ["solveUnsupported"] = ("Chưa tính được dạng này. Hỗ trợ: số học, rút gọn, phương trình một ẩn, hệ phương trình.",
                                "Can't solve this form yet. Supported: arithmetic, simplifying, one-unknown equations, systems of equations."),
        ["solveUndefined"] = ("Không xác định trên số thực (chia cho 0 hoặc căn bậc chẵn của số âm).",
                              "Undefined over the reals (division by zero or even root of a negative number)."),
        ["solveTooLarge"] = ("Số hoặc kết quả quá lớn để hiển thị.", "The numbers or the result are too large to show."),
        ["solveTimeout"] = ("Tính quá lâu nên đã dừng. Thử biểu thức đơn giản hơn.",
                            "Stopped because it took too long. Try a simpler expression."),
        ["solveUnavailable"] = ("Không chạy được AI. Công thức vẫn còn nguyên.",
                                "The AI couldn't start. Your formula is unchanged."),
        // Đồ thị
        ["graph"] = ("Vẽ đồ thị công thức", "Graph the formula"),
        ["graphBtn"] = ("Đồ thị", "Graph"),
        ["graphUnsupported"] = ("Chưa vẽ được dạng này. Hỗ trợ: y = f(x), f(x) = …, phương trình có y bậc ≤ 2, hệ hai ẩn x, y.",
                                "Can't graph this form yet. Supported: y = f(x), f(x) = …, equations up to y², systems in x and y."),
        ["paramName"] = ("Tham số {0}", "Parameter {0}"),
        ["graphName"] = ("Đồ thị {0} đường.", "Graph with {0} curves."),
        ["graphPoints"] = ("Giao điểm: {0}.", "Intersections: {0}."),
        // Bảng biến thiên
        ["table"] = ("Lập bảng biến thiên", "Variation table"),
        ["tableBtn"] = ("BBT", "Table"),
        ["tableUnsupported"] = ("Chưa lập được bảng cho dạng này. Hỗ trợ: đa thức và phân thức theo x, không tham số.",
                                "Can't build a table for this form yet. Supported: polynomials and rational functions of x, no parameters."),
        ["tableName"] = ("Bảng biến thiên, y' = {0}.", "Variation table, y' = {0}."),
        ["tableUp"] = ("Đồng biến trên {0}.", "Increasing on {0}."),
        ["tableDown"] = ("Nghịch biến trên {0}.", "Decreasing on {0}."),
        ["tableMax"] = ("Cực đại tại x = {0}, y = {1}.", "Local maximum at x = {0}, y = {1}."),
        ["tableMin"] = ("Cực tiểu tại x = {0}, y = {1}.", "Local minimum at x = {0}, y = {1}."),
        ["and"] = ("và", "and"),
        ["solveFailed"] = ("Không tính được, hãy thử lại. Công thức vẫn còn nguyên.",
                           "Couldn't solve it, try again. Your formula is unchanged."),

        // Topbar
        ["zoom"] = ("Thu phóng", "Zoom"),
        ["zoomIn"] = ("Phóng to", "Zoom in"),
        ["zoomOut"] = ("Thu nhỏ", "Zoom out"),
        ["fitTip"] = ("Vừa khung · Shift+1", "Fit to screen · Shift+1"),
        ["lang"] = ("Ngôn ngữ", "Language"),
        ["canvas"] = ("Bảng vẽ", "Canvas"),

        // Chip trạng thái lưu
        ["editing"] = ("Đang sửa…", "Editing…"),
        ["saved"] = ("Đã lưu", "Saved"),
        ["saveErrChip"] = ("Lỗi lưu", "Save failed"),
        ["reloadedChip"] = ("Đã nạp lại", "Reloaded"),

        // Toast
        ["saveErr"] = ("Không lưu được. Nét vẽ vẫn còn trong ứng dụng — đừng đóng cửa sổ.",
                       "Couldn't save. Your ink is still in the app — don't close the window."),
        ["retry"] = ("Thử lại", "Retry"),
        ["reloaded"] = ("Bảng vừa được sửa ở cửa sổ khác — đã nạp bản mới hơn.",
                        "This board was changed in another window — loaded the newer version."),
        ["exported"] = ("Đã xuất PNG vào Pictures\\WhiteBoardX", "Exported PNG to Pictures\\WhiteBoardX"),
        ["openFolder"] = ("Mở thư mục", "Open folder"),
        ["exportEmpty"] = ("Bảng trống — không có gì để xuất", "Board is empty — nothing to export"),
        ["exportErr"] = ("Lỗi xuất PNG", "PNG export failed"),
        ["newBoard"] = ("Bảng mới {0}", "New board {0}"),

        // Trình chiếu
        ["presA"] = ("Đang trình chiếu · nhấn", "Presenting · press"),
        ["presOr"] = ("hoặc", "or"),
        ["presB"] = ("để thoát", "to exit"),

        // Danh sách bảng
        ["closeBoards"] = ("Đóng danh sách · Ctrl+B", "Close list · Ctrl+B"),
        ["search"] = ("Tìm bảng…", "Search boards…"),
        ["searchName"] = ("Tìm bảng", "Search boards"),
        ["today"] = ("Hôm nay", "Today"),
        ["week"] = ("Tuần này", "This week"),
        ["older"] = ("Cũ hơn", "Older"),
        ["openNow"] = ("Đang mở", "Open now"),
        ["strokes"] = ("{0} nét", "{0} strokes"),
        ["rename"] = ("Đổi tên · F2", "Rename · F2"),
        ["delete"] = ("Xoá · Del", "Delete · Del"),
        ["confirmDel1"] = ("Xoá ", "Delete "),
        ["confirmDel2"] = ("? Không thể hoàn tác.", "? This can't be undone."),
        ["cancel"] = ("Huỷ", "Cancel"),
        ["deleteBoard"] = ("Xoá bảng", "Delete board"),
        ["hintSelect"] = ("chọn", "select"),
        ["hintOpen"] = ("mở", "open"),
        ["hintRename"] = ("đổi tên", "rename"),
        ["hintDelete"] = ("xoá", "delete"),
        ["noBoards"] = ("Không có bảng nào khớp", "No matching boards"),

        // Modal phím tắt
        ["scSub"] = ("Mọi thao tác dưới đây cũng làm được bằng chuột hoặc chạm.",
                     "Everything below also works with mouse or touch."),
        ["close"] = ("Đóng · Esc", "Close · Esc"),
        ["gTools"] = ("Công cụ & vẽ", "Tools & drawing"),
        ["gView"] = ("Khung nhìn", "View"),
        ["gBoard"] = ("Bảng", "Board"),
        ["gHistory"] = ("Lịch sử", "History"),
        ["gSystem"] = ("Hệ thống", "System"),
        ["rSelectTool"] = ("Chọn, di chuyển", "Select, move"),
        ["rDeletePick"] = ("Xoá vùng chọn", "Delete selection"),
        ["rHand"] = ("Di chuyển bảng", "Hand (pan board)"),
        ["rPen"] = ("Bút", "Pen"),
        ["rHl"] = ("Bút dạ quang", "Highlighter"),
        ["rEraser"] = ("Tẩy", "Eraser"),
        ["rStyle"] = ("Màu & cỡ nét", "Color & size"),
        ["rSize"] = ("Giảm / tăng cỡ nét", "Smaller / larger stroke"),
        ["rPan"] = ("Kéo bảng", "Pan"),
        ["rZoom"] = ("Phóng to / thu nhỏ", "Zoom in / out"),
        ["rFit"] = ("Vừa khung", "Fit to screen"),
        ["rReset"] = ("Về 100%", "Reset to 100%"),
        ["rSave"] = ("Lưu ngay", "Save now"),
        ["rRename"] = ("Đổi tên (trong danh sách)", "Rename (in list)"),
        ["rDelete"] = ("Xoá (trong danh sách)", "Delete (in list)"),
        ["rUndo"] = ("Hoàn tác", "Undo"),
        ["rRedo"] = ("Làm lại", "Redo"),
        ["rSolve"] = ("Giải công thức đang chọn", "Solve selected formula"),
        ["rAccept"] = ("Chấp nhận gợi ý", "Accept suggestion"),
        ["rSolid"] = ("Chèn khối 3D", "Insert 3D solid"),
        ["rSolidTurn"] = ("Xoay khối 3D đang chọn", "Rotate selected 3D solid"),
        ["rGraph"] = ("Vẽ đồ thị công thức đang chọn", "Graph selected formula"),
        ["rTable"] = ("Bảng biến thiên của công thức đang chọn", "Variation table of selected formula"),
        ["rHelp"] = ("Bảng phím tắt", "Shortcut sheet"),
        ["rCloseDlg"] = ("Đóng hộp thoại", "Close dialog"),
        ["rQuit"] = ("Thoát ứng dụng", "Quit"),
        ["kDrag"] = ("kéo", "drag"),
        ["kRight"] = ("Chuột phải", "Right-drag"),
        ["kWheel"] = ("cuộn", "wheel"),
        ["scReopen"] = ("Mở lại:", "Reopen:"),
        ["scMenu"] = ("Cũng có trong menu Thêm › Phím tắt", "Also in More › Shortcuts"),
        ["scTv"] = ("Remote TV: dùng D-pad (sắp có)", "TV remote: D-pad (coming soon)"),
    };

    public static string T(string key) => T_.TryGetValue(key, out var s) ? (Vi ? s.Vi : s.En) : key;
    public static string T(string key, params object[] args) => string.Format(T(key), args);

    public static void Init(string dir)
    {
        _file = Path.Combine(dir, "lang.txt");
        try { if (File.Exists(_file)) Vi = File.ReadAllText(_file).Trim() != "en"; }
        catch { /* thiếu/hỏng file → giữ mặc định */ }
    }

    public static void Set(bool vi)
    {
        Vi = vi;
        try { if (_file is not null) File.WriteAllText(_file, Vi ? "vi" : "en"); }
        catch { /* không lưu được lựa chọn — vẫn đổi trong phiên */ }
    }
}
