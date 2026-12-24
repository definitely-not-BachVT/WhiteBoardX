"""Dịch vụ nhận diện và tính cho app: mỗi dòng stdin một yêu cầu JSON, mỗi dòng stdout một trả lời JSON.

  {"v":1,"id":"r1","op":"ping"}
  {"v":1,"id":"r2","op":"recognize","image":"C:/.../sel.png"}
    -> {"v":1,"id":"r2","ok":true,"latex":"...","latexCompute":"...","model":"texteller3-int8","ms":1100}
  {"v":1,"id":"a1","op":"alternatives"}
    -> {"v":1,"id":"a1","ok":true,"choices":[{"latex":"...","latexCompute":"..."}],"ms":400}
       tối đa 2 cách đọc khác của ảnh nhận diện gần nhất, chắc nhất trước; có thể rỗng
  {"v":1,"id":"r3","op":"solve","latex":"x+2=5"}
    -> {"v":1,"id":"r3","ok":true,"result":"x = 3","ms":40}
  {"v":1,"id":"s1","op":"steps","latex":"2x+1=5"}
    -> {"v":1,"id":"s1","ok":true,"result":"\\begin{aligned}\\Leftrightarrow 2 x = 4\\\\ \\Leftrightarrow x = 2\\end{aligned}","ms":40}
       lời giải từng bước, dòng cuối là đáp án của solve
  {"v":1,"id":"r4","op":"graph","latex":"y=ax^2"}
    -> {"v":1,"id":"r4","ok":true,"curves":[{"row":0,"y":<cây>}],"params":["a"],"points":[],"ms":30}
       cây: {"n":số} | {"p":tử,"q":mẫu} | {"v":tên} | {"op":add|mul|pow|sin|cos|tan|cot|exp|ln|abs,"args":[...]};
       hàm từng khúc: mỗi khúc một đường cùng row, thêm "from","to" (thiếu = vô cực), "fromOpen","toOpen" (hở);
       đường thẳng đứng của hệ: {"row":i,"x":số}; points: giao điểm của hệ (chỉ khi giải được)
  {"v":1,"id":"r5","op":"table","latex":"y=x^3-3x"}
    -> {"v":1,"id":"r5","ok":true,"derivative":"3 x^{2} - 3","signs":["+","-","+"],
        "columns":[{"x":"-\\infty","y":"-\\infty"},{"x":"-1","d":"0","y":"2"},...,{"x":"+\\infty","y":"+\\infty"}]}
       bảng biến thiên: có "y" là giá trị (ở ±∞ là giới hạn), kèm "d":"0" khi y' = 0 hoặc "d":"||" khi y' không tồn tại;
       điểm hàm không xác định có "d":"||" và "left", "right" (giới hạn, chỉ ở phía hàm xác định);
       signs: dấu y' trên từng khoảng giữa hai cột, "/" là khoảng hàm không xác định; thêm ", x \\in [a; b]" để chọn khoảng
  Lỗi: {"v":1,"id":...,"ok":false,"error":{"code":"...","message":"..."}}
       code: bad_request, not_found, internal; riêng solve/steps/graph/table thêm unsupported, undefined, too_large, timeout
Model nạp một lần lúc khởi động; dòng đầu tiên in ra là {"v":1,"ready":true,"ms":...}.
"""
import json
import os
import sys
import time

from PIL import Image

from normalize import choices, fix, for_compute
from recognizer import Recognizer, flatten
from solver import Worker

MODEL_NAME = "texteller3-int8"


def load_model():
    # Chip lai (nhân nhanh và nhân tiết kiệm điện): dùng hết nhân thì nhân nhanh phải chờ nhân chậm, lâu gần gấp đôi.
    return Recognizer("texteller", threads=min(4, os.cpu_count() or 4))


def handle(req, model, solver):
    op = req.get("op")
    if op == "ping":
        return {}
    if op in ("solve", "steps", "graph", "table"):
        latex = req.get("latex")
        if not isinstance(latex, str):
            return {"error": ("bad_request", "latex must be a string")}
        started = time.perf_counter()
        body = solver.call(op, latex, 5.0)
        if "error" in body:
            return body
        return {**body, "ms": round((time.perf_counter() - started) * 1000)}
    if op == "recognize":
        path = req.get("image")
        if not isinstance(path, str):
            return {"error": ("bad_request", "image must be a file path")}
        try:
            im = flatten(Image.open(path))
        except FileNotFoundError:
            return {"error": ("not_found", path)}
        started = time.perf_counter()
        raw, _ = model(im)
        latex = fix(raw)
        return {"latex": latex, "latexCompute": for_compute(latex), "model": MODEL_NAME,
                "ms": round((time.perf_counter() - started) * 1000)}
    if op == "alternatives":
        if not hasattr(model, "trace"):
            return {"error": ("bad_request", "nothing recognized yet")}
        started = time.perf_counter()
        found = choices(fix(model.text), model.alternatives())
        return {"choices": found, "ms": round((time.perf_counter() - started) * 1000)}
    return {"error": ("bad_request", f"unknown op: {op!r}")}


def reply(req_id, body):
    out = {"v": 1, "id": req_id}
    if "error" in body:
        code, message = body["error"]
        out.update(ok=False, error={"code": code, "message": message})
    else:
        out.update(ok=True, **body)
    return out


def main():
    sys.stdin.reconfigure(encoding="utf-8")
    sys.stdout.reconfigure(encoding="utf-8")
    started = time.perf_counter()
    model = load_model()
    solver = Worker()
    solver.start()  # nạp SymPy ở nền, để lần giải đầu không phải chờ
    print(json.dumps({"v": 1, "ready": True, "ms": round((time.perf_counter() - started) * 1000)}), flush=True)
    for line in sys.stdin:
        if not line.strip():
            continue
        req_id = None
        try:
            req = json.loads(line)
            if not isinstance(req, dict):
                raise ValueError("request must be a JSON object")
            req_id = req.get("id")
            body = handle(req, model, solver)
        except ValueError as e:  # gồm cả JSONDecodeError
            body = {"error": ("bad_request", str(e))}
        except Exception as e:  # một ảnh hỏng không được làm chết dịch vụ
            body = {"error": ("internal", f"{type(e).__name__}: {e}")}
        print(json.dumps(reply(req_id, body), ensure_ascii=False), flush=True)


if __name__ == "__main__":
    main()
