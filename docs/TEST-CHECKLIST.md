# Checklist thử tay — các tính năng chưa kiểm thử

> Nhánh `develop` @ 225a84c (đã gộp PR #1–#5). Ghi **Đạt** / **Lỗi** + ghi chú vào cột cuối.
> Có lỗi: gửi ảnh và `Documents\WhiteBoardX\crash.log` (nếu có).
> Tự động đã qua (06/12/2026): engine 204/204, app build 0 lỗi (3 cảnh báo), server 16/16, solver self-check (81 + 37 lỗi, 22 + 12 đồ thị, 10 + 11 bảng).

## A. Mới nhất (ưu tiên)

| # | Thử | Kết quả |
|:-|:-|:-|
| 1 | Đồ thị (G): tạo; sửa công thức rồi G lại thì cập nhật; kéo riêng; xoá; Ctrl+Z / Ctrl+Y; xoá công thức thì đồ thị còn; thanh kéo tham số | Đạt (tự động 06/12). **Lỗi:** G lại giữ giá trị tham số đã kéo nhưng khung tính theo giá trị mặc định → đường cong ra ngoài khung |
| 2 | Mở bảng cũ có đồ thị dính công thức: tự tách, không mất dữ liệu (**chép file bảng ra trước**) | Đạt (tự động 06/12) |
| 3 | Khối 3D (K): đủ preset; xoay bằng tay nắm, nút, phím mũi tên; Góc SGK; điểm, đoạn, thiết diện; khối tròn xoay; chèn lúc thu nhỏ thì nét không mảnh | Đạt (tự động 06/12, tay nắm giả lập). Ghi chú: toast lỗi che hàng nút xoay; khối mới luôn chèn giữa màn, đè khối đã có |
| 4 | Bảng biến thiên (B): đa thức, phân thức; G + B trên cùng công thức có đè nhau không | **Lỗi:** G rồi mới B thì bảng đè đồ thị (2/2 phân thức); B rồi G thì không |

## B. Vẽ và thao tác bằng chuột/bút

| # | Thử | Kết quả |
|:-|:-|:-|
| 5 | Nhận diện (R): kéo khung bằng chuột và bút thật; Enter nhận, Esc bỏ | |
| 6 | Select (V): kéo khung, di chuyển, Delete, chạm đúp sửa công thức. Hand (Q), Space + kéo, kéo chuột phải | |
| 7 | Bút, dạ quang, tẩy; cỡ `[` `]`; màu (M); Ctrl+Z / Ctrl+Y | |
| 8 | Zoom Ctrl + cuộn, Shift+1 (vừa), Shift+0 (về gốc) | |

## C. Bảng, tệp, hệ thống

| # | Thử | Kết quả |
|:-|:-|:-|
| 9 | Ctrl+N, Ctrl+S, đóng mở lại app; Ctrl+B: tạo, mở, đổi tên (F2), xoá (Del) | |
| 10 | Xuất PNG (Ctrl+E) khi bảng có công thức, đồ thị, bảng biến thiên, khối 3D: không bị cắt | |
| 11 | Trình chiếu (F), F1, đổi Việt/Anh | |

## D. AI trên chữ viết tay

| # | Thử | Kết quả |
|:-|:-|:-|
| 12 | Viết ~10 hệ phương trình (có ngoặc `{`), nhận diện + giải (S). Ghi số hệ đúng / 10 | |
| 13 | Hệ hiện dạng ngoặc `cases` đẹp, không đè kết quả | |
| 14 | Công thức đơn, hỗn số, "0.5", dấu `,` và `.` | |

## E. Web (`cd server && npm start`)

| # | Thử | Kết quả |
|:-|:-|:-|
| 15 | Vẽ, lưu, đổi tên/xoá bảng; hai tab cùng bảng (gộp khi 409); nét có dày lên quá mức khi zoom không | |

## Đã biết, không cần báo lại
Matrix/aligned hiện chuỗi thô; khung đồ thị quá rộng với đa thức bậc 3/4; `dy/dx` giải sai ý; web chưa có AI, Select, Hand.
