# Checklist thử tay — các tính năng chưa kiểm thử

> Nhánh `develop` @ 225a84c (đã gộp PR #1–#5). Ghi **Đạt** / **Lỗi** + ghi chú vào cột cuối.
> Có lỗi: gửi ảnh và `Documents\WhiteBoardX\crash.log` (nếu có).
> Tự động đã qua (06/12/2026): engine 204/204, app build 0 lỗi (3 cảnh báo), server 16/16, solver self-check (81 + 37 lỗi, 22 + 12 đồ thị, 10 + 11 bảng).

## A. Mới nhất (ưu tiên)

| # | Thử | Kết quả |
|:-|:-|:-|
| 1 | Đồ thị (G): tạo; sửa công thức rồi G lại thì cập nhật; kéo riêng; xoá; Ctrl+Z / Ctrl+Y; xoá công thức thì đồ thị còn; thanh kéo tham số | Đạt (tự động 06/12). Lỗi khung khi G lại: **đã sửa (PR #6)** |
| 2 | Mở bảng cũ có đồ thị dính công thức: tự tách, không mất dữ liệu (**chép file bảng ra trước**) | Đạt (tự động 06/12) |
| 3 | Khối 3D (K): đủ preset; xoay bằng tay nắm, nút, phím mũi tên; Góc SGK; điểm, đoạn, thiết diện; khối tròn xoay; chèn lúc thu nhỏ thì nét không mảnh | Đạt (tự động 06/12, tay nắm giả lập). Ghi chú: toast lỗi che hàng nút xoay; khối mới luôn chèn giữa màn, đè khối đã có |
| 4 | Bảng biến thiên (B): đa thức, phân thức; G + B trên cùng công thức có đè nhau không | Lỗi G rồi B thì bảng đè đồ thị: **đã sửa (PR #6)**; nay đạt cả hai thứ tự |

## B. Vẽ và thao tác bằng chuột/bút

| # | Thử | Kết quả |
|:-|:-|:-|
| 5 | Nhận diện (R): kéo khung bằng chuột và bút thật; Enter nhận, Esc bỏ | |
| 6 | Select (V): kéo khung, di chuyển, Delete, chạm đúp sửa công thức. Hand (Q), Space + kéo, kéo chuột phải | |
| 7 | Bút, dạ quang, tẩy; cỡ `[` `]`; màu (M); Ctrl+Z / Ctrl+Y || Đạt phần logic (tự động 14/12): chọn công cụ, cỡ `[` `]`, cỡ tẩy riêng, hoàn tác/làm lại, xoá nội dung rồi hoàn tác. **Chưa thử:** vẽ bằng chuột/bút thật, phím tắt thật, đổi màu (M) |
| 8 | Zoom Ctrl + cuộn, Shift+1 (vừa), Shift+0 (về gốc) || Đạt phần logic (tự động 14/12): giới hạn 10–800%, vừa khung, về 100%. **Chưa thử:** Ctrl + cuộn, Shift+1, Shift+0 thật |

## C. Bảng, tệp, hệ thống

| # | Thử | Kết quả |
|:-|:-|:-|
| 9 | Ctrl+N, Ctrl+S, đóng mở lại app; Ctrl+B: tạo, mở, đổi tên (F2), xoá (Del) || Đạt (tự động 14/12): tạo, lưu, đổi tên, mở, xoá, đóng mở lại app. **Chưa thử:** Ctrl+N/S/B, F2, Del bằng bàn phím |
| 10 | Xuất PNG (Ctrl+E) khi bảng có công thức, đồ thị, bảng biến thiên, khối 3D: không bị cắt || Đạt (tự động 14/12): PNG có nét, công thức, đồ thị, bảng biến thiên, khối 3D, không bị cắt. Ghi chú: khối 3D thứ hai đè một góc bảng vì hết chỗ trống (đúng thiết kế "đè ít nhất") |
| 11 | Trình chiếu (F), F1, đổi Việt/Anh || Đạt một phần (tự động 14/12): mở/đóng hộp phím tắt, đổi Việt/Anh. **Chưa thử:** trình chiếu (F), phím F1 |

## D. AI trên chữ viết tay

| # | Thử | Kết quả |
|:-|:-|:-|
| 12 | Viết ~10 hệ phương trình (có ngoặc `{`), nhận diện + giải (S). Ghi số hệ đúng / 10 | |
| 13 | Hệ hiện dạng ngoặc `cases` đẹp, không đè kết quả | |
| 14 | Công thức đơn, hỗn số, "0.5", dấu `,` và `.` | |

## E. Web (`cd server && npm start`)

| # | Thử | Kết quả |
|:-|:-|:-|
| 15 | Vẽ, lưu, đổi tên/xoá bảng; hai tab cùng bảng (gộp khi 409); nét có dày lên quá mức khi zoom không || Đạt (tự động 14/12, Edge ẩn): vẽ và tự lưu, hai tab gộp khi 409, đổi tên, tạo, xoá bảng, nét dày đúng theo zoom, không lỗi JavaScript |

## F. Chuyển động và menu (PR #13)

| # | Thử | Kết quả |
|:-|:-|:-|
| 16 | Nhấn nút công cụ bằng chuột/bút/cảm ứng (nút co nhẹ); đổi công cụ rồi vẽ ngay, nét không trễ | |
| 17 | Menu Thêm, danh sách bảng, hộp phím tắt, toast: mượt; phím tắt (Ctrl+B, F1) hiện tức thì | |
| 18 | Cửa sổ thấp: rê chuột vào thanh trượt của menu, khi nở to không đè chữ | |
| 19 | Tắt "Animation effects" của Windows, mở lại app: mọi thứ hiện ngay (thử xong bật lại) | |

## G. Gói chạy trên máy khác

Tạo gói: `powershell -ExecutionPolicy Bypass -File tools\package.ps1` → `dist\WhiteBoardX-win-x64.zip`.

| # | Thử | Kết quả |
|:-|:-|:-|
| 20 | Trên máy chưa cài Python và .NET: giải nén, mở `WhiteBoardX.exe`, nhận diện (R), giải (S), đồ thị (G), bảng biến thiên (B) | Đạt trên máy đóng gói khi vô hiệu `PYTHONHOME`/`PATH` (tự động 14/12). **Chưa thử máy khác** |

## Đã biết, không cần báo lại
Matrix/aligned hiện chuỗi thô; `dy/dx` giải sai ý; web chưa có AI, Select.

## H. Tương tác trong khung đồ thị

| # | Thử | Kết quả |
|:-|:-|:-|
| 21 | Chạm đúp đồ thị (chuột, bút, ngón tay); kéo để dời trục; lăn chuột; nút + / − / Khung gốc; Esc và chạm ra ngoài để thoát; Ctrl+Z; ngoài chế độ thì kéo vẫn di chuyển khối, lăn vẫn cuộn bảng | Logic đạt (tự động 14/12); kéo, lăn bằng thiết bị thật chưa thử |
| 22 | Chọn đồ thị, rồi công thức có bảng biến thiên: kéo tay nắm góc dưới-phải; nút Khung/Bảng − +; Shift+mũi tên; Ctrl+Z; bấm B lại và sửa công thức rồi bấm B (cỡ bảng phải giữ) | |

## I. Gõ và dán công thức (M1)

| # | Thử | Kết quả |
|:-|:-|:-|
| 23 | Dán công thức thật từ Word, PDF, trang web (Ctrl+V): `$…$`, `\(…\)`, `y=x^2-3x+1`; công thức hiện ở giữa màn, được chọn sẵn; bấm G, B, S dùng được | Đạt phần logic (tự động 21/12, clipboard giả lập); chưa thử dán từ ứng dụng thật |
| 24 | Clipboard trống, công thức quá 500 ký tự, chữ quá 5 000 ký tự: có thông báo, bảng không đổi | Đạt (tự động 21/12) |
| 25 | Phím T và menu Thêm › Gõ công thức: thẻ trống, xem trước khi gõ, Enter lưu, lưu trống báo lỗi tại chỗ; Ctrl+Z gỡ công thức vừa đặt; dán nhiều lần không đè nhau | Đạt phần logic (tự động 21/12: thẻ, xem trước, lưu, lưu trống, không đè). **Chưa thử:** Ctrl+Z, bàn phím thật |


## J. Hộp chữ (M1b)

| # | Việc cần thử | Kết quả |
|:-|:-|:-|
| 26 | Dán đề bài nhiều dòng tiếng Việt (Ctrl+V) từ Word, PDF, web: thành hộp chữ ở giữa màn, giữ xuống dòng, được chọn sẵn; đoạn dài hơn chỗ trống thì đặt dưới mọi thứ đã có và màn cuộn tới | Đạt phần logic (tự động 21/12, clipboard giả lập); chưa thử dán từ ứng dụng thật |
| 27 | Phím X và menu Thêm › Thêm chữ: thẻ nhiều dòng, Ctrl+Enter lưu, lưu trống báo lỗi tại chỗ; chạm đúp hộp chữ để sửa; Chữ −/+ đổi cỡ, kéo góc đổi bề rộng; vật bên dưới tự dời xuống, không đè | Đạt phần logic (tự động 21/12). **Chưa thử:** chạm đúp, kéo góc bằng chuột/bút thật, Ctrl+Enter bằng bàn phím thật |
| 28 | Xuất PNG có hộp chữ; Xoá rồi Ctrl+Z; đóng mở lại bảng vẫn còn hộp chữ | Xuất PNG (xem ảnh có hộp chữ), xoá, hoàn tác đạt (tự động 21/12); chưa kiểm mở lại bảng sau khi đóng |

## K. Ảnh đề bài (M2)

| # | Việc cần thử | Kết quả |
|:-|:-|:-|
| 29 | Win+Shift+S rồi Ctrl+V; chép file ảnh trong Explorer rồi Ctrl+V; kéo thả file ảnh vào bảng: ảnh hiện, được chọn sẵn, không đè vật và nét đã có | Dán ảnh thô và file đạt (tự động 22/12, clipboard giả lập); **kéo thả chưa thử** |
| 30 | Viết và tẩy lên ảnh bằng bút; chấm một dấu chấm trên ảnh; xuất PNG phải giống màn hình | Đạt (tự động 22/12); chưa thử bút thật |
| 31 | Khoá làm nền: khoanh, kéo không dời ảnh; chạm ảnh (công cụ V) hiện nút Mở khoá; đổi cỡ, xoá, Ctrl+Z; đóng mở lại bảng vẫn còn ảnh | Đạt phần logic (tự động 22/12) |
| 32 | File hỏng, clipboard trống: có thông báo, bảng không đổi; xoá bảng thì ảnh của bảng đó mất, bảng khác còn | Đạt (tự động 22/12) |

## L. Đồ thị cho minh hoạ (M3)

| # | Việc cần thử | Kết quả |
|:-|:-|:-|
| 33 | G với `\log_2 x`, `2^x`, đa thức bậc 3/4, hàm từng khúc (`cases` có điều kiện): dáng đường cong, chấm đặc/rỗng, công thức hiện hai cột | Đạt (tự động 22/12) |
| 34 | Thêm hàm có tham số, tiếp tuyến tại `1,5`, tô miền; kéo thanh tham số; bấm G lại trên công thức gốc; đóng mở lại; Bỏ phần thêm; Ctrl+Z | Đạt (tự động 22/12); chưa thử bằng bút |
| 35 | Nhập sai (chữ, a > b, đường tròn, hệ nhiều dòng): báo lỗi, chữ đã gõ không mất | Đạt (tự động 22/12) |
| 36 | Nhận diện chữ viết tay của `log_2 x` và hàm từng khúc rồi bấm G | **Chưa thử** |

## M. Dạy online (M4)

| # | Việc cần thử | Kết quả |
|:-|:-|:-|
| 37 | Bút laser (L): vệt đỏ mờ dần, không để lại nét, không bật "Đang sửa"; thử qua Zoom/Meet xem người học có thấy vệt | Đạt phần vẽ (tự động 22/12); **chưa thử qua Zoom/Meet, chuột và bút thật** |
| 38 | Bút Wacom, Surface: lật đầu tẩy, giữ nút thân bút khi viết: tẩy tạm, nhấc lên về bút; vòng con trỏ đổi khi lơ lửng | **Chưa thử, cần bút thật** |
| 39 | Đậy đáp án (D): S ra tấm che; chạm hoặc S để mở; đóng mở lại bảng thì đậy lại; PNG cũng che | Đạt (tự động 22/12) |
| 40 | Tắt tự nắn hình (N): nét gần thẳng giữ nguyên; mở lại app vẫn nhớ lựa chọn | Đạt phần nắn và ghi file (tự động 22/12); chưa thử mở lại app |

## N. Sao chép, đổi cỡ nét, PDF (M5)

| # | Việc cần thử | Kết quả |
|:-|:-|:-|
| 41 | Khoanh nét, công thức, đồ thị, ảnh rồi Ctrl+C, Ctrl+V (cùng bảng và sang bảng khác), Ctrl+D; Ctrl+Z từng bước | Đạt (tự động 22/12, clipboard giả lập); **chưa thử với clipboard thật**, cả khi đóng rồi mở lại app: phải dán ra nét và công thức sửa được, không phải một tấm ảnh |
| 42 | Ctrl+C rồi dán vào Word, Zalo, PowerPoint: ra ảnh nền trắng; đóng app vẫn dán được | Ảnh trong clipboard giả lập đúng; **chưa thử với ứng dụng thật** |
| 43 | Chọn nét rồi đổi màu, cỡ ở bảng màu; kéo góc và nút Nét −/+ | Đạt phần logic (tự động 22/12); chưa thử kéo bằng chuột, bút thật |
| 44 | Ctrl+P: PDF khổ A4, không cắt ngang dòng, không có trang trắng, chữ tiếng Việt và ảnh đủ | Đạt (tự động 22/12, mở bằng bộ đọc PDF của Windows); **chưa in thử** |

## O. Bảng nhiều trang (M5)

| # | Việc cần thử | Kết quả |
|:-|:-|:-|
| 45 | Thêm trang, `PageUp`/`PageDown`, nút `‹` `›`; mỗi trang giữ riêng khung nhìn và Ctrl+Z | Đạt phần logic (tự động 22/12); phím thật chưa thử |
| 46 | Danh sách trang: hình thu nhỏ, đổi thứ tự, nhân bản, xoá rồi Hoàn tác | Đạt (tự động 22/12) |
| 47 | Đang giải hoặc nhận diện thì sang trang khác: kết quả không rơi nhầm trang | Đạt với phép giải (tự động 22/12); nhận diện chưa thử |
| 48 | Đóng app, mở lại: đủ trang, đúng thứ tự | Đạt (tự động 22/12, hai tiến trình nối tiếp, đóng khi chưa kịp tự lưu) |
| 49 | Ctrl+P: đủ mọi trang, trang trống bỏ qua | Đạt (tự động 22/12) |
| 50 | Màn hình phóng 125–150%, cửa sổ nhỏ nhất: thanh trên cùng không tràn | Đạt ở 125% (tự động 22/12); 150% chưa thử |
| 51 | Trình chiếu bảng nhiều trang: nút `‹` `›` trên thanh công cụ, bấm bằng bút và ngón tay | Đạt phần bấm nút (tự động 22/12); chưa thử bút, cảm ứng thật |

## P. Bảng biến thiên cho căn, mũ, logarit, lượng giác

| # | Việc cần thử | Kết quả |
|:-|:-|:-|
| 52 | Bấm B với `y = √(4−x²)`, `√(x²−1)`, `ln x`, `(ln x)/x`, `x²e^{-x}`: mút hữu hạn, gạch chéo khoảng không xác định, vạch `||` | Đạt (tự động 22/12) |
| 53 | Bấm B với `sin x`, `x + 2cos x`, `tan x`: mặc định `[0; 2π]`; gõ thêm `, x \in [0; \pi]` để đổi khoảng | Đạt (tự động 22/12) |
| 53b | Bấm G rồi B trên `y = x³ − 3x, x \in [0; 2]`: đồ thị chỉ vẽ trên đoạn, chấm đặc ở mút kín, chấm rỗng ở mút hở | Đạt (tự động 22/12) |
| 54 | **Viết tay** các hàm trên rồi nhận diện (R) và bấm B | **Chưa thử** |
| 55 | Đối chiếu 5–10 bảng với lời giải trong sách giáo khoa hoặc đề thi | **Chưa thử** |

## Q. Phím S với mũ, logarit, lượng giác

| # | Việc cần thử | Kết quả |
|:-|:-|:-|
| 56 | Bấm S với `2^x = 5`, `log₂(x−1) = 3`, `ln(x−3) = ln(1−x)`, `sin(π/6) + log 100` | Đạt (tự động 22/12) |
| 57 | Bấm S với `sin x = 1/2`, `cos x = 1/3`, `sin 2x = sin x`: họ nghiệm kèm `k ∈ ℤ` | Đạt (tự động 22/12) |
| 58 | Thêm khoảng: `sin x = 1/2, x \in [0; 2\pi]`, `x² − 5x + 6 = 0, x \in [0; 2]` | Đạt (tự động 22/12) |
| 59 | **Viết tay** các phương trình trên rồi nhận diện (R) và bấm S | **Chưa thử** |
| 60 | Đối chiếu 10–20 phương trình với đáp án trong sách giáo khoa hoặc đề thi | **Chưa thử** |

## R. Nền kẻ dòng

| # | Việc cần thử | Kết quả |
|:-|:-|:-|
| 61 | ☰ › Dòng kẻ: bật, tắt; phóng to, thu nhỏ; tẩy nét; trang 2; mở lại bảng | Đạt (tự động 22/12) |
| 62 | Xuất PNG, PDF khi bật dòng kẻ | Đạt (tự động 22/12); chưa in ra giấy |
| 63 | Viết tay trên dòng kẻ rồi nhận diện (R) | Ảnh gửi đi giống hệt khi tắt dòng kẻ (tự động 22/12); **chưa thử bút thật** |
| 64 | Độ đậm và khoảng cách dòng khi viết bút, khi chiếu lên máy chiếu | **Chưa thử** |

## S. Tham số m, n trên đồ thị

| # | Việc cần thử | Kết quả |
|:-|:-|:-|
| 65 | G với `y = x³ − 3mx + n`: kéo `m` rồi kéo `n`, giá trị kia giữ nguyên; Ctrl+Z thì thanh kéo và ô số trở về theo | Đạt (tự động 22/12) |
| 66 | Điền `0,25`, `-25`, `1/3`, chữ sai; đang gõ dở mà đổi trang, xoá khối | Đạt (tự động 22/12); chưa thử gõ bằng bàn phím thật |
| 67 | G với hệ `y = mx + 1`, `y = x²` và `y = mx + n`, `x² + y² = 25`: giao điểm chạy theo tham số, có tiếp xúc | Đạt (tự động 22/12) |
| 68 | Viết tay công thức có `m`, `n` rồi nhận diện (R) và bấm G; kéo thanh bằng bút, ngón tay | **Chưa thử** |

## T. Chọn cách đọc khác khi nhận diện

| # | Việc cần thử | Kết quả |
|:-|:-|:-|
| 69 | R rồi chờ thẻ hiện "Hay là:"; chạm một cách đọc khác, chạm lại để quay về; Chấp nhận; Ctrl+Z | Đạt (tự động 22/12, nét viết thật từ bảng cũ); chưa thử bằng bút, ngón tay |
| 70 | Chấp nhận ngay khi thẻ còn báo "Đang tìm cách đọc khác…" rồi bấm S | Đạt (tự động 22/12) |
| 71 | Viết 50 công thức trong `tools/hwr_bench/ink_samples.tsv` bằng bút rồi chạy `ink.py` | **Chưa thử, cần bút thật** |

## U. Nhập PDF

| # | Việc cần thử | Kết quả |
|:-|:-|:-|
| 72 | Menu Thêm → Nhập PDF: trang dọc, ngang, 4:3, trang xoay; chọn `1-5, 8`, số sai, quá 50 trang; Hoàn tác | Đạt (tự động 24/12) |
| 73 | File hỏng, trống, có mật khẩu, mã hoá AES-256 | Đạt (tự động 24/12): báo lỗi, bảng không đổi. PDF mã hoá AES-256 không nhập được dù mở không cần mật khẩu |
| 74 | Huỷ, Esc, đổi bảng giữa chừng; lưu, mở lại; Ctrl+P trong lúc lật trang | Đạt (tự động 24/12): không thêm trang dở, mỗi trang PDF ra đúng một tờ |
| 75 | Đề 30 trang: nhập, lật trang, mở danh sách trang, xuất PDF | Đạt (tự động 24/12): nhập khoảng 6 giây, bộ nhớ cao nhất 473 MB, mỗi lúc chỉ giữ 1–2 ảnh |
| 76 | Kéo thả file PDF từ Explorer, chọn file bằng hộp thoại, viết đè bằng bút rồi nhận diện (R) | **Chưa thử tay** |

## V. Bất phương trình

| # | Việc cần thử | Kết quả |
|:-|:-|:-|
| 77 | S với `x²−3x+2>0`, `(x−1)/(x−2) ≥ 0`, `√x < 3`, `log` cơ số 1/2, có và không kèm khoảng | Đạt phần tính (tự động 24/12, hơn 600 đề ngẫu nhiên đối chiếu bằng cách tính khác; vẽ, hoàn tác và báo lỗi thử trên bản sao app) |
| 78 | Viết tay 10 bất phương trình có `<`, `>`, `≤`, `≥` rồi nhận diện (R) và bấm S | **Chưa thử, cần bút thật** |
| 79 | Dán (Ctrl+V) `2x − 1 ≤ 5` chép từ Word | **Chưa thử với clipboard thật** |

## W. Lời giải từng bước

| # | Việc cần thử | Kết quả |
|:-|:-|:-|
| 80 | Shift+S hoặc nút "Lời giải" với phương trình bậc nhất, bậc hai, tích, phân thức có nghiệm bị loại, bất phương trình; bấm S để về đáp án; Ctrl+Z; đậy đáp án (D) | Đạt trên bản sao app chạy ngoài màn hình (24/12/2026): 6 đề, đẩy nét bên dưới xuống, Ctrl+Z và làm lại, đậy và mở đáp án, cửa sổ 800 px. Gọi thẳng lệnh, chưa bấm phím Shift+S thật |
| 81 | Cỡ chữ, khoảng cách dòng khi chiếu lên máy chiếu; cách viết có đúng ý người dạy không | **Chưa thử** |

## X. Bảng xét dấu

| # | Việc cần thử | Kết quả |
|:-|:-|:-|
| 82 | B hoặc nút "Xét dấu" với bất phương trình bậc hai, tích, phân thức; S rồi B; Ctrl+Z; cửa sổ 800 px; hàm số vẫn ra bảng biến thiên | Đạt trên bản sao app chạy ngoài màn hình (24/12/2026): 6 đề, cả tiếng Anh, 8 và 9 nút ở 800 px. Gọi thẳng lệnh, chưa bấm phím B thật |
| 83 | Viết tay bất phương trình rồi R, B; bấm phím B thật; in PDF và chiếu lên máy chiếu xem vạch mảnh có rõ không | **Chưa thử** |
| 84 | Đậy đáp án (D) che cả bảng biến thiên và bảng xét dấu: chạm tấm nào mở phần đó, S mở đáp án, B mở bảng, nút trên thanh nổi mở và đậy cả hai; lập lại, đổi cỡ, Ctrl+Z vẫn che | Đạt trên bản sao app chạy ngoài màn hình (24/12/2026), cả tiếng Anh và ảnh xuất ra. Gọi thẳng lệnh |
| 85 | Đậy đáp án rồi chạm tấm che của bảng bằng bút, bấm phím B và D thật, xuất PDF | **Chưa thử** |
| 86 | Shift+S với bất phương trình tích, phân thức, bậc ba: điều kiện, chuyển vế và quy đồng, nghiệm từng nhân tử, kết luận; B lập bảng bên dưới; đậy (D), Ctrl+Z | Đạt trên bản sao app chạy ngoài màn hình (24/12/2026): 6 đề, cả câu báo tiếng Anh. Gọi thẳng lệnh |
| 87 | Cách viết lời giải bất phương trình có đúng ý người dạy không; bấm phím Shift+S thật | **Chưa thử** |

## Y. Ghi bài giảng

| # | Việc cần thử | Kết quả |
|:-|:-|:-|
| 88 | Menu Thêm → Ghi bài giảng; mở bảng, đổi cỡ, thu nhỏ rồi mở lại; bấm nút Dừng ghi; đóng cửa sổ giữa lúc ghi | Đạt trên bản sao app chạy ngoài màn hình (26/12/2026), tắt micro: video đúng chiều, không khung đen (khung đen lúc mở lại từ thu nhỏ đã sửa 01/01/2027, 24 lần mở lại không còn; thử khi màn hình khoá nên chỉ thấy thanh tiêu đề), bộ nhớ ổn định khoảng 300 MB trong 2 phút |
| 89 | Ghi bằng micro thật: nghe rõ, tiếng khớp nét viết; chặn quyền micro trong Windows thì có báo không tiếng | **Chưa thử** |
| 90 | Ghi một tiết 45 phút: tệp mở được, tiếng không lệch dần, máy không nóng hay giật khi viết bằng bút | **Chưa thử** |
| 91 | Ghi trong chế độ trình chiếu (F) và trên màn hình thứ hai hoặc máy chiếu | **Chưa thử** |
