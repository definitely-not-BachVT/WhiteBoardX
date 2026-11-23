// Ink engine — module dùng chung (RESEARCH §5.1 "engine dùng chung").
// Pure JS, KHÔNG phụ thuộc DOM ngoài CanvasRenderingContext2D (chuẩn Web) →
// sau này đóng gói lại cho WinUI/TV app thật mà không viết lại logic.
//
// Chứa: RDP (simplification), snap/straighten (tính năng "thần"),
// command stack (undo/redo), và renderStroke (véc-tơ incremental).

// ------------------------------ Geometry ------------------------------

/** Điểm: [x, y] hoặc [x, y, t, p]. t = ms kể từ đầu stroke, p = pressure 0–1. */

function dist2(a, b) {
  const dx = a[0] - b[0];
  const dy = a[1] - b[1];
  return dx * dx + dy * dy;
}

/**
 * Ramer–Douglas–Peucker (đệ quy, O(n)): rút gọn chuỗi điểm, giữ các "góc".
 * eps (px) = khoảng cách cho phép. Trả về các điểm giữ lại (giữ nguyên [x,y,t,p]).
 */
export function rdp(points, eps = 1.5) {
  if (points.length < 3) return points.slice();
  const out = new Array(points.length).fill(0);
  rdpRecursive(points, eps, 0, points.length - 1, out);
  return points.filter((_, i) => out[i]);
}

// Đệ quy RDP (đủ sâu cho stroke vài nghìn điểm).
function rdpRecursive(points, eps, s, e, out) {
  const a = points[s];
  const b = points[e];
  const ax = a[0], ay = a[1], bx = b[0], by = b[1];
  const dx = bx - ax, dy = by - ay;
  const len2 = dx * dx + dy * dy;
  let maxD = 0, maxI = -1;
  const e2 = eps * eps;
  for (let i = s + 1; i < e; i++) {
    let d2;
    if (len2 === 0) d2 = dist2(points[i], a);
    else {
      let t = ((points[i][0] - ax) * dx + (points[i][1] - ay) * dy) / len2;
      t = t < 0 ? 0 : t > 1 ? 1 : t;
      const px = ax + t * dx, py = ay + t * dy;
      const ex = points[i][0] - px, ey = points[i][1] - py;
      d2 = ex * ex + ey * ey;
    }
    if (d2 > maxD) {
      maxD = d2;
      maxI = i;
    }
  }
  if (maxD > e2 && maxI !== -1) {
    out[maxI] = 1;
    rdpRecursive(points, eps, s, maxI, out);
    rdpRecursive(points, eps, maxI, e, out);
  }
  out[s] = 1;
  out[e] = 1;
}

// ------------------------------ Snap / Straighten ------------------------------

function bbox(points) {
  let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
  for (const p of points) {
    if (p[0] < x0) x0 = p[0];
    if (p[1] < y0) y0 = p[1];
    if (p[0] > x1) x1 = p[0];
    if (p[1] > y1) y1 = p[1];
  }
  return { x0, y0, x1, y1, w: x1 - x0, h: y1 - y0 };
}

/** Phù đường thẳng (least-squares) → độ "thẳng". */
function lineResidual(points) {
  const n = points.length;
  if (n < 2) return 0;
  let sx = 0, sy = 0, sxx = 0, syy = 0, sxy = 0;
  for (const [x, y] of points) {
    sx += x; sy += y; sxx += x * x; syy += y * y; sxy += x * y;
  }
  const denom = n * sxx - sx * sx;
  const m = denom !== 0 ? (n * sxy - sx * sy) / denom : 0;
  const b = (sy - m * sx) / n;
  let maxR = 0;
  for (const [x, y] of points) {
    const r = Math.abs(y - (m * x + b));
    if (r > maxR) maxR = r;
  }
  return maxR;
}

/**
 * Phù vòng tròn (Kåsa least-squares), ổn định nhờ dịch dữ liệu về tâm (centroid).
 * Mô hình: min Σ (x²+y² − a·x − b·y − c)². Trong toạ độ đã dịch (xo, yo):
 *   (x−cx)²+(y−cy)² = R²  →  cx = ox+a/2, cy = oy+b/2, R² = (a/2)²+(b/2)²+c
 * @returns {{cx,cy,r,residual}|null}
 */
function circleFit(points) {
  const n = points.length;
  if (n < 3) return null;
  let ox = 0, oy = 0;
  for (const [x, y] of points) { ox += x; oy += y; }
  ox /= n; oy /= n;
  let sxx = 0, syy = 0, sxy = 0;
  let sxr = 0, syr = 0, sr = 0;
  for (const [px, py] of points) {
    const x = px - ox, y = py - oy;
    const r2 = x * x + y * y;
    sxx += x * x; syy += y * y; sxy += x * y;
    sxr += x * r2; syr += y * r2; sr += r2;
  }
  // Vì (x, y) đã dịch về centroid → Σx = Σy = 0, hệ 3×3 phân ly:
  //   a'·Sxx + b'·Sxy = sxr ;  a'·Sxy + b'·Syy = syr ;  c'·n = sr
  const M = [
    [sxx, sxy, 0],
    [sxy, syy, 0],
    [0, 0, n],
  ];
  const v = [sxr, syr, sr];
  const sol = solve3(M, v);
  if (!sol) return null;
  const a = sol[0], b = sol[1], c = sol[2];
  const cx = ox + a / 2;
  const cy = oy + b / 2;
  const r2 = (a * a) / 4 + (b * b) / 4 + c;
  if (!(r2 > 0)) return null;
  const r = Math.sqrt(r2);
  let maxR = 0;
  for (const [px, py] of points) {
    const d = Math.abs(Math.hypot(px - cx, py - cy) - r);
    if (d > maxR) maxR = d;
  }
  return { cx, cy, r, residual: maxR };
}

function solve3(M, v) {
  // Cramer
  const det = (m) =>
    m[0][0] * (m[1][1] * m[2][2] - m[1][2] * m[2][1]) -
    m[0][1] * (m[1][0] * m[2][2] - m[1][2] * m[2][0]) +
    m[0][2] * (m[1][0] * m[2][1] - m[1][1] * m[2][0]);
  const D = det(M);
  if (Math.abs(D) < 1e-9) return null;
  const out = [];
  for (let i = 0; i < 3; i++) {
    const Mi = M.map((row) => row.slice());
    for (let r = 0; r < 3; r++) Mi[r][i] = v[r];
    out.push(det(Mi) / D);
  }
  return out;
}

function circleArcPoints(cx, cy, r, points) {
  // Lấy góc từ điểm đầu/cuối theo chiều vẽ, tạo arc mượt.
  const a0 = Math.atan2(points[0][1] - cy, points[0][0] - cx);
  const a1 = Math.atan2(points[points.length - 1][1] - cy, points[points.length - 1][0] - cx);
  return arcPoints(cx, cy, r, a0, a1, points);
}

function arcPoints(cx, cy, r, a0, a1, points) {
  let delta = a1 - a0;
  // Nếu stroke gần kín (góc đi > π), dùng hướng thực (cộng/thiếu 2π theo chiều).
  const closedness = dist2(points[0], points[points.length - 1]);
  if (closedness > 4) {
    // không gần kín: giữ delta như tính (có thể <π), nhưng điều chỉnh nếu ngược hướng
    if (delta > Math.PI) delta -= 2 * Math.PI;
    else if (delta < -Math.PI) delta += 2 * Math.PI;
  }
  const steps = Math.max(16, Math.round(Math.abs(delta) / 0.1));
  const out = [];
  for (let i = 0; i <= steps; i++) {
    const a = a0 + delta * (i / steps);
    out.push([cx + r * Math.cos(a), cy + r * Math.sin(a)]);
  }
  return out;
}

/**
 * Snap: nhận stroke thô (đã RDP), trả về {type, points, source} —
 * type: "free" | "line" | "circle" | "ellipse" | "rect"
 * "points" là hình chuẩn thay thế (nếu type != free).
 * Ngưỡng so với kích thước bounding box → tự quy theo stroke lớn/nhỏ.
 */
export function snap(points, opts = {}) {
  if (!points || points.length < 2) return { type: "free", points };
  // 2 điểm = đường thẳng theo định nghĩa (RDP co nét thẳng về 2 đầu).
  if (points.length === 2)
    return { type: "line", points: [points[0].slice(), points[1].slice()], source: "line" };
  const { x0, y0, x1, y1, w, h } = bbox(points);
  const diag = Math.hypot(w, h) || 1;
  const tol = opts.tol ?? diag * 0.02; // ~2% kích thước stroke
  const closed = dist2(points[0], points[points.length - 1]) < (tol * 3) ** 2;

  // 1) Đường thẳng (stroke hở hoặc nét cong gần thẳng)
  if (!closed) {
    const lr = lineResidual(points);
    if (lr < tol) {
      const a = points[0];
      const b = points[points.length - 1];
      const steps = 4;
      const out = [];
      for (let i = 0; i <= steps; i++)
        out.push([a[0] + ((b[0] - a[0]) * i) / steps, a[1] + ((b[1] - a[1]) * i) / steps]);
      return { type: "line", points: out, source: "line" };
    }
  }

  // 2) Vòng tròn / elip (stroke kín)
  if (closed) {
    const cf = circleFit(points);
    // "Tròn" khi: khớp vòng tròn khá (residual < 6% đường kính) VÀ gần vuông (w≈h).
    const aspect = Math.abs(w - h) / Math.max(w, h);
    if (cf && cf.residual < Math.max(tol, cf.r * 0.06) && aspect < 0.12) {
      return { type: "circle", points: circleArcPoints(cf.cx, cf.cy, cf.r, points), source: "circle" };
    }
    // elip: khớp theo trục bounding box
    if (w > 4 && h > 4 && aspect >= 0.12) {
      const ex = w / 2, ey = h / 2;
      const cx = x0 + ex, cy = y0 + ey;
      // kiểm tra các điểm nằm gần elip (dải ±22% cho nét vẽ tay)
      let bad = 0;
      for (const [x, y] of points) {
        const nx = (x - cx) / ex;
        const ny = (y - cy) / ey;
        const v = nx * nx + ny * ny;
        if (Math.abs(v - 1) > 0.22) bad++;
      }
      if (bad < points.length * 0.15) {
        const steps = 32;
        const out = [];
        for (let i = 0; i <= steps; i++) {
          const a = (i / steps) * Math.PI * 2;
          out.push([cx + ex * Math.cos(a), cy + ey * Math.sin(a)]);
        }
        return { type: "ellipse", points: out, source: "ellipse" };
      }
    }
  }

  // 3) Hình chữ nhật (stroke kín, 4 cạnh gần thẳng, góc ~90°)
  if (closed) {
    const rr = rectFit(points, tol);
    if (rr) return rr;
  }

  return { type: "free", points };
}

function rectFit(points, tol) {
  // Tìm 4 góc: điểm có hướng đổi mạnh nhất. Đơn giản hoá: dùng bounding box
  // và kiểm tra 4 "góc" (x0y0,x1y0,x1y1,x0y1) có điểm stroke nằm gần chúng.
  const { x0, y0, x1, y1, w, h } = bbox(points);
  const corners = [
    [x0, y0],
    [x1, y0],
    [x1, y1],
    [x0, y1],
  ];
  for (const c of corners) {
    let minD = Infinity;
    for (const p of points) {
      const d = Math.hypot(p[0] - c[0], p[1] - c[1]);
      if (d < minD) minD = d;
    }
    if (minD > tol) return null; // thiếu một góc → không phải rect
  }
  const out = [corners[0], corners[1], corners[2], corners[3], corners[0]];
  return { type: "rect", points: out, source: "rect" };
}

// ------------------------------ Rendering ------------------------------

/**
 * Vẽ 1 stroke lên ctx (đã được transform theo view). Véc-tơ, line-cap round.
 * Eraser dùng composite destination-out (tẩy theo pixel nhưng undo được vì stroke lưu nguyên).
 */
export function renderStroke(ctx, stroke, view) {
  const pts = stroke.points;
  if (pts.length === 0) return;
  const w = stroke.width * (stroke.tool === "highlighter" ? 4 : 1) * (view.scale ?? 1);
  ctx.save();
  ctx.lineCap = "round";
  ctx.lineJoin = "round";
  ctx.globalAlpha = stroke.tool === "highlighter" ? 0.35 : 1;
  if (stroke.tool === "eraser") {
    ctx.globalCompositeOperation = "destination-out";
    ctx.strokeStyle = "#000";
    ctx.lineWidth = w * 2.5;
  } else {
    ctx.globalCompositeOperation = "source-over";
    ctx.strokeStyle = stroke.color;
    ctx.lineWidth = w;
  }
  ctx.beginPath();
  ctx.moveTo(pts[0][0], pts[0][1]);
  if (pts.length === 1) {
    ctx.lineTo(pts[0][0] + 0.1, pts[0][1]);
  } else {
    // quadratic mid-point smoothing (Catmull-Rom-ish) cho nét mượt
    for (let i = 1; i < pts.length - 1; i++) {
      const mx = (pts[i][0] + pts[i + 1][0]) / 2;
      const my = (pts[i][1] + pts[i + 1][1]) / 2;
      ctx.quadraticCurveTo(pts[i][0], pts[i][1], mx, my);
    }
    ctx.lineTo(pts[pts.length - 1][0], pts[pts.length - 1][1]);
  }
  ctx.stroke();
  ctx.restore();
}

// ------------------------------ Merge (409) ------------------------------

/**
 * Gộp nét khi server báo 409: giữ thứ tự của bản server (thứ tự quan trọng với tẩy),
 * nét trùng id dùng object local (giữ tham chiếu cho undo), nét chỉ có ở local nối vào cuối.
 * shortcut: union theo id nên nét đã hoàn tác ở tab kia sẽ hiện lại; đổi sang op-log khi có sync nhiều thiết bị (P1).
 */
export function mergeStrokes(remote, local) {
  const byId = new Map(local.map((s) => [s.id, s]));
  const out = remote.map((s) => byId.get(s.id) ?? s);
  const seen = new Set(remote.map((s) => s.id));
  for (const s of local) if (!seen.has(s.id)) out.push(s);
  return out;
}

// ------------------------------ Command stack ------------------------------

export class InkEngine {
  constructor() {
    this.strokes = []; // hiện tại
    this.undoStack = []; // {op, payload}
    this.redoStack = [];
    this.snap = true; // bật straighten mặc định
  }

  /** Thêm stroke (đã validate bên ngoài). Trả về stroke (có thể đã snap). */
  addStroke(stroke) {
    const raw = { ...stroke, points: stroke.points.map((p) => p.slice()) };
    let geo = raw;
    if (this.snap && raw.tool !== "eraser") {
      const simplified = rdp(raw.points, 1.5);
      const s = snap(simplified);
      if (s.type !== "free") {
        geo = { ...raw, points: s.points, snapped: s.type };
      } else {
        geo = { ...raw, points: simplified };
      }
    } else if (raw.tool === "eraser") {
      // eraser giữ nguyên để undo
    }
    this.strokes.push(geo);
    this.undoStack.push({ op: "add", stroke: geo });
    this.redoStack.length = 0;
    return geo;
  }

  removeLast() {
    if (!this.strokes.length) return null;
    const s = this.strokes.pop();
    this.undoStack.push({ op: "remove", stroke: s, index: this.strokes.length });
    this.redoStack.length = 0;
    return s;
  }

  undo() {
    const c = this.undoStack.pop();
    if (!c) return false;
    if (c.op === "add") {
      const i = this.strokes.indexOf(c.stroke);
      if (i >= 0) this.strokes.splice(i, 1);
    } else if (c.op === "remove") {
      this.strokes.splice(c.index, 0, c.stroke);
    }
    this.redoStack.push(c);
    return true;
  }

  redo() {
    const c = this.redoStack.pop();
    if (!c) return false;
    if (c.op === "add") this.strokes.push(c.stroke);
    else if (c.op === "remove") {
      const i = this.strokes.indexOf(c.stroke);
      if (i >= 0) this.strokes.splice(i, 1);
    }
    this.undoStack.push(c);
    return true;
  }

  get canUndo() {
    return this.undoStack.length > 0;
  }
  get canRedo() {
    return this.redoStack.length > 0;
  }

  /** Dọn stack (khi tạo board mới). */
  clear() {
    this.strokes = [];
    this.undoStack = [];
    this.redoStack = [];
  }

  toJSON() {
    return this.strokes.map((s) => ({
      id: s.id,
      tool: s.tool,
      color: s.color,
      width: s.width,
      points: s.points,
      ...(s.snapped ? { snapped: s.snapped } : {}),
    }));
  }

  /** Nạp từ JSON (khi mở board). */
  load(strokes) {
    this.clear();
    for (const s of strokes) this.strokes.push({ ...s, points: (s.points ?? []).map((p) => p.slice()) });
  }
}
