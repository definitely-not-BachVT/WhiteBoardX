"""Tính biểu thức LaTeX bằng SymPy (lệnh "solve" và "graph" của service.py). Chạy trực tiếp file này để tự kiểm tra.

solve(latex)  -> {"result": "<LaTeX>"} hoặc {"error": (mã, mô tả)}; mã: unsupported, undefined, too_large.
graph(latex)  -> các đường cần vẽ dạng cây JSON (app tự tính khi kéo tham số), tham số, giao điểm của hệ.
                 Không eval/sympify chuỗi đầu vào: biểu thức SymPy được dựng từ cây của metric.parse().
Worker        chạy solve() trong tiến trình con; quá giờ thì giết con, model ở tiến trình cha không phải nạp lại.

Hỗ trợ: số học (ra giá trị hoặc so hai vế), biểu thức có chữ (rút gọn), phương trình một ẩn trên tập số thực, và
hệ 2–4 phương trình đa thức bậc ≤ 3 với 1–4 ẩn, viết trong môi trường cases (xem normalize.fix).
Quy ước: '.' là nhân (trừ "0.5", xem normalize), ',' là dấu thập phân; "số + phân số" viết liền là hỗn số khi
cả ba số đều nguyên dương.
"""
import itertools
import math
import multiprocessing
import os
import re
import sys
import threading

from metric import parse
from normalize import fix, for_compute

MAX_INPUT = 500
MAX_EXPONENT = 1000
MAX_BITS = 20_000  # lũy thừa số cho kết quả lớn hơn mức này (~6000 chữ số) thì từ chối
LONG = 10**30      # số nguyên lớn hơn mức này hiện dạng gần đúng
MAX_RESULT = 300   # ký tự LaTeX
MAX_SYSTEM = 4     # số phương trình và số ẩn tối đa của một hệ
MAX_DEGREE = 3     # bậc của mỗi phương trình sau khi quy đồng
# shortcut: hệ bậc 3 nhiều ẩn mà mỗi ẩn có rất nhiều giá trị thực sẽ vượt trần dù ít nghiệm; cần thì lọc dần từng ẩn.
MAX_COMBINATIONS = 5000
DIGITS = 60        # số chữ số khi thử nghiệm của hệ

# Cả công thức là một hệ.
_SYSTEM = re.compile(r"\s*(?:\\\[|\$\$?)?\s*\\begin\{cases\}((?:(?!\\begin|\\end).)*)\\end\{cases\}"
                     r"\s*(?:\\\]|\$\$?)?\s*[.,]?\s*", re.S)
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
        # Ba loại dưới chỉ có khi parse(funcs=True), tức là khi vẽ đồ thị.
        if kind == "fn":
            arg = self.build(node[2])
            if node[1] == "log":  # lớp 12 ở VN: log là cơ số 10, ln là cơ số e
                base = self.build(node[3]) if len(node) > 3 else sp.Integer(10)
                if base.is_number and (base.is_positive is not True or base == 1):
                    raise _Fail("undefined", "logarithm base")
                return sp.log(arg) / sp.log(base)
            return {"sin": sp.sin, "cos": sp.cos, "tan": sp.tan, "cot": sp.cot, "ln": sp.log, "exp": sp.exp}[node[1]](arg)
        if kind == "abs":
            return sp.Abs(self.build(node[1]))
        if kind == "const":
            return sp.pi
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


def _short(text):
    if len(text) > MAX_RESULT:
        raise _Fail("too_large", "long result")
    return text


def _latex(expr):
    if any(abs(n.p) >= LONG or n.q >= LONG for n in expr.atoms(sp.Rational)):
        raise _Fail("too_large", "huge coefficient")
    return _short(sp.latex(expr))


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


def _is_root(poly, values):
    terms = [coefficient * math.prod(v**k for v, k in zip(values, powers)) for powers, coefficient in poly.terms()]
    # Sai số cho phép tỉ lệ với độ lớn các số hạng, để nghiệm rất lớn không bị loại nhầm.
    return abs(sum(terms)) <= sp.Float("1e-30") * max(1, sum(abs(t) for t in terms))


def _numeric(value):
    return sp.re(sp.N(value, DIGITS))


def _polynomial_points(equations, unknowns):
    """Mọi nghiệm thực của hệ phi tuyến. Không dùng solve_poly_system: nó trả rỗng sai khi gặp bậc cao."""
    if not all(p.domain.is_ZZ or p.domain.is_QQ for p in equations):
        raise _Fail("unsupported", "irrational coefficients in a nonlinear system")
    expressions = [p.as_expr() for p in equations]
    basis = sp.groebner(expressions, *unknowns, order="grevlex")
    if basis.exprs == [1]:
        return []
    if not basis.is_zero_dimensional:
        raise _Fail("unsupported", "infinitely many solutions")
    candidates = []  # mỗi ẩn: mọi giá trị thực có thể, lấy từ đa thức chỉ còn ẩn đó
    for x in unknowns:
        order = [u for u in unknowns if u != x] + [x]
        only_x = [g for g in sp.groebner(expressions, *order, order="lex").exprs if g.free_symbols <= {x}]
        candidates.append(list(dict.fromkeys(sp.Poly(only_x[-1], x).real_roots())))
    if math.prod(len(c) for c in candidates) > MAX_COMBINATIONS:
        raise _Fail("too_large", "too many combinations")
    pairs = [[(root, _numeric(root)) for root in roots] for roots in candidates]
    return [tuple(root for root, _ in combo) for combo in itertools.product(*pairs)
            if all(_is_root(p, [number for _, number in combo]) for p in equations)]


def _undefined_at(denominator, unknowns, point):
    exact = all(v.is_Rational for v in point)
    value = denominator.xreplace(dict(zip(unknowns, point if exact else map(_numeric, point))))
    if value.has(sp.zoo, sp.nan):
        return True
    return value == 0 if value.is_Rational else abs(sp.N(value, DIGITS)) < sp.Float("1e-30")


def _points(unknowns, points, decimal):
    """Tập nghiệm của hệ: "(x; y) = (2; 1)", "(x; y) \\in {...}" hoặc "\\in \\emptyset"."""
    def group(items):
        inside = "; ".join(items)
        return inside if len(unknowns) == 1 else rf"\left({inside}\right)"

    label = group(str(x) for x in unknowns)
    if not points:
        return label + r" \in \emptyset"
    if len(points) > 8:
        raise _Fail("too_large", "too many solutions")
    points = sorted(points, key=lambda point: [_numeric(v) for v in point])
    plain = all(_is_plain(v) for point in points for v in point)
    shown = [group(_item(v, decimal) for v in point) for point in points]
    if len(shown) == 1:
        relation = "=" if plain else r"\approx"
        return _short(f"{label} {relation} {shown[0]}")
    relation = r"\in" if plain else r"\approx"
    inside = "; ".join(shown)
    return _short(rf"{label} {relation} \left\{{{inside}\right\}}")


def _solve_system(rows):
    builder, unknowns, points = _system_points(rows)
    if points and any(v.free_symbols for v in points[0]):
        pairs = list(zip(unknowns, points[0]))
        parts = [f"{x} = {_latex(value)}" for x, value in pairs if value != x]
        parts += [rf"{x} \in \mathbb{{R}}" for x, value in pairs if value == x]
        return _short(r", \; ".join(parts))
    return _points(unknowns, points, builder.decimal)


def _system_points(rows):
    """(builder, ẩn, các nghiệm thực). Vô số nghiệm: đúng một bộ còn chứa ẩn tự do."""
    if not 2 <= len(rows) <= MAX_SYSTEM:
        raise _Fail("unsupported", "number of equations")
    builder = _Builder()
    numerators = []
    for row in rows:
        sides = _read(row, builder)
        if len(sides) != 2 or None in sides:
            raise _Fail("unsupported", "every line must be one equation")
        numerators.append(sp.together(sides[0] - sides[1]).as_numer_denom()[0])
    if builder.radicands:
        raise _Fail("unsupported", "roots of unknowns")
    if not 1 <= len(builder.names) <= MAX_SYSTEM:
        raise _Fail("unsupported", "number of unknowns")
    unknowns = [sp.Symbol(name, real=True) for name in sorted(builder.names)]
    equations = []
    for numerator in numerators:
        if not numerator.is_polynomial(*unknowns):
            raise _Fail("unsupported", "not a polynomial equation")
        poly = sp.Poly(numerator, *unknowns)
        if poly.is_zero:
            continue
        if poly.total_degree() > MAX_DEGREE:
            raise _Fail("unsupported", "degree too high")
        equations.append(poly)
    if all(p.total_degree() <= 1 for p in equations):
        found = sp.linsolve([p.as_expr() for p in equations], unknowns) if equations else [tuple(unknowns)]
        points = list(found)  # rỗng, hoặc đúng một bộ (có thể còn ẩn tự do)
        if points and any(v.free_symbols for v in points[0]):
            if builder.denominators:
                raise _Fail("unsupported", "infinitely many solutions with unknown denominators")
            return builder, unknowns, points
    else:
        points = _polynomial_points(equations, unknowns)
    points = [point for point in points
              if not any(_undefined_at(d, unknowns, point) for d in builder.denominators)]
    return builder, unknowns, points


def _read(latex, builder, funcs=False):
    """Một công thức một dòng -> giá trị từng vế (None = vế để trống)."""
    if _UNSUPPORTED.search(latex):
        raise _Fail("unsupported", "multi-line or column layout")
    for pattern, repl in _SHORT_ARGS:
        latex = pattern.sub(repl, latex)
    # for_compute() trước, để "0.5" đã thành "0,5" khi xét hỗn số.
    tree = parse(_MIXED.sub(_mixed, for_compute(latex)), funcs)
    if tree is None:
        raise _Fail("unsupported", "cannot read the expression")
    return [None if node is None else _real(builder.build(node)) for node in tree]


def _solve(latex):
    if len(latex) > MAX_INPUT:
        raise _Fail("unsupported", "too long")
    system = _SYSTEM.fullmatch(fix(latex))
    if system:
        rows = [row for row in system[1].split(r"\\") if row.strip()]
        if len(rows) != 1:
            return _solve_system(rows)
        latex = rows[0]  # ngoặc nhọn quanh một phương trình: giải như phương trình đơn
    builder = _Builder()
    sides = [side for side in _read(latex, builder) if side is not None]
    if not builder.names:
        values = [_real(sp.simplify(side)) for side in sides]
        return _equals(values[0], builder.decimal) if len(values) == 1 else _compare(values, builder.decimal)
    if len(sides) == 1:
        return "= " + _latex(_real(sp.simplify(sides[0])))
    if len(sides) != 2 or len(builder.names) != 1:
        raise _Fail("unsupported", "only one equation with one unknown")
    return _solve_equation(sides[0], sides[1], builder)


MAX_PARAMS = 4   # số thanh kéo tham số
MAX_NODES = 400  # nút cây gửi sang app, cho mọi đường cộng lại
MAX_POINTS = 16
# "f(x) = …" là hàm số theo x, không phải tích f·x.
_FUNCTION_OF_X = re.compile(r"^\s*(?:\\\[|\$\$?)?\s*[a-zA-Z]\s*(?:\\left\s*)?\(\s*x\s*(?:\\right\s*)?\)\s*=")
_NODE_NAMES = None  # kiểu SymPy -> tên phép trong cây; dựng khi đã nạp SymPy


def _tree(expr, count):
    """Biểu thức SymPy -> cây JSON mà app tính được. Ngoài danh sách cho phép thì từ chối, không đoán."""
    global _NODE_NAMES
    if _NODE_NAMES is None:
        _NODE_NAMES = {sp.Add: "add", sp.Mul: "mul", sp.Pow: "pow", sp.sin: "sin", sp.cos: "cos", sp.tan: "tan",
                       sp.cot: "cot", sp.exp: "exp", sp.log: "ln", sp.Abs: "abs"}
    count[0] += 1
    if count[0] > MAX_NODES:
        raise _Fail("too_large", "expression too long")
    if expr.is_number:
        # Mũ hữu tỉ giữ tử/mẫu: app cần biết mẫu lẻ để căn bậc lẻ của số âm vẫn ra số thực.
        if expr.is_Rational and expr.q != 1 and abs(expr.p) < 2**53 and expr.q < 2**53:
            return {"p": int(expr.p), "q": int(expr.q)}
        value = sp.N(expr, 20)
        if value.is_real is not True or value.is_finite is not True or abs(value) > 1e300:
            raise _Fail("undefined", "not a finite real number")
        return {"n": float(value)}
    if expr.is_Symbol:
        return {"v": expr.name}
    if expr.func not in _NODE_NAMES:
        raise _Fail("unsupported", f"cannot draw {expr.func.__name__}")
    return {"op": _NODE_NAMES[expr.func], "args": [_tree(a, count) for a in expr.args]}


def _curves(F, x, y, row, count):
    """Đường của F = 0: các nhánh y = g(x) (bậc theo y ≤ 2), hoặc các đường thẳng đứng x = c khi không có y."""
    numerator = sp.together(F).as_numer_denom()[0]
    if not numerator.has(y):
        if not numerator.is_polynomial(x) or numerator.free_symbols - {x}:
            raise _Fail("unsupported", "vertical lines need a polynomial in x")
        roots = sp.Poly(numerator, x).real_roots()
        if len(roots) > 8:
            raise _Fail("too_large", "too many vertical lines")
        return [{"row": row, "x": float(_numeric(r))} for r in dict.fromkeys(roots)]
    coefficients = sp.Poly(numerator, y).all_coeffs()  # y nằm trong hàm (sin y, √y) -> PolynomialError
    if len(coefficients) == 2:
        branches = [-coefficients[1] / coefficients[0]]
    elif len(coefficients) == 3:
        # shortcut: chỗ hệ số của y² bằng 0 (vd x·y² + y = 1 tại x = 0) bị bỏ trống; cần thì thêm nhánh bậc nhất.
        a, b, c = coefficients
        root = sp.sqrt(sp.expand(b**2 - 4 * a * c))
        branches = [(-b - root) / (2 * a), (-b + root) / (2 * a)]
    else:
        raise _Fail("unsupported", "degree in y above 2")
    return [{"row": row, "y": _tree(branch, count)} for branch in branches]


# Hàm từng khúc: y = \begin{cases} biểu thức & điều kiện \\ … \end{cases}
_PIECEWISE = re.compile(r"\s*(?:\\\[|\$\$?)?\s*(?:y|[a-zA-Z]\s*(?:\\left\s*)?\(\s*x\s*(?:\\right\s*)?\))\s*="
                        r"\s*\\begin\{cases\}((?:(?!\\begin|\\end).)*)\\end\{cases\}\s*(?:\\\]|\$\$?)?\s*[.,]?\s*", re.S)
_BRACED_ARRAY = re.compile(r"\\left\s*\\(?:\{|lbrace)\s*\\begin\{(array|matrix|aligned)\}(?:\s*\{[lcr| ]*\})?(.*?)\\end\{\1\}\s*\\right\s*\.", re.S)
_WHEN = re.compile(r"\\(?:text|mathrm|mbox)\s*\{\s*(?:khi|nếu|với|if|for|when)?\s*\}|\b(?:khi|nếu|với|if|for|when)\b")
_RELATION = re.compile(r"(\\(?:leqslant|geqslant|leq|geq|neq|le|ge|ne|lt|gt)(?![a-zA-Z])|[<>=≤≥≠])")
_RELATIONS = {"leqslant": "<=", "leq": "<=", "le": "<=", "≤": "<=", "geqslant": ">=", "geq": ">=", "ge": ">=",
              "≥": ">=", "neq": "!=", "ne": "!=", "≠": "!=", "lt": "<", "gt": ">"}


def _domains(condition):
    """"0 \\le x < 2" -> [(from, to, from hở, to hở)]; None là vô cực. x ≠ a cho hai khoảng, x = a cho một điểm."""
    parts = _RELATION.split(condition)
    if len(parts) not in (3, 5):
        raise _Fail("unsupported", "piecewise condition")
    x = sp.Symbol("x", real=True)
    sides = []
    for part in parts[::2]:
        value = _read(part, _Builder(), funcs=True)
        if len(value) != 1 or not (value[0] == x or value[0].is_number):
            raise _Fail("unsupported", "piecewise condition")
        sides.append(value[0])
    lo, hi, lo_open, hi_open = None, None, False, False
    for left, sign, right in zip(sides, parts[1::2], sides[1:]):
        sign = _RELATIONS.get(sign.lstrip("\\"), sign)
        if (left == x) == (right == x):
            raise _Fail("unsupported", "piecewise condition")
        if right == x:  # a < x -> x > a
            left, right = right, left
            sign = sign.translate(str.maketrans("<>", "><"))
        at = float(_numeric(right))
        if sign in ("=", "!="):
            if len(sides) != 2:
                raise _Fail("unsupported", "piecewise condition")
            return [(at, at, False, False)] if sign == "=" else [(None, at, False, True), (at, None, True, False)]
        if sign[0] == "<":
            if hi is not None:
                raise _Fail("unsupported", "piecewise condition")
            hi, hi_open = at, sign == "<"
        else:
            if lo is not None:
                raise _Fail("unsupported", "piecewise condition")
            lo, lo_open = at, sign == ">"
    if lo is not None and hi is not None and (lo > hi or lo == hi and (lo_open or hi_open)):
        raise _Fail("undefined", "empty interval")
    return [(lo, hi, lo_open, hi_open)]


def _piecewise(body):
    x, e = sp.Symbol("x", real=True), sp.Symbol("e", real=True)
    curves, names, count = [], set(), [0]
    rows = [row for row in body.split(r"\\") if row.strip()]
    if not 1 <= len(rows) <= 6:
        raise _Fail("unsupported", "number of pieces")
    for row in rows:
        formula, sep, condition = row.partition("&")
        if not sep:  # "x^2 khi x > 0" viết liền
            formula, condition = (_WHEN.split(row, maxsplit=1) + [""])[:2]
        builder = _Builder()
        sides = _read(formula.strip().rstrip(",;"), builder, funcs=True)
        if len(sides) != 1 or sides[0] is None or "y" in builder.names:
            raise _Fail("unsupported", "every piece must be an expression in x")
        names |= builder.names - {"e"}
        tree = _tree(sides[0].subs(e, sp.E), count)
        for lo, hi, lo_open, hi_open in _domains(_WHEN.sub(" ", condition.replace("&", " ")).strip().rstrip(".,;")):
            curve = {"row": 0, "y": tree}
            if lo is not None:
                curve |= {"from": lo, "fromOpen": lo_open}
            if hi is not None:
                curve |= {"to": hi, "toOpen": hi_open}
            curves.append(curve)
    params = sorted(names - {"x"})
    if len(params) > MAX_PARAMS:
        raise _Fail("unsupported", "too many parameters")
    return {"curves": curves, "params": params, "points": []}


def _graph(latex):
    if len(latex) > MAX_INPUT:
        raise _Fail("unsupported", "too long")
    latex = fix(latex)
    pieces = _PIECEWISE.fullmatch(_BRACED_ARRAY.sub(r"\\begin{cases}\2\\end{cases}", latex))
    if pieces:
        return _piecewise(pieces[1])
    system = _SYSTEM.fullmatch(latex)
    rows = [row for row in system[1].split(r"\\") if row.strip()] if system else [latex]
    if not 1 <= len(rows) <= MAX_SYSTEM:
        raise _Fail("unsupported", "number of equations")
    x, y, e = (sp.Symbol(name, real=True) for name in "xye")
    single = len(rows) == 1
    curves, names, count = [], set(), [0]
    for i, row in enumerate(rows):
        builder = _Builder()
        sides = [s.subs(e, sp.E) for s in _read(_FUNCTION_OF_X.sub("y=", row, count=1) if single else row,
                                                builder, funcs=True) if s is not None]
        names |= builder.names - {"e"}  # khi vẽ, e là hằng số Euler
        if single and len(sides) == 1 and not sides[0].has(y):
            if not sides[0].free_symbols:
                raise _Fail("unsupported", "nothing to draw: no x")
            F = y - sides[0]  # biểu thức theo x: vẽ y = biểu thức
        elif len(sides) == 2:
            F = sides[0] - sides[1]
        else:
            raise _Fail("unsupported", "every line must be one equation")
        if single and not F.has(y):
            raise _Fail("unsupported", "an equation in x only: solve it with S")
        curves += _curves(F, x, y, i, count)
    params = sorted(names - {"x", "y"})
    if params and not single:
        raise _Fail("unsupported", "systems are drawn only in x and y")
    if len(params) > MAX_PARAMS:
        raise _Fail("unsupported", "too many parameters")
    points = []
    if not single:  # giao điểm: dùng đúng cách giải hệ của phím S; giải không được thì chỉ vẽ đường
        try:
            _, unknowns, found = _system_points(rows)
            if [str(u) for u in unknowns] == ["x", "y"] and not (found and found[0][0].free_symbols | found[0][1].free_symbols):
                points = sorted([float(_numeric(a)), float(_numeric(b))] for a, b in found)[:MAX_POINTS]
        except (_Fail, NotImplementedError, TypeError, ValueError, ZeroDivisionError,
                sp.polys.polyerrors.BasePolynomialError):
            pass
    return {"curves": curves, "params": params, "points": points}


def _guarded(compute, latex):
    _load()
    try:
        return compute(latex)
    except _Fail as e:
        return {"error": (e.code, str(e))}
    except (NotImplementedError, TypeError, ValueError, ZeroDivisionError,
            sp.polys.polyerrors.BasePolynomialError) as e:  # SymPy bó tay
        return {"error": ("unsupported", f"{type(e).__name__}: {e}")}
    except (MemoryError, OverflowError, RecursionError) as e:
        return {"error": ("too_large", type(e).__name__)}


def graph(latex):
    """{"curves": [{"row", "y": cây} | {"row", "x": số}], "params": [...], "points": [[x, y]...]} hoặc {"error"}."""
    return _guarded(_graph, latex)


def solve(latex):
    return _guarded(lambda text: {"result": _solve(text)}, latex)


MAX_TABLE_DEGREE = 8  # bậc tử/mẫu của y và y'
MAX_TABLE_POINTS = 6  # số điểm y' = 0 và điểm không xác định


def _cell(value, decimal):
    """Một số trong ô bảng; không viết chính xác được thì ghi rõ là gần đúng."""
    return _item(value, decimal) if _is_plain(value) else r"\approx " + _approx(value)


def _limit(value, decimal):
    return {sp.oo: r"+\infty", -sp.oo: r"-\infty"}.get(value) or _cell(value, decimal)


def _side(f, x, at, direction, decimal, pole):
    """Giới hạn một phía tại điểm không xác định. Không phải cực của f đã rút gọn thì là điểm bị bỏ (vd (x²−1)/(x−1)
    tại 1), giới hạn hữu hạn; còn lại là ±∞, đọc dấu ngay sát điểm đó."""
    if not pole:
        return _cell(_real(sp.simplify(f.subs(x, at))), decimal)
    near = sp.N(at, 60) + direction * sp.Float("1e-25", 60)
    return r"+\infty" if sp.N(f.subs(x, near), 60) > 0 else r"-\infty"


def _table(latex):
    if len(latex) > MAX_INPUT:
        raise _Fail("unsupported", "too long")
    latex = fix(latex)
    if _SYSTEM.fullmatch(latex):
        raise _Fail("unsupported", "a variation table needs one function")
    builder = _Builder()
    x, y = sp.Symbol("x", real=True), sp.Symbol("y", real=True)
    sides = [s for s in _read(_FUNCTION_OF_X.sub("y=", latex, count=1), builder, funcs=True) if s is not None]
    if len(sides) == 2 and sides[0] == y and not sides[1].has(y):
        f = sides[1]
    elif len(sides) == 1 and not sides[0].has(y):
        f = sides[0]
    else:
        raise _Fail("unsupported", "write y = f(x)")
    if not f.has(x):
        raise _Fail("unsupported", "constant function")
    if f.free_symbols != {x}:
        raise _Fail("unsupported", "a function of x only, without parameters")
    if not f.is_rational_function(x):
        raise _Fail("unsupported", "only polynomials and rational functions")
    # Miền xác định lấy từ mẫu trước khi rút gọn: (x²−1)/(x−1) vẫn không xác định tại 1.
    denominator = sp.fraction(sp.together(f))[1]
    f = sp.cancel(f)
    d = sp.cancel(sp.diff(f, x))
    d_numerator, d_denominator = sp.fraction(d)
    if max(sp.degree(sp.fraction(f)[0], x), sp.degree(denominator, x), sp.degree(d_numerator, x)) > MAX_TABLE_DEGREE:
        raise _Fail("too_large", "degree too high")
    if d == 0:
        raise _Fail("unsupported", "constant function")
    zeros = sp.Poly(d_numerator, x).real_roots()
    poles = sp.Poly(denominator, x).real_roots() if denominator.has(x) else []
    reduced = sp.fraction(f)[1]
    special = []  # (x, "0" | "||"), tăng dần; trùng nhau (so bằng số) thì giữ điểm không xác định
    for at, kind in sorted([(r, "0") for r in zeros] + [(r, "||") for r in poles], key=lambda item: sp.N(item[0], 30)):
        if special and abs(sp.N(at - special[-1][0], 50)) < sp.Float("1e-30"):
            special[-1] = (special[-1][0], "||") if "||" in (kind, special[-1][1]) else special[-1]
        else:
            special.append((at, kind))
    if len(special) > MAX_TABLE_POINTS:
        raise _Fail("too_large", "too many critical points")

    decimal = builder.decimal
    columns = [{"x": r"-\infty", "y": _limit(sp.limit(f, x, -sp.oo), decimal)}]
    for at, kind in special:
        column = {"x": _cell(at, decimal), "d": kind}
        if kind == "0":
            column["y"] = _cell(_real(sp.simplify(f.subs(x, at))), decimal)
        else:
            # So bằng số: nghiệm CRootOf của hai đa thức khác nhau không so bằng nhau được.
            pole = abs(sp.N(reduced.subs(x, at), 50)) < sp.Float("1e-30")
            column["left"], column["right"] = _side(f, x, at, -1, decimal, pole), _side(f, x, at, 1, decimal, pole)
        columns.append(column)
    columns.append({"x": r"+\infty", "y": _limit(sp.limit(f, x, sp.oo), decimal)})

    # Dấu y' trên mỗi khoảng: thử tại một điểm bên trong (giữa hai điểm, hoặc cách mút hữu hạn 1 đơn vị).
    marks = [sp.N(at, 30) for at, _ in special]
    tests = [marks[0] - 1] + [(a + b) / 2 for a, b in zip(marks, marks[1:])] + [marks[-1] + 1] if marks else [0]
    signs = ["+" if sp.N(d.subs(x, t), 30) > 0 else "-" for t in tests]
    derivative = sp.expand(d_numerator) if d_denominator == 1 else sp.expand(d_numerator) / sp.factor(d_denominator)
    return {"derivative": _latex(derivative), "columns": columns, "signs": signs}


def table(latex):
    """Bảng biến thiên của y = f(x) (đa thức, phân thức): {"derivative", "columns", "signs"} hoặc {"error"}."""
    return _guarded(_table, latex)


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
            op, latex = conn.recv()
        except (EOFError, OSError):  # tiến trình cha đã thoát
            return
        try:
            body = {"graph": graph, "table": table}.get(op, solve)(latex)
        except Exception as e:
            body = {"error": ("internal", f"{type(e).__name__}: {e}")}
        conn.send(body)


class Worker:
    """Một tiến trình con giữ sẵn SymPy. Tổng thời gian chờ phải nhỏ hơn hạn 20 s của app."""
    START_TIMEOUT = 12.0  # lần chạy đầu trên máy mới (trình diệt virus quét) mất vài giây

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
        return self.call("solve", latex, timeout)

    def graph(self, latex, timeout=5.0):
        return self.call("graph", latex, timeout)

    def table(self, latex, timeout=5.0):
        return self.call("table", latex, timeout)

    def call(self, op, latex, timeout):
        self.start()
        try:
            if not self.ready:
                if not self.conn.poll(self.START_TIMEOUT):
                    return {"error": ("timeout", "solver is still starting")}
                self.conn.recv()
                self.ready = True
            self.conn.send((op, latex))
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
    # Hệ phương trình. Hai dòng đầu là đầu ra thật của TexTeller, sau khi app bỏ \[ \].
    (r"\{\begin{matrix}\frac{999+2x}{6y}=100^{2}\\ 2x+3y=572\end{matrix}",
     r"\left(x; y\right) = \left(\frac{11439001}{40002}; \frac{1571}{60003}\right)"),
    (r"\left\{\begin{aligned} & 8x+y=75\\ & 9x+2y=3x+5\end{aligned}\right.",
     r"\left(x; y\right) = \left(\frac{29}{2}; -41\right)"),
    (r"\[\begin{cases}x+y=5\\ x-y=1\end{cases}\]", r"\left(x; y\right) = \left(3; 2\right)"),
    (r"\begin{cases}x=1\\y=2\end{cases}", r"\left(x; y\right) = \left(1; 2\right)"),
    (r"\begin{cases}0,5x+y=4\\ x-2.y=0\end{cases}", r"\left(x; y\right) = \left(4; 2\right)"),
    (r"\begin{cases}0.5x=1,25\\ y=2.x\end{cases}", r"\left(x; y\right) = \left(2,5; 5\right)"),
    (r"\begin{cases}x=2\frac12\\ y=x\end{cases}",
     r"\left(x; y\right) = \left(\frac{5}{2}; \frac{5}{2}\right)"),
    (r"\begin{cases}\frac{x}{2}+\frac{y}{3}=4\\ x-y=3\end{cases}", r"\left(x; y\right) = \left(6; 3\right)"),
    (r"\begin{cases}\frac{1}{x}+\frac{1}{y}=\frac{5}{6}\\ x+y=5\end{cases}",
     r"\left(x; y\right) \in \left\{\left(2; 3\right); \left(3; 2\right)\right\}"),
    (r"\begin{cases}x+y=5\\ x.y=6\end{cases}",
     r"\left(x; y\right) \in \left\{\left(2; 3\right); \left(3; 2\right)\right\}"),
    (r"\begin{cases}x^{2}+y^{2}=25\\ x-y=1\end{cases}",
     r"\left(x; y\right) \in \left\{\left(-3; -4\right); \left(4; 3\right)\right\}"),
    (r"\begin{cases}x^2+y^2=2\\ x+y=2\end{cases}", r"\left(x; y\right) = \left(1; 1\right)"),
    (r"\begin{cases}x^2+y^2=1\\ x=y\end{cases}",
     r"\left(x; y\right) \in \left\{\left(- \frac{\sqrt{2}}{2}; - \frac{\sqrt{2}}{2}\right); "
     r"\left(\frac{\sqrt{2}}{2}; \frac{\sqrt{2}}{2}\right)\right\}"),
    (r"\begin{cases}y=x^3\\ y=4x\end{cases}",
     r"\left(x; y\right) \in \left\{\left(-2; -8\right); \left(0; 0\right); \left(2; 8\right)\right\}"),
    (r"\begin{cases}y=x^3-3x\\ y=-1\end{cases}",
     r"\left(x; y\right) \approx \left\{\left(-1,8794; -1\right); \left(0,3473; -1\right); "
     r"\left(1,5321; -1\right)\right\}"),
    (r"\begin{cases}x=1000000000\\ y=x^3\end{cases}",
     r"\left(x; y\right) = \left(1000000000; 1000000000000000000000000000\right)"),
    (r"\begin{cases}x^3-x-10^{29}=0\\ y=10^{9}x^3\end{cases}",
     r"\left(x; y\right) \approx \left(4641588833,6"),  # chỉ so phần đầu; số hạng cỡ 10^38
    (r"\begin{cases}x^2+y^2=-1\\ x=y\end{cases}", r"\left(x; y\right) \in \emptyset"),
    (r"\begin{cases}x+y=1\\ 2x+2y=3\end{cases}", r"\left(x; y\right) \in \emptyset"),
    (r"\begin{cases}x+y=1\\ 2x+2y=2\end{cases}", r"x = 1 - y, \; y \in \mathbb{R}"),
    (r"\begin{cases}x=x\\ y=y\end{cases}", r"x \in \mathbb{R}, \; y \in \mathbb{R}"),
    (r"\begin{cases}x+y+z=6\\ x-y=0\\ z=3\end{cases}",
     r"\left(x; y; z\right) = \left(\frac{3}{2}; \frac{3}{2}; 3\right)"),
    (r"\begin{cases}a+b=3\\ b+c=5\\ c+d=7\\ d=4\end{cases}",
     r"\left(a; b; c; d\right) = \left(1; 2; 3; 4\right)"),
    (r"\begin{cases}x^2=4\\ x=2\end{cases}", "x = 2"),
    (r"\begin{cases}x=1\\ x=2\end{cases}", r"x \in \emptyset"),
    (r"\begin{cases}\sqrt{2}x+y=1\\ y=1\end{cases}", r"\left(x; y\right) = \left(0; 1\right)"),
    # Nghiệm làm mẫu bằng 0 bị loại
    (r"\begin{cases}\frac{x^2-1}{x-1}=y\\ y=2\end{cases}", r"\left(x; y\right) \in \emptyset"),
    (r"\begin{cases}\frac{y}{x}=0\\ x=y\end{cases}", r"\left(x; y\right) \in \emptyset"),
    (r"\begin{cases}\frac{y}{x-1}=0\\ x^2+y^2=1\end{cases}", r"\left(x; y\right) = \left(-1; 0\right)"),
    (r"\begin{cases}x+2=5\end{cases}", "x = 3"),
]

ERRORS = [
    ("1/0", "undefined"), (r"\sqrt{-4}", "undefined"), (r"\frac{x}{x-x}=1", "undefined"),
    ("9^{9^{9}}", "too_large"), ("((9^{999})^{999})^{999}", "too_large"),
    ("2x+3y=5", "unsupported"), (r"\begin{matrix}x=1\\y=2\end{matrix}", "unsupported"), (r"75 \\ 9", "unsupported"),
    (r"3 \quad 4", "unsupported"), (r"\int x dx", "unsupported"),
    (r"\sin x", "unsupported"), ("", "unsupported"), ("x+", "unsupported"),
    ("__import__('os')", "unsupported"), ("{" * 400, "unsupported"), ("1" * 600, "unsupported"),
    *((rf"\begin{{cases}}{body}\end{{cases}}", code) for body, code in (
        ("", "unsupported"),
        (r"x^4=1\\ y=x", "unsupported"), (r"x^3y=1\\ x=1", "unsupported"),
        (r"x=1\\ y=1\\ z=1\\ x=y\\ y=z", "unsupported"), (r"a+b+c+d+f=1\\ a=1", "unsupported"),
        (r"1=1\\ 2=2", "unsupported"), (r"\sqrt{x}+y=1\\ y=0", "unsupported"), (r"2^x=4\\ y=1", "unsupported"),
        (r"x=1 & x>0\\ y=2", "unsupported"), (r"x=1 & 2\\ y=2", "unsupported"),
        (r"x=3 \quad 4\\ y=2", "unsupported"), (r"x>1\\ y=2", "unsupported"),
        (r"x+1\\ y=2", "unsupported"), (r"x=\\ y=2", "unsupported"), (r"x=y=1\\ y=2", "unsupported"),
        (r"xy=1\\ 2xy=2", "unsupported"), (r"\frac{x}{y}=1\\ x=y", "unsupported"),
        (r"x^2=\sqrt{2}\\ y=x", "unsupported"),
        (r"x^3=x\\ y^3=y", "too_large"), (r"x^{9999}=1\\ y=1", "too_large"),
        (r"x=\frac{1}{0}\\ y=1", "undefined"))),
]


def _value(tree, env):
    """Tính cây của graph() tại một điểm: mẫu cho bộ tính bên app (C#). NaN = không xác định."""
    if "n" in tree:
        return tree["n"]
    if "p" in tree:
        return tree["p"] / tree["q"]
    if "v" in tree:
        return env[tree["v"]]
    args = [_value(a, env) for a in tree["args"]]
    op = tree["op"]
    try:
        if op == "add":
            return math.fsum(args)
        if op == "mul":
            return math.prod(args)
        if op == "pow":
            base, exponent = args
            q = tree["args"][1].get("q", 1)
            if base < 0 and q % 2 == 1 and q > 1:  # căn bậc lẻ của số âm: số thực
                return (-1) ** tree["args"][1]["p"] * abs(base) ** exponent
            return base ** exponent if base >= 0 or exponent == int(exponent) else math.nan
        if op == "abs":
            return abs(args[0])
        if op == "cot":
            return 1 / math.tan(args[0])
        return {"sin": math.sin, "cos": math.cos, "tan": math.tan, "exp": math.exp, "ln": math.log}[op](args[0])
    except (ValueError, ZeroDivisionError, OverflowError):
        return math.nan


GRAPHS = [
    # (đầu vào, tham số, số đường, [(x, tham số, các giá trị y mong đợi theo thứ tự đường)], giao điểm)
    ("y=x^2", [], 1, [(3, {}, [9])], []),
    (r"f(x)=\frac{1}{x}", [], 1, [(2, {}, [0.5])], []),
    (r"\[y=2x+1\]", [], 1, [(1, {}, [3])], []),
    ("2x+1", [], 1, [(1, {}, [3])], []),
    ("y=ax^2+bx+c", ["a", "b", "c"], 1, [(2, {"a": 1, "b": 0, "c": 1}, [5])], []),
    ("x^2+y^2=25", [], 2, [(3, {}, [-4, 4]), (6, {}, [math.nan, math.nan])], []),
    ("x^2+y^2=r^2", ["r"], 2, [(0, {"r": 2}, [-2, 2])], []),
    ("xy=1", [], 1, [(4, {}, [0.25])], []),
    (r"y=\sin x", [], 1, [(math.pi / 2, {}, [1])], []),
    (r"y=\sin^{2}x+\cos^{2}x", [], 1, [(0.7, {}, [1])], []),
    (r"y=\ln|x|", [], 1, [(-math.e, {}, [1])], []),
    (r"y=\log x", [], 1, [(100, {}, [2])], []),
    (r"y=e^{x}", [], 1, [(1, {}, [math.e])], []),
    (r"y=\sqrt[3]{x}", [], 1, [(-8, {}, [-2])], []),
    (r"y=\sqrt{x}", [], 1, [(-1, {}, [math.nan]), (4, {}, [2])], []),
    (r"y=2\pi x", [], 1, [(1, {}, [2 * math.pi])], []),
    (r"y=\tan x", [], 1, [(math.pi / 4, {}, [1])], []),
    ("y=2", [], 1, [(5, {}, [2])], []),
    (r"y=\log_2 x", [], 1, [(8, {}, [3])], []),
    (r"y=\log_{\frac{1}{2}}(x+1)", [], 1, [(3, {}, [-2])], []),
    (r"y=\log_a x", ["a"], 1, [(9, {"a": 3}, [2])], []),
    (r"y=2\log_{3}^{2}x+1", [], 1, [(9, {}, [9])], []),
    (r"\begin{cases}x+y=5\\ x-y=1\end{cases}", [], 2, [(0, {}, [5, -1])], [[3, 2]]),
    (r"\begin{cases}x^2+y^2=25\\ x-y=1\end{cases}", [], 3, [(0, {}, [-5, 5, -1])], [[-3, -4], [4, 3]]),
    (r"\begin{cases}y=\sin x\\ y=0\end{cases}", [], 2, [(0, {}, [0, 0])], []),  # giải không được: không có giao điểm
]

PIECEWISE = [  # (đầu vào, [(from, to, from hở, to hở)])
    (r"y=\begin{cases}x^2&x\ge 0\\ -x&x<0\end{cases}", [(0, None, False, False), (None, 0, False, True)]),
    (r"$f(x)=\begin{cases}x^2+1, & \text{khi } x\geq 1\\ ax & \text{nếu } x<1\end{cases}$", [(1, None, False, False), (None, 1, False, True)]),
    (r"y=\left\{\begin{array}{ll}x&0\leqslant x<\frac{5}{2}\\ 2&x=3\end{array}\right.", [(0, 2.5, False, True), (3, 3, False, False)]),
    (r"y=\begin{cases}\frac{\sin x}{x}&x\ne 0\\ 1&x=0\end{cases}", [(None, 0, False, True), (0, None, True, False), (0, 0, False, False)]),
    (r"y=\begin{cases}1 khi x>-1\\ 0 khi -1 \ge x\end{cases}", [(-1, None, True, False), (None, -1, False, False)]),
]

GRAPH_ERRORS = [
    ("x+2=5", "unsupported"), ("5", "unsupported"), ("2+3=", "unsupported"), ("y^3=x", "unsupported"),
    (r"\sin y=x", "unsupported"), ("y=a+b+c+d+f", "unsupported"), (r"y=\int x", "unsupported"),
    (r"\begin{cases}y=ax\\ y=1\end{cases}", "unsupported"), (r"\begin{cases}a+b=1\\ a-b=0\end{cases}", "unsupported"),
    (r"\begin{cases}y^3=x\\ y=1\end{cases}", "unsupported"), ("y=x+", "unsupported"), (r"y=\frac{1}{0}", "undefined"),
    (r"y=\log_1 x", "undefined"), (r"y=\log_{-2} x", "undefined"), (r"y=\sin_2 x", "unsupported"),
    (r"y=\begin{cases}x&x+1>0\\ 1&x<0\end{cases}", "unsupported"), (r"y=\begin{cases}x\\ 1&x<0\end{cases}", "unsupported"),
    (r"y=\begin{cases}x&2<x<1\end{cases}", "undefined"), (r"y=\begin{cases}x&0<x>1\end{cases}", "unsupported"),
]


I = r"\infty"
TABLES = [
    # (đầu vào, y', [(x, y' tại đó hoặc None ở mút, y hoặc (trái, phải))], dấu y' trên từng khoảng)
    ("y=x^3-3x", "3 x^{2} - 3", [("-" + I, None, "-" + I), ("-1", "0", "2"), ("1", "0", "-2"), ("+" + I, None, "+" + I)],
     "+-+"),
    ("y=x^4-2x^2", "4 x^{3} - 4 x",
     [("-" + I, None, "+" + I), ("-1", "0", "-1"), ("0", "0", "0"), ("1", "0", "-1"), ("+" + I, None, "+" + I)], "-+-+"),
    (r"y=\frac{x+1}{x-1}", r"- \frac{2}{\left(x - 1\right)^{2}}",
     [("-" + I, None, "1"), ("1", "||", ("-" + I, "+" + I)), ("+" + I, None, "1")], "--"),
    (r"f(x)=\frac{x^2+1}{x}", r"\frac{x^{2} - 1}{x^{2}}",
     [("-" + I, None, "-" + I), ("-1", "0", "-2"), ("0", "||", ("-" + I, "+" + I)), ("1", "0", "2"), ("+" + I, None, "+" + I)],
     "+--+"),
    (r"y=\frac{1}{x^2}", r"- \frac{2}{x^{3}}", [("-" + I, None, "0"), ("0", "||", ("+" + I, "+" + I)), ("+" + I, None, "0")],
     "+-"),
    ("y=x^3", "3 x^{2}", [("-" + I, None, "-" + I), ("0", "0", "0"), ("+" + I, None, "+" + I)], "++"),  # y' = 0 không đổi dấu
    ("2x+1", "2", [("-" + I, None, "-" + I), ("+" + I, None, "+" + I)], "+"),
    (r"y=\frac{x^2-1}{x-1}", "1", [("-" + I, None, "-" + I), ("1", "||", ("2", "2")), ("+" + I, None, "+" + I)], "++"),
    ("y=x^3-2x", "3 x^{2} - 2", [("-" + I, None, "-" + I), (r"- \frac{\sqrt{6}}{3}", "0", r"\frac{4 \sqrt{6}}{9}"),
                                 (r"\frac{\sqrt{6}}{3}", "0", r"- \frac{4 \sqrt{6}}{9}"), ("+" + I, None, "+" + I)], "+-+"),
    ("y=x^3-x-1", "3 x^{2} - 1", [("-" + I, None, "-" + I), (r"- \frac{\sqrt{3}}{3}", "0", r"-1 + \frac{2 \sqrt{3}}{9}"),
                                  (r"\frac{\sqrt{3}}{3}", "0", r"-1 - \frac{2 \sqrt{3}}{9}"), ("+" + I, None, "+" + I)], "+-+"),
]

TABLE_ERRORS = [
    (r"y=\sin x", "unsupported"), ("y=ax^2", "unsupported"), ("x+2=5", "unsupported"), ("y=5", "unsupported"),
    (r"y=\sqrt{x}", "unsupported"), ("y=x^9", "too_large"), (r"\begin{cases}y=x\\ y=1\end{cases}", "unsupported"),
    ("y=x+", "unsupported"), (r"y=\frac{1}{0}", "undefined"), ("y^2=x", "unsupported"),
    ("y=(x^2-1)(x^2-4)(x^2-9)(x^2-16)", "too_large"),
]


def _table_check():
    for latex, derivative, columns, signs in TABLES:
        got = table(latex)
        assert "error" not in got and got["derivative"] == derivative and "".join(got["signs"]) == signs, (latex, got)
        want = []
        for x, d, y in columns:
            column = {"x": x} if d is None else {"x": x, "d": d}
            column.update({"left": y[0], "right": y[1]} if isinstance(y, tuple) else {"y": y})
            want.append(column)
        assert got["columns"] == want, (latex, got["columns"], want)
    for latex, code in TABLE_ERRORS:
        got = table(latex)
        assert got.get("error", ("",))[0] == code, (latex, got, code)


def _graph_check():
    for latex, params, n, samples, points in GRAPHS:
        got = graph(latex)
        assert "error" not in got, (latex, got)
        assert got["params"] == params and len(got["curves"]) == n, (latex, got)
        for x, env, want in samples:
            values = [c["x"] if "x" in c else _value(c["y"], {"x": x, **env}) for c in got["curves"]]
            assert all(math.isnan(a) if math.isnan(b) else math.isclose(a, b, rel_tol=1e-9, abs_tol=1e-9)
                       for a, b in zip(values, want)), (latex, x, values, want)
        assert len(got["points"]) == len(points) and all(
            math.isclose(a, b, abs_tol=1e-9) for p, q in zip(got["points"], points) for a, b in zip(p, q)), (latex, got)
    vertical = graph(r"\begin{cases}x=2\\ y=x^2\end{cases}")
    assert vertical["curves"][0] == {"row": 0, "x": 2.0} and vertical["points"] == [[2.0, 4.0]], vertical
    for latex, want in PIECEWISE:
        got = graph(latex)
        assert "error" not in got and [(c.get("from"), c.get("to"), c.get("fromOpen", False), c.get("toOpen", False))
                                       for c in got["curves"]] == want, (latex, got)
    for latex, code in GRAPH_ERRORS:
        got = graph(latex)
        assert got.get("error", ("",))[0] == code, (latex, got, code)


def _self_check():
    _graph_check()
    _table_check()
    prefix_only = {r"9^{999}", r"\begin{cases}x^3-x-10^{29}=0\\ y=10^{9}x^3\end{cases}"}
    for latex, want in CASES:
        got = solve(latex)
        text = got.get("result", "")
        assert text.startswith(want) if latex in prefix_only else text == want, (latex, got, want)
    for latex, code in ERRORS:
        got = solve(latex)
        assert got.get("error", ("",))[0] == code, (latex[:40], got, code)
    worker = Worker()
    try:
        assert worker.solve("1+1=") == {"result": "= 2"}
        assert worker.solve("1+1=", timeout=0)["error"][0] == "timeout"
        assert worker.process is None, "tiến trình quá giờ phải bị giết"
        assert worker.solve("2+2=") == {"result": "= 4"}, "gọi sau phải khởi động lại được"
        assert worker.graph("y=x")["curves"] == [{"row": 0, "y": {"v": "x"}}]
        assert worker.table("y=x^2")["signs"] == ["-", "+"]
    finally:
        worker.close()
    print(f"solver: {len(CASES)} case, {len(ERRORS)} error case, {len(GRAPHS) + 1 + len(PIECEWISE)} graph, "
          f"{len(GRAPH_ERRORS)} graph error, {len(TABLES)} table, {len(TABLE_ERRORS)} table error, worker OK")


if __name__ == "__main__":
    _self_check()
