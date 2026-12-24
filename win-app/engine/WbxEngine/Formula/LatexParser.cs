using System.Text;

namespace WbxEngine.Formula;

/// <summary>Loại nguyên tử toán, quyết định khoảng cách hai bên.</summary>
public enum Atom { Ordinary, Binary, Relation, Open, Close, Punct, Function, BigOperator }

public abstract record Node;
public sealed record Symbol(string Text, Atom Kind = Atom.Ordinary) : Node;
public sealed record Row(IReadOnlyList<Node> Items) : Node;
public sealed record Fraction(Node Top, Node Bottom) : Node;
public sealed record Script(Node Base, Node? Sup, Node? Sub) : Node;
public sealed record Radical(Node Body, Node? Index) : Node;
/// <summary>\left … \right; dấu rỗng = "\right.".</summary>
public sealed record Fenced(string Left, Node Body, string Right) : Node;
public sealed record Space(double Em) : Node;
/// <summary>Các dòng xếp dọc, canh trái (thân của egin{cases}).</summary>
public sealed record Lines(IReadOnlyList<Node> Rows) : Node;

/// <summary>Một dòng của cases có hai cột (biểu thức & điều kiện), chỉ nằm trong <see cref="Lines"/>.</summary>
public sealed record Cells(Node Left, Node Right) : Node;

/// <summary>
/// Parser cho tập con LaTeX mà model nhận diện xuất ra. Gặp thứ ngoài tập (môi trường, lệnh lạ, ngoặc lệch)
/// thì trả null để hiển thị nguyên chuỗi — không đoán.
/// </summary>
public static class LatexParser
{
    private const int MaxLength = 2000, MaxDepth = 32; // chuỗi từ file board: chặn đệ quy sâu

    public static Node? TryParse(string latex)
    {
        if (latex.Length > MaxLength) return null;
        var p = new Reader(latex);
        try
        {
            var row = p.Row(0);
            return p.AtEnd ? row : null;
        }
        catch (Unsupported) { return null; }
    }

    private sealed class Unsupported : Exception;

    private static readonly Dictionary<string, (string Text, Atom Kind)> Symbols = new()
    {
        ["cdot"] = ("⋅", Atom.Binary), ["times"] = ("×", Atom.Binary), ["div"] = ("÷", Atom.Binary),
        ["ast"] = ("∗", Atom.Binary), ["pm"] = ("±", Atom.Binary), ["mp"] = ("∓", Atom.Binary),
        ["wedge"] = ("∧", Atom.Binary), ["vee"] = ("∨", Atom.Binary), ["cap"] = ("∩", Atom.Binary), ["cup"] = ("∪", Atom.Binary),
        ["le"] = ("≤", Atom.Relation), ["leq"] = ("≤", Atom.Relation), ["ge"] = ("≥", Atom.Relation), ["geq"] = ("≥", Atom.Relation),
        ["leqslant"] = ("≤", Atom.Relation), ["geqslant"] = ("≥", Atom.Relation), ["lt"] = ("<", Atom.Relation), ["gt"] = (">", Atom.Relation),
        ["ne"] = ("≠", Atom.Relation), ["neq"] = ("≠", Atom.Relation), ["approx"] = ("≈", Atom.Relation), ["equiv"] = ("≡", Atom.Relation),
        ["in"] = ("∈", Atom.Relation), ["notin"] = ("∉", Atom.Relation), ["subset"] = ("⊂", Atom.Relation), ["perp"] = ("⊥", Atom.Relation),
        ["parallel"] = ("∥", Atom.Relation), ["to"] = ("→", Atom.Relation), ["rightarrow"] = ("→", Atom.Relation),
        ["Rightarrow"] = ("⇒", Atom.Relation), ["Leftrightarrow"] = ("⇔", Atom.Relation), ["mid"] = ("∣", Atom.Relation),
        ["infty"] = ("∞", Atom.Ordinary), ["partial"] = ("∂", Atom.Ordinary), ["prime"] = ("′", Atom.Ordinary),
        ["circ"] = ("∘", Atom.Ordinary), ["degree"] = ("°", Atom.Ordinary), ["angle"] = ("∠", Atom.Ordinary),
        ["triangle"] = ("△", Atom.Ordinary), ["forall"] = ("∀", Atom.Ordinary), ["exists"] = ("∃", Atom.Ordinary),
        ["emptyset"] = ("∅", Atom.Ordinary), ["ldots"] = ("…", Atom.Ordinary), ["cdots"] = ("⋯", Atom.Ordinary), ["dots"] = ("…", Atom.Ordinary),
        ["alpha"] = ("α", Atom.Ordinary), ["beta"] = ("β", Atom.Ordinary), ["gamma"] = ("γ", Atom.Ordinary), ["delta"] = ("δ", Atom.Ordinary),
        ["epsilon"] = ("ε", Atom.Ordinary), ["varepsilon"] = ("ε", Atom.Ordinary), ["theta"] = ("θ", Atom.Ordinary),
        ["lambda"] = ("λ", Atom.Ordinary), ["mu"] = ("μ", Atom.Ordinary), ["pi"] = ("π", Atom.Ordinary), ["rho"] = ("ρ", Atom.Ordinary),
        ["sigma"] = ("σ", Atom.Ordinary), ["tau"] = ("τ", Atom.Ordinary), ["varphi"] = ("φ", Atom.Ordinary), ["phi"] = ("φ", Atom.Ordinary),
        ["omega"] = ("ω", Atom.Ordinary),
        ["Delta"] = ("Δ", Atom.Ordinary), ["Gamma"] = ("Γ", Atom.Ordinary), ["Theta"] = ("Θ", Atom.Ordinary),
        ["Sigma"] = ("Σ", Atom.Ordinary), ["Omega"] = ("Ω", Atom.Ordinary), ["Pi"] = ("Π", Atom.Ordinary), ["Phi"] = ("Φ", Atom.Ordinary),
        ["sum"] = ("∑", Atom.BigOperator), ["prod"] = ("∏", Atom.BigOperator), ["int"] = ("∫", Atom.BigOperator),
        ["{"] = ("{", Atom.Open), ["}"] = ("}", Atom.Close), ["|"] = ("‖", Atom.Ordinary), ["%"] = ("%", Atom.Ordinary),
        ["lbrace"] = ("{", Atom.Open), ["rbrace"] = ("}", Atom.Close),
        ["lvert"] = ("|", Atom.Open), ["rvert"] = ("|", Atom.Close), ["vert"] = ("|", Atom.Ordinary),
        ["langle"] = ("⟨", Atom.Open), ["rangle"] = ("⟩", Atom.Close),
    };

    private static readonly HashSet<string> Functions =
        ["sin", "cos", "tan", "cot", "sec", "csc", "arcsin", "arccos", "arctan", "log", "ln", "lg", "exp", "lim", "max", "min"];

    private static readonly Dictionary<string, double> Spaces = new()
    {
        [","] = 0.17, [":"] = 0.22, [";"] = 0.28, ["!"] = -0.17, [" "] = 0.25, ["quad"] = 1, ["qquad"] = 2,
    };

    private static readonly HashSet<string> Ignored = ["displaystyle", "limits", "nolimits"];

    private sealed class Reader(string s)
    {
        private int _i;
        private int _cases; // đang trong egin{cases}: cho phép '&' căn lề

        public bool AtEnd { get { SkipSpaces(); return _i >= s.Length; } }

        private void SkipSpaces() { while (_i < s.Length && (char.IsWhiteSpace(s[_i]) || s[_i] == '~')) _i++; }

        /// <summary>Đọc "\tên" tại vị trí hiện tại mà không tiêu thụ; null nếu không phải lệnh.</summary>
        private (string Name, int Length)? PeekCommand()
        {
            SkipSpaces();
            if (_i >= s.Length || s[_i] != '\\') return null;
            int end = _i + 1;
            while (end < s.Length && char.IsAsciiLetter(s[end])) end++;
            if (end == _i + 1)
            {
                if (end >= s.Length) throw new Unsupported();
                end++;
            }
            return (s[(_i + 1)..end], end - _i);
        }

        /// <summary>Dãy nguyên tử tới '}', "\right" hoặc ký tự <paramref name="stop"/>.</summary>
        public Node Row(int depth, char stop = '\0', bool cells = false)
        {
            if (depth > MaxDepth) throw new Unsupported();
            Node? left = null; // cột đầu, khi đã gặp '&' ngăn cột
            var items = new List<Node>();
            while (!AtEnd && s[_i] != '}' && s[_i] != stop && PeekCommand()?.Name is not ("right" or "\\" or "end"))
            {
                char c = s[_i];
                if (c == '&' && _cases > 0)
                {
                    // '&' đứng đầu dòng hoặc sát '=' chỉ để căn lề; chỗ khác ngăn biểu thức với điều kiện (hàm từng khúc).
                    _i++;
                    bool nextEq = !AtEnd && s[_i] == '=', afterEq = items.Count > 0 && items[^1] is Symbol { Text: "=" };
                    if (items.Count > 0 && !nextEq && !afterEq)
                    {
                        if (!cells || left is not null) throw new Unsupported();
                        left = new Row(items);
                        items = [];
                    }
                }
                else if (c is '^' or '_')
                {
                    _i++;
                    var arg = Argument(depth + 1);
                    Node target = new Row([]);
                    if (items.Count > 0) { target = items[^1]; items.RemoveAt(items.Count - 1); }
                    var script = target as Script ?? new Script(target, null, null);
                    if ((c == '^' ? script.Sup : script.Sub) is not null) throw new Unsupported();
                    items.Add(c == '^' ? script with { Sup = arg } : script with { Sub = arg });
                }
                else if (Next(depth) is { } node) items.Add(node);
            }
            Node row = items.Count == 1 ? items[0] : new Row(items);
            return left is null ? row : new Cells(left, row);
        }

        /// <summary>Đối số của lệnh: một nhóm {…} hoặc đúng một nguyên tử.</summary>
        private Node Argument(int depth)
        {
            if (AtEnd || s[_i] is '}' or '^' or '_') throw new Unsupported();
            return Next(depth) ?? throw new Unsupported();
        }

        /// <summary>Một nguyên tử; null cho lệnh không sinh ra gì.</summary>
        private Node? Next(int depth)
        {
            if (depth > MaxDepth) throw new Unsupported();
            if (PeekCommand() is { } command)
            {
                _i += command.Length;
                return Command(command.Name, depth);
            }
            char c = s[_i++];
            if (c == '{')
            {
                var group = Row(depth + 1);
                Expect('}');
                return group;
            }
            if (c is '&' or '$' or '#') throw new Unsupported();
            if (char.IsSurrogate(c))
            {
                if (_i >= s.Length || !char.IsSurrogatePair(c, s[_i])) throw new Unsupported();
                return new Symbol(new string([c, s[_i++]]));
            }
            return c switch
            {
                '+' => new Symbol("+", Atom.Binary),
                '-' => new Symbol("−", Atom.Binary),
                '*' => new Symbol("∗", Atom.Binary),
                ':' => new Symbol(":", Atom.Binary),
                '=' or '<' or '>' => new Symbol(c.ToString(), Atom.Relation),
                '(' or '[' => new Symbol(c.ToString(), Atom.Open),
                ')' or ']' => new Symbol(c.ToString(), Atom.Close),
                ',' or ';' => new Symbol(c.ToString(), Atom.Punct),
                '\'' => new Symbol("′"),
                _ => new Symbol(c.ToString()),
            };
        }

        private Node? Command(string name, int depth)
        {
            if (Symbols.TryGetValue(name, out var symbol)) return new Symbol(symbol.Text, symbol.Kind);
            if (Functions.Contains(name)) return new Symbol(name, Atom.Function);
            if (Spaces.TryGetValue(name, out var em)) return new Space(em);
            if (Ignored.Contains(name)) return null;
            switch (name)
            {
                case "frac" or "dfrac" or "tfrac":
                    var top = Argument(depth + 1);
                    return new Fraction(top, Argument(depth + 1));
                case "sqrt":
                    Node? index = null;
                    if (!AtEnd && s[_i] == '[')
                    {
                        _i++;
                        index = Row(depth + 1, stop: ']');
                        Expect(']');
                    }
                    return new Radical(Argument(depth + 1), index);
                case "left":
                    var left = Delimiter();
                    var body = Row(depth + 1);
                    if (PeekCommand() is not { Name: "right" } right) throw new Unsupported();
                    _i += right.Length;
                    return new Fenced(left, body, Delimiter());
                case "begin":
                    var env = RawGroup(); // aligned, gathered: các dòng không có ngoặc (biến đổi nhiều dòng, lời giải từng bước)
                    if (env is not ("cases" or "aligned" or "gathered")) throw new Unsupported();
                    _cases++;
                    var rows = new List<Node>();
                    while (true)
                    {
                        var line = Row(depth + 1, cells: true);
                        if (line is not Row { Items.Count: 0 }) rows.Add(line);
                        if (PeekCommand() is not { } sep) throw new Unsupported();
                        _i += sep.Length;
                        if (sep.Name == "end")
                        {
                            if (RawGroup() != env) throw new Unsupported();
                            break;
                        }
                        if (sep.Name != "\\") throw new Unsupported();
                    }
                    _cases--;
                    if (rows.Count == 0) throw new Unsupported();
                    return env == "cases" ? new Fenced("{", new Lines(rows), "") : new Lines(rows);
                case "mathbb": // tập số, vd \mathbb{R} trong kết quả giải
                    var set = RawGroup() switch
                    {
                        "N" => "ℕ", "Z" => "ℤ", "Q" => "ℚ", "R" => "ℝ", _ => throw new Unsupported(),
                    };
                    return new Symbol(set);
                case "mathrm" or "text" or "operatorname":
                    return new Symbol(RawGroup(), name == "operatorname" ? Atom.Function : Atom.Ordinary);
                default:
                    throw new Unsupported();
            }
        }

        private string Delimiter()
        {
            if (PeekCommand() is { } command)
            {
                _i += command.Length;
                return Symbols.TryGetValue(command.Name, out var symbol) ? symbol.Text : throw new Unsupported();
            }
            if (AtEnd || s[_i] is not ('(' or ')' or '[' or ']' or '|' or '.')) throw new Unsupported();
            char c = s[_i++];
            return c == '.' ? "" : c.ToString();
        }

        /// <summary>Nội dung chữ thuần trong {…}, giữ khoảng trắng; không cho lệnh lồng bên trong.</summary>
        private string RawGroup()
        {
            Expect('{');
            var text = new StringBuilder();
            while (_i < s.Length && s[_i] != '}')
            {
                if (s[_i] is '{' or '\\') throw new Unsupported();
                text.Append(s[_i++]);
            }
            Expect('}');
            return text.ToString();
        }

        private void Expect(char c)
        {
            SkipSpaces();
            if (_i >= s.Length || s[_i] != c) throw new Unsupported();
            _i++;
        }
    }
}
