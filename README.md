# WhiteBoardX

> *Draft pre-development research — chưa có code.*

**WhiteBoardX** là một whiteboard tích hợp AI, thiết kế cho STEM (MVP: môn Toán). Người dùng viết tay / phác trực tiếp trên canvas; AI nhận diện và tăng cường:

- **Biểu thức** → render lại gọn gàng, giải phương trình, vẽ đồ thị 2D với slider tham số.
- **Hình vẽ** → chỉnh nét (straighten/snap), dựng hình 3D xoay được (bán tự động).
- **Văn bản** → công thức có ký hiệu khoa học, viết lại chữ đẹp, format thành code (Python/C++/Java) chạy trong sandbox.
- Whiteboard tối thiểu: vẽ, undo/redo, import ảnh/PDF, khối 3D có sẵn.

**Đa nền tảng:** Windows / macOS / mobile / TV; input: bút stylus, chuột, cảm ứng, remote.

**Chiến lược AI:** Tùy chọn cho phép 1 trong các hướng nhận diện chạy local (nhanh, offline), LLM qua cloud API (MVP) + local LLM (premium, hậu MVP).

## Tài liệu nghiên cứu

**[RESEARCH.md](RESEARCH.md)** — scope (P0–P3), phân tích kỹ thuật theo mảng, chiến lược nền tảng & AI, hiệu năng, bảo mật, rủi ro, 10 câu hỏi cần chốt, kế hoạch 90 ngày.

Trước khi bắt đầu code, cần:

1. Đọc RESEARCH.md, chốt **mục 10 (10 câu hỏi)** và mức cắt **mục 3 (P0)**.
2. Chạy spike tuần 1–2 (ink engine + HWR) để validate hai rủi ro kỹ thuật cao nhất.

## Trạng thái

| Mốc                        | Trạng thái        |
| -------------------------- | ----------------- |
| Research                   | ✅ Draft v0.1      |
| Quyết định stack / scope   | ⏳ Chờ chốt mục 10 |
| Spike kỹ thuật (ink + HWR) | ⏳                 |
| MVP (P0)                   | ⏳                 |
