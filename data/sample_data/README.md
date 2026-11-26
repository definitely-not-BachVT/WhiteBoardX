# sample_data — mẫu định dạng cho bộ đo nhận diện công thức

> **3 ảnh ở đây chỉ minh họa ĐỊNH DẠNG** (chữ in, dựng bằng matplotlib). Chúng **không phải chữ viết tay thật** và **không dùng để đo độ chính xác**. Bộ đo thật là chữ bạn viết tay bằng WhiteBoardX rồi xuất PNG.

## Cấu trúc thư mục bạn cần nộp

```
<thư-mục-mẫu>/
  images/001.png ... 040.png   (mỗi file đúng 1 công thức)
  labels.tsv                   (UTF-8, không BOM, dòng kết thúc \n)
```

`labels.tsv`: mỗi dòng `tên-file<TAB>LaTeX đúng`, không dòng tiêu đề.

```
001.png	x=\frac{-b\pm\sqrt{b^{2}-4ac}}{2a}
```

`bench.py` (ở scratchpad của spike) đọc `labels.tsv` và ảnh nằm cùng thư mục với nó hoặc trong `images/` (tôi sẽ chỉnh script cho khớp khi bạn nộp). Nên giữ cấu trúc như trên.

## Ba mẫu

| File | Nhãn LaTeX | Kiểm tra gì |
|---|---|---|
| `001.png` | `x=\frac{-b\pm\sqrt{b^{2}-4ac}}{2a}` | Phân số, căn, `±`, chỉ số trên lồng trong căn |
| `002.png` | `d(A,(P))=\frac{\|ax_{0}+by_{0}+cz_{0}+d\|}{\sqrt{a^{2}+b^{2}+c^{2}}}` | Giá trị tuyệt đối, chỉ số dưới và trên lẫn lộn, ngoặc lồng, hình học không gian |
| `003.png` | `\int_{0}^{1}x^{2}dx=\frac{1}{3}` | Tích phân có cận, `dx`, phân số bên phải dấu `=` |

(Trong `labels.tsv` dấu `|` viết nguyên, không có `\` phía trước; dấu `\` trong bảng trên chỉ để Markdown không vỡ bảng.)

## Quy ước nhãn LaTeX

1. **Nhãn mô tả đúng cái đã viết trên ảnh**, không phải cái giáo viên định viết. Viết nhầm dấu thì nhãn ghi nhầm dấu.
2. **Luôn có ngoặc nhóm** cho chỉ số, mũ, phân số: `x^{2}`, `a_{n}`, `\frac{1}{3}`. Không dùng `x^2`.
3. Phân số viết bằng `\frac{}{}`, **không dùng** `\dfrac` hay `a/b` (trừ khi trên ảnh thật sự viết `a/b` bằng gạch chéo).
4. Căn bậc n: `\sqrt[3]{27}`. Hàm số: `\sin`, `\cos`, `\ln`, `\log_{2}`, `\lim_{x\to 0}`.
5. Không dùng `\left` `\right`, không dùng khoảng trắng ép (`\,`, `\;`). Khoảng trắng thừa bị bỏ khi chấm, nhưng đừng chèn bừa.
6. Không để ký tự TAB hoặc xuống dòng trong LaTeX (sẽ vỡ `labels.tsv`).
7. Số thập phân kiểu Việt `1,5` ghi nhãn `1{,}5` để phân biệt với dấu phẩy ngăn cách.

## Edge case cần chú ý khi chuẩn bị mẫu

**Chữ viết dễ nhầm** (hãy chủ động đưa vào, đó là chỗ model sai nhiều nhất):
- `0` và `O`, `1` và `l` và `I`, `2` và `z`, `5` và `S`, `9` và `q`, `u` và `v`, `x` và `×` (nhân), `.` và `·` (nhân), `-` và `−` và `_`.
- Số `4` kiểu hở và `7` có gạch ngang, số `1` có móc.
- Chữ Hy Lạp: `α`, `Δ`, `π`, `φ`, `θ`, `ω` (hay nhầm với `w`).

**Bố cục:**
- Chỉ số trên và dưới có kích thước và độ cao không đều, chữ viết nghiêng.
- Phân số lồng phân số, căn lồng căn, mũ lồng mũ.
- Một công thức có dấu `=` kéo dài sang hai dòng: **chưa hỗ trợ**, đừng đưa vào bộ đo. Hệ phương trình `\begin{cases}` cũng để sau.
- Nhiều công thức trong một ảnh: tránh, mỗi ảnh đúng một công thức.

**Nét vẽ:**
- Nét gạch xóa, nét thừa, bút dạ quang đè lên chữ: hãy có 3–5 mẫu có tạp để thấy model chịu được đến đâu. Nếu đưa vào, ghi chú tên file vào một dòng riêng trong `NOTES.txt`.
- Nét đậm nhạt khác nhau (do bút cảm ứng lực), cỡ chữ rất nhỏ hoặc rất to, chữ viết dính nhau.
- Nhiều người viết khác nhau càng tốt (ít nhất 2–3 người), vì một người viết 40 mẫu cho kết quả thiên lệch.

**Ảnh:**
- PNG nét đen trên nền sáng (xuất mặc định của app là nền giấy sáng). Nền tối hoặc nền trong suốt làm sai kết quả, đừng đổi theme trước khi xuất.
- Chừa lề đều quanh chữ, không cắt sát nét. Độ rộng khuyến nghị 600–1600 px, đừng để ảnh cả bảng với một công thức nhỏ ở góc.
- Màu mực xanh hoặc đỏ trên nền trắng vẫn nhận được, nhưng mực vàng nhạt thì không.

**Văn bản và dữ liệu:**
- Chữ tiếng Việt có dấu (`Giải`, `khi`, `với`) **không phải LaTeX**: tránh trộn chữ vào công thức ở bộ đo đợt này.
- Đừng ghi tên học sinh, mã số, hay thông tin cá nhân vào ảnh.
- Không lấy công thức trực tiếp từ sách giáo khoa có bản quyền để đưa ảnh vào bộ đo. Công thức (như `Δ = b² − 4ac`) thì không sao; chỉ cần ảnh là chữ **bạn tự viết**.

## Gợi ý phân bố 40 mẫu

| Nhóm | Số mẫu | Ví dụ |
|---|---|---|
| Đại số cơ bản | 8 | phương trình bậc 2, hằng đẳng thức |
| Phân số, căn, mũ, log | 8 | `\frac{x+1}{x-1}\geq 0`, `\log_{2}8=3` |
| Lượng giác | 5 | `\sin^{2}x+\cos^{2}x=1` |
| Hình học không gian | 8 | thể tích chóp, khoảng cách điểm đến mặt phẳng, véc-tơ |
| Giải tích | 6 | đạo hàm, tích phân, giới hạn |
| Ký hiệu logic và tập hợp | 3 | `x\in[0;1]`, `A\Rightarrow B` |
| Mẫu có nét tạp / chữ khó | 2–4 | gạch xóa, chữ xấu cố ý |

Danh sách 40 công thức có sẵn nhãn nằm trong thư mục scratchpad của spike (`wbx-samples\labels.tsv`); bạn có thể dùng nguyên hoặc thay công thức theo giáo án của mình.
