# WhiteBoardX — System Design

> **Phạm vi:** định dạng tệp bảng dùng chung (mục 2), bản web `server/` (mục 1, 3–6, 9) và phần AI của app Windows (mục 8). App Windows (`win-app/`) không gọi server: lưu bảng qua `BoardStore` trong `WbxEngine`.
> **Trạng thái:** cập nhật 2026-12-22. Các mục ghi "WinUI" chỉ có trong app Windows; bản web giữ nguyên dữ liệu đó khi lưu nhưng chưa vẽ.

---

## 1. Kiến trúc 3 lớp (bản web)

```
┌─────────────────────────────────────────────┐
│ Frontend (web)     server/public/           │
│  canvas véc-tơ, undo/redo, pan/zoom, công cụ │
│  render incremental, autosave debounce       │
└───────────────┬─────────────────────────────┘
                │ REST /api/v1 (JSON)
┌───────────────┴─────────────────────────────┐
│ Backend (Node.js, zero-dep)  server/src/     │
│  routes (versioned /api/v1) · validate · rate│
│  limit · metrics · I/O deadline              │
│  BoardStore: file JSON atomic (tmp+rename)   │
└───────────────┬─────────────────────────────┘
                │ fs (data/boards/<uuid>.json)
┌───────────────┴─────────────────────────────┐
│ Persistence (đĩa, local PC)                 │
│  mỗi board = 1 file JSON, revision-based     │
└─────────────────────────────────────────────┘
```

Nguyên tắc chọn (PC-first, khớp [[wbx-build-order]]):
- **Zero npm dependencies**: Node core (`http`, `fs`, `crypto`) — cài 1 lệnh `node src/server.js`, không build. Giữ "luôn dùng được" kể cả khi thiếu tooling.
- **Frontend cũng zero-dependency** (HTML + vanilla JS + Canvas 2D): render vector ink thuần, kiểm soát được p95 latency của nét vẽ (RESEARCH §4.1).
- **Engine ink là module thuần JS** (`public/engine/`) → sau này có thể đóng gói lại native (WinUI) khi lên TV/Win app thật, khớp nguyên tắc "engine dùng chung" (RESEARCH §5.1).

## 2. Data model — Board document (JSON)

File board = 1 JSON (format chung, dễ diff/đồng bộ sau này):

```jsonc
{
  "id": "uuid-v4 (server sinh)",
  "name": "Toán 11 — Bài 3",
  "createdAt": "ISO-8601",
  "updatedAt": "ISO-8601",
  "revision": 12,              // optimistic locking
  "meta": { "width": 1920, "height": 1080 },  // canvas logical size
  "strokes": [
    {
      "id": "s1", "tool": "pen",          // pen | eraser | highlighter
      "color": "#ff0000", "width": 3,
      "points": [[0,0,0,1], [10,10,8,0.9]]
      // mỗi điểm: [x, y, t(ms từ đầu), p(pressure 0–1)] — t,p tuỳ chọn
    }
  ],
  "objects": [ { "id": "o1", "type": "text|shape3d|...", "props": {} } ]
}
```

- **Stroke = véc-tơ** (không raster) → pan/zoom không mờ, file nhỏ, undo rẻ.
- Eraser ở chế độ "bẻ" nét (stroke-level erase) hay "tẩy trắng" (stroke color = bg) — nền này dùng **tẩy theo pixel (destination-out)** qua composite, stroke eraser lưu nguyên vẹn để undo được.
- `objects` để trống ở v0.1 — dành cho hình chuẩn 3D/text block (P0 #4 sau này).

### 2.1. Khối 3D — object `geometry3d` (WinUI, 2026-12-04)

```jsonc
{ "id": "o7", "type": "geometry3d",
  "props": { "kind": "pyramid", "base": "square", "foot": -1, "height": 1.2,
             "labels": ["S","A","B","C","D"], "x": 640, "y": 360, "size": 140, "yaw": -25, "pitch": 20,
             "points": [{ "label": "M", "a": 0, "b": 1, "t": 0.5 }],
             "segments": [[0, 5]], "sections": [[5, 2, 3]] } }
```

- `kind`: `pyramid` | `prism` (cần `base`: `triangle`, `equilateral`, `rightTriangle`, `square`, `rectangle`, `rhombus`, `trapezoid`) hoặc `cylinder` | `cone` | `frustum` | `sphere` (`base` = `""`). `foot`: chân đường cao của chóp, −1 = tâm đáy, i = đỉnh đáy thứ i.
- Hình học chỉ lưu tham số; đỉnh dựng lại khi đọc (`WbxEngine/Solid/SolidModel.cs`). Khối tròn xoay là đa diện 72 cạnh để dùng chung phép chiếu và quy tắc nét khuất.
- Vẽ: chiếu song song (giữ song song và trung điểm như hình SGK), xoay `yaw` quanh trục đứng rồi nghiêng `pitch` (|pitch| ≤ 89). Cạnh khuất khi cả hai mặt kề quay lưng — đúng cho khối lồi. Khối tròn xoay chỉ vẽ viền đáy, hai đường sinh biên và xích đạo cầu.
- `points`: chia đoạn từ điểm `a` tới `b` theo `t` ∈ [0, 1]; chỉ số chung = đỉnh rồi điểm dựng, điểm chỉ trỏ tới đỉnh và điểm đứng trước nó. `segments` nối hai điểm (nét đứt khi không nằm trên mặt thấy được); `sections` là mặt phẳng qua ba điểm cắt khối thành đa giác (`WbxEngine/Solid/SolidConstruct.cs`). Khối tròn xoay chưa có phần dựng thêm.
- `SolidObject.Read` từ chối props sai (NaN, ngoài khoảng, chỉ số sai, số nhãn ≠ số đỉnh); object hỏng thì không vẽ. Giới hạn: 26 điểm, 40 đoạn, 4 thiết diện.

### 2.2. Hộp chữ — object `text` (WinUI, 2026-12-21)

```json
{ "id": "o9", "type": "text",
  "props": { "text": "Bài 1. Tìm x\nb) …", "x": 120, "y": 80, "width": 480, "height": 160,
             "fontSize": 24, "color": "#1F2328" } }
```

- Tọa độ board; `width` là bề rộng xuống dòng (kéo góc đổi cái này, cỡ chữ giữ nguyên), `height` do app đo khi vẽ và lưu lại để khung chọn không phải đo chữ.
- Chữ ≤ 5 000 ký tự, xuống dòng `\n`, font Segoe UI. `$…$` giữa câu giữ nguyên là chữ, không dựng công thức.
- File sửa tay sai (chữ trống, số không hữu hạn, màu không phải `#RRGGBB`) bị bỏ qua khi vẽ, không chặn mở bảng. Web client chưa vẽ kiểu này (giữ nguyên trong file).

### 2.3. Ảnh — object `image` (WinUI, 2026-12-22)

```json
{ "id": "o10", "type": "image",
  "props": { "file": "<sha256>.png", "x": 120, "y": 80, "width": 480, "height": 240, "locked": false } }
```

- Điểm ảnh nằm ở `boards/images/<boardId>/<sha256>.png|jpg`, **không nhúng vào JSON** (tự lưu ghi lại cả file JSON sau mỗi thay đổi). Chép riêng file JSON sang máy khác thì mất ảnh; app hiện khung "Không tìm thấy ảnh".
- `file` chỉ nhận đúng dạng 64 chữ số hex + `.png`/`.jpg`; tên khác bị từ chối (chống path traversal).
- Khi đưa vào bảng, ảnh được giải mã, thu cạnh dài về ≤ 2560 px, xoay theo EXIF rồi mã hoá lại (bỏ luôn thông tin vị trí chụp). Giới hạn đầu vào: 50 MB, 100 megapixel.
- Ảnh luôn vẽ **dưới** lớp mực và xét chạm sau cùng; chạm bút lên ảnh là viết. `locked`: khoanh chọn, kéo và đổi cỡ bỏ qua ảnh, vật mới được phép đặt đè lên.
- Gỡ ảnh khỏi bảng không xoá file (hoàn tác cần); xoá bảng thì xoá cả thư mục ảnh. Web client chưa vẽ kiểu này.

### 2.4 Object `graph2d`: phần thêm khi dạy

Các khoá thêm trong `props.graph`, thiếu thì như bản cũ (bảng cũ mở bình thường):

- `curves[].from`, `to`, `fromOpen`, `toOpen`: miền của một khúc; các khúc của một hàm cùng `row`. Chấm đặc, chấm rỗng suy ra từ đây, không lưu.
- `names[row]`: LaTeX của từng hàm cho chú thích. `ownRows`: số dòng đầu đến từ công thức gốc; bấm G lại chỉ thay các dòng này.
- `tangents: [{row, x0}]`, `fills: [{row, other, a, b}]` (`other` thiếu = trục Ox). Hệ số góc và diện tích **tính lại khi vẽ** (theo tham số đang kéo), không lưu. Diện tích là tích phân số của |f − g| nên hiện dấu ≈.
- `cross: true` (hệ hai phương trình có tham số): giao điểm **tính lại khi vẽ**, chỉ trong phần x đang hiện; không lưu. Hệ không tham số vẫn lưu `points`.
- Giới hạn: 4 hàm, 4 tham số, 8 tiếp tuyến và miền tô cho một đồ thị.

### 2.5. Bảng nhiều trang — trường `Pages` (WinUI, 2026-12-22)

```jsonc
{
  "Strokes": [], "Objects": [],                        // trang 1, như trước
  "Pages": [ { "Strokes": [], "Objects": [] } ]        // trang 2 trở đi; bảng một trang không có trường này
}
```

- File cũ đọc được ngay; bảng một trang ghi ra y như trước. Phần `null` hoặc thiếu trong `Pages` đọc thành trang trống.
- **Bản app trước thay đổi này không biết `Pages`:** mở bảng nhiều trang bằng bản cũ rồi sửa thì khi lưu mất từ trang 2. Phải cập nhật app trước khi mở.
- Trong app mỗi trang là một `InkEngine`, nên hoàn tác tách riêng. Rời trang thì huỷ nhận diện và phép giải đang chờ.
- Xung đột phiên bản so tổng nội dung của mọi trang.
- Web chưa có trang.

### 2.6. Nền kẻ dòng — `Meta.paper` (WinUI, 2026-12-22)

- `"Meta": { "paper": "ruled" }`: dòng kẻ ngang cách 48 đơn vị, chung cho mọi trang. Thiếu trường hoặc giá trị lạ: lưới chấm, file ghi ra như trước.
- Dòng kẻ là nền, không phải nét: không tẩy, chọn hay hoàn tác được. PNG và PDF có dòng kẻ; ảnh gửi nhận diện, ảnh sao chép và hình thu nhỏ của trang thì không.
- Bảng mới theo lựa chọn gần nhất (`settings.json`, `Ruled`). Web chưa vẽ dòng kẻ.

## 3. API contract (v1)

| Method | Path | Body | 2xx | Lỗi |
| :-- | :-- | :-- | :-- | :-- |
| GET | `/api/v1/health` | — | `{ok:true}` | — |
| GET | `/api/v1/boards` | — | `{boards:[summary]}` | 500 |
| POST | `/api/v1/boards` | `{name}` | `201 summary` | 400 (name), 429 (rate limit) |
| GET | `/api/v1/boards/:id` | — | full document | 404 |
| PUT | `/api/v1/boards/:id` | `{revision, name?, meta?, strokes?, objects?}` | `200 summary` | **409 (revision lệch, kèm `revision` server)`, 404, 429 |
| DELETE | `/api/v1/boards/:id` | — | `{deleted:true}` | 404 |
| GET | `/api/v1/metrics` | — | counters nội bộ | — |

Quy ước:
- **Revision = optimistic lock**: client luôn gửi `revision` hiện tại; 2 tab/thiết bị cùng sửa → bên cũ ăn **409** kèm revision server (client reload + merge theo UI, không tự "ép ghi").
- **Allowlist write fields**: PUT chỉ nhận `name/meta/strokes/objects` + `revision` — client không ghi đè được `id/createdAt/revision` (secure-coding: không đổ body vào model).
- **Route versioned `/api/v1`** ngay từ đầu (clean-backend #1) — client PC sẽ sống lâu hơn refactor.
- **Giới hạn**: body ≤ 5 MB; strokes ≤ 5000/board; points ≤ 4000/stroke; writes ≤ 30/lép/phút theo IP (429) — PC-local nên trần này rất thoải mái, chỉ chống "save loop" bug.

## 4. Mô hình lưu & crash safety

- Ghi **atomic**: `boards/<id>.<pid>.tmp` → `rename` → `<id>.json`. Never đọc được file nửa vời (kill giữa chừng = file cũ nguyên vẹn).
- File **corrupted** (JSON hỏng): `list` bỏ qua + log, không crash; `get` trả 404.
- Mọi I/O fs có **deadline 4 s** (môi trường mạng đĩa/laptop ngủ); quá → lỗi 500 có kiểm soát, không treo request (clean-backend #4).

## 5. Performance budget (PC, desktop Chrome/Edge)

| Chỉ số | Ngưỡng | Cách đạt |
| :-- | :-- | :-- |
| Latency nét vẽ (pointer→pixel) | p95 ≤ 35 ms | Stroke đang vẽ render incremental trên canvas riêng (overlay), **không** re-render toàn bộ board mỗi điểm; commit vào "committed" canvas chỉ khi stroke xong |
| Undo/redo | tức thì | Lệnh (command pattern) trên mảng stroke, không copy board |
| Pan/zoom | 60 fps | Transform CSS/canvas (translate+scale) trên 2 canvas đã raster — không re-vector mỗi frame |
| Autosave | debounce 1.5 s sau khi hết nét | PUT có revision; 409 → reload + tự merge (lấy strokes nhiều hơn) |

## 6. Bảo mật & quyền riêng tư (nền PC)

- Server **listen `127.0.0.1`** (mặc định) — không lộ ra LAN; không có auth ở v0.1 vì 1 người dùng 1 máy (khớp RESEARCH §8: board không rời thiết bị).
- Board id = UUID server sinh; mọi access file qua validator (reject mọi id không đúng shape) → **không có path traversal**.
- Error 500: message chung, chi tiết chỉ in log server (secure-coding: không leak stack/path).
- **P1 (khi có tài khoản/đồng bộ):** auth + multi-tenant (row-level ownership theo §secure-coding), không thay đổi schema board.

## 7. Input map (PC — chi tiết trong [input-map.md](input-map.md))

Mọi hành động dùng được bằng **bàn phím + chuột**; stylus (khi có MPP) mapping 1:1 với chuột + pressure. Nguyên tắc RESEARCH §5.3 giữ nguyên: sau này **mọi thứ dùng được bằng remote TV**.

## 8. AI trong app Windows

- App gọi **một tiến trình Python cục bộ** (`tools/hwr_bench/service.py`) qua stdin/stdout, mỗi dòng một JSON; không cloud, không mở cổng mạng. Hợp đồng đầy đủ: [KE-HOACH-NHOM.md](KE-HOACH-NHOM.md) mục 3.
- Lệnh: `recognize` (TexTeller, phím `R`), `solve` (`S`), `steps` (`Shift+S`), `graph` (`G`), `table` (`B`). Bốn lệnh sau dùng SymPy trong tiến trình con, dừng sau 5 s.
- Phía C#: `WbxEngine/Ai/AiService.cs` giữ tiến trình chạy sẵn, khởi động lại khi nó chết. AI hỏng thì bảng vẽ vẫn dùng bình thường.
- Kết quả lưu trong `objects` (`latex`, `graph2d`); khối 3D `geometry3d` không cần AI.
- Bản web chưa có AI.

## 9. Cấu trúc thư mục

```
server/
├── package.json          # node >= 20, zero deps
├── src/
│   ├── server.js         # HTTP + routing /api/v1 + static serve
│   ├── storage.js        # BoardStore (atomic JSON, revision)
│   └── validate.js       # schema validation + LIMITS
├── test/store.test.js    # node:test (5 tests)
├── public/              # Frontend (bước 3)
│   ├── index.html
│   ├── styles.css
│   ├── app.js            # UI + canvas
│   ├── i18n.js           # chuỗi Việt–Anh (khớp Strings.cs của PC)
│   └── engine/ink.js     # pipeline ink thuần (RDP, stroke, snap)
└── data/boards/         # runtime, git-ignored
```
