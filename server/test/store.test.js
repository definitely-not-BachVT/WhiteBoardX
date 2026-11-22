import test from "node:test";
import assert from "node:assert/strict";
import os from "node:os";
import path from "node:path";
import { BoardStore } from "../src/storage.js";
import { checkName, checkStroke, checkObject } from "../src/validate.js";

async function tmpStore() {
  const dir = os.tmpdir();
  const store = new BoardStore(path.join(dir, `wbx-test-${process.pid}-${Date.now()}`));
  await store.init();
  return store;
}

test("create + get", async () => {
  const store = await tmpStore();
  const doc = await store.create({ name: "Toán 11" });
  assert.equal(doc.name, "Toán 11");
  assert.equal(doc.revision, 1);
  const got = await store.get(doc.id);
  assert.deepEqual(got.strokes, []);
  assert.deepEqual(got.objects, []);
});

test("update bump revision, conflict → 409", async () => {
  const store = await tmpStore();
  const doc = await store.create({ name: "a" });
  const strokes = [{ id: "s1", tool: "pen", color: "#000000", width: 2, points: [[0, 0], [1, 1]] }];
  const next = await store.update(doc.id, 1, { strokes });
  assert.equal(next.revision, 2);
  await assert.rejects(() => store.update(doc.id, 1, { name: "b" }), (e) => e.status === 409);
});

test("list hides corrupted files, delete is idempotent-ish", async () => {
  const store = await tmpStore();
  const a = await store.create({ name: "a" });
  const b = await store.create({ name: "b" });
  const { promises: fs } = await import("node:fs");
  // Đổ file rác có id hợp lệ vào để test "corrupted".
  await fs.writeFile(path.join(store.dir, "00000000-0000-4000-8000-000000000000.json"), "{{{");
  const list = await store.list();
  assert.deepEqual(list.map((x) => x.id).sort(), [a.id, b.id].sort());
  assert.equal(await store.delete(a.id), true);
  assert.equal(await store.delete(a.id), false);
  assert.equal(await store.get(a.id), null);
});

test("invalid id rejected (no path traversal)", async () => {
  const store = await tmpStore();
  for (const bad of ["..", "x.json", "a/b", "../secret"]) {
    await assert.rejects(() => store.get(bad), (e) => /invalid board id/.test(e.message));
  }
});

test("validate: name/stroke/object", () => {
  assert.equal(checkName("Toán 12"), null);
  assert.ok(checkName(""));
  assert.ok(checkName("x".repeat(200)));

  const ok = checkStroke({ id: "s", tool: "pen", color: "#ff0000", width: 2, points: [[0, 0], [1, 1, 5, 0.8]] });
  assert.equal(ok, null);
  assert.ok(checkStroke({ id: "s", tool: "marker", color: "#ff0000", width: 2, points: [[0, 0]] })); // tool lạ
  assert.ok(checkStroke({ id: "s", tool: "pen", color: "red", width: 2, points: [[0, 0]] })); // màu không #
  assert.ok(checkStroke({ id: "s", tool: "pen", color: "#123", width: 500, points: [[0, 0]] })); // width > 200
  assert.ok(checkStroke({ id: "", tool: "pen", color: "#123456", width: 1, points: [[0, 0]] })); // id rỗng

  assert.equal(checkObject({ id: "o", type: "text", props: { x: 1 } }), null);
  assert.ok(checkObject({ id: "o", type: "text", props: [1] })); // props phải object
});
