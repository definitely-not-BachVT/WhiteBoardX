using System.Security.Cryptography;
using System.Text.Json;
using WbxEngine.Board;

namespace WbxEngine.Storage;

/// <summary>
/// Lưu board dạng file JSON local (1 board = 1 file, ảnh dán vào nằm ở <c>images/{id}/</c>), không cần backend.
/// - Ghi atomic (tmp + rename) → không bao giờ đọc được file nửa vời.
/// - Revision = optimistic concurrency (giữ schema tương thích khi có backend sau này).
/// - Không tin tên file từ bên ngoài: mọi access qua id UUID hợp lệ (chống path traversal).
/// </summary>
public sealed class BoardStore
{
    private readonly string _dir;

    public BoardStore(string dir)
    {
        _dir = Path.GetFullPath(dir);
        Directory.CreateDirectory(_dir);
    }

    private string FileFor(string id) => Path.Combine(_dir, $"{id}.json");

    private static bool IsValidId(string id) =>
        Guid.TryParse(id, out _);

    public BoardDocument Create(string name, bool ruled = false)
    {
        var doc = new BoardDocument
        {
            Id = Guid.NewGuid().ToString(),
            Name = string.IsNullOrWhiteSpace(name) ? "Bảng mới" : name.Trim(),
            CreatedAt = DateTimeOffset.UtcNow.ToString("o"),
            UpdatedAt = DateTimeOffset.UtcNow.ToString("o"),
            Revision = 1,
            Ruled = ruled,
        };
        WriteAtomic(doc);
        return doc;
    }

    public BoardDocument? Get(string id)
    {
        if (!IsValidId(id)) return null;
        var p = FileFor(id);
        if (!File.Exists(p)) return null;
        try { return BoardJson.Deserialize(File.ReadAllText(p)); }
        catch { return null; } // file hỏng → coi như không có, không crash
    }

    /// <summary>Danh sách board (mới nhất trước). File hỏng bị bỏ qua.</summary>
    public IReadOnlyList<BoardSummary> List()
    {
        var outSummaries = new List<BoardSummary>();
        foreach (var file in Directory.EnumerateFiles(_dir, "*.json"))
        {
            var id = Path.GetFileNameWithoutExtension(file);
            if (!IsValidId(id)) continue;
            var doc = Get(id);
            if (doc is null) continue;
            var pages = doc.ReadPages();
            outSummaries.Add(new BoardSummary(doc.Id, doc.Name, doc.UpdatedAt, doc.Revision,
                pages.Sum(p => p.Strokes.Count), pages.Sum(p => p.Objects.Count)));
        }
        outSummaries.Sort((a, b) => string.CompareOrdinal(b.UpdatedAt, a.UpdatedAt));
        return outSummaries;
    }

    /// <summary>
    /// Ghi lại board (phải khớp revision hiện tại). Tăng revision + cập nhật UpdatedAt.
    /// </summary>
    public BoardDocument Save(BoardDocument doc, int baseRevision)
    {
        if (!IsValidId(doc.Id))
            throw new ArgumentException("board id không hợp lệ", nameof(doc));

        if (RevisionOf(doc.Id) is not { } current)
            throw new BoardNotFoundException(doc.Id);
        if (current != baseRevision)
            throw new BoardConflictException(baseRevision, current);

        doc.Revision = baseRevision + 1;
        doc.UpdatedAt = DateTimeOffset.UtcNow.ToString("o");
        WriteAtomic(doc);
        return doc;
    }

    private sealed record Header(int Revision);

    /// <summary>Chỉ số phiên bản, không dựng lại nét của cả bảng: gọi ở mỗi lần tự lưu. null như <see cref="Get"/>.</summary>
    private int? RevisionOf(string id)
    {
        try { return JsonSerializer.Deserialize<Header>(File.ReadAllBytes(FileFor(id)))?.Revision; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public bool Delete(string id)
    {
        if (!IsValidId(id)) return false;
        var p = FileFor(id);
        if (!File.Exists(p)) return false;
        File.Delete(p);
        try { if (Directory.Exists(ImageDir(id))) Directory.Delete(ImageDir(id), recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* ảnh đang bị giữ: bảng vẫn đã xoá */ }
        return true;
    }

    private string ImageDir(string boardId) => Path.Combine(_dir, "images", boardId);

    /// <summary>
    /// Ghi ảnh vào thư mục của bảng, trả về tên file theo nội dung (dán lại cùng ảnh không tốn thêm chỗ).
    /// shortcut: ảnh gỡ khỏi bảng vẫn còn trên đĩa tới khi xoá bảng (hoàn tác còn cần) — dọn lúc mở bảng khi thư mục phình to.
    /// </summary>
    public string SaveImage(string boardId, byte[] bytes, string extension)
    {
        if (!IsValidId(boardId)) throw new ArgumentException("board id không hợp lệ", nameof(boardId));
        var name = Convert.ToHexStringLower(SHA256.HashData(bytes)) + extension;
        if (!ImageObject.IsValidFile(name)) throw new ArgumentException("chỉ nhận .png hoặc .jpg", nameof(extension));
        Directory.CreateDirectory(ImageDir(boardId));
        var target = Path.Combine(ImageDir(boardId), name);
        if (File.Exists(target)) return name;
        var tmp = $"{target}.{Environment.ProcessId}.tmp";
        File.WriteAllBytes(tmp, bytes);
        File.Move(tmp, target, overwrite: true);
        return name;
    }

    /// <summary>Đường dẫn ảnh của bảng, hoặc null nếu tên lạ hay file không còn.</summary>
    public string? ImagePath(string boardId, string name)
    {
        if (!IsValidId(boardId) || !ImageObject.IsValidFile(name)) return null;
        var p = Path.Combine(ImageDir(boardId), name);
        return File.Exists(p) ? p : null;
    }

    /// <summary>Ghi atomic: tmp + rename trong cùng thư mục.</summary>
    private void WriteAtomic(BoardDocument doc)
    {
        var target = FileFor(doc.Id);
        var tmp = $"{target}.{Environment.ProcessId}.tmp";
        File.WriteAllText(tmp, BoardJson.Serialize(doc));
        File.Move(tmp, target, overwrite: true);
    }
}

/// <summary>Đếm gộp mọi trang. ObjectCount: công thức, đồ thị, khối 3D — bảng chỉ có những thứ đó không phải bảng trống.</summary>
public sealed record BoardSummary(string Id, string Name, string UpdatedAt, int Revision, int StrokeCount, int ObjectCount = 0)
{
    public string UpdatedDisplay =>
        DateTime.TryParse(UpdatedAt, out var dt) ? dt.ToLocalTime().ToString("dd/MM HH:mm") : "—";
}

public sealed class BoardNotFoundException(string id) : Exception($"board '{id}' không tồn tại")
{
    public string Id { get; } = id;
}

/// <summary>Revision lệch (2 nguồn ghi cùng lúc) — client phải nạp lại + merge.</summary>
public sealed class BoardConflictException(int clientRevision, int serverRevision)
    : Exception($"revision conflict: client {clientRevision}, server {serverRevision}")
{
    public int ClientRevision { get; } = clientRevision;
    public int ServerRevision { get; } = serverRevision;
}
