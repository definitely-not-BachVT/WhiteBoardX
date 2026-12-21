# PROJECT.md — AI Math Whiteboard (Windows-First)

> **Mục đích tài liệu:** Context anchor & tài liệu handoff định hướng sản phẩm. Tập trung vào định vị, khoảng trống thị trường (Market Gaps) cần khai thác và kiến trúc kỹ thuật cốt lõi để giải quyết các khoảng trống đó.

---

## 1. Tầm nhìn & Định vị Sản phẩm

Xây dựng một ứng dụng **Bảng trắng thông minh tích hợp AI (AI Co-pilot)** chạy **Native trên Windows** (mở rộng sang Smart TV / màn hình tương tác trường học ở giai đoạn sau), đóng vai trò trợ thủ thời gian thực cho người giảng dạy và người học Toán/STEM.

* **Định vị cốt lõi:** Cầu nối giữa *trải nghiệm viết tay tự nhiên* và *động cơ toán học chính xác* — lấp đầy khoảng trống giữa bảng trắng "dễ viết nhưng ngốc" và phần mềm toán "thông minh nhưng khó thao tác trực tiếp".
* **Triết lý thiết kế:** **Local-First, Hybrid AI.** Ưu tiên tốc độ phản hồi tức thì, chạy ổn định khi không có mạng, không ảo giác toán học, và tối ưu chi phí vận hành (không phụ thuộc 100% vào API trả phí).

---

## 2. Phân tích Khoảng trống Thị trường (Market Gaps)

Thị trường bảng trắng giáo dục & toán học hiện tại bị phân mảnh thành 4 nhóm đối thủ, để lại **5 khoảng trống lớn** chưa có sản phẩm nào giải quyết trọn vẹn:

### Ma trận Đối thủ & Điểm mù

| Nhóm đối thủ                    | Đại diện                                         | Nền tảng chính             | Điểm mạnh                                           | Điểm mù / Hạn chế cốt lõi                                                                                                                            |
| :------------------------------ | :----------------------------------------------- | :------------------------- | :-------------------------------------------------- | :--------------------------------------------------------------------------------------------------------------------------------------------------- |
| **A. Smartboard lớp học**       | Seewo (EasiNote), myViewBoard, SMART             | Windows, Android TV        | Tối ưu cảm ứng màn hình lớn, nhiều công cụ lớp học  | Gắn chặt vào phần cứng hãng; công cụ Toán sơ khai; hình 3D tĩnh, không hiểu ràng buộc                                                                |
| **B. Ghi chú & Bảng trắng AI**  | Goodnotes, Apple Math Notes, Miro, MS Whiteboard | iPadOS/macOS, Web, Windows | Viết bút (inking) mượt; tính nhẩm đại số cơ bản tốt | Khóa hệ sinh thái (Apple) hoặc yếu/nặng trên Windows; thu phí AI cao; "bó tay" với hình học 3D & bảng biến thiên                                     |
| **C. Phần mềm Toán chuyên sâu** | GeoGebra, Desmos                                 | Web, Cross-platform        | Động cơ CAS & dựng hình 2D/3D cực kỳ chính xác      | UX rườm rà (nhiều menu/câu lệnh), làm đứt mạch giảng bài; viết tay rời rạc, dễ lag khi mở nhiều khung web                                            |
| **D. Gia sư Bảng trắng AI**     | HeyPapin, ChalkLearn, Snorkl                     | Web (SaaS)                 | AI tự giảng từng bước theo lối gợi mở (Socratic)    | Phụ thuộc 100% Internet & Cloud LLM; độ trễ cao; tốn chi phí API; rủi ro ảo giác toán học (hallucination); thiên về thay thế hơn là hỗ trợ người dạy |

---

### 5 Khoảng trống Chiến lược Dự án sẽ Tận dụng

#### Gap 1: Khoảng trống "Vẽ tay tự nhiên $\rightarrow$ Hình học không gian 3D có ràng buộc"
* **Vấn đề thị trường:** Giáo viên không thể vừa giảng bài tốc độ cao vừa gõ lệnh dựng hình trên GeoGebra, trong khi Seewo hay Goodnotes chỉ vẽ được nét phẳng hoặc xoay khối 3D tĩnh.
* **Cơ hội của chúng ta:** Cho phép phác thảo bằng tay và gắn ràng buộc nhanh (trung điểm, vuông góc, song song). Hệ thống tự chuẩn hóa thành mô hình 3D tương tác, cho phép xoay trực quan và **tự động tính toán, tô màu giao tuyến / thiết diện theo thời gian thực**.

#### Gap 2: Khoảng trống Bản địa hóa Toán phổ thông Châu Á / Việt Nam
* **Vấn đề thị trường:** Các sản phẩm phương Tây (Apple, Goodnotes, Miro) bỏ qua hoàn toàn các cấu trúc đặc thù như **Bảng biến thiên (BBT)**, sơ đồ khảo sát hàm số chuẩn thi THPT, hoặc bài toán khoảng cách/góc trong hình học không gian cổ điển.
* **Cơ hội của chúng ta:** Hỗ trợ nhận diện hàm số viết tay $\rightarrow$ tự động sinh **Bảng biến thiên chuẩn định dạng** kèm đồ thị tương tác ngay trên canvas. Đây là tính năng tạo hiệu ứng "wow" trực tiếp với tệp người dùng Việt Nam và khu vực.

#### Gap 3: Khoảng trống Hiệu năng Native trên Windows & Độc lập Phần cứng
* **Vấn đề thị trường:** Apple Math Notes độc quyền iPadOS; Goodnotes trên Windows hiệu năng kém hơn nhiều bản iPad; các app Electron/Web tốn RAM và giật lag khi xử lý nét bút liên tục trên laptop giáo viên cấu hình trung bình.
* **Cơ hội của chúng ta:** Xây dựng Native Windows (**WinUI**) cho trải nghiệm viết mượt, độ trễ thấp với bảng vẽ điện tử (Wacom, XP-Pen) và màn hình cảm ứng. Kiến trúc phần mềm độc lập giúp dễ dàng triển khai lên các màn hình tương tác / Smart TV (Windows OPS hoặc Android) mà không bị khóa theo phần cứng hãng nào.

#### Gap 4: Khoảng trống "Độ chính xác Toán học + Offline + Chi phí bằng 0" (Hybrid AI)
* **Vấn đề thị trường:** Các bảng trắng AI thuần Cloud LLM vừa đắt đỏ (phí token/API như Mathpix, GPT), vừa có độ trễ mạng, lại dễ tính toán sai ở các phép biến đổi đại số dài.
* **Cơ hội của chúng ta:** Áp dụng kiến trúc **Hybrid (Local-First + Optional Cloud LLM)**:
  * **Tầng Local (Offline, ~80% tác vụ):** Dùng mô hình Math-OCR mã nguồn mở (**Pix2Text / TexTeller**) chạy trong tiến trình Python cục bộ + động cơ toán ký hiệu (**SymPy**) để nhận diện LaTeX, rút gọn, đạo hàm, tích phân, giải hệ, khảo sát hàm số với độ chính xác 100% và chi phí API = 0.
  * **Tầng Cloud LLM (Online, tùy chọn):** Chỉ kích hoạt khi cần đọc hiểu đề bài văn bản dài, suy luận ngữ nghĩa phức tạp hoặc gợi ý phương pháp sư phạm.

#### Gap 5: Định vị "AI Co-pilot cho người dạy" thay vì "Bot thay thế giáo viên"
* **Vấn đề thị trường:** Nhóm AI Tutor hiện
* 
*  tại tập trung vào học sinh tự học 1-1, bỏ ngỏ công cụ tăng tốc năng suất cho giáo viên, gia sư và người dạy trực tuyến.
* **Cơ hội của chúng ta:** Tập trung vào các thao tác hỗ trợ âm thầm nhưng cực nhanh: chuyển chữ viết tay xấu thành LaTeX đẹp, phát hiện và nhắc nhẹ khi biến đổi nhầm dấu, tự bung hình phác thảo 2D thành khối 3D minh họa ngay lúc đang giảng.

---

## 3. Tệp Khách hàng Mục tiêu & Chiến lược Tiếp cận (Go-to-Market)

Tránh đối đầu trực diện ở mảng đấu thầu B2B trường học ngay từ đầu (chu kỳ bán hàng dài, yêu cầu nhiều tính năng phụ trợ cồng kềnh như Seewo). Triển khai theo chiến lược **Bottom-Up**:

1. **Giai đoạn 1 — Wedge Market (MVP trên Windows):**
   * **Đối tượng:** Giáo viên dạy thêm, gia sư Toán/Lý/Hóa, giảng viên dạy online (Zoom/Meet/Discord) và sinh viên/học sinh học nhóm dùng laptop Windows + bảng vẽ điện tử (Wacom/XP-Pen) hoặc tablet Windows.
   * **Lý do chọn:** Tệp này cực kỳ nhạy cảm với trải nghiệm viết mượt, cần vẽ hình & lập bảng biến thiên nhanh, và sẵn sàng cài đặt/dùng thử công cụ mới ngay lập tức.
2. **Giai đoạn 2 — Mở rộng Môi trường Lớp học:**
   * **Đối tượng:** Các trung tâm luyện thi, trường học có sẵn máy chiếu/Smart TV/màn hình tương tác (chạy Windows OPS hoặc mở rộng sang bản Android TV).

---

## 4. Định hướng Kiến trúc Kỹ thuật (Technical Direction)

* **Frontend / Desktop Client (Windows):** WinUI 3 (Native Windows) tối ưu cho nét bút độ trễ thấp (low-latency inking).
* **Hiển thị Toán học (LaTeX Rendering):** tự vẽ bằng **Win2D** trong ứng dụng native, không cần WebView2.
* **Local AI & Math Backend:**
  * **Service:** một tiến trình **Python** chạy cục bộ, trao đổi JSON qua stdin/stdout (không mở cổng mạng); đóng gói sẵn CPython nên người dùng không phải cài gì thêm.
  * **Math-OCR:** **TexTeller** (mã nguồn mở, tự chủ, không tốn phí API).
  * **Symbolic Math Engine:** **SymPy** cho tính toán đại số, giải tích, khảo sát hàm số chính xác tuyệt đối.
* **Cloud Extension (Tùy chọn, chưa dùng):** API LLM cho phân tích ngữ nghĩa đề bài và gợi ý lời giải sư phạm. Hiện mọi tính năng chạy cục bộ.

---

## 5. Lộ trình Phát triển Đề xuất (High-Level Roadmap)

* **Phase 1 — Core MVP (Local-First Math Board):**
  * Canvas viết tay mượt trên WinUI (bút, tẩy, pan/zoom, nhận diện nét cơ bản).
  * Khoanh vùng chữ viết tay $\rightarrow$ Nhận diện Math-OCR local $\rightarrow$ Render LaTeX chuẩn.
  * Tích hợp SymPy cơ bản: rút gọn biểu thức, giải phương trình, tính đạo hàm/tích phân.
* **Phase 2 — Trợ thủ Toán phổ thông (Gap 1, 2, 5):**
  * Hàm số viết tay $\rightarrow$ đồ thị có thanh kéo tham số và **Bảng biến thiên** chuẩn định dạng.
  * Khối 3D tương tác: xoay, dựng điểm, đoạn và thiết diện.
  * Phác thảo tay $\rightarrow$ khối 3D có ràng buộc (trung điểm, vuông góc, song song).
  * Nhắc nhẹ khi biến đổi nhầm dấu.
* **Phase 3 — Môi trường Lớp học (Giai đoạn 2 của mục 3):**
  * Trung tâm luyện thi, trường học có máy chiếu, Smart TV hoặc màn hình tương tác.
  * Chạy trên Windows OPS, mở rộng sang Android TV.
