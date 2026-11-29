"""Tính biểu thức LaTeX bằng SymPy (lệnh "solve" của service.py). Chạy trực tiếp file này để tự kiểm tra.

solve(latex)  -> {"result": "<LaTeX>"} hoặc {"error": (mã, mô tả)}; mã: unsupported, undefined, too_large.
                 Không eval/sympify chuỗi đầu vào: biểu thức SymPy được dựng từ cây của metric.parse().
Worker        chạy solve() trong tiến trình con; quá giờ thì giết con, model ở tiến trình cha không phải nạp lại.

Hỗ trợ: số học (ra giá trị hoặc so hai vế), biểu thức có chữ (rút gọn), phương trình một ẩn trên tập số thực.
Quy ước: '.' là nhân (trừ "0.5", xem normalize), ',' là dấu thập phân; "số + phân số" viết liền là hỗn số khi
cả ba số đều nguyên dương.
"""
import multiprocessing
import os
import re
import sys
import threading

from metric import parse
from normalize import for_compute

MAX_INPUT = 500
MAX_EXPONENT = 1000
MAX_BITS = 20_000  # lũy thừa số cho kết quả lớn hơn mức này (~6000 chữ số) thì từ chối
LONG = 10**30      # số nguyên lớn hơn mức này hiện dạng gần đúng

# metric.parse() nối các dòng và các số cách nhau bởi lệnh khoảng trắng → từ chối thay vì tính sai.
_UNSUPPORTED = re.compile(r"\\\\|\\begin|&|\d\s*(?:\\q?quad|\\[,;: ]|~)\s*\d")
# Ứng viên hỗn số a\frac{b}{c}. a bắt trọn cả phần thập phân (để "2,5\frac.." không thành hỗn số 5);
# '.' không thuộc số vì là phép nhân; root bắt "\sqrt5\frac..", ở đó 5 là đối số của căn.
_MIXED = re.compile(r"(?P<root>\\sqrt\s*(?:\[[^\]]*\]\s*)?)?"
                    r"(?P<a>\d(?:\s*(?:\{\s*,\s*\}|,)?\s*\d)*)"
                    r"(?:\s|~|\\[,;:! ])*"  # khoảng trắng mảnh giữa a và phân số vẫn là viết liền
                    r"\\[dt]?frac\s*\{(?P<b>\s*\d[\d\s]*)\}\s*\{(?P<c>\s*\d[\d\s]*)\}")
# Như TeX: "\frac13" là 1/3, "x^23" là x² rồi tới 3 (metric.parse() sẽ gộp hai chữ số).
_SHORT_ARGS = ((re.compile(r"(\\[dt]?frac)\s*(\d)\s*(\d)"), r"\1{\2}{\3}"),
               (re.compile(r"(\\[dt]?frac)\s*(\d)\s*(?=\{)"), r"\1{\2}"),
               (re.compile(r"\^\s*(\d)"), r"^{\1}"))

sp = None  # SymPy chỉ nạp ở nơi thật sự tính (tiến trình con)


def _load():
    global sp
    if sp is None:
        import sympy
        sp = sympy


class _Fail(Exception):
    def __init__(self, code, message=""):
        super().__init__(message)
        self.code = code


def _mixed(match):
    """Hỗn số (a, b, c đều nguyên dương) -> "(a+b/c)"; còn lại giữ nguyên, tức là phép nhân."""
    a, b, c = match["a"], match["b"], match["c"]
    if match["root"] or "," in a or not all(re.search("[1-9]", n) for n in (a, b, c)):
        return match.group()
    return rf"({a}+\frac{{{b}}}{{{c}}})"


class _Builder:
    """Cây của metric.parse() -> biểu thức SymPy, ghi lại ẩn, mẫu số và biểu thức dưới căn bậc chẵn."""

    def __init__(self):
        self.names, self.denominators, self.radicands, self.decimal = set(), [], [], False

    def build(self, node):
        kind = node[0]
        if kind == "num":
            if node[1].count(".") > 1:
                raise _Fail("unsupported", node[1])
            self.decimal |= "." in node[1]
            return sp.Rational(node[1])
        if kind == "var":
            self.names.add(node[1])
            return sp.Symbol(node[1], real=True)
        if kind == "add":
            return sp.Add(*[self.build(term) if sign == "+" else -self.build(term) for sign, term in node[1]])
        if kind == "mul":
            out = sp.Integer(1)
            for op, factor in node[1]:
                value = self.build(factor)
                out *= value if op == "*" else self.power(value, sp.Integer(-1))
            return out
        if kind == "pow":
            return self.power(self.build(node[1]), self.build(node[2]))
        if kind == "sqrt":
            index = sp.Integer(2) if node[1] is None else self.build(node[1])
            if not (index.is_Integer and 2 <= index <= 20):
                raise _Fail("unsupported", "root index")
            body = self.build(node[2])
            if index % 2 == 0:
                if body.is_number and body.is_negative:
                    raise _Fail("undefined", "even root of a negative number")
                if body.free_symbols:
                    self.radicands.append(body)
            return sp.real_root(body, index) if body.is_number else sp.root(body, index)
        raise _Fail("unsupported", kind)

    def power(self, base, exponent):
        if exponent.is_number:
            if exponent.is_real is False:
                raise _Fail("undefined", "complex exponent")
            if abs(exponent) > MAX_EXPONENT:
                raise _Fail("too_large", "exponent")
            if base.is_Rational and abs(exponent) * max(abs(base.p).bit_length(), base.q.bit_length()) > MAX_BITS:
                raise _Fail("too_large", "power")
            if exponent.is_negative and base.free_symbols:
                self.denominators.append(base)
        return base**exponent


def _real(value):
    if value.has(sp.zoo, sp.nan, sp.oo, -sp.oo):
        raise _Fail("undefined", "division by zero")
    if value.has(sp.I) or value.is_real is False:
        raise _Fail("undefined", "not a real number")
    return value


def _latex(expr):
    if any(abs(n.p) >= LONG or n.q >= LONG for n in expr.atoms(sp.Rational)):
        raise _Fail("too_large", "huge coefficient")
    text = sp.latex(expr)
    if len(text) > 300:
        raise _Fail("too_large", "long result")
    return text


def _terminating(value):
    """Số hữu tỉ viết hết được bằng tối đa 10 chữ số thập phân, hoặc None."""
    if not value.is_Rational or abs(value) >= LONG or not (value * 10**10).is_Integer:
        return None
    whole, rest = divmod(abs(int(value * 10**10)), 10**10)
    digits = f"{rest:010d}".rstrip("0")
    return ("-" if value < 0 else "") + str(whole) + ("," + digits if digits else "")


def _approx(value):
    """Gần đúng: 4 chữ số sau dấu phẩy; quá lớn hoặc quá nhỏ thì dạng a·10ⁿ."""
    x = sp.re(sp.N(value, 30))
    if x != 0 and not (sp.Float("0.001") <= abs(x) < 10**15):
        exponent = int(sp.floor(sp.log(abs(x), 10)))
        return _approx(x / sp.Integer(10) ** exponent) + r" \cdot 10^{%d}" % exponent
    text = f"{float(x):.4f}".rstrip("0").rstrip(".")
    return ("0" if text == "-0" else text).replace(".", ",")


def _is_plain(value):
    """Viết được chính xác và đủ ngắn để đọc."""
    if value.has(sp.CRootOf, sp.I):
        return False
    if value.is_Rational:
        return abs(value.p) < LONG and value.q < LONG
    return len(sp.latex(value)) <= 80


def _equals(value, decimal):
    """Phần đứng sau vế trái: "= 48", "= \\frac{5}{6} \\approx 0,8333"."""
    if not _is_plain(value):
        return r"\approx " + _approx(value)
    if value.is_Integer:
        return f"= {value}"
    short = _terminating(value)
    if short is None:
        return f"= {sp.latex(value)} " + r"\approx " + _approx(value)
    return f"= {short}" if decimal else f"= {sp.latex(value)} = {short}"


def _item(value, decimal):
    """Một số trong tập nghiệm hoặc phép so sánh."""
    if not _is_plain(value):
        return _approx(value)
    short = _terminating(value)
    return short if decimal and short is not None else sp.latex(value)


def _compare(values, decimal):
    text = _item(values[0], decimal)
    for left, right in zip(values, values[1:]):
        difference = sp.simplify(left - right)
        same = difference == 0 or difference.equals(0) is True
        text += (" = " if same else r" \neq ") + _item(right, decimal)
    return text


def _real_roots(expr, x):
    found = sp.solveset(expr, x, sp.S.Reals)
    if found is sp.S.EmptySet or found == sp.S.Reals or isinstance(found, sp.FiniteSet):
        return found
    if isinstance(found, sp.Complement) and found.args[0] == sp.S.Reals and isinstance(found.args[1], sp.FiniteSet):
        return found
    if expr.is_polynomial(x):  # vd bậc ba có ba nghiệm vô tỉ: solveset trả tập giao, lấy nghiệm số
        return sp.FiniteSet(*sp.real_roots(sp.Poly(expr, x)))
    raise _Fail("unsupported", f"solution set {type(found).__name__}")


def _solve_equation(left, right, builder):
    name = next(iter(builder.names))
    x = sp.Symbol(name, real=True)
    excluded = set()  # giá trị làm mẫu bằng 0 (SymPy có thể đã rút gọn mất)
    for denominator in builder.denominators:
        zeros = _real_roots(denominator, x)
        if zeros == sp.S.Reals:
            raise _Fail("undefined", "denominator is always zero")
        if isinstance(zeros, sp.FiniteSet):
            excluded |= set(zeros)
    found = _real_roots(left - right, x)
    if isinstance(found, sp.Complement):
        excluded |= set(found.args[1])
        found = sp.S.Reals
    if found == sp.S.Reals:
        if builder.radicands:
            raise _Fail("unsupported", "identity with roots")
        if not excluded:
            return name + r" \in \mathbb{R}"
        return r", \; ".join(rf"{name} \neq {_item(v, builder.decimal)}" for v in sorted(excluded, key=sp.default_sort_key))
    roots = [] if found is sp.S.EmptySet else [
        r for r in found
        if not any(sp.simplify(r - bad) == 0 for bad in excluded)
        and not any(sp.re(sp.N(body.subs(x, r), 30)) < -sp.Float("1e-20") for body in builder.radicands)]
    if not roots:
        return name + r" \in \emptyset"
    roots.sort(key=lambda r: sp.re(sp.N(r, 30)))
    if len(roots) == 1:
        return f"{name} {_equals(roots[0], builder.decimal)}"
    if len(roots) > 8:
        raise _Fail("too_large", "too many roots")
    relation = r"\in" if all(_is_plain(r) for r in roots) else r"\approx"
    inside = "; ".join(_item(r, builder.decimal) for r in roots)
    return rf"{name} {relation} \left\{{{inside}\right\}}"


def _solve(latex):
    if len(latex) > MAX_INPUT or _UNSUPPORTED.search(latex):
        raise _Fail("unsupported", "multi-line or too long")
    for pattern, repl in _SHORT_ARGS:
        latex = pattern.sub(repl, latex)
    # for_compute() trước, để "0.5" đã thành "0,5" khi xét hỗn số.
    tree = parse(_MIXED.sub(_mixed, for_compute(latex)))
    if tree is None:
        raise _Fail("unsupported", "cannot read the expression")
    builder = _Builder()
    sides = [_real(builder.build(node)) for node in tree if node is not None]
    if not builder.names:
        values = [_real(sp.simplify(side)) for side in sides]
        return _equals(values[0], builder.decimal) if len(values) == 1 else _compare(values, builder.decimal)
    if len(sides) == 1:
        return "= " + _latex(_real(sp.simplify(sides[0])))
    if len(sides) != 2 or len(builder.names) != 1:
        raise _Fail("unsupported", "only one equation with one unknown")
    return _solve_equation(sides[0], sides[1], builder)


def solve(latex):
    _load()
    try:
        return {"result": _solve(latex)}
    except _Fail as e:
        return {"error": (e.code, str(e))}
    except (NotImplementedError, TypeError, ValueError, ZeroDivisionError) as e:  # SymPy bó tay
        return {"error": ("unsupported", f"{type(e).__name__}: {e}")}
    except (MemoryError, OverflowError, RecursionError) as e:
        return {"error": ("too_large", type(e).__name__)}


def _exit_with_parent():
    """Cha bị giết giữa lúc đang tính thì thoát theo, không để tiến trình mồ côi ngốn CPU mãi."""
    multiprocessing.parent_process().join()
    os._exit(1)


def _worker_main(conn):
    sys.stdout = sys.stderr  # stdout của dịch vụ chỉ dành cho giao thức
    threading.Thread(target=_exit_with_parent, daemon=True).start()
    _load()
    conn.send("ready")
    while True:
        try:
            latex = conn.recv()
        except (EOFError, OSError):  # tiến trình cha đã thoát
            return
        try:
            body = solve(latex)
        except Exception as e:
            body = {"error": ("internal", f"{type(e).__name__}: {e}")}
        conn.send(body)


class Worker:
    """Một tiến trình con giữ sẵn SymPy. Tổng thời gian chờ phải nhỏ hơn hạn 20 s của app."""
    START_TIMEOUT = 4.0

    def __init__(self):
        self.process = self.conn = None
        self.ready = False

    def start(self):
        if self.process is not None and self.process.is_alive():
            return
        self.close()
        self.conn, child = multiprocessing.Pipe()
        self.process = multiprocessing.Process(target=_worker_main, args=(child,), daemon=True)
        self.process.start()
        child.close()
        self.ready = False

    def solve(self, latex, timeout=5.0):
        self.start()
        try:
            if not self.ready:
                if not self.conn.poll(self.START_TIMEOUT):
                    return {"error": ("timeout", "solver is still starting")}
                self.conn.recv()
                self.ready = True
            self.conn.send(latex)
            if not self.conn.poll(timeout):
                self.close()
                return {"error": ("timeout", f"no result in {timeout:g} s")}
            return self.conn.recv()
        except (EOFError, OSError):
            self.close()
            return {"error": ("internal", "solver process died")}

    def close(self):
        if self.process is not None:
            self.process.kill()
            self.process.join(1)
            self.conn.close()
        self.process = self.conn = None


CASES = [
    # (đầu vào, kết quả mong đợi)
    ("2,5.4=10", "10 = 10"),
    ("2,5.4=", "= 10"),
    ("6+4=", "= 10"),
    (r"\[ 38,25+9,75 \]", "= 48"),
    ("0,1+0,2", "= 0,3"),
    ("1/4", r"= \frac{1}{4} = 0,25"),
    (r"\frac{1}{2}+\frac13", r"= \frac{5}{6} \approx 0,8333"),
    ("2+2=5", r"4 \neq 5"),
    ("(12+3).(16-3)", "= 195"),
    (r"\sqrt{8}+\sqrt{2}=", r"= 3 \sqrt{2} \approx 4,2426"),
    (r"\sqrt[3]{-8}", "= -2"),
    (r"5^3-8^2", "= 61"),
    # Hỗn số: chỉ khi a, b, c đều là số nguyên dương viết liền nhau
    (r"5\frac{1}{2}", r"= \frac{11}{2} = 5,5"),
    (r"3\frac25-1\frac{1}{5}=", r"= \frac{11}{5} = 2,2"),
    (r"-1\frac{1}{2}+2", r"= \frac{1}{2} = 0,5"),
    (r"2.5\frac{1}{2}", "= 11"),
    (r"1 0\frac{1}{2}", r"= \frac{21}{2} = 10,5"),
    (r"2\frac{1}{2}x=5", "x = 2"),
    (r"5\,\frac{1}{2}", r"= \frac{11}{2} = 5,5"),
    (r"5~\frac{1}{2}", r"= \frac{11}{2} = 5,5"),
    # Còn lại là phép nhân
    (r"5\frac{x}{2}=10", "x = 4"),
    (r"x\frac{1}{2}=3", "x = 6"),
    (r"5.\frac{1}{2}", r"= \frac{5}{2} = 2,5"),
    (r"2,5\frac{1}{2}", "= 1,25"),
    (r"2{,}5\frac{1}{2}", "= 1,25"),
    (r"5\frac{0}{2}", "= 0"),
    (r"5\frac{1+1}{4}", r"= \frac{5}{2} = 2,5"),
    (r"5\left(\frac{1}{2}\right)", r"= \frac{5}{2} = 2,5"),
    (r"5^{2}\frac{1}{5}", "= 5"),
    (r"\sqrt4\frac{1}{2}", "= 1"),
    ("x+2=5", "x = 3"),
    # "0.5" là số thập phân, kể cả khi model đọc nhầm dấu phẩy thành dấu chấm
    ("0.5x+1=4", "x = 6"),
    (r"0.5\frac{1}{2}", "= 0,25"),
    ("2.0.5=", "= 1"),
    ("10.5=", "= 50"),
    ("8x-16=104", "x = 15"),
    ("3x=2", r"x = \frac{2}{3} \approx 0,6667"),
    ("0,5x=2", "x = 4"),
    ("y^{2}-49=0", r"y \in \left\{-7; 7\right\}"),
    ("x^2-2=0", r"x \in \left\{- \sqrt{2}; \sqrt{2}\right\}"),
    ("x^2+16=0", r"x \in \emptyset"),
    ("x^3-3x+1=0", r"x \approx \left\{-1,8794; 0,3473; 1,5321\right\}"),
    ("x+1=x+2", r"x \in \emptyset"),
    ("x+1=x+1", r"x \in \mathbb{R}"),
    (r"\frac{x}{x}=1", r"x \neq 0"),
    (r"\frac{x^2-1}{x-1}=2", r"x \in \emptyset"),
    (r"(\sqrt{x})^2=-1", r"x \in \emptyset"),
    (r"\sqrt{x}=3", "x = 9"),
    ("2x-3x", "= - x"),
    ("x^23-3x^2", "= 0"),
    (r"9^{999}", r"\approx 1,9"),  # chỉ so phần đầu
]

ERRORS = [
    ("1/0", "undefined"), (r"\sqrt{-4}", "undefined"), (r"\frac{x}{x-x}=1", "undefined"),
    ("9^{9^{9}}", "too_large"), ("((9^{999})^{999})^{999}", "too_large"),
    ("2x+3y=5", "unsupported"), (r"\begin{cases}x=1\\y=2\end{cases}", "unsupported"), (r"75 \\ 9", "unsupported"),
    (r"3 \quad 4", "unsupported"), (r"\int x dx", "unsupported"),
    (r"\sin x", "unsupported"), ("", "unsupported"), ("x+", "unsupported"),
    ("__import__('os')", "unsupported"), ("{" * 400, "unsupported"), ("1" * 600, "unsupported"),
]


def _self_check():
    for latex, want in CASES:
        got = solve(latex)
        text = got.get("result", "")
        assert text.startswith(want) if latex == r"9^{999}" else text == want, (latex, got, want)
    for latex, code in ERRORS:
        got = solve(latex)
        assert got.get("error", ("",))[0] == code, (latex[:40], got, code)
    worker = Worker()
    try:
        assert worker.solve("1+1=") == {"result": "= 2"}
        assert worker.solve("1+1=", timeout=0)["error"][0] == "timeout"
        assert worker.process is None, "tiến trình quá giờ phải bị giết"
        assert worker.solve("2+2=") == {"result": "= 4"}, "gọi sau phải khởi động lại được"
    finally:
        worker.close()
    print(f"solver: {len(CASES)} case, {len(ERRORS)} error case, worker OK")


if __name__ == "__main__":
    _self_check()
