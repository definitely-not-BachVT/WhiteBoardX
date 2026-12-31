"""Nạp model nhận diện công thức (ONNX, CPU) và giải mã một ảnh. Dùng chung cho bench.py và service.py."""
import collections
import time

import numpy as np
import onnxruntime as ort
from PIL import Image
from tokenizers import Tokenizer

from download import MODELS_DIR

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


# ---------- suy luận ----------

def flatten(im):
    """Ảnh bất kỳ (có thể trong suốt) -> RGB nền trắng."""
    rgba = im.convert("RGBA")
    return Image.alpha_composite(Image.new("RGBA", rgba.size, "white"), rgba).convert("RGB")


class Recognizer:
    def __init__(self, name, threads=0):
        encoder, decoder, self.pre, self.start, self.eos = SPEC[name]
        options = ort.SessionOptions()
        options.intra_op_num_threads = threads
        # Luồng rảnh ngủ thay vì quay vòng chờ: đo được nhanh hơn 20-25%, cả khi máy rảnh lẫn khi máy bận.
        options.add_session_config_entry("session.intra_op.allow_spinning", "0")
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
        self.hidden = self.encoder.run(None, {self.encoder.get_inputs()[0].name: self.pre(im)})[0]
        cache = {}
        for name in self.past:  # past rỗng cho bước đầu: chiều chưa biết = 0, trừ batch = 1
            shape = [d if isinstance(d, int) else (1 if i == 0 else 0)
                     for i, d in enumerate(self.inputs[name].shape)]
            cache[name] = np.zeros(shape, np.float32)
        self.trace = []  # mỗi bước: (tổng log xác suất trước bước, [(token, log xác suất)] của 3 token cao nhất)
        self.ids, self.cache, _ = self._greedy([self.start], cache, 0.0, self.trace)
        self.text = self._text(self.ids)
        return self.text, len(self.ids) - 1

    def _text(self, ids):
        return self.tokenizer.decode(ids[1:], skip_special_tokens=True)

    def _greedy(self, ids, cache, score, trace=None, deadline=None):
        """Đi tiếp từ `ids` tới hết công thức. Trả (ids, cache, tổng log xác suất); quá `deadline` thì trả None."""
        ids, cache = list(ids), dict(cache)
        ids_name = next(iter(self.inputs))  # "input_ids" (optimum) hoặc "ids" (ppf)
        while len(ids) <= MAX_TOKENS:
            if deadline is not None and time.perf_counter() > deadline:
                return None
            step = len(ids) - 1
            feed = {ids_name: np.array([ids[-1:] if self.past else ids], np.int64)}
            feed["enc" if "enc" in self.inputs else "encoder_hidden_states"] = self.hidden
            if "use_cache_branch" in self.inputs:
                feed["use_cache_branch"] = np.array([step > 0])
            feed.update(cache)
            result = dict(zip(self.outputs, self.decoder.run(None, feed)))
            for name in self.past:
                new = result[name.replace("past_key_values", "present").replace("past_", "pres_")]
                # nhánh dùng cache trả cross-attention rỗng: giữ bản của bước đầu
                if step == 0 or ".encoder." not in name:
                    cache[name] = new
            if "tok" in result:  # ppf đã argmax sẵn trong graph
                token = int(result["tok"].reshape(-1)[-1])
            else:
                logits = result["logits"][0, -1].astype(np.float64)
                token = int(logits.argmax())
                logits -= logits[token] + np.log(np.exp(logits - logits[token]).sum())
                if trace is not None:
                    trace.append((score, [(int(t), float(logits[t])) for t in np.argsort(-logits)[:3]]))
                score += float(logits[token])
            if token == self.eos:
                break
            ids.append(token)
        return ids, cache, score

    def alternatives(self, branches=4, seconds=1.5, limit=5.0):
        """Cách đọc khác của ảnh vừa nhận diện: ở những bước model phân vân nhất, lấy token hạng hai, ba rồi đọc tiếp.

        Trả các chuỗi LaTeX, chắc nhất trước; có thể trùng nghĩa nhau. Hết `seconds` thì không mở nhánh mới;
        hết `limit` thì bỏ nhánh đang đọc dở, để yêu cầu xếp hàng phía sau không phải chờ.
        """
        started, found = time.perf_counter(), []
        doubts = sorted(((logp - top[0][1], step, token, score + logp)
                         for step, (score, top) in enumerate(self.trace) for token, logp in top[1:]
                         if self._text([0, token]).strip() != self._text([0, top[0][0]]).strip()), reverse=True)
        for _, step, token, score in doubts[:branches]:
            if time.perf_counter() - started > seconds:
                break
            ids = self.ids[:step + 1]
            if token != self.eos:
                # Cache của bước này là phần đầu của cache cuối.
                cache = {n: c if ".encoder." in n else c[:, :, :step + 1] for n, c in self.cache.items()}
                done = self._greedy([*ids, token], cache, score, deadline=started + limit)
                if done is None:
                    break
                ids, _, score = done
            found.append((score, self._text(ids)))
        return [text for _, text in sorted(found, reverse=True)]
