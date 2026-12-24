"""Hậu xử lý chuỗi LaTeX từ model. Chạy trực tiếp file này để tự kiểm tra.

fix()         sửa lỗi nhận diện đã gặp, giữ nguyên kiểu viết (dùng để hiển thị và chấm điểm); riêng hệ có
              ngoặc nhọn bên trái được đưa về một dạng duy nhất: môi trường cases.
for_compute() thêm quy ước tính toán: '.' là nhân, ',' là dấu thập phân; riêng "0.5" (số 0 đứng riêng
              trước dấu chấm) là số thập phân, vì model hay đọc dấu phẩy thành dấu chấm.
"""
import re

from metric import parse, strict_norm

# shortcut: ký hiệu chia hết "3 | 6" cũng thành phép chia; cần ngữ cảnh khi hỗ trợ số học chia hết.
_BAR = re.compile(r"(?<=\d)\s*\|\s*(?=\d)")
# Số 0 đứng riêng: không thuộc số dài hơn ("10.5", "1 0.5", "3,0.5"); "\," là khoảng trắng, không phải dấu phẩy.
_ZERO_DOT = re.compile(r"(?<!\d)(?<!\d\s)(?<!(?<!\\),)(?<!\{,\})0\s*\.\s*(?=\d)")
# shortcut: dấu hàng nghìn "1.000" cũng thành phép nhân (đúng quy ước đã chốt).
_DOT = re.compile(r"(?<=[\dA-Za-z)}\]])(?<!\\left)(?<!\\right)\s*\.\s*(?=[\dA-Za-z({]|\\(?:sqrt|frac|sin|cos|tan|cot|ln|log|pi)(?![a-z]))")
# Khối nhiều dòng, kèm ngoặc nhọn đứng trước và \right. đứng sau nếu có. Khối lồng nhau thì không đụng.
_BLOCK = re.compile(r"(?P<open>(?P<left>\\left\s*)?(?<!\\)(?:\\\{|\\lbrace(?![a-zA-Z]))\s*)?"
                    r"\\begin\s*\{(?P<env>cases|matrix|aligned|array|gathered)\}(?:(?<=array\})\s*\{[lcr| ]*\})?"
                    r"(?P<body>(?:(?!\\begin).)*?)\\end\s*\{(?P=env)\}"
                    r"(?P<close>\s*\\right\s*\.)?", re.S)
_END = re.compile(r"\s*(?:\\\]|\$\$?)?\s*[.,]?\s*")  # không còn gì ngoài dấu đóng công thức
# Chỉ '&' căn lề (đầu dòng hoặc sát '='); chỗ khác là ngăn cột, bỏ đi sẽ dính số: "x=1 & 2" -> "x=12".
_ALIGN = re.compile(r"^(?:&\s*)+|(?<!\\)&\s*(?==)|(?<==)\s*&")

# Dấu so sánh -> ký hiệu chung; solver tách hai vế ở INEQUALITY vì metric.parse() chỉ hiểu dấu "=".
RELATIONS = {"leqslant": "<=", "leq": "<=", "le": "<=", "≤": "<=", "geqslant": ">=", "geq": ">=", "ge": ">=",
             "≥": ">=", "neq": "!=", "ne": "!=", "≠": "!=", "lt": "<", "gt": ">"}
INEQUALITY = re.compile(r"(\\(?:leqslant|geqslant|leq|geq|le|ge|lt|gt)(?![a-zA-Z])|[<>≤≥])")


def relation(token):
    return RELATIONS.get(token.lstrip("\\"), token)


def _as_cases(m):
    if m["left"]:
        braced = m["close"] is not None
    elif m["open"]:  # "\{" không có \left: là hệ khi không còn gì theo sau (khác ký hiệu tập hợp "\{...\}")
        braced = _END.fullmatch(m.string, m.end()) is not None
    else:
        braced = m["env"] == "cases"
    rows = [_ALIGN.sub("", row.strip()).strip() for row in m["body"].split(r"\\")]
    rows = [row for row in rows if row]
    if not braced or not rows or any(re.search(r"(?<!\\)&", row) for row in rows):
        return m.group()
    tail = "" if m["open"] else m["close"] or ""
    return r"\begin{cases}" + r"\\ ".join(rows) + r"\end{cases}" + tail


def fix(latex):
    latex = _BLOCK.sub(_as_cases, latex)
    # Chỉ khi có đúng một gạch đứng: từ hai gạch trở lên có thể là giá trị tuyệt đối, như 2|5-8|3.
    return _BAR.sub("/", latex) if latex.count("|") == 1 else latex


def for_compute(latex):
    # ',' thập phân đã được metric.parse() hiểu sẵn, chỉ cần đổi '.'.
    return _DOT.sub(r"\\cdot ", _ZERO_DOT.sub("0,", fix(latex)))


def choices(first, others, count=2):
    """Các cách đọc khác `first` khi tính; bỏ chuỗi không đọc được nếu `first` đọc được."""
    def tree(latex):
        parts = INEQUALITY.split(for_compute(latex))
        sides = [parse(part, funcs=True) for part in parts[::2]]
        return None if None in sides else (sides, [relation(sign) for sign in parts[1::2]])
    readable = tree(first) is not None
    seen, out = [first], []
    for latex in map(fix, others):
        same = any(strict_norm(for_compute(latex)) == strict_norm(for_compute(s))
                   or tree(latex) is not None and tree(latex) == tree(s) for s in seen)
        if same or readable and tree(latex) is None:
            continue
        seen.append(latex)
        out.append({"latex": latex, "latexCompute": for_compute(latex)})
    return out[:count]


if __name__ == "__main__":
    assert fix(r"\[176|8\]") == r"\[176/8\]"
    assert fix("1 7 6 | 8") == "1 7 6/8"
    for same in (r"\ln|x|+C", r"\|x\|", "|x-1|=2", "2|5-8|3", "7.5+1"):
        assert fix(same) == same, same
    for written, meaning in (("12.5", "12*5"), ("3{,}5.2", "3.5*2"), ("3,5 . 2", "3.5*2"),
                             ("(12+3).(16-3)", "(12+3)*(16-3)"), (r"\sqrt{49}.5", "sqrt(49)*5"),
                             ("2.3.4", "2*3*4"), (r"\[63.8\]", "63*8"), ("38,25+9,75", "38.25+9.75")):
        assert parse(for_compute(written)) == parse(meaning) is not None, (written, for_compute(written))
    assert for_compute(r"3.\sin x") == r"3\cdot \sin x" and for_compute(r"2.\pi") == r"2\cdot \pi"
    for written, meaning in (("0.5x+1=4", "0.5x+1=4"), ("0 . 25", "0.25"), ("x=-0.5", "x=-0.5"),
                             (r"=\,0.5", "=0.5"), ("2.0.5", "2*0.5"), ("10.5", "10*5"), ("1 0.5", "10*5"),
                             ("3,0.5", "3.0*5"), ("3{,}0.5", "3.0*5"), ("0.x", "0*x")):
        assert parse(for_compute(written)) == parse(meaning) is not None, (written, for_compute(written))
    for same in (r"x=0.\]", r"\left.x\right.", "1...", "6+4=."):
        assert for_compute(same) == same, (same, for_compute(same))
    # Hệ phương trình. Hai chuỗi đầu là đầu ra thật của TexTeller (results/texteller__none__test__t0.tsv).
    pair = r"\begin{cases}8x+y=75\\ 9x+2y=3x+5\end{cases}"
    for raw, want in (
            (r"\[\{\begin{matrix}\frac{999+2x}{6y}=100^{2}\\ 2x+3y=572\end{matrix}\]",
             r"\[\begin{cases}\frac{999+2x}{6y}=100^{2}\\ 2x+3y=572\end{cases}\]"),
            (r"\[\left\{\begin{aligned} & 8x+y=75\\ & 9x+2y=3x+5\end{aligned}\right.\]", rf"\[{pair}\]"),
            (r"\left\{ \begin{array} { l } {8x+y=75} \\ {9x+2y=3x+5} \end{array} \right.",
             r"\begin{cases}{8x+y=75}\\ {9x+2y=3x+5}\end{cases}"),
            (r"\{\begin{gathered}8x+y=75\\9x+2y=3x+5\\\end{gathered}\right.", pair),
            (r"\left\{\begin{cases}8x+y &= 75\\ 9x+2y =& 3x+5\end{cases}\right.",
             r"\begin{cases}8x+y = 75\\ 9x+2y = 3x+5\end{cases}"),
            (r"\left\lbrace\begin{array}{rcl}x&=&1\\y&=&2\end{array}\right.", r"\begin{cases}x=1\\ y=2\end{cases}"),
            (pair, pair)):
        assert fix(raw) == want, (raw, fix(raw))
        assert fix(want) == want, (want, fix(want))
        # App bỏ \[ \] rồi solver chạy for_compute lần nữa: không được đổi gì thêm.
        sent = for_compute(raw).removeprefix(r"\[").removesuffix(r"\]")
        assert for_compute(sent) == sent, (raw, sent)
    for same in (r"\begin{matrix}x+y=5\\ x-y=1\end{matrix}",  # không ngoặc: không phải hệ
                 r"\left\{\begin{array}{ll}x&x>0\\-x&x<0\end{array}\right.",  # hai cột
                 r"\begin{cases}x=1 & 2\end{cases}", r"\{\begin{matrix}1\\2\end{matrix}\}",
                 r"\{\begin{matrix}1\\2\end{matrix}, 3\}", r"\left\{\begin{matrix}1\\2\end{matrix}\right\}",
                 r"\left[\begin{matrix}x=1\\x=2\end{matrix}\right.", r"\begin{cases}\end{cases}",
                 r"\{\begin{matrix}\begin{matrix}1\end{matrix}\end{matrix}", r"\{1; 2\}"):
        assert fix(same) == same, (same, fix(same))
    def others(first, *rest):
        return [c["latex"] for c in choices(first, rest)]
    assert others("3/6", "3 / 6", r"\frac{3}{6}", "316", "3.6", "5/6") == ["316", "3.6"]  # trùng nghĩa thì bỏ, tối đa 2
    assert others("97-33.6", r"97-33 \cdot 6") == []  # app tính '.' là nhân: hai cách đọc như nhau
    assert others("11y=3", r"11}\gamma=3") == [] and others(r"\sin t(a)-5", "sqrt(4)-5") == ["sqrt(4)-5"]
    assert others("x>3", r"x \gt 3", r"x \geq 3", "x>") == [r"x \geq 3"] and others("x=3", "x<3") == ["x<3"]
    assert others(pair, pair.replace("75", "15")) == [pair.replace("75", "15")]
    print("normalize: OK")
