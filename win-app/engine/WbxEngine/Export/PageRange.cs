namespace WbxEngine.Export;

/// <summary>Ô chọn trang khi nhập PDF: <c>1-5, 8</c>.</summary>
public static class PageRange
{
    /// <summary>Số trang tăng dần, không trùng; null nếu trống, sai cách viết hoặc có số ngoài 1…<paramref name="count"/>.</summary>
    public static List<int>? Parse(string text, int count)
    {
        var pages = new SortedSet<int>();
        foreach (var part in text.Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var ends = part.Split(['-', '–'], StringSplitOptions.TrimEntries); // Word tự đổi "-" thành "–"
            if (ends.Length > 2 || !Page(ends[0], out int from) || !Page(ends[^1], out int to) || from > to) return null;
            pages.UnionWith(Enumerable.Range(from, to - from + 1));
        }
        return pages.Count == 0 ? null : [.. pages];

        bool Page(string s, out int page) =>
            int.TryParse(s, System.Globalization.NumberStyles.None, null, out page) && page >= 1 && page <= count;
    }
}
