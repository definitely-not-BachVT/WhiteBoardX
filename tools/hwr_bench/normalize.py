"""Hậu xử lý chuỗi LaTeX từ model. Chạy trực tiếp file này để tự kiểm tra.

fix()         sửa lỗi nhận diện đã gặp, giữ nguyên kiểu viết (dùng để hiển thị và chấm điểm).
for_compute() thêm quy ước tính toán: '.' là nhân, ',' là dấu thập phân; riêng "0.5" (số 0 đứng riêng
              trước dấu chấm) là số thập phân, vì model hay đọc dấu phẩy thành dấu chấm.
"""
import re

from metric import parse

# shortcut: ký hiệu chia hết "3 | 6" cũng thành phép chia; cần ngữ cảnh khi hỗ trợ số học chia hết.
_BAR = re.compile(r"(?<=\d)\s*\|\s*(?=\d)")
# Số 0 đứng riêng: không thuộc số dài hơn ("10.5", "1 0.5", "3,0.5"); "\," là khoảng trắng, không phải dấu phẩy.
_ZERO_DOT = re.compile(r"(?<!\d)(?<!\d\s)(?<!(?<!\\),)(?<!\{,\})0\s*\.\s*(?=\d)")
# shortcut: dấu hàng nghìn "1.000" cũng thành phép nhân (đúng quy ước đã chốt).
_DOT = re.compile(r"(?<=[\dA-Za-z)}\]])(?<!\\left)(?<!\\right)\s*\.\s*(?=[\dA-Za-z({]|\\(?:sqrt|frac))")


def fix(latex):
    # Chỉ khi có đúng một gạch đứng: từ hai gạch trở lên có thể là giá trị tuyệt đối, như 2|5-8|3.
    return _BAR.sub("/", latex) if latex.count("|") == 1 else latex


def for_compute(latex):
    # ',' thập phân đã được metric.parse() hiểu sẵn, chỉ cần đổi '.'.
    return _DOT.sub(r"\\cdot ", _ZERO_DOT.sub("0,", fix(latex)))


if __name__ == "__main__":
    assert fix(r"\[176|8\]") == r"\[176/8\]"
    assert fix("1 7 6 | 8") == "1 7 6/8"
    for same in (r"\ln|x|+C", r"\|x\|", "|x-1|=2", "2|5-8|3", "7.5+1"):
        assert fix(same) == same, same
    for written, meaning in (("12.5", "12*5"), ("3{,}5.2", "3.5*2"), ("3,5 . 2", "3.5*2"),
                             ("(12+3).(16-3)", "(12+3)*(16-3)"), (r"\sqrt{49}.5", "sqrt(49)*5"),
                             ("2.3.4", "2*3*4"), (r"\[63.8\]", "63*8"), ("38,25+9,75", "38.25+9.75")):
        assert parse(for_compute(written)) == parse(meaning) is not None, (written, for_compute(written))
    for written, meaning in (("0.5x+1=4", "0.5x+1=4"), ("0 . 25", "0.25"), ("x=-0.5", "x=-0.5"),
                             (r"=\,0.5", "=0.5"), ("2.0.5", "2*0.5"), ("10.5", "10*5"), ("1 0.5", "10*5"),
                             ("3,0.5", "3.0*5"), ("3{,}0.5", "3.0*5"), ("0.x", "0*x")):
        assert parse(for_compute(written)) == parse(meaning) is not None, (written, for_compute(written))
    for same in (r"x=0.\]", r"\left.x\right.", "1...", "6+4=."):
        assert for_compute(same) == same, (same, for_compute(same))
    print("normalize: OK")
