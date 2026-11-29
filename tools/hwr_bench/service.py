"""Dịch vụ nhận diện cho app: mỗi dòng stdin một yêu cầu JSON, mỗi dòng stdout một trả lời JSON.

  {"v":1,"id":"r1","op":"ping"}
  {"v":1,"id":"r2","op":"recognize","image":"C:/.../sel.png"}
    -> {"v":1,"id":"r2","ok":true,"latex":"...","latexCompute":"...","model":"texteller3-int8","ms":1100}
  Lỗi: {"v":1,"id":...,"ok":false,"error":{"code":"bad_request|not_found|internal","message":"..."}}
Model nạp một lần lúc khởi động; dòng đầu tiên in ra là {"v":1,"ready":true,"ms":...}.
"""
import json
import sys
import time

from PIL import Image

from normalize import fix, for_compute
from recognizer import Recognizer, flatten

MODEL_NAME = "texteller3-int8"


def handle(req, model):
    op = req.get("op")
    if op == "ping":
        return {}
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
    model = Recognizer("texteller")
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
            body = handle(req, model)
        except ValueError as e:  # gồm cả JSONDecodeError
            body = {"error": ("bad_request", str(e))}
        except Exception as e:  # một ảnh hỏng không được làm chết dịch vụ
            body = {"error": ("internal", f"{type(e).__name__}: {e}")}
        print(json.dumps(reply(req_id, body), ensure_ascii=False), flush=True)


if __name__ == "__main__":
    main()
