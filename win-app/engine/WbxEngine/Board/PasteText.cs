using System.Text.RegularExpressions;

namespace WbxEngine.Board;

public enum PasteKind { Empty, Formula, Text, TooLong }

public readonly record struct PasteResult(PasteKind Kind, string Latex = "", string Text = "");

/// <summary>
/// Chữ dán từ clipboard (Word, PDF, web): nhận ra công thức (LaTeX, hoặc biểu thức gõ thường như y=x^2-3x+1) để đặt
/// thành object latex; còn lại là chữ thường (đề bài), đặt thành hộp chữ <see cref="TextObject"/> giữ nguyên, kể cả
/// <c>$…$</c> giữa câu (không tách công thức).
/// </summary>
public static partial class PasteText
{
    public const int MaxLength = 500;

    [GeneratedRegex(@"^[0-9A-Za-z\s.,+\-*/=()<>≤≥|!]+$")] private static partial Regex Plain();
    [GeneratedRegex(@"\\(?:text|mathrm|mbox)\s*\{[^{}]*\}")] private static partial Regex TextGroup();
    [GeneratedRegex(@"[A-Za-z]{3,}")] private static partial Regex Word();
    [GeneratedRegex(@"[=+\-*/<>≤≥]")] private static partial Regex Operator();

    public static PasteResult Classify(string? text)
    {
        string raw = TextObject.Normalize(text ?? "");
        string s = LatexObject.StripDelimiters(raw).Trim();
        if (s.Length == 0) return new(PasteKind.Empty);
        if (!IsFormula(s, out var latex)) // dài quá thì không dán một phần: người dùng sẽ tưởng đã đủ
            return raw.Length > TextObject.MaxChars ? new(PasteKind.TooLong) : new(PasteKind.Text, Text: raw);
        return s.Length > MaxLength ? new(PasteKind.TooLong) : new(PasteKind.Formula, latex);
    }

    /// <summary>Có chữ có dấu tiếng Việt, hoặc ít nhất hai từ thuần chữ cái ≥ 3 ký tự (Find the value): là câu văn, không phải công thức.</summary>
    private static bool IsProse(string s) =>
        s.Any(c => char.IsLetter(c) && c > 'ʯ') || s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Count(w => w.Length >= 3 && w.All(char.IsLetter)) >= 2;

    private static bool IsFormula(string s, out string latex)
    {
        latex = s;
        bool lines = s.Contains('\n');
        bool marked = s.IndexOfAny(['\\', '^', '_', '{', '}']) >= 0;
        if (marked)
            // Câu văn có $…\frac…$ giữa chữ, hoặc nhiều dòng không phải môi trường LaTeX (cases): là chữ.
            // Chữ trong \text{…} của hàm từng khúc ("nếu x > 0") không tính là câu văn.
            return !IsProse(s.Contains(@"\begin{cases}", StringComparison.Ordinal) ? TextGroup().Replace(s, " ") : s) && (!lines || s.Contains(@"\begin", StringComparison.Ordinal));
        if (lines || !Plain().IsMatch(s) || Word().IsMatch(s) || !Operator().IsMatch(s)) return false;
        // Chữ gõ thường sang LaTeX để dựng đẹp: * là dấu nhân, <= >= ≤ ≥ là so sánh.
        s = s.Replace("<=", @"\le ").Replace(">=", @"\ge ").Replace("≤", @"\le ").Replace("≥", @"\ge ").Replace("*", @"\cdot ");
        latex = Regex.Replace(s, @"\s+", " ").Trim();
        return true;
    }
}
