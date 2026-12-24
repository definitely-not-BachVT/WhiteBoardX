# WhiteBoardX

**Bảng trắng thông minh cho người dạy Toán trên Windows: viết tay tự nhiên, nhận diện công thức, giải, vẽ đồ thị, lập bảng biến thiên và dựng hình không gian ngay trên bảng. Mọi thứ chạy trên máy, không cần mạng.**

> **Trạng thái:** ứng dụng Windows đã chạy được và đang được phát triển trên nhánh `develop`. Định vị sản phẩm và lộ trình nằm ở [PROJECT.md](PROJECT.md).

---

## 1. Vì sao có WhiteBoardX

Người dạy Toán thường gặp ba điểm nghẽn khi viết bảng:

1. **Hình không gian** vẽ trên bảng là hình phẳng, học sinh khó hình dung khối, góc và mặt cắt.
2. **Đồ thị** trên bảng là hình tĩnh, không kéo được tham số để thấy hàm số thay đổi ra sao.
3. **Công thức viết tay** không thành công thức đẹp, không giải ngay được, không mang sang tài liệu khác được.

WhiteBoardX giữ thao tác viết bảng quen thuộc và đặt công cụ toán ngay cạnh nét bút. Nguyên tắc: **whiteboard là chính, AI là trợ lý**. Bảng vẽ luôn dùng được, và đáp số đến từ động cơ toán ký hiệu, không phải từ mô hình ngôn ngữ.

---

## 2. Tính năng (ứng dụng Windows)

| Nhóm | Làm được gì |
| :-- | :-- |
| **Viết và vẽ** | Bút có lực nhấn, bút dạ quang, tẩy, tự nắn hình, phóng to và thu nhỏ, hoàn tác, khoanh chọn, sao chép, đổi màu và cỡ nét đã vẽ |
| **Nội dung trên bảng** | Hộp chữ, công thức gõ bằng LaTeX, ảnh dán hoặc kéo thả, nhập đề PDF để viết đè lên, dán đề bài từ ứng dụng khác |
| **Nhận diện công thức** (`R`) | Khoanh chữ viết tay để đổi thành công thức; xem trước và sửa được trước khi nhận |
| **Giải toán** (`S`) | Tính và rút gọn biểu thức, giải phương trình một ẩn (đa thức, căn, mũ, logarit, lượng giác) trên tập số thực hoặc một khoảng tự chọn, giải bất phương trình một ẩn, giải hệ 2–4 phương trình đa thức |
| **Lời giải từng bước** (`Shift+S`) | Trình bày các bước cho phương trình bậc nhất, bậc hai, tích, phân thức và bất phương trình bậc nhất, bậc hai |
| **Đồ thị** (`G`) | Hàm có tham số kéo được, hàm từng khúc, nhiều hàm trên một hệ trục, giao điểm, tiếp tuyến, tô miền và diện tích |
| **Bảng biến thiên** (`B`) | Bảng kiểu sách giáo khoa cho hàm đa thức, phân thức, căn, mũ, logarit và lượng giác, trên cả tập xác định hoặc một khoảng tự chọn |
| **Hình không gian** (`K`) | Chóp, tứ diện, lăng trụ, hộp, trụ, nón, nón cụt, cầu; xoay khối, thêm điểm và đoạn trên khối đa diện, dựng thiết diện qua ba điểm |
| **Đứng lớp** | Trình chiếu (`F`), bút laser (`L`), đậy đáp án (`D`) |
| **Bảng và tệp** | Nhiều bảng, mỗi bảng nhiều trang, tự lưu, xuất PNG và PDF |
| **Ngôn ngữ** | Giao diện tiếng Việt và tiếng Anh |

Danh sách phím tắt đầy đủ: [docs/input-map.md](docs/input-map.md), hoặc bấm `F1` trong ứng dụng.

Repo còn có một bản web gọn hơn (`server/`) để viết, vẽ và lưu bảng trong trình duyệt.

---

## 3. Công nghệ

| Phần | Dùng gì |
| :-- | :-- |
| Giao diện Windows | WinUI 3 (C#, .NET 10); Win2D vẽ nét, công thức, đồ thị và khối 3D |
| Engine | Thư viện C# `WbxEngine`: nét vẽ, bố cục công thức, đồ thị, bảng biến thiên, hình không gian, lưu và xuất tệp |
| Nhận diện chữ viết tay | TexTeller 3 (ONNX, int8), chạy bằng CPU |
| Động cơ toán | SymPy, chạy trong tiến trình Python riêng |
| Nối ứng dụng với Python | Mỗi dòng một JSON qua stdin/stdout, không mở cổng mạng |
| Bản web | Node.js, JavaScript thuần và Canvas, không cần gói npm |

Bảng lưu thành tệp JSON trong `Documents\WhiteBoardX`; ảnh lưu cạnh đó. Nội dung bảng không rời khỏi máy.

---

## 4. Cấu trúc repo

```text
WhiteBoardX/
├── win-app/
│   ├── Wbx.App/               # Ứng dụng Windows (WinUI 3)
│   └── engine/
│       ├── WbxEngine/         # Engine C#
│       └── WbxEngine.Tests/   # Test của engine (xUnit)
├── server/                    # Bản web: máy chủ Node.js và giao diện
├── tools/
│   ├── hwr_bench/             # Dịch vụ nhận diện và giải toán, công cụ đo độ đúng
│   └── package.ps1            # Đóng gói bản chạy trên máy khác
└── docs/                      # Tài liệu kỹ thuật
```

---

## 5. Chạy từ mã nguồn

**Cần có:** Windows 10 hoặc 11 (x64), .NET 10 SDK, Windows SDK 10.0.26100. Phần nhận diện và giải toán cần thêm Python 3.13. Bản web cần Node.js 20 trở lên.

**Ứng dụng Windows:**

```powershell
dotnet run --project win-app\Wbx.App
```

**Bật nhận diện, giải toán, đồ thị và bảng biến thiên** (làm một lần, có tải mô hình về máy):

```powershell
cd tools\hwr_bench
python -m venv .venv
.\.venv\Scripts\pip install -r requirements.txt
.\.venv\Scripts\python download.py texteller
```

Chưa làm bước này thì ứng dụng vẫn mở và viết vẽ bình thường.

**Bản web:** mở `http://127.0.0.1:8377` sau khi chạy

```powershell
cd server
npm start
```

---

## 6. Kiểm tra và đóng gói

```powershell
# Engine C#
dotnet test win-app\engine\WbxEngine.Tests

# Bộ giải toán và bộ chuẩn hoá công thức
tools\hwr_bench\.venv\Scripts\python tools\hwr_bench\solver.py
tools\hwr_bench\.venv\Scripts\python tools\hwr_bench\normalize.py

# Bản web
cd server; npm test
```

Đóng gói bản chạy trên máy không cài Python và .NET:

```powershell
powershell -ExecutionPolicy Bypass -File tools\package.ps1
```

Kết quả nằm ở `dist\WhiteBoardX-win-x64.zip`: giải nén rồi mở `WhiteBoardX.exe`.

---

## 7. Lộ trình

- **Đã có:** bảng viết tay, nhận diện công thức, giải toán, đồ thị, bảng biến thiên, hình không gian, công cụ đứng lớp, bảng nhiều trang.
- **Tiếp theo:** nâng độ đúng của nhận diện chữ viết tay, dựng hình không gian từ nét phác.
- **Giai đoạn sau:** màn hình tương tác và Smart TV trong lớp học.

Chi tiết ở mục 5 của [PROJECT.md](PROJECT.md).

---

## 8. Đội ngũ

Nhóm ba người, chia theo mảng (xem [docs/KE-HOACH-NHOM.md](docs/KE-HOACH-NHOM.md)):

| Vai trò | Phụ trách |
| :-- | :-- |
| **AI** | Dữ liệu, mô hình nhận diện, đo đạc |
| **Backend và tính năng** | Engine, lưu bảng, giải toán, đóng gói |
| **Frontend** | Giao diện Windows và web, trải nghiệm viết, hiển thị công thức và đồ thị |

---

## 9. Tài liệu

| Tài liệu | Nội dung |
| :-- | :-- |
| [PROJECT.md](PROJECT.md) | Định vị, thị trường, lộ trình |
| [docs/DESIGN.md](docs/DESIGN.md) | Thiết kế kỹ thuật và định dạng tệp bảng |
| [docs/input-map.md](docs/input-map.md) | Phím tắt và thao tác |
| [docs/KE-HOACH-NHOM.md](docs/KE-HOACH-NHOM.md) | Chia việc, giao tiếp giữa ứng dụng và dịch vụ AI |
| [docs/TEST-CHECKLIST.md](docs/TEST-CHECKLIST.md) | Danh sách thử tay |
| [RESEARCH.md](RESEARCH.md) | Nghiên cứu ban đầu, giữ để tham khảo |

---

**WhiteBoardX** là công cụ hỗ trợ giảng dạy theo nguyên tắc "AI im lặng, người dùng làm chủ": gợi ý nhận diện chỉ vào bảng khi người dạy xác nhận.
