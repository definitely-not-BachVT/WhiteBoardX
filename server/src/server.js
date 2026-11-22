import http from "node:http";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { BoardStore } from "./storage.js";
import { checkName, checkStroke, checkObject, LIMITS } from "./validate.js";

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const PORT = Number(process.env.WBX_PORT ?? 8377);
const HOST = process.env.WBX_HOST ?? "127.0.0.1"; // PC-local: không listen ra LAN

// Giới hạn body request — không cho client đổ hàng trăm MB vào.
const MAX_BODY = 5 * 1024 * 1024; // 5 MB

// Rate limit ghi (board lưu/trên board) — theo IP, trượt (sliding window).
const WRITE_BUDGET = Number(process.env.WBX_WRITE_BUDGET ?? 30); // lượt / cửa sổ
const WRITE_WINDOW_MS = Number(process.env.WBX_WRITE_WINDOW_MS ?? 60_000);
const writeHits = new Map(); // ip -> [timestamps]

function rateLimited(ip) {
  const now = Date.now();
  const arr = (writeHits.get(ip) ?? []).filter((t) => now - t < WRITE_WINDOW_MS);
  writeHits.set(ip, arr);
  return arr.length >= WRITE_BUDGET;
}
function recordWrite(ip) {
  const arr = writeHits.get(ip) ?? [];
  arr.push(Date.now());
  writeHits.set(ip, arr);
}
// Dọn map định kỳ (client cũ không còn hiện lại).
setInterval(() => {
  const cutoff = Date.now() - WRITE_WINDOW_MS * 2;
  for (const [ip, ts] of writeHits) {
    const keep = ts.filter((t) => t > cutoff);
    keep.length ? writeHits.set(ip, keep) : writeHits.delete(ip);
  }
}, 5 * 60_000).unref();

// Counter đơn giản (emit, không chỉ log) — xem /api/v1/metrics.
const metrics = new Map();
const bump = (k) => metrics.set(k, (metrics.get(k) ?? 0) + 1);

/** Body parser có trần kích thước. @returns {Promise<object>} (null nếu không có body) */
function readBody(req) {
  return new Promise((resolve, reject) => {
    let size = 0;
    const chunks = [];
    req.on("data", (c) => {
      size += c.length;
      if (size > MAX_BODY) {
        req.destroy();
        reject(Object.assign(new Error("body too large"), { status: 413 }));
        return;
      }
      chunks.push(c);
    });
    req.on("end", () => {
      if (!chunks.length) return resolve(null);
      try {
        resolve(JSON.parse(Buffer.concat(chunks).toString("utf8")));
      } catch {
        reject(Object.assign(new Error("invalid JSON"), { status: 400 }));
      }
    });
    req.on("error", reject);
  });
}

function sendJson(res, status, obj) {
  const body = JSON.stringify(obj);
  res.writeHead(status, {
    "Content-Type": "application/json; charset=utf-8",
    "Content-Length": Buffer.byteLength(body),
    "Cache-Control": "no-store",
  });
  res.end(body);
}

/** Lược board xuống dạng danh sách (không gửi strokes/objects đầy đủ). */
const summary = (b) => ({
  id: b.id,
  name: b.name,
  createdAt: b.createdAt,
  updatedAt: b.updatedAt,
  revision: b.revision,
  strokeCount: b.strokes.length,
  objectCount: b.objects.length,
});

function buildApp(store) {
  const routes = {}; // method + path -> handler
  const pubDir = path.join(ROOT, "public");
  const MIME = {
    ".html": "text/html; charset=utf-8",
    ".js": "text/javascript; charset=utf-8",
    ".css": "text/css; charset=utf-8",
    ".svg": "image/svg+xml",
    ".png": "image/png",
    ".ico": "image/x-icon",
  };

  /** Serve static từ public/ — resolve + kiểm tra containment (không traversal). */
  function serveStatic(reqPath, res) {
    const rel = reqPath === "/" ? "index.html" : reqPath.replace(/^\/+/, "");
    const target = path.resolve(pubDir, rel);
    if (target !== pubDir && !target.startsWith(pubDir + path.sep)) {
      return sendJson(res, 403, { error: "forbidden" });
    }
    import("node:fs/promises").then(async (fs) => {
      try {
        const data = await fs.readFile(target);
        res.writeHead(200, {
          "Content-Type": MIME[path.extname(target)] ?? "application/octet-stream",
          "Content-Length": data.length,
          "Cache-Control": "no-cache",
        });
        res.end(data);
      } catch {
        sendJson(res, 404, { error: "not found" });
      }
    });
  }

  routes["GET /api/v1/boards"] = async (_req, _body, res) => {
    const list = await store.list();
    bump("boards.listed");
    sendJson(res, 200, { boards: list });
  };

  routes["POST /api/v1/boards"] = async (req, body, res, ip) => {
    if (rateLimited(ip)) return sendJson(res, 429, { error: "too many writes, slow down" });
    recordWrite(ip);
    const name = body?.name ?? "Untitled";
    const err = checkName(name);
    if (err) return sendJson(res, 400, { error: err });
    const board = await store.create({ name });
    bump("boards.created");
    sendJson(res, 201, summary(board));
  };

  routes["GET /api/v1/boards/:id"] = async (_req, _body, res, params) => {
    const board = await store.get(params.id);
    if (!board) return sendJson(res, 404, { error: "board not found" });
    sendJson(res, 200, board); // full document (strokes + objects) — client cần render
  };

  routes["PUT /api/v1/boards/:id"] = async (req, body, res, params, ip) => {
    if (rateLimited(ip)) return sendJson(res, 429, { error: "too many writes, slow down" });
    recordWrite(ip);
    const id = params.id;

    // Chỉ chấp nhận những trường cho phép (allowlist) — không đổ nguyên body vào doc.
    const patch = {};
    if (body?.name !== undefined) {
      const err = checkName(body.name);
      if (err) return sendJson(res, 400, { error: err });
      patch.name = body.name;
    }
    if (body?.meta !== undefined) {
      if (typeof body.meta !== "object" || body.meta === null || Array.isArray(body.meta))
        return sendJson(res, 400, { error: "meta: must be a plain object" });
      patch.meta = body.meta;
    }
    if (body?.strokes !== undefined) {
      if (!Array.isArray(body.strokes)) return sendJson(res, 400, { error: "strokes: must be an array" });
      if (body.strokes.length > LIMITS.strokesPerBoard)
        return sendJson(res, 400, { error: `too many strokes (max ${LIMITS.strokesPerBoard})` });
      for (const s of body.strokes) {
        const err = checkStroke(s);
        if (err) return sendJson(res, 400, { error: err });
      }
      patch.strokes = body.strokes;
    }
    if (body?.objects !== undefined) {
      if (!Array.isArray(body.objects)) return sendJson(res, 400, { error: "objects: must be an array" });
      if (body.objects.length > LIMITS.objectsPerBoard)
        return sendJson(res, 400, { error: `too many objects (max ${LIMITS.objectsPerBoard})` });
      for (const o of body.objects) {
        const err = checkObject(o);
        if (err) return sendJson(res, 400, { error: err });
      }
      patch.objects = body.objects;
    }
    if (typeof body?.revision !== "number")
      return sendJson(res, 400, { error: "revision: required number (server revision khi tạo/lần đọc)" });

    try {
      const next = await store.update(id, body.revision, patch);
      bump("boards.updated");
      sendJson(res, 200, summary(next));
    } catch (e) {
      if (e.status === 409)
        return sendJson(res, 409, { error: "conflict", revision: e.revision, message: e.message });
      if (e.status === 404) return sendJson(res, 404, { error: "board not found" });
      throw e;
    }
  };

  routes["DELETE /api/v1/boards/:id"] = async (req, _body, res, params, ip) => {
    if (rateLimited(ip)) return sendJson(res, 429, { error: "too many writes, slow down" });
    recordWrite(ip);
    const ok = await store.delete(params.id);
    if (!ok) return sendJson(res, 404, { error: "board not found" });
    bump("boards.deleted");
    sendJson(res, 200, { deleted: true });
  };

  routes["GET /api/v1/health"] = async (_req, _body, res) => {
    sendJson(res, 200, { ok: true });
  };

  routes["GET /api/v1/metrics"] = async (_req, _body, res) => {
    sendJson(res, 200, Object.fromEntries(metrics));
  };

  const app = http.createServer(async (req, res) => {
    let ip = "unknown";
    req.socket.on("lookup", (_e, _a, _f, host) => (ip = host));

    const url = new URL(req.url, `http://${req.headers.host ?? "localhost"}`);
    // API: chỉ route /api/v1 — không leak đường dẫn phía sau.
    if (url.pathname === "/api/v1") {
      return sendJson(res, 200, { service: "whiteboardx", version: 1, endpoints: "see /api/v1/health" });
    }
    if (!url.pathname.startsWith("/api/v1/")) {
      // Không phải API → serve static (frontend).
      return serveStatic(url.pathname, res);
    }

    // Giải tham số :id (chỉ UUID — storage sẽ kiểm tra lại).
    let key, params = {};
    const m = url.pathname.match(/^\/api\/v1\/boards\/([^/]+)$/);
    if (m) {
      key = `${req.method} /api/v1/boards/:id`;
      params = { id: decodeURIComponent(m[1]) };
    } else {
      key = `${req.method} ${url.pathname}`;
    }

    const handler = routes[key];
    if (!handler) return sendJson(res, 404, { error: "not found" });

    try {
      const body = req.method === "GET" ? null : await readBody(req);
      await handler(req, body, res, params, ip);
    } catch (e) {
      bump("requests.failed");
      console.error(`[wbx] ${req.method} ${url.pathname}`, e.message);
      const status = e.status ?? 500;
      // Không gửi stack/đường dẫn nội bộ ra client — thông báo chung chung.
      sendJson(res, status, { error: status === 500 ? "internal error" : e.message });
    }
  });

  return app;
}

async function main() {
  const store = new BoardStore(path.join(ROOT, "data"));
  await store.init();
  const app = buildApp(store);
  app.listen(PORT, HOST, () => {
    console.log(`[wbx] WhiteBoardX backend at http://${HOST}:${PORT} (api: /api/v1)`);
  });
}

main().catch((e) => {
  console.error("[wbx] fatal:", e);
  process.exit(1);
});
