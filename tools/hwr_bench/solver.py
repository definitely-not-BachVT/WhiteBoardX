"""Tính biểu thức LaTeX bằng SymPy (lệnh "solve" và "graph" của service.py). Chạy trực tiếp file này để tự kiểm tra.

solve(latex)  -> {"result": "<LaTeX>"} hoặc {"error": (mã, mô tả)}; mã: unsupported, undefined, too_large.
steps(latex)  -> {"result": lời giải nhiều dòng trong môi trường aligned}, dòng cuối là đáp án của solve().
table(latex)  -> bảng biến thiên của y = f(x), hoặc bảng xét dấu nếu latex là bất phương trình.
graph(latex)  -> các đường cần vẽ dạng cây JSON (app tự tính khi kéo tham số), tham số, giao điểm của hệ.
                 Không eval/sympify chuỗi đầu vào: biểu thức SymPy được dựng từ cây của metric.parse().
Worker        chạy solve() trong tiến trình con; quá giờ thì giết con, model ở tiến trình cha không phải nạp lại.

Hỗ trợ: số học, kể cả sin, cos, tan, cot, ln, log, π, e (ra giá trị hoặc so hai vế), biểu thức có chữ (rút gọn), phương
trình một ẩn trên tập số thực (đa thức, phân thức, căn, mũ, logarit, lượng giác), có thể kèm khoảng ", x \\in [a; b]", bất
phương trình một ẩn cùng các loại đó (lượng giác thì phải kèm khoảng hữu hạn), và hệ 2–4 phương trình đa thức bậc ≤ 3 với 1–4 ẩn, viết trong môi trường cases (xem normalize.fix).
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
from normalize import INEQUALITY, fix, for_compute, relation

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
        self.constraints = []  # điều kiện xác định cho bảng biến thiên: (biểu thức, ">0" | ">=0" | "!=" | "odd"), trong trước ngoài sau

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
            if body.free_symbols:
                self.constraints.append((body, "odd" if index % 2 else ">=0"))
            return sp.real_root(body, index) if body.is_number else sp.root(body, index)
        # Ba loại dưới chỉ có khi parse(funcs=True), tức là khi vẽ đồ thị.
        if kind == "fn":
            arg = self.build(node[2])
            if node[1] == "log":  # lớp 12 ở VN: log là cơ số 10, ln là cơ số e
                base = self.build(node[3]) if len(node) > 3 else sp.Integer(10)
                self.constraints += [(arg, ">0"), (base, ">0"), (base - 1, "!=")]
                if base.is_number and (base.is_positive is not True or base == 1):
                    raise _Fail("undefined", "logarithm base")
                return sp.log(arg) / sp.log(base)
            if node[1] == "ln":
                self.constraints.append((arg, ">0"))
            if node[1] in ("tan", "cot"):
                self.constraints.append(((sp.cos if node[1] == "tan" else sp.sin)(arg), "!="))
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
                self.constraints.append((base, "!="))
        if not exponent.is_Integer and (base.free_symbols or exponent.free_symbols):
            self.constraints.append((base, ">0"))  # mũ không nguyên hoặc có ẩn: cơ số phải dương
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


def _plus_first(expr):
    """Như sp.latex, nhưng tổng siêu việt hoặc có căn bắt đầu bằng số hạng dương: "e^{x} - 2 x" thay cho "- 2 x + e^{x}"."""
    from sympy.printing.latex import LatexPrinter

    class Printer(LatexPrinter):
        def _as_ordered_terms(self, value, order=None):
            terms = list(super()._as_ordered_terms(value, order))
            if not value.is_polynomial():
                terms.insert(0, terms.pop(next((i for i, v in enumerate(terms) if not v.could_extract_minus_sign()), 0)))
            return terms

    return Printer({"ln_notation": True}).doprint(expr)


def _latex(expr):
    if any(abs(n.p) >= LONG or n.q >= LONG for n in expr.atoms(sp.Rational)):
        raise _Fail("too_large", "huge coefficient")
    return _short(_school(_plus_first(expr)))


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
    if value.has(sp.CRootOf, sp.I, sp.Float, sp.asin):
        return False
    if value.is_Rational:
        return abs(value.p) < LONG and value.q < LONG
    return len(sp.latex(value, ln_notation=True)) <= 80


def _equals(value, decimal):
    """Phần đứng sau vế trái: "= 48", "= \\frac{5}{6} \\approx 0,8333"."""
    if not _is_plain(value):
        return r"\approx " + _approx(value)
    if value.is_Integer:
        return f"= {value}"
    short = _terminating(value)
    if short is None:
        return f"= {_school(sp.latex(value, ln_notation=True))} " + r"\approx " + _approx(value)
    return f"= {short}" if decimal else f"= {sp.latex(value)} = {short}"


def _item(value, decimal):
    """Một số trong tập nghiệm hoặc phép so sánh."""
    if not _is_plain(value):
        return _approx(value)
    short = _terminating(value)
    return short if decimal and short is not None else _school(sp.latex(value, ln_notation=True))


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


def _solve_equation(left, right, builder, span=None, opens=None):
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
        if builder.radicands or span:
            raise _Fail("unsupported", "identity with roots or an interval")
        if not excluded:
            return name + r" \in \mathbb{R}"
        return r", \; ".join(rf"{name} \neq {_item(v, builder.decimal)}" for v in sorted(excluded, key=sp.default_sort_key))
    roots = [] if found is sp.S.EmptySet else [
        r for r in found
        if not any(sp.simplify(r - bad) == 0 for bad in excluded)
        and not any(sp.re(sp.N(body.subs(x, r), 30)) < -sp.Float("1e-20") for body in builder.radicands)
        and (not span or _in_span(r, span, opens))]
    return _solutions(name, roots, builder.decimal)


def _in_span(value, span, opens):
    for at, is_open, side in zip(span, opens, (1, -1)):
        if at.is_finite:
            gap = sp.N(value - at, 50) * side
            if is_open if _is_zero(gap) else gap < 0:
                return False
    return True


def _solutions(name, roots, decimal):
    roots = [_neat(root) for root in roots]
    if not roots:
        return name + r" \in \emptyset"
    roots.sort(key=lambda r: sp.re(sp.N(r, 30)))
    if len(roots) == 1:
        return f"{name} {_equals(roots[0], decimal)}"
    if len(roots) > 8:
        raise _Fail("too_large", "too many roots")
    relation = r"\in" if all(_is_plain(r) for r in roots) else r"\approx"
    inside = "; ".join(_item(r, decimal) for r in roots)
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


def _sides(latex, builder, funcs=False):
    """(giá trị từng vế, dấu so sánh); dấu là None với phương trình và biểu thức."""
    parts = INEQUALITY.split(latex)
    if len(parts) > 3:
        raise _Fail("unsupported", "only one inequality sign")
    sides = [_read(part, builder, funcs) for part in parts[::2]]
    if len(parts) == 3 and any(len(side) != 1 for side in sides):
        raise _Fail("unsupported", "an equality inside an inequality")
    return [value for side in sides for value in side], relation(parts[1]) if len(parts) == 3 else None


def _solve(latex):
    if len(latex) > MAX_INPUT:
        raise _Fail("unsupported", "too long")
    system = _SYSTEM.fullmatch(fix(latex))
    if system:
        rows = [row for row in system[1].split(r"\\") if row.strip()]
        if len(rows) != 1:
            return _solve_system(rows)
        latex = rows[0]  # ngoặc nhọn quanh một phương trình: giải như phương trình đơn
    bare, span, opens = _take_span(fix(latex))
    if span:
        latex = bare
    builder, functions = _Builder(), False
    try:
        sides, sign = _sides(latex, builder)
    except _Fail as error:
        if error.code != "unsupported":
            raise
        builder, functions = _Builder(), True  # có thể là sin, ln, π…
        sides, sign = _sides(latex, builder, funcs=True)
    sides = [side for side in sides if side is not None]
    if any(side.has(sp.Abs) for side in sides) and functions:
        raise _Fail("unsupported", "absolute values")
    if "e" in builder.names and (functions or len(sides) == 1 or len(builder.names) > 1):  # chỉ "e + 2 = 5" mới coi e là ẩn
        functions = True
        builder.names.discard("e")
        e = sp.Symbol("e", real=True)
        sides = [side.subs(e, sp.E) for side in sides]
        builder.constraints = [(u.subs(e, sp.E), kind) for u, kind in builder.constraints]
    if span and not (len(sides) == 2 and builder.names == {"x"}):
        raise _Fail("unsupported", "an interval needs an equation in x")
    if not builder.names:
        values = [_real(sp.simplify(side)) for side in sides]
        if sign:  # như "2+2=5" ra "4 ≠ 5": ghi dấu đúng giữa hai giá trị
            gap = sp.N(values[0] - values[1], 50)
            return _item(values[0], builder.decimal) + (" = " if _is_zero(gap) else " > " if gap > 0 else " < ") + _item(values[1], builder.decimal)
        return _equals(values[0], builder.decimal) if len(values) == 1 else _compare(values, builder.decimal)
    if len(sides) == 1:
        return "= " + _latex(_real(sp.simplify(sides[0])))
    if len(sides) != 2 or len(builder.names) != 1:
        raise _Fail("unsupported", "only one equation with one unknown")
    if sign:
        return _solve_inequality(sides[0] - sides[1] if sign[0] == ">" else sides[1] - sides[0], len(sign) == 1, builder, span, opens)
    unknown = sp.Symbol(next(iter(builder.names)), real=True)
    if not functions and not any(p.exp.has(unknown) for side in sides for p in side.atoms(sp.Pow)):  # solveset rất chậm với a^x
        try:
            return _solve_equation(sides[0], sides[1], builder, span, opens)
        except _Fail as error:
            if error.code != "unsupported":
                raise
    return _solve_functions(sides[0] - sides[1], builder, span, opens)


def _waves():
    return sp.sin, sp.cos, sp.tan, sp.cot


def _solve_functions(F, builder, span=None, opens=None):
    """Phương trình có mũ, logarit, lượng giác: tìm tập xác định rồi mọi nghiệm trong đó (xem _zeros)."""
    name = next(iter(builder.names))
    x = sp.Symbol(name, real=True)
    if not F.has(x):
        if F == 0 and not span and not any(u.has(x) for u, _ in builder.constraints):
            return name + r" \in \mathbb{R}"
        raise _Fail("unsupported", "identity")
    wavy = any(k.has(x) for k in F.atoms(*_waves()))
    if span:  # liệt kê nghiệm trong khoảng, tính cả mút đóng
        if wavy and not all(at.is_finite for at in span):
            raise _Fail("unsupported", "infinite interval")
        if wavy and sp.N(span[1] - span[0]) > 40 * sp.pi:
            raise _Fail("too_large", "interval too long")
        roots = _roots_in_domain(F, builder.constraints, x, span)
        roots += [at for at, is_open in zip(span, opens)
                  if at.is_finite and not is_open and _defined(builder.constraints, x, at) and _is_zero(_at(F, x, at))]
        return _solutions(name, roots, builder.decimal)
    if not wavy:
        return _solutions(name, _roots_in_domain(F, builder.constraints, x, (-sp.oo, sp.oo)), builder.decimal)
    period = _period([F] + [u for u, _ in builder.constraints], x, _waves())
    if period is None:
        raise _Fail("unsupported", "trigonometric equation that is not periodic")
    # Mọi nghiệm trong đúng một chu kỳ; mút cửa sổ phải không là nghiệm và không là điểm kỳ dị.
    for n in (97, 89, 83, 79):
        start = -period / n
        value = _at(F, x, start)
        if not _is_zero(value) and not any(_is_zero(_at(u, x, start)) for u, _ in builder.constraints):
            break
    else:
        raise _Fail("unsupported", "period window")
    return _families(name, _roots_in_domain(F, builder.constraints, x, (start, start + period)), period)


def _solve_inequality(F, strict, builder, span, opens):
    """F > 0 (strict) hoặc F ≥ 0: xét dấu trên từng khoảng giữa các nghiệm và mút của tập xác định, rồi xét riêng từng mốc."""
    name = next(iter(builder.names))
    x = sp.Symbol(name, real=True)
    constraints = builder.constraints
    if span is None:
        span, opens = (-sp.oo, sp.oo), (True, True)
    if any(k.has(x) for u in (F, *(u for u, _ in constraints)) for k in u.atoms(*_waves())):
        if not all(at.is_finite for at in span):
            raise _Fail("unsupported", "a trigonometric inequality needs a finite interval")
        if sp.N(span[1] - span[0]) > 40 * sp.pi:
            raise _Fail("too_large", "interval too long")

    def holds(at):
        if not _defined(constraints, x, at):
            return False
        value = _at(F, x, at)
        if value is None:
            raise _Fail("unsupported", "cannot evaluate")
        return not strict if _is_zero(value) else value > 0

    pieces = _domain(constraints, x, span)
    marks = []
    for at in sorted((p for p in (*span, *(p for piece in pieces for p in piece), *(_zeros(F, x, pieces) if pieces else [])) if p.is_finite),
                     key=lambda p: sp.N(p, 50)):
        if not marks or not _is_zero(sp.N(at - marks[-1], 50)):
            marks.append(at)
    ends = [-sp.oo] * (span[0] == -sp.oo) + marks + [sp.oo] * (span[1] == sp.oo)
    good = [False]
    for a, b in zip(ends, ends[1:]):
        middle = _inside(a, b)
        good.append(holds(middle))
        # Chốt chặn: mọi điểm thử trong khoảng phải cho cùng kết luận, sót nghiệm hay sót mút thì từ chối.
        left = [middle - 2**k for k in range(6)] if a == -sp.oo else [a + (middle - a) * sp.Rational(k, 6) for k in range(1, 6)]
        right = [middle + 2**k for k in range(6)] if b == sp.oo else [middle + (b - middle) * sp.Rational(k, 6) for k in range(1, 6)]
        if any(holds(sp.N(p, 50)) != good[-1] for p in left + right):
            raise _Fail("unsupported", "inequality check failed")
    good.append(False)

    found = []  # [mút trái, mút phải, trái đóng, phải đóng]; hai mút bằng nhau là một điểm
    for at, before, after in zip(ends, good, good[1:]):
        inside = at.is_finite and not (at == span[0] and opens[0] or at == span[1] and opens[1]) and holds(at)
        if before and after and inside:
            continue
        if before:
            found[-1][1], found[-1][3] = at, inside
        if after:
            found.append([at, None, inside, False])
        elif inside and not before:
            found.append([at, at, True, True])
    return _intervals(name, found, builder.decimal)


def _intervals(name, found, decimal):
    if all(a == b for a, b, _, _ in found):
        return _solutions(name, [a for a, *_ in found], decimal)
    if len(found) > 8:
        raise _Fail("too_large", "too many intervals")
    found = [(a if a.is_infinite else _neat(a), b if b.is_infinite else _neat(b), *closed) for a, b, *closed in found]
    exact = all(_is_plain(at) for a, b, *_ in found for at in (a, b) if at.is_finite)
    if found[0][0] == -sp.oo and found[-1][1] == sp.oo and all(p[1] == q[0] for p, q in zip(found, found[1:])):
        if len(found) == 1:
            return name + r" \in \mathbb{R}"
        if exact:  # chỉ bỏ vài điểm
            return _short(r", \; ".join(rf"{name} \neq {_item(b, decimal)}" for _, b, *_ in found[:-1]))

    def text(at):
        return {sp.oo: r"+\infty", -sp.oo: r"-\infty"}.get(at) or _item(at, decimal)

    return _short(rf"{name} {chr(92)}{'in' if exact else 'approx'} " + r" \cup ".join(
        rf"\left\{{{text(a)}\right\}}" if a == b else
        rf"\left{'[' if from_closed else '('}{text(a)}; {text(b)}\right{']' if to_closed else ')'}"
        for a, b, from_closed, to_closed in found))


MAX_STEPS = 1900  # ký tự; app chỉ dựng chuỗi tới 2000 (LatexParser)
_SIGNS = {None: "=", ">": ">", "<": "<", ">=": r"\geq", "<=": r"\leq"}
_FLIP = {None: None, ">": "<", "<": ">", ">=": "<=", "<=": ">="}


class _Steps:
    """Lời giải theo mẫu SGK cho phương trình, bất phương trình đa thức, phân thức hệ số hữu tỉ. Chỉ gồm ký hiệu toán, không có câu chữ."""

    def __init__(self, x, decimal):
        self.x, self.decimal = x, decimal
        self.lines = []  # (có phải phép biến đổi cả đề không, LaTeX)

    def number(self, value):
        return _item(value, self.decimal)

    def factor(self, value):
        """Số đứng trong một tích: số âm phải có ngoặc."""
        return self.number(value) if value >= 0 else rf"\left({self.number(value)}\right)"

    def polynomial(self, value):
        out = ""
        for (k,), c in sp.Poly(value, self.x).terms():
            power = "" if k == 0 else f"{self.x}" if k == 1 else f"{self.x}^{{{k}}}"
            size = self.number(abs(c)) if k == 0 or abs(c) != 1 else ""
            out += (" - " if c < 0 else " + ") if out else "-" if c < 0 else ""
            out += f"{size} {power}".strip()
        return out

    def relation(self, left, sign, right):
        self.lines.append((True, f"{left} {_SIGNS[sign]} {right}"))

    def note(self, text):
        self.lines.append((False, text))

    def solve(self, left, right, sign, product):
        """Ghi các bước; trả nghiệm của phương trình (nghiệm của tam thức nếu là bất phương trình), None nếu mọi x."""
        x = self.x
        if product:
            return self.product([f.as_base_exp() for f in sp.Mul.make_args(left) if f.has(x)], shown=True)
        if not self.decimal:  # quy đồng mẫu là số: (x + 1)/2 = x/3 thành 3x + 3 = 2x
            scale = math.lcm(*[int(c.q) for side in (left, right) for c in sp.Poly(side, x).coeffs()])
            left, right = sp.expand(left * scale), sp.expand(right * scale)
        difference = sp.Poly(left - right, x)
        if left != 0 and right != 0 or difference.degree() > 1:
            self.relation(self.polynomial(left), sign, self.polynomial(right))
        if difference.degree() <= 1:
            a, c = difference.coeff_monomial(x), -difference.coeff_monomial(1)
            self.relation(self.polynomial(a * x) if a else f"0 {x}", sign, self.number(c))
            if a == 0:
                return None if c == 0 else []
            self.relation(f"{x}", sign if a > 0 else _FLIP[sign], self.number(c / a))
            return [c / a]
        # Đưa về hệ số nguyên, nguyên tố cùng nhau, hệ số bậc cao nhất dương.
        poly = difference.clear_denoms(convert=True)[1].primitive()[1]
        if poly.LC() < 0:
            poly, sign = -poly, _FLIP[sign]
        a, b, c = (sp.Integer(poly.coeff_monomial(x**k)) for k in (2, 1, 0))
        if poly.degree() == 2 and sign is None and b == 0:
            square = -c / a
            self.relation(f"{x}^{{2}}", None, self.number(square) + (" < 0" if square < 0 else ""))
            return [] if square < 0 else [-sp.sqrt(square), sp.sqrt(square)]
        self.relation(self.polynomial(poly.as_expr()), sign, "0")
        if poly.degree() > 2 or sign is None and poly.coeff_monomial(1) == 0:
            return self.product([(f.as_expr(), k) for f, k in poly.factor_list()[1]])
        return self.quadratic(a, b, c, sign)

    def quadratic(self, a, b, c, sign):
        d = b**2 - 4 * a * c
        self.note(rf"\Delta = {self.factor(b)}^{{2}} - 4 \cdot {self.factor(a)} \cdot {self.factor(c)} = {d}"
                  + (" > 0" if d > 0 else " < 0" if d < 0 else "") + (rf", \; a = {a} > 0" if sign and d <= 0 else ""))
        if d < 0:
            return []
        if d == 0:
            root = -b / (2 * a)
            self.note(rf"{self.x}_{{1}} = {self.x}_{{2}} = \frac{{{-b}}}{{2 \cdot {a}}} = {self.number(root)}")
            return [root]
        roots = [sp.expand((-b + s * sp.sqrt(d)) / (2 * a)) for s in (-1, 1)]
        for i, (mark, root) in enumerate(zip("-+", roots), 1):
            self.note(rf"{self.x}_{{{i}}} = \frac{{{f"{-b} {mark} " if b else mark.strip("+")}\sqrt{{{d}}}}}{{2 \cdot {a}}} = {self.number(root)}")
        return roots

    def product(self, factors, shown=False):
        """Tích bằng 0: từng thừa số bằng 0. shown: đề đã viết sẵn dạng tích này."""
        parts = []
        for base, power in factors:
            pieces = [(base, power)] if sp.degree(base, self.x) <= 2 else [(f.as_expr(), k * power) for f, k in sp.Poly(base, self.x).factor_list()[1]]
            if any(sp.degree(f, self.x) > 2 for f, _ in pieces):
                raise _Fail("unsupported", "steps for a factor of degree 3 or more")
            shown &= len(pieces) == 1
            parts += pieces
        found = {f: _polynomial_roots(f, self.x) for f, _ in parts}
        parts.sort(key=lambda p: (sp.degree(p[0], self.x), sp.N(found[p[0]][0]) if found[p[0]] else 0))
        def text(f, k):
            body = f"{self.x}" if f == self.x else rf"\left({self.polynomial(f)}\right)" if len(parts) > 1 or k > 1 else self.polynomial(f)
            return body + (f"^{{{k}}}" if k > 1 else "")
        if not shown:
            self.relation(" ".join(text(f, k) for f, k in parts), None, "0")
        roots = []
        for f, _ in parts:
            line, answer = f"{self.polynomial(f)} = 0", _solutions(f"{self.x}", found[f], self.decimal)
            self.note(line if answer == line else rf"{line} \Leftrightarrow {answer}")
            roots += [r for r in found[f] if r not in roots]
        return roots

    def signs(self, whole, sign, scale, above, below, split):
        """Bất phương trình tích, phân thức: đưa về so với 0 (không nhân chéo), tách nhân tử rồi tìm nghiệm từng nhân tử."""
        def text(factors, scale=1):
            alone = len(factors) == 1 and factors[0][1] == 1 and scale == 1
            body = " ".join((f"{self.x}" if f == self.x else self.polynomial(f) if alone else rf"\left({self.polynomial(f)}\right)")
                            + (f"^{{{k}}}" if k > 1 else "") for f, k in sorted(factors, key=lambda p: p[0] != self.x))
            return body if body and scale == 1 else f"-{body}" if body and scale == -1 else f"{self.number(scale)} {body}".strip()
        self.relation(whole, sign, "0")
        if split:
            self.relation(rf"\frac{{{text(above, scale)}}}{{{text(below)}}}" if below else text(above, scale), sign, "0")
        self.product(above, shown=True)
        self.product(below, shown=True)


def _bare(latex):
    """Để nhận ra dòng trùng nhau dù khác cách viết."""
    latex = INEQUALITY.sub(lambda m: relation(m[1]), latex)
    return re.sub(r"\\(?:left|right|cdot|[\[\],;:! ])(?![a-zA-Z])|[\s{}$]", "", latex)


def _steps(latex):
    answer = _solve(latex)
    latex = fix(latex)
    if _SYSTEM.fullmatch(latex) or _take_span(latex)[1]:
        raise _Fail("unsupported", "steps for a system or an interval")
    builder = _Builder()
    sides, sign = _sides(latex, builder)
    if len(sides) != 2 or None in sides or len(builder.names) != 1 or builder.radicands:
        raise _Fail("unsupported", "steps for this form")
    left, right = sides
    name = next(iter(builder.names))
    x = sp.Symbol(name, real=True)
    steps, excluded = _Steps(x, builder.decimal), []
    if builder.denominators:
        common = sp.Integer(1)
        for d in (*builder.denominators, *(sp.fraction(sp.together(side))[1] for side in sides)):
            if not d.is_polynomial(x):
                raise _Fail("unsupported", "steps for nested fractions")
            common = sp.lcm(common, d)
        excluded = _polynomial_roots(common, x) or []
        if excluded:
            steps.note(r"D: \; " + r", \; ".join(rf"{name} \neq {steps.number(v)}" for v in excluded))
        if not sign:
            left, right = (sp.cancel(side * common) for side in sides)

    def written_product(side):
        factors = [f.as_base_exp() for f in sp.Mul.make_args(side) if f.has(x)]
        return len(factors) > 1 or any(k > 1 and f != x for f, k in factors)

    by_signs = sign and (builder.denominators or right == 0 and written_product(left) or left == 0 and written_product(right)
                         or (left - right).is_polynomial(x) and sp.degree(left - right, x) > 2)
    for side in () if by_signs else (left, right):  # _sign_table tự kiểm hệ số
        if not side.is_polynomial(x) or not (sp.Poly(side, x).domain.is_ZZ or sp.Poly(side, x).domain.is_QQ):
            raise _Fail("unsupported", "steps need rational coefficients")
    if by_signs:
        steps.signs(*_sign_table(latex, answer)[1])
        roots = []
    else:
        product = sign is None and not excluded and right == 0 and written_product(left)
        roots = steps.solve(left if product else sp.expand(left), sp.expand(right), sign, product)
    for root in roots or []:
        if any(_is_zero(sp.N(root - bad, 50)) for bad in excluded):
            steps.note(rf"{name} = {steps.number(root)} \notin D")

    out, last, first = [], _bare(latex), True
    for whole, text in steps.lines:
        if whole:
            if _bare(text) == last:
                continue
            last = _bare(text)
            text = (r"\Rightarrow " if first and excluded and not sign else r"\Leftrightarrow ") + text
            first = False
        out.append((whole, text))
    if steps.lines and re.fullmatch(re.escape(_bare(steps.lines[-1][1])) + r"((=|\\approx).*)?", _bare(answer)) and out:
        out.pop()  # dòng "x = 2/3" trùng đáp án "x = 2/3 ≈ 0,6667"
    out.append((True, (r"\Rightarrow " if excluded or out and not out[-1][0] else r"\Leftrightarrow ") + answer))
    text = r"\begin{aligned}" + r"\\ ".join(line for _, line in out) + r"\end{aligned}"
    if len(text) > MAX_STEPS:
        raise _Fail("too_large", "long solution")
    return text


def _roots_in_domain(F, constraints, x, span):
    pieces = _domain(constraints, x, span)
    for a, b in pieces:  # đồng nhất thức (ln x² = 2 ln x): không phải tập nghiệm hữu hạn
        middle = _inside(a, b)
        if all(_is_zero(_at(F, x, sp.N(middle, 50) + shift)) for shift in (0, sp.Float("1e-3", 50) * min(1, b - middle if b.is_finite else 1))):
            raise _Fail("unsupported", "identity")
    roots = _zeros(F, x, pieces) if pieces else []
    for at in {p for piece in pieces for p in piece if p.is_finite and span[0] < p < span[1]}:  # chỗ chạm biên của miền, vd √(x−1)·ln x = 0
        if _defined(constraints, x, at) and _is_zero(_at(F, x, at)):
            roots.append(at)
    return roots


def _neat(value):
    """Nghiệm có logarit: ln 3/(ln 2 − ln 3) thành ln 3/ln(2/3), rút gọn ln 8/ln 2 thành 3."""
    if not value.has(sp.log):
        return sp.powsimp(sp.expand(value)) if value.has(sp.exp) else value  # (e − 1)(e + 1) thành e² − 1
    parts = [sp.logcombine(part, force=True) for part in sp.fraction(sp.cancel(sp.expand_log(value, force=True)))]
    return parts[0] / parts[1]


def _period(expressions, x, waves):
    """Chu kỳ chung khi mọi biểu thức chỉ chứa x bên trong sin, cos, tan, cot của góc bậc nhất; không thì None."""
    slopes = []
    for u in expressions:
        atoms = [k for k in u.atoms(*waves) if k.has(x)]
        if u.subs({k: sp.Dummy() for k in atoms}).has(x):
            return None
        for k in atoms:
            angle = sp.expand(k.args[0])
            if not angle.is_polynomial(x) or sp.degree(angle, x) != 1:
                return None
            slopes.append(angle.coeff(x))
    ratios = [sp.simplify(k / slopes[0]) for k in slopes]
    if not all(q.is_Rational for q in ratios):
        return None
    lcm = math.lcm(*[int(q.q) for q in ratios])
    step = slopes[0] / lcm * math.gcd(*[int(q * lcm) for q in ratios])
    return sp.simplify(2 * sp.pi / abs(step))


def _families(name, roots, period):
    """Các nghiệm trong một chu kỳ -> "x = \\frac{\\pi}{6} + k2\\pi \\vee …", gộp các nghiệm cách đều nhau."""
    if not roots:
        return name + r" \in \emptyset"
    left = [(root, sp.N(root, 40)) for root in roots]
    width, groups = sp.N(period, 40), []
    while left:
        for m in range(len(left), 0, -1):
            found = None
            for root, value in left:
                orbit = [item for item in left if abs((item[1] - value) * m / width - sp.floor((item[1] - value) * m / width + sp.Rational(1, 2))) < sp.Float("1e-25")]
                if len(orbit) == m:
                    found = orbit
                    break
            if found:
                break
        step = period / m
        base = found[0][0] - step * sp.ceiling(found[0][1] / sp.N(step, 40) - sp.Rational(1, 2))  # về (−step/2, step/2]
        if _is_zero(sp.N(base + step / 2, 50)):
            base += step
        groups.append((step, sp.simplify(base)))
        left = [item for item in left if item not in found]
    if len(groups) > 6:
        raise _Fail("too_large", "too many roots")
    groups.sort(key=lambda g: (-sp.N(g[0]), abs(sp.N(g[1], 30)), sp.N(g[1], 30)))
    exact = not any(base.has(sp.CRootOf, sp.Float) for _, base in groups)
    text = _family_text(name, groups, True) if exact else ""
    return text if exact and len(text) <= MAX_RESULT else _short(_family_text(name, groups, False))


def _family_text(name, groups, exact):
    parts, skip = [], set()
    for i, (step, base) in enumerate(groups):
        if i in skip:
            continue
        opposite = next((j for j in range(i + 1, len(groups)) if groups[j][0] == step and _is_zero(sp.N(groups[j][1] + base, 50))), None)
        if opposite is not None:
            skip.add(opposite)
            base = groups[opposite][1]  # nghiệm dương
        if _is_zero(sp.N(base, 50)):
            head = ""
        else:
            head = (r"\pm " if opposite is not None else "") + (_angle(base) if exact else _approx(base)) + " + "
        parts.append(f"{name} {'=' if exact else chr(92) + 'approx'} {head}{_multiple(step)}")
    return (r" \; \vee \; ".join(parts) + r" \quad \left(k \in \mathbb{Z}\right)")


def _multiple(step):
    """k·step như sách: kπ, k2π, k\\frac{\\pi}{2}; bước không có π thì 2k."""
    c = sp.simplify(step / sp.pi)
    if not c.is_Rational:
        return "k" if step == 1 else f"{sp.latex(step)}k" if step.is_Integer else rf"k \cdot {sp.latex(step)}"
    if c.q == 1:
        return "k" + ("" if c == 1 else str(c)) + r"\pi"
    return rf"k\frac{{{'' if c.p == 1 else c.p}\pi}}{{{c.q}}}"


def _angle(value):
    """Góc không đẹp: viết theo arcsin, arccos hoặc arctan, cách nào ngắn nhất."""
    def text(v):
        return _school(sp.latex(v, ln_notation=True, inv_trig_style="full"))
    if not value.has(sp.asin):
        return text(value)
    inner = next(iter(value.atoms(sp.asin)))
    options = [value]
    for f, inverse in ((sp.sin, sp.asin), (sp.cos, sp.acos), (sp.tan, sp.atan)):
        new = inverse(sp.radsimp(sp.simplify(f(inner))))
        for sign in (1, -1):
            options.append(sp.expand(value.subs(inner, sign * new)))
        # Bù và phụ của góc: π − arcsin v = arccos(−√(1 − v²)), …
        whole = inverse(sp.radsimp(sp.simplify(f(sp.expand_trig(value)))))
        options += [whole, -whole, sp.pi - whole, -sp.pi - whole, whole + sp.pi, whole - sp.pi]
    same = [o for o in options if _is_zero(sp.N(o - value, 50))]
    return min((text(o) for o in same), key=lambda s: (s.count("sqrt"), len(s)))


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
    """Đường của F = 0: các nhánh y = g(x) (bậc theo y ≤ 2), hoặc các đường thẳng đứng x = c khi không có y.
    Đường đứng phụ thuộc tham số: "at" là cây của vị trí, "zero" (nếu có) là cây phải bằng 0 thì đường mới xuất hiện."""
    numerator, denominator = sp.together(F).as_numer_denom()
    def vertical(expr):
        """x theo tham số từ expr = 0, bậc nhất theo x; None nếu không phải dạng đó."""
        if not expr.is_polynomial(x) or sp.degree(expr, x) != 1:
            return None
        slope, constant = sp.Poly(expr, x).all_coeffs()
        if not slope.free_symbols:
            return _tree(-constant / slope, count)
        # Không rút gọn: mx = m khi m = 0 phải ra 0/0 (không có đường), không phải x = 1.
        return _tree(sp.Mul(-constant, sp.Pow(slope, -1, evaluate=False), evaluate=False), count)
    if not numerator.has(y) and numerator.free_symbols - {x}:
        at = vertical(numerator) if denominator.is_number else None  # x/m = 2 không xác định khi m = 0
        if at is None:
            raise _Fail("unsupported", "vertical lines with a parameter must be linear in x")
        return [{"row": row, "at": at}]
    if not numerator.has(y):
        if not numerator.is_polynomial(x):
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
    curves = [{"row": row, "y": _tree(branch, count)} for branch in branches]
    if len(branches) == 1 and denominator.is_number:  # y = x/m không xác định khi m = 0, khác với x = my
        a, b = coefficients
        if a.free_symbols and not a.has(x) and (at := vertical(b)) is not None:  # x + my = 2 khi m = 0 là x = 2
            curves.append({"row": row, "at": at, "zero": _tree(a, count)})
    return curves


# Hàm từng khúc: y = \begin{cases} biểu thức & điều kiện \\ … \end{cases}
_PIECEWISE = re.compile(r"\s*(?:\\\[|\$\$?)?\s*(?:y|[a-zA-Z]\s*(?:\\left\s*)?\(\s*x\s*(?:\\right\s*)?\))\s*="
                        r"\s*\\begin\{cases\}((?:(?!\\begin|\\end).)*)\\end\{cases\}\s*(?:\\\]|\$\$?)?\s*[.,]?\s*", re.S)
_BRACED_ARRAY = re.compile(r"\\left\s*\\(?:\{|lbrace)\s*\\begin\{(array|matrix|aligned)\}(?:\s*\{[lcr| ]*\})?(.*?)\\end\{\1\}\s*\\right\s*\.", re.S)
_WHEN = re.compile(r"\\(?:text|mathrm|mbox)\s*\{\s*(?:khi|nếu|với|if|for|when)?\s*\}|\b(?:khi|nếu|với|if|for|when)\b")
_RELATION = re.compile(r"(\\(?:leqslant|geqslant|leq|geq|neq|le|ge|ne|lt|gt)(?![a-zA-Z])|[<>=≤≥≠])")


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
        sign = relation(sign)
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


# "…, x \\in [a; b]" ở cuối công thức: chỉ xét hàm trên khoảng hoặc đoạn đó (bảng biến thiên và đồ thị).
_SPAN = re.compile(r"(?:\s|~|\\[,;:! ]|\\q?quad(?![a-zA-Z])|,|;|\(|\\text\s*\{[^{}]*\}|\\(?:forall|left\()(?![a-zA-Z]))*x\s*(?:\\in(?![a-zA-Z])|∈)\s*(?:\\left)?\s*([\[(])"
                   r"([^;\[\]]+)[;]([^;\[\]]+?)(?:\\right)?\s*([\])])\s*(\\\]|\$\$?)?\s*[.,]?\s*$")


def _span(text):
    """Một mút của khoảng: hằng số hoặc ±∞."""
    infinite = re.fullmatch(r"\s*([+-]?)\s*(?:\\infty|∞)\s*", text)
    if infinite:
        return -sp.oo if infinite[1] == "-" else sp.oo
    values = _read(text, _Builder(), funcs=True)
    if len(values) != 1 or values[0] is None:
        raise _Fail("unsupported", "interval")
    value = values[0].subs(sp.Symbol("e", real=True), sp.E)
    if value.free_symbols:
        raise _Fail("unsupported", "interval")
    return value


def _take_span(latex):
    """Tách ", x \\in [a; b]" -> (công thức, (a, b), (hở trái, hở phải)); không ghi khoảng thì hai phần sau là None."""
    given = _SPAN.search(latex)
    if not given:
        return latex, None, None
    span = _span(given[2]), _span(given[3])
    if not sp.N(span[0], 50) < sp.N(span[1], 50):
        raise _Fail("undefined", "empty interval")
    return latex[:given.start()] + (given[5] or ""), span, (given[1] == "(", given[4] == ")")


def _graph(latex):
    if len(latex) > MAX_INPUT:
        raise _Fail("unsupported", "too long")
    latex, span, opens = _take_span(fix(latex))
    pieces = _PIECEWISE.fullmatch(_BRACED_ARRAY.sub(r"\\begin{cases}\2\\end{cases}", latex))
    system = _SYSTEM.fullmatch(latex)
    if span and (pieces or system):
        raise _Fail("unsupported", "an interval needs one function")
    if pieces:
        return _piecewise(pieces[1])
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
        if single and not F.has(y) and not (F.has(x) and F.free_symbols - {x}):  # x = m thì vẽ đường đứng
            raise _Fail("unsupported", "an equation in x only: solve it with S")
        curves += _curves(F, x, y, i, count)
    if span:
        curves = [c for c in curves if "y" in c]
        if len(curves) != 1:  # đường tròn có hai nhánh, không phải hàm số
            raise _Fail("unsupported", "an interval needs one function")
        for key, at, is_open in zip(("from", "to"), span, opens):
            if at.is_finite:
                curves[0] |= {key: float(_numeric(at)), key + "Open": is_open}
    params = sorted(names - {"x", "y"})
    # Hệ có tham số: đúng hai phương trình theo x, y; z là ẩn thứ ba chứ không phải tham số.
    cross = not single and bool(params)
    if cross and (len(rows) != 2 or not {"x", "y"} <= names or "z" in names):
        raise _Fail("unsupported", "systems are drawn only in x and y")
    if len(params) > MAX_PARAMS:
        raise _Fail("unsupported", "too many parameters")
    points = []
    if not single and not cross:  # giao điểm: dùng đúng cách giải hệ của phím S; giải không được thì chỉ vẽ đường
        try:
            _, unknowns, found = _system_points(rows)
            if [str(u) for u in unknowns] == ["x", "y"] and not (found and found[0][0].free_symbols | found[0][1].free_symbols):
                points = sorted([float(_numeric(a)), float(_numeric(b))] for a, b in found)[:MAX_POINTS]
        except (_Fail, NotImplementedError, TypeError, ValueError, ZeroDivisionError,
                sp.polys.polyerrors.BasePolynomialError):
            pass
    result = {"curves": curves, "params": params, "points": points}
    return result | {"cross": True} if cross else result  # app tự tính giao điểm theo giá trị tham số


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


def steps(latex):
    return _guarded(lambda text: {"result": _steps(text)}, latex)


MAX_TABLE_DEGREE = 8  # bậc tử/mẫu của y và y'
MAX_TABLE_POINTS = 6  # số cột giữa hai mút
MAX_SIGN_ROWS = 6     # số nhân tử trong bảng xét dấu
MAX_ROLLE = 8         # số lần lấy đạo hàm khi tìm nghiệm của phương trình siêu việt


def _cell(value, decimal):
    """Một số trong ô bảng; không viết chính xác được thì ghi rõ là gần đúng."""
    return _item(value, decimal) if _is_plain(value) else r"\approx " + _approx(value)


def _limit(value, decimal):
    return {sp.oo: r"+\infty", -sp.oo: r"-\infty"}.get(value) or _cell(value, decimal)


def _at(expr, x, value):
    """Giá trị số (50 chữ số) của expr tại một điểm; None nếu không phải số thực hữu hạn."""
    got = sp.N(expr.subs(x, value), 50)
    if got.has(sp.nan, sp.zoo, sp.oo, -sp.oo) or not got.is_number:
        return None
    re, im = got.as_real_imag()
    return re if abs(im) < sp.Float("1e-30") * (1 + abs(re)) else None


def _is_zero(value):
    return value is not None and abs(value) < sp.Float("1e-30")


def _inside(a, b):
    """Một điểm trong khoảng (a, b), mút có thể là ±∞."""
    if a == -sp.oo:
        return sp.Integer(0) if b == sp.oo else sp.floor(sp.N(b, 30)) - 1
    return sp.floor(sp.N(a, 30)) + 2 if b == sp.oo else (sp.N(a, 50) + sp.N(b, 50)) / 2


def _side_limit(expr, x, at, direction):
    """Giới hạn một phía. Mút gần đúng (Float, CRootOf) thì SymPy không tính được tin cậy → từ chối."""
    if at.has(sp.Float, sp.CRootOf, sp.asin):
        raise _Fail("unsupported", "limit at an approximate point")
    terms = _exp_terms(expr, x) if at.is_infinite and expr.has(sp.exp, sp.Pow) else None
    if terms and all(u.is_polynomial(x) and sp.degree(u, x) <= 1 for u in terms):  # Σ c·e^(kx): số hạng trội quyết định
        u = max(terms, key=lambda u: sp.N(u.coeff(x)) * (1 if at > 0 else -1))
        rate = sp.N(u.coeff(x)) * (1 if at > 0 else -1)
        return terms.get(sp.Integer(0), sp.Integer(0)) if rate <= 0 else sp.sign(sp.N(terms[u])) * sp.oo
    value = sp.limit(expr, x, at, "-" if direction < 0 else "+")
    if value.has(sp.Limit, sp.AccumBounds, sp.nan, sp.zoo, sp.I) or value.free_symbols:
        raise _Fail("unsupported", "limit")
    return value


def _polynomial_roots(g, x):
    poly = sp.Poly(g, x)
    if poly.domain.is_ZZ or poly.domain.is_QQ:
        return list(dict.fromkeys(poly.real_roots()))
    if poly.degree() <= 2:  # hệ số vô tỉ, vd x·ln 2 + 1
        return [r for r in sp.roots(poly) if _at(r, x, 0) is not None]
    return None


def _algebraic_roots(g, x):
    """Khử lần lượt từng căn bằng kết thức: mọi nghiệm của g đều là nghiệm của đa thức cuối, rồi loại nghiệm ngoại lai."""
    for _ in range(4):
        powers = [p for p in g.atoms(sp.Pow) if p.exp.is_Rational and not p.exp.is_Integer]  # kể cả hằng số như √3
        if not powers:
            break
        base = min((p.base for p in powers), key=sp.count_ops)  # căn trong cùng trước
        q = math.lcm(*[int(p.exp.q) for p in powers if p.base == base])
        t = sp.Dummy("t", positive=True)
        g = sp.fraction(sp.together(g.replace(lambda e: e.is_Pow and e.base == base and e.exp.is_Rational and not e.exp.is_Integer,
                                              lambda e: t ** (e.exp * q))))[0]
        relation = sp.fraction(sp.together(t**q - base))[0]
        g = sp.resultant(sp.expand(g), sp.expand(relation), t)
    if not g.is_polynomial(x) or g == 0:
        return None
    if sp.degree(g, x) > 24:
        raise _Fail("too_large", "degree too high")
    return _polynomial_roots(sp.Poly(g, x).sqf_part().as_expr(), x) if g.has(x) else []


def _trig_roots(g, x, pieces):
    """Nghiệm của g chỉ gồm sin, cos của các góc k·θ + c. Viết thành A(sin θ) + cos θ·B(sin θ); mọi nghiệm đều thoả
    A² = (1 − sin²θ)·B², một phương trình đại số theo sin θ. None nếu g không thuộc dạng này."""
    g = sp.fraction(sp.together(g.replace(sp.tan, lambda u: sp.sin(u) / sp.cos(u)).replace(sp.cot, lambda u: sp.cos(u) / sp.sin(u))))[0]
    angles = {k.args[0] for k in g.atoms(sp.sin, sp.cos) if k.has(x)}
    if not all(u.is_polynomial(x) and sp.degree(u, x) == 1 for u in angles):
        return None
    slopes = [u.coeff(x) for u in map(sp.expand, angles)]
    ratios = [sp.simplify(k / slopes[0]) for k in slopes]
    if not all(q.is_Rational for q in ratios):
        return None
    step = slopes[0] / math.lcm(*[int(q.q) for q in ratios])
    theta, s, c = sp.Dummy("theta", real=True), sp.Dummy("s", real=True), sp.Dummy("c", real=True)
    if max(abs(k / step) for k in slopes) > 12:
        raise _Fail("too_large", "angle multiple")
    def expand(k):
        u = sp.expand(k.args[0])
        turned = sp.simplify(u.coeff(x) / step) * theta + u.subs(x, 0)
        return sp.expand_trig(k.func(turned)).subs({sp.sin(theta): s, sp.cos(theta): c})
    g = sp.expand(g.replace(lambda e: isinstance(e, (sp.sin, sp.cos)) and e.has(x), expand))
    if g.has(x, theta) or not g.is_polynomial(s, c):
        return None
    a, b = (sp.rem(g, c**2 + s**2 - 1, c).coeff(c, k) for k in (0, 1))
    norm = sp.expand(a**2 - (1 - s**2) * b**2) if b != 0 else a
    if not norm.has(s):
        return [] if norm != 0 else None
    sines = _polynomial_roots(norm, s)
    if sines is None:
        sines = _algebraic_roots(norm, s)
    if sines is None:
        return None
    low, high = pieces[0][0], pieces[-1][1]
    if low.is_infinite or high.is_infinite:
        raise _Fail("unsupported", "trigonometric function on an unbounded interval")
    found = []
    for value in sines:
        if abs(sp.N(value, 50)) > 1 + sp.Float("1e-40"):
            continue
        angle = sp.asin(value)
        nice = sp.Rational(str(sp.N(angle / sp.pi, 50))).limit_denominator(120)  # π/8, π/12…: asin không tự nhận ra
        if _is_zero(sp.N(angle - nice * sp.pi, 50)):
            angle = nice * sp.pi
        for start in {angle, sp.pi - angle}:
            first, last = sorted(sp.N((at * step - start) / (2 * sp.pi), 30) for at in (low, high))
            if last - first > 50:
                raise _Fail("too_large", "too many periods")
            found += [sp.expand((start + 2 * sp.pi * k) / step) for k in range(int(sp.ceiling(first - 1)), int(sp.floor(last + 1)) + 1)]
    return found


def _zeros(h, x, pieces, depth=0):
    """Mọi nghiệm của h nằm trong các khoảng mở pieces (h giải tích trên từng khoảng), tăng dần.
    Đa thức, căn, đa thức theo một e^u hoặc ln u: giải chính xác. Còn lại dùng định lý Rolle: giữa hai nghiệm liên
    tiếp của h' hàm đơn điệu nên có nhiều nhất một nghiệm. Không chứng minh được là đủ nghiệm thì từ chối."""
    if depth > MAX_ROLLE:
        raise _Fail("unsupported", "cannot find every critical point")
    roots = []
    # 4^x thành 2^(2x) để cùng một ẩn phụ với 2^x.
    h = h.replace(lambda e: e.is_Pow and e.base.is_Integer and e.exp.has(x) and sp.perfect_power(e.base),
                  lambda e: sp.Pow(sp.perfect_power(e.base)[0], sp.expand(sp.perfect_power(e.base)[1] * e.exp)))
    numerator = sp.fraction(sp.together(h))[0]
    for g in sp.Mul.make_args(sp.factor(numerator)):
        while g.is_Pow and g.base.has(x) and not g.exp.has(x):
            g = g.base
        if not g.has(x) or isinstance(g, sp.exp) or g.is_Pow:
            continue  # hằng số, e^u, a^u, u^v (cơ số dương): không có nghiệm
        found = None
        if g.has(sp.sin, sp.cos, sp.tan, sp.cot):
            found = _trig_roots(g, x, pieces)
        elif g.is_polynomial(x):
            found = _polynomial_roots(g, x)
        elif g.is_algebraic_expr(x):
            found = _algebraic_roots(g, x)
        if found is None and not g.is_algebraic_expr(x):
            kernels = [k for k in sp.Poly(g).gens if k.has(x)]
            if len(kernels) == 1 and (isinstance(kernels[0], (sp.log, sp.exp)) or kernels[0].is_Pow and not kernels[0].base.has(x)):
                k = kernels[0]
                t = sp.Dummy("t", real=True)
                values = _polynomial_roots(g.subs(k, t), t)
                if values is not None:
                    found = []
                    for value in values:
                        if isinstance(k, sp.log):
                            found += _zeros(k.args[0] - sp.exp(value), x, pieces, depth + 1)
                        elif _at(value, x, 0) > 0:
                            base, exponent = k.as_base_exp()
                            found += _zeros(exponent - sp.log(value) / sp.log(base), x, pieces, depth + 1)
        if found is None:
            found = _log_sum(g, x, pieces, depth)
        if found is None:
            found = _exp_sum(g, x, pieces, depth)
        if found is None:
            found = _rolle(g, x, pieces, depth)
        roots += [r for r in found if _is_zero(_at(g, x, r))]
    unique = []
    for r in sorted(roots, key=lambda r: sp.N(r, 50)):
        if any(sp.N(a, 50) < sp.N(r, 50) < sp.N(b, 50) for a, b in pieces) and not (
                unique and abs(sp.N(r - unique[-1], 50)) < sp.Float("1e-30")):
            unique.append(r)
    return unique


def _log_sum(g, x, pieces, depth):
    """Σ rᵢ·ln uᵢ + c = 0 với rᵢ hữu tỉ và ít nhất hai logarit: gộp thành ∏ uᵢ^rᵢ = e^(−c) (mọi uᵢ > 0 trên pieces)."""
    terms, rest = [], sp.Integer(0)
    for term in sp.Add.make_args(sp.expand(g)):
        if not term.has(x):
            rest += term
            continue
        factor, log = term.as_independent(x)
        if not isinstance(log, sp.log):
            return None
        terms.append((factor, log.args[0]))
    if len(terms) < 2:
        return None
    first = terms[0][0]
    ratios = [sp.simplify(sp.expand_log(factor / first, force=True)) for factor, _ in terms]
    if not all(q.is_Rational for q in ratios):
        return None
    m = math.lcm(*[int(q.q) for q in ratios])
    if max(abs(q * m) for q in ratios) > 12:
        return None
    product = sp.Mul(*[u ** (q * m) for q, (_, u) in zip(ratios, terms)])
    return _zeros(product - sp.simplify(sp.exp(sp.expand_log(-rest * m / first, force=True))), x, pieces, depth + 1)


def _exp_terms(g, x):
    """Tổng cᵢ·e^(uᵢ), uᵢ là đa thức không có số hạng tự do -> {uᵢ: cᵢ}; None nếu g không có dạng này."""
    terms = {}
    for term in sp.Add.make_args(sp.expand(g)):
        factor, power = term.as_independent(x)
        exponent = sp.Integer(0)
        for part in sp.Mul.make_args(power):
            if part == 1:
                continue
            base, u = part.as_base_exp()
            if base.has(x) or not u.is_polynomial(x):
                return None
            exponent += u * sp.expand_log(sp.log(base), force=True)
        exponent = sp.expand(exponent)
        constant = exponent.subs(x, 0)
        key = sp.expand(exponent - constant)
        terms[key] = terms.get(key, 0) + factor * sp.exp(constant)
    return {u: c for u, c in terms.items() if sp.simplify(c) != 0}


def _exp_sum(g, x, pieces, depth):
    """Σ cᵢ·e^(uᵢ) = 0 (gồm a^u), cᵢ là hằng số. Chia cho một số hạng rồi: hai số hạng thì lấy logarit; các số mũ tỉ lệ
    hữu tỉ (4^x, 6^x, 9^x) thì đặt ẩn phụ; còn lại đạo hàm mất một số hạng (Rolle)."""
    terms = _exp_terms(g, x)
    if terms is None:
        return None
    items = list(terms.items())
    if len(items) < 2:
        return None
    first = min(items, key=lambda item: sp.N(item[0].subs(x, 1)))
    others = [(sp.expand(u - first[0]), sp.simplify(c / first[1])) for u, c in items if u != first[0]]
    if len(others) == 1:
        u, c = others[0]
        if sp.N(c) > 0:
            return []
        if c.has(sp.log):  # expand_log không dừng với logarit của tỉ số các logarit
            return _zeros(u + sp.log(-c), x, pieces, depth + 1)
        return _zeros(sp.factor(u + sp.expand_log(sp.log(-c), force=True)), x, pieces, depth + 1)
    unit = others[0][0]
    ratios = [sp.simplify(u / unit) for u, _ in others]
    if all(q.is_Rational and q > 0 for q in ratios):
        m = math.lcm(*[int(q.q) for q in ratios])
        if max(q * m for q in ratios) > 24:
            raise _Fail("too_large", "degree too high")
        t = sp.Dummy("t", positive=True)
        values = _polynomial_roots(1 + sum(c * t ** (q * m) for q, (_, c) in zip(ratios, others)), t)
        if values is None:
            return None
        found = []
        for value in values:
            if sp.N(value, 50) > 0:
                found += _zeros(sp.factor(unit / m - sp.expand_log(sp.log(value), force=True)), x, pieces, depth + 1)
        return found
    critical = None
    if all(sp.degree(u, x) == 1 for u, _ in others):  # đạo hàm vẫn là tổng mũ, bớt một số hạng
        critical = _exp_sum(sum(c * u.coeff(x) * sp.exp(u) for u, c in others), x, pieces, depth + 1)
    return _monotone(1 + sum(c * sp.exp(u) for u, c in others), x, pieces, depth, critical)


def _split(pieces, cuts):
    out = []
    for a, b in pieces:
        points = [a] + [c for c in cuts if sp.N(a, 50) < sp.N(c, 50) < sp.N(b, 50)] + [b]
        out += zip(points, points[1:])
    return out


def _rolle(g, x, pieces, depth):
    g = sp.expand(g)
    waves = {k: sp.Dummy() for k in g.atoms(sp.sin, sp.cos, sp.tan, sp.cot) if k.has(x)}
    if waves:
        # x·A + B với A, B chỉ gồm sin, cos: nghiệm của A, và nghiệm của x + B/A (đạo hàm không còn x đứng ngoài sin, cos).
        plain, back = g.subs(waves), {v: k for k, v in waves.items()}
        if not plain.is_polynomial(x) or sp.degree(plain, x) != 1:
            raise _Fail("unsupported", "cannot find every critical point")
        a, b = (value.subs(back) for value in sp.Poly(plain, x).all_coeffs())
        cuts = _zeros(a, x, pieces, depth + 1)
        return cuts + _monotone(x + b / a, x, _split(pieces, cuts), depth)
    kernels = [k for k in g.atoms(sp.log, sp.exp) if k.has(x)]
    t = sp.Dummy("t")
    linear = g.subs(kernels[0], t) if len(kernels) == 1 else g
    if len(kernels) == 1 and linear.is_polynomial(t) and sp.degree(linear, t) == 1:
        # c·ln u + q hoặc c·e^u + q: chia cho c (hoặc c·e^u) thì đạo hàm hết siêu việt sau một bước.
        k = kernels[0]
        c, q = sp.Poly(linear, t).all_coeffs()
        if c.is_algebraic_expr(x) and q.is_algebraic_expr(x):
            cuts = _zeros(c, x, pieces, depth + 1)
            return cuts + _monotone(k + q / c if isinstance(k, sp.log) else 1 + q / c / k, x, _split(pieces, cuts), depth)
    return _monotone(g, x, pieces, depth)


def _monotone(g, x, pieces, depth, critical=None):
    if critical is None:
        critical = _zeros(sp.diff(g, x), x, pieces, depth + 1)
    found = []
    for a, b in pieces:
        for lo, hi in _split([(a, b)], critical):
            # Dấu ở hai đầu; tại mút của khoảng là giới hạn. Bằng 0 ở mút thì hàm đơn điệu không còn nghiệm bên trong.
            ends = []
            for at, side in ((lo, 1), (hi, -1)):
                value = _side_limit(g, x, at, side) if at in (a, b) else _at(g, x, at)
                if value is None:
                    raise _Fail("unsupported", "cannot evaluate")
                if at not in (a, b) and _is_zero(value) and at not in found:
                    found.append(at)
                ends.append(0 if value == 0 or value.is_finite and _is_zero(sp.N(value, 50)) else 1 if value > 0 else -1)
            if ends[0] * ends[1] < 0:
                found.append(_bisect(g, x, lo, hi, ends[0]))
    return found


def _bisect(g, x, lo, hi, sign):
    """Nghiệm duy nhất của hàm đơn điệu g trong (lo, hi); số hữu tỉ đơn giản thì trả giá trị chính xác."""
    middle = _inside(lo, hi)
    for infinite, at, side in ((-sp.oo, lo, -1), (sp.oo, hi, 1)):
        if at != infinite:
            continue
        step = 1
        while True:  # đi xa dần tới khi qua nghiệm
            edge = middle + side * step
            value = _at(g, x, edge)
            if value is None or step > 10**9:
                raise _Fail("unsupported", "cannot bracket a root")
            if value * sign * -side > 0:
                break
            step *= 2
        lo, hi = (edge, hi) if side < 0 else (lo, edge)
    import mpmath
    with mpmath.workdps(60):  # hàm mpmath nhanh hơn thay số vào biểu thức SymPy hàng chục lần
        f = sp.lambdify(x, g, "mpmath")
        lo, hi = mpmath.mpf(str(sp.N(lo, 60))), mpmath.mpf(str(sp.N(hi, 60)))
        for _ in range(180):
            middle = (lo + hi) / 2
            value = f(middle)
            if not isinstance(value, mpmath.mpf) or not mpmath.isfinite(value):
                raise _Fail("unsupported", "cannot evaluate")
            lo, hi = (middle, hi) if value * sign > 0 else (lo, middle)
        middle = sp.Float(mpmath.nstr(middle, 55), 50)
    simple = sp.Rational(str(middle)).limit_denominator(1000)
    return simple if abs(simple - middle) < sp.Float("1e-35") and sp.simplify(g.subs(x, simple)) == 0 else middle


def _domain(constraints, x, span):
    """Các khoảng mở mà mọi biểu thức con đều giải tích, tăng dần, trong khoảng span."""
    pieces, every = [span], []
    for u, kind in constraints:  # điều kiện của biểu thức con đứng trước, nên u đã xác định trên pieces
        if not pieces:
            break
        if not u.has(x):
            value = _at(u, x, 0)
            if value is None or (kind == ">0" and value <= 0) or (kind == "!=" and value == 0) or (kind == ">=0" and value < 0):
                raise _Fail("undefined", "outside the domain")
            continue
        cuts = _zeros(u, x, pieces)
        every += cuts
        split = _split(pieces, cuts)
        if kind != "!=":
            values = [_at(u, x, _inside(a, b)) for a, b in split]
            if None in values:
                raise _Fail("unsupported", "cannot evaluate")
            if kind == "odd" and min(values) < 0:
                raise _Fail("unsupported", "odd root of a negative number")
            split = [piece for piece, value in zip(split, values) if value > 0]
        pieces = split
    if any(_defined(constraints, x, c) for c in every if span[0] < c < span[1] and not any(
            sp.N(a, 50) <= sp.N(c, 50) <= sp.N(b, 50) for a, b in pieces)):
        raise _Fail("unsupported", "isolated point in the domain")
    return pieces


def _defined(constraints, x, at):
    for u, kind in constraints:
        value = _at(u, x, at)
        if value is None or (_is_zero(value) and kind in (">0", "!=")) or (value < 0 and kind == ">0") or (
                value < 0 and not _is_zero(value) and kind == ">=0"):
            return False
    return True


def _tidy(d, x):
    """y' dạng tích như sách: giữ nguyên biểu thức dưới căn, gộp mũ, đưa dấu trừ vào ngoặc (−(ln x − 1) thành 1 − ln x)."""
    roots = {}
    def hide(power):
        q = power.exp.q
        t = roots.setdefault((power.base, q), sp.Dummy(f"r{len(roots)}", positive=True))
        return t ** power.exp.p
    if d.has(sp.tan, sp.cot):  # tan² x + 1 thành 1/cos² x
        d = sp.trigsimp(d.replace(sp.tan, lambda u: sp.sin(u) / sp.cos(u)).replace(sp.cot, lambda u: sp.cos(u) / sp.sin(u)))
    d = d.replace(lambda e: e.is_Pow and e.base.has(x) and e.exp.is_Rational and not e.exp.is_Integer, hide)
    numerator, denominator = sp.fraction(sp.together(d))
    if numerator.has(sp.sin, sp.cos):  # gộp sin² + cos², 2·sin·cos
        numerator = sp.trigsimp(numerator)
    for (base, q), t in roots.items():
        if numerator.is_polynomial(t):
            numerator = sp.rem(numerator, t**q - base, t)
    d = sp.factor(numerator / denominator)
    if d.has(sp.exp):
        d = sp.powsimp(d, combine="exp").replace(lambda e: isinstance(e, sp.exp), lambda e: sp.exp(sp.expand(e.args[0])))
    if d.is_Mul and d.could_extract_minus_sign():
        factors = list(d.args)
        at = next((i for i, g in enumerate(factors) if g.is_Add), None)
        if at is not None:
            d = sp.Mul(-1, *factors[:at], sp.expand(-factors[at]), *factors[at + 1:])
    return d.subs([(t, base ** sp.Rational(1, q)) for (base, q), t in reversed(roots.items())])


# "\\sin^{2}{\\left(2 x \\right)}" -> "\\sin^{2} 2x" khi phía sau không có gì dễ đọc nhầm vào đối số.
_FN = re.compile(r"\\(ln|sin|cos|tan|cot|arcsin|arccos|arctan)(\^\{\d+\})?\{\\left\((\d* ?x|\d+) \\right\)\}(\^\{\d+\})?(?=\s*(?:$|[-+}&;]|\\(?:ln|sin|cos|tan|cot|right)(?![a-z])))")
_E_POWER = re.compile(r"e\^\{- ?(\d+)\}")


_LOG_RATIO = re.compile(r"\\frac\{\\ln (\d+)\}\{\\ln(?: (\d+)|\{\\left\((\\frac\{\d+\}\{\d+\}) \\right\)\})\}")


def _school(latex):
    """Viết như sách giáo khoa: ln x, ln² x, sin 2x; ln 3/ln 2 thành log₂ 3; giá trị e^{-1} thành 1/e."""
    if _E_POWER.fullmatch(latex):
        n = _E_POWER.fullmatch(latex)[1]
        return r"\frac{1}{e%s}" % ("" if n == "1" else "^{%s}" % n)
    latex = _FN.sub(lambda m: "\\" + m[1] + (m[2] or m[4] or "") + " " + m[3].replace(" ", ""), latex)
    return _LOG_RATIO.sub(lambda m: r"\log" + ("" if m[2] == "10" else f"_{{{m[2] or m[3]}}}") + " " + m[1], latex)


def _table(latex):
    if len(latex) > MAX_INPUT:
        raise _Fail("unsupported", "too long")
    latex = fix(latex)
    latex, given, _ = _take_span(latex)
    span = given or (-sp.oo, sp.oo)
    if _SYSTEM.fullmatch(latex):
        raise _Fail("unsupported", "a variation table needs one function")
    if INEQUALITY.search(latex):
        if given:
            raise _Fail("unsupported", "a sign table on an interval")
        return _sign_table(latex)[0]
    builder = _Builder()
    x, y, e = (sp.Symbol(name, real=True) for name in "xye")
    sides = [s.subs(e, sp.E) for s in _read(_FUNCTION_OF_X.sub("y=", latex, count=1), builder, funcs=True) if s is not None]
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
    waves = (sp.sin, sp.cos, sp.tan, sp.cot)
    if f.atoms(sp.Function) - f.atoms(sp.log, sp.exp, *waves):
        raise _Fail("unsupported", "absolute values")
    if f.has(*waves) and not given:
        span = sp.Integer(0), 2 * sp.pi  # đề khảo sát hàm lượng giác thường xét trên một đoạn

    rational = f.is_rational_function(x)
    # Miền xác định lấy từ công thức như đã viết: (x²−1)/(x−1) vẫn không xác định tại 1.
    constraints = [(u.subs(e, sp.E), kind) for u, kind in builder.constraints]
    if rational:
        f = sp.cancel(f)
    d = sp.cancel(sp.diff(f, x)) if rational else _tidy(sp.diff(f, x), x)
    if d == 0:
        raise _Fail("unsupported", "constant function")
    numerator, denominator = sp.fraction(d)
    if rational and max(sp.degree(g, x) for g in (*sp.fraction(f), numerator, *(u for u, _ in constraints if u.is_polynomial(x)))
                        ) > MAX_TABLE_DEGREE:
        raise _Fail("too_large", "degree too high")
    pieces = _domain(constraints, x, span)
    if not pieces:
        raise _Fail("undefined", "empty domain")
    zeros = _zeros(d, x, pieces)

    decimal = builder.decimal

    def value_at(at):
        value = _real(f.subs(x, at))
        return _cell(value if value.has(sp.asin) else _real(sp.simplify(value)), decimal)

    def limit_at(at, direction):
        if not rational:
            return _limit(_side_limit(f, x, at, direction), decimal)
        # Không phải cực của f đã rút gọn thì là điểm bị bỏ, giới hạn hữu hạn; còn lại là ±∞, đọc dấu sát điểm đó.
        if not _is_zero(_at(sp.fraction(f)[1], x, at)):
            return value_at(at)
        near = sp.N(at, 60) + direction * sp.Float("1e-25", 60)
        return r"+\infty" if sp.N(f.subs(x, near), 60) > 0 else r"-\infty"

    def slope(at, sides):
        """Ô y' tại một điểm hàm xác định: "0", "||" (không tồn tại) hoặc None (y' hữu hạn khác 0)."""
        values = [_side_limit(d, x, at, side) for side in sides]
        if any(v.is_infinite for v in values) or len(values) == 2 and sp.simplify(values[0] - values[1]) != 0:
            return "||"
        return "0" if _is_zero(sp.N(values[0], 50)) else None

    marks, columns, signs = [], [], []  # marks: điểm của từng cột
    for a, b in pieces:
        inner = [z for z in zeros if sp.N(a, 50) < sp.N(z, 50) < sp.N(b, 50)]
        if not marks or marks[-1] != a:
            if marks:
                signs.append("/")
            marks.append(a)
        for at in inner + [b]:
            sign = _at(d, x, _inside(marks[-1], at))
            if sign is None or _is_zero(sign):
                raise _Fail("unsupported", "sign of the derivative")
            signs.append("+" if sign > 0 else "-")
            marks.append(at)
    for i, at in enumerate(marks):
        live = [side for side, sign in ((-1, signs[i - 1] if i else "/"), (1, signs[i] if i < len(signs) else "/")) if sign != "/"]
        if at.is_infinite:
            columns.append({"x": _limit(at, decimal), "y": _limit(_side_limit(f, x, at, live[0]), decimal)})
            continue
        column = {"x": _cell(at, decimal)}
        if at in zeros:
            column.update(d="0", y=value_at(at))
        elif _defined(constraints, x, at):
            mark = slope(at, live)
            column.update({"d": mark} if mark else {}, y=value_at(at))
        else:
            column["d"] = "||"
            column.update({"left" if side < 0 else "right": limit_at(at, side) for side in live})
        columns.append(column)
    # Điểm nằm trong miền mà y' tồn tại, khác 0 thì không phải cột (vd chỗ biểu thức dưới căn chạm 0 rồi đi tiếp).
    for i in range(len(columns) - 2, 0, -1):
        if "d" not in columns[i] and "/" not in signs[i - 1:i + 1]:
            del columns[i], marks[i], signs[i]
    if len(columns) - 2 > MAX_TABLE_POINTS:
        raise _Fail("too_large", "too many critical points")
    _verify(f, x, marks, signs)
    if rational:
        derivative = sp.expand(numerator) if denominator == 1 else sp.expand(numerator) / sp.factor(denominator)
    else:
        derivative = d
    return {"derivative": _latex(derivative), "columns": columns, "signs": signs}


def _sign_table(latex, answer=None):
    """Bảng xét dấu: mỗi nhân tử một hàng, hàng cuối là cả biểu thức (vế trái − vế phải, hoặc vế khác 0 giữ như đã viết).

    Trả (bảng, phần cho lời giải từng bước: (biểu thức, dấu so với 0, hệ số, nhân tử tử, nhân tử mẫu, có phải tách nhân tử không)).
    answer: đáp án của _solve() nếu đã tính."""
    answer = answer or _solve(latex)
    builder = _Builder()
    sides, sign = _sides(latex, builder)
    if len(sides) != 2 or None in sides or len(builder.names) != 1 or builder.radicands:
        raise _Fail("unsupported", "sign table for this form")
    name = next(iter(builder.names))
    x = sp.Symbol(name, real=True)
    if not all(side.is_rational_function(x) for side in sides) or not all(d.is_polynomial(x) for d in builder.denominators):
        raise _Fail("unsupported", "sign table for this form")
    steps = _Steps(x, builder.decimal)
    texts, whole = INEQUALITY.split(latex)[::2], None
    if sides[1] == 0:
        F, whole = sides[0], texts[0].strip()
    elif sides[0] == 0:
        F, whole, sign = sides[1], texts[1].strip(), _FLIP[sign]
    else:
        F = sides[0] - sides[1]
    if whole:
        top, bottom = sp.fraction(sp.together(F))
        split = (top, bottom) != sp.fraction(F)  # đề chưa ở dạng tích, thương
    else:  # quy đồng theo mẫu chung nhỏ nhất
        bottom = sp.Integer(1)
        for d in builder.denominators:
            if d.has(x):
                bottom = sp.lcm(bottom, d)
        top = sp.expand(sp.cancel(F * bottom))
        if not top.is_polynomial(x):
            raise _Fail("unsupported", "sign table for this form")
        split = False

    def factors(side):
        """(hệ số, [(nhân tử, số mũ)]); nhân tử bậc ≤ 2 giữ như đã viết, bậc cao hơn thì tách trên ℚ."""
        nonlocal split
        scale, found = sp.Integer(1), []
        for arg in sp.Mul.make_args(side):
            base, power = arg.as_base_exp()
            if not base.has(x):
                scale *= arg
                continue
            poly = sp.Poly(base, x)
            if not (poly.domain.is_ZZ or poly.domain.is_QQ):
                raise _Fail("unsupported", "sign table needs rational coefficients")
            if poly.degree() <= 2:
                found.append((sp.expand(base), power))
                continue
            split = True
            content, pieces = poly.factor_list()
            scale *= content**power
            found += [(f.as_expr(), k * power) for f, k in pieces]
        if any(sp.degree(f, x) > 2 for f, _ in found):
            raise _Fail("unsupported", "a factor of degree 3 or more")
        return scale, found

    (scale, above), (under, below) = factors(top), factors(bottom)
    if not above + below:
        raise _Fail("unsupported", "no variable left")
    roots = {f: _polynomial_roots(f, x) for f, _ in above + below}
    order = lambda p: (sp.degree(p[0], x), sp.N(roots[p[0]][0], 30) if roots[p[0]] else 0)
    above.sort(key=order)
    below.sort(key=order)
    parts = scale / under, above[:], below[:]
    if scale * under < 0:  # dấu trừ đứng ngoài: gộp vào nhân tử bậc 1 đầu tiên, không có thì thành một hàng riêng
        i = next((i for i, (_, k) in enumerate(above) if k == 1), None)
        if i is None:
            above.insert(0, (sp.Integer(-1), 1))
            roots[above[0][0]] = []
        else:
            f = -above[i][0]
            roots[f] = roots[above[i][0]]
            above[i] = (f, 1)

    def label(f, k):
        return steps.polynomial(f) if k == 1 else (f"{x}" if f == x else rf"\left({steps.polynomial(f)}\right)") + f"^{{{k}}}"

    excluded = [r for d in (*builder.denominators, *(f for f, _ in below)) if d.has(x) for r in _polynomial_roots(d, x)]
    marks = []
    for at in sorted((*excluded, *(r for found in roots.values() for r in found)), key=lambda r: sp.N(r, 50)):
        if not marks or not _is_zero(sp.N(at - marks[-1], 50)):
            marks.append(at)
    if len(marks) > MAX_TABLE_POINTS or len(above) + len(below) > MAX_SIGN_ROWS:
        raise _Fail("too_large", "too many roots or factors")
    ends = [-sp.oo, *marks, sp.oo]
    middles = [_inside(a, b) for a, b in zip(ends, ends[1:])]
    among = lambda at, found: any(_is_zero(sp.N(at - r, 50)) for r in found)
    split |= any(not among(at, [r for f, _ in below for r in roots[f]]) for at in excluded)  # mẫu đã rút gọn mất

    def row(text, value, zeros, poles=()):
        return {"label": text, "marks": ["", *("||" if among(at, poles) else "0" if among(at, zeros) else "" for at in marks), ""],
                "signs": ["+" if sp.N(value.subs(x, m), 50) > 0 else "-" for m in middles]}

    rows = [row(label(f, k), f**k, roots[f]) for f, k in above + below]
    if not whole:
        whole = steps.polynomial(top)
        if bottom.has(x):
            under = " ".join(label(f, k) if k > 1 or f == x or len(below) == 1 else rf"\left({label(f, k)}\right)" for f, k in below)
            whole = rf"\frac{{{whole}}}{{{under}}}"
    last = row(whole, F, [r for f, _ in above for r in roots[f]], excluded)
    if any(math.prod(1 if r["signs"][i] == "+" else -1 for r in rows) != (1 if s == "+" else -1) for i, s in enumerate(last["signs"])):
        raise _Fail("unsupported", "sign table check failed")
    # Chốt chặn: tập nghiệm đọc từ hàng cuối phải đúng là đáp án của solve().
    good, found = ("+" if sign[0] == ">" else "-"), []
    takes = [False, *(mark == "0" and len(sign) == 2 for mark in last["marks"][1:-1]), False]
    for i, s in enumerate((*last["signs"], None)):
        if i and last["signs"][i - 1] == good:
            if s == good and takes[i]:
                continue
            found[-1][1], found[-1][3] = ends[i], takes[i]
        elif s != good and takes[i]:
            found.append([ends[i], ends[i], True, True])
        if s == good:
            found.append([ends[i], None, takes[i], False])
    if _intervals(name, found, builder.decimal) != answer:
        raise _Fail("unsupported", "sign table check failed")
    return {"variable": name, "columns": [{"x": _limit(at, builder.decimal) if at.is_infinite else _cell(at, builder.decimal)} for at in ends],
            "rows": [last] if len(rows) == 1 and not below else rows + [last]}, (whole, sign, *parts, split)


def _verify(f, x, marks, signs):
    """Chốt chặn cuối: tính số f tại nhiều điểm, phải đơn điệu đúng như dấu y' trên từng khoảng."""
    for a, b, sign in zip(marks, marks[1:], signs):
        if sign == "/":
            continue
        middle = _inside(a, b)
        left = [middle - 2**k for k in range(5, -1, -1)] if a == -sp.oo else [a + (middle - a) * sp.Rational(k, 8) for k in range(1, 8)]
        right = [middle + 2**k for k in range(6)] if b == sp.oo else [middle + (b - middle) * sp.Rational(k, 8) for k in range(1, 8)]
        values = [_at(f, x, sp.N(p, 50)) for p in left + [middle] + right]
        if None in values or any((q - p) * (1 if sign == "+" else -1) < -sp.Float("1e-30") * (1 + abs(p))
                                 for p, q in zip(values, values[1:])):
            raise _Fail("unsupported", "table check failed")


def table(latex):
    """Bảng biến thiên của y = f(x) (đa thức, phân thức, căn, mũ, logarit, lượng giác), trên R hoặc trên "x \\in [a; b]": {"derivative", "columns", "signs"} hoặc {"error"}."""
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
            body = {"graph": graph, "table": table, "steps": steps}.get(op, solve)(latex)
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


_K = r" \quad \left(k \in \mathbb{Z}\right)"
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
    # Mũ, logarit, lượng giác
    (r"\sin\frac{\pi}{6}", r"= \frac{1}{2} = 0,5"), (r"\log 100", "= 2"), (r"\ln e^2", "= 2"),
    (r"\log_2 3", r"= \log_{2} 3 \approx 1,585"), (r"\sin^2 x+\cos^2 x", "= 1"),
    (r"\log_2(x-1)=3", "x = 9"), ("2^x=5", r"x = \log_{2} 5 \approx 2,3219"), ("e^x=2", r"x = \ln 2 \approx 0,6931"),
    (r"\log_2 x+\log_2(x-1)=1", "x = 2"), (r"\ln(x-3)=\ln(1-x)", r"x \in \emptyset"),  # nghiệm ngoại lai
    ("4^x-3.6^x+2.9^x=0", r"x \in \left\{\log_{\frac{2}{3}} 2; 0\right\}"), ("2^x+3^x=5^x", "x = 1"),
    (r"\ln^2 x-3\ln x+2=0", r"x \in \left\{e; e^{2}\right\}"), ("x^2=2^x", r"x \approx \left\{-0,7667; 2; 4\right\}"),
    (r"\sin x=\frac{1}{2}", r"x = \frac{\pi}{6} + k2\pi \; \vee \; x = \frac{5 \pi}{6} + k2\pi" + _K),
    (r"\cos x=\frac{1}{3}", r"x = \pm \arccos{\left(\frac{1}{3} \right)} + k2\pi" + _K),
    (r"\sin x=0", r"x = k\pi" + _K), (r"\tan x=1", r"x = \frac{\pi}{4} + k\pi" + _K), (r"\sin x=2", r"x \in \emptyset"),
    (r"\frac{\sin 2x}{1-\cos x}=0", r"x = \pi + k2\pi \; \vee \; x = \frac{\pi}{2} + k\pi" + _K),
    (r"\sin 3x=\cos x", r"x = \frac{\pi}{4} + k\pi \; \vee \; x = \frac{\pi}{8} + k\frac{\pi}{2}" + _K),
    (r"\sin x=\frac{1}{2}, x\in[0;2\pi]", r"x \in \left\{\frac{\pi}{6}; \frac{5 \pi}{6}\right\}"),
    (r"\sin x=0, x\in(0;2\pi]", r"x \in \left\{\pi; 2 \pi\right\}"),  # mút hở không tính, mút đóng tính
    (r"\sin x=\frac{1}{3}, x\in[0;\pi]", r"x \approx \left\{0,3398; 2,8018\right\}"),
    (r"\ln(\sin x-2)=\tan x", r"x \in \emptyset"),  # miền rỗng trước khi xét tan
    (r"x^2-5x+6=0, x\in[0;2]", "x = 2"), (r"x^2-5x+6=0, x\in[0;2)", r"x \in \emptyset"), (r"x^2=4, x\in(0;+\infty)", "x = 2"),
    (r"x^2=2^x, x\in[0;4]", r"x \in \left\{2; 4\right\}"), (r"\ln^2 x=1, x\in(1;+\infty)", r"x = e \approx 2,7183"),
    # Bất phương trình
    ("x^2-3x+2>0", r"x \in \left(-\infty; 1\right) \cup \left(2; +\infty\right)"), (r"\[x^2-3x+2 \leqslant 0\]", r"x \in \left[1; 2\right]"),
    ("2x-6<0", r"x \in \left(-\infty; 3\right)"), ("-2x≥3", r"x \in \left(-\infty; - \frac{3}{2}\right]"), ("0,5x>1,25", r"x \in \left(2,5; +\infty\right)"),
    (r"(x-1)^2\le 0", "x = 1"), ("(x-1)^2>0", r"x \neq 1"), ("x^2+1>0", r"x \in \mathbb{R}"), ("x^2+1<0", r"x \in \emptyset"),
    (r"x^2(x-3)\ge 0", r"x \in \left\{0\right\} \cup \left[3; +\infty\right)"), (r"(x-1)^2(x-2)^2\le 0", r"x \in \left\{1; 2\right\}"),
    ("x+1>x", r"x \in \mathbb{R}"), ("x+1<x", r"x \in \emptyset"), (r"x+1\ge x+1", r"x \in \mathbb{R}"), ("x+1>x+1", r"x \in \emptyset"),
    (r"\frac{x-1}{x-2}\ge 0", r"x \in \left(-\infty; 1\right] \cup \left(2; +\infty\right)"), (r"\frac{x}{x}>0", r"x \neq 0"),
    (r"\frac{1}{x}<1", r"x \in \left(-\infty; 0\right) \cup \left(1; +\infty\right)"), (r"\frac{x^2-1}{x-1}>2", r"x \in \left(1; +\infty\right)"),
    (r"\sqrt{x}<3", r"x \in \left[0; 9\right)"), (r"\sqrt{x-1}\ge x-3", r"x \in \left[1; 5\right]"), (r"\sqrt{x-2}\le 0", "x = 2"),
    (r"\frac{1}{\sqrt{x}}>1", r"x \in \left(0; 1\right)"), (r"\sqrt{x}>-1", r"x \in \left[0; +\infty\right)"),
    ("2^x>8", r"x \in \left(3; +\infty\right)"), (r"\left(\frac12\right)^x>4", r"x \in \left(-\infty; -2\right)"), ("e^x<2", r"x \in \left(-\infty; \ln 2\right)"),
    (r"4^x-5.2^x+4\le 0", r"x \in \left[0; 2\right]"), (r"\log_2 x\le 3", r"x \in \left(0; 8\right]"),
    (r"\log_{\frac12}(x-1)>2", r"x \in \left(1; \frac{5}{4}\right)"), (r"\ln^2 x-3\ln x+2<0", r"x \in \left(e; e^{2}\right)"),
    (r"\ln(2x+1)\le 4", r"x \in \left(- \frac{1}{2}; - \frac{1}{2} + \frac{e^{4}}{2}\right]"),
    ("x^3-3x+1>0", r"x \approx \left(-1,8794; 0,3473\right) \cup \left(1,5321; +\infty\right)"),
    (r"x^2-2<0", r"x \in \left(- \sqrt{2}; \sqrt{2}\right)"), ("y^2>4", r"y \in \left(-\infty; -2\right) \cup \left(2; +\infty\right)"),
    (r"x^2-3x+2>0, x\in[0;3]", r"x \in \left[0; 1\right) \cup \left(2; 3\right]"), (r"x^2-3x+2>0, x\in(0;3)", r"x \in \left(0; 1\right) \cup \left(2; 3\right)"),
    (r"\sqrt{x-2}\ge 0, x\in[0;2]", "x = 2"), (r"x>5, x\in[0;5]", r"x \in \emptyset"), (r"x\ge 5, x\in[0;5]", "x = 5"),
    (r"\sin x>\frac12, x\in[0;2\pi]", r"x \in \left(\frac{\pi}{6}; \frac{5 \pi}{6}\right)"), (r"\tan x\ge 1, x\in[0;\pi]", r"x \in \left[\frac{\pi}{4}; \frac{\pi}{2}\right)"),
    ("2+2>5", "4 < 5"), (r"2^{10}\ge 10^3", "1024 > 1000"), (r"\begin{cases}x>1\end{cases}", r"x \in \left(1; +\infty\right)"),
    (r"\ln(2x+1)=4", r"x = - \frac{1}{2} + \frac{e^{4}}{2} \approx 26,7991"), ("e+2=5", "e = 3"), ("e^2=", r"= e^{2} \approx 7,3891"),
]

ERRORS = [
    ("1/0", "undefined"), (r"\sqrt{-4}", "undefined"), (r"\frac{x}{x-x}=1", "undefined"),
    ("9^{9^{9}}", "too_large"), ("((9^{999})^{999})^{999}", "too_large"),
    ("2x+3y=5", "unsupported"), (r"\begin{matrix}x=1\\y=2\end{matrix}", "unsupported"), (r"75 \\ 9", "unsupported"),
    (r"3 \quad 4", "unsupported"), (r"\int x dx", "unsupported"),
    (r"\sin x=x", "unsupported"), ("|x-1|=2", "unsupported"), (r"\tan\frac{\pi}{2}", "undefined"), (r"\ln x^2=2\ln x", "unsupported"),
    (r"\sin x=\sin x, x\in[0;1]", "unsupported"), (r"x=x, x\in[0;1]", "unsupported"), (r"x^2, x\in[0;1]", "unsupported"), (r"\cos x=1, x\in[0;+\infty)", "unsupported"), (r"\sin x=1, x\in[2;1]", "undefined"),
    ("", "unsupported"), ("x+", "unsupported"),
    ("1<x<3", "unsupported"), ("x>", "unsupported"), ("x=2>1", "unsupported"), ("x+y>1", "unsupported"), ("|x|<3", "unsupported"),
    (r"\sin x>0", "unsupported"), (r"\sqrt{-1-x^2}>0>1", "unsupported"), (r"\frac{x}{x-x}>1", "undefined"), (r"mx>1", "unsupported"),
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
    (r"\begin{cases}y=ax\\ y=1\end{cases}", ["a"], 2, [(3, {"a": 2}, [6, 1])], []),
    (r"\begin{cases}y=mx+n\\ x^2+y^2=25\end{cases}", ["m", "n"], 3, [(0, {"m": 2, "n": 1}, [1, -5, 5])], []),
    (r"\begin{cases}y=\sin x\\ y=0\end{cases}", [], 2, [(0, {}, [0, 0])], []),  # giải không được: không có giao điểm
]

PIECEWISE = [  # (đầu vào, [(from, to, from hở, to hở)])
    (r"y=\begin{cases}x^2&x\ge 0\\ -x&x<0\end{cases}", [(0, None, False, False), (None, 0, False, True)]),
    (r"$f(x)=\begin{cases}x^2+1, & \text{khi } x\geq 1\\ ax & \text{nếu } x<1\end{cases}$", [(1, None, False, False), (None, 1, False, True)]),
    (r"y=\left\{\begin{array}{ll}x&0\leqslant x<\frac{5}{2}\\ 2&x=3\end{array}\right.", [(0, 2.5, False, True), (3, 3, False, False)]),
    (r"y=\begin{cases}\frac{\sin x}{x}&x\ne 0\\ 1&x=0\end{cases}", [(None, 0, False, True), (0, None, True, False), (0, 0, False, False)]),
    (r"y=\begin{cases}1 khi x>-1\\ 0 khi -1 \ge x\end{cases}", [(-1, None, True, False), (None, -1, False, False)]),
]

GRAPH_SPANS = [  # (đầu vào, (from, to, from hở, to hở))
    (r"y=x^2, x\in[0;2]", (0, 2, False, False)),
    (r"\[y=\sin x,\ x\in\left(-\pi;\pi\right]\]", (-math.pi, math.pi, True, False)),
    (r"y=ax+1, x\in(0;+\infty)", (0, None, True, False)),
]

PARAM_LINES = [  # (đầu vào, tham số, các đường đứng lúc đó)
    ("x+my=2", {"m": 0}, [2]), ("x+my=2", {"m": 1}, []), ("my=x^2", {"m": 0}, []), ("(m-1)y=x-3", {"m": 1}, [3]),
    ("mx+ny=1", {"m": 2, "n": 0}, [0.5]), ("mx+ny=1", {"m": 0, "n": 0}, []), ("mx+ny=1", {"m": 0, "n": 1}, []),
    ("mx+ny=0", {"m": 0, "n": 0}, []), ("mx+ny=0", {"m": 2, "n": 0}, [0]), ("mx+my=m", {"m": 0}, []),
    ("mx=m", {"m": 0}, []), ("mx=m", {"m": 2}, [1]), ("mx=0", {"m": 0}, []),
    ("x=m", {"m": -3}, [-3]), ("mx=2", {"m": 4}, [0.5]), ("mx=2", {"m": 0}, []),
    (r"\begin{cases}x=m\\ y=x^2\end{cases}", {"m": 2}, [2]), (r"\begin{cases}x+my=2\\ mx+y=1\end{cases}", {"m": 0}, [2]),
    (r"y=\frac{x}{m}", {"m": 0}, []), ("y=mx+1", {"m": 0}, []), (r"x+my=2, x\in[0;1]", {"m": 0}, []),
]

GRAPH_ERRORS = [
    (r"x=m, x\in[0;1]", "unsupported"), ("x^2=m", "unsupported"), ("m=2", "unsupported"), (r"\frac{x}{m}=2", "unsupported"),
    (r"x^2+y^2=1, x\in[0;1]", "unsupported"), (r"y=x, x\in[1;0]", "undefined"),
    (r"y=\begin{cases}x&x>0\\ 1&x\le 0\end{cases}, x\in[0;1]", "unsupported"),
    ("x+2=5", "unsupported"), ("5", "unsupported"), ("2+3=", "unsupported"), ("y^3=x", "unsupported"),
    (r"\sin y=x", "unsupported"), ("y=a+b+c+d+f", "unsupported"), (r"y=\int x", "unsupported"),
    (r"\begin{cases}x+y=z\\ x-y=1\end{cases}", "unsupported"), (r"\begin{cases}y=mx\\ y=x\\ y=1\end{cases}", "unsupported"),
    (r"\begin{cases}y=mx\\ m=2\end{cases}", "unsupported"), (r"\begin{cases}a+b=1\\ a-b=0\end{cases}", "unsupported"),
    (r"\begin{cases}y^3=x\\ y=1\end{cases}", "unsupported"), ("y=x+", "unsupported"), (r"y=\frac{1}{0}", "undefined"),
    (r"y=\log_1 x", "undefined"), (r"y=\log_{-2} x", "undefined"), (r"y=\sin_2 x", "unsupported"),
    (r"y=\begin{cases}x&x+1>0\\ 1&x<0\end{cases}", "unsupported"), (r"y=\begin{cases}x\\ 1&x<0\end{cases}", "unsupported"),
    (r"y=\begin{cases}x&2<x<1\end{cases}", "undefined"), (r"y=\begin{cases}x&0<x>1\end{cases}", "unsupported"),
]


I = r"\infty"
TABLES = [
    # (đầu vào, y', [(x, y' tại đó hoặc None ở mút, y hoặc (trái, phải), None = phía không xác định)], dấu y' từng khoảng)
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
    # Căn: mút hữu hạn, khoảng không xác định, y' không tồn tại mà y có giá trị
    (r"y=\sqrt{4-x^2}", r"- \frac{x}{\sqrt{4 - x^{2}}}", [("-2", "||", "0"), ("0", "0", "2"), ("2", "||", "0")], "+-"),
    (r"y=\sqrt{x^2-1}", r"\frac{x}{\sqrt{x^{2} - 1}}",
     [("-" + I, None, "+" + I), ("-1", "||", "0"), ("1", "||", "0"), ("+" + I, None, "+" + I)], "-/+"),
    (r"y=x+\sqrt{4-x^2}", r"\frac{\sqrt{4 - x^{2}} - x}{\sqrt{4 - x^{2}}}",
     [("-2", "||", "-2"), (r"\sqrt{2}", "0", r"2 \sqrt{2}"), ("2", "||", "2")], "+-"),
    (r"y=(x-2)\sqrt{x}", r"\frac{3 x - 2}{2 \sqrt{x}}",
     [("0", "||", "0"), (r"\frac{2}{3}", "0", r"- \frac{4 \sqrt{6}}{9}"), ("+" + I, None, "+" + I)], "-+"),
    (r"y=\sqrt{x^2-2x+1}", r"\frac{x - 1}{\sqrt{x^{2} - 2 x + 1}}",
     [("-" + I, None, "+" + I), ("1", "||", "0"), ("+" + I, None, "+" + I)], "-+"),
    (r"y=x^{\frac{1}{2}}", r"\frac{1}{2 \sqrt{x}}", [("0", "||", (None, "0")), ("+" + I, None, "+" + I)], "+"),  # mũ không nguyên: x > 0
    # Mũ, logarit
    ("y=xe^x", r"\left(x + 1\right) e^{x}", [("-" + I, None, "0"), ("-1", "0", r"- \frac{1}{e}"), ("+" + I, None, "+" + I)], "-+"),
    (r"y=x^2e^{-x}", r"x \left(2 - x\right) e^{- x}",
     [("-" + I, None, "+" + I), ("0", "0", "0"), ("2", "0", r"\frac{4}{e^{2}}"), ("+" + I, None, "0")], "-+-"),
    (r"y=4^x-2^{x+1}", r"2 \left(4^{x} - 2^{x}\right) \ln 2",
     [("-" + I, None, "0"), ("0", "0", "-1"), ("+" + I, None, "+" + I)], "-+"),
    (r"y=\ln x", r"\frac{1}{x}", [("0", "||", (None, "-" + I)), ("+" + I, None, "+" + I)], "+"),
    (r"y=\frac{\ln x}{x}", r"\frac{1 - \ln x}{x^{2}}",
     [("0", "||", (None, "-" + I)), ("e", "0", r"\frac{1}{e}"), ("+" + I, None, "0")], "+-"),
    (r"y=\frac{x}{\ln x}", r"\frac{\ln x - 1}{\ln^{2} x}",
     [("0", "||", (None, "0")), ("1", "||", ("-" + I, "+" + I)), ("e", "0", "e"), ("+" + I, None, "+" + I)], "--+"),
    (r"y=\ln(x^2-1)", r"\frac{2 x}{\left(x - 1\right) \left(x + 1\right)}",
     [("-" + I, None, "+" + I), ("-1", "||", ("-" + I, None)), ("1", "||", (None, "-" + I)), ("+" + I, None, "+" + I)], "-/+"),
    # e^x > 2x với mọi x: chứng minh bằng Rolle; nghiệm siêu việt chỉ viết được gần đúng
    (r"y=e^x-x^2", r"e^{x} - 2 x", [("-" + I, None, "-" + I), ("+" + I, None, "+" + I)], "+"),
    (r"y=x\ln x-x^2+x", r"\ln x - 2 x + 2",
     [("0", "||", (None, "0")), (r"\approx 0,2032", "0", r"\approx -0,1619"), ("1", "0", "0"), ("+" + I, None, "-" + I)], "-+-"),
    # Lượng giác: mặc định [0; 2π]
    (r"y=\sin x", r"\cos x", [("0", None, "0"), (r"\frac{\pi}{2}", "0", "1"), (r"\frac{3 \pi}{2}", "0", "-1"), (r"2 \pi", None, "0")], "+-+"),
    (r"y=x+2\cos x, x\in\left[0;\pi\right]", r"1 - 2 \sin x",
     [("0", None, "2"), (r"\frac{\pi}{6}", "0", r"\frac{\pi}{6} + \sqrt{3}"), (r"\frac{5 \pi}{6}", "0", r"- \sqrt{3} + \frac{5 \pi}{6}"),
      (r"\pi", None, r"-2 + \pi")], "+-+"),
    (r"y=\tan x,\ x\in(-\frac{\pi}{2};\frac{\pi}{2})", r"\frac{1}{\cos^{2} x}",
     [(r"- \frac{\pi}{2}", "||", (None, "-" + I)), (r"\frac{\pi}{2}", "||", ("+" + I, None))], "+"),
    (r"y=\frac{\sin x}{2+\cos x}", r"\frac{2 \cos x + 1}{\left(\cos x + 2\right)^{2}}",
     [("0", None, "0"), (r"\frac{2 \pi}{3}", "0", r"\frac{\sqrt{3}}{3}"), (r"\frac{4 \pi}{3}", "0", r"- \frac{\sqrt{3}}{3}"), (r"2 \pi", None, "0")], "+-+"),
    (r"y=x\sin x", r"x \cos x + \sin x",
     [("0", "0", "0"), (r"\approx 2,0288", "0", r"\approx 1,8197"), (r"\approx 4,9132", "0", r"\approx -4,8145"), (r"2 \pi", None, "0")], "+-+"),
    (r"\[y=x^3-3x, x\in[0;2]\]", "3 x^{2} - 3", [("0", None, "0"), ("1", "0", "-2"), ("2", None, "2")], "-+"),
    (r"y=x^3-3x, x\in(0;+\infty)", "3 x^{2} - 3", [("0", None, "0"), ("1", "0", "-2"), ("+" + I, None, "+" + I)], "-+"),
]

SIGN_TABLES = [  # (đầu vào, các mốc x, [(nhân tử, dấu và ký hiệu tại mốc xen kẽ)])
    (r"x^2-3x+2\ge 0", ["1", "2"], [("x^2-3x+2", "+0-0+")]),
    ("3>x", ["3"], [("-x + 3", "+0-")]),
    ("x^2+1>0", [], [("x^2+1", "+")]),
    (r"(1-x)(x^2-4)\le 0", ["-2", "1", "2"], [("-x + 1", "+ +0- -"), ("x^{2} - 4", "+0- -0+"), ("(1-x)(x^2-4)", "+0-0+0-")]),
    (r"\frac{x-1}{x+2}\ge 0", ["-2", "1"], [("x - 1", "- -0+"), ("x + 2", "-0+ +"), (r"\frac{x-1}{x+2}", "+|-0+")]),
    (r"\frac{x^2-1}{x-1}>0", ["-1", "1"], [("x^{2} - 1", "+0-0+"), ("x - 1", "- -0+"), (r"\frac{x^2-1}{x-1}", "-0+|+")]),  # nhân tử bị triệt tiêu
    (r"\frac{x^2}{x}>0", ["0"], [(r"\frac{x^2}{x}", "-|+")]),
    (r"\frac{1}{x}>1", ["0", "1"], [("-x + 1", "+ +0-"), ("x", "-0+ +"), (r"\frac{-x + 1}{x}", "-|+0-")]),
    (r"-(x-1)^2(x+3)\ge 0", ["-3", "1"], [("-x - 3", "+0- -"), (r"\left(x - 1\right)^{2}", "+ +0+"), ("-(x-1)^2(x+3)", "+0-0-")]),  # nghiệm kép
    (r"\frac{-1}{x-2}<0", ["2"], [("-1", "- -"), ("x - 2", "-0+"), (r"\frac{-1}{x-2}", "+|-")]),
    (r"\frac{x}{x-1}+\frac{1}{x+1}\le\frac{2}{x^2-1}", ["-3", "-1", "1"],
     [("x^{2} + 2 x - 3", "+0- -0+"), ("x^{2} - 1", "+ +0-0+"), (r"\frac{x^{2} + 2 x - 3}{x^{2} - 1}", "+0-|+|+")]),
    ("x>0,5x^2", ["0", "2"], [("-0,5 x^{2} + x", "-0+0-")]),
]
SIGN_ERRORS = [
    ("x+1>x", "unsupported"), ("x^3-3x+1>0", "unsupported"), (r"\sqrt{x}>1", "unsupported"), ("2^x>1", "unsupported"), (r"x>1, x\in[0;5]", "unsupported"),
    ("1<2", "unsupported"), (r"\frac{1}{\frac{1}{x}}>0", "unsupported"), (r"\sqrt{2}x>1", "unsupported"), ("y>x", "unsupported"), ("1<x<3", "unsupported"),
    (r"\frac{x}{x-x}>1", "undefined"), ("(x-1)(x-2)(x-3)(x-4)(x-5)(x-6)(x-7)>0", "too_large"),
]
TABLE_ERRORS = [
    (r"y=\sin x, x\in[0;+\infty)", "unsupported"), (r"y=\sin 4x", "too_large"), (r"y=e^x+\sin x", "unsupported"),
    (r"y=x^2, x\in[2;1]", "undefined"), (r"y=x^2, x\in[0;a]", "unsupported"),
    ("y=ax^2", "unsupported"), ("x+2=5", "unsupported"), ("y=5", "unsupported"),
    (r"y=\sqrt{x^2}", "unsupported"), (r"y=\sqrt[3]{x}", "unsupported"), (r"y=\sqrt{-1-x^2}", "undefined"),
    (r"y=\ln(-x^2)", "undefined"), (r"y=\sqrt{(x^2-2x+1)(x-3)}", "unsupported"),
    ("y=x^9", "too_large"), (r"\begin{cases}y=x\\ y=1\end{cases}", "unsupported"),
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
            column.update({k: v for k, v in zip(("left", "right"), y) if v} if isinstance(y, tuple) else {"y": y})
            want.append(column)
        assert got["columns"] == want, (latex, got["columns"], want)
    for latex, marks, rows in SIGN_TABLES:
        got = table(latex)
        assert "error" not in got and [c["x"] for c in got["columns"]] == [r"-\infty", *marks, r"+\infty"], (latex, got)
        text = [(r["label"], "".join(s + {"": " ", "||": "|"}.get(m, m) for s, m in zip(r["signs"], r["marks"][1:])).strip()) for r in got["rows"]]
        assert text == rows, (latex, text, rows)
    for latex, code in TABLE_ERRORS + SIGN_ERRORS:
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
    assert graph(r"\begin{cases}y=mx\\ y=x^2\end{cases}")["cross"] is True and "cross" not in graph("y=mx")
    vertical = graph(r"\begin{cases}x=2\\ y=x^2\end{cases}")
    for latex, env, want in PARAM_LINES:
        got = graph(latex)
        assert "error" not in got, (latex, got)
        lines = [_value(c["at"], env) for c in got["curves"] if "at" in c and ("zero" not in c or _value(c["zero"], env) == 0)]
        lines = [v for v in lines if math.isfinite(v)]
        assert len(lines) == len(want) and all(math.isclose(a, b, abs_tol=1e-9) for a, b in zip(lines, want)), (latex, env, lines)
    assert vertical["curves"][0] == {"row": 0, "x": 2.0} and vertical["points"] == [[2.0, 4.0]], vertical
    for latex, want in PIECEWISE:
        got = graph(latex)
        assert "error" not in got and [(c.get("from"), c.get("to"), c.get("fromOpen", False), c.get("toOpen", False))
                                       for c in got["curves"]] == want, (latex, got)
    for latex, want in GRAPH_SPANS:
        got = graph(latex)
        assert "error" not in got and [(c.get("from"), c.get("to"), c.get("fromOpen", False), c.get("toOpen", False))
                                       for c in got["curves"]] == [want], (latex, got)
    for latex, code in GRAPH_ERRORS:
        got = graph(latex)
        assert got.get("error", ("",))[0] == code, (latex, got, code)


STEPS = [  # (đầu vào, các dòng)
    ("5-2x=3x+1", [r"\Leftrightarrow -2 x + 5 = 3 x + 1", r"\Leftrightarrow -5 x = -4", r"\Leftrightarrow x = \frac{4}{5} = 0,8"]),
    (r"\frac{x+1}{2}=\frac{x}{3}", [r"\Leftrightarrow 3 x + 3 = 2 x", r"\Leftrightarrow x = -3"]),
    ("0,5x+1=2,5", [r"\Leftrightarrow 0,5 x = 1,5", r"\Leftrightarrow x = 3"]),
    ("x+1=x+2", [r"\Leftrightarrow 0 x = 1", r"\Leftrightarrow x \in \emptyset"]),
    ("2x^2=3x-1", [r"\Leftrightarrow 2 x^{2} - 3 x + 1 = 0", r"\Delta = \left(-3\right)^{2} - 4 \cdot 2 \cdot 1 = 1 > 0",
                   r"x_{1} = \frac{3 - \sqrt{1}}{2 \cdot 2} = \frac{1}{2}", r"x_{2} = \frac{3 + \sqrt{1}}{2 \cdot 2} = 1",
                   r"\Rightarrow x \in \left\{\frac{1}{2}; 1\right\}"]),
    ("x^2+16=0", [r"\Leftrightarrow x^{2} = -16 < 0", r"\Leftrightarrow x \in \emptyset"]),
    ("x^2-3x=0", [r"\Leftrightarrow x \left(x - 3\right) = 0", "x = 0", r"x - 3 = 0 \Leftrightarrow x = 3", r"\Rightarrow x \in \left\{0; 3\right\}"]),
    ("(2x-4)(x^2+1)=0", [r"2 x - 4 = 0 \Leftrightarrow x = 2", r"x^{2} + 1 = 0 \Leftrightarrow x \in \emptyset", r"\Rightarrow x = 2"]),
    (r"\frac{x^2-1}{x-1}=2", [r"D: \; x \neq 1", r"\Rightarrow x^{2} - 1 = 2 x - 2", r"\Leftrightarrow x^{2} - 2 x + 1 = 0",
                              r"\Delta = \left(-2\right)^{2} - 4 \cdot 1 \cdot 1 = 0", r"x_{1} = x_{2} = \frac{2}{2 \cdot 1} = 1",
                              r"x = 1 \notin D", r"\Rightarrow x \in \emptyset"]),  # nghiệm ngoại lai
    (r"-2x\ge 3", [r"\Leftrightarrow x \leq - \frac{3}{2}", r"\Leftrightarrow x \in \left(-\infty; - \frac{3}{2}\right]"]),  # đổi chiều
    ("x^2+x+1>0", [r"\Delta = 1^{2} - 4 \cdot 1 \cdot 1 = -3 < 0, \; a = 1 > 0", r"\Rightarrow x \in \mathbb{R}"]),
    (r"\frac{x-1}{x+2}\ge 0", [r"D: \; x \neq -2", r"x - 1 = 0 \Leftrightarrow x = 1", r"x + 2 = 0 \Leftrightarrow x = -2",
                              r"\Rightarrow x \in \left(-\infty; -2\right) \cup \left[1; +\infty\right)"]),
    (r"\frac{1}{x}>1", [r"D: \; x \neq 0", r"\Leftrightarrow \frac{-x + 1}{x} > 0", r"-x + 1 = 0 \Leftrightarrow x = 1", "x = 0",
                       r"\Rightarrow x \in \left(0; 1\right)"]),  # chuyển vế, không nhân chéo
    ("x^3>x", [r"\Leftrightarrow x^{3} - x > 0", r"\Leftrightarrow x \left(x + 1\right) \left(x - 1\right) > 0", r"x + 1 = 0 \Leftrightarrow x = -1", "x = 0",
               r"x - 1 = 0 \Leftrightarrow x = 1", r"\Rightarrow x \in \left(-1; 0\right) \cup \left(1; +\infty\right)"]),
    ("-2x^3+8x>0", [r"\Leftrightarrow 2 x \left(-x^{2} + 4\right) > 0", "x = 0", r"-x^{2} + 4 = 0 \Leftrightarrow x \in \left\{-2; 2\right\}",
                    r"\Rightarrow x \in \left(-\infty; -2\right) \cup \left(0; 2\right)"]),
    (r"0>\frac{x^2-1}{x-1}", [r"D: \; x \neq 1", r"\Leftrightarrow \frac{x^2-1}{x-1} < 0", r"x^{2} - 1 = 0 \Leftrightarrow x \in \left\{-1; 1\right\}",
                              r"x - 1 = 0 \Leftrightarrow x = 1", r"\Rightarrow x \in \left(-\infty; -1\right)"]),
    ("-(x-1)^2(x+3)\\ge 0", [r"x + 3 = 0 \Leftrightarrow x = -3", r"x - 1 = 0 \Leftrightarrow x = 1",
                             r"\Rightarrow x \in \left(-\infty; -3\right] \cup \left\{1\right\}"]),
]
STEP_ERRORS = [("x^3-3x+1=0", "unsupported"), (r"\sqrt{x}=3", "unsupported"), (r"\frac{1}{\frac{1}{x}}>0", "unsupported"), ("2^x=8", "unsupported"),
               ("1+1=", "unsupported"), ("x+2", "unsupported"), (r"\sqrt{2}x=1", "unsupported"), ("x^2=4, x\\in[0;5]", "unsupported"),
               (r"\begin{cases}x=1\\ y=2\end{cases}", "unsupported"), ("x^3-3x+1>0", "unsupported"), (r"\sqrt{x}>1", "unsupported"), (r"\frac{1}{x}>1, x\in[1;5]", "unsupported"), (r"\frac{x}{x-x}=1", "undefined")]


def _step_lines(latex):
    return steps(latex)["result"].removeprefix(r"\begin{aligned}").removesuffix(r"\end{aligned}").split(r"\\ ")


def _steps_check():
    for latex, want in STEPS:
        assert _step_lines(latex) == want, (latex, _step_lines(latex), want)
    for latex, code in STEP_ERRORS:
        assert steps(latex).get("error", ("",))[0] == code, (latex, steps(latex))
    # Mỗi dòng "⇔ …" là một đề có cùng đáp án với đề gốc.
    for latex in ("2(x-1)=3(x+2)", "x^2-3x+2=0", "(x-1)^2=4", "x^4-5x^2+4=0", "-x^2+4\\ge 0", "x^2>x", "3>x", "x^3>x", "-2x^3+8x>0", r"\frac{1}{x}>1", r"\frac{1}{x}-\frac{1}{x+1}>0"):
        for line in _step_lines(latex)[:-1]:
            if line.startswith(r"\Leftrightarrow "):
                assert solve(line.removeprefix(r"\Leftrightarrow ")) == solve(latex), (latex, line)


def _self_check():
    _steps_check()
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
    print(f"solver: {len(CASES)} case, {len(ERRORS)} error case, {len(GRAPHS) + 1 + len(PIECEWISE) + len(GRAPH_SPANS)} graph, "
          f"{len(GRAPH_ERRORS)} graph error, {len(TABLES)} table, {len(TABLE_ERRORS)} table error, {len(SIGN_TABLES)} sign table, {len(SIGN_ERRORS)} sign table error, {len(STEPS)} steps, {len(STEP_ERRORS)} steps error, worker OK")


if __name__ == "__main__":
    _self_check()
