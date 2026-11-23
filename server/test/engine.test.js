import test from "node:test";
import assert from "node:assert/strict";
import { rdp, snap, InkEngine, renderStroke, mergeStrokes } from "../public/engine/ink.js";

test("snap: line (wobbly)", () => {
  const line = [...Array(20)].map((_, i) => [i * 5, Math.sin(i) * 1.2]);
  assert.equal(snap(rdp(line)).type, "line");
});

test("snap: 2-point = line", () => {
  assert.equal(snap(rdp([[0, 0], [50, 100]])).type, "line");
});

test("snap: hand-drawn circle", () => {
  const C = [];
  const cx = 100, cy = 100, r = 40;
  for (let i = 0; i <= 24; i++) {
    const a = (i / 24) * Math.PI * 2;
    C.push([cx + r * Math.cos(a) + (i % 3) * 0.5, cy + r * Math.sin(a)]);
  }
  assert.equal(snap(rdp(C)).type, "circle");
});

test("snap: pure circle", () => {
  const P = [];
  for (let i = 0; i <= 20; i++) {
    const a = (i / 20) * Math.PI * 2;
    P.push([100 + 40 * Math.cos(a), 100 + 40 * Math.sin(a)]);
  }
  assert.equal(snap(P).type, "circle");
});

test("snap: ellipse", () => {
  const E = [];
  for (let i = 0; i <= 24; i++) {
    const a = (i / 24) * Math.PI * 2;
    E.push([50 + 60 * Math.cos(a), 50 + 30 * Math.sin(a) + (i % 4) * 0.5]);
  }
  assert.equal(snap(rdp(E)).type, "ellipse");
});

test("snap: rect", () => {
  const rect = [[10, 10], [110, 10], [110, 60], [10, 60], [10, 10]];
  assert.equal(snap(rdp(rect)).type, "rect");
});

test("snap: freehand stays free", () => {
  const free = [[0, 0], [20, 40], [80, 10], [40, 80], [90, 90], [5, 5]];
  assert.equal(snap(rdp(free)).type, "free");
});

test("rdp reduces wiggly stroke", () => {
  const wiggle = [...Array(60)].map((_, i) => [i * 3, Math.sin(i / 2) * 2]);
  assert.ok(rdp(wiggle).length < 60);
});

test("InkEngine: add/undo/redo + snap stored", () => {
  const eng = new InkEngine();
  eng.addStroke({ id: "a", tool: "pen", color: "#000000", width: 2, points: [[0, 0], [5, 5], [10, 10]] });
  assert.equal(eng.strokes.length, 1);
  assert.ok(eng.strokes[0].snapped === "line"); // straight line
  assert.equal(eng.canUndo, true);
  eng.undo();
  assert.equal(eng.strokes.length, 0);
  assert.equal(eng.canRedo, true);
  eng.redo();
  assert.equal(eng.strokes.length, 1);
  // toJSON/load roundtrip
  eng.load(eng.toJSON());
  assert.equal(eng.strokes.length, 1);
  assert.equal(eng.strokes[0].snapped, "line");
});

test("renderStroke: no throw on 1/2-pt strokes, correct composition", () => {
  const ops = [];
  const ctx = {
    save() { ops.push("save"); },
    restore() { ops.push("restore"); },
    beginPath() {}, closePath() {},
    moveTo() {}, lineTo() {}, quadraticCurveTo() {}, stroke() { ops.push("stroke"); },
    set lineCap(v) {}, get lineCap() { return ""; },
    set lineJoin(v) {}, get lineJoin() { return ""; },
    set globalAlpha(v) {}, get globalAlpha() { return 1; },
    set globalCompositeOperation(v) {}, get globalCompositeOperation() { return "source-over"; },
    set strokeStyle(v) {}, get strokeStyle() { return ""; },
    set lineWidth(v) { widths.push(v); }, get lineWidth() { return 0; },
  };
  const widths = [];
  renderStroke(ctx, { id: "x", tool: "pen", color: "#000", width: 2, points: [[0, 0]] });
  renderStroke(ctx, { id: "y", tool: "eraser", color: "#000", width: 2, points: [[0, 0], [5, 5]] });
  assert.deepEqual(ops, ["save", "stroke", "restore", "save", "stroke", "restore"]);
  // cỡ nét theo toạ độ board; zoom do transform của canvas lo (không nhân lần 2)
  assert.deepEqual(widths, [2, 5]);
});

test("mergeStrokes: server order, local-only appended, shared ids keep local object", () => {
  const a = { id: "a" }, b = { id: "b" }, c = { id: "c" };
  const localA = { id: "a", local: true };
  const out = mergeStrokes([a, b], [localA, c]);
  assert.deepEqual(out.map((s) => s.id), ["a", "b", "c"]);
  assert.equal(out[0], localA);
});
