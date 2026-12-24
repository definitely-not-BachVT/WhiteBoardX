# WhiteBoardX: định hướng sản phẩm

> Tài liệu này ghi định vị, người dùng mục tiêu và lộ trình. Công việc hiện tại nằm ở [docs/KE-HOACH.md](docs/KE-HOACH.md), thiết kế kỹ thuật ở [docs/DESIGN.md](docs/DESIGN.md).
>
> Cập nhật: 2026-12-24. Dự án do một người phát triển.

## 1. Tầm nhìn và định vị

WhiteBoardX là bảng trắng chạy native trên Windows cho người dạy Toán. Sản phẩm nối hai việc vốn tách rời: viết tay tự nhiên trên bảng, và công cụ toán cho kết quả chính xác.

Các nguyên tắc:

- **Bảng viết là chính, AI là trợ lý.** AI hỏng hoặc chưa cài thì bảng vẫn dùng được.
- **Chạy trên máy.** Không cần mạng, không tốn phí gọi dịch vụ, nội dung bảng không rời khỏi máy.
- **Không đoán đáp án.** Đáp án đến từ động cơ đại số ký hiệu. Không chứng minh được là đủ nghiệm thì báo chưa hỗ trợ.
- **Hỗ trợ người dạy, không thay người dạy.** Kết quả nhận diện chỉ vào bảng khi người dạy chấp nhận.

## 2. Thị trường

### Các nhóm sản phẩm hiện có

| Nhóm | Đại diện | Điểm mạnh | Phần còn thiếu với người dạy Toán |
| :-- | :-- | :-- | :-- |
| Bảng tương tác lớp học | Seewo (EasiNote), myViewBoard, SMART | Tối ưu cho màn hình lớn, nhiều công cụ lớp học | Gắn với phần cứng của hãng; công cụ Toán cơ bản |
| Ghi chú và bảng trắng | Goodnotes, Apple Math Notes, Miro, Microsoft Whiteboard | Viết bút mượt; một số có tính nhẩm | Thiếu bảng biến thiên và hình không gian; trải nghiệm trên Windows chưa phải trọng tâm |
| Phần mềm Toán | GeoGebra, Desmos | Dựng hình và đồ thị chính xác | Phải thao tác qua menu và lệnh, làm đứt mạch viết bảng |
| Gia sư AI | HeyPapin, ChalkLearn, Snorkl | Giảng từng bước theo lối gợi mở | Cần mạng; hướng tới học sinh tự học |

### Năm cơ hội

| Cơ hội | WhiteBoardX làm gì | Trạng thái |
| :-- | :-- | :-- |
| 1. Hình không gian trên bảng viết | Khối có sẵn xoay được, thêm điểm, nối đoạn, dựng thiết diện | Đã có. Dựng khối từ nét phác: dự kiến |
| 2. Toán phổ thông Việt Nam | Bảng biến thiên, đồ thị và lời giải trình bày theo sách giáo khoa | Đã có, đang mở rộng |
| 3. Ứng dụng native trên Windows | WinUI 3 và Win2D, dùng với bút, chuột và cảm ứng, không phụ thuộc hãng phần cứng | Đã có |
| 4. Chạy ngoại tuyến | TexTeller nhận diện và SymPy giải toán ngay trên máy | Đã có |
| 5. Công cụ cho người dạy | Trình chiếu, bút laser, đậy đáp án, nhập đề PDF, xuất PDF | Đã có. Ghi bài giảng: dự kiến |

## 3. Người dùng và cách tiếp cận

1. **Giai đoạn 1: người dạy cá nhân.** Giáo viên dạy thêm, gia sư, giảng viên dạy trực tuyến, người học nhóm dùng máy Windows cùng bảng vẽ hoặc màn hình cảm ứng. Nhóm này cần viết mượt, vẽ hình và lập bảng nhanh, và tự quyết định công cụ mình dùng.
2. **Giai đoạn 2: lớp học.** Trung tâm luyện thi và trường học có máy chiếu hoặc màn hình tương tác.

## 4. Kiến trúc tóm tắt

- **Ứng dụng:** WinUI 3 (C#, .NET 10). Win2D vẽ nét bút, công thức, đồ thị và khối không gian; không dùng WebView2.
- **Thư viện lõi:** `WbxEngine`, độc lập với giao diện để kiểm thử được riêng.
- **Dịch vụ AI:** một tiến trình Python trên máy, trao đổi JSON qua stdin và stdout, không mở cổng mạng. TexTeller nhận diện chữ viết tay, SymPy giải toán. Bản đóng gói kèm sẵn Python.
- **Bản web:** Node.js, chỉ gồm phần viết, vẽ và lưu bảng.

Hiện mọi tính năng chạy cục bộ. Dịch vụ LLM trên mạng không nằm trong kế hoạch.

## 5. Lộ trình

| Giai đoạn | Nội dung | Trạng thái |
| :-- | :-- | :-- |
| 1. Bảng viết và công cụ Toán cơ bản | Viết, vẽ, lưu bảng, nhận diện công thức, giải phương trình và hệ | Đã có |
| 2. Toán phổ thông | Đồ thị có tham số, bảng biến thiên, hình không gian, bất phương trình, lời giải từng bước | Đã có, đang mở rộng |
| 2b. Phần tiếp theo | Nâng độ đúng nhận diện chữ viết tay, bảng xét dấu, ghi bài giảng, dựng khối từ nét phác | Theo thứ tự ở [docs/KE-HOACH.md](docs/KE-HOACH.md) |
| 3. Lớp học | Màn hình tương tác chạy Windows, sau đó Android TV | Dự kiến |
