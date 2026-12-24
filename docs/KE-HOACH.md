# WhiteBoardX: kế hoạch phát triển

> Cập nhật: 2026-12-24. Dự án do một người phát triển. Đặc tả dịch vụ AI và số đo nhận diện nằm ở [AI-SERVICE.md](AI-SERVICE.md).

## 1. Quyết định đang áp dụng

- Ứng dụng Windows làm trước, màn hình lớp học và TV làm sau.
- Bản web chỉ sửa lỗi, chưa thêm công cụ Toán.
- Nhận diện và giải toán chạy trên máy, không dùng dịch vụ trên mạng. Bản đóng gói kèm Python riêng. SymPy chạy trong tiến trình con để dừng được phép tính quá lâu.
- Công thức vẽ bằng Win2D, không dùng WebView2 hay KaTeX.
- Dấu `.` là phép nhân, dấu `,` là dấu thập phân. Riêng `0.5` (số 0 đứng riêng trước dấu chấm) được hiểu là số thập phân. Ứng dụng hiển thị đúng kiểu viết của người dùng và chỉ chuẩn hóa khi tính.
- Giao diện có tiếng Việt và tiếng Anh. Thuật ngữ thống nhất: "Tẩy", "Bút dạ quang".
- Mã Python giữ ở `tools/hwr_bench/`.

## 2. Hiện trạng

| Phần | Đã có | Chưa có |
| :-- | :-- | :-- |
| Viết và nội dung | Bút, dạ quang, tẩy, nắn hình, hộp chữ, công thức gõ, ảnh, nhập và xuất PDF, bảng nhiều trang | Ghi bài giảng |
| Nhận diện | Khoanh vùng, xem trước, cách đọc khác, sửa tay | Đạt mục tiêu độ đúng (xem mục 3) |
| Giải toán | Biểu thức, phương trình và bất phương trình một ẩn, hệ 2–4 phương trình đa thức | Giá trị tuyệt đối, bất phương trình kép, hệ bất phương trình |
| Bảng xét dấu | Bất phương trình bậc nhất, bậc hai, tích, phân thức | Xét trên một khoảng; hệ số vô tỉ; căn, mũ, logarit, lượng giác |
| Lời giải từng bước | Phương trình bậc nhất, bậc hai, tích, phân thức; bất phương trình bậc nhất, bậc hai | Bất phương trình tích, phân thức; phương trình căn, mũ, logarit, lượng giác |
| Đồ thị | Tham số, nhiều hàm, hàm từng khúc, giao điểm, tiếp tuyến, tô miền | Đường ẩn F(x, y) = 0 bậc y lớn hơn 2; hệ 3–4 ẩn |
| Bảng biến thiên | Đa thức, phân thức, căn, mũ, logarit, lượng giác | Giá trị tuyệt đối, hàm có tham số, tiệm cận xiên |
| Hình không gian | 18 khối có sẵn, xoay, điểm, đoạn, thiết diện | Đổi tên đỉnh, xoá riêng từng điểm, kéo để đổi kích thước, dựng trên khối tròn xoay, tính khoảng cách, góc và thể tích |
| Công thức hiển thị | Phân số, căn, mũ, chỉ số, `cases`, `aligned`, `gathered` | `matrix` không ngoặc |
| Đóng gói | Tệp zip kèm .NET, Python và mô hình | Thử trên một máy khác |

## 3. Việc tiếp theo

Làm lần lượt từ trên xuống. Mỗi việc có kế hoạch riêng trước khi viết mã.

| # | Việc | Xong khi |
| :-- | :-- | :-- |
| 1 | Đóng gói lại từ `develop` | Gói mới có bất phương trình, lời giải từng bước, bảng xét dấu và chạy được |
| 2 | Lời giải từng bước cho bất phương trình tích, phân thức (bảng xét dấu đã có) | `Shift+S` làm được các dạng mà bảng xét dấu nhận |
| 3 | Đo lại nhận diện trên nét viết trong ứng dụng | Có 50 công thức viết theo `tools/hwr_bench/ink_samples.tsv`, đo bằng `ink.py` |
| 4 | Nâng độ đúng nhận diện | Từ 90% trên một tập `test` mới (hiện tại 83,3%) |
| 5 | Ghi bài giảng | Chốt phạm vi khi lập kế hoạch |
| 6 | Dựng khối không gian từ nét phác | Chốt phạm vi khi lập kế hoạch |

Việc làm xen kẽ, không cần viết mã:

- Thử tay các mục còn trống trong [TEST-CHECKLIST.md](TEST-CHECKLIST.md), nhất là bút thật, máy chiếu và gói cài trên máy khác.
- Sao lưu thư mục `data/user_samples/`. Thư mục này không nằm trong git và có `fixes.tsv`, `styles.tsv` làm bằng tay.

## 4. Vấn đề còn mở

| Vấn đề | Ghi chú |
| :-- | :-- |
| Giấy phép dữ liệu huấn luyện của TexTeller | Mã nguồn và mô hình theo Apache-2.0, nhưng chưa rõ giấy phép của dữ liệu huấn luyện. Cần làm rõ trước khi bán sản phẩm |
| Giấy phép của WhiteBoardX | Repo đang công khai nhưng chưa có tệp LICENSE |
| Mã thoát `0xC000027B` khi đóng ứng dụng | Thỉnh thoảng gặp, chưa rõ nguyên nhân. Nếu gặp lại, xem `Documents\WhiteBoardX\crash.log` trước |
| Nhánh `Main` | Đang chậm so với `develop` |

## 5. Quy trình làm việc

1. Tách nhánh từ `develop`: `feat/…`, `fix/…`, `docs/…`.
2. Lập kế hoạch và duyệt trước khi viết mã (theo `CLAUDE.md`).
3. Trước khi gộp, chạy các kiểm thử liên quan:

   | Phần thay đổi | Lệnh |
   | :-- | :-- |
   | Thư viện lõi C# | `dotnet test win-app/engine/WbxEngine.Tests` |
   | Ứng dụng Windows | `dotnet build win-app/Wbx.App`, rồi thử trong ứng dụng |
   | Giải toán, chuẩn hóa | `solver.py`, `normalize.py` trong `tools/hwr_bench` |
   | Bản web | `npm test` trong `server` |

4. Mở Pull Request vào `develop`, tự xem lại diff rồi mới gộp. Mỗi PR một việc.
5. Commit theo Conventional Commits. Không commit `data/user_samples/`, `data/ink/`, mô hình, môi trường ảo hoặc khóa bí mật.
6. Đổi giao thức AI hoặc định dạng tệp thì cập nhật `AI-SERVICE.md` hoặc `DESIGN.md` trong cùng PR.

Lưu ý khi sửa mã:

- Ứng dụng Windows không gọi máy chủ Node. Nó lưu bảng qua `BoardStore` trong `WbxEngine`.
- `server/public/engine/ink.js` và `WbxEngine/Ink` là hai bản riêng của cùng cách xử lý nét. Đổi hành vi ở một bên thì xem bên kia có cần đổi theo không.
- Chuỗi giao diện mới phải có cả tiếng Việt và tiếng Anh (`Strings.cs`, `i18n.js`).
