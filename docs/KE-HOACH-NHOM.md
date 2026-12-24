# WhiteBoardX — Kế hoạch chia việc cho 3 người

> Lập ngày 2026-11-27, cập nhật 2026-12-22. Trạng thái: **bản nháp, chờ chốt mục 8**.
>
> `README.md`, `PROJECT.md` và `docs/DESIGN.md` đã khớp với tài liệu này (2026-12-22). `RESEARCH.md` là nghiên cứu ban đầu: phần phân vai và nhận diện ở đó (Mathpix cloud, engine C++/Rust) không còn áp dụng.

## 1. Quyết định đang áp dụng

- Windows (PC) làm trước; TV làm sau.
- Nhận diện công thức **chạy local, không dùng cloud**. Đi kèm CPython riêng để chạy model và SymPy (SymPy chạy tiến trình con vì giấy phép LGPL; sản phẩm đóng mã nguồn).
- Hiển thị LaTeX trong app WinUI **tự vẽ bằng Win2D**, không dùng WebView2 hay KaTeX.
- Thứ tự tính năng AI: **nhận diện → đồ thị → 3D**.
- Quy ước toán: dấu `.` là **nhân**, thập phân dùng `,`; riêng `0.5` (số 0 đứng riêng trước dấu chấm) được hiểu là thập phân vì model hay đọc dấu phẩy thành dấu chấm. Hiển thị **giữ kiểu viết** của người dùng, chỉ **chuẩn hóa khi tính toán**.
- Thuật ngữ giao diện: "Tẩy", "Bút dạ quang". Giao diện song ngữ Việt – Anh.

## 2. Ai sở hữu phần nào

|                     | **A — AI**                                          | **B — Backend & tính năng**                                                    | **C — Frontend**                                                   |
| ------------------- | --------------------------------------------------- | ------------------------------------------------------------------------------ | ------------------------------------------------------------------ |
| Thư mục             | `AI/` (mới)                                         | `win-app/engine/`, `server/src/`, `server/test/store.test.js`, `solver/` (mới) | `win-app/Wbx.App/`, `server/public/`, `server/test/engine.test.js` |
| Trách nhiệm         | Dữ liệu, model, train, đo đạc, tiến trình nhận diện | Engine C#, lưu board, gọi tiến trình AI, giải toán, đóng gói                   | Giao diện WinUI và web, trải nghiệm viết, vẽ LaTeX và đồ thị       |
| Giao cho người khác | Dịch vụ nhận diện theo hợp đồng ở mục 3             | API C# cho app gọi; schema board                                               | Bản dựng chạy được để cả nhóm thử                                  |

Cần biết trước khi nhận việc:

- **App WinUI không gọi server Node.** App lưu board qua `BoardStore` (C#) trong `WbxEngine`. `server/` chỉ phục vụ web client.
- **"Frontend" gồm hai giao diện.** WinUI là chính (PC trước), web là phụ.
- `server/public/engine/ink.js` (web) và `WbxEngine/Ink` (C#) là **hai bản riêng** của cùng pipeline nét vẽ. Sửa hành vi nét ở một bên thì báo bên kia.

## 3. Hợp đồng giao tiếp (chốt đầu tiên)

Đây là **đề xuất**, B và A cùng chốt ở mốc M1. Sau đó muốn đổi phải được cả hai bên đồng ý.

### 3.1. Backend (B) ↔ Dịch vụ AI (A)

**Đã làm** (`tools/hwr_bench/service.py`, `WbxEngine/Ai/AiService.cs`). Tiến trình Python local, trao đổi **mỗi dòng một JSON qua stdin/stdout** (không mở cổng mạng, không thêm thư viện web), **mã hóa UTF-8** ở cả hai đầu. Khi sẵn sàng, dịch vụ in `{"v":1,"ready":true,"ms":N}`. Dịch vụ xử lý lần lượt từng yêu cầu; app chờ tối đa 20 s mỗi yêu cầu.

**App tự dựng ảnh PNG** từ các nét được khoanh (nền trắng, chừa lề theo độ dày bút, tối đa 2× và 2048 px) rồi gửi **đường dẫn ảnh**, không gửi nét vẽ.

Đo trên ảnh do app dựng (2026-11-29, 20 công thức, 1 người viết): đúng 18/20 theo cách chấm của `bench.py`; 16/20 khi phân biệt `,` với `.` (đã tính quy tắc `0.5`), giải ra đúng 16/20; trung vị 1,1–1,3 s mỗi công thức.

Nhận diện:

```json
{"v":1,"id":"r1","op":"recognize","image":"C:/.../wbx-sel.png"}
{"v":1,"id":"r1","ok":true,"latex":"3 . 4","latexCompute":"3\\cdot 4","model":"texteller3-int8","ms":1100}
```

Cách đọc khác của ảnh vừa nhận diện (app hỏi ngay sau khi hiện thẻ, để kết quả đầu không phải chờ). Tối đa 2, chắc nhất trước, có thể rỗng:

```json
{"v":1,"id":"a1","op":"alternatives"}
{"v":1,"id":"a1","ok":true,"choices":[{"latex":"3/4","latexCompute":"3/4"}],"ms":400}
```

Giải / tính:

```json
{"v":1,"id":"r2","op":"solve","latex":"x+2=5"}
{"v":1,"id":"r2","ok":true,"result":"x = 3","ms":40}
```

Lời giải từng bước (phím `Shift+S`), dòng cuối là đáp án của `solve`:

```json
{"v":1,"id":"s1","op":"steps","latex":"2x+1=5"}
{"v":1,"id":"s1","ok":true,"result":"\\begin{aligned}\\Leftrightarrow 2 x = 4\\\\ \\Leftrightarrow x = 2\\end{aligned}","ms":40}
```

Đồ thị (phím `G`):

```json
{"v":1,"id":"r3","op":"graph","latex":"y=ax^2"}
{"v":1,"id":"r3","ok":true,"curves":[{"row":0,"y":{"op":"mul","args":[{"v":"a"},{"op":"pow","args":[{"v":"x"},{"n":2.0}]}]}}],
 "params":["a"],"points":[],"ms":30}
```

Bảng biến thiên (phím `B`):

```json
{"v":1,"id":"r4","op":"table","latex":"y=\\frac{x+1}{x-1}"}
{"v":1,"id":"r4","ok":true,"derivative":"- \\frac{2}{\\left(x - 1\\right)^{2}}","signs":["-","-"],
 "columns":[{"x":"-\\infty","y":"1"},{"x":"1","d":"||","left":"-\\infty","right":"+\\infty"},{"x":"+\\infty","y":"1"}],"ms":15}
```

Lỗi:

```json
{"v":1,"id":"r2","ok":false,"error":{"code":"unsupported","message":"..."}}
```

| Trường         | Ý nghĩa                                                                                                   |
| -------------- | --------------------------------------------------------------------------------------------------------- |
| `image`        | Đường dẫn ảnh PNG do app tạo; app xoá sau khi nhận trả lời.                                               |
| `latex` (trả)  | Chuỗi để **hiển thị**, giữ kiểu viết (`normalize.fix`).                                                   |
| `latexCompute` | Chuỗi để **tính toán** theo quy ước mục 1 (`normalize.for_compute`).                                      |
| `latex` (gửi)  | Cho `solve`: chuỗi tính hoặc chuỗi hiển thị, dịch vụ tự áp quy ước.                                       |
| `result`       | LaTeX của kết quả.                                                                                        |
| `curves`       | Các đường của `graph`: `{"row","y":cây}` là nhánh y theo x; `{"row","x":số}` là đường thẳng đứng của hệ. `row` là dòng của hệ. |
| cây biểu thức  | `{"n":số}`, `{"p":tử,"q":mẫu}` (giữ mẫu để căn bậc lẻ của số âm ra số thực), `{"v":tên}`, `{"op":add\|mul\|pow\|sin\|cos\|tan\|cot\|exp\|ln\|abs,"args":[...]}`; tối đa 400 nút. Mẫu cách tính: `solver._value`. |
| `params`       | Chữ cái ngoài x, y, e, π: tham số có thanh kéo và ô số (tối đa 4). Hệ có tham số: đúng hai phương trình theo x, y, không có z. |
| `points`       | Giao điểm của hệ `[[x,y],...]`, lấy từ đúng cách giải của `solve`; giải không được thì rỗng.               |
| `cross`        | `true` khi hệ có tham số: `points` rỗng, app tự tính giao điểm của dòng 0 và 1 theo giá trị tham số (`GraphPlot.Crossings`). |
| `derivative`   | LaTeX của y' (đã rút gọn; phân thức giữ mẫu dạng nhân tử).                                                 |
| `columns`      | Các cột của bảng, trái sang phải, mọi giá trị là LaTeX. Mút: `{"x","y"}` (giới hạn nếu ở ±∞). Điểm y' = 0: thêm `"d":"0"`. Hàm xác định mà y' không tồn tại (√x tại 0): thêm `"d":"\|\|"`. Hàm không xác định: `{"x","d":"\|\|","left","right"}`, không có `y`; `left`, `right` là giới hạn và chỉ có ở phía mà hàm xác định (điểm bị bỏ như `(x²−1)/(x−1)` tại 1 có giới hạn hữu hạn). Số không viết gọn được thì có `\approx`. |
| `signs`        | Dấu y' (`+`/`-`) trên từng khoảng giữa hai cột liên tiếp; `/` là khoảng hàm không xác định (app gạch chéo).                                                  |
| `error.code`   | `bad_request`, `not_found`, `internal`; riêng `solve`/`steps`/`graph`/`table` thêm `unsupported`, `undefined`, `too_large`, `timeout`. |

`solve` hỗ trợ số học, rút gọn, phương trình một ẩn trên số thực (đa thức, phân thức, căn, mũ, logarit, lượng giác) và hệ 2–4 phương trình đa thức bậc ≤ 3 viết trong `cases`; mỗi phép tính bị dừng sau 5 s. Đọc `\sin \cos \tan \cot \ln \log \pi`; `e` là số Euler, trừ khi là ẩn duy nhất của phương trình (`e+2=5`). Phương trình lượng giác ra họ nghiệm (`x = \frac{\pi}{6} + k2\pi \; \vee \; … \left(k \in \mathbb{Z}\right)`, radian). Thêm `, x \in [a; b]` vào phương trình ẩn `x` thì liệt kê nghiệm trong khoảng; mút có thể là `\infty`, trừ phương trình lượng giác. Bất phương trình một ẩn (một dấu `<`, `>`, `\le`, `\ge`, cùng các loại hàm trên) ra hợp các khoảng: `x \in \left(-\infty; 1\right) \cup \left[2; +\infty\right)`, hoặc `x \neq 1` khi chỉ bỏ vài điểm; có lượng giác thì phải kèm khoảng hữu hạn. Không chứng minh được là đủ nghiệm thì báo `unsupported`. Chưa hỗ trợ: bất phương trình kép (`1 < x < 3`), hệ bất phương trình, giá trị tuyệt đối, hệ có hàm siêu việt, phương trình có `√(sin x)` hoặc `2^{x²}` cùng số hạng khác, đồng nhất thức có điều kiện (`ln x² = 2ln x`). `a\frac{b}{c}` là hỗn số chỉ khi `a`, `b`, `c` đều là số nguyên dương, còn lại là phép nhân.

`steps` viết lời giải theo mẫu SGK, chỉ gồm ký hiệu toán: phương trình bậc nhất, bậc hai (Δ), tích và đa thức phân tích được thành nhân tử bậc ≤ 2, phân thức (dòng `D:` là điều kiện, `\notin D` là nghiệm bị loại); bất phương trình bậc nhất, bậc hai. Hệ số phải hữu tỉ. Dạng khác báo `unsupported` dù `solve` giải được.

`graph` vẽ `y = …`, `f(x) = …`, biểu thức theo x, phương trình có y bậc ≤ 2 (vd đường tròn: hai nhánh), và hệ chỉ gồm ẩn x, y. Đọc thêm `\sin \cos \tan \cot \ln \exp`, `\log` (cơ số 10), `\pi`, `|x|`, `e`. Thêm `, x \in [a; b]` thì chỉ vẽ hàm trên khoảng đó (`from`, `to` như một khúc; mút hở vẽ chấm rỗng); chưa dùng được cho hệ, hàm từng khúc và đường tròn. Phương trình chỉ có x (`x+2=5`) báo `unsupported`: dùng `solve`.

`table` nhận `y = …`, `f(x) = …` hoặc biểu thức theo x, không tham số: đa thức, phân thức (bậc tử/mẫu ≤ 8), căn, mũ, logarit, lượng giác; tối đa 6 cột giữa hai mút (`too_large` nếu vượt). Thêm `, x \in [a; b]` (hoặc `(a; b)`, mút có thể là `\infty`) để xét trên một khoảng; hàm lượng giác không ghi khoảng thì lấy `[0; 2π]`. Nghiệm của y' được tìm chính xác hoặc bằng định lý Rolle; không chứng minh được là đủ nghiệm thì báo `unsupported`, không đưa ra bảng thiếu điểm. Chưa hỗ trợ: giá trị tuyệt đối (gồm `√(x²)`), căn bậc lẻ của biểu thức có thể âm, tổng mũ và lượng giác, hàm hằng. `x^{1/2}` có miền x > 0, `√x` có miền x ≥ 0.

### 3.2. Backend (B) ↔ Frontend (C): công thức trên board

Lưu trong `objects[]` (định dạng ở `docs/DESIGN.md §2`). Giới hạn hiện có: tối đa 500 object, `props` tối đa 32 KB.

```json
{"id":"o1","type":"latex",
 "props":{"latex":"3 . 4","latexCompute":"3\\cdot 4","x":120,"y":80,"width":160,"height":48,
          "sourceStrokeIds":["s1","s2"],"edited":false,"model":"texteller3-int8"}}
```

API C# (`AiService`): `RecognizeAsync(pngPath, ct)`, `SolveAsync(latex, ct)`, `StepsAsync(latex, ct)`, `GraphAsync(latex, ct)` và `TableAsync(latex, ct)` trả về kết quả hoặc lỗi có mã, không ném lỗi thô lên giao diện. Giải xong, object có thêm `result`, `resultWidth`, `resultHeight`; lời giải từng bước cũng nằm trong `result`, dạng nhiều dòng `\begin{aligned}…\end{aligned}`.

Vẽ đồ thị xong (phím `G`), đồ thị là **object riêng** `{"type":"graph2d","props":{"graph":…,"x","y","width","height","sourceId"}}`: `graph` gồm `curves`, `params`, `points` như 3.1, cộng `values` (vị trí thanh kéo, mặc định 1) và `view` (khung `[x0,y0,x1,y1]` chốt lúc vẽ); `sourceId` là công thức đã vẽ ra nó. Khối mới đặt bên phải cả khối công thức (cách 24), kéo, xoá và hoàn tác độc lập; sửa hay xoá công thức không đụng tới đồ thị, bấm `G` lần nữa trên công thức thì cập nhật khối cũ (giữ chỗ và giá trị tham số). File cũ có `graph`, `graphWidth`, `graphHeight` trong object `latex` được tách thành `graph2d` khi mở (`GraphObject.Split`). App đọc lại cây bằng `WbxEngine/Graph/GraphExpr.cs` và từ chối cây ngoài ngữ pháp (file board có thể bị sửa tay). Web chưa vẽ đồ thị nhưng giữ nguyên object khi lưu.

Lập bảng biến thiên xong, object có thêm `table` (`derivative`, `columns`, `signs` như 3.1), `tableWidth`, `tableHeight`. Bảng nằm dưới công thức (cách 16), dưới cả kết quả giải nếu có. App kiểm hình dạng bằng `TableData.IsValid()` (`WbxEngine/Table/TableLayout.cs`), sai thì không vẽ.

Khối 3D là object `geometry3d` (không cần AI): tham số khối, góc nhìn, điểm, đoạn và thiết diện; định dạng ở `docs/DESIGN.md §2.1`. Web chưa vẽ khối nhưng giữ nguyên object khi lưu.

### 3.3. Bản giả lập (mock)

Không còn cần: dịch vụ thật đã chạy theo đúng hợp đồng ở 3.1.

## 4. Việc của A — Hệ thống nhận diện AI (`AI/`)

### Hiện trạng đã đo

|                                       |                                                                                 |
| ------------------------------------- | ------------------------------------------------------------------------------- |
| Model dẫn đầu                         | TexTeller3 int8 (ONNX, CPU), khoảng 304 MB trên đĩa                             |
| Độ đúng `test`, nhóm cơ bản           | **209/251 = 83,3%** (khoảng tin cậy 95%: 78,2–87,4)                             |
| Gồm cả kiểu `*`, `^`, `:` (tham khảo) | 230/286 = 80,4%                                                                 |
| Yếu nhất trong các kiểu đủ mẫu        | Chia `/` 20/27, mũ viết nhỏ 35/46                                               |
| Tốc độ, RAM đỉnh                      | khoảng 1,1 s mỗi công thức, 0,7 GB (đo trên `dev`); thời gian khởi động chưa đo |
| So sánh trên `dev`                    | PP-FormulaNet-L và pix2text-mfr kém rõ rệt                                      |

### Việc cần làm (theo thứ tự)

1. **Chuyển `tools/hwr_bench/` vào `AI/`.**
   - `bench.py` (`DATA`) và `prepare.py` (thư mục mặc định) tính đường dẫn theo `parents[2]`, cần sửa theo vị trí mới.
   - Đổi các dòng `tools/hwr_bench/.venv`, `models/` trong `.gitignore`.
   - Tạo lại venv (venv không di chuyển được).
   - Xong khi: `metric.py`, `normalize.py` tự kiểm đạt và `report --split dev --norm` ra đúng số cũ (69/85).
2. **Giấy phép TexTeller.** Mã nguồn và trọng số int8: Apache-2.0; gói cài đã kèm giấy phép và ghi nguồn (`tools/licenses/`). **Còn mở:** giấy phép của dữ liệu dùng để train model chưa rõ; cần làm rõ trước khi bán bản đóng mã nguồn.
3. **Dịch vụ nhận diện** theo mục 3.1. **Đã làm** (`service.py`); mock không còn cần.
4. **Đo lại** trên ảnh dựng từ nét của app. **Đã đo sơ bộ** (20 công thức, một người viết, mục 3.1); cần thêm người viết. Cách đo: chép `tools/hwr_bench/ink_samples.tsv` (50 công thức) lên một bảng trong app rồi chạy `ink.py`.
5. **Thu dữ liệu:**
   - Khoảng 200 mẫu mới (ít nhất 25 mẫu mỗi kiểu), có cột **người viết**, thập phân dùng `,`.
   - Ưu tiên chia `:`, mũ `^`, nhân viết liền, nhân `.`. Nên lưu cả nét vẽ, không chỉ ảnh.
   - Làm **tập `test` mới**: tập hiện tại đã dùng xong cho cấu hình này.
6. **Làm lại các kiểu đang tạm loại** `*`, `^`, `:` (`SKIP_STYLES` trong `bench.py`).
7. **Cải thiện model** cho lỗi đọc nhầm chữ số và gạch `/` viết thẳng bị đọc thành `1`. Cần GPU. Chỉ làm sau khi chốt tiêu chí đạt (mục 8).

Quy tắc đo: chỉnh trên `dev`, đo `test` một lần, không sửa quy tắc theo lỗi trên `test`. Không train trên bộ mẫu đang dùng để đo.

### Cần nhận bàn giao

`data/user_samples/` **không nằm trong git**: file zip gốc, `labels.tsv`, `labels_review.tsv`, và đặc biệt `fixes.tsv`, `styles.tsv` (nhãn sửa và kiểu viết, làm bằng tay). Chép tay cả thư mục cho A và giữ một bản sao lưu.

Cài đặt (Python 3.13; chuỗi lệnh này chưa được thử trên máy mới):

```powershell
cd tools\hwr_bench
python -m venv .venv
.\.venv\Scripts\pip install -r requirements.txt
.\.venv\Scripts\python download.py texteller
.\.venv\Scripts\python prepare.py
.\.venv\Scripts\python bench.py run texteller --split dev
.\.venv\Scripts\python bench.py report --split dev --norm
```

## 5. Việc của B — Backend & tính năng

1. Cùng A chốt hợp đồng 3.1; cùng C chốt 3.2.
2. **Gọi tiến trình AI từ C#:** khởi động, giữ chạy sẵn, giới hạn thời gian, hủy yêu cầu, tự khởi động lại khi tiến trình chết. App vẫn dùng bình thường khi AI hỏng. **Đã làm** (`WbxEngine/Ai/AiService.cs`).
3. **Schema `latex`** trong `BoardDocument` và `server/src/validate.js`; có test cho cả hai.
4. **Giải toán bằng SymPy**: rút gọn, giải phương trình, đạo hàm; giới hạn thời gian chạy; không `eval` chuỗi người dùng. **Đã làm** (hiện ở `tools/hwr_bench/solver.py`, chờ chốt vị trí ở mục 8): số học, rút gọn, phương trình một ẩn, hệ 2–4 phương trình (phím `S`), từ 2026-12-22 thêm mũ, logarit, lượng giác và khoảng tự chọn; tiến trình con, dừng sau 5 s, đọc qua cây cú pháp `metric.parse`. Đạo hàm và bảng biến thiên (phím `B`, op `table`, 2026-12-04): đa thức và phân thức theo x, có điểm cực trị, điểm không xác định và giới hạn hai phía, giới hạn ở ±∞; từ 2026-12-22 thêm căn, mũ, logarit, lượng giác và khoảng tự chọn.
5. **Dữ liệu đồ thị 2D** cho C vẽ (có tham số kéo được). **Đã làm** (2026-12-02): op `graph` (`solver.graph`), cây biểu thức và bộ tính C# (`WbxEngine/Graph/`), lấy mẫu có ngắt tiệm cận và tìm mép miền xác định.
6. **Đóng gói:** **đã làm** (`tools/package.ps1`, `dist\WhiteBoardX-win-x64.zip` 369 MB, giải nén 783 MB, gồm CPython, onnxruntime và model). Chưa thử trên máy khác (`docs/TEST-CHECKLIST.md` mục 20).
7. Sau MVP: đồng bộ PC ↔ server (PC đang lưu JSON **PascalCase**, web dùng **camelCase**), thu nét vẽ có xin phép.
8. Khối 3D: phần suy ra hình từ nét phác. Làm sau đồ thị.

Kiểm tra: `cd server; node --test` và `dotnet test win-app/engine/WbxEngine.Tests` (Node ≥ 20, .NET 10 SDK).

## 6. Việc của C — Frontend

1. **Kiểm phần đã có trên máy thật:** vẽ bằng bút, đo độ trễ p95 (mục tiêu ≤ 35 ms); thử trình chiếu, đổi tên và xóa board.
2. **Luồng nhận diện** (phím `R`). **Đã làm trên WinUI**:
   - khoanh vùng nét cần nhận diện;
   - trạng thái đang xử lý (khoảng 1 giây trở lên), hủy được;
   - xem kết quả, **sửa tay hoặc gõ LaTeX** khi sai;
   - thông báo rõ khi AI không chạy được.
3. **Vẽ LaTeX bằng Win2D.** **Đã làm** (`WbxEngine/Formula/`), gồm cả hệ `cases`. Chưa có: `matrix`, `aligned` không ngoặc (hiện chuỗi thô).
4. **Đồ thị 2D** có thanh kéo tham số (dữ liệu từ B). **Đã làm trên WinUI** (2026-12-02): phím `G` / nút "Đồ thị", lưới và trục có nhãn, mỗi dòng của hệ một màu Okabe–Ito và một kiểu nét, chú thích (1), (2)…, giao điểm có nhãn tọa độ, thanh kéo −10…10 (ghi sau khi thả 0,4 s, một bước hoàn tác). Đã thêm 2026-12: kéo, phóng to và đổi cỡ đồ thị, nhiều hàm, hàm từng khúc, tiếp tuyến, tô miền. Chưa có: đường ẩn F(x, y) = 0 bậc y > 2, hệ 3–4 ẩn, đồ thị trên web.
5. **Bảng biến thiên** (dữ liệu từ B). **Đã làm trên WinUI** (2026-12-04): phím `B` / nút "Lập BBT", dòng `y' = …` rồi bảng ba hàng `x`, `y'`, `y` kiểu SGK (mũi tên chéo, giá trị cao/thấp theo chiều biến thiên, vạch `||` tại điểm không xác định), trình đọc màn hình đọc tóm tắt đồng biến/nghịch biến và cực trị. Từ 2026-12-22: căn, mũ, logarit, lượng giác, gạch chéo khoảng không xác định. Chưa có: giá trị tuyệt đối, hàm có tham số, tiệm cận xiên, bảng trên web.
6. **Khối 3D.** **Đã làm trên WinUI** (2026-12-04), Win2D, chiếu song song: phím `K` / menu Thêm → 18 khối có sẵn (chóp, tứ diện, lăng trụ, lập phương, hộp, trụ, nón, nón cụt, cầu), vẽ kiểu SGK (cạnh khuất nét đứt, nhãn đỉnh); xoay bằng tay nắm, nút hoặc phím mũi tên, nút "Về góc SGK"; thêm điểm chia đoạn, đoạn nối, thiết diện qua ba điểm (tô cam); trình đọc màn hình đọc tên khối, cạnh khuất và phần dựng thêm. Chưa có: xoá riêng điểm/đoạn (chỉ hoàn tác), đổi tên đỉnh, sửa kích thước bằng kéo, dựng trên khối tròn xoay, khoảng cách/góc/thể tích, khối 3D trên web.
7. **Nội dung và đứng lớp trên WinUI: đã làm** (2026-12): hộp chữ, công thức gõ, ảnh, bút laser, đậy đáp án, sao chép, bảng nhiều trang, xuất PDF.
8. Web client: sửa lỗi; có thêm tính năng AI hay không thì chờ chốt (mục 8).

Giữ nguyên: design "WhiteBoardX Design System", `docs/input-map.md`, mọi chuỗi mới có cả Việt và Anh (`Strings.cs`, `i18n.js`).

Kiểm tra: `dotnet build win-app/Wbx.App`, chạy thử app và web.

## 7. Mốc phối hợp

Không đặt ngày; mốc sau phụ thuộc mốc trước.

| Mốc                   | A                                       | B                           | C                          | Xong khi                                                      |
| --------------------- | --------------------------------------- | --------------------------- | -------------------------- | ------------------------------------------------------------- |
| **M0** Chuẩn bị       | Nhận dữ liệu, chạy lại được số đo       | Chạy được test              | Chạy được app và web       | Cả ba build và test được trên máy mình                        |
| **M1** Hợp đồng       | Chuyển vào `AI/`, giao mock             | Chốt 3.1, 3.2               | Chốt 3.2                   | Mock trả lời đúng hợp đồng                                    |
| **M2** Nối thông      | Dịch vụ thật                            | Gọi tiến trình, lưu `latex` | Khoanh vùng → hiện kết quả | Viết công thức đơn giản trong app và thấy LaTeX               |
| **M3** Chất lượng     | Đo trên nét của app, mẫu mới, giấy phép | Đóng gói thử                | Sửa tay, vẽ LaTeX đủ dùng  | Đạt tiêu chí mục 8 trên `test` mới; máy sạch cài và chạy được |
| **M4** Giải và đồ thị | Cải thiện model                         | SymPy, dữ liệu đồ thị, BBT  | Đồ thị, thanh kéo, BBT     | Viết hàm số → thấy đồ thị và bảng biến thiên (WinUI: đạt, chưa thử tay trên máy thật) |
| **M5** 3D             | —                                       | Suy hình                    | Hiển thị, xoay             | Chèn khối, xoay, dựng thiết diện (WinUI: đạt, chưa thử tay trên máy thật); còn suy hình từ nét phác |

## 8. Cần chốt

Cột "Hiện trạng" ghi code đang làm thế nào (2026-12-03), không phải quyết định của nhóm.

| #   | Câu hỏi                                                                      | Đề xuất                                                                            | Hiện trạng                                                                                   |
| --- | ---------------------------------------------------------------------------- | ---------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------- |
| 1   | Ai sở hữu `WbxEngine` (gồm cả phần nét vẽ)?                                  | B sở hữu; C đề xuất thay đổi phần nét qua PR                                       | —                                                                                            |
| 2   | Có tiếp tục phát triển web client không?                                     | Chỉ sửa lỗi, chưa thêm AI                                                          | Web chưa có AI; giữ nguyên object công thức khi lưu                                          |
| 3   | SymPy thuộc ai, chạy chung tiến trình với model không?                       | B sở hữu `solver/`; **một** tiến trình Python (đỡ RAM, một bộ cài), A giữ điểm vào | Một tiến trình (`service.py`); SymPy chạy trong tiến trình con riêng để dừng được sau 5 s |
| 4   | Trao đổi qua stdin/stdout hay HTTP (FastAPI)?         | stdin/stdout cho bản đầu                                                           | stdin/stdout, mỗi dòng một JSON (mục 3.1)                                                    |
| 5   | Tiêu chí đạt: ≥ 90% tổng thể, ≥ 90% từng kiểu, hay ≥ 85% như `RESEARCH §11`? | Chốt trước M3; nó quyết định A có phải train model không                           | Đang đạt 83,3% trên `test` (mục 4)                                                           |
| 6   | Tên và vị trí thư mục `solver/`                                              | Thư mục gốc của repo                                                               | Chưa tách: `tools/hwr_bench/solver.py`                                                       |

## 9. Quy tắc làm việc chung

- Mỗi người một nhánh tách từ `develop` (`ai/…`, `be/…`, `fe/…`), gộp bằng Pull Request, người khác xem trước khi gộp.
- Chỉ sửa trong thư mục mình sở hữu. Cần sửa phần của người khác thì mở PR cho họ duyệt.
- Đổi hợp đồng ở mục 3: cập nhật tài liệu này trong cùng PR, cả hai bên đồng ý.
- Chạy test và build trước khi gộp; lỗi thì ghi rõ, không bỏ qua (`CLAUDE.md §3`).
- Commit theo Conventional Commits. Không commit `data/user_samples/`, `data/ink/`, model, venv, khóa bí mật.
- Đổi quyết định thì cập nhật `README.md`, `PROJECT.md`, `docs/DESIGN.md` trong cùng PR.
