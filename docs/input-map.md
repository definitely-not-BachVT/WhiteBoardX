# WhiteBoardX — Input Map (spec phím tắt & mapping)

> Bảng spec duy nhất (RESEARCH §5.3). Mỗi hành động = 1 hàng. Ở v0.1 chỉ cột **PC (bàn phím + chuột)** hoạt động; cột stylus/TV là **dự phòng** để khi làm WinUI/TV app giữ đúng mapping (không refactor UX sau này).
> Nguyên tắc: **mọi thao tác dùng được bằng remote TV D-pad** (không phụ thuộc chuột).

## 1. Công cụ & vẽ

| Hành động        | Phím PC                        | Chuột              | Stylus (MPP)        | D-pad TV  | Ghi chú                                                              |
| :--------------- | :----------------------------- | :----------------- | :------------------ | :-------- | :------------------------------------------------------------------- |
| Chọn công cụ Pen | `P`                            | click icon         | —                   | chọn menu | mặc định                                                             |
| Chọn Eraser      | `E`                            | click icon         | —                   |           |                                                                      |
| Chọn Highlighter | `H`                            | click icon         | —                   |           |                                                                      |
| Thêm chữ         | `X`                            | menu Thêm › Thêm chữ | — |           | thẻ nhiều dòng (Ctrl+Enter lưu, Esc huỷ); hộp chữ tự xuống dòng, chạm đúp để sửa, kéo góc đổi bề rộng, Chữ −/+ đổi cỡ |
| Gõ công thức     | `T`                            | menu Thêm › Gõ công thức | —              |           | thẻ LaTeX trống có xem trước; Lưu → công thức ở giữa màn, được chọn sẵn |
| Dán chữ, công thức, ảnh | `Ctrl+V`                | menu Thêm › Dán chữ, công thức, ảnh | —             |           | LaTeX (`$…$`, `\(…\)`) hoặc kiểu `y=x^2+1`; chữ thường (đề bài, tối đa 5 000 ký tự) thành hộp chữ, `$…$` giữa câu giữ nguyên là chữ |
| Thêm ảnh | `Ctrl+V`                                | kéo thả file từ Explorer | —             |           | ảnh chụp màn hình hoặc file PNG, JPG, BMP, GIF, WebP, TIFF; nằm dưới mực; kéo góc, Ảnh −/+ đổi cỡ; Khoá làm nền để khoanh chọn và kéo bỏ qua |
| Nhập PDF | — | menu Thêm, hoặc kéo thả file từ Explorer | — |  | mỗi trang PDF thành một trang bảng, nằm dưới mực, khoá sẵn; tối đa 50 trang mỗi lần |
| Chọn & di chuyển | `V`                            | kéo khung chỗ trống; kéo vùng đã chọn | chạm + kéo | | nét bút, dạ quang, công thức nằm ≥ ½ trong khung; chạm đúp công thức để sửa |
| Xoá vùng chọn    | `Delete`                       | nút "Xoá"           | nút "Xoá"           |           | một bước hoàn tác; `Esc` bỏ chọn                                     |
| Bàn tay (pan)    | `Q`                            | click icon, giữ LMB kéo | chạm + kéo      |           | không vẽ, không chọn công thức                                       |
| Vẽ (stroke)      | —                              | giữ LMB kéo        | chạm + kéo          | kéo ngón  | pen/eraser theo công cụ hiện                                         |
| Đổi màu          | `M` (mở palette)               | click swatch       | long-press icon màu | D-pad + A | palette hiện có: đen/trắng/đỏ/xanh da trời/vàng/tím                  |
| Đổi cỡ nét       | `[` / `]`, `Ctrl +` / `Ctrl −` | scroll trên canvas | 2 mức pressure      | D-pad + B | bút: 1–48 pt (bảng chọn 1/3/5/8; phím đi tiếp 12/16/24/32/48), mặc định 3. Tẩy có cỡ riêng: 1–80 pt (bảng chọn 8/16/32/48), mặc định 8; vùng xoá = cỡ × 2,5 |
| Bút laser        | `L`                            | giữ LMB kéo        | chạm + kéo          | —         | app PC: vệt đỏ mờ dần trong 1 giây, không lưu vào bảng               |
| Tẩy tạm          | —                              | —                  | đầu tẩy hoặc nút thân bút | —   | app PC: nhấc bút là về công cụ đang chọn                             |
| Tự nắn hình      | `N` / menu Thêm                | menu Thêm          | menu Thêm           | —         | app PC: bật/tắt, nhớ ở `Documents\WhiteBoardX\settings.json`         |
| Đậy đáp án       | `D` / menu Thêm                | click tấm che      | chạm tấm che        | —         | app PC: kết quả của `S` và bảng của `B` có tấm che riêng; chạm tấm nào mở phần đó, hoặc `S` mở đáp án, `B` mở bảng; nút trên thanh nổi mở, đậy cả hai; PNG, PDF cũng bị che |

## 2. Lịch sử (undo/redo)

| Hành động | Phím PC                   | Ghi chú                                |
| :-------- | :------------------------ | :------------------------------------- |
| Undo      | `Ctrl+Z`                  | command stack (stroke + xóa theo nhóm) |
| Redo      | `Ctrl+Y` / `Ctrl+Shift+Z` |                                        |
| Sao chép vùng chọn | `Ctrl+C` / thanh nổi / menu Thêm | PC: dán lại vào bảng, hoặc vào Word, Zalo dưới dạng ảnh |
| Dán       | `Ctrl+V` / menu Thêm      | PC: vùng chọn, công thức, chữ, ảnh     |
| Nhân bản  | `Ctrl+D` / thanh nổi / menu Thêm | PC: bản sao lệch 24 px, chọn sẵn để kéo |
| Đổi màu, cỡ nét đã vẽ | `M` khi đang chọn nét; kéo góc hoặc `Shift+mũi tên` để co giãn | PC: co giãn chỉ khi vùng chọn toàn là nét |

## 3. Pan / Zoom (khổ canvas)

| Hành động  | Phím PC                                         | Chuột 2-nút                            | Stylus     | D-pad TV                       |
| :--------- | :---------------------------------------------- | :------------------------------------- | :--------- | :----------------------------- |
| Pan        | giữ `Space` + kéo                               | giữ **RMB** kéo (hoặc 2 ngón touchpad) | giữ 2 ngón | kéo ngón / 2 ngón              |
| Zoom       | `Ctrl+scroll` (xuống: thu nhỏ), thanh trượt PC  | 2 ngón                                 | kéo 2 ngón | B+D (zoom out) / A+D (zoom in) |
| Zoom fit   | `Shift+1`                                       | —                                      | —          | D-pad "fit" (P1)               |
| Reset view | `Shift+0`                                       | —                                      | —          |                                |

## 4. Board (tệp, lưu)

| Hành động             | Phím PC                                | Ghi chú                                             |
| :-------------------- | :------------------------------------- | :-------------------------------------------------- |
| Board mới             | `Ctrl+N`                               | tạo + autosave ngay                                 |
| Lưu (bắt buộc)        | `Ctrl+S`                               | autosave đã debounce; Ctrl+S = flush ngay           |
| Xuất PNG              | `Ctrl+E` / nút ⤓ trên rail             | PC: lưu vào `Pictures\WhiteBoardX\` (2×, nền giấy)  |
| Trang trước, trang sau | `PageUp` / `PageDown` / nút `‹` `›` trên thanh trên cùng, hoặc trên thanh công cụ khi trình chiếu | PC: mỗi trang có hoàn tác và khung nhìn riêng |
| Thêm trang | nút `+` trên thanh trên cùng / menu Thêm | PC: trang trống ngay sau trang đang mở |
| Danh sách trang | bấm vào số trang (`2/5`) | PC: hình thu nhỏ; mở, đổi thứ tự, nhân bản, xoá (có Hoàn tác) |
| Xuất PDF              | `Ctrl+P` / menu Thêm                   | PC: mọi trang, khổ A4, mỗi trang bảng bắt đầu ở tờ mới; cùng thư mục với PNG (PNG chỉ xuất trang đang mở) |
| Đổi ngôn ngữ Việt/Anh | nút `EN`/`VI` trên topbar              | PC: nhớ lựa chọn ở `Documents\WhiteBoardX\lang.txt` |
| Đổi tên board         | `F2` (khi trong danh sách)             |                                                     |
| Xóa board             | `Del` (khi trong danh sách) + xác nhận |                                                     |
| Danh sách board       | `Ctrl+B`                               | sidebar                                             |

## 5. AI (app PC, chạy cục bộ; web chưa có)

| Hành động                    | Phím PC | Trạng thái v0.1 |
| :--------------------------- | :------ | :-------------- |
| Nhận diện công thức (region) | `R`     | có: kéo khung quanh chữ viết tay; `Enter` nhận gợi ý, `Esc` bỏ; chạm một cách đọc khác dưới nút Chấp nhận để đổi |
| Giải công thức đang chọn     | `S`     | có (tính, rút gọn, phương trình một ẩn cả mũ, logarit, lượng giác, bất phương trình một ẩn, hệ phương trình); kết quả hiện dưới công thức. Thêm `, x \in [0; 2\pi]` để chỉ lấy nghiệm trong khoảng |
| Lời giải từng bước           | `Shift+S` | có (phương trình bậc nhất, bậc hai, tích, phân thức; bất phương trình bậc nhất, bậc hai); thay chỗ đáp án dưới công thức, bấm `S` để về đáp án ngắn |
| Vẽ đồ thị công thức đang chọn | `G`     | có (y = f(x), hàm từng khúc, hệ x, y; tham số như m, n: thanh kéo hoặc điền số, Enter để nhận, Esc để bỏ; hệ hai phương trình có tham số thì giao điểm chạy theo); thêm `, x \in [0; 2]` để chỉ vẽ trên khoảng đó. Thanh nổi của đồ thị: Thêm hàm (tối đa 4 hàm), Tiếp tuyến tại x₀, Tô miền và diện tích, Bỏ phần thêm |
| Bảng biến thiên công thức đang chọn | `B` | có (đa thức, phân thức, căn, mũ, logarit, lượng giác theo x). Chọn khoảng: thêm `, x \in [0; \pi]` vào công thức; lượng giác mặc định `[0; 2π]`; `Ctrl+B` vẫn là danh sách board |
| Bảng xét dấu của bất phương trình đang chọn | `B` | có (bậc nhất, bậc hai, tích, phân thức; hệ số hữu tỉ, tối đa 6 nghiệm và 6 nhân tử, không kèm khoảng). Nút trên thanh nổi đổi từ "Lập BBT" thành "Xét dấu" |
| Chèn khối 3D (preset)        | `K`     | có (menu khối có sẵn); khối đang chọn: `← → ↑ ↓` xoay 15°, kéo tay nắm xanh để xoay tự do |

## 6. Hệ thống

| Hành động         | Phím PC    | Ghi chú                       |
| :---------------- | :--------- | :---------------------------- |
| Help / phím tắt   | `F1` / `?` | modal hiển thị file này (gọn) |
| Fullscreen canvas | `F`        |                               |
| Tắt/đóng          | `Alt+F4`   |                               |

## Nguyên tắc mapping (cho TV/WinUI sau này)
1. Mỗi hành động **≥ 2 đường dẫn** (phím + chuột) để không "mắc kẹt" trên 1 input.
2. Stylus: pressure dùng cho **nét + độ trong highlighter**, không dùng pressure để chọn công cụ (đỡ "mờ").
3. TV: D-pad điều hướng menu, **mọi canvas op** (vẽ/pan/zoom) = ngón cảm ứng — remote chỉ làm "bộ điều khiển", không thay bàn vẽ.
4. Không dùng phím mà browser giữ sẵn (F5, Ctrl+W) cho hành động app; `F` fullscreen chỉ toggle, không phá.
