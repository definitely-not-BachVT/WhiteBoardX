# WhiteBoardX

WhiteBoardX là ứng dụng bảng trắng trên Windows dành cho người dạy Toán. Viết bằng bút hoặc chuột, sau đó chuyển chữ viết tay thành công thức, giải bài, vẽ đồ thị, lập bảng biến thiên và dựng hình không gian ngay trên bảng.

Ứng dụng xử lý mọi thứ trên máy tính. Người dùng không cần kết nối mạng và nội dung bảng không được gửi đi nơi khác.

## Mục lục

1. [Giới thiệu](#giới-thiệu)
2. [Tính năng](#tính-năng)
3. [Cài đặt và chạy](#cài-đặt-và-chạy)
4. [Hướng dẫn sử dụng](#hướng-dẫn-sử-dụng)
5. [Cấu trúc dự án](#cấu-trúc-dự-án)
6. [Phát triển](#phát-triển)
7. [Lộ trình](#lộ-trình)
8. [Tài liệu](#tài-liệu)

## Giới thiệu

Một tiết Toán cần nhiều thứ cùng lúc: chỗ viết, hình vẽ, đồ thị, bảng biến thiên và đáp án để đối chiếu. WhiteBoardX đặt tất cả trên một mặt bảng, để người dạy không phải rời bảng giữa bài giảng.

Dự án theo ba nguyên tắc:

- **Bảng viết là trung tâm:** Viết và vẽ được như mọi app bảng trắng.
- **Người dạy quyết định:** Kết quả nhận diện được đưa vào bảng sau khi người dùng xem và chấp nhận.
- **Đáp án có căn cứ:** Phần giải toán dùng thư viện đại số SymPy. Gặp dạng bài chưa hỗ trợ, ứng dụng báo rõ và không đưa ra đáp án phỏng đoán.

## Tính năng

### Viết và trình bày

- Bút có lực nhấn, bút dạ quang, tẩy và tự nắn hình.
- Chọn, di chuyển, sao chép, đổi màu và đổi cỡ nét đã vẽ; hoàn tác và làm lại.
- Hộp chữ, công thức gõ bằng LaTeX, ảnh và đề bài từ tệp PDF.
- Nền lưới chấm hoặc dòng kẻ, phóng to và thu nhỏ.
- Chế độ trình chiếu, bút laser và chức năng đậy đáp án.

### Công cụ Toán

| Công cụ             | Nội dung hỗ trợ                                                                                                                   |
| :------------------ | :-------------------------------------------------------------------------------------------------------------------------------- |
| Nhận diện công thức | Chuyển vùng chữ viết tay được khoanh thành công thức, có gợi ý cách đọc khác và cho sửa trước khi nhận                            |
| Giải toán           | Tính và rút gọn biểu thức; phương trình và bất phương trình một ẩn; hệ từ 2 đến 4 phương trình đa thức                            |
| Lời giải từng bước  | Phương trình bậc nhất, bậc hai, dạng tích, dạng phân thức; bất phương trình bậc nhất và bậc hai                                   |
| Đồ thị              | Hàm số có tham số thay đổi bằng thanh kéo, hàm từng khúc, nhiều hàm trên một hệ trục, giao điểm, tiếp tuyến, miền tô và diện tích |
| Bảng biến thiên     | Hàm đa thức, phân thức, căn, mũ, logarit và lượng giác, trên tập xác định hoặc trên một khoảng cho trước                          |
| Bảng xét dấu        | Bất phương trình bậc nhất, bậc hai, dạng tích và dạng phân thức                                                                   |
| Hình không gian     | Chóp, tứ diện, lăng trụ, hình hộp, trụ, nón, nón cụt, cầu; xoay khối, thêm điểm, nối đoạn và dựng thiết diện trên khối đa diện    |

### Quản lý bảng

- Nhiều bảng, mỗi bảng có nhiều trang và được tự động lưu.
- Xuất trang đang mở ra ảnh PNG, hoặc xuất toàn bộ bảng ra PDF khổ A4.
- Giao diện tiếng Việt và tiếng Anh.

Thư mục `server/` có thêm một bản web gồm các chức năng viết, vẽ và lưu bảng. Các công cụ Toán hiện chỉ có trong ứng dụng Windows.

## Cài đặt và chạy

### Yêu cầu

| Thành phần                            | Dùng cho                                        |
| :------------------------------------ | :---------------------------------------------- |
| Windows 10 hoặc 11, 64-bit            | Ứng dụng Windows                                |
| .NET 10 SDK và Windows SDK 10.0.26100 | Build ứng dụng                                  |
| Python 3.13                           | Nhận diện, giải toán, đồ thị và bảng biến thiên |
| Node.js 20 trở lên                    | Bản web, không bắt buộc                         |

### Bước 1. Tải mã nguồn

```powershell
git clone -b develop https://github.com/definitely-not-BachVT/WhiteBoardX.git
cd WhiteBoardX
```

Phiên bản đang phát triển nằm ở nhánh `develop`.

### Bước 2. Cài công cụ Toán

Bước này chỉ làm một lần và cần mạng để tải thư viện cùng mô hình nhận diện (khoảng 300 MB).

```powershell
cd tools\hwr_bench
py -3.13 -m venv .venv
.\.venv\Scripts\pip install -r requirements.txt
.\.venv\Scripts\python download.py texteller
cd ..\..
```

Bạn có thể bỏ qua bước này nếu chỉ cần viết, vẽ và dựng hình không gian.

### Bước 3. Chạy ứng dụng

```powershell
dotnet run --project win-app\Wbx.App
```

### Chạy bản web

```powershell
cd server
npm start
```

Sau đó mở `http://127.0.0.1:8377` trong trình duyệt.

## Hướng dẫn sử dụng

### Giải một bài từ chữ viết tay

1. Chọn bút (`P`) và viết công thức lên bảng, ví dụ x² − 3x + 2 = 0.
2. Bấm `R`, rồi kéo khung quanh công thức vừa viết.
3. Xem kết quả nhận diện. Bấm `Enter` để chấp nhận, chọn một cách đọc khác, hoặc sửa lại nếu chưa đúng.
4. Khi công thức đang được chọn, bấm `S` để xem đáp án hoặc `Shift+S` để xem lời giải từng bước.

Nếu không viết tay, bấm `T` để gõ công thức, hoặc `Ctrl+V` để dán công thức từ ứng dụng khác.

### Vẽ đồ thị và lập bảng biến thiên

1. Tạo công thức hàm số, ví dụ y = x³ − 3x, rồi chọn công thức đó bằng công cụ Chọn (`V`).
2. Bấm `G` để vẽ đồ thị, hoặc `B` để lập bảng biến thiên. Với bất phương trình, `B` lập bảng xét dấu.
3. Nếu hàm có tham số, ví dụ y = ax², dùng thanh kéo bên dưới đồ thị để thay đổi giá trị.

Để xét trên một khoảng, thêm khoảng đó vào cuối công thức, ví dụ `y = \sin x, x \in [0; \pi]`.

### Dựng hình không gian

1. Bấm `K` và chọn một khối.
2. Xoay khối bằng tay nắm trên hình hoặc bằng các phím mũi tên.
3. Với khối đa diện, dùng các nút Thêm điểm, Nối đoạn và Dựng thiết diện trên thanh công cụ của khối.

### Giảng bài

- Nhập đề PDF từ menu Thêm, hoặc kéo tệp vào bảng. Mỗi trang PDF trở thành một trang bảng để viết đè lên.
- Bấm `F` để trình chiếu và `L` để dùng bút laser.
- Bấm `D` để đậy các đáp án, bảng biến thiên và bảng xét dấu. Chạm vào tấm che nào thì mở phần đó.

### Phím tắt thường dùng

| Phím     | Chức năng         | Phím      | Chức năng            |
| :------- | :---------------- | :-------- | :------------------- |
| `P`      | Bút               | `R`       | Nhận diện công thức  |
| `H`      | Bút dạ quang      | `T`       | Gõ công thức         |
| `E`      | Tẩy               | `S`       | Giải                 |
| `V`      | Chọn và di chuyển | `Shift+S` | Lời giải từng bước   |
| `X`      | Thêm chữ          | `G`       | Vẽ đồ thị            |
| `Ctrl+Z` | Hoàn tác          | `B`       | Lập bảng biến thiên  |
| `Ctrl+E` | Xuất PNG          | `K`       | Chèn khối không gian |
| `Ctrl+P` | Xuất PDF          | `F1`      | Xem tất cả phím tắt  |

### Nơi lưu dữ liệu

| Dữ liệu                | Vị trí                         |
| :--------------------- | :----------------------------- |
| Bảng và ảnh trong bảng | `Documents\WhiteBoardX\boards` |
| Tệp PNG và PDF đã xuất | `Pictures\WhiteBoardX`         |

Khi sao lưu hoặc chuyển sang máy khác, hãy chép cả thư mục `boards` để giữ đủ ảnh.

## Cấu trúc dự án

```text
WhiteBoardX/
├── win-app/
│   ├── Wbx.App/               Ứng dụng Windows: giao diện và thao tác trên bảng
│   └── engine/
│       ├── WbxEngine/         Thư viện lõi
│       │   ├── Ai/            Kết nối với dịch vụ nhận diện và giải toán
│       │   ├── Board/         Nội dung bảng: công thức, đồ thị, ảnh, chữ, khối
│       │   ├── Export/        Xuất PDF
│       │   ├── Formula/       Đọc và dàn trang công thức LaTeX
│       │   ├── Graph/         Tính toán và lấy điểm đồ thị
│       │   ├── Ink/           Nét bút, tẩy, chọn và nắn hình
│       │   ├── Solid/         Hình không gian
│       │   ├── Storage/       Lưu và mở bảng
│       │   └── Table/         Bảng biến thiên
│       └── WbxEngine.Tests/   Kiểm thử thư viện lõi
├── tools/
│   ├── hwr_bench/             Dịch vụ nhận diện, giải toán và công cụ đo độ đúng
│   ├── licenses/              Giấy phép của mô hình nhận diện
│   └── package.ps1            Đóng gói ứng dụng
├── server/                    Bản web: máy chủ và giao diện
├── data/sample_data/          Mẫu định dạng dữ liệu chữ viết tay
└── docs/                      Tài liệu kỹ thuật
```

Ứng dụng Windows gọi một tiến trình Python chạy trên cùng máy để nhận diện và giải toán. Hai bên trao đổi dữ liệu JSON qua luồng vào ra chuẩn và không mở cổng mạng.

| Phần                   | Công nghệ                                |
| :--------------------- | :--------------------------------------- |
| Ứng dụng Windows       | C#, .NET 10, WinUI 3, Win2D              |
| Nhận diện chữ viết tay | TexTeller 3, ONNX Runtime, chạy bằng CPU |
| Giải toán              | Python, SymPy                            |
| Bản web                | Node.js, JavaScript, Canvas              |

## Phát triển

### Kiểm thử

Chạy từ thư mục gốc của dự án:

```powershell
dotnet test win-app\engine\WbxEngine.Tests
tools\hwr_bench\.venv\Scripts\python tools\hwr_bench\solver.py
tools\hwr_bench\.venv\Scripts\python tools\hwr_bench\normalize.py
npm test --prefix server
```

### Đóng gói

Sau khi hoàn thành bước 2 ở phần cài đặt, chạy:

```powershell
powershell -ExecutionPolicy Bypass -File tools\package.ps1
```

Lệnh này xóa thư mục `dist` cũ rồi tạo `dist\WhiteBoardX-win-x64.zip`. Gói đã kèm .NET, Python và mô hình nhận diện, nên máy nhận chỉ cần giải nén và mở `WhiteBoardX.exe`.

Nếu Python không nằm ở `C:\Program Files\Python313`, thêm tham số `-PythonHome` cùng đường dẫn đến thư mục Python.

## Lộ trình

- **Đã có:** bảng viết tay nhiều trang, nhận diện công thức, giải toán, lời giải từng bước, đồ thị, bảng biến thiên, bảng xét dấu, hình không gian, nhập và xuất PDF.
- **Đang thực hiện:** nâng độ đúng của nhận diện chữ viết tay, mở rộng lời giải từng bước.
- **Dự kiến:** ghi lại bài giảng, dựng hình không gian từ nét phác, hỗ trợ màn hình tương tác trong lớp học.

## Tài liệu

| Tài liệu                                         | Nội dung                                    |
| :----------------------------------------------- | :------------------------------------------ |
| [PROJECT.md](PROJECT.md)                         | Định hướng sản phẩm, người dùng và lộ trình |
| [docs/KE-HOACH.md](docs/KE-HOACH.md)             | Công việc hiện tại và quy trình làm việc    |
| [docs/DESIGN.md](docs/DESIGN.md)                 | Kiến trúc và định dạng tệp bảng             |
| [docs/AI-SERVICE.md](docs/AI-SERVICE.md)         | Dịch vụ nhận diện và giải toán              |
| [docs/input-map.md](docs/input-map.md)           | Phím tắt và thao tác                        |
| [docs/TEST-CHECKLIST.md](docs/TEST-CHECKLIST.md) | Danh sách kiểm thử bằng tay                 |
| [RESEARCH.md](RESEARCH.md)                       | Nghiên cứu ban đầu, lưu để tham khảo        |

## Tác giả

Vương Trí Bách thiết kế và phát triển WhiteBoardX.
