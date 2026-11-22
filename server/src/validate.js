// Validate input ở biên (boundary) — allowlist những gì được phép, không blocklist.
// Sau module này, code khác chỉ làm việc với data đã có shape đúng.

export const LIMITS = {
  nameMax: 120,
  strokesPerBoard: 5000,
  objectsPerBoard: 500,
  pointsPerStroke: 4000,
  idMax: 64,
  propsBytes: 32 * 1024,
  strokeWidth: [0.5, 200],
};

const COLOR = /^#[0-9a-f]{6}$/i;
const TOOLS = new Set(["pen", "eraser", "highlighter"]);

const finite = (v) => typeof v === "number" && Number.isFinite(v);

/** @returns {string|null} thông báo lỗi, hoặc null nếu hợp lệ. */
export function checkName(name) {
  if (typeof name !== "string") return "name must be a string";
  if (name.length === 0) return "name must not be empty";
  if (name.length > LIMITS.nameMax) return `name too long (max ${LIMITS.nameMax})`;
  return null;
}

/**
 * Stroke véc-tơ: { id, tool, color, width, points: [[x,y](,t,p), ...] }
 * Điểm [x,y] hoặc [x,y,t,p]: t = ms từ start, p = pressure 0–1 (tuỳ chọn).
 */
export function checkStroke(s) {
  if (typeof s !== "object" || s === null) return "stroke must be an object";
  if (typeof s.id !== "string" || s.id.length === 0 || s.id.length > LIMITS.idMax)
    return "stroke.id: string 1–64";
  if (!TOOLS.has(s.tool)) return "stroke.tool: pen | eraser | highlighter";
  if (typeof s.color !== "string" || !COLOR.test(s.color)) return "stroke.color: #rrggbb";
  if (!finite(s.width) || s.width < LIMITS.strokeWidth[0] || s.width > LIMITS.strokeWidth[1])
    return `stroke.width: ${LIMITS.strokeWidth[0]}–${LIMITS.strokeWidth[1]}`;
  if (!Array.isArray(s.points) || s.points.length === 0 || s.points.length > LIMITS.pointsPerStroke)
    return `stroke.points: 1–${LIMITS.pointsPerStroke} điểm`;
  for (const p of s.points) {
    if (!Array.isArray(p) || p.length < 2 || p.length > 4)
      return "stroke point: phải là [x,y] hoặc [x,y,t,p]";
    for (const n of p) if (!finite(n)) return "stroke point: toạ độ phải là số hữu hạn";
  }
  return null;
}

/** Object trên board (dự phòng cho hình chuẩn, text, 3D sau này). */
export function checkObject(o) {
  if (typeof o !== "object" || o === null) return "object must be an object";
  if (typeof o.id !== "string" || o.id.length === 0 || o.id.length > LIMITS.idMax)
    return "object.id: string 1–64";
  if (typeof o.type !== "string" || o.type.length === 0 || o.type.length > 50)
    return "object.type: string 1–50";
  if (typeof o.props !== "object" || o.props === null || Array.isArray(o.props))
    return "object.props: phải là plain object";
  if (JSON.stringify(o.props).length > LIMITS.propsBytes)
    return `object.props quá lớn (max ${LIMITS.propsBytes} bytes)`;
  return null;
}
