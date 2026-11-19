# WhiteBoardX — Project Research

> **Trạng thái:** Draft v0.1 — thảo luận nội bộ trước khi bắt đầu code.
> **Ngày:** 2026-01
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
- **Hiệu năng trên phần cứng yếu**: 2 phương án AI — chạy local trên máy (nặng, cần che chắn IP) hoặc gọi API (trực tuyến, trả phí, có thể theo gói).
- Lộ trình: **desktop (PC) trước → TV sau**.

### Loop người dùng cốt lõi (toàn bộ sản phẩm xoay quanh điều này)

```
viết tay / phác → AI nhận diện (subtle, không giật) → render lại đẹp
→ giải + vẽ đồ thị (điều chỉnh được tham số) → (3D) xoay khối → lưu / xuất
```

Nguyên tắc thiết kế: **AI "im lặng" — nhận diện dạng ghost/overlay, người dùng làm chủ; mỗi lần người dùng "sửa lại" AI chính là dữ liệu huấn luyện cho phiên bản sau** (data moat).

---

## 2. Cạnh tranh & định vị

| Sản phẩm | Mạnh | Điểm ta khác biệt |
|---|---|---|
| Desmos | Đồ thị + slider tham số, đẹp, nhanh | Ta: canvas viết tay + nhập từ nét vẽ, không chỉ gõ |
| GeoGebra | Hình học, 3D, giáo dục | Ta: AI nhận diện nét phác → 3D, không cần gõ cú pháp |
| Symbolab / Photomath / MS Math | Chụp ảnh → giải toán | Ta: canvas liên tục (viết – giải – vẽ – code một chỗ), không "chụp rồi xong" |
| Mathpix | OCR công thức chuẩn mực (API) | Ta: whiteboard-native, có thể dùng họ như fallback cloud |
| Bảng tương tác lớp học (smart board) | TV/panel, dạy học | Ta: AI cá nhân hóa trên cùng thiết bị |

**Định vị:** "bàn vẽ tư duy" (thought canvas) cho STEM — nơi ghi chú, giải, minh họa và thử nghiệm code cùng một mặt canvas.

---

## 3. Phạm vi sản phẩm (scope discipline — phần quan trọng nhất của file này)

> Dự án này nếu "nuôi" mọi ý tưởng sẽ là project 10+ người-năm. Nguyên tắc: **demo được 1 tính năng trước khi viết code tính năng khác**.

### P0 — MVP (desktop, Windows trước; mục tiêu demo nội bộ ~8–12 tuần)

| # | Tính năng | Ghi chú |
|---|---|---|
| 1 | Whiteboard vector ink (bút/pressure, chuột, cảm ứng), undo/redo, pan/zoom, màu, gôm | Nền tảng của tất cả |
| 2 | **Nhận diện công thức viết tay → LaTeX → render lại đẹp** (debounce ~0.8s hoặc gõ "R") | Rủi ro kỹ thuật cao nhất |
| 3 | **Giải phương trình/bất phương trình đại số + vẽ đồ thị 2D với slider tham số** (f(x)=a·x²+bx+c) | Engine symbol (SymPy), không dùng LLM |
| 4 | **Chỉnh nét vẽ**: straighten (cong → thẳng), snap hình (vẽ vông → chữ nhật/circle chuẩn) | UX "thần" nhất, làm trước, rẻ |
| 5 | Text: OCR → chuẩn hóa chữ, gõ lại công thức có ký hiệu | |
| 6 | Import ảnh; lưu/xuất file (PNG, SVG, LaTeX); export PDF cơ bản | |
| 7 | Bảng phím tắt toàn cục + input mapping theo nền tảng | Thiết kế ngay từ đầu (mục 5) |

### P1 (sau MVP, desktop + mobile)

- Khối hình 3D **có sẵn** (lăng trụ, chóp, khối cầu, hình trụ, nón, frustum…) — render WebGL, xoay/zoom, gắn vào board như đối tượng. *(Rẻ, giá trị cao, nên vào P1 sớm.)*
- Import PDF / slide (đường dẫn qua PDF; PPTX để P3).
- Đồng bộ tài khoản đa thiết bị.
- LLM cloud: giải **bài toán có lời văn** + giải thích từng bước (MVP P0 chỉ giải symbol; LLM vào đây để tiết kiệm chi phí).
- 2D → 3D **bán tự động** (template matching + người dùng xác nhận) — không phải generative 3D.

### P2

- Text → code: sinh code Python (sandbox WASM: Pyodide/QuickJS), C++/Java qua sandbox server (Docker).
- TV: Android TV (remote + cảm ứng).
- Nhận diện công thức "live" (mỗi stroke).

### P3 (hậu MVP, "mở rộng môn")

- Lab ảo vật lý/hóa (thí nghiệm tạo sẵn: nối mạch, phản ứng, cơ học… — mô phỏng canvas, không AI).
- Đa người dùng (lớp học), AI local LLM (premium/offline), PPTX import.

**Cắt thẳng thừng khỏi MVP:** 2D→3D tự động, chạy code, lab ảo, collaboration, TV. Nếu team nhỏ, P0 còn phải cắt: chỉ giữ #1, #2, #3, #4.

---

## 4. Phân tích kỹ thuật theo từng mảng

### 4.1 Ink engine (nền tảng của tất cả)

- **Ngân sách độ trễ:** nét vẽ stylus (MPP) input→pixel **≤ 20–30ms** để không "lag"; sampling 60–240Hz tùy thiết bị.
- **Dữ liệu stroke:** vector có (x, y, t, pressure, tilt); nội suy Catmull-Rom / quadratic spline; **không** render toàn canvas mỗi điểm — stroke đang vẽ incremental, xong mới commit vào texture.
- **Chỉnh nét vẽ (#4):** RDP (Ramer–Douglas–Peucker) đơn giản hóa + phát hiện đường thẳng / cung tròn / elip / hình chữ nhật → snap. Đây là tính năng "thần" nhất, chi phí thấp, làm sớm.
- **Định dạng file board:** JSON + texture (mỗi layer: vector strokes / đối tượng render / text / 3D), dễ đồng bộ + undo.

### 4.2 Nhận diện công thức viết tay (HWR) — **rủi ro kỹ thuật #1**

Pipeline chuẩn: **phân đoạn (stroke → symbol) → nhận diện symbol (CNN) → khôi phục layout (phân số, chỉ số, tích phân) → xuất LaTeX**.

| Hệ/Công cụ | Loại | Ghi chú |
|---|---|---|
| Texify, Pix2Tex (LaTeX-OCR) | image → LaTeX, open source | Kiểm tra license (nhiều model chỉ cho research) |
| UniMERNet | image → LaTeX | Trên |
| Mathpix (API) | thương mại, chuẩn mực | Dùng làm fallback / benchmark; chi phí theo trang |
| MS Cune / Ink-to-Math | trên Windows | Tham khảo cách on-device |

- **Dữ liệu:** CROHME / CROHDEX (viết tay), IM2LATEX (in), SynthTex (tổng hợp). Viết tay trên whiteboard ≠ chữ in → cần domain-adapt; **loop người dùng sửa lại = nguồn dữ liệu quý nhất**.
- **Kế hoạch dự phòng (obligatory):** nếu nhận diện sai → (a) overlay ghost cho người dùng chỉnh, (b) cho gõ LaTeX tay, (c) fallback Mathpix khi online. Không bao giờ "AI quyết thay".
- **On-device:** model CNN lượng hóa (ONNX Runtime / Core ML / TFLite), < ~50MB, chạy CPU được trên TV yếu (thoải mái trên mobile hiện đại).

### 4.3 Giải toán — **nguyên tắc "LLM lên kế hoạch, engine symbol tính & kiểm chứng"**

- Phương trình/bất phương trình, đa thức ≤ bậc 4, lượng giác, mũ-log: **SymPy** (deterministic, miễn phí, có bước trung gian để "giải thích" theo template). **Không** nhờ LLM ra đáp số cuối.
- Bài toán có lời văn / chứng minh: LLM (API) → nhưng mọi kết quả toán phải được **kiểm tra lại bằng engine symbol** trước khi hiển thị. Phòng hallucination.
- LLM MVP: gọi API (Claude/GPT) — rẻ để bắt đầu. P3: model local 7–14B (llama.cpp / MLX) cho chế độ offline-premium.

### 4.4 Đồ thị 2D

- Engine **tự viết mỏng** (không phụ thuộc Desmos API — license + control kém): nhận function từ SymPy, plot trên canvas/GPU, **slider tham số** a,b,c, domain, lưới/trục. Đây là tính năng "vô hình mà giá trị cao" nhất của P0.

### 4.5 Hình 2D → 3D — quản trị kỳ vọng

- "Tạo dựng hình 3D thật sự từ phác 2D" tổng quát là bài toán **research-grade** (ambiguous: khối lập phương và khối bát diện đều có cùng V=6, E=12, F=8).
- Phương án khả thi: **template bán tự động** — nhận diện topology (đỉnh/cạnh/mặt, heuristic góc) → đề xuất {hợp, lăng trụ, chóp, cầu, trụ, nón} → **người dùng xác nhận** → render. Chốt ở P1/P2, không vào MVP.
- Render 3D: three.js/WebGL (hoặc wgpu nếu Rust). Khối 3D có sẵn = rẻ, vào P1 sớm.

### 4.6 Text → Code (P2)

- LLM sinh code → chạy trong **sandbox WASM** (Pyodide cho Python; QuickJS cho JS): không mạng, limit thời gian/ram. C++/Java: sandbox Docker **trên server** (không chạy trên máy user).
- Security note: code do LLM sinh ra + user paste được → **bắt buộc** sandbox; xem đây là bề mặt tấn công (prompt injection).

### 4.7 Import

- Ảnh: dễ. PDF: pdf.js / pdfium (extract vector/text). **Slide (PPTX) → P3**, user dùng đường dẫn export PDF trước.

---

## 5. Chiến lược đa nền tảng & input

### 5.1 Bảng input theo nền tảng (thiết kế ngay từ ngày 1 — làm sau thì refactor đắt)

| Nền tảng | Input | Ghi chú |
|---|---|---|
| Windows | Bút MPP + chuột + cảm ứng + bàn phím | Windows Ink / raw Pointer Input (PMPIF) — tốt nhất cho stylus |
| macOS | Trackpad + Pencil (iMac M2) + chuột | PencilKit trên macOS hạn chế; dùng pointer events |
| iPad/iPhone | Pencil / ngón tay | PencilKit (native) hoặc plugin; 120Hz ProMotion |
| Android (tablet) | Stylus USI/MPP + cảm ứng | |
| TV (Android TV) | Remote (D-pad) + bút/điều khiển trên bảng cảm ứng | D-pad phải **điều khiển được mọi thứ** trên board (khóa UX riêng) |

→ **Abstraction layer chung:** mọi UI build trên 4 loại sự kiện: `pointer` (mouse/trackpad), `ink` (stroke, pressure), `gesture` (2 ngón), `key` (keybinding). Bảng **phím tắt toàn cục** phải được viết thành spec trước khi code (VD: `E` gôm, `T` hình, `R` nhận diện công thức, `L` lock layer, `Ctrl+Z`…).

### 5.2 Lựa chọn stack (quyết định lớn #2)

| Option | Mô tả | Pro | Con |
|---|---|---|---|
| **A. Flutter** (CustomPainter/Skia) | 1 codebase: desktop + mobile + Android TV | 1 codebase, hiệu năng tốt, Android TV có sẵn | Stylus/PencilKit qua plugin, hệ sinh thái 3D/WebGL mỏng |
| **B. Web core** (TS + WebGL) + **Tauri** desktop + Android TV (wrapper) | Engine canvas viết 1 lần (TS/Rust), wrap native | Iteration nhanh, hệ sinh thái 3D/plot tốt nhất, TV gần như free (cùng code) | Latency stylus cần raw PMPIF qua FFI (Tauri), trần hiệu năng dưới native |
| **C. Native each platform** (WinUI3 + PencilKit + …) | Tối ưu từng nền | Hiệu năng tối đa | ~3–4× chi phí, đồng bộ UX khó |

**Khuyến nghị:** Option **B** nếu team nhỏ (1 codebase, Tauri rất nhẹ, TV = cùng web core chạy trên Android TV) — chấp nhận chi phí 1–2 tuần spike PMPIF trên Windows. Option **A** nếu team rành Flutter. **C chỉ khi có ngân sách team lớn.**

> Việc "desktop trước, TV sau" của ta **trùng khớp** với cả A lẫn B; quyết định thực sự là *stack engine*: **web core** (B) hay **Skia** (A).

### 5.3 Phím tắt & input mapping

- 1 bảng spec duy nhất (`docs/input-map.md`), mỗi hàng: hành động | phím PC | trackpad (2 ngón) | Pencil gesture | D-pad TV | cảm ứng tablet.
- Nguyên tắc: **mọi thứ dùng được bằng remote TV** (không phụ thuộc chuột).

---

## 6. Chiến lược AI: local vs cloud (quyết định lớn #1)

| Tiêu chí | Local (on-device) | Cloud API | **Hybrid (khuyến nghị)** |
|---|---|---|---|
| Chi phí user | 0 (1 lần) | Theo gói | HWR local = free; LLM cloud = trả phí nhẹ |
| Trễ (latency) | ~100–500ms (HWR) | 1–3s (LLM) | HWR local (nhanh); LLM cloud (đắt nhưng P2+) |
| Offline | ✅ | ❌ | HWR offline ✅, LLM offline ❌ |
| Riêng tư học sinh | ✅ tuyệt đối | ❌ (gửi nội dung) | Tuỳ chọn "chỉ local" |
| Che IP ("không lộ AI") | **Nặng**: model train riêng phải compile/obfuscate, không publish | Không rủi ro | Chỉ rủi ro phần local |
| Phần cứng yếu | ❌ (LLM 7B+ không chạy) | ✅ | **HWR nhỏ thì được** |

**Khuyến nghị — 2 tầng:**
1. **Nhận diện (HWR + OCR): luôn local** (model CNN/ONNX nhỏ). Nhanh, offline, không tốn API, bảo vệ trải nghiệm lõi.
2. **LLM (giải bài có lời văn, giải thích, sinh code): cloud API trong MVP** (đơn giản, chất lượng cao, chi phí kiểm soát được qua rate-limit); **P3 thêm model local 7–14B (llama.cpp/MLX, Q4) cho gói offline-premium.**
3. **Bảo vệ IP local:** không phát hành raw weights; compile native lib, giới hạn export, thu thập dữ liệu sửa-lại của user (opt-in) làm lợi thế dữ liệu dài hạn.

**Chiều hướng freemium:** free = HWR local + N lượt LLM/ngày; pro = LLM không giới hạn + local LLM + collaboration.

---

## 7. Hiệu năng trên phần cứng yếu (TV, PC cũ)

| Tier | Hardware | Bật | Tắt / degrade |
|---|---|---|---|
| **A** (máy mới, GPU tốt) | i5/8GB+ hoặc tương đương | Mọi thứ, 120Hz, HWR local, 3D mượt | — |
| **B** (TV thông thường) | Amlogic/Quad-core, 2GB | Ink + HWR (ONNX CPU, quantized) + plot 2D | 3D xuống 30fps, LLM local tắt |
| **C** (rất yếu) | TV box, 1GB | Ink + import + khối 3D có sẵn (preset render trước) | HWR local tắt → gọi cloud nếu online, không thì "chế độ cơ bản" |

Nguyên tắc: **luôn có chế độ "không AI" dùng được**. Auto-detect tier ở first run, user override được.

---

## 8. Bảo mật & quyền riêng tư

- **Dữ liệu học sinh = nhạy cảm.** Mặc định: nội dung board **không rời thiết bị** trừ khi (a) user bật tính năng cloud, (b) user đồng ý thu thập data huấn luyện (opt-in, anonymized).
- Sandbox code (P2): không mạng, time/ram limit, chạy riêng process.
- **Audit license** các thành phần: model HWR open source (nhiều chỉ cho research), SymPy (LGPL — chú ý linkage), pdfium, Tauri (MIT, OK), ONNX Runtime (MIT).

---

## 9. Rủi ro (top)

| Rủi ro | Xác suất | Tác động | Giảm thiểu |
|---|---|---|---|
| HWR không chính xác với chữ viết thật (messy) | **Cao** | **Cao** | Loop user-correct; fallback LaTeX tay + Mathpix cloud; metric "tỉa công thức đúng" theo tuần |
| Scope creep (3D, code, lab ảo…) | **Cao** | **Cao** | P0/P1 trên file này là cam kết; demo-driven |
| LLM "vẹt" toán | **Cao** | Cao | Symbol engine tính + verify (4.3) |
| Latency/hiệu năng stylus trên web stack | Trung | Cao | Spike 2 tuần đầu (mục 12); fallback Option A (Flutter) |
| 2D→3D tổng quát quá khó | Cao | Trung | Chốt bán tự động template (4.5), P1/P2 |
| License model AI chỉ research | Trung | Cao | Audit trước khi code (13) |
| Chi phí cloud API phình | Trung | Trung | Rate-limit free tier; cache; model nhỏ cho "draft" |
| TV phân mảnh (Android/Tizen/Win) | Trung | Trung | Chỉ 1 OS khi launch (Android TV) |
| Solo dev / team nhỏ vs scope trên | Tùy | **Cao** | Nếu <3 người: P0 cắt còn 4 tính năng (mục 3) |

---

## 10. Câu hỏi cần chốt (định hướng lại toàn bộ trên)

1. **User chính**: học sinh tự học / giáo viên lớp học / cả hai? *(→ quyết định: collaboration, TV trước-sau, giá)*
2. **MVP có được phép dùng mạng cho AI không?** (khuyến nghị: có — hybrid)
3. **Team: bao nhiêu người, timeline mong muốn?** *(→ xác nhận mức cắt scope P0)*
4. **TV đích**: Android TV (khuyến nghị) / Tizen / bảng tương tác Windows?
5. **Licensing sản phẩm**: freemium / open-core / closed?
6. **Chương trình Việt Nam**: lớp mấy → kỳ thi nào? *(→ nội dung template giải + dữ liệu nhận diện)*
7. **Thu thập nét vẽ (opt-in) để cải tiến model được không?**
8. **Ngôn ngữ UI**: chỉ tiếng Việt hay song ngữ?
9. **Stack cuối cùng**: B (web core + Tauri) hay A (Flutter)? — xem 5.2
10. **Tên "WhiteBoardX"**: đã check khả năng đăng ký thương hiệu/domain chưa?

---

## 11. Kế hoạch 90 ngày (validate trước khi "bắt đầu thật")

| Tuần | Mốc |
|---|---|
| 1–2 | **Spike kỹ thuật**: engine ink trên 1 nền tảng (Windows) đạt ≤30ms; pipeline HWR (dùng Texify/UniMERNet) chạy được trên 100 công thức mẫu; benchmark TV yếu nhất |
| 3–4 | P0 #1 (ink + chỉnh nét) + #4 (snap) chạy được; bảng input-map spec xong |
| 5–6 | P0 #2 (HWR → LaTeX → render) với UI fallback; bắt đầu thu data user-correct |
| 7–8 | P0 #3 (SymPy solve + đồ thị slider); demo nội bộ 4 tính năng |
| 9–12 | Beta 20–30 user (học sinh + 2–3 giáo viên); đo: tỉa công thức đúng, time-to-solve, crash, latency p95; quyết định A/B stack; viết spec TV |

**Exit criteria cho "bắt đầu thật" (xây production):** spike HWR đạt ≥85% đúng trên tập 200 công thức học sinh thật; ink latency p95 ≤ 35ms trên máy thấp nhất cam kết hỗ trợ.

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
