import { promises as fs } from "node:fs";
import path from "node:path";
import { randomUUID } from "node:crypto";

/**
 * Storage cho board: mỗi board = 1 file JSON trong data/boards/<id>.json.
 * - Write atomic: ghi file .tmp rồi rename (không đọc được file nửa vời).
 * - Revision: mọi update bắt buộc khớp revision hiện tại (optimistic concurrency),
 *   tăng revision mỗi lần ghi. Hai tab/2 thiết bị cùng sửa → bên nào cũ ăn 409.
 * - I/O có deadline: mọi thao tác fs bị giới hạn thời gian.
 */
const TIMEOUT_MS = Number(process.env.WBX_IO_TIMEOUT_MS ?? 4000);

function withTimeout(promise, ms, label) {
  let t;
  const timeout = new Promise((_, rej) => {
    t = setTimeout(() => rej(new Error(`timeout after ${ms}ms: ${label}`)), ms);
  });
  return Promise.race([promise, timeout]).finally(() => clearTimeout(t));
}

export class BoardStore {
  /** @param {string} baseDir thư mục gốc (vd D:\TestZone\WhiteBoardX\server\data) */
  constructor(baseDir) {
    this.base = path.resolve(baseDir);
    this.dir = path.join(this.base, "boards");
  }

  async init() {
    await fs.mkdir(this.dir, { recursive: true });
  }

  /** Tên id do server sinh (không tin file name từ client) → chặn path traversal. */
  newId() {
    return randomUUID();
  }

  /** Path an toàn: chỉ chấp nhận id UUID do server sinh. */
  #file(id) {
    if (!/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/.test(id)) {
      const e = new Error("invalid board id");
      e.status = 400;
      throw e;
    }
    return path.join(this.dir, `${id}.json`);
  }

  async create(board) {
    const id = this.newId();
    const now = new Date().toISOString();
    const doc = {
      id,
      name: board.name,
      createdAt: now,
      updatedAt: now,
      revision: 1,
      meta: {},
      strokes: board.strokes ?? [],
      objects: board.objects ?? [],
    };
    await this.#write(id, doc);
    return doc;
  }

  async get(id) {
    try {
      const raw = await withTimeout(
        fs.readFile(this.#file(id), "utf8"),
        TIMEOUT_MS,
        "board.get"
      );
      return JSON.parse(raw);
    } catch (e) {
      if (e.code === "ENOENT") return null;
      if (e instanceof SyntaxError) {
        console.error(`[wbx] board ${id} corrupted, skipping in list`);
        return null;
      }
      throw e;
    }
  }

  async list() {
    let names;
    try {
      names = await withTimeout(fs.readdir(this.dir), TIMEOUT_MS, "board.list");
    } catch (e) {
      if (e.code === "ENOENT") return [];
      throw e;
    }
    const out = [];
    for (const n of names.sort()) {
      if (!n.endsWith(".json")) continue;
      const doc = await this.get(n.slice(0, -5));
      if (!doc) continue;
      out.push({
        id: doc.id,
        name: doc.name,
        updatedAt: doc.updatedAt,
        revision: doc.revision,
        strokeCount: doc.strokes.length,
      });
    }
    out.sort((a, b) => (a.updatedAt < b.updatedAt ? 1 : -1));
    return out;
  }

  /**
   * Update: so khớp revision (optimistic concurrency).
   * @returns {object} doc mới
   * @throws Error có .status (409 khi revision lệch, 404 khi không có board)
   */
  async update(id, baseRevision, patch) {
    const cur = await this.get(id);
    if (!cur) {
      const e = new Error("board not found");
      e.status = 404;
      throw e;
    }
    if (cur.revision !== baseRevision) {
      const e = new Error(`revision conflict: server ${cur.revision}, client ${baseRevision}`);
      e.status = 409;
      e.revision = cur.revision;
      throw e;
    }
    const next = {
      ...cur,
      name: patch.name !== undefined ? patch.name : cur.name,
      meta: patch.meta !== undefined ? patch.meta : cur.meta,
      strokes: patch.strokes !== undefined ? patch.strokes : cur.strokes,
      objects: patch.objects !== undefined ? patch.objects : cur.objects,
      revision: cur.revision + 1,
      updatedAt: new Date().toISOString(),
    };
    await this.#write(id, next);
    return next;
  }

  async delete(id) {
    try {
      await withTimeout(fs.unlink(this.#file(id)), TIMEOUT_MS, "board.delete");
      return true;
    } catch (e) {
      if (e.code === "ENOENT") return false;
      throw e;
    }
  }

  /** Ghi atomic: tmp + rename trong cùng thư mục. */
  async #write(id, doc) {
    const target = this.#file(id);
    const tmp = `${target}.${process.pid}.tmp`;
    await withTimeout(
      fs.writeFile(tmp, JSON.stringify(doc), "utf8"),
      TIMEOUT_MS,
      "board.write"
    );
    await withTimeout(fs.rename(tmp, target), TIMEOUT_MS, "board.rename");
  }
}
