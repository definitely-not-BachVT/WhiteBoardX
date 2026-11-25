"""Chuẩn hóa bộ mẫu viết tay thành processed/: ảnh đã cắt, manifest.tsv, excluded.tsv, review.html.

Dùng: python tools/hwr_bench/prepare.py [thư-mục-bộ-mẫu]   (mặc định data/user_samples)
Đầu vào (không bị sửa): ve_tay.zip, labels_review.tsv, labels.tsv, fixes.tsv.
"""
import collections
import csv
import hashlib
import html
import io
import re
import sys
import urllib.parse
import zipfile
import xml.etree.ElementTree as ET
from pathlib import Path, PurePosixPath

import numpy as np
from PIL import Image

from metric import parse

INK_LEVEL = 200      # kênh tối nhất dưới mức này là mực (tính cả mực đỏ, xanh)
# Chấm lạc: cụm <= STRAY_AREA pixel, nằm hẳn ngoài khung chữ VÀ cách mọi nét lớn hơn STRAY_GAP.
# Dấu chấm nhân/thập phân nằm trong khung chữ nên luôn được giữ.
STRAY_AREA = 30
STRAY_GAP = 30
MIN_PAD = 20
MAX_ENTRY = 20_000_000
NS = "{http://schemas.openxmlformats.org/spreadsheetml/2006/main}"
FIELDS = ["file", "label", "label_type", "source", "group", "split", "tags", "pen_color", "pen_size", "device"]


def read_zip(path):
    """{tên file: bytes}. Chỉ lấy tên cuối của đường dẫn nên zip không ghi được ra ngoài thư mục."""
    files = {}
    with zipfile.ZipFile(path) as z:
        for info in z.infolist():
            if info.is_dir():
                continue
            name = PurePosixPath(info.filename.replace("\\", "/")).name
            if not name.lower().endswith((".png", ".xlsx")):
                raise SystemExit(f"File lạ trong zip: {info.filename!r}")
            if name in files or info.file_size > MAX_ENTRY:
                raise SystemExit(f"Trùng tên hoặc quá lớn: {name!r}")
            files[name] = z.read(info)
    return files


def read_xlsx(data):
    """Các dòng của sheet đầu tiên, dạng dict theo dòng tiêu đề."""
    with zipfile.ZipFile(io.BytesIO(data)) as z:
        def xml(name):
            # File do người khác gửi: không nhận DTD (XXE, billion laughs), không nhận UTF-16.
            if z.getinfo(name).file_size > MAX_ENTRY:
                raise SystemExit(f"XML quá lớn: {name}")
            raw = z.read(name)
            if b"<!DOCTYPE" in raw or b"\0" in raw:
                raise SystemExit(f"XML không an toàn: {name}")
            return ET.fromstring(raw)

        shared = []
        if "xl/sharedStrings.xml" in z.namelist():
            shared = ["".join(t.text or "" for t in si.iter(NS + "t"))
                      for si in xml("xl/sharedStrings.xml").findall(NS + "si")]
        rows = []
        for row in xml("xl/worksheets/sheet1.xml").iter(NS + "row"):
            cells = {}
            for c in row.findall(NS + "c"):
                column = re.match("[A-Z]+", c.get("r")).group()
                value = c.findtext(NS + "v")
                if c.get("t") == "s":
                    value = shared[int(value)]
                elif c.get("t") == "inlineStr":
                    value = "".join(t.text or "" for t in c.iter(NS + "t"))
                cells[column] = value or ""
            rows.append(cells)
    header = rows[0]
    return [{name: r.get(col, "") for col, name in header.items()} for r in rows[1:]]


def read_tsv(path):
    with open(path, encoding="utf-8", newline="") as f:
        return list(csv.DictReader(f, delimiter="\t", quoting=csv.QUOTE_NONE))


def read_tsv_headerless(path):
    with open(path, encoding="utf-8") as f:
        return [dict(zip(("file", "latex"), line.rstrip("\n").split("\t", 1))) for line in f if line.strip()]


def write_tsv(path, fields, rows):
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write("\t".join(fields) + "\n")
        for row in rows:
            f.write("\t".join(re.sub(r"[\t\r\n]+", " ", str(row.get(k, ""))) for k in fields) + "\n")


def components(mask):
    """Các cụm pixel liền nhau (8 hướng)."""
    todo = set(zip(*(axis.tolist() for axis in np.nonzero(mask))))
    while todo:
        stack = [todo.pop()]
        comp = []
        while stack:
            y, x = stack.pop()
            comp.append((y, x))
            for dy in (-1, 0, 1):
                for dx in (-1, 0, 1):
                    n = (y + dy, x + dx)
                    if n in todo:
                        todo.remove(n)
                        stack.append(n)
        yield comp


def bounds(comp):
    ys, xs = zip(*comp)
    return min(xs), min(ys), max(xs), max(ys)


def crop_ink(im):
    """Ảnh RGB nền trắng, cắt sát nét kèm lề. Trả (ảnh, chạm mép?, số chấm lạc đã xóa)."""
    rgba = im.convert("RGBA")
    flat = Image.alpha_composite(Image.new("RGBA", rgba.size, "white"), rgba).convert("RGB")
    pixels = np.array(flat)
    comps = list(components(pixels.min(axis=2) < INK_LEVEL))
    if not comps:
        raise ValueError("ảnh trống")
    big = [c for c in comps if len(c) > STRAY_AREA] or comps
    boxes = [bounds(c) for c in big]
    left, top, right, bottom = bounds([p for c in big for p in c])
    kept, strays = [], 0
    for c in comps:
        x0, y0, x1, y1 = bounds(c)
        outside = x1 < left or x0 > right or y1 < top or y0 > bottom
        if (len(c) <= STRAY_AREA and outside
                and all(max(a - x1, x0 - b, t - y1, y0 - d) > STRAY_GAP for a, t, b, d in boxes)):
            ys, xs = zip(*c)
            pixels[list(ys), list(xs)] = 255
            strays += 1
        else:
            kept.extend(c)
    x0, y0, x1, y1 = bounds(kept)
    width, height = flat.size
    edge = x0 <= 1 or y0 <= 1 or x1 >= width - 2 or y1 >= height - 2
    # +2 pixel để giữ viền khử răng cưa nhạt hơn INK_LEVEL.
    cut = Image.fromarray(pixels).crop((max(x0 - 2, 0), max(y0 - 2, 0), min(x1 + 3, width), min(y1 + 3, height)))
    pad = max(MIN_PAD, cut.height // 10)
    out = Image.new("RGB", (cut.width + 2 * pad, cut.height + 2 * pad), "white")
    out.paste(cut, (pad, pad))
    return out, edge, strays


def selftest():
    """Hai "chữ" cách xa nhau, một dấu chấm ở giữa (phải giữ), một chấm ở góc (phải xóa)."""
    pixels = np.full((300, 600, 3), 255, np.uint8)
    for x0, y0, x1, y1 in ((200, 100, 241, 181), (400, 100, 441, 181), (318, 138, 322, 142), (2, 2, 5, 5)):
        pixels[y0:y1, x0:x1] = 0
    out, edge, strays = crop_ink(Image.fromarray(pixels))
    # khung chữ 241 x 81, cộng viền 2 pixel mỗi phía và lề 20 pixel mỗi phía
    assert (strays, edge, out.size) == (1, False, (285, 125)), (strays, edge, out.size)


def device_of(viewport):
    m = re.fullmatch(r"(\d+)x(\d+)", viewport)
    if not m:
        return ""
    w, h = map(int, m.groups())
    return "phone" if w < 700 and w < h else "desktop"


def main(root):
    sys.stdout.reconfigure(encoding="utf-8")  # console Windows mặc định cp1252
    selftest()
    files = read_zip(root / "ve_tay.zip")
    sheets = [n for n in files if n.endswith(".xlsx")]
    assert len(sheets) == 1, sheets
    rows = {r["file_name"]: r for r in read_xlsx(files.pop(sheets[0]))}
    latex = {r["file"]: r["latex"] for r in read_tsv_headerless(root / "labels.tsv")}
    old = {r["original_name"]: (latex[r["file"]], r["confidence"]) for r in read_tsv(root / "labels_review.tsv")}
    fixes = {r["file"]: r for r in read_tsv(root / "fixes.tsv")}
    unknown = (set(fixes) | set(old)) - set(files)
    assert not unknown, f"Nhãn trỏ tới ảnh không có trong zip: {sorted(unknown)}"

    out = root / "processed"
    (out / "images").mkdir(parents=True, exist_ok=True)
    for stale in (out / "images").glob("*.png"):
        stale.unlink()

    manifest, excluded, strays_total = [], [], 0
    for name in sorted(files):
        row = rows.get(name, {})
        tags = set()
        if name in old:
            label, confidence = old[name]
            label_type, source = "latex", "screenshot"
            if confidence == "thấp":
                tags.add("unsure")
        else:
            label, label_type = row.get("label", ""), "ascii"
            source = row.get("mode") or "screenshot"
        fix = fixes.get(name, {})
        if fix.get("label"):
            label, label_type = fix["label"], "latex"
        tags.update(t for t in (fix.get("tags") or "").split(",") if t)
        if "exclude" in tags or not label:
            excluded.append({"file": name, "reason": fix.get("note") or "thiếu nhãn"})
            continue
        image, edge, strays = crop_ink(Image.open(io.BytesIO(files[name])))
        strays_total += strays
        if edge:
            tags.add("edge")
        image.save(out / "images" / name)
        digest = hashlib.sha1(name.encode()).hexdigest()
        manifest.append({
            "file": name, "label": label, "label_type": label_type, "source": source,
            "group": "basic" if parse(label) else "advanced",
            "split": "dev" if int(digest[:8], 16) % 4 == 0 else "test",  # cố định theo tên file
            "tags": ",".join(sorted(tags)), "pen_color": row.get("pen_colors", ""),
            "pen_size": row.get("pen_size", ""), "device": device_of(row.get("client_viewport", "")),
        })

    assert len(manifest) + len(excluded) == len(files)
    excluded += [{"file": n, "reason": "có dòng nhãn nhưng thiếu ảnh"} for n in sorted(set(rows) - set(files))]
    write_tsv(out / "manifest.tsv", FIELDS, manifest)
    write_tsv(out / "excluded.tsv", ["file", "reason"], excluded)
    write_review(out / "review.html", manifest, fixes, rows)

    print(f"ảnh trong zip {len(files)} | dùng được {len(manifest)} | loại hoặc thiếu {len(excluded)}"
          f" | chấm lạc đã xóa {strays_total}")
    for key in ("group", "split", "label_type", "source", "device"):
        print(key, dict(collections.Counter(r[key] for r in manifest)))
    print("tags", dict(collections.Counter(t for r in manifest for t in r["tags"].split(",") if t)))


def write_review(path, manifest, fixes, rows):
    """Trang để người duyệt so từng nhãn sửa (và nhãn không chắc) với ảnh."""
    e = html.escape
    parts = ["<!doctype html><meta charset=utf-8><title>Duyệt nhãn</title><style>body{font:15px sans-serif;"
             "margin:16px}figure{margin:0 0 20px;border-bottom:1px solid #ccc;padding-bottom:12px}"
             "img{max-width:600px;max-height:260px;border:1px solid #ddd}code{font-size:17px}</style>"]
    shown = [r for r in manifest if r["file"] in fixes or "unsure" in r["tags"]]
    parts.append(f"<h1>{len(shown)} nhãn cần duyệt</h1><p>Sai thì sửa trong fixes.tsv rồi chạy lại prepare.py.</p>")
    for r in sorted(shown, key=lambda r: ("unsure" not in r["tags"], r["file"])):
        fix = fixes.get(r["file"], {})
        parts.append(
            f'<figure><img src="images/{urllib.parse.quote(r["file"])}" alt="{e(r["label"])}"><figcaption>'
            f'{e(r["file"])}<br>Nhãn mới: <code>{e(r["label"])}</code><br>'
            f'Nhãn cũ: <code>{e(rows.get(r["file"], {}).get("label", ""))}</code><br>'
            f'{e(r["tags"])} {e(fix.get("note") or "")}</figcaption></figure>')
    path.write_text("\n".join(parts), encoding="utf-8")


if __name__ == "__main__":
    default = Path(__file__).resolve().parents[2] / "data" / "user_samples"
    main(Path(sys.argv[1]) if len(sys.argv) > 1 else default)
