# WhiteBoardX: dịch vụ nhận diện và giải toán

> Đặc tả giữa ứng dụng Windows và tiến trình Python, cùng cách đo độ đúng của nhận diện. Đổi giao thức thì cập nhật tài liệu này trong cùng Pull Request.

## 1. Giao thức

Mã nguồn: `tools/hwr_bench/service.py` (Python) và `WbxEngine/Ai/AiService.cs` (C#). Đây là một tiến trình Python chạy trên máy, trao đổi **mỗi dòng một JSON qua stdin/stdout** (không mở cổng mạng, không thêm thư viện web), **mã hóa UTF-8** ở cả hai đầu. Khi sẵn sàng, dịch vụ in `{"v":1,"ready":true,"ms":N}`. Dịch vụ xử lý lần lượt từng yêu cầu; app chờ tối đa 60 s khi nhận diện, 20 s với yêu cầu khác. Quá hạn thì app khởi động lại dịch vụ, trừ `ping` và `alternatives` (chỉ bỏ kết quả).

**App tự dựng ảnh PNG** từ các nét được khoanh (nền trắng, chừa lề theo độ dày bút, tối đa 2× và 2048 px) rồi gửi **đường dẫn ảnh**, không gửi nét vẽ.

Đo trên ảnh do app dựng (2026-11-29, 20 công thức, 1 người viết): đúng 18/20 theo cách chấm của `bench.py`; 16/20 khi phân biệt `,` với `.` (đã tính quy tắc `0.5`), giải ra đúng 16/20; trung vị 1,1–1,3 s mỗi công thức.

Nhận diện:

```json
{"v":1,"id":"r1","op":"recognize","image":"C:/.../wbx-sel.png"}
{"v":1,"id":"r1","ok":true,"latex":"3 . 4","latexCompute":"3\\cdot 4","model":"texteller3-int8","ms":1100}
```

Cách đọc khác của ảnh vừa nhận diện (app hỏi ngay sau khi hiện thẻ, để kết quả đầu không phải chờ). Tối đa 2, chắc nhất trước, có thể rỗng; dịch vụ ngừng tìm sau khoảng 5 s:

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

Bảng xét dấu (cũng là phím `B`, op `table`, khi công thức là bất phương trình):

```json
{"v":1,"id":"r5","op":"table","latex":"\\frac{x-1}{x+2}\\ge 0"}
{"v":1,"id":"r5","ok":true,"variable":"x","columns":[{"x":"-\\infty"},{"x":"-2"},{"x":"1"},{"x":"+\\infty"}],
 "rows":[{"label":"x - 1","marks":["","","0",""],"signs":["-","-","+"]},{"label":"x + 2","marks":["","0","",""],"signs":["-","+","+"]},
  {"label":"\\frac{x-1}{x+2}","marks":["","||","0",""],"signs":["+","-","+"]}],"ms":60}
```

Lỗi:

```json
{"v":1,"id":"r2","ok":false,"error":{"code":"unsupported","message":"..."}}
```

| Trường         | Ý nghĩa                                                                                                   |
| -------------- | --------------------------------------------------------------------------------------------------------- |
| `image`        | Đường dẫn ảnh PNG do app tạo; app xoá sau khi nhận trả lời.                                               |
| `latex` (trả)  | Chuỗi để **hiển thị**, giữ kiểu viết (`normalize.fix`).                                                   |
| `latexCompute` | Chuỗi để **tính toán** theo quy ước ở [KE-HOACH.md](KE-HOACH.md) mục 1 (`normalize.for_compute`).                                      |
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
| `rows`, `variable` | Chỉ có ở bảng xét dấu: mỗi nhân tử một hàng, hàng cuối là cả biểu thức. `marks` là ký hiệu tại từng cột (`""`, `"0"`, `"\|\|"` là không xác định), `signs` là dấu trên từng khoảng. `variable` là tên ẩn. |
| `error.code`   | `bad_request`, `not_found`, `internal`; riêng `solve`/`steps`/`graph`/`table` thêm `unsupported`, `undefined`, `too_large`, `timeout`. |

`solve` hỗ trợ số học, rút gọn, phương trình một ẩn trên số thực (đa thức, phân thức, căn, mũ, logarit, lượng giác) và hệ 2–4 phương trình đa thức bậc ≤ 3 viết trong `cases`; mỗi phép tính bị dừng sau 5 s. Đọc `\sin \cos \tan \cot \ln \log \pi`; `e` là số Euler, trừ khi là ẩn duy nhất của phương trình (`e+2=5`). Phương trình lượng giác ra họ nghiệm (`x = \frac{\pi}{6} + k2\pi \; \vee \; … \left(k \in \mathbb{Z}\right)`, radian). Thêm `, x \in [a; b]` vào phương trình ẩn `x` thì liệt kê nghiệm trong khoảng; mút có thể là `\infty`, trừ phương trình lượng giác. Bất phương trình một ẩn (một dấu `<`, `>`, `\le`, `\ge`, cùng các loại hàm trên) ra hợp các khoảng: `x \in \left(-\infty; 1\right) \cup \left[2; +\infty\right)`, hoặc `x \neq 1` khi chỉ bỏ vài điểm; có lượng giác thì phải kèm khoảng hữu hạn. Không chứng minh được là đủ nghiệm thì báo `unsupported`. Chưa hỗ trợ: bất phương trình kép (`1 < x < 3`), hệ bất phương trình, giá trị tuyệt đối, hệ có hàm siêu việt, phương trình có `√(sin x)` hoặc `2^{x²}` cùng số hạng khác, đồng nhất thức có điều kiện (`ln x² = 2ln x`). `a\frac{b}{c}` là hỗn số chỉ khi `a`, `b`, `c` đều là số nguyên dương, còn lại là phép nhân.

`steps` viết lời giải theo mẫu SGK, chỉ gồm ký hiệu toán: phương trình bậc nhất, bậc hai (Δ), tích và đa thức phân tích được thành nhân tử bậc ≤ 2, phân thức (dòng `D:` là điều kiện, `\notin D` là nghiệm bị loại); bất phương trình cùng các dạng đó. Hệ số phải hữu tỉ. Bất phương trình tích, phân thức được chuyển vế, quy đồng (không nhân chéo), tách nhân tử rồi tìm nghiệm từng nhân tử; nhận đúng các dạng và giới hạn của bảng xét dấu (`too_large` nếu quá 6 mốc hoặc 6 nhân tử). Bước xét dấu xem ở `table`. Dạng khác báo `unsupported` dù `solve` giải được.

`graph` vẽ `y = …`, `f(x) = …`, biểu thức theo x, phương trình có y bậc ≤ 2 (vd đường tròn: hai nhánh), và hệ chỉ gồm ẩn x, y. Đọc thêm `\sin \cos \tan \cot \ln \exp`, `\log` (cơ số 10), `\pi`, `|x|`, `e`. Thêm `, x \in [a; b]` thì chỉ vẽ hàm trên khoảng đó (`from`, `to` như một khúc; mút hở vẽ chấm rỗng); chưa dùng được cho hệ, hàm từng khúc và đường tròn. Phương trình chỉ có x (`x+2=5`) báo `unsupported`: dùng `solve`.

`table` nhận `y = …`, `f(x) = …` hoặc biểu thức theo x, không tham số: đa thức, phân thức (bậc tử/mẫu ≤ 8), căn, mũ, logarit, lượng giác; tối đa 6 cột giữa hai mút (`too_large` nếu vượt). Thêm `, x \in [a; b]` (hoặc `(a; b)`, mút có thể là `\infty`) để xét trên một khoảng; hàm lượng giác không ghi khoảng thì lấy `[0; 2π]`. Nghiệm của y' được tìm chính xác hoặc bằng định lý Rolle; không chứng minh được là đủ nghiệm thì báo `unsupported`, không đưa ra bảng thiếu điểm. Chưa hỗ trợ: giá trị tuyệt đối (gồm `√(x²)`), căn bậc lẻ của biểu thức có thể âm, tổng mũ và lượng giác, hàm hằng. `x^{1/2}` có miền x > 0, `√x` có miền x ≥ 0.

Với bất phương trình, `table` lập bảng xét dấu: bậc nhất, bậc hai, tích, phân thức; hệ số hữu tỉ, một ẩn, nhân tử bậc ≤ 2 sau khi tách trên ℚ, tối đa 6 mốc và 6 nhân tử (`too_large` nếu vượt), chưa nhận khoảng kèm theo. Một vế bằng 0 thì giữ nhân tử như đã viết, còn lại thì chuyển vế và quy đồng. Tập nghiệm đọc từ hàng cuối phải trùng với đáp án của `solve`, không trùng thì báo `unsupported`.

## 2. Kết quả lưu trên bảng

Lưu trong `objects[]` (định dạng ở [DESIGN.md](DESIGN.md) mục 2). Giới hạn hiện có: tối đa 500 object, `props` tối đa 32 KB.

```json
{"id":"o1","type":"latex",
 "props":{"latex":"3 . 4","latexCompute":"3\\cdot 4","x":120,"y":80,"width":160,"height":48,
          "sourceStrokeIds":["s1","s2"],"edited":false,"model":"texteller3-int8"}}
```

API C# (`AiService`): `RecognizeAsync(pngPath, ct)`, `SolveAsync(latex, ct)`, `StepsAsync(latex, ct)`, `GraphAsync(latex, ct)` và `TableAsync(latex, ct)` trả về kết quả hoặc lỗi có mã, không ném lỗi thô lên giao diện. Giải xong, object có thêm `result`, `resultWidth`, `resultHeight`; lời giải từng bước cũng nằm trong `result`, dạng nhiều dòng `\begin{aligned}…\end{aligned}`.

Vẽ đồ thị xong (phím `G`), đồ thị là **object riêng** `{"type":"graph2d","props":{"graph":…,"x","y","width","height","sourceId"}}`: `graph` gồm `curves`, `params`, `points` như mục 1, cộng `values` (vị trí thanh kéo, mặc định 1) và `view` (khung `[x0,y0,x1,y1]` chốt lúc vẽ); `sourceId` là công thức đã vẽ ra nó. Khối mới đặt bên phải cả khối công thức (cách 24), kéo, xoá và hoàn tác độc lập; sửa hay xoá công thức không đụng tới đồ thị, bấm `G` lần nữa trên công thức thì cập nhật khối cũ (giữ chỗ và giá trị tham số). File cũ có `graph`, `graphWidth`, `graphHeight` trong object `latex` được tách thành `graph2d` khi mở (`GraphObject.Split`). App đọc lại cây bằng `WbxEngine/Graph/GraphExpr.cs` và từ chối cây ngoài ngữ pháp (file board có thể bị sửa tay). Web chưa vẽ đồ thị nhưng giữ nguyên object khi lưu.

Lập bảng biến thiên xong, object có thêm `table` (`derivative`, `columns`, `signs` như mục 1), `tableWidth`, `tableHeight`. Bảng nằm dưới công thức (cách 16), dưới cả kết quả giải nếu có. App kiểm hình dạng bằng `TableData.IsValid()` (`WbxEngine/Table/TableLayout.cs`), sai thì không vẽ. Bảng xét dấu nằm cùng chỗ, có thêm `rows` và `variable`; bản app trước thay đổi này không vẽ được và làm mất hai trường đó nếu sửa rồi lưu lại công thức.

Khối 3D là object `geometry3d` (không cần AI): tham số khối, góc nhìn, điểm, đoạn và thiết diện; định dạng ở [DESIGN.md](DESIGN.md) mục 2.1. Web chưa vẽ khối nhưng giữ nguyên object khi lưu.

## 3. Độ đúng của nhận diện

| Số đo                                 | Kết quả                                                                         |
| ------------------------------------- | ------------------------------------------------------------------------------- |
| Model dẫn đầu                         | TexTeller3 int8 (ONNX, CPU), khoảng 304 MB trên đĩa                             |
| Độ đúng `test`, nhóm cơ bản           | **209/251 = 83,3%** (khoảng tin cậy 95%: 78,2–87,4)                             |
| Gồm cả kiểu `*`, `^`, `:` (tham khảo) | 230/286 = 80,4%                                                                 |
| Yếu nhất trong các kiểu đủ mẫu        | Chia `/` 20/27, mũ viết nhỏ 35/46                                               |
| Tốc độ, RAM đỉnh                      | khoảng 1,1 s mỗi công thức, 0,7 GB (đo trên `dev`); thời gian khởi động chưa đo |
| So sánh trên `dev`                    | PP-FormulaNet-L và pix2text-mfr kém rõ rệt                                      |

Mục tiêu: từ 90% trên một tập `test` mới. Tập `test` hiện tại đã dùng xong cho cấu hình này, nên không dùng lại để đánh giá cải tiến.

Quy tắc đo:

- Chỉnh trên `dev`, đo `test` một lần, không sửa quy tắc theo lỗi trên `test`.
- Không huấn luyện trên bộ mẫu đang dùng để đo.

Việc cần làm để đạt mục tiêu:

1. Đo trên nét viết trong ứng dụng: chép `tools/hwr_bench/ink_samples.tsv` (50 công thức) lên một bảng, rồi chạy `ink.py`.
2. Thu khoảng 200 mẫu mới, ít nhất 25 mẫu mỗi kiểu, có cột người viết. Ưu tiên chia `:`, mũ `^`, nhân viết liền và nhân `.`. Nên lưu cả nét vẽ, không chỉ ảnh.
3. Lập tập `test` mới từ các mẫu đó, người viết khác với tập `dev`.
4. Làm lại các kiểu đang tạm loại `*`, `^`, `:` (`SKIP_STYLES` trong `bench.py`).
5. Cải thiện mô hình cho lỗi đọc nhầm chữ số và gạch `/` viết thẳng bị đọc thành `1`. Việc này cần GPU.

### Chạy bộ đo

Dữ liệu ở `data/user_samples/`, không nằm trong git: tệp zip gốc, `labels.tsv`, `labels_review.tsv`, `fixes.tsv` và `styles.tsv` (nhãn sửa và kiểu viết, làm bằng tay). Cần giữ một bản sao lưu.

Dùng Python 3.13. Chuỗi lệnh này chưa được thử trên máy mới.

```powershell
cd tools\hwr_bench
python -m venv .venv
.\.venv\Scripts\pip install -r requirements.txt
.\.venv\Scripts\python download.py texteller
.\.venv\Scripts\python prepare.py
.\.venv\Scripts\python bench.py run texteller --split dev
.\.venv\Scripts\python bench.py report --split dev --norm
```
