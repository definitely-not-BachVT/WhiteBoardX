"""Tải model ONNX về tools/hwr_bench/models/<tên>/, ghim theo commit trên Hugging Face.

Dùng: python download.py [mfr ppf texteller]   (mặc định tải cả ba)
"""
import json
import shutil
import sys
import urllib.request
from pathlib import Path

HUB = "https://huggingface.co"
MODELS_DIR = Path(__file__).resolve().parent / "models"
MODELS = {
    # MIT
    "mfr": ("breezedeus/pix2text-mfr-1.5", "1cef9f0bdcd6a4c63df7de1311fb0894593340cc",
            ["encoder_model.onnx", "decoder_model.onnx", "tokenizer.json"]),
    # Apache-2.0, bản chuyển ONNX của cộng đồng (không phải của PaddlePaddle)
    "ppf": ("ningpp/PP-FormulaNet_plus-L-ONNX", "c5ce7e9396d82baaee4a939900836ddf436ec109",
            ["encoder.onnx", "decoder_model_merged.onnx", "tokenizer.json"]),
    # Apache-2.0, bản int8 do onnx-community chuyển đổi
    "texteller": ("onnx-community/TexTeller3-ONNX", "ed90c6164810242882ca90863bb85697a76f4841",
                  ["onnx/encoder_model_int8.onnx", "onnx/decoder_model_merged_int8.onnx", "tokenizer.json"]),
}


def sizes(repo, revision):
    url = f"{HUB}/api/models/{repo}/tree/{revision}?recursive=true"
    with urllib.request.urlopen(url, timeout=60) as response:
        return {item["path"]: item["size"] for item in json.load(response)}


def download(name):
    repo, revision, files = MODELS[name]
    expected = sizes(repo, revision)
    for path in files:
        target = MODELS_DIR / name / Path(path).name
        if target.exists() and target.stat().st_size == expected[path]:
            continue
        target.parent.mkdir(parents=True, exist_ok=True)
        part = target.with_name(target.name + ".part")
        print(f"{name}: tải {path} ({expected[path] / 1e6:.0f} MB)", flush=True)
        with urllib.request.urlopen(f"{HUB}/{repo}/resolve/{revision}/{path}", timeout=60) as response:
            with open(part, "wb") as out:
                shutil.copyfileobj(response, out, 1 << 20)
        if part.stat().st_size != expected[path]:
            raise SystemExit(f"{path}: tải thiếu, chạy lại")
        part.replace(target)


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    for model in sys.argv[1:] or MODELS:
        download(model)
    print("xong")
