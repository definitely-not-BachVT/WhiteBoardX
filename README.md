# WhiteBoardX

**Bảng trắng (whiteboard) tích hợp AI cho người giảng dạy STEM — nhận diện công thức viết tay, giải và vẽ đồ thị, dựng hình không gian 3D, chạy trên Windows và TV cảm ứng lớp học (MVP: môn Toán).**

> **Trạng thái:** Giai đoạn nghiên cứu tiền phát triển (Pre-development) — các quyết định định hướng đã chốt (mục 10 [RESEARCH.md](RESEARCH.md)), chưa có mã nguồn. Chi tiết kỹ thuật, rủi ro và kế hoạch nằm tại [RESEARCH.md](RESEARCH.md).

---

## 1. Tổng quan Dự án (Project Overview)

**WhiteBoardX** là bảng trắng AI hướng tới giáo viên và người giảng dạy (học sinh/sinh viên là người dùng thứ hai), giải quyết 3 điểm nghẽn thực tế của lớp học STEM hiện nay:

1. Vẽ hình không gian (học kỳ 2, hình học không gian cấp 3) trên bảng: hình 2D khó "đến được" không gian, học sinh không thấy được khối, góc, mặt cắt khi xoay khối.
2. Minh họa đồ thị: đồ thị trên bảng là tĩnh, không thể kéo tham số (ví dụ: `f(x) = a·x² + b·x + c`) để "giảng" sự thay đổi.
3. Chữ viết tay trên bảng (công thức, đề) không được "nâng cấp" thành ký hiệu khoa học chuẩn, không giải được ngay, không export được.

Hệ thống **WhiteBoardX** giải quyết qua 3 trụ cột:

1. **Smart Ink Canvas (Bảng vẽ thông minh):** Véc-tơ ink đa input (bút stylus MPP, chuột, cảm ứng, remote TV), chỉnh nét thẳng/hình chuẩn (straighten & snap), pan/zoom, undo/redo — nguyên tắc: **luôn dùng được kể cả khi không có mạng/AI**.
2. **Math Recognition & Solver:** Nhận diện công thức viết tay → LaTeX (Mathpix API), render lại chuẩn; giải bằng engine symbol **SymPy** (deterministic, kiểm chứng được) và vẽ đồ thị 2D với **slider tham số** — LLM không bao giờ là nguồn đáp số cuối.
3. **Spatial Geometry Studio (Bán tự động):** Thư viện khối 3D có sẵn (khối tứ diện, lăng trụ, chóp, trụ, nón, cầu, frustum) + nhận diện phác 2 hình chiếu → suy topology → dựng khối 3D xoay/zoom được — **giáo viên xác nhận** trước khi render (không "generative" hoàn toàn).

---

## 2. Mục tiêu Dự án (Project Objectives)

- **Mục tiêu Giảng dạy:** Rút thời gian minh họa một khối không gian / đồ thị có tham số từ 3–5 phút (vẽ tay + giải thích) xuống dưới 1 phút (mở preset hoặc confirm 1 khối 3D); giáo viên "chỉ" vào khối khi giảng thay vì "giải thích" hình vẽ.
- **Mục tiêu Kỹ thuật (Mốc P0, kiểm tra tại tuần 6):**
  - Độ trễ nét vẽ stylus p95 ≤ 35 ms (mục tiêu thiết kế ≤ 20–30 ms).
  - Độ chính xác nhận diện công thức viết tay ≥ 85% trên bộ 200 công thức mẫu do chính giáo viên viết (bộ sẽ xây trong tuần 1–2).
  - Dựng 1 khối 3D (từ phác hoặc preset) ≤ 5 giây, xoay/zoom ≥ 30 fps trên TV yếu nhất cam kết hỗ trợ.
- **Mục tiêu Hiệu quả Sử dụng:** 1 phiên "dùng thử" trong lớp ≥ 20 phút mà không cần đào tạo (phím tắt + icon tự giải thích); nội dung board lưu được và mở lại trên thiết bị khác.

---

## 3. Tính năng Chính (Key Features — P0, 6 tuần)

| Phân hệ       | Tên Tính năng                  | Mô tả Chi tiết                                                                                                                                                                                                         |
| :------------ | :----------------------------- | :--------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **Phân hệ 1** | **Ink & Straighten Engine**    | Stroke véc-tơ (x, y, t, pressure, tilt), nội suy spline, render incremental; RDP + phát hiện đường thẳng/cung tròn/elip/hình chữ nhật để **snap nét vẽ**; undo/redo, pan/zoom, màu, tẩy.                               |
| **Phân hệ 2** | **Math Recognition (Cloud)**   | Debounce ~0.8 s (hoặc phím `R`) → Mathpix API → LaTeX → render lại sạch; fallback: overlay ghost chỉnh tay + gõ LaTeX; rate-limit + cache theo user; chế độ không mạng vẫn dùng được.                                  |
| **Phân hệ 3** | **Symbolic Solver + 2D Graph** | Giải phương trình/bất phương trình (đa thức ≤ bậc 4, lượng giác, mũ-log) qua **SymPy subprocess** (LGPL, không link trực tiếp); xuất các bước trung gian; đồ thị 2D với **slider tham số** a, b, c, domain, lưới/trục. |
| **Phân hệ 4** | **Spatial Geometry Studio**    | Preset khối (tứ diện, khối hộp, lăng trụ, chóp, trụ, nón, cầu, frustum) xoay/zoom (WebGL); **phác 2 hình chiếu → heuristic topology → đề xuất khối → giáo viên confirm** (bán tự động, không generative).              |
| **Phân hệ 5** | **Bilingual UI & Input Map**   | Song ngữ **Việt – Anh** (string resource ngay từ đầu); bảng phím tắt + input mapping thống nhất cho bút/chuột/cảm ứng/remote TV (`docs/input-map.md`).                                                                 |

*(Vượt ra ngoài P0: OCR văn bản → ký hiệu, import PDF, chạy code, lab ảo vật lý/hóa, đồng bộ tài khoản, local LLM — xem mục 3 [RESEARCH.md](RESEARCH.md).)*

---

## 4. Kiến trúc Công nghệ (Technology Stack)

> Nguyên tắc (đã chốt): **native each platform** + **engine dùng chung**. Phần "não" (ink, snap, toán, file board) viết 1 lần, compile cho cả 2 nền; phần vỏ UI native riêng.

### 4.1. Engine Chung (`engine/`)
- **Ngôn ngữ:** C++ hoặc Rust (chọn trong spike tuần 1) — module: ink pipeline, straighten/snap, định dạng file board (JSON + texture), engine plot 2D mỏng (tự viết, không phụ thuộc Desmos).
- **Toán symbol:** Python runtime (CPython nhúng) chạy **SymPy** dạng subprocess/JSON-API — bảo toàn ranh giới license (LGPL).

### 4.2. Ứng dụng Windows (làm trước)
- **Framework:** WinUI 3 (C#) + Windows Ink / raw Pointer Input (PMPIF) cho stylus; **spike ngay tuần 1, dự phòng WPF.**
- **3D:** WebView2 + three.js (dự phòng: HelixToolkit).
- **Bút/touch:** MPP, USI, cảm ứng Windows; bàn phím cho phím tắt.

### 4.3. Ứng dụng TV cảm ứng (làm sau / có thể P1 nếu quá tải)
- **Nền:** Android (smartboard TV lớp học thường là Android/custom ROM — **mẫu TV cần xác nhận trong tuần 1**).
- **Framework:** Kotlin + Jetpack Compose; render 3D qua WebView (three.js); input: cảm ứng 2 ngón/bút + remote D-pad (mọi thao tác phải điều khiển được bằng remote).

### 4.4. AI & Dịch vụ
- **HWR:** Mathpix API (cloud-first; model local ONNX train từ data opt-in của user để ở v2).
- **LLM (P1+):** Cloud API cho bài toán có lời văn + giải thích — đáp số luôn được **SymPy kiểm chứng**.
- **Chi phí API:** Rate-limit + cache theo user; mức trần cho dùng thử.

### 4.5. Dữ liệu & Hậu trường
- **File board:** JSON + texture, lưu local; không rời thiết bị trừ khi user bật cloud.
- **Thu thập nét vẽ:** Opt-in (hỏi lần dùng đầu, user sửa được sau) — khởi đầu data moat v2.
- **Backend (P1):** Gateway AI + lưu đồng bộ (Supabase/PostgreSQL), chưa chốt chi tiết.

---

## 5. Cấu trúc Kho lưu trữ (Repository Layout — dự kiến)

```text
WhiteBoardX/
├── docs/                   # RESEARCH.md, spec input-map, bộ đề mẫu (công thức, khối)
├── engine/                 # Module ink + snap + plot + file board (C++/Rust)
├── win-app/                # Ứng dụng Windows (WinUI 3)
├── tv-app/                 # Ứng dụng TV Android (Kotlin/Compose) — tạo khi vào P1
├── .gitignore
└── README.md
```

*(Chưa có mã nguồn — các thư mục engine/, win-app/ tạo trong spike tuần 1–2.)*

---

## 6. Trạng thái & Lộ trình (Status & Roadmap)

| Mốc                                                                                                       | Trạng thái              |
| :-------------------------------------------------------------------------------------------------------- | :---------------------- |
| Nghiên cứu tiền phát triển (RESEARCH v1.0)                                                                | ✅ Đã chốt 10 định hướng |
| Spike kỹ thuật (tuần 1–2): ink ≤ 30 ms trên Windows; Mathpix trên 100 công thức thật; **khảo sát mẫu TV** | ⏳ Chưa bắt đầu          |
| MVP P0 (6 tuần, team 3 người) — demo trong lớp học thật                                                   | ⏳ Chờ spike             |

**Fallback đã chốt:** nếu module engine dùng chung không xong trong 2 tuần đầu → cắt TV khỏi 6 tuần, chỉ Windows; TV sang P1.

---

## 7. Đội ngũ Phát triển (Team Roster)

| Thành viên   | Vai trò (Role)        | Phạm vi Phụ trách                                                                                     |
| :----------- | :-------------------- | :---------------------------------------------------------------------------------------------------- |
| Thành viên 1 | Windows & Engine Lead | `engine/` (ink, snap, plot, file board), ứng dụng WinUI 3, input mapping, khảo sát TV.                |
| Thành viên 2 | AI & Math Lead        | Tích hợp Mathpix + SymPy + đồ thị slider + Spatial Geometry Studio, i18n, bộ đề mẫu, chi phí API.     |
| Thành viên 3 | TV & QA Lead          | Ứng dụng TV Android (Kotlin/Compose), đóng gói/đo lường, dùng thử trong lớp (exit criteria tuần 5–6). |

*(3 người chia 3 mảng trên; TV chỉ bắt đầu khi engine ổn — nếu không, TV là P1.)*

---

## 8. Ghi chú (Disclaimer)

**WhiteBoardX** là công cụ hỗ trợ giảng dạy. Mọi kết quả do AI nhận diện hoặc giải toán (kể cả công thức đã render, đáp số, khối 3D) **cần giáo viên kiểm chứng trước khi trình chiếu trên lớp** — hệ thống được thiết kế theo nguyên tắc "AI im lặng, người dùng làm chủ", không tự quyết thay người dùng. Dữ liệu lớp học (nét vẽ, nội dung board) mặc định không rời thiết bị; mọi thu thập đều opt-in. Tên "WhiteBoardX" chưa được kiểm tra khả năng đăng ký thương hiệu/domain — cần hoàn tất trước khi công khai sản phẩm.
