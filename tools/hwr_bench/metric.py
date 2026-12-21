"""So LaTeX model trả về với nhãn. Chạy trực tiếp file này để tự kiểm tra.

compare() trả 'ok', 'dot' (chỉ lẫn dấu chấm nhân với dấu thập phân) hoặc 'wrong'.
Nhãn đại số: so cây cú pháp (không tính giá trị). Nhãn ngoài tập đó: so chuỗi LaTeX đã chuẩn hóa.
"""
import re

FUNCS = {"sin", "cos", "tan", "cot", "ln", "log", "lim"}
UNICODE = {"×": r"\times ", "·": r"\cdot ", "÷": r"\div ", "−": "-"}
COMMANDS = {r"\times": "*", r"\cdot": "*", r"\ast": "*", r"\div": "/", r"\wedge": "^",
            r"\frac": "frac", r"\dfrac": "frac", r"\tfrac": "frac", r"\sqrt": "sqrt"}
# Chỉ khi parse(funcs=True) (vẽ đồ thị): hàm, hằng số và trị tuyệt đối. Bench và solver không bật.
FUNC_COMMANDS = {r"\sin": "sin", r"\cos": "cos", r"\tan": "tan", r"\cot": "cot", r"\ln": "ln", r"\log": "log", r"\lg": "log",
                 r"\exp": "exp"}
ABS_COMMANDS = {r"\lvert", r"\rvert", r"\vert", r"\mid"}
# Số: gộp "3 9 , 8" và "39{,}8". shortcut: "x^2 3" cũng bị gộp; model luôn bọc {} cho mũ.
TOKEN = re.compile(r"(?P<num>\d(?:\s*(?:\{\s*,\s*\}|[.,])?\s*\d)*)|(?P<sqrt>s\s*q\s*r\s*t)"
                   r"|(?P<cmd>\\[a-zA-Z]+|\\.)|(?P<ch>\S)")


def _ungroup(s):
    """Bỏ cặp {} chỉ để gom nhóm (không in ra), giữ {} là đối số của lệnh, mũ, chỉ số."""
    out, stack, prev, pending = [], [], "", 0
    for t in re.findall(r"\\[a-zA-Z]+|\\.|.", s, re.S):
        if t.isspace():
            out.append(t)
            continue
        if t == "{":
            is_arg = bool(pending) or prev in ("^", "_", "]") or re.match(r"\\[a-zA-Z]", prev) is not None
            stack.append((is_arg, 1 if prev in (r"\frac", r"\dfrac", r"\tfrac") else 0))
            out.append("{" if is_arg else " ")
            pending = 0
        elif t == "}" and stack:
            is_arg, pending = stack.pop()
            out.append("}" if is_arg else " ")
        else:
            out.append(t)
            pending = 0
        prev = t
    return "".join(out)


def _clean(s):
    """Bỏ phần chỉ thuộc trình bày, dùng chung cho cả hai cách so."""
    for char, latex in UNICODE.items():
        s = s.replace(char, latex)

    def unwrap(m):
        word = re.sub(r"\s", "", m.group(1))
        return "\\" + word + " " if word in FUNCS else word

    s = re.sub(r"\\(?:operatorname\*?|mathrm|mathit|mathbf|boldsymbol|text)\s*\{([^{}]*)\}", unwrap, s)
    s = re.sub(r"\\(?:displaystyle|textstyle|scriptstyle|limits|quad|qquad|big|Big)(?![a-zA-Z])", " ", s)
    # Hệ phương trình viết kiểu \left\{ array \right. là một với cases.
    s = re.sub(r"\\left\s*\\\{\s*\\begin\s*\{array\}\s*\{[lcr| ]*\}(.*?)\\end\s*\{array\}\s*\\right\s*\.",
               r"\\begin{cases}\1\\end{cases}", s, flags=re.S)
    s = re.sub(r"\\(?:left|right)(?![a-zA-Z])", " ", s)
    s = re.sub(r"\\(?:begin|end)\s*\{\s*(?:array|aligned|gathered)\s*\}(?:\s*\{[lcr| ]*\})?", " ", s)
    # "\\" (xuống dòng) phải được giữ, nên chỉ bỏ \[ \] và lệnh khoảng trắng khi đứng sau số chẵn dấu \.
    s = re.sub(r"(?<!\\)\\[\[\],;:! ]|[~$]", " ", s)
    if "{cases}" not in s:  # công thức viết thành nhiều dòng
        s = re.sub(r"\\\\|&", " ", s)
    return _ungroup(s).strip().rstrip(".,; ")


def _tokens(s, funcs=False):
    out = []
    if funcs:  # \log_2 8: tách cơ số ra, nếu không "2 8" bị gộp thành 28
        s = re.sub(r"_\s*([0-9a-zA-Z])", r"_{\1}", s)
    for m in TOKEN.finditer(_clean(s)):
        kind, text = m.lastgroup, m.group()
        if kind == "num":
            out.append(("num", re.sub(r"[\s{}]", "", text).replace(",", ".")))
        elif kind == "sqrt":
            out.append("sqrt")
        elif kind == "cmd" and text in COMMANDS:
            out.append(COMMANDS[text])
        elif funcs and kind == "cmd" and text in FUNC_COMMANDS:
            out.append(("fn", FUNC_COMMANDS[text]))
        elif funcs and text == r"\pi":
            out.append(("const", "pi"))
        elif funcs and (text == "|" or text in ABS_COMMANDS):
            out.append("|")
        elif kind == "ch" and text.isascii() and text.isalpha():
            out.append(("var", text))
        elif funcs and text == "_":
            out.append("_")
        elif kind == "ch" and text in "+-*/^=(){}[]:":
            out.append("/" if text == ":" else text)
        else:
            raise ValueError(text)
    return out


def _product(factors, op, node):
    # Tích lồng ở tử số được trải phẳng: (2/5)*(1/5) giống 2/5*1/5. Mẫu số giữ nguyên khối.
    if op == "*" and node[0] == "mul":
        factors.extend(node[1])
    else:
        factors.append((op, node))


class _Parser:
    def __init__(self, tokens):
        self.t, self.i = tokens, 0

    def peek(self):
        return self.t[self.i] if self.i < len(self.t) else None

    def next(self):
        token = self.peek()
        self.i += 1
        return token

    def expect(self, token):
        if self.next() != token:
            raise ValueError(token)

    def equation(self):
        sides = [self.side()]
        while self.peek() == "=":
            self.next()
            sides.append(self.side())
        if self.peek() is not None or not any(sides):
            raise ValueError("trailing or empty")
        return tuple(sides)

    def side(self):
        return None if self.peek() in (None, "=") else self.expr()

    def expr(self):
        sign = self.next() if self.peek() in ("+", "-") else "+"
        terms = [(sign, self.term())]
        while self.peek() in ("+", "-"):
            terms.append((self.next(), self.term()))
        if len(terms) == 1 and sign == "+":
            return terms[0][1]
        return ("add", tuple(terms))

    def term(self):
        factors = []
        _product(factors, "*", self.factor())
        while True:
            token = self.peek()
            if token in ("*", "/"):
                self.next()
                _product(factors, token, self.factor())
            # shortcut: "|" không mở nhân ẩn (2|x| phải viết 2.|x|) vì "|" mở và "|" đóng giống nhau; cần thì đếm độ sâu.
            elif isinstance(token, tuple) or token in ("(", "{", "[", "frac", "sqrt"):
                _product(factors, "*", self.power())  # nhân ẩn: 9y, (a)(b)
            else:
                break
        return factors[0][1] if len(factors) == 1 else ("mul", tuple(factors))

    def factor(self):
        if self.peek() == "-":
            self.next()
            return ("add", (("-", self.factor()),))
        return self.power()

    def power(self):
        node = self.atom()
        while self.peek() == "^":
            self.next()
            if self.peek() == "-":
                self.next()
                node = ("pow", node, ("add", (("-", self.atom()),)))
            else:
                node = ("pow", node, self.atom())
        return node

    def atom(self):
        token = self.next()
        if isinstance(token, tuple) and token[0] == "fn":
            power = base = None
            if token[1] == "log" and self.peek() == "_":  # \log_{a} x
                self.next()
                base = self.atom()
            if self.peek() == "^":  # \sin^2 x
                self.next()
                power = self.atom()
            node = ("fn", token[1], self.argument()) + (() if base is None else (base,))
            return node if power is None else ("pow", node, power)
        if isinstance(token, tuple):
            return token
        if token == "|":
            node = self.expr()
            self.expect("|")
            return ("abs", node)
        if token in ("(", "{", "["):
            node = self.expr()
            self.expect({"(": ")", "{": "}", "[": "]"}[token])
            return node
        if token == "frac":
            factors = []
            _product(factors, "*", self.atom())
            _product(factors, "/", self.atom())
            return ("mul", tuple(factors))
        if token == "sqrt":
            index = None
            if self.peek() == "[":
                self.next()
                index = self.expr()
                self.expect("]")
            return ("sqrt", index, self.atom())
        raise ValueError(token)

    def argument(self):
        r"""Đối số của hàm: "(…)", hoặc tích liền sau tới hàm kế tiếp hay dấu +, -: \sin 2x = sin(2x)."""
        if self.peek() == "(":
            return self.atom()
        factors = []
        _product(factors, "*", self.power())
        while (isinstance(self.peek(), tuple) and self.peek()[0] != "fn") or self.peek() in ("{", "frac", "sqrt"):
            _product(factors, "*", self.power())
        return factors[0][1] if len(factors) == 1 else ("mul", tuple(factors))


def parse(s, funcs=False):
    r"""Cây cú pháp của biểu thức đại số, hoặc None nếu ngoài tập hỗ trợ. funcs: đọc thêm hàm, \pi và |…|."""
    try:
        return _Parser(_tokens(s, funcs)).equation()
    except (ValueError, RecursionError):
        return None


def strict_norm(s):
    """Chuỗi LaTeX chuẩn hóa, dùng cho CER và cho công thức parse() không đọc được."""
    s = _clean(s)
    for pattern, repl in ((r"\\[dt]frac", r"\\frac"), (r"\\cdot", "."), (r"\\ast", "*"),
                          (r"\\(?:lvert|rvert|vert|mid)", "|"), (r"\\to", r"\\rightarrow")):
        s = re.sub(pattern + r"(?![a-zA-Z])", repl, s)
    s = re.sub(r"\^\s*\{\s*\\prime\s*\}", "'", s)
    s = re.sub(r"([\^_])\s*(\\[a-zA-Z]+|[^\s{\\])", r"\1{\2}", s)
    return re.sub(r"\s", "", s).replace("{,}", ",")


def _loosen(s):
    return re.sub(r"(?<=\d)\s*(?:\\cdot|\{\s*,\s*\}|[.,])\s*(?=\d)", "*", s)


def compare(label, pred):
    tree = parse(label)
    if tree is None:
        return "ok" if strict_norm(label) == strict_norm(pred) else "wrong"
    if parse(pred) == tree:
        return "ok"
    loose = parse(_loosen(label))
    return "dot" if loose is not None and parse(_loosen(pred)) == loose else "wrong"


def cer(label, pred):
    """Khoảng cách sửa ký tự / độ dài nhãn, sau strict_norm."""
    a, b = strict_norm(label), strict_norm(pred)
    row = list(range(len(b) + 1))
    for i, x in enumerate(a, 1):
        prev, row[0] = row[0], i
        for j, y in enumerate(b, 1):
            prev, row[j] = row[j], min(row[j] + 1, row[j - 1] + 1, prev + (x != y))
    return row[-1] / max(1, len(a))


CASES = [
    # (nhãn, model trả về, kết quả mong đợi)
    ("12 * 13", r"1 2 \times 1 3", "ok"),
    ("270 / 9", r"\frac { 270 } { 9 }", "ok"),
    ("98 / (13 - 6)", r"\frac{98}{(13-6)}", "ok"),
    ("98 / (13 - 6)", r"\frac{98}{13-6}", "ok"),
    ("2/5 * 1/5", r"\frac{2}{5}\cdot\frac{1}{5}", "ok"),
    ("39.8 * 24.5", r"39{,}8\times 24,5", "ok"),
    ("(12 + 3) * (16 - 3)", "(12+3)(16-3)", "ok"),
    ("9y + 4 = 58", r"9 \times y+4=58", "ok"),
    ("sqrt(49) - 19", r"\sqrt{49}-19", "ok"),
    ("sqrt(4) - 5", "s q r t ( 4 ) - 5", "ok"),
    ("y^2 - 49 = 0", r"y ^ { 2 } - 49 = 0 .", "ok"),
    ("9^3 - 6^3", r"9 \wedge 3 - 6 \wedge 3", "ok"),
    ("168 / (15 - 3)", "168:(15-3)", "ok"),
    ("6+4=", r"\[ 6 + 4 = \]", "ok"),
    (r"(A+B)^{2}=A^{2}+2AB+B^{2}", r"\begin{array}{l}(A+B)^{2}=A^{2}\\ +2AB+B^{2}\end{array}", "ok"),
    (r"\int_{0}^{2}2x^{6}=", r"\int _ { 0 } ^ { 2 } 2 x ^ 6 =", "ok"),
    (r"(e^{x})'=e^{x}", r"\left(e^{x}\right)^{\prime}=e^{x}", "ok"),
    (r"\sin^{2}x+\cos^{2}x=1", r"\operatorname { s i n } ^ { 2 } x + \cos ^ { 2 } x = 1", "ok"),
    (r"\int\frac{1}{x}dx", r"\int \dfrac{1}{x} \, \mathrm{d} x", "ok"),
    (r"\begin{cases}x=1\\y=2\end{cases}", r"\begin{cases} x = 1 \\ y = 2 \end{cases}", "ok"),
    # kiểu đầu ra thật của PP-FormulaNet trên data/sample_data
    (r"\int_{0}^{1}x^{2}dx=\frac{1}{3}",
     r"\textstyle { \int } _ { 0 } ^ { 1 } x ^ { 2 } d x = { \frac { 1 } { 3 } }", "ok"),
    (r"x=\frac{-b\pm\sqrt{b^{2}}}{2a}",
     r"\begin{array} { r } { x = \frac { - b \pm \sqrt { b ^ { 2 } } } { 2 a } } \end{array}", "ok"),
    ("270 / 9 = 30", r"{ \frac { 270 } { 9 } = 30 }", "ok"),
    (r"\begin{cases}x=1\\y=2\end{cases}",
     r"\left\{ \begin{array} { l } { x = 1 } \\ { y = 2 } \end{array} \right.", "ok"),
    (r"\begin{cases}x=1\\y=2\end{cases}", r"\begin{cases}x=1\\y=3\end{cases}", "wrong"),
    ("63 * 8", "63.8", "dot"),
    (r"13{,}8\cdot10{,}15", "13,8.10,15", "dot"),
    ("63 * 8", "638", "wrong"),
    ("63 * 8", "504", "wrong"),
    ("12 * 13", r"13\times12", "wrong"),
    ("12 * 13", "12x13", "wrong"),
    ("7^2 - 9^3", "7^{2}-9^{2}", "wrong"),
    ("(38 + 5) + 11", "38+5+11", "wrong"),
    ("1 / (2 + 9)", r"\frac{1}{2}+9", "wrong"),
    (r"\log_{2}8=3", r"\log_{2}8=8", "wrong"),
    ("1+1", "", "wrong"),
    ("1+1", r"\frac{", "wrong"),
    ("1+1", "{" * 5000, "wrong"),
]

if __name__ == "__main__":
    for label, pred, want in CASES:
        got = compare(label, pred)
        assert got == want, (label, pred[:80], got, want)
    assert cer("x+1", "x + 1") == 0 and cer("x+1", "x+7") == 1 / 3 and cer("ab", "") == 1
    assert parse(r"\int x dx") is None
    assert parse(r"\sin x") is None and parse("|x|") is None  # mặc định: như cũ
    assert parse(r"\sin^{2}2x+\ln|x|", funcs=True) == (("add", (
        ("+", ("pow", ("fn", "sin", ("mul", (("*", ("num", "2")), ("*", ("var", "x"))))), ("num", "2"))),
        ("+", ("fn", "ln", ("abs", ("var", "x")))))),)
    assert parse(r"\sin x\cos x", funcs=True) == (("mul", (("*", ("fn", "sin", ("var", "x"))),
                                                           ("*", ("fn", "cos", ("var", "x"))))),)
    print(f"metric: {len(CASES)} case OK")
