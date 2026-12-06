// WhiteBoardX — web client (whiteboard thường, chưa AI). Giao diện theo artifact "WhiteBoardX Design System".
// Import: ./engine/ink.js (module dùng chung) + ./i18n.js + /api/v1 (backend Node).
import { InkEngine, renderStroke, mergeStrokes } from "./engine/ink.js";
import { t, setLang, getLang } from "./i18n.js";

const API = "/api/v1";
const COLORS = [
  ["cBlack", "#1f2328"], ["cRed", "#c6363b"], ["cBlue", "#1d5bd6"],
  ["cGreen", "#0a7a4a"], ["cOrange", "#d97706"], ["cPurple", "#7c3aed"],
];
const SIZES = [1, 3, 5, 8];
const MAX_WIDTH = 48;
const IDLE_MS = 5000; // thanh công cụ mờ sau 5 s không dùng
const WAKE_PX = 96; // hiện lại khi chuột/bút tới gần ≤ 96 px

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
let color = COLORS[0][1];
let width = 3;
let tool = "pen";
let boardId = null;
let boardName = "";
let revision = 0; // server revision hiện tại
let dirty = false;
let saveTimer = null;
let saving = null; // Promise của lần lưu đang chạy
let savedState = "saved"; // trạng thái chip khi không sửa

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
  renderCommitted();
  measureToolbar();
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
  for (const s of engine.strokes) renderStroke(cctx, s);
  octx.setTransform(1, 0, 0, 1, 0, 0);
  octx.clearRect(0, 0, overlay.width, overlay.height);
  updateUndoButtons();
}

// Render incremental: chỉ stroke đang vẽ nằm trên overlay → p95 nét vẽ thấp.
function renderLive() {
  octx.setTransform(1, 0, 0, 1, 0, 0);
  octx.clearRect(0, 0, overlay.width, overlay.height);
  applyView(octx);
  // Vẽ lại 40 nét gần nhất bên dưới để tẩy (destination-out) "ăn" được nét cũ khi xem trước.
  for (const s of engine.strokes.slice(-40)) renderStroke(octx, s);
  if (currentStroke) renderStroke(octx, currentStroke);
}

// Pan/zoom: re-vector (rẻ với số stroke lớp học thông thường), batch qua rAF.
let viewRaf = 0;
function scheduleViewRender() {
  if (viewRaf) return;
  viewRaf = requestAnimationFrame(() => {
    viewRaf = 0;
    renderCommitted();
    updateZoomLabel();
    updateCursorSize();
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
  closePopups();
  overlay.setPointerCapture(ev.pointerId);
  const [bx, by] = toBoard(ev.clientX, ev.clientY);
  currentStroke = {
    id: crypto.randomUUID(),
    tool,
    color,
    width,
    points: [[bx, by, 0, ev.pressure ?? 0.5]],
    _t0: performance.now(),
  };
}

function moveStroke(ev) {
  const [bx, by] = toBoard(ev.clientX, ev.clientY);
  const last = currentStroke.points[currentStroke.points.length - 1];
  const dx = bx - last[0];
  const dy = by - last[1];
  // Bỏ điểm quá sát nhau → stroke nhỏ, render nhanh.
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
  renderCommitted();
  scheduleSave();
}

// ---------------- Con trỏ bút: vòng đúng cỡ nét, màu đang chọn ----------------
const penCursor = $("penCursor");
function updateCursorSize() {
  const mult = tool === "highlighter" ? 4 : tool === "eraser" ? 2.5 : 1;
  const d = Math.max(6, width * mult * view.scale);
  penCursor.style.width = penCursor.style.height = d + "px";
  penCursor.style.marginLeft = penCursor.style.marginTop = -d / 2 + "px";
  penCursor.style.borderColor = tool === "eraser" ? "" : color;
  penCursor.toggleAttribute("data-eraser", tool === "eraser");
}
overlay.addEventListener("pointermove", (ev) => {
  penCursor.style.display = tool === "hand" ? "none" : "block";
  const r = wrap.getBoundingClientRect();
  penCursor.style.transform = `translate(${ev.clientX - r.left}px, ${ev.clientY - r.top}px)`;
});
overlay.addEventListener("pointerleave", () => (penCursor.style.display = "none"));

// ---------------- Pan / Zoom ----------------
let panning = false;
let panStart = null;
let spaceDown = false;

wrap.addEventListener("pointerdown", (ev) => {
  if (spaceDown || ev.button === 2 || (tool === "hand" && ev.target === overlay)) {
    panning = true;
    panStart = { x: ev.clientX, y: ev.clientY, vx: view.x, vy: view.y };
    wrap.setPointerCapture(ev.pointerId);
    overlay.style.cursor = "grabbing";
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
wrap.addEventListener("pointerup", () => {
  if (panning) {
    panning = false;
    overlay.style.cursor = restCursor();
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
    const r = wrap.getBoundingClientRect();
    zoomAt(Math.exp(-ev.deltaY * 0.0015), ev.clientX - r.left, ev.clientY - r.top);
  } else {
    view.x -= ev.deltaX;
    view.y -= ev.deltaY;
    scheduleViewRender();
  }
}, { passive: false });

function zoomAt(factor, mx, my) {
  if (mx === undefined) {
    const r = wrap.getBoundingClientRect();
    mx = r.width / 2;
    my = r.height / 2;
  }
  const bx = (mx - view.x) / view.scale;
  const by = (my - view.y) / view.scale;
  view.scale = Math.min(8, Math.max(0.1, view.scale * factor));
  view.x = mx - bx * view.scale;
  view.y = my - by * view.scale;
  scheduleViewRender();
}

/** Khung bao các nét (toạ độ bảng), null nếu trống. */
function strokeBounds() {
  let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
  for (const s of engine.strokes) {
    if (s.tool === "eraser") continue;
    const pad = s.width * (s.tool === "highlighter" ? 4 : 1);
    for (const p of s.points) {
      x0 = Math.min(x0, p[0] - pad); y0 = Math.min(y0, p[1] - pad);
      x1 = Math.max(x1, p[0] + pad); y1 = Math.max(y1, p[1] + pad);
    }
  }
  return x0 === Infinity ? null : { x0, y0, x1, y1 };
}

function viewFit() {
  const b = strokeBounds();
  if (!b) return viewReset();
  const r = wrap.getBoundingClientRect();
  const pad = 60;
  const s = Math.min((r.width - pad * 2) / (b.x1 - b.x0 || 1), (r.height - pad * 2) / (b.y1 - b.y0 || 1));
  view.scale = Math.min(4, Math.max(0.1, s));
  view.x = (r.width - (b.x1 - b.x0) * view.scale) / 2 - b.x0 * view.scale;
  view.y = (r.height - (b.y1 - b.y0) * view.scale) / 2 - b.y0 * view.scale;
  scheduleViewRender();
}

function viewReset() {
  view = { scale: 1, x: 0, y: 0 };
  scheduleViewRender();
}

// ---------------- Lưu: debounce + revision + thử lại + gộp khi 409 ----------------
function setChip(state) {
  const key = { editing: "saveEditing", saving: "saveSaving", saved: "saveSaved", error: "saveError", merged: "saveMerged" }[state];
  $("saveChip").dataset.state = state;
  $("saveText").textContent = t(key);
}

function scheduleSave() {
  dirty = true;
  setChip("editing");
  clearTimeout(saveTimer);
  saveTimer = setTimeout(saveNow, 1500);
}

const wait = (ms) => new Promise((r) => setTimeout(r, ms));

/** Lưu ngay. Gọi chồng nhau thì chờ lần đang chạy rồi lưu tiếp (không bắn 2 PUT cùng revision). */
async function saveNow() {
  clearTimeout(saveTimer);
  if (saving) {
    await saving;
    if (!dirty) return;
  }
  saving = doSave().finally(() => (saving = null));
  return saving;
}

async function doSave() {
  if (!boardId) return;
  setChip("saving");
  let merged = false;
  // Lỗi mạng/500/429: tự thử lại 3 lần trước khi báo (artboard P0 #6).
  for (let attempt = 0; attempt < 3; attempt++) {
    if (attempt) await wait(500 * 2 ** attempt);
    try {
      const res = await fetch(`${API}/boards/${boardId}`, {
        method: "PUT",
        headers: { "content-type": "application/json" },
        body: JSON.stringify({ revision, name: boardName, strokes: engine.toJSON() }),
      });
      if (res.status === 409) {
        // Bảng được sửa ở cửa sổ khác → nạp bản server, gộp nét, ghi lại.
        const cur = await (await fetch(`${API}/boards/${boardId}`)).json();
        revision = cur.revision;
        engine.strokes = mergeStrokes(cur.strokes ?? [], engine.strokes);
        renderCommitted();
        merged = true;
        attempt--; // 409 không tính là lỗi
        continue;
      }
      if (res.status === 400 || res.status === 404) throw Object.assign(new Error(res.status), { fatal: true });
      if (!res.ok) throw new Error(res.status);
      revision = (await res.json()).revision;
      dirty = false;
      savedState = merged ? "merged" : "saved";
      setChip(savedState);
      if (merged) toast(t("toastMerged"), "info", 6000);
      else if (toastKind === "error") hideToast();
      return;
    } catch (e) {
      if (e.fatal) break;
    }
  }
  setChip("error");
  toast(t("toastSaveErr"), "error", 0, t("retry"), saveNow);
}

// ---------------- Bảng ----------------
async function api(method, path, body) {
  const res = await fetch(API + path, {
    method,
    headers: body ? { "content-type": "application/json" } : undefined,
    body: body ? JSON.stringify(body) : undefined,
  });
  if (!res.ok) throw new Error(`${method} ${path} → ${res.status}`);
  return res.json();
}

function setBoardName(name) {
  boardName = name;
  $("boardName").textContent = name;
  document.title = `${name} — WhiteBoardX`;
}

async function loadBoard(id) {
  if (dirty) await saveNow();
  const doc = await api("GET", `/boards/${id}`);
  boardId = doc.id;
  revision = doc.revision;
  setBoardName(doc.name);
  engine.load(doc.strokes ?? []);
  dirty = false;
  setChip((savedState = "saved"));
  viewReset();
}

async function newBoard() {
  if (dirty) await saveNow();
  const doc = await api("POST", "/boards", {
    name: t("defaultName", new Date().toLocaleDateString(getLang())),
  });
  boardId = doc.id;
  revision = doc.revision;
  setBoardName(doc.name);
  engine.clear();
  dirty = false;
  setChip((savedState = "saved"));
  viewReset();
  closeSidebar();
}

async function renameBoard(id, name) {
  name = name.trim().slice(0, 120);
  if (!name) return;
  if (id === boardId) {
    setBoardName(name);
    await saveNow();
  } else {
    const doc = await api("GET", `/boards/${id}`); // lấy revision mới nhất
    await api("PUT", `/boards/${id}`, { revision: doc.revision, name });
  }
}

async function deleteBoard(id, name) {
  await api("DELETE", `/boards/${id}`);
  toast(t("toastDeleted", name), "", 4000);
  if (id !== boardId) return;
  boardId = null;
  dirty = false;
  clearTimeout(saveTimer);
  const { boards } = await api("GET", "/boards");
  if (boards.length) await loadBoard(boards[0].id);
  else await newBoard();
}

// ---------------- Xuất PNG (2×, nền giấy) ----------------
function exportPng() {
  const b = strokeBounds();
  if (!b) return toast(t("toastExportEmpty"), "", 3000);
  const pad = 32, k = 2;
  const c = document.createElement("canvas");
  c.width = Math.ceil((b.x1 - b.x0 + pad * 2) * k);
  c.height = Math.ceil((b.y1 - b.y0 + pad * 2) * k);
  const ctx = c.getContext("2d");
  ctx.setTransform(k, 0, 0, k, (pad - b.x0) * k, (pad - b.y0) * k);
  for (const s of engine.strokes) renderStroke(ctx, s);
  // Tô nền SAU (destination-over) để nét tẩy không đục thủng nền giấy.
  ctx.setTransform(1, 0, 0, 1, 0, 0);
  ctx.globalCompositeOperation = "destination-over";
  ctx.fillStyle = "#fafaf7";
  ctx.fillRect(0, 0, c.width, c.height);
  const file = (boardName || "WhiteBoardX").replace(/[\\/:*?"<>|]+/g, "_") + ".png";
  c.toBlob((blob) => {
    const a = document.createElement("a");
    a.href = URL.createObjectURL(blob);
    a.download = file;
    a.click();
    setTimeout(() => URL.revokeObjectURL(a.href), 1000);
    toast(t("toastExported", file), "ok", 4000);
  }, "image/png");
}

// ---------------- Công cụ / màu / cỡ ----------------
function setTool(next) {
  tool = next;
  if (tool === "hand") penCursor.style.display = "none";
  if (!panning) overlay.style.cursor = restCursor();
  for (const b of document.querySelectorAll(".tb[data-tool]"))
    b.setAttribute("aria-pressed", String(b.dataset.tool === next));
  updateCursorSize();
}
/** Con trỏ khi không kéo: bàn tay với công cụ Hand hoặc khi giữ Space. */
function restCursor() {
  return spaceDown || tool === "hand" ? "grab" : "";
}
function setColor(c) {
  color = c;
  for (const s of document.querySelectorAll(".swatch")) s.setAttribute("aria-pressed", String(s.dataset.color === c));
  for (const d of document.querySelectorAll(".size i")) d.style.background = c;
  updateStyleButton();
  updateCursorSize();
}
function setWidth(w) {
  width = Math.min(MAX_WIDTH, Math.max(1, w));
  for (const z of document.querySelectorAll(".size")) z.setAttribute("aria-pressed", String(+z.dataset.size === width));
  updateStyleButton();
  updateCursorSize();
}
function updateStyleButton() {
  const d = Math.min(22, Math.max(6, 2 + width * 2));
  const dot = $("styleDot");
  dot.style.width = dot.style.height = d + "px";
  dot.style.background = color;
  const name = t(COLORS.find((c) => c[1] === color)[0]);
  const label = t("styleAria", name, width);
  $("styleBtn").setAttribute("aria-label", label);
  $("styleBtn").title = label;
}
function updateUndoButtons() {
  $("undo").disabled = !engine.canUndo;
  $("redo").disabled = !engine.canRedo;
}
function buildStyleFlyout() {
  const sw = $("swatches");
  sw.textContent = "";
  for (const [key, hex] of COLORS) {
    const b = document.createElement("button");
    b.type = "button";
    b.className = "swatch";
    b.dataset.color = hex;
    b.setAttribute("aria-label", t(key));
    b.innerHTML = `<span style="background:${hex}"><svg class="ic sm"><use href="#i-check"/></svg></span>`;
    b.addEventListener("click", () => { setColor(hex); if (tool === "eraser" || tool === "hand") setTool("pen"); closePopups(); });
    sw.appendChild(b);
  }
  const sz = $("sizes");
  sz.textContent = "";
  for (const pt of SIZES) {
    const b = document.createElement("button");
    b.type = "button";
    b.className = "size";
    b.dataset.size = pt;
    b.setAttribute("aria-label", t("sizeN", pt));
    const d = 2 + pt * 2;
    b.innerHTML = `<i style="width:${d}px;height:${d}px"></i><small>${pt} pt</small>`;
    b.addEventListener("click", () => { setWidth(pt); if (tool === "hand") setTool("pen"); closePopups(); });
    sz.appendChild(b);
  }
  setColor(color);
  setWidth(width);
}

// ---------------- Flyout / menu ----------------
function togglePopup(which) {
  const fly = $("styleFlyout"), menu = $("moreMenu");
  const openFly = which === "style" && fly.hidden;
  const openMenu = which === "more" && menu.hidden;
  fly.hidden = !openFly;
  menu.hidden = !openMenu;
  $("styleBtn").setAttribute("aria-expanded", String(openFly));
  $("moreBtn").setAttribute("aria-expanded", String(openMenu));
  if (openFly) fly.querySelector('.swatch[aria-pressed="true"]')?.focus();
  if (openMenu) menu.querySelector("button")?.focus();
  wakeToolbar();
}
function closePopups() {
  if ($("styleFlyout").hidden && $("moreMenu").hidden) return;
  togglePopup(null);
}
document.addEventListener("pointerdown", (ev) => {
  if (!ev.target.closest(".flyout, .menu, #styleBtn, #moreBtn")) closePopups();
});
// Menu: ↑↓ di chuyển giữa các mục.
$("moreMenu").addEventListener("keydown", (ev) => {
  if (ev.key !== "ArrowDown" && ev.key !== "ArrowUp") return;
  ev.preventDefault();
  const items = [...$("moreMenu").querySelectorAll("button")];
  const i = items.indexOf(document.activeElement);
  items[(i + (ev.key === "ArrowDown" ? 1 : items.length - 1)) % items.length].focus();
});

const AI = { "ai-r": "aiRecognize", "ai-s": "aiSolve", "ai-k": "ai3d" };
function runAction(act) {
  closePopups();
  if (AI[act]) return toast(t("toastAi", t(AI[act])), "", 3000);
  ({
    boards: toggleSidebar,
    new: () => newBoard().catch(failed),
    export: exportPng,
    delete: () => openSidebar(boardId),
    help: openHelp,
    present: togglePresent,
  })[act]?.();
}
$("moreMenu").addEventListener("click", (ev) => {
  const b = ev.target.closest("button[data-act]");
  if (b) runAction(b.dataset.act);
});

// ---------------- Thanh công cụ tự mờ ----------------
const toolbar = $("toolbar");
let toolbarRect = null;
let idleTimer = 0;
function measureToolbar() { toolbarRect = toolbar.getBoundingClientRect(); }
function wakeToolbar() {
  toolbar.removeAttribute("data-idle");
  clearTimeout(idleTimer);
  idleTimer = setTimeout(() => {
    const popupOpen = !$("styleFlyout").hidden || !$("moreMenu").hidden;
    if (!popupOpen && !toolbar.contains(document.activeElement)) toolbar.setAttribute("data-idle", "");
    else wakeToolbar();
  }, IDLE_MS);
}
window.addEventListener("pointermove", (ev) => {
  const r = toolbarRect;
  if (!r) return;
  const dx = Math.max(r.left - ev.clientX, 0, ev.clientX - r.right);
  const dy = Math.max(r.top - ev.clientY, 0, ev.clientY - r.bottom);
  if (dx * dx + dy * dy <= WAKE_PX * WAKE_PX) wakeToolbar();
}, { passive: true });
toolbar.addEventListener("focusin", wakeToolbar);

// ---------------- Toast (tối đa 1, cái mới thay cái cũ) ----------------
let toastTimer = 0;
let toastKind = "";
function toast(msg, kind = "", ms = 4000, actionLabel, action) {
  const el = $("toast");
  clearTimeout(toastTimer);
  toastKind = kind;
  el.dataset.kind = kind;
  $("toastText").textContent = msg;
  const btn = $("toastAct");
  btn.hidden = !actionLabel;
  btn.textContent = actionLabel ?? "";
  btn.onclick = () => { hideToast(); action?.(); };
  el.hidden = false;
  if (ms) toastTimer = setTimeout(hideToast, ms); // ms = 0: ở lại tới khi xử lý (lỗi lưu)
}
function hideToast() {
  $("toast").hidden = true;
  toastKind = "";
}
const failed = () => toast(t("toastFailed"), "error", 5000);

// ---------------- Danh sách bảng (sidebar) ----------------
let boardsCache = [];
let activeIdx = -1; // mục đang chọn bằng phím
let editingId = null;
let confirmId = null;

async function openSidebar(confirmBoard = null) {
  $("sidebar").hidden = false;
  confirmId = confirmBoard;
  editingId = null;
  $("sbSearch").value = "";
  try {
    boardsCache = (await api("GET", "/boards")).boards;
  } catch {
    boardsCache = [];
    toast(t("toastOffline"), "error", 6000);
  }
  activeIdx = Math.max(0, boardsCache.findIndex((b) => b.id === boardId));
  renderBoardList();
  if (!confirmId) $("sbSearch").focus();
}
function closeSidebar() {
  $("sidebar").hidden = true;
  editingId = confirmId = null;
}
const toggleSidebar = () => ($("sidebar").hidden ? openSidebar() : closeSidebar());

function visibleBoards() {
  const q = $("sbSearch").value.trim().toLocaleLowerCase();
  return q ? boardsCache.filter((b) => b.name.toLocaleLowerCase().includes(q)) : boardsCache;
}

function groupOf(d) {
  const now = new Date();
  const startToday = new Date(now.getFullYear(), now.getMonth(), now.getDate());
  if (d >= startToday) return "today";
  if (d >= new Date(startToday - 6 * 864e5)) return "thisWeek";
  return "older";
}

function metaFor(b) {
  const d = new Date(b.updatedAt);
  const g = groupOf(d);
  const when = g === "today"
    ? d.toLocaleTimeString(getLang(), { hour: "2-digit", minute: "2-digit" })
    : g === "thisWeek"
      ? d.toLocaleDateString(getLang(), { weekday: "long" })
      : d.toLocaleDateString(getLang());
  const parts = [when, t("strokes", b.strokeCount)];
  if (b.id === boardId) parts.unshift(t("opened"));
  return parts.join(" · ");
}

function el(tag, cls, text) {
  const e = document.createElement(tag);
  if (cls) e.className = cls;
  if (text !== undefined) e.textContent = text;
  return e;
}
function iconBtn(cls, icon, label, onClick) {
  const b = el("button", cls);
  b.type = "button";
  b.setAttribute("aria-label", label);
  b.title = label;
  b.innerHTML = `<svg class="ic sm"><use href="#i-${icon}"/></svg>`;
  b.addEventListener("click", (e) => { e.stopPropagation(); onClick(); });
  return b;
}

function renderBoardList() {
  const list = $("boardList");
  list.textContent = "";
  const rows = visibleBoards();
  if (!boardsCache.length) {
    const box = el("div", "sb-empty");
    const cta = el("button", "btn primary", t("emptyCta"));
    cta.type = "button";
    cta.addEventListener("click", () => newBoard().catch(failed));
    box.append(el("b", "", t("emptyTitle")), el("span", "", t("emptyBody")), cta);
    list.appendChild(box);
    return;
  }
  if (!rows.length) {
    list.appendChild(el("div", "sb-empty", t("noMatch", $("sbSearch").value.trim())));
    return;
  }
  activeIdx = Math.min(Math.max(activeIdx, 0), rows.length - 1);
  let lastGroup = "";
  rows.forEach((b, i) => {
    const g = groupOf(new Date(b.updatedAt));
    if (g !== lastGroup) list.appendChild(el("div", "sb-group", t((lastGroup = g))));

    if (b.id === editingId) {
      const box = el("div", "sb-edit");
      const input = el("input", "rename-input");
      input.value = b.name;
      input.maxLength = 120;
      input.setAttribute("aria-label", t("boardName"));
      input.addEventListener("keydown", async (e) => {
        e.stopPropagation();
        if (e.key === "Escape") { editingId = null; renderBoardList(); }
        if (e.key === "Enter" && input.value.trim()) {
          try {
            await renameBoard(b.id, input.value);
            b.name = input.value.trim().slice(0, 120);
          } catch { failed(); }
          editingId = null;
          renderBoardList();
        }
      });
      box.append(input, el("span", "", t("renameHint")));
      list.appendChild(box);
      requestAnimationFrame(() => { input.focus(); input.select(); });
      return;
    }

    if (b.id === confirmId) {
      const box = el("div", "sb-confirm");
      box.setAttribute("role", "alertdialog");
      box.append(el("span", "", t("confirmDel", b.name)));
      const row = el("div");
      const cancel = el("button", "btn sm", t("cancel"));
      const ok = el("button", "btn sm danger", t("deleteBoard"));
      cancel.type = ok.type = "button";
      cancel.addEventListener("click", () => { confirmId = null; renderBoardList(); });
      ok.addEventListener("click", async () => {
        try {
          await deleteBoard(b.id, b.name);
          boardsCache = boardsCache.filter((x) => x.id !== b.id);
        } catch { failed(); }
        confirmId = null;
        if (!$("sidebar").hidden) renderBoardList();
      });
      box.addEventListener("keydown", (e) => { if (e.key === "Escape") { e.stopPropagation(); cancel.click(); } });
      row.append(cancel, ok);
      box.appendChild(row);
      list.appendChild(box);
      requestAnimationFrame(() => cancel.focus());
      return;
    }

    const item = el("div", "sb-item");
    item.setAttribute("role", "option");
    item.tabIndex = -1;
    if (b.id === boardId) item.setAttribute("aria-current", "true");
    if (i === activeIdx) { item.setAttribute("data-active", ""); item.setAttribute("aria-selected", "true"); }
    const text = el("div", "sb-text");
    text.append(el("div", "sb-name", b.name), el("div", "sb-meta", metaFor(b)));
    item.append(
      text,
      iconBtn("sb-act", "rename", t("rename"), () => { editingId = b.id; renderBoardList(); }),
      iconBtn("sb-act del", "trash", t("del"), () => { confirmId = b.id; renderBoardList(); }),
    );
    item.addEventListener("click", () => loadBoard(b.id).then(closeSidebar).catch(failed));
    list.appendChild(item);
  });
  list.querySelector("[data-active]")?.scrollIntoView({ block: "nearest" });
}

$("sbSearch").addEventListener("input", () => { activeIdx = 0; renderBoardList(); });
$("sidebar").addEventListener("keydown", (ev) => {
  if (editingId || confirmId) return;
  const rows = visibleBoards();
  const cur = rows[activeIdx];
  const inSearch = ev.target === $("sbSearch");
  switch (ev.key) {
    case "ArrowDown": case "ArrowUp":
      ev.preventDefault();
      activeIdx = (activeIdx + (ev.key === "ArrowDown" ? 1 : rows.length - 1)) % Math.max(rows.length, 1);
      renderBoardList();
      return;
    case "Enter":
      if (cur) { ev.preventDefault(); loadBoard(cur.id).then(closeSidebar).catch(failed); }
      return;
    case "F2":
      if (cur) { ev.preventDefault(); editingId = cur.id; renderBoardList(); }
      return;
    case "Delete":
      if (cur && !(inSearch && ev.target.value)) { ev.preventDefault(); confirmId = cur.id; renderBoardList(); }
      return;
    case "Escape":
      ev.preventDefault();
      ev.stopPropagation();
      closeSidebar();
  }
});

// ---------------- Bảng phím tắt ----------------
function buildHelp() {
  const K = (label, ...alts) => [label, alts];
  const groups = [
    ["gTools", [K("toolHand", "Q"), K("toolPen", "P"), K("toolHl", "H"), K("toolEraser", "E"), K("hColorSize", "M"), K("hSize", "[", "]")]],
    ["gView", [K("hPan", `Space+${t("kDrag")}`, t("kRmb")), K("hZoom", `Ctrl+${t("kScroll")}`), K("fit", "Shift+1"), K("reset", "Shift+0"), K("present", "F")]],
    ["gBoard", [K("newBoard", "Ctrl+N"), K("hSaveNow", "Ctrl+S"), K("exportPng", "Ctrl+E"), K("boardList", "Ctrl+B"), K("hRenameIn", "F2"), K("hDeleteIn", "Del")]],
    ["gHistory", [K("undo", "Ctrl+Z"), K("redo", "Ctrl+Y", "Ctrl+Shift+Z")]],
    ["aiSoon", [K("aiRecognize", "R"), K("aiSolve", "S"), K("ai3d", "K")], true],
    ["gSystem", [K("shortcuts", "F1", "?"), K("hCloseDlg", "Esc")]],
  ];
  const grid = $("helpGrid");
  grid.textContent = "";
  for (const [title, rows, muted] of groups) {
    const sec = el("section");
    sec.appendChild(el("h3", muted ? "muted" : "", t(title)));
    for (const [label, alts] of rows) {
      const row = el("div", "help-row");
      // Nhãn công cụ có dạng "Bút · P" → bỏ phần phím tắt.
      row.appendChild(el("span", "", t(label).split(" · ")[0].replace(/ \(.*\)$/, "")));
      const keys = el("span", "help-keys");
      alts.forEach((combo, i) => {
        if (i) keys.append(" / ");
        combo.split("+").forEach((k, j) => {
          if (j) keys.append("+");
          keys.appendChild(el("kbd", "", k));
        });
      });
      row.appendChild(keys);
      sec.appendChild(row);
    }
    grid.appendChild(sec);
  }
}
function openHelp() {
  closePopups();
  if (!$("helpModal").open) $("helpModal").showModal();
}
$("closeHelp").addEventListener("click", () => $("helpModal").close());
$("helpModal").addEventListener("click", (e) => { if (e.target === $("helpModal")) $("helpModal").close(); });

// ---------------- Trình chiếu ----------------
let hintTimer = 0;
function togglePresent() {
  const on = !document.body.classList.contains("presenting");
  document.body.classList.toggle("presenting", on);
  $("moreBtn").hidden = $("redo").hidden = on;
  $("exitPresent").hidden = !on;
  const hint = $("presentHint");
  hint.innerHTML = t("presentHint"); // chuỗi tĩnh trong i18n.js, không có dữ liệu người dùng
  hint.hidden = !on;
  clearTimeout(hintTimer);
  if (on) hintTimer = setTimeout(() => (hint.hidden = true), 4000);
  closePopups();
  closeSidebar();
  if (on) document.documentElement.requestFullscreen?.().catch(() => {});
  else if (document.fullscreenElement) document.exitFullscreen().catch(() => {});
}
// Thoát fullscreen bằng Esc của trình duyệt → thoát luôn trình chiếu.
document.addEventListener("fullscreenchange", () => {
  if (!document.fullscreenElement && document.body.classList.contains("presenting")) togglePresent();
});
$("exitPresent").addEventListener("click", togglePresent);

// ---------------- Bàn phím ----------------
function undo() { if (engine.undo()) { renderCommitted(); scheduleSave(); } }
function redo() { if (engine.redo()) { renderCommitted(); scheduleSave(); } }

window.addEventListener("keydown", (ev) => {
  if ($("helpModal").open) return; // <dialog> tự xử lý Esc
  const tag = ev.target.tagName;
  if (tag === "INPUT" || tag === "TEXTAREA") {
    if (!(ev.ctrlKey && ev.key.toLowerCase() === "b")) return;
  }
  const k = ev.key;

  // Space = kéo bảng (kể cả khi nút toolbar đang focus); trong sidebar/menu Space giữ nghĩa gốc.
  if (k === " " && !ev.target.closest?.("#sidebar, .menu, .flyout, .topbar")) {
    spaceDown = true;
    overlay.style.cursor = panning ? "grabbing" : "grab";
    ev.preventDefault();
    return;
  }
  if (ev.ctrlKey || ev.metaKey) {
    const handlers = {
      z: () => (ev.shiftKey ? redo() : undo()),
      y: redo,
      s: saveNow,
      n: () => newBoard().catch(failed),
      b: toggleSidebar,
      e: exportPng,
      "=": () => zoomAt(1.25), "+": () => zoomAt(1.25),
      "-": () => zoomAt(0.8),
    };
    const h = handlers[k.toLowerCase()];
    if (h) { ev.preventDefault(); h(); }
    return;
  }
  if (!$("sidebar").hidden && $("sidebar").contains(ev.target)) return; // sidebar tự xử lý phím
  if (ev.altKey) return;
  switch (k) {
    case "q": case "Q": setTool("hand"); break; // cùng phím với bản Windows
    case "p": case "P": setTool("pen"); break;
    case "h": case "H": setTool("highlighter"); break;
    case "e": case "E": setTool("eraser"); break;
    case "m": case "M": togglePopup("style"); break;
    case "[": setWidth(width - 1); break;
    case "]": setWidth(width + 1); break;
    case "f": case "F": togglePresent(); break;
    case "F1": case "?": ev.preventDefault(); openHelp(); break;
    case "r": case "R": runAction("ai-r"); break;
    case "s": case "S": runAction("ai-s"); break;
    case "k": case "K": runAction("ai-k"); break; // cùng phím với bản Windows
    case "!": viewFit(); break; // Shift+1 trên bàn phím US
    case ")": viewReset(); break; // Shift+0
    case "1": if (ev.shiftKey) viewFit(); break;
    case "0": if (ev.shiftKey) viewReset(); break;
    case "Escape":
      if (!$("styleFlyout").hidden || !$("moreMenu").hidden) closePopups();
      else if (!$("sidebar").hidden) closeSidebar();
      else if (document.body.classList.contains("presenting")) togglePresent();
      break;
  }
});
window.addEventListener("keyup", (ev) => {
  if (ev.key === " " && spaceDown) {
    ev.preventDefault(); // không để Space "bấm" nút toolbar đang focus
    spaceDown = false;
    if (!panning) overlay.style.cursor = restCursor();
  }
});

// ---------------- Wire-up ----------------
for (const b of document.querySelectorAll(".tb[data-tool]")) b.addEventListener("click", () => setTool(b.dataset.tool));
$("undo").addEventListener("click", undo);
$("redo").addEventListener("click", redo);
$("styleBtn").addEventListener("click", () => togglePopup("style"));
$("moreBtn").addEventListener("click", () => togglePopup("more"));
$("zoomIn").addEventListener("click", () => zoomAt(1.25));
$("zoomOut").addEventListener("click", () => zoomAt(0.8));
$("zoomFit").addEventListener("click", viewFit);
$("zoomReset").addEventListener("click", viewReset);
$("closeSidebar").addEventListener("click", closeSidebar);
$("sbNew").addEventListener("click", () => newBoard().catch(failed));
for (const b of document.querySelectorAll("[data-lang]")) b.addEventListener("click", () => applyLang(b.dataset.lang));

function applyLang(lang) {
  setLang(lang);
  for (const b of document.querySelectorAll("[data-lang]")) b.setAttribute("aria-pressed", String(b.dataset.lang === getLang()));
  setChip($("saveChip").dataset.state);
  buildStyleFlyout();
  buildHelp();
  if (!$("sidebar").hidden) renderBoardList();
  measureToolbar();
}

// ---------------- Boot ----------------
(async function boot() {
  applyLang(getLang());
  setTool("pen");
  resizeCanvases();
  wakeToolbar();
  try {
    const { boards } = await api("GET", "/boards");
    if (boards.length) await loadBoard(boards[0].id);
    else await newBoard();
  } catch {
    toast(t("toastOffline"), "error", 0);
  }
  document.addEventListener("visibilitychange", () => {
    if (document.hidden && dirty) saveNow();
  });
  // Lưu lần cuối khi đóng tab. shortcut: keepalive giới hạn body 64 KB — bảng lớn hơn dựa vào visibilitychange ở trên.
  window.addEventListener("beforeunload", () => {
    if (!dirty || !boardId) return;
    fetch(`${API}/boards/${boardId}`, {
      method: "PUT",
      keepalive: true,
      headers: { "content-type": "application/json" },
      body: JSON.stringify({ revision, name: boardName, strokes: engine.toJSON() }),
    }).catch(() => {});
  });
})();
