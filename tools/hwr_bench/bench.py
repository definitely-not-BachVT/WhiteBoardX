"""Đo model nhận diện công thức (ONNX, CPU) trên bộ mẫu đã chuẩn hóa.

  python bench.py run MODEL [--variant none] [--split dev|test|sample] [--threads N]
  python bench.py report [--split dev] [--norm]
Mỗi lần "run" là một tiến trình riêng nên đỉnh RAM là của đúng model đó.
"""
import argparse
import collections
import csv
import io
import itertools
import json
import sys
import time
from pathlib import Path

import numpy as np
import psutil
from PIL import Image, ImageFilter

from download import MODELS
from metric import cer, compare
from normalize import fix
from prepare import read_tsv, read_tsv_headerless, read_zip, write_tsv
from recognizer import Recognizer, flatten

DATA = Path(__file__).resolve().parents[2] / "data"
PROCESSED = DATA / "user_samples" / "processed"
STYLES = DATA / "user_samples" / "styles.tsv"  # kiểu viết phép toán của từng mẫu (gán tay)
RESULTS = PROCESSED / "results"


# ---------- biến thể tiền xử lý đem thử (áp trước tiền xử lý của model) ----------

def pad(im, w, h):
    canvas = Image.new("RGB", (w, h), "white")
    canvas.paste(im, ((w - im.width) // 2, (h - im.height) // 2))
    return canvas


VARIANTS = {
    "none": lambda im: im,
    "black": lambda im: Image.fromarray(np.asarray(im).min(axis=2)).convert("RGB"),
    "bold": lambda im: im.filter(ImageFilter.MinFilter(3)),
    "bold5": lambda im: im.filter(ImageFilter.MinFilter(5)),
    "square": lambda im: pad(im, max(im.size), max(im.size)),
    "wide": lambda im: pad(im, max(im.width, im.height * 4), im.height),
    "margin": lambda im: pad(im, im.width + im.height // 2, im.height + im.height // 2),
}


def apply_variant(im, variant):
    """variant: tên trong VARIANTS, ghép bằng '+', hoặc 'orig' (ảnh gốc chưa cắt)."""
    for step in variant.split("+"):
        if step != "orig":
            im = VARIANTS[step](im)
    return im


# ---------- chạy và báo cáo ----------

def samples(split):
    if split == "sample":
        folder = DATA / "sample_data"
        for r in read_tsv_headerless(folder / "labels.tsv"):
            yield r["file"], Image.open(folder / "images" / r["file"])
        return
    originals = read_zip(DATA / "user_samples" / "ve_tay.zip")
    for r in read_tsv(PROCESSED / "manifest.tsv"):
        if r["split"] == split:
            yield r["file"], (PROCESSED / "images" / r["file"], originals[r["file"]])


def load(item, variant):
    if isinstance(item, tuple):
        path, original = item
        item = Image.open(io.BytesIO(original) if variant.startswith("orig") else path)
    return apply_variant(flatten(item), variant)


def run(args):
    model = Recognizer(args.model, args.threads)
    model(Image.new("RGB", (200, 100), "white"))  # làm nóng, không tính giờ
    rows = []
    for name, item in itertools.islice(samples(args.split), args.limit):
        started = time.perf_counter()
        pred, tokens = model(load(item, args.variant))
        rows.append({"file": name, "pred": pred, "tokens": tokens,
                     "ms": round((time.perf_counter() - started) * 1000)})
        if args.split == "sample":
            print(name, rows[-1]["ms"], "ms:", pred)
        elif len(rows) % 25 == 0:
            print(len(rows), flush=True)
    memory = psutil.Process().memory_info()
    peak = getattr(memory, "peak_wset", memory.rss) / 2**20
    RESULTS.mkdir(parents=True, exist_ok=True)
    suffix = f"__limit{args.limit}" if args.limit else ""
    stem = RESULTS / f"{args.model}__{args.variant}__{args.split}__t{args.threads}{suffix}"
    write_tsv(stem.with_suffix(".tsv"), ["file", "pred", "tokens", "ms"], rows)
    stem.with_suffix(".json").write_text(json.dumps({"peak_ram_mb": round(peak)}))
    print(f"{stem.name}: {len(rows)} mẫu, p50 {np.median([r['ms'] for r in rows]):.0f} ms, đỉnh RAM {peak:.0f} MB")


SHAKY = {"unsure", "rotated", "incomplete"}
# shortcut: tạm không tính các kiểu viết này (user quyết 2026-11-27); bỏ khi làm lại với mẫu mới
SKIP_STYLES = {"mul_star", "pow_caret", "div_colon"}


def clean_rows(manifest):
    styles = {r["file"]: set(r["styles"].split(",")) for r in read_tsv(STYLES)} if STYLES.exists() else {}
    return [r for r in manifest
            if not SHAKY & set(r["tags"].split(",")) and not SKIP_STYLES & styles.get(r["file"], set())]


def subsets(manifest):
    """Tên nhóm -> các file được tính điểm."""
    clean = clean_rows(manifest)
    basic = [r for r in clean if r["group"] == "basic"]
    return {
        "basic": [r["file"] for r in basic],
        "basic-no-edge": [r["file"] for r in basic if "edge" not in r["tags"]],
        "advanced": [r["file"] for r in clean if r["group"] == "advanced"],
    }


def report(args):
    manifest = [r for r in read_tsv(PROCESSED / "manifest.tsv") if r["split"] == args.split]
    labels = {r["file"]: r for r in manifest}
    groups = subsets(manifest)
    print("chế độ:", "đã hậu xử lý (normalize.fix)" if args.norm else "đầu ra thô của model")
    print("run | " + " | ".join(f"{g} ok% (+dot%) [n={len(f)}]" for g, f in groups.items())
          + " | CER latex | p50 ms | p95 ms | RAM MB")
    by_style = collections.defaultdict(list)  # kiểu viết -> file sạch có kiểu đó
    if STYLES.exists():
        clean = {r["file"] for r in clean_rows(manifest)}
        for r in read_tsv(STYLES):
            for style in filter(None, r["styles"].split(",")):
                if r["file"] in clean:
                    by_style[style].append(r["file"])
    style_rows = []
    for path in sorted(RESULTS.glob(f"*__{args.split}__*.tsv")):
        preds = {r["file"]: r for r in read_tsv(path)}
        missing = set(labels) - set(preds)
        if missing:
            print(f"{path.stem}: thiếu {len(missing)} mẫu, bỏ qua")
            continue
        texts = {f: fix(r["pred"]) if args.norm else r["pred"] for f, r in preds.items()}
        verdict = {f: compare(labels[f]["label"], texts[f]) for f in labels}
        cells = [path.stem.replace(f"__{args.split}", "")]
        for files in groups.values():
            n = max(1, len(files))
            count = collections.Counter(verdict[f] for f in files)
            cells.append(f"{100 * count['ok'] / n:.1f} (+{100 * count['dot'] / n:.1f}) ok={count['ok']}")
        rates = [cer(r["label"], texts[f]) for f, r in labels.items() if r["label_type"] == "latex"]
        times = [int(r["ms"]) for r in preds.values()]
        ram = json.loads(path.with_suffix(".json").read_text())["peak_ram_mb"]
        cells += [f"{100 * np.mean(rates):.1f}%" if rates else "-",
                  f"{np.percentile(times, 50):.0f}", f"{np.percentile(times, 95):.0f}", str(ram)]
        print(" | ".join(cells))
        style_rows.append([cells[0]] + [f"{sum(verdict[f] == 'ok' for f in files)}/{len(files)}"
                                        for files in by_style.values()])
    if by_style:  # đúng/tổng theo kiểu viết; dưới ~25 mẫu thì chưa đủ để kết luận
        print("\nrun | " + " | ".join(by_style))
        for row in style_rows:
            print(" | ".join(row))


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    r = commands.add_parser("run")
    r.add_argument("model", choices=MODELS)
    r.add_argument("--variant", default="none")
    r.add_argument("--split", default="dev", choices=["dev", "test", "sample"])
    r.add_argument("--threads", type=int, default=0, help="0 = mặc định của onnxruntime")
    r.add_argument("--limit", type=int, help="chỉ chạy N mẫu đầu (đo thử thời gian)")
    p = commands.add_parser("report")
    p.add_argument("--split", default="dev", choices=["dev", "test"])
    p.add_argument("--norm", action="store_true", help="chấm sau khi hậu xử lý bằng normalize.fix")
    args = parser.parse_args()
    run(args) if args.command == "run" else report(args)


if __name__ == "__main__":
    main()
