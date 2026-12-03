using System.Text.Json;

namespace WbxEngine.Graph;

/// <summary>Cây biểu thức của op "graph" (tools/hwr_bench/service.py). Số hữu tỉ giữ tử/mẫu cho căn bậc lẻ.</summary>
public abstract record Expr;
public sealed record Num(double Value, long P = 0, long Q = 1) : Expr;
public sealed record Var(string Name) : Expr;
public sealed record Call(string Op, Expr[] Args) : Expr;

/// <summary>
/// Đọc và tính cây biểu thức. Cây đến từ file board (có thể bị sửa tay) nên mọi thứ ngoài tập cho phép đều bị
/// từ chối (null), không đoán. Cách tính khớp với <c>solver._value</c>: NaN là không xác định.
/// </summary>
public static class GraphExpr
{
    private const int MaxNodes = 400, MaxDepth = 64, MaxName = 20;

    // Số đối số; -1 = từ 2 trở lên (add, mul của SymPy).
    private static readonly Dictionary<string, int> Arity = new()
    {
        ["add"] = -1, ["mul"] = -1, ["pow"] = 2,
        ["sin"] = 1, ["cos"] = 1, ["tan"] = 1, ["cot"] = 1, ["exp"] = 1, ["ln"] = 1, ["abs"] = 1,
    };

    private sealed class Invalid : Exception;

    public static Expr? TryParse(JsonElement? json)
    {
        if (json is not { } e) return null;
        int count = 0;
        try { return Parse(e, 0, ref count); }
        catch (Invalid) { return null; }
    }

    private static Expr Parse(JsonElement e, int depth, ref int count)
    {
        if (e.ValueKind != JsonValueKind.Object || depth > MaxDepth || ++count > MaxNodes) throw new Invalid();
        if (e.TryGetProperty("n", out var n))
        {
            if (n.ValueKind != JsonValueKind.Number || !double.IsFinite(n.GetDouble())) throw new Invalid();
            return new Num(n.GetDouble());
        }
        if (e.TryGetProperty("p", out var p) && e.TryGetProperty("q", out var q))
        {
            if (!p.TryGetInt64(out long top) || !q.TryGetInt64(out long bottom) || bottom <= 0) throw new Invalid();
            return new Num((double)top / bottom, top, bottom);
        }
        if (e.TryGetProperty("v", out var v))
        {
            string name = v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
            if (name.Length is 0 or > MaxName || !name.All(char.IsAsciiLetter)) throw new Invalid();
            return new Var(name);
        }
        if (e.TryGetProperty("op", out var op) && op.ValueKind == JsonValueKind.String
            && Arity.TryGetValue(op.GetString()!, out int arity)
            && e.TryGetProperty("args", out var args) && args.ValueKind == JsonValueKind.Array)
        {
            int length = args.GetArrayLength();
            if (arity == -1 ? length < 2 : length != arity) throw new Invalid();
            var parsed = new Expr[length];
            int i = 0;
            foreach (var a in args.EnumerateArray()) parsed[i++] = Parse(a, depth + 1, ref count);
            return new Call(op.GetString()!, parsed);
        }
        throw new Invalid();
    }

    /// <summary>Giá trị tại x; tham số thiếu trong <paramref name="values"/> là NaN.</summary>
    public static double Eval(Expr e, double x, IReadOnlyDictionary<string, double> values)
    {
        switch (e)
        {
            case Num num: return num.Value;
            case Var { Name: "x" }: return x;
            case Var v: return values.TryGetValue(v.Name, out double value) ? value : double.NaN;
        }
        var call = (Call)e;
        var a = call.Args;
        switch (call.Op)
        {
            case "add":
                double sum = 0;
                foreach (var t in a) sum += Eval(t, x, values);
                return sum;
            case "mul":
                double product = 1;
                foreach (var t in a) product *= Eval(t, x, values);
                return product;
            case "pow":
                double b = Eval(a[0], x, values), exponent = Eval(a[1], x, values);
                // Căn bậc lẻ của số âm là số thực: ∛(−8) = −2, (−8)^(2/3) = 4.
                if (b < 0 && a[1] is Num { Q: > 1 } r && r.Q % 2 == 1)
                    return (r.P % 2 == 0 ? 1 : -1) * Math.Pow(-b, exponent);
                return Math.Pow(b, exponent);
        }
        double arg = Eval(a[0], x, values);
        return call.Op switch
        {
            "sin" => Math.Sin(arg), "cos" => Math.Cos(arg), "tan" => Math.Tan(arg), "cot" => 1 / Math.Tan(arg),
            "exp" => Math.Exp(arg), "ln" => Math.Log(arg), _ => Math.Abs(arg),
        };
    }
}
