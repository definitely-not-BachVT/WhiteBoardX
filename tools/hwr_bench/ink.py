"""Đo nhận diện trên nét viết trong app: chép các công thức của ink_samples.tsv lên một bảng, rồi

  python ink.py BANG.json [--labels ink_samples.tsv] [--only 1-20] [--draw]
BANG.json nằm trong Documents\\WhiteBoardX\\boards. Mỗi công thức cách nhau một khoảng trống, đúng thứ tự từ trên xuống.
Chỉ in lỗi của các dòng "sửa"; dòng "giữ riêng" chỉ in tổng số đúng, để con số cuối không bị chỉnh theo mẫu.
Không có tham số: tự kiểm tra. Ảnh từng công thức và kết quả ghi vào data/ink/<tên bảng>/ (không vào git). --draw: chỉ tách và dựng ảnh.
"""
import argparse
import json
import re
import sys
import time
from pathlib import Path

from PIL import Image, ImageDraw

from metric import compare, parse
from normalize import choices, fix, for_compute
from prepare import read_tsv, write_tsv

DATA = Path(__file__).resolve().parents[2] / "data" / "ink"
SMOOTH = 3  # vẽ to hơn rồi thu lại cho mép nét mượt như Win2D
_CASES = re.compile(r"\\begin\{cases\}(.*)\\end\{cases\}", re.S)


# ---------- nét viết -> ảnh, theo MainWindow.Recognize và DrawStrokeCore ----------

def strokes_of(board):
    pages = [board["Strokes"], *(p.get("Strokes") or [] for p in board.get("Pages") or [])]
    return [[s for s in page if s["Tool"] == "Pen" and s["Points"]] for page in pages]


def bounds(strokes):
    xs, ys = zip(*((p[0], p[1]) for s in strokes for p in s["Points"]))
    return min(xs), min(ys), max(xs), max(ys)


def split(strokes, count):
    """Cắt ở `count` - 1 khe dọc rộng nhất. Trả (các nhóm từ trên xuống, khe lớn nhất trong nhóm, khe nhỏ nhất giữa hai nhóm)."""
    strokes = sorted(strokes, key=lambda s: bounds([s])[1])
    gaps, bottom = [], bounds(strokes[:1])[3]
    for i, s in enumerate(strokes[1:], 1):
        _, top, _, low = bounds([s])
        gaps.append((top - bottom, i))
        bottom = max(bottom, low)
    gaps.sort(reverse=True)
    cuts = [0, *sorted(i for _, i in gaps[:count - 1]), len(strokes)]
    inside, between = (gaps[k][0] if 0 <= k < len(gaps) else 0 for k in (count - 1, count - 2))
    return [strokes[i:j] for i, j in zip(cuts, cuts[1:])], inside, between


def draw(strokes):
    widest = max(s["Width"] for s in strokes)
    x0, y0, x1, y1 = bounds(strokes)
    x0, y0, x1, y1 = x0 - widest / 2, y0 - widest / 2, x1 + widest / 2, y1 + widest / 2
    pad = 16 + widest / 2
    scale = min(2.0, 2048 / (max(x1 - x0, y1 - y0) + 2 * pad))
    k = scale * SMOOTH
    size = round((x1 - x0 + 2 * pad) * scale), round((y1 - y0 + 2 * pad) * scale)
    im = Image.new("RGB", (size[0] * SMOOTH, size[1] * SMOOTH), "white")
    pen = ImageDraw.Draw(im)
    for s in strokes:
        pts = [((p[0] - x0 + pad) * k, (p[1] - y0 + pad) * k, p[3]) for p in s["Points"]]
        pressed = len(pts) > 2 and any(abs(p[2] - pts[0][2]) > 0.05 for p in pts)  # InkTools.HasPressure
        start = pts[0]
        for i in range(len(pts)):
            c = pts[i]
            end = c if i in (0, len(pts) - 1) else tuple((a + b) / 2 for a, b in zip(c, pts[i + 1]))
            r = s["Width"] * k / 2 * (0.4 + 1.2 * min(1, max(0, c[2])) if pressed else 1)
            n = max(1, int(max(abs(end[0] - start[0]), abs(end[1] - start[1])) / max(1, r / 3)))
            for t in (j / n for j in range(n + 1)):
                x, y = ((1 - t) ** 2 * start[a] + 2 * t * (1 - t) * c[a] + t * t * end[a] for a in (0, 1))
                pen.ellipse((x - r, y - r, x + r, y + r), fill=s["Color"])
            start = end
    return im.resize(size, Image.LANCZOS)


# ---------- chấm ----------

def same(label, pred):
    """Như metric.compare, thêm hàm số và hệ phương trình; phân biệt ',' với '.' vì phím S tính theo chuỗi này."""
    pred = re.sub(r"^\\\[|\\\]$", "", for_compute(pred).strip())
    a, b = _CASES.fullmatch(label.strip()), _CASES.fullmatch(pred.strip())
    if a and b:
        a, b = (re.split(r"\\\\", m[1]) for m in (a, b))
        return len(a) == len(b) and all(map(same, a, b))
    tree = parse(label, funcs=True)
    return compare(label, pred) == "ok" or tree is not None and parse(pred, funcs=True) == tree


def selftest():
    def line(x, y, w=10, h=10):
        return {"Tool": "Pen", "Width": 2, "Color": "#000000", "Points": [[x, y, 0, 0.5], [x + w, y + h, 0, 0.5]]}
    # Hàng một có khe ngang rất rộng và một phân số; hàng hai viết trước.
    ink = [line(0, 100), line(0, 0), line(500, 2), line(200, 14), line(200, 26)]
    groups, inside, between = split(ink, 2)
    assert [len(g) for g in groups] == [4, 1] and inside < between, (groups, inside, between)
    assert draw(groups[0]).size == (2 * (510 + 2 + 34), 2 * (36 + 2 + 34))
    labels = [r["label"] for r in read_tsv(Path(__file__).with_name("ink_samples.tsv"))]
    for label in labels:
        assert same(label, rf"\[{label}\]"), label
        assert parse(label, funcs=True) or "cases" in label, label
    assert len({str(parse(x, funcs=True)) for x in labels if "cases" not in x}) == sum("cases" not in x for x in labels)
    assert same("2,5\\cdot 4", "2,5.4") and not same("2,5\\cdot 4", "2.5.4")
    pair = r"\begin{cases}x+y=5\\ x-y=1\end{cases}"
    assert same(pair, r"\{\begin{matrix}x+y=5\\ x-y=1\end{matrix}") and not same(pair, pair.replace("5", "6"))
    print("ink: OK")


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("board", type=Path)
    ap.add_argument("--labels", type=Path, default=Path(__file__).with_name("ink_samples.tsv"))
    ap.add_argument("--only", help="chỉ các dòng này của danh sách, vd 1-20")
    ap.add_argument("--draw", action="store_true")
    if len(sys.argv) == 1:
        return selftest()
    args = ap.parse_args()
    labels = read_tsv(args.labels)
    if args.only:
        a, _, b = args.only.partition("-")
        labels = labels[int(a) - 1:int(b or a)]
    pages = [p for p in strokes_of(json.loads(args.board.read_text(encoding="utf-8-sig"))) if p]
    if len(pages) != 1:
        sys.exit(f"Bảng có {len(pages)} trang có nét; hãy viết tất cả trên một trang.")
    groups, inside, between = split(pages[0], len(labels))
    if len(groups) != len(labels) or between <= 0:
        sys.exit(f"Không tách được {len(labels)} công thức: các dòng chồng lên nhau hoặc viết thiếu dòng.")
    print(f"{len(groups)} công thức; khe trong công thức tối đa {inside:.0f}, khe giữa công thức tối thiểu {between:.0f}")
    out = DATA / args.board.stem
    out.mkdir(parents=True, exist_ok=True)
    images = [draw(g) for g in groups]
    for i, im in enumerate(images, 1):
        im.save(out / f"{i:02}.png")
    if args.draw:
        return print("Ảnh ở", out)
    from service import load_model
    model, rows = load_model(), []
    for i, (r, im) in enumerate(zip(labels, images), 1):
        started = time.perf_counter()
        pred = fix(model(im)[0])
        ms = round((time.perf_counter() - started) * 1000)
        others = [c["latex"] for c in choices(pred, model.alternatives())]
        ok = same(r["label"], pred)
        rows.append({"n": i, "label": r["label"], "pred": pred, "others": " | ".join(others), "ok": int(ok),
                     "ok_tap": int(ok or any(same(r["label"], x) for x in others)), "ms": ms})
        if r.get("split") != "giữ riêng":
            verdict = "đúng" if ok else "CHẠM" if rows[-1]["ok_tap"] else "SAI "
            print(i, verdict, r["label"], " => ", pred, "" if ok else others, flush=True)
        write_tsv(out / "result.tsv", list(rows[0]), rows)
    for name in dict.fromkeys(r.get("split", "") for r in labels):
        part = [row for r, row in zip(labels, rows) if r.get("split", "") == name]
        print(f"{name or 'tất cả'}: đúng ngay {sum(x['ok'] for x in part)}/{len(part)}, "
              f"sau một chạm {sum(x['ok_tap'] for x in part)}/{len(part)}")


if __name__ == "__main__":
    main()
