using System.Text.RegularExpressions;

namespace WbxEngine.Board;

public enum PasteKind { Empty, Formula, NotFormula, TooLong }

public readonly record struct PasteResult(PasteKind Kind, string Latex = "");

/// <summary>
/// Chữ dán từ clipboard (Word, PDF, web): nhận ra công thức (LaTeX, hoặc biểu thức gõ thường như y=x^2-3x+1) để đặt
/// thành object latex. Chữ thường (đề bài) chưa có chỗ trong board — chờ object hộp chữ (M1b).
/// </summary>
public static partial class PasteText
{
    public const int MaxLength = 500;

    [GeneratedRegex(@"^[0-9A-Za-z\s.,+\-*/=()<>|!]+$")] private static partial Regex Plain();
    [GeneratedRegex(@"[A-Za-z]{3,}")] private static partial Regex Word();
    [GeneratedRegex(@"[=+\-*/<>]")] private static partial Regex Operator();

    public static PasteResult Classify(string? text)
    {
        string s = LatexObject.StripDelimiters(text ?? "").Trim();
        if (s.Length == 0) return new(PasteKind.Empty);
        if (s.Length > MaxLength) return new(PasteKind.TooLong);
        bool lines = s.Contains('\n') || s.Contains('\r');
        bool marked = s.IndexOfAny(['\\', '^', '_', '{', '}']) >= 0;
        if (marked)
        {
            // Nhiều dòng chỉ được khi là môi trường LaTeX (cases): không thì là đoạn văn có ký tự lạ.
            if (lines && !s.Contains(@"\begin", StringComparison.Ordinal)) return new(PasteKind.NotFormula);
            return new(PasteKind.Formula, s);
        }
        if (lines || !Plain().IsMatch(s) || Word().IsMatch(s) || !Operator().IsMatch(s)) return new(PasteKind.NotFormula);
        // Chữ gõ thường sang LaTeX để dựng đẹp: * là dấu nhân, <= >= là so sánh.
        s = s.Replace("<=", @"\le ").Replace(">=", @"\ge ").Replace("*", @"\cdot ");
        return new(PasteKind.Formula, Regex.Replace(s, @"\s+", " ").Trim());
    }
}
