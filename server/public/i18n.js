// Chuỗi giao diện Việt–Anh (khớp win-app/Wbx.App/Strings.cs). Tiếng Việt mặc định.
const S = {
  canvas: ["Bảng vẽ", "Canvas"],
  zoomIn: ["Phóng to (Ctrl +)", "Zoom in (Ctrl +)"],
  zoomOut: ["Thu nhỏ (Ctrl −)", "Zoom out (Ctrl −)"],
  fit: ["Vừa khung (Shift+1)", "Fit to screen (Shift+1)"],
  reset: ["Về 100% (Shift+0)", "Reset to 100% (Shift+0)"],
  language: ["Ngôn ngữ", "Language"],
  tools: ["Công cụ", "Tools"],
  toolHand: ["Di chuyển bảng · Q", "Pan board · Q"],
  toolPen: ["Bút · P", "Pen · P"],
  toolHl: ["Bút dạ quang · H", "Highlighter · H"],
  toolEraser: ["Tẩy · E", "Eraser · E"],
  undo: ["Hoàn tác · Ctrl+Z", "Undo · Ctrl+Z"],
  redo: ["Làm lại · Ctrl+Y", "Redo · Ctrl+Y"],
  more: ["Thêm", "More"],
  moreFull: ["Thêm: bảng, xuất, AI, phím tắt", "More: boards, export, AI, shortcuts"],
  exitPresent: ["Thoát trình chiếu · F", "Exit presentation · F"],
  styleTitle: ["Màu và cỡ nét", "Color and size"],
  styleAria: ["Màu và cỡ nét: {0}, {1} pt · M", "Color and size: {0}, {1} pt · M"],
  inkColor: ["Màu mực", "Ink color"],
  strokeSize: ["Cỡ nét", "Stroke size"],
  sizeN: ["Cỡ {0} pt", "Size {0} pt"],
  cBlack: ["Đen", "Black"], cRed: ["Đỏ", "Red"], cBlue: ["Xanh dương", "Blue"],
  cGreen: ["Xanh lá", "Green"], cOrange: ["Cam", "Orange"], cPurple: ["Tím", "Purple"],

  boardList: ["Danh sách bảng", "Boards"],
  newBoard: ["Bảng mới", "New board"],
  exportPng: ["Xuất PNG", "Export PNG"],
  deleteBoard: ["Xoá bảng", "Delete board"],
  aiSoon: ["AI · sắp có", "AI · coming soon"],
  aiRecognize: ["Nhận diện công thức", "Recognize formula"],
  aiSolve: ["Giải + đồ thị", "Solve + graph"],
  ai3d: ["Khối 3D", "3D solid"],
  system: ["Hệ thống", "System"],
  shortcuts: ["Phím tắt", "Keyboard shortcuts"],
  present: ["Trình chiếu", "Present"],

  saveEditing: ["Đang sửa…", "Editing…"],
  saveSaving: ["Đang lưu…", "Saving…"],
  saveSaved: ["Đã lưu", "Saved"],
  saveError: ["Lỗi lưu", "Save failed"],
  saveMerged: ["Đã gộp", "Merged"],
  toastSaveErr: ["Không lưu được. Nét vẽ vẫn an toàn trên máy.", "Couldn't save. Your strokes are still safe here."],
  retry: ["Thử lại", "Retry"],
  toastMerged: ["Bảng vừa được sửa ở cửa sổ khác — đã nạp bản mới và giữ nét của bạn.", "This board changed in another window — loaded it and kept your strokes."],
  toastExported: ["Đã xuất PNG: {0}", "Exported PNG: {0}"],
  toastExportEmpty: ["Bảng trống — chưa có gì để xuất.", "Board is empty — nothing to export."],
  toastOffline: ["Không kết nối được backend (http://127.0.0.1:8377).", "Can't reach the backend (http://127.0.0.1:8377)."],
  toastAi: ["{0} — AI sắp có", "{0} — AI coming soon"],
  toastDeleted: ["Đã xoá “{0}”", "Deleted “{0}”"],
  toastFailed: ["Thao tác không thành công. Thử lại sau.", "That didn't work. Try again later."],
  defaultName: ["Bảng mới {0}", "New board {0}"],

  closeList: ["Đóng danh sách (Ctrl+B)", "Close list (Ctrl+B)"],
  search: ["Tìm bảng…", "Search boards…"],
  searchName: ["Tìm bảng", "Search boards"],
  today: ["Hôm nay", "Today"],
  thisWeek: ["Tuần này", "This week"],
  older: ["Cũ hơn", "Older"],
  opened: ["Đang mở", "Open"],
  strokes: ["{0} nét", "{0} strokes"],
  rename: ["Đổi tên (F2)", "Rename (F2)"],
  del: ["Xoá (Del)", "Delete (Del)"],
  boardName: ["Tên bảng", "Board name"],
  renameHint: ["Enter lưu · Esc huỷ", "Enter to save · Esc to cancel"],
  confirmDel: ["Xoá “{0}”? Không thể hoàn tác.", "Delete “{0}”? This can't be undone."],
  cancel: ["Huỷ", "Cancel"],
  emptyTitle: ["Chưa có bảng nào", "No boards yet"],
  emptyBody: ["Tạo bảng đầu tiên để bắt đầu bài giảng.", "Create your first board to start teaching."],
  emptyCta: ["Tạo bảng · Ctrl+N", "New board · Ctrl+N"],
  noMatch: ["Không có bảng khớp “{0}”.", "No boards match “{0}”."],
  kSelect: ["chọn", "select"], kOpen: ["mở", "open"], kRename: ["đổi tên", "rename"], kDelete: ["xoá", "delete"],

  helpSub: ["Mọi thao tác dưới đây cũng làm được bằng chuột hoặc chạm.", "Everything below also works with mouse or touch."],
  helpReopen: ["Mở lại: F1 hoặc ?", "Reopen: F1 or ?"],
  helpMenu: ["Cũng có trong menu Thêm › Phím tắt", "Also in More › Keyboard shortcuts"],
  closeEsc: ["Đóng (Esc)", "Close (Esc)"],
  gTools: ["Công cụ & vẽ", "Tools & drawing"],
  gView: ["Khung nhìn", "View"],
  gBoard: ["Bảng", "Board"],
  gHistory: ["Lịch sử", "History"],
  gSystem: ["Hệ thống", "System"],
  hColorSize: ["Màu & cỡ nét", "Color & size"],
  hSize: ["Giảm / tăng cỡ nét", "Smaller / larger stroke"],
  hPan: ["Kéo bảng", "Pan"],
  hZoom: ["Phóng to / thu nhỏ", "Zoom"],
  hSaveNow: ["Lưu ngay", "Save now"],
  hRenameIn: ["Đổi tên (trong danh sách)", "Rename (in list)"],
  hDeleteIn: ["Xoá (trong danh sách)", "Delete (in list)"],
  hCloseDlg: ["Đóng hộp thoại", "Close dialog"],
  kDrag: ["kéo", "drag"], kRmb: ["Chuột phải", "Right-drag"], kScroll: ["cuộn", "scroll"],
  presentHint: ["Đang trình chiếu · nhấn <kbd>F</kbd> hoặc <kbd>Esc</kbd> để thoát", "Presenting · press <kbd>F</kbd> or <kbd>Esc</kbd> to exit"],
};

let lang = "vi";
try { if (localStorage.getItem("wbx.lang") === "en") lang = "en"; } catch {}

export const getLang = () => lang;

/** t("key", a, b) → chuỗi theo ngôn ngữ hiện tại, thay {0},{1}. */
export function t(key, ...args) {
  const pair = S[key];
  const s = pair ? pair[lang === "en" ? 1 : 0] : key;
  return s.replace(/\{(\d)\}/g, (_, i) => String(args[+i] ?? ""));
}

/** Đổi ngôn ngữ + áp lên mọi [data-i18n], [data-i18n-aria], [data-i18n-ph]. */
export function setLang(next) {
  lang = next === "en" ? "en" : "vi";
  try { localStorage.setItem("wbx.lang", lang); } catch {}
  document.documentElement.lang = lang;
  for (const el of document.querySelectorAll("[data-i18n]")) el.textContent = t(el.dataset.i18n);
  for (const el of document.querySelectorAll("[data-i18n-aria]")) {
    el.setAttribute("aria-label", t(el.dataset.i18nAria));
    if (el.tagName === "BUTTON") el.title = t(el.dataset.i18nAria);
  }
  for (const el of document.querySelectorAll("[data-i18n-ph]")) el.placeholder = t(el.dataset.i18nPh);
}
