// WhiteBoardX — app PC (whiteboard thường, chưa AI).
// Import: ./engine/ink.js (module dùng chung) + /api/v1 (backend Node).
import { InkEngine, renderStroke } from "./engine/ink.js";

const API = "/api/v1";
const COLORS = ["#1f2328", "#c6363b", "#1d5bd6", "#0a7a4a", "#d97706", "#7c3aed"];

// ---------------- DOM ----------------
const $ = (id) => document.getElementById(id);
const overlay = $("overlay");
const committed = $("committed");
const wrap = $("canvasWrap");
const octx = overlay.getContext("2d");
const cctx = committed.getContext("2d");

// ---------------- Trạng thái ----------------
const engine = new InkEngine();
let view = { scale: 1, x: 0, y: 0 }; // p_screen = p_board * scale + (x, y)  [css px]
let currentStroke = null;
let color = COLORS[0];
let width = 3;
let tool = "pen";
let boardId = null;
let revision = 0; // server revision hiện tại
let dirty = false;
let saveTimer = null;

let dpr = Math.max(1, window.devicePixelRatio || 1);

// ---------------- Canvas setup ----------------
function resizeCanvases() {
  dpr = Math.max(1, window.devicePixelRatio || 1);
  const r = wrap.getBoundingClientRect();
  for (const c of [committed, overlay]) {
    c.width = Math.round(r.width * dpr);
    c.height = Math.round(r.height * dpr);
    c.style.width = r.width + "px";
    c.style.height = r.height + "px";
  }
  view.x = 0;
  view.y = 0;
  renderCommitted();
}
new ResizeObserver(resizeCanvases).observe(wrap);

// ---------------- Rendering ----------------
function applyView(ctx) {
  ctx.setTransform(dpr * view.scale, 0, 0, dpr * view.scale, dpr * view.x, dpr * view.y);
}

function renderCommitted() {
  cctx.setTransform(1, 0, 0, 1, 0, 0);
  cctx.clearRect(0, 0, committed.width, committed.height);
  applyView(cctx);
  for (const s of engine.strokes) renderStroke(cctx, s, { scale: view.scale });
  octx.setTransform(1, 0, 0, 1, 0, 0);
  octx.clearRect(0, 0, overlay.width, overlay.height);
  updateUndoButtons();
}

// Render incremental: chỉ stroke đang vẽ nằm trên overlay → p95 nét vẽ thấp.
function renderLive() {
  octx.setTransform(1, 0, 0, 1, 0, 0);
  octx.clearRect(0, 0, overlay.width, overlay.height);
  applyView(octx);
  // Vẽ các stroke đã commit nằm DƯỚI cùng + stroke đang vẽ (để eraser "ăn" được nét cũ)
  for (const s of engine.strokes) {
    if (engine.strokes.indexOf(s) >= engine.strokes.length - 40) renderStroke(octx, s, { scale: view.scale });
  }
  if (currentStroke) renderStroke(octx, currentStroke, { scale: view.scale });
}

// Pan/zoom: re-vector (rẻ với số stroke lớp học thông thường), batch qua rAF.
let viewRaf = 0;
function scheduleViewRender() {
  if (viewRaf) return;
  viewRaf = requestAnimationFrame(() => {
    viewRaf = 0;
    renderCommitted();
    renderLive();
    updateZoomLabel();
  });
}

function updateZoomLabel() {
  $("zoomLabel").textContent = Math.round(view.scale * 100) + "%";
}

// ---------------- Pointer (vẽ) ----------------
function toBoard(px, py) {
  const r = wrap.getBoundingClientRect();
  return [(px - r.left - view.x) / view.scale, (py - r.top - view.y) / view.scale];
}

function startStroke(ev) {
  if (ev.button !== 0 && ev.pointerType === "mouse") return; // RMB = pan
  overlay.setPointerCapture(ev.pointerId);
  const [bx, by] = toBoard(ev.clientX, ev.clientY);
  const now = performance.now();
  currentStroke = {
    id: crypto.randomUUID(),
    tool,
    color,
    width,
    points: [[bx, by, 0, ev.pressure ?? 0.5]],
    _t0: now,
  };
}

function moveStroke(ev) {
  if (!currentStroke) return;
  const [bx, by] = toBoard(ev.clientX, ev.clientY);
  const last = currentStroke.points[currentStroke.points.length - 1];
  const dx = bx - last[0];
  const dy = by - last[1];
  // Bỏ điểm quá sát nhau (nút) → stroke nhỏ, render nhanh.
  if (dx * dx + dy * dy < 0.5) return;
  currentStroke.points.push([bx, by, Math.round(performance.now() - currentStroke._t0), ev.pressure ?? 0.5]);
  renderLive();
}

function endStroke() {
  if (!currentStroke) return;
  const s = currentStroke;
  delete s._t0;
  currentStroke = null;
  engine.addStroke(s); // engine có thể snap (straighten)
  octx.setTransform(1, 0, 0, 1, 0, 0);
  octx.clearRect(0, 0, overlay.width, overlay.height);
  renderCommitted();
  scheduleSave();
}

// ---------------- Pan / Zoom ----------------
let panning = false;
let panStart = null;
let spaceDown = false;

wrap.addEventListener("pointerdown", (ev) => {
  if (spaceDown || ev.button === 2) {
    panning = true;
    panStart = { x: ev.clientX, y: ev.clientY, vx: view.x, vy: view.y };
    wrap.setPointerCapture(ev.pointerId);
    wrap.style.cursor = "grabbing";
    return;
  }
  if (ev.target === overlay) startStroke(ev);
});
wrap.addEventListener("pointermove", (ev) => {
  if (panning) {
    view.x = panStart.vx + (ev.clientX - panStart.x);
    view.y = panStart.vy + (ev.clientY - panStart.y);
    scheduleViewRender();
    return;
  }
  if (currentStroke) moveStroke(ev);
});
wrap.addEventListener("pointerup", (ev) => {
  if (panning) {
    panning = false;
    wrap.style.cursor = "";
    return;
  }
  endStroke();
});
wrap.addEventListener("pointercancel", () => {
  panning = false;
  endStroke();
});
wrap.addEventListener("contextmenu", (ev) => ev.preventDefault()); // RMB dùng cho pan

wrap.addEventListener("wheel", (ev) => {
  ev.preventDefault();
  if (ev.ctrlKey || ev.metaKey) {
    // Zoom về con trỏ
    const r = wrap.getBoundingClientRect();
    const mx = ev.clientX - r.left;
    const my = ev.clientY - r.top;
    const bx = (mx - view.x) / view.scale;
    const by = (my - view.y) / view.scale;
    const factor = Math.exp(-ev.deltaY * 0.0015);
    view.scale = Math.min(8, Math.max(0.1, view.scale * factor));
    view.x = mx - bx * view.scale;
    view.y = my - by * view.scale;
  } else {
    view.x -= ev.deltaX;
    view.y -= ev.deltaY;
  }
  scheduleViewRender();
}, { passive: false });

function zoomAtCenter(factor) {
  const r = wrap.getBoundingClientRect();
  const mx = r.width / 2, my = r.height / 2;
  const bx = (mx - view.x) / view.scale;
  const by = (my - view.y) / view.scale;
  view.scale = Math.min(8, Math.max(0.1, view.scale * factor));
  view.x = mx - bx * view.scale;
  view.y = my - by * view.scale;
  scheduleViewRender();
}

function viewFit() {
  if (!engine.strokes.length) return viewReset();
  let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
  for (const s of engine.strokes)
    for (const p of s.points) {
      if (p[0] < x0) x0 = p[0];
      if (p[1] < y0) y0 = p[1];
      if (p[0] > x1) x1 = p[0];
      if (p[1] > y1) y1 = p[1];
    }
  const r = wrap.getBoundingClientRect();
  const pad = 60;
  const s = Math.min((r.width - pad * 2) / (x1 - x0 || 1), (r.height - pad * 2) / (y1 - y0 || 1));
  view.scale = Math.min(4, Math.max(0.1, s));
  view.x = (r.width - (x1 - x0) * view.scale) / 2 - x0 * view.scale;
  view.y = (r.height - (y1 - y0) * view.scale) / 2 - y0 * view.scale;
  scheduleViewRender();
}

function viewReset() {
  view = { scale: 1, x: 0, y: 0 };
  scheduleViewRender();
}

// ---------------- Save (autosave debounce + optimistic revision) ----------------
function setSaveState(state, text) {
  const el = $("saveState");
  el.dataset.state = state;
  el.textContent = text;
}

function scheduleSave() {
  dirty = true;
  setSaveState("saving", "Sửa…");
  clearTimeout(saveTimer);
  saveTimer = setTimeout(saveNow, 1500);
}

async function saveNow() {
  if (!boardId) return;
  clearTimeout(saveTimer);
  const body = {
    revision,
    name: $("boardName").textContent,
    strokes: engine.toJSON(),
  };
  try {
    const res = await fetch(`${API}/boards/${boardId}`, {
      method: "PUT",
      headers: { "content-type": "application/json" },
      body: JSON.stringify(body),
    });
    if (res.status === 409) {
      // 2 nguồn sửa cùng lúc → lấy bản nào "nhiều nội dung hơn" (DESIGN §3).
      const cur = await (await fetch(`${API}/boards/${boardId}`)).json();
      revision = cur.revision;
      if (cur.strokes.length > engine.strokes.length) {
        engine.load(cur.strokes);
        renderCommitted();
        toast("Bảng đã được cập nhật ở nơi khác — đã nạp bản mới hơn.", "error", 4000);
      } else {
        await saveNow(); // bản của ta mới hơn → thử lại 1 lần
      }
      return;
    }
    if (!res.ok) throw new Error(res.status);
    revision = (await res.json()).revision;
    dirty = false;
    setSaveState("ok", "Đã lưu " + new Date().toLocaleTimeString());
  } catch {
    setSaveState("error", "Lỗi lưu — thử lại");
    toast("Không lưu được (mất kết nối backend?). Dữ liệu vẫn trên bảng.", "error", 5000);
  }
}

// ---------------- Boards ----------------
async function loadBoard(id) {
  const res = await fetch(`${API}/boards/${id}`);
  if (!res.ok) throw new Error("board not found");
  const doc = await res.json();
  boardId = doc.id;
  revision = doc.revision;
  $("boardName").textContent = doc.name;
  engine.load(doc.strokes ?? []);
  viewReset();
  renderCommitted();
  closeBoards();
}

async function newBoard() {
  const res = await fetch(`${API}/boards`, {
    method: "POST",
    headers: { "content-type": "application/json" },
    body: JSON.stringify({ name: "Bảng mới " + new Date().toLocaleDateString("vi") }),
  });
  if (!res.ok) throw new Error("create failed");
  const doc = await res.json();
  boardId = doc.id;
  revision = doc.revision;
  $("boardName").textContent = doc.name;
  engine.clear();
  viewReset();
  renderCommitted();
  closeBoards();
  scheduleSave();
}

async function refreshBoardList() {
  const res = await fetch(`${API}/boards`);
  const data = await res.json();
  const ul = $("boardList");
  ul.textContent = "";
  for (const b of data.boards) {
    const li = document.createElement("li");
    li.tabIndex = 0;
    if (b.id === boardId) li.setAttribute("aria-current", "true");
    const name = document.createElement("span");
    name.className = "b-name";
    name.textContent = b.name;
    const meta = document.createElement("span");
    meta.className = "b-meta";
    meta.textContent = `${b.strokeCount} nét · ${new Date(b.updatedAt).toLocaleDateString("vi")}`;
    const del = document.createElement("button");
    del.className = "b-del";
    del.textContent = "Xoá";
    del.title = "Xoá bảng này";
    del.addEventListener("click", async (e) => {
      e.stopPropagation();
      if (!confirm(`Xoá "${b.name}"?`)) return;
      await fetch(`${API}/boards/${b.id}`, { method: "DELETE" });
      if (boardId === b.id) {
        boardId = null;
        revision = 0;
        engine.clear();
        renderCommitted();
      }
      refreshBoardList();
    });
    li.append(name, meta, del);
    li.addEventListener("click", () => loadBoard(b.id));
    ul.appendChild(li);
  }
  if (!data.boards.length) {
    const li = document.createElement("li");
    li.innerHTML = `<span class="b-meta">Chưa có bảng nào — tạo bảng mới để bắt đầu.</span>`;
    ul.appendChild(li);
  }
}

function openBoards() {
  $("boardsPanel").hidden = false;
  refreshBoardList();
}
function closeBoards() {
  $("boardsPanel").hidden = true;
}

// ---------------- Tools / colors / width ----------------
function setTool(t) {
  tool = t;
  for (const b of document.querySelectorAll(".tool[data-tool]"))
    b.setAttribute("aria-pressed", String(b.dataset.tool === t));
  overlay.style.cursor = t === "eraser" ? "cell" : "crosshair";
}
function setColor(c) {
  color = c;
  for (const s of document.querySelectorAll(".swatch"))
    s.setAttribute("aria-checked", String(s.dataset.color === c));
}
function setWidth(w) {
  width = w;
  $("widthRange").value = w;
  const d = $("widthDot");
  const px = 4 + (w - 1) * 2.5;
  d.style.width = px + "px";
  d.style.height = px + "px";
  d.style.left = 4 + (w - 1) * (36 / 7) + "px";
}
function updateUndoButtons() {
  $("undo").disabled = !engine.canUndo;
  $("redo").disabled = !engine.canRedo;
}

// ---------------- Help / toasts ----------------
const HELP = [
  ["Công cụ & vẽ", [
    ["Bút", "P"], ["Bút dạ quang", "H"], ["Tẩy", "E"],
    ["Đổi màu", "M (xoay vòng)"], ["Cỡ nét", "[ / ]"],
    ["Vẽ", "LMB kéo"],
  ]],
  ["Lịch sử", [
    ["Hoàn tác", "Ctrl+Z"], ["Làm lại", "Ctrl+Y"],
  ]],
  ["Pan / Zoom", [
    ["Pan", "Space + kéo · RMB kéo"], ["Zoom", "Ctrl + cuộn"],
    ["Fit", "Shift+1"], ["Đặt lại", "Shift+0"],
  ]],
  ["Bảng (tệp)", [
    ["Bảng mới", "Ctrl+N"], ["Lưu ngay", "Ctrl+S"],
    ["Danh sách", "Ctrl+B"], ["Đổi tên", "F2"],
  ]],
  ["AI (chưa có — P0)", [
    ["Nhận diện công thức", "R"], ["Giải + đồ thị", "S"], ["Khối 3D", "G"],
  ]],
];
function buildHelp() {
  const grid = $("helpGrid");
  grid.textContent = "";
  for (const [title, rows] of HELP) {
    const sec = document.createElement("div");
    sec.className = "help-section";
    const h = document.createElement("h3");
    h.textContent = title;
    const dl = document.createElement("dl");
    for (const [k, v] of rows) {
      const row = document.createElement("div");
      const dt = document.createElement("dt");
      dt.textContent = k;
      const dd = document.createElement("dd");
      dd.textContent = v;
      row.append(dt, dd);
      dl.appendChild(row);
    }
    sec.append(h, dl);
    grid.appendChild(sec);
  }
}
function openHelp() { $("helpModal").hidden = false; }
function closeHelp() { $("helpModal").hidden = true; }

function toast(msg, kind = "", ms = 2600, actionLabel, action) {
  const t = document.createElement("div");
  t.className = "toast";
  if (kind) t.dataset.kind = kind;
  t.textContent = msg;
  if (actionLabel) {
    const b = document.createElement("button");
    b.className = "toast-act";
    b.textContent = actionLabel;
    b.addEventListener("click", () => { action?.(); t.remove(); });
    t.appendChild(b);
  }
  $("toasts").appendChild(t);
  requestAnimationFrame(() => t.classList.add("show"));
  setTimeout(() => {
    t.classList.remove("show");
    setTimeout(() => t.remove(), 250);
  }, ms);
}

function aiStub(n) {
  toast({
    2: "Nhận diện công thức là P0 #2 — chưa có ở phiên nền này.",
    3: "Giải + đồ thị là P0 #3 (SymPy) — sắp có.",
    4: "Khối 3D là P0 #4 (Spatial Geometry Studio) — sắp có.",
  }[n] || "Tính năng AI sẽ đến sau (v0.1 chưa có AI).", "", 3000);
}

// ---------------- Keyboard ----------------
window.addEventListener("keydown", (ev) => {
  const tag = ev.target.tagName;
  if (tag === "INPUT" || tag === "TEXTAREA") return;
  const k = ev.key;

  if (k === " ") { spaceDown = true; wrap.style.cursor = panning ? "grabbing" : "grab"; ev.preventDefault(); return; }
  if (ev.ctrlKey || ev.metaKey) {
    switch (k.toLowerCase()) {
      case "z": ev.preventDefault(); engine.undo() ? (renderCommitted(), scheduleSave()) : null; return;
      case "y": ev.preventDefault(); engine.redo() ? (renderCommitted(), scheduleSave()) : null; return;
      case "s": ev.preventDefault(); saveNow(); return;
      case "n": ev.preventDefault(); newBoard(); return;
      case "b": ev.preventDefault(); $("boardsPanel").hidden ? openBoards() : closeBoards(); return;
    }
    return;
  }
  switch (k) {
    case "p": case "P": setTool("pen"); break;
    case "h": case "H": setTool("highlighter"); break;
    case "e": case "E": setTool("eraser"); break;
    case "m": case "M": {
      const i = COLORS.indexOf(color);
      setColor(COLORS[(i + 1) % COLORS.length]);
      setTool("pen");
      break;
    }
    case "[": setWidth(Math.max(1, width - 1)); break;
    case "]": setWidth(Math.min(8, width + 1)); break;
    case "f": case "F":
      if (!ev.shiftKey) {
        document.body.classList.toggle("fullscreen");
        requestAnimationFrame(resizeCanvases);
      }
      break;
    case "F2":
      ev.preventDefault();
      renameBoard();
      break;
    case "F1":
      ev.preventDefault(); openHelp(); return;
    case "?": openHelp(); return;
    case "R": aiStub(2); return;
    case "S": aiStub(3); return;
    case "G": aiStub(4); return;
    case "1": if (ev.shiftKey) { ev.preventDefault(); viewFit(); } break;
    case "0": if (ev.shiftKey) { ev.preventDefault(); viewReset(); } break;
    case "Escape": closeHelp(); closeBoards(); break;
  }
});
window.addEventListener("keyup", (ev) => {
  if (ev.key === " ") { spaceDown = false; if (!panning) wrap.style.cursor = ""; }
});

function renameBoard() {
  if (!boardId) return toast("Tạo bảng trước (Ctrl+N) rồi đổi tên.", "", 2600);
  const name = prompt("Tên bảng:", $("boardName").textContent);
  if (name && name.trim()) {
    $("boardName").textContent = name.trim().slice(0, 120);
    scheduleSave();
  }
}

// ---------------- Wire-up ----------------
for (const b of document.querySelectorAll(".tool[data-tool]"))
  b.addEventListener("click", () => setTool(b.dataset.tool));
$("undo").addEventListener("click", () => { if (engine.undo()) { renderCommitted(); scheduleSave(); } });
$("redo").addEventListener("click", () => { if (engine.redo()) { renderCommitted(); scheduleSave(); } });
$("clear").addEventListener("click", () => {
  if (!engine.strokes.length) return;
  if (!confirm("Xoá tất cả nét trên bảng? (vẫn undo được)")) return;
  while (engine.canUndo) engine.undo();
  renderCommitted();
  scheduleSave();
});
$("boards").addEventListener("click", () => $("boardsPanel").hidden ? openBoards() : closeBoards());
$("newBoard").addEventListener("click", newBoard);
$("help").addEventListener("click", openHelp);
$("closeHelp").addEventListener("click", closeHelp);
$("helpModal").addEventListener("click", (e) => { if (e.target === $("helpModal")) closeHelp(); });
$("rename").addEventListener("click", renameBoard);
$("zoomFit").addEventListener("click", viewFit);
$("zoomReset").addEventListener("click", viewReset);
$("widthRange").addEventListener("input", (e) => setWidth(+e.target.value));

// Swatches
const sw = $("swatches");
for (const c of COLORS) {
  const b = document.createElement("button");
  b.className = "swatch";
  b.style.background = c;
  b.dataset.color = c;
  b.setAttribute("role", "listbox");
  b.setAttribute("aria-label", "Màu " + c);
  b.setAttribute("aria-checked", String(c === color));
  b.addEventListener("click", () => setColor(c));
  sw.appendChild(b);
}

// ---------------- Boot ----------------
(async function boot() {
  buildHelp();
  setWidth(width);
  setTool("pen");
  setColor(color);
  resizeCanvases();
  // Mở board gần nhất (hoặc tạo mới nếu chưa có).
  try {
    const data = await (await fetch(`${API}/boards`)).json();
    if (data.boards.length) await loadBoard(data.boards[0].id);
    else await newBoard();
  } catch {
    toast("Không kết nối được backend — kiểm tra http://127.0.0.1:8377", "error", 6000);
  }
  // Trộn màu nền: khi tắt tab / trước khi unload, flush save.
  document.addEventListener("visibilitychange", () => {
    if (document.hidden && dirty) saveNow();
  });
  window.addEventListener("beforeunload", () => {
    if (dirty) navigator.sendBeacon?.(`${API}/boards/${boardId}`,
      new Blob([JSON.stringify({ revision, name: $("boardName").textContent, strokes: engine.toJSON() })],
      { type: "application/json" }));
  });
})();
