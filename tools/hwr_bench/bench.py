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
import onnxruntime as ort
import psutil
from PIL import Image, ImageFilter
from tokenizers import Tokenizer

from download import MODELS, MODELS_DIR
from metric import cer, compare
from normalize import fix
from prepare import read_tsv, read_tsv_headerless, read_zip, write_tsv

DATA = Path(__file__).resolve().parents[2] / "data"
PROCESSED = DATA / "user_samples" / "processed"
STYLES = DATA / "user_samples" / "styles.tsv"  # kiểu viết phép toán của từng mẫu (gán tay)
RESULTS = PROCESSED / "results"
MAX_TOKENS = 256  # nhãn dài nhất chưa tới 100 token; chặn model lặp vô hạn


# ---------- tiền xử lý chính thức của từng model: ảnh RGB -> tensor 1xCxHxW ----------

def pre_mfr(im):
    # TrOCRProcessor theo preprocessor_config.json: ép về 384x384, chuẩn hóa 0.5
    a = np.asarray(im.resize((384, 384), Image.BICUBIC), np.float32) / 255
    return ((a - 0.5) / 0.5).transpose(2, 0, 1)[None]


def pre_ppf(im):
    # Theo PPFormulaNetImageProcessor của transformers
    g = np.asarray(im.convert("L"), np.float32)
    if g.max() > g.min():
        ys, xs = np.nonzero((g - g.min()) / (g.max() - g.min()) * 255 < 200)
        im = im.crop((xs.min(), ys.min(), xs.max() + 1, ys.max() + 1))
    w, h = im.size
    size = (768, int(768 * h / w)) if w <= h else (int(768 * w / h), 768)
    im = im.resize(size, Image.BILINEAR)
    w, h = im.size
    tw, th = min(w, 768), min(h, 768)
    if h > w:
        tw = max(1, int(w * th / h))
    elif w > h:
        th = max(1, int(h * tw / w))
    if (tw, th) != (w, h):
        im = im.resize((tw, th), Image.BICUBIC)
    canvas = Image.new("RGB", (768, 768), "black")
    canvas.paste(im, ((768 - tw) // 2, (768 - th) // 2))
    a = np.asarray(canvas, np.float32) / 255
    return ((a - 0.7931) / 0.1738).astype(np.float32).transpose(2, 0, 1)[None]


def pre_texteller(im):
    # Theo texteller/utils/image.py: cắt viền trắng, xám, cạnh dài 448, đệm phải/dưới bằng 0 SAU chuẩn hóa
    rgb = np.asarray(im, np.int16)
    corners = [tuple(rgb[y, x]) for y in (0, -1) for x in (0, -1)]
    background = np.array(collections.Counter(corners).most_common(1)[0][0])
    ys, xs = np.nonzero(np.abs(rgb - background).mean(axis=2) > 15)
    if len(xs):
        im = im.crop((xs.min(), ys.min(), xs.max() + 1, ys.max() + 1))
    w, h = im.size
    short, long = sorted((w, h))
    new_short, new_long = 447, int(447 * long / short)
    if new_long > 448:
        new_short, new_long = max(1, int(448 * new_short / new_long)), 448
    size = (new_short, new_long) if w <= h else (new_long, new_short)
    a = np.asarray(im.convert("L").resize(size, Image.BICUBIC), np.float32) / 255
    out = np.zeros((1, 1, 448, 448), np.float32)
    out[0, 0, :size[1], :size[0]] = (a - 0.9545467) / 0.15394445
    return out


SPEC = {
    # encoder, decoder, tiền xử lý, token bắt đầu, token kết thúc
    "mfr": ("encoder_model.onnx", "decoder_model.onnx", pre_mfr, 1, 2),
    "ppf": ("encoder.onnx", "decoder_model_merged.onnx", pre_ppf, 2, 2),
    "texteller": ("encoder_model_int8.onnx", "decoder_model_merged_int8.onnx", pre_texteller, 0, 2),
}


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


# ---------- suy luận ----------

class Recognizer:
    def __init__(self, name, threads=0):
        encoder, decoder, self.pre, self.start, self.eos = SPEC[name]
        options = ort.SessionOptions()
        options.intra_op_num_threads = threads
        folder = MODELS_DIR / name
        self.encoder, self.decoder = (
            ort.InferenceSession(str(folder / f), options, providers=["CPUExecutionProvider"])
            for f in (encoder, decoder))
        self.tokenizer = Tokenizer.from_file(str(folder / "tokenizer.json"))
        self.inputs = {i.name: i for i in self.decoder.get_inputs()}
        self.past = [n for n in self.inputs if n.startswith("past_")]
        self.outputs = [o.name for o in self.decoder.get_outputs()]

    def __call__(self, im):
        """Giải mã tham lam. Trả (chuỗi LaTeX, số token)."""
        hidden = self.encoder.run(None, {self.encoder.get_inputs()[0].name: self.pre(im)})[0]
        ids, cache = [self.start], {}
        ids_name = next(iter(self.inputs))  # "input_ids" (optimum) hoặc "ids" (ppf)
        for name in self.past:  # past rỗng cho bước đầu: chiều chưa biết = 0, trừ batch = 1
            shape = [d if isinstance(d, int) else (1 if i == 0 else 0)
                     for i, d in enumerate(self.inputs[name].shape)]
            cache[name] = np.zeros(shape, np.float32)
        while len(ids) <= MAX_TOKENS:
            step = len(ids) - 1
            feed = {ids_name: np.array([ids[-1:] if self.past else ids], np.int64)}
            feed["enc" if "enc" in self.inputs else "encoder_hidden_states"] = hidden
            if "use_cache_branch" in self.inputs:
                feed["use_cache_branch"] = np.array([step > 0])
            feed.update(cache)
            result = dict(zip(self.outputs, self.decoder.run(None, feed)))
            for name in self.past:
                new = result[name.replace("past_key_values", "present").replace("past_", "pres_")]
                # nhánh dùng cache trả cross-attention rỗng: giữ bản của bước đầu
                if step == 0 or ".encoder." not in name:
                    cache[name] = new
            # ppf đã argmax sẵn trong graph (đầu ra "tok")
            token = int(result["tok"].reshape(-1)[-1] if "tok" in result else result["logits"][0, -1].argmax())
            if token == self.eos:
                break
            ids.append(token)
        return self.tokenizer.decode(ids[1:], skip_special_tokens=True), len(ids) - 1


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
    rgba = item.convert("RGBA")
    flat = Image.alpha_composite(Image.new("RGBA", rgba.size, "white"), rgba).convert("RGB")
    return apply_variant(flat, variant)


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
