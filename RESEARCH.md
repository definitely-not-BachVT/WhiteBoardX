# WhiteBoardX — Project Research

> **Tài liệu nghiên cứu ban đầu, giữ nguyên để tham khảo.** Quyết định hiện hành nằm ở [PROJECT.md](PROJECT.md) và [docs/KE-HOACH.md](docs/KE-HOACH.md); chỗ nào khác nhau thì theo hai tài liệu đó. Các phần nói về nhóm 3 người, 6 tuần, nhận diện qua Mathpix và engine C++/Rust không còn áp dụng: dự án hiện do một người phát triển.

> **Trạng thái:** v1.0 — 10 câu hỏi định hướng đã chốt (mục 10), scope & stack cập nhật theo **team 3 người / 6 tuần**.
> **Ngày:** 2026-01 (cập nhật v1.0)
> **Tinh thần:** Whiteboard là chính, AI là trợ lý. Nếu AI hỏng hoặc không có mạng, bảng vẽ vẫn phải dùng được.

---

## 1. Tóm tắt vấn đề

Xây dựng một **bảng trắng (whiteboard) tích hợp AI**, hướng đối tượng STEM:

- **MVP tập trung vào môn Toán**; hậu MVP mở sang môi trường thực hành ảo (thí nghiệm đơn giản vật lý / hóa học).
- Người dùng **viết tay / phác thảo tự do** (bút stylus, chuột, cảm ứng), hệ thống:
  1. **Nhận diện biểu thức** → vẽ lại (render) gọn gàng, giải được, vẽ đồ thị được, chỉnh tham số được.
  2. **Nhận diện hình vẽ** → dựng hình 3D thật (xoay, zoom) từ hình học không gian; chỉnh lại nét vẽ (nét cong → đường thẳng, hình vuông vênh → vuông chuẩn).
  3. **Nhận diện văn bản** → chuyển thành công thức có ký hiệu khoa học, viết lại chữ hiển thị đẹp, format thành code (C++/Python/Java) và chạy được.
- Whiteboard đủ tối thiểu: vẽ, undo/redo, import ảnh/PDF/slide, dùng các **khối hình 3D có sẵn**.
- **Đa nền tảng**: Windows / macOS / (Android, iOS) / TV; nhiều loại input (bút, chuột, cảm ứng, remote TV) — có hệ phím tắt nhất quán.
- **User chính: giáo viên / người giảng dạy** (sinh viên / học sinh vẫn dùng được).
- **Hiệu năng trên phần cứng yếu**: 2 phương án AI — chạy local trên máy (nặng, cần che chắn IP) hoặc gọi API (trực tuyến, trả phí, có thể theo gói).
- Lộ trình: **desktop (PC) trước → TV sau**.

### Loop người dùng cốt lõi (toàn bộ sản phẩm xoay quanh điều này)

```
viết tay / phác → AI nhận diện (subtle, không giật) → render lại đẹp
→ giải + vẽ đồ thị (điều chỉnh được tham số) → (3D) xoay khối → lưu / xuất
```

**Nguyên tắc thiết kế:** **AI "im lặng" — nhận diện dạng ghost/overlay, người dùng làm chủ; mỗi lần người dùng "sửa lại" AI chính là dữ liệu huấn luyện cho phiên bản sau** (data moat).

## Quyết định chốt (v1.0)

- **User chính:** giáo viên / người giảng dạy (sinh viên vẫn dùng được).
- **Team & timeline:** 3 người, ~6 tuần đến MVP dùng thử (Windows + TV cảm ứng lớp học).
- **Nội dung:** hình học không gian cấp 3 (chủ đạo) + số học tiểu học (lớp 1 trở lên: 4 phép tính, phân số).
- **Nền tảng:** **native each platform** — **Windows trước**, TV (cảm ứng) sau; TV đích là dòng smartboard TV cảm ứng trong lớp học (thường là nền **Android** — cần xác nhận mẫu cụ thể tại trường dùng thử).
- **AI:** được dùng **cloud** → chiến lược hybrid, **cloud-first** (HWR: Mathpix API; LLM: cloud API); model local ở v2.
- **Licensing sản phẩm: closed** (thương mại) → SymPy (LGPL) chạy qua *process con* Python; kiểm tra license model HWR trước khi bundle; không bundle model research-only.
- **Dữ liệu:** thu thập nét vẽ **opt-in** (hỏi ở lần dùng đầu, user chỉnh lại được sau).
- **Ngôn ngữ UI:** song ngữ Việt – Anh (làm string resource ngay từ đầu).
- **Tên:** WhiteBoardX (chưa check TM/domain — vẫn là việc phải làm trước khi công khai).

---

## 2. Cạnh tranh & định vị

| Sản phẩm                             | Mạnh                                | Điểm ta khác biệt                                                            |
| ------------------------------------ | ----------------------------------- | ---------------------------------------------------------------------------- |
| Desmos                               | Đồ thị + slider tham số, đẹp, nhanh | Ta: canvas viết tay + nhập từ nét vẽ, không chỉ gõ                           |
| GeoGebra                             | Hình học, 3D, giáo dục              | Ta: AI nhận diện nét phác → 3D, không cần gõ cú pháp                         |
| Symbolab / Photomath / MS Math       | Chụp ảnh → giải toán                | Ta: canvas liên tục (viết – giải – vẽ – code một chỗ), không "chụp rồi xong" |
| Mathpix                              | OCR công thức chuẩn mực (API)       | Ta: whiteboard-native, có thể dùng họ như fallback cloud                     |
| Bảng tương tác lớp học (smart board) | TV/panel, dạy học                   | Ta: AI cá nhân hóa trên cùng thiết bị                                        |

**Định vị:** "bàn vẽ tư duy" (thought canvas) cho STEM — nơi ghi chú, giải, minh họa và thử nghiệm code cùng một mặt canvas.

---

## 3. Phạm vi sản phẩm (scope discipline — phần quan trọng nhất của file này)

> Dự án này nếu "nuôi" mọi ý tưởng sẽ là project 10+ người-năm. Nguyên tắc: **demo được 1 tính năng trước khi viết code tính năng khác**.
>
> **Thực tế (v1.0): 3 người × 6 tuần.** Đây là ngân sách *hẹp nhất* từng thấy cho loại sản phẩm này. Mỗi tính năng dưới đây phải qua bài test: "đây có còn demo được trong 6 tuần không?"

### P0 — MVP dùng thử (6 tuần, team 3 người; mục tiêu: **demo được trong lớp học thật**)

| #   | Tính năng                                                                                                                                                                 | Ghi chú                                                                         |
| --- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------- |
| 1   | Whiteboard vector ink (bút/pressure, chuột, cảm ứng), undo/redo, pan/zoom, màu, tẩy + **chỉnh nét (straighten/snap)**                                                     | Nền tảng; snap = tính năng "thần", làm trong tuần 1–2                           |
| 2   | **Nhận diện công thức viết tay → LaTeX → render lại đẹp** (cloud Mathpix API; debounce ~0.8s hoặc gõ "R")                                                                 | Rủi ro #1; fallback: gõ LaTeX tay + overlay chỉnh                               |
| 3   | **Giải + vẽ đồ thị 2D với slider tham số** (đa thức, f(x)=a·x²+bx+c, lượng giác cơ bản) — SymPy qua subprocess Python                                                     | Engine symbol, deterministic                                                    |
| 4   | **Hình học không gian: khối 3D có sẵn + nhận diện phác → dựng 3D bán tự động** (lăng trụ, chóp, cầu, trụ, nón, frustum; nhận diện 2 hình chiếu → topology → user confirm) | **Ưu tiên hàng đầu** theo nội dung (3D cấp 3); render three.js/WebGL, xoay/zoom |
| 5   | UI song ngữ Việt–Anh (string resource); phím tắt + input mapping (bảng spec)                                                                                              |                                                                                 |

**Bị đẩy xuống P1 (cắt khỏi 6 tuần):**
- Text → công thức ký hiệu + viết lại chữ đẹp (#5 cũ)
- Import ảnh/PDF + export (chỉ giữ: mở file ảnh làm "nền"; export PNG)
- Số học tiểu học (P1 — vì "từ lớp 1 đổ đi" = phạm vi cực rộng, không nằm trong hình học cấp 3)
- 2D→3D **tự động hoàn toàn** (P2 — MVP chỉ **bán tự động + user confirm**, như đã chốt ở 4.5)
- Chạy code, lab ảo, collaboration, local AI (P2–P3)

> **Cắt thêm nếu tuần 4 demo chưa ổn:** bỏ #4 (chỉ giữ khối 3D có sẵn, bỏ nhận diện phác→3D). #4 là rủi ro "ăn" thời gian nhất.

### P1 (sau demo, trước khi công bố closed-source beta)

- Số học tiểu học: 4 phép tính, phân số (trình bày đẹp + tính kết quả) — phạm vi "lớp 1 đổ đi" cần **chốt list đề mục cụ thể** (đừng để "số học" thành biển).
- Text: OCR → ký hiệu khoa học, viết lại chữ.
- Import PDF, export PDF/Latex hoàn chỉnh; LLM cloud giải bài có lời văn + giải thích (verify bằng SymPy).
- Thu data opt-in (hỏi lần đầu, chỉnh sửa được sau) + pipeline gửi về server.
- Đồng bộ tài khoản (giáo viên dùng nhiều thiết bị).

### P2
- Text → code (Python qua sandbox WASM: Pyodide; C++/Java qua sandbox server Docker).
- LLM local 7–14B (llama.cpp/MLX) cho gói offline-premium.
- Nhận diện công thức live (mỗi stroke), TV: thêm remote D-pad (nếu TV đích hỗ trợ).

### P3 (hậu MVP, "mở rộng môn")
- Lab ảo vật lý/hóa (thí nghiệm tạo sẵn: nối mạch, phản ứng, cơ học — mô phỏng canvas).
- Đa người dùng (lớp học), PPTX import.

---

## 4. Phân tích kỹ thuật theo từng mảng

### 4.1 Ink engine (nền tảng của tất cả)

- **Ngân sách độ trễ:** nét vẽ stylus (MPP) input→pixel **≤ 20–30ms** để không "lag"; sampling 60–240Hz tùy thiết bị.
- **Dữ liệu stroke:** vector có (x, y, t, pressure, tilt); nội suy Catmull-Rom / quadratic spline; **không** render toàn canvas mỗi điểm — stroke đang vẽ incremental, xong mới commit vào texture.
- **Chỉnh nét vẽ (#4):** RDP (Ramer–Douglas–Peucker) đơn giản hóa + phát hiện đường thẳng / cung tròn / elip / hình chữ nhật → snap. Đây là tính năng "thần" nhất, chi phí thấp, làm sớm.
- **Định dạng file board:** JSON + texture (mỗi layer: vector strokes / đối tượng render / text / 3D), dễ đồng bộ + undo.

### 4.2 Nhận diện công thức viết tay (HWR) — **rủi ro kỹ thuật #1**

Pipeline chuẩn: **phân đoạn (stroke → symbol) → nhận diện symbol (CNN) → khôi phục layout (phân số, chỉ số, tích phân) → xuất LaTeX**.

**Quyết định v1.0: cloud-first (Mathpix API).**

| Hệ/Công cụ                   | Loại                     | Dùng ở                                                                                                       |
| ---------------------------- | ------------------------ | ------------------------------------------------------------------------------------------------------------ |
| **Mathpix (API)**            | thương mại, chuẩn mực    | **MVP chính** (cloud, có rate-limit theo user)                                                               |
| Pix2Tex / Texify / UniMERNet | image→LaTeX, open source | **Chỉ reference/benchmark** — license phần lớn chỉ cho *research*, **không được bundle** vào sản phẩm closed |

- **Không tự train model trong 6 tuần** (quá sức team 3 người). **Data opt-in của user (mục 7) là khởi đầu cho model riêng ở v2** — đó mới là data moat thực sự.
- **Kế hoạch dự phòng (bắt buộc):** nhận diện sai / mất mạng → (a) overlay ghost cho user chỉnh, (b) gõ LaTeX tay. Không bao giờ "AI quyết thay".
- Chi phí Mathpix tính theo trang → **rate-limit + cache** theo user (mục 6).

### 4.3 Giải toán — **nguyên tắc "LLM lên kế hoạch, engine symbol tính & kiểm chứng"**

- Phương trình/bất phương trình, đa thức ≤ bậc 4, lượng giác, mũ-log: **SymPy** (deterministic, miễn phí, có bước trung gian để "giải thích" theo template). **Không** nhờ LLM ra đáp số cuối.
- **Lưu ý license (product closed):** SymPy là **LGPL** → **không link trực tiếp** vào binary; chạy qua **subprocess Python** (gói CPython runtime riêng) hoặc JSON-API trong máy — giữ ranh giới clean.
- Bài toán có lời văn / chứng minh (P1): LLM cloud API → mọi kết quả toán phải được **kiểm tra lại bằng SymPy** trước khi hiển thị. Phòng hallucination.

### 4.4 Đồ thị 2D

- Engine **tự viết mỏng** (không phụ thuộc Desmos API — license + control kém): nhận function từ SymPy, plot trên canvas/GPU, **slider tham số** a,b,c, domain, lưới/trục. Đây là tính năng "vô hình mà giá trị cao" nhất của P0.

### 4.5 Hình 2D → 3D — quản trị kỳ vọng

- "Tạo dựng hình 3D thật sự từ phác 2D" tổng quát là bài toán **research-grade** (ambiguous: khối lập phương và khối bát diện đều có cùng V=6, E=12, F=8).
- **v1.0: 3D là nội dung chủ đạo (hình học không gian cấp 3) → nâng lên P0 nhưng CHỈ ở mức bán tự động:** nhận diện topology (đỉnh/cạnh/mặt, heuristic góc) từ phác 2 hình chiếu → đề xuất {khối, lăng trụ, chóp, cầu, trụ, nón} → **giáo viên xác nhận/chọn** → render. Render bằng **WebGL (three.js) nếu web core; nếu native → dùng engine 3D của nền tảng (Direct3D/Skia + custom, hoặc gói sẵn)**.
- Khối 3D **có sẵn** (preset) = rẻ, vào cùng P0. Nhận diện phác→3D là phần "ăn" thời gian nhất của P0 → **điểm cắt đầu tiên** (mục 3) nếu tuần 4 chưa ổn.

### 4.6 Text → Code (P2)

- LLM sinh code → chạy trong **sandbox WASM** (Pyodide cho Python; QuickJS cho JS): không mạng, limit thời gian/ram. C++/Java: sandbox Docker **trên server** (không chạy trên máy user).
- Security note: code do LLM sinh ra + user paste được → **bắt buộc** sandbox; xem đây là bề mặt tấn công (prompt injection).

### 4.7 Import

- Ảnh: dễ. PDF: pdf.js / pdfium (extract vector/text). **Slide (PPTX) → P3**, user dùng đường dẫn export PDF trước.

---

## 5. Chiến lược đa nền tảng & input

### 5.1 Bảng input theo nền tảng (thiết kế ngay từ ngày 1 — làm sau thì refactor đắt)

| Nền tảng                              | Input                                 | Ghi chú                                                                                                                                                              |
| ------------------------------------- | ------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **Windows (MVP, làm trước)**          | Bút MPP + chuột + cảm ứng + bàn phím  | WinUI 3 (hoặc WPF) + Windows Ink / raw Pointer Input (PMPIF) — tốt nhất cho stylus                                                                                   |
| **TV cảm ứng lớp học (MVP, làm sau)** | Cảm ứng (2 ngón + bút) + remote D-pad | **Xác nhận mẫu/OS trong tuần 1** — smartboard TV lớp học (VStellar, LG, Samsung, Crestron…) phần lớn chạy **Android (custom ROM)** → target Android (Kotlin/Compose) |
| macOS / iPad (P2–P3)                  | Trackpad, Pencil                      | PencilKit native                                                                                                                                                     |

**⚠️ Cảnh báo delivery (v1.0):** "native each platform" với 3 người × 6 tuần = **2 codebase hoàn chỉnh + giữ UX đồng bộ** — rủi ro lớn nhất của plan. Thực thi: **viết engine ink + module toán dạng dùng chung (compile cho cả 2 nền, C++/Rust)**, shell UI mới native riêng. Nếu không làm được module chung → **cắt TV khỏi 6 tuần, chỉ Windows; TV vào P1.**

→ **Abstraction layer chung:** mọi UI build trên 4 loại sự kiện: `pointer` (mouse/trackpad), `ink` (stroke, pressure), `gesture` (2 ngón), `key` (keybinding). Bảng **phím tắt toàn cục** phải được viết thành spec trước khi code (VD: `E` tẩy, `T` hình, `R` nhận diện công thức, `L` lock layer, `Ctrl+Z`…).

### 5.2 Lựa chọn stack (quyết định lớn #2)

| Option                                                                  | Mô tả                                           | Pro                                                                         | Con                                                                      |
| ----------------------------------------------------------------------- | ----------------------------------------------- | --------------------------------------------------------------------------- | ------------------------------------------------------------------------ |
| **A. Flutter** (CustomPainter/Skia)                                     | 1 codebase: desktop + mobile + Android TV       | 1 codebase, hiệu năng tốt, Android TV có sẵn                                | Stylus/PencilKit qua plugin, hệ sinh thái 3D/WebGL mỏng                  |
| **B. Web core** (TS + WebGL) + **Tauri** desktop + Android TV (wrapper) | Engine canvas viết 1 lần (TS/Rust), wrap native | Iteration nhanh, hệ sinh thái 3D/plot tốt nhất, TV gần như free (cùng code) | Latency stylus cần raw PMPIF qua FFI (Tauri), trần hiệu năng dưới native |
| **C. Native each platform** (WinUI3 + PencilKit + …)                    | Tối ưu từng nền                                 | Hiệu năng tối đa                                                            | ~3–4× chi phí, đồng bộ UX khó                                            |

**Đã chốt (v1.0): Option C — native each platform**, thực thi cho team 3 người: **engine ink + module toán viết dạng dùng chung (compile cho cả Windows lẫn TV)**, shell UI native riêng (Windows: WinUI 3; TV: Kotlin/Compose). **Fallback: chỉ Windows trong 6 tuần, TV vào P1.**
- Windows: **WinUI 3** (C#) + Windows Ink/PMPIF — *spike ngay tuần 1; dự phòng WPF nếu WinUI 3 gặp issue.*
- TV: **Kotlin + Jetpack Compose** (target Android); render 3D qua WebView (three.js) hoặc Compose Canvas.

### 5.3 Phím tắt & input mapping

- 1 bảng spec duy nhất (`docs/input-map.md`), mỗi hàng: hành động | phím PC | trackpad (2 ngón) | Pencil gesture | D-pad TV | cảm ứng tablet.
- Nguyên tắc: **mọi thứ dùng được bằng remote TV** (không phụ thuộc chuột).

---

## 6. Chiến lược AI: local vs cloud (ĐÃ CHỐT: hybrid, cloud-first)

Người dùng được phép dùng mạng → **không cần chạy HWR local trong MVP**. Chốt:

| Lớp                            | Chiến lược MVP                                            | Sau này                                                                          |
| ------------------------------ | --------------------------------------------------------- | -------------------------------------------------------------------------------- |
| **Nhận diện (HWR)**            | **Cloud (Mathpix API)** — chuẩn mực, không tốn công train | v2: model local ONNX nhỏ (train từ data opt-in của user) → offline + rẻ + che IP |
| **LLM (bài có lời văn, code)** | Cloud API, rate-limit + cache                             | P2: local 7–14B cho gói offline-premium                                          |

- **Chi phí:** Mathpix + LLM API tính theo lượt → **rate-limit theo user + cache**; đặt mức "dùng thử" cho giáo viên (VD: N lượt nhận diện/ngày).
- **Riêng tư lớp học:** bảng trong trường = nhiều học sinh → bật **anonymize + opt-in rõ ràng** (mục 7); nội dung board mặc định không rời thiết bị.
- **Che IP:** khi chuyển sang local (v2) — không publish raw weights; compile native lib. Cloud không rủi ro này.
- **Nguyên tắc vẫn giữ:** SymPy tính & verify, LLM không ra đáp số cuối (4.3).

---

## 7. Hiệu năng trên phần cứng yếu (TV, PC cũ)

> Cloud-first (mục 6) nên **TV yếu không phải gánh HWR local** — chỉ cần ink + 3D preset + gọi API. Giảm gánh nặng phần cứng rất nhiều.

| Tier                         | Hardware         | Bật                                   | Tắt / degrade                       |
| ---------------------------- | ---------------- | ------------------------------------- | ----------------------------------- |
| **A** (PC mới, GPU tốt)      | i5/8GB+          | Mọi thứ, 120Hz, 3D mượt               | —                                   |
| **B** (smartboard TV thường) | Quad-core, 2–4GB | Ink + 3D + gọi cloud API              | 3D 30fps, tắt 120Hz                 |
| **C** (TV box rất yếu)       | 1–2GB            | Ink + import + 3D preset (render sẵn) | Không 3D real-time; "chế độ cơ bản" |

Nguyên tắc: **luôn có chế độ "không AI / không mạng" dùng được**. Auto-detect tier lúc khởi động, user override được.

---

## 8. Bảo mật & quyền riêng tư

- **Dữ liệu lớp học = nhiều học sinh, nhạy cảm.** Mặc định: nội dung board **không rời thiết bị** trừ khi (a) user bật tính năng cloud, (b) user đồng ý thu data (opt-in, anonymized, hỏi lần đầu + sửa được sau — mục 7 quyết định).
- Sandbox code (P2): không mạng, time/ram limit, riêng process.
- **Audit license (product closed):** Mathpix (API, thương mại — OK); SymPy **LGPL** → subprocess, không link (4.3); không bundle model HWR open-source (nhiều chỉ cho *research*, mục 4.2).

---

## 9. Rủi ro (top)

| Rủi ro                                             | Xác suất    | Tác động    | Giảm thiểu                                                                                                    |
| -------------------------------------------------- | ----------- | ----------- | ------------------------------------------------------------------------------------------------------------- |
| **3 người × 6 tuần × 2 nền (Windows + TV)**        | **Cao** | **Rất cao** | Fallback: chỉ Windows trong 6 tuần (5.1, 5.2); module engine dùng chung; demo-driven, cắt tính năng theo tuần |
| HWR (Mathpix) sai / chữ giáo viên messy / mất mạng | **Cao**     | Cao         | Overlay ghost + gõ LaTeX tay (4.2); metric "tỉa công thức đúng" theo tuần; cache                              |
| TV đích chưa rõ mẫu/OS → làm sai nền               | **Cao**     | Cao         | **Tuần 1: đến trường khảo sát TV thật** (thương hiệu, Android bản, driver bút, phân giải, GPU)                |
| Scope creep (3D, code, lab ảo…)                    | **Cao**     | **Cao**     | P0 mục 3 là cam kết; mỗi tính năng qua test "demo trong 6 tuần?"                                              |
| LLM "vẹt" toán                                     | **Cao**     | Cao         | SymPy tính + verify (4.3)                                                                                     |
| WinUI 3 gặp issue trên máy thật                    | Trung       | Cao         | Spike tuần 1; dự phòng WPF (5.2)                                                                              |
| Nhận diện phác→3D (P0 #4) "ăn" thời gian           | Cao         | Trung       | Điểm cắt đầu tiên nếu tuần 4 chưa ổn (mục 3)                                                                  |
| Chi phí cloud API (Mathpix + LLM) phình theo lớp   | Trung       | Trung       | Rate-limit theo user; cache; gói dùng thử có trần lượt                                                        |
| License model HWR open-source chỉ research         | Trung       | Cao         | Cloud-first tránh bundle (4.2); audit tuần 1                                                                  |

---

## 10. Câu hỏi cần chốt — **ĐÃ CHỐT (v1.0)**

1. **User chính:** giáo viên / người giảng dạy (sinh viên vẫn dùng được). → collaboration / lớp học ưu tiên; TV quan trọng hơn mobile cá nhân.
2. **MVP được dùng mạng cho AI:** **Có** → cloud-first (mục 6).
3. **Team & timeline:** **3 người, ~6 tuần** → scope P0 đã cắt theo mục 3.
4. **TV đích:** **smartboard TV cảm ứng trong lớp học** (OS chưa xác nhận — phần lớn Android; **hành động: khảo sát mẫu thật tuần 1**).
5. **Licensing:** **closed** (thương mại) → SymPy qua subprocess (4.3); không bundle model research (4.2).
6. **Nội dung (VN):** **hình học không gian cấp 3** (chủ đạo) + **số học từ lớp 1 đổ đi** (phân số, 4 phép tính) → P0 ưu tiên 3D (mục 3 #4); số học tiểu học vào P1, cần **chốt list đề mục cụ thể**.
7. **Thu nét vẽ:** **được, nhưng opt-in** — hỏi ở lần dùng đầu, user chỉnh/sửa được sau (mục 8).
8. **Ngôn ngữ UI:** **song ngữ Việt – Anh** (string resource ngay từ đầu).
9. **Stack:** **native each platform** — **Windows + TV trước** (5.2, với module engine dùng chung + fallback cắt TV).
10. **Tên "WhiteBoardX":** giữ tạm; **vẫn cần check thương hiệu/domain trước khi công khai sản phẩm**.

**Vẫn còn mở (không chặn 6 tuần, nhưng cần làm trong P1):**
- (6b) List đề mục số học lớp 1–5 cụ thể (đừng để thành "số học" chung chung).
- (4b) Mẫu TV cụ thể + OS → quyết định TV hay Windows-only trong 6 tuần.
- (10b) Check TM/domain "WhiteBoardX".

---

## 11. Kế hoạch 6 tuần (MVP P0 — đã cập nhật v1.0)

> Thay thế "Kế hoạch 90 ngày" của v0.1: timeline đã chốt là **6 tuần** (mục 10-Q3). Nếu spike cho thấy quá tải → kích hoạt fallback "Windows-only" (mục 5.2), TV sang P1.

| Tuần | Mốc |
| --- | --- |
| 1 | **Spike + khảo sát**: WinUI 3 spike (PMPIF/Windows Ink) trên máy thật; engine ink (C++/Rust quyết định); gọi thử Mathpix API trên 50 công thức giáo viên viết thật; **đến trường xác nhận mẫu TV + OS + driver bút** |
| 2 | P0 #1: ink + snap chạy được (p95 ≤ 35 ms); bảng `docs/input-map.md` xong; bộ 200 công thức mẫu + bộ đề khối 3D (hình học không gian cấp 3) hoàn thiện; quyết định **TV-in-6-tuần hay Windows-only** (go/no-go) |
| 3 | P0 #2: nhận diện công thức (Mathpix, debounce + phím `R`) với overlay chỉnh + fallback gõ LaTeX; P0 #5: bộ i18n Việt–Anh |
| 4 | P0 #3: SymPy subprocess + đồ thị 2D slider tham số; bắt đầu P0 #4: preset khối 3D + xoay/zoom. **Điểm cắt đầu tiên**: nếu chưa xong → bỏ "phác→3D" trong #4, chỉ giữ preset |
| 5 | P0 #4 hoàn tất (nhận diện 2 hình chiếu → confirm → dựng khối); demo nội bộ 5 tính năng; đo: tỉ lệ công thức đúng, latency p95, crash |
| 6 | Dùng thử 1–2 lớp thật (20–30 phút/lần, không đào tạo); thu feedback + opt-in nét vẽ; vá lỗi; đóng gói P0 |

**Exit criteria cho "đóng gói P0":** nhận diện ≥ 85% đúng trên bộ 200 công thức giáo viên thật; ink p95 ≤ 35 ms; dựng 1 khối 3D ≤ 5 s, ≥ 30 fps trên TV yếu nhất (nếu TV trong 6 tuần); 1 phiên dùng thử trong lớp ≥ 20 phút không cần đào tạo.

---

## 12. References cần verify (check license + phiên bản khi bắt đầu)

- HWR: [Texify](https://github.com/odingo/tingo-latex-ocr) · [LaTeX-OCR/Pix2Tex](https://github.com/lukas-blecher/LaTeX-OCR) · [UniMERNet](https://github.com/opendatalab/UniMERNet) · Mathpix API
- Dữ liệu: CROHME, CROHDEX, IM2LATEX, SynthTex
- Symbol: [SymPy](https://www.syllabs.com/sympy/) (LGPL — chú ý) · Z3
- LLM local: llama.cpp, MLX
- 3D: three.js / wgpu · Sandbox: Pyodide, QuickJS · PDF: pdfium / pdfjs
- Desktop: Tauri (PMPIF cho MPP) / Flutter · Input: Windows Ink, PencilKit, MPP spec

---

*File này được cập nhật sau mỗi round thảo luận. Chốt mục 10 → v1.0.*
