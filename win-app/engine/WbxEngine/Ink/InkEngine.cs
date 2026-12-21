using WbxEngine.Board;

namespace WbxEngine.Ink;

/// <summary>
/// Engine ink dùng chung: quản lý danh sách stroke + object trên board + undo/redo (command pattern),
/// snap/straighten tự động khi thêm nét (trừ eraser).
/// </summary>
public sealed class InkEngine
{
    public List<Stroke> Strokes { get; } = new();
    /// <summary>Object trên board (vd. công thức "latex"). Chung một ngăn hoàn tác với nét.</summary>
    public List<ObjectJson> Objects { get; } = new();
    public bool SnapEnabled { get; set; } = true;

    private readonly object _gate = new();

    /// <summary>Lệnh undo/redo.</summary>
    private abstract record Command;
    private sealed record AddCmd(Stroke Stroke, int Index) : Command;
    private sealed record RemoveCmd(Stroke Stroke, int Index) : Command;
    /// <summary>
    /// Một bước gộp: gỡ các nét <paramref name="Removed"/> (chỉ số cũ, tăng dần) và đổi một object:
    /// Before null = thêm, After null = xoá, có cả hai = sửa.
    /// </summary>
    private sealed record ObjectCmd(
        IReadOnlyList<(int Index, Stroke Stroke)> Removed, ObjectJson? Before, ObjectJson? After, int ObjectIndex) : Command;
    private sealed record ClearCmd(IReadOnlyList<Stroke> Strokes, IReadOnlyList<ObjectJson> Objects) : Command;
    /// <summary>Di chuyển hoặc xoá vùng chọn: giữ danh sách trước và sau.</summary>
    // shortcut: mỗi bước giữ tham chiếu tới mọi nét — đổi sang lưu phần thay đổi khi bảng có hàng chục nghìn nét.
    private sealed record EditCmd(
        Stroke[] StrokesBefore, Stroke[] StrokesAfter, ObjectJson[] ObjectsBefore, ObjectJson[] ObjectsAfter) : Command;

    private readonly Stack<Command> _undo = new();
    private readonly Stack<Command> _redo = new();

    /// <summary>Bỏ điểm thừa; nét giống đường thẳng, tròn, chữ nhật… thì nắn lại (nếu bật). Nét tẩy giữ nguyên.</summary>
    private void Tidy(Stroke s)
    {
        if (s.Tool == InkTool.Eraser) return;
        s.Points = Rdp.Simplify(s.Points).ToList();
        if (!SnapEnabled || s.Points.Count < 2) return;
        var snap = Snap.Detect(s.Points);
        s.Points = snap.Points.ToList();
        s.Snapped = snap.Source;
    }

    /// <summary>Thêm nét. RDP + snap (nếu bật). Trả về nét đã lưu (có thể đã straighten).</summary>
    public Stroke AddStroke(Stroke stroke)
    {
        lock (_gate)
        {
            Stroke s = stroke.Clone();
            Tidy(s);

            Strokes.Add(s);
            _undo.Push(new AddCmd(s, Strokes.Count - 1));
            _redo.Clear();
            return s;
        }
    }

    public bool Undo()
    {
        lock (_gate)
        {
            if (_undo.Count == 0) return false;
            var cmd = _undo.Pop();
            switch (cmd)
            {
                case AddCmd add:
                    Strokes.RemoveAt(add.Index);
                    break;
                case RemoveCmd rem:
                    Strokes.Insert(rem.Index, rem.Stroke);
                    break;
                case ObjectCmd oc:
                    if (oc.Before is null) Objects.RemoveAt(oc.ObjectIndex);
                    else if (oc.After is null) Objects.Insert(oc.ObjectIndex, oc.Before);
                    else Objects[oc.ObjectIndex] = oc.Before;
                    foreach (var (index, stroke) in oc.Removed) Strokes.Insert(index, stroke);
                    break;
                case ClearCmd clear:
                    // Chèn lên đầu: nét live (nếu đang vẽ) vẫn ở cuối.
                    Strokes.InsertRange(0, clear.Strokes);
                    Objects.InsertRange(0, clear.Objects);
                    break;
                case EditCmd edit:
                    Restore(edit.StrokesBefore, edit.ObjectsBefore);
                    break;
            }
            _redo.Push(cmd);
            return true;
        }
    }

    public bool Redo()
    {
        lock (_gate)
        {
            if (_redo.Count == 0) return false;
            var cmd = _redo.Pop();
            switch (cmd)
            {
                case AddCmd add:
                    Strokes.Add(add.Stroke);
                    break;
                case RemoveCmd rem:
                    int i = Strokes.IndexOf(rem.Stroke);
                    if (i >= 0) Strokes.RemoveAt(i);
                    break;
                case ObjectCmd oc:
                    Apply(oc);
                    break;
                case ClearCmd clear:
                    foreach (var s in clear.Strokes) Strokes.Remove(s);
                    foreach (var o in clear.Objects) Objects.Remove(o);
                    break;
                case EditCmd edit:
                    Restore(edit.StrokesAfter, edit.ObjectsAfter);
                    break;
            }
            _undo.Push(cmd);
            return true;
        }
    }

    /// <summary>
    /// Bắt đầu nét vẽ LIVE (đưa vào danh sách ngay để render incremental + eraser "ăn" live),
    /// CHƯA push undo. Kết thúc bằng <see cref="CommitStroke"/> (có undo) hoặc
    /// <see cref="CancelStroke"/> (bỏ, không undo).
    /// </summary>
    public Stroke BeginStroke(string? id = null, InkTool tool = InkTool.Pen, string color = "#1F2328", double width = 3)
    {
        lock (_gate)
        {
            if (_live is not null) throw new InvalidOperationException("đã có stroke live chưa commit");
            _live = new Stroke { Id = id ?? Guid.NewGuid().ToString("n"), Tool = tool, Color = color, Width = width };
            Strokes.Add(_live);
            return _live;
        }
    }

    /// <summary>Commit stroke live: RDP + snap + push undo. Trả về false nếu không có live.</summary>
    public bool CommitStroke()
    {
        lock (_gate)
        {
            if (_live is null) return false;
            var s = _live;
            _live = null;
            if (s.Points.Count == 0)
            {
                Strokes.Remove(s);
                return false;
            }
            Tidy(s);
            _undo.Push(new AddCmd(s, Strokes.Count - 1));
            _redo.Clear();
            return true;
        }
    }

    public bool CancelStroke()
    {
        lock (_gate)
        {
            if (_live is null) return false;
            Strokes.Remove(_live);
            _live = null;
            return true;
        }
    }

    public bool StrokeInProgress { get { lock (_gate) return _live is not null; } }

    private Stroke? _live;

    /// <summary>Xoá nét mới nhất (dành cho "bẻ nét" của eraser stroke-level).</summary>
    public Stroke? RemoveLast()
    {
        lock (_gate)
        {
            if (Strokes.Count == 0) return null;
            var s = Strokes[^1];
            Strokes.RemoveAt(Strokes.Count - 1);
            _undo.Push(new RemoveCmd(s, Strokes.Count));
            _redo.Clear();
            return s;
        }
    }

    /// <summary>
    /// Thay các nét bút <paramref name="inkIds"/> bằng object, một bước hoàn tác. Nét tẩy và dạ quang không bao giờ
    /// bị gỡ (tẩy có thể đang xoá cả mực ngoài vùng chọn). false nếu đang vẽ dở hoặc không còn đủ nét.
    /// </summary>
    public bool ReplaceStrokes(IReadOnlyCollection<string> inkIds, ObjectJson obj)
    {
        lock (_gate)
        {
            if (_live is not null) return false;
            var ids = inkIds.ToHashSet();
            var removed = Strokes.Select((s, i) => (Index: i, Stroke: s))
                .Where(x => x.Stroke.Tool == InkTool.Pen && ids.Contains(x.Stroke.Id)).ToList();
            if (ids.Count == 0 || removed.Count != ids.Count) return false;
            Do(new ObjectCmd(removed, null, obj, Objects.Count));
            return true;
        }
    }

    /// <summary>Thêm object lên trên cùng, một bước hoàn tác. false nếu đang vẽ dở.</summary>
    public bool AddObject(ObjectJson obj)
    {
        lock (_gate)
        {
            if (_live is not null) return false;
            Do(new ObjectCmd([], null, obj, Objects.Count));
            return true;
        }
    }

    /// <summary>Thay object cùng Id (sửa tay, ghi kết quả). false nếu không tìm thấy.</summary>
    public bool UpdateObject(ObjectJson updated)
    {
        lock (_gate)
        {
            int i = Objects.FindIndex(o => o.Id == updated.Id);
            if (i < 0) return false;
            Do(new ObjectCmd([], Objects[i], updated, i));
            return true;
        }
    }

    /// <summary>
    /// Thay nhiều object (và nét, nếu có <paramref name="strokes"/>) cùng Id trong một bước hoàn tác. false nếu thiếu
    /// object hay nét nào (không đổi gì).
    /// </summary>
    public bool UpdateObjects(IReadOnlyList<ObjectJson> updated, IReadOnlyList<Stroke>? strokes = null)
    {
        lock (_gate)
        {
            var byId = updated.ToDictionary(o => o.Id);
            var strokeById = (strokes ?? []).ToDictionary(s => s.Id);
            var before = Strokes.Where(s => s != _live).ToArray(); // kết quả AI có thể về lúc đang vẽ: nét dở không vào lịch sử
            if (updated.Count == 0 || byId.Keys.Any(id => !Objects.Any(o => o.Id == id))
                || strokeById.Keys.Any(id => !before.Any(s => s.Id == id))) return false;
            var after = before.Select(s => strokeById.GetValueOrDefault(s.Id, s)).ToArray();
            var objects = Objects.Select(o => byId.GetValueOrDefault(o.Id, o)).ToArray();
            _undo.Push(new EditCmd(before, after, Objects.ToArray(), objects));
            _redo.Clear();
            Restore(after, objects);
            return true;
        }
    }

    public bool RemoveObject(string id)
    {
        lock (_gate)
        {
            int i = Objects.FindIndex(o => o.Id == id);
            if (i < 0) return false;
            Do(new ObjectCmd([], Objects[i], null, i));
            return true;
        }
    }

    /// <summary>Xoá cả bảng (kể cả nét nạp từ file) trong một bước hoàn tác. false nếu bảng trống hoặc đang vẽ.</summary>
    public bool ClearAll()
    {
        lock (_gate)
        {
            if (_live is not null || (Strokes.Count == 0 && Objects.Count == 0)) return false;
            _undo.Push(new ClearCmd(Strokes.ToList(), Objects.ToList()));
            _redo.Clear();
            Strokes.Clear();
            Objects.Clear();
            return true;
        }
    }

    /// <summary>
    /// Dời vùng chọn, một bước hoàn tác. Đoạn được chọn lên trên cùng nên nét tẩy cũ ở chỗ mới không cắt nó; nét
    /// tẩy ở nguyên chỗ. Trả về vùng chọn mới; null nếu đang vẽ dở hoặc vùng chọn đã cũ.
    /// </summary>
    public BoardSelection? Move(BoardSelection selection, double dx, double dy) =>
        Change(selection, s => s.Moved(dx, dy), o => BoardObjects.Moved(o, dx, dy));

    /// <summary>Đổi màu, cỡ, co giãn… các nét được chọn (object giữ nguyên), một bước hoàn tác. Trả về như <see cref="Move"/>.</summary>
    public BoardSelection? ChangeInk(BoardSelection selection, Func<Stroke, Stroke> change) => Change(selection, change, o => o);

    private BoardSelection? Change(BoardSelection selection, Func<Stroke, Stroke> ink, Func<ObjectJson, ObjectJson> obj)
    {
        lock (_gate)
        {
            if (!Holds(selection)) return null;
            var lifted = selection.Lifted(Strokes).Select(ink).ToList();
            var strokes = selection.Remaining(Strokes).Concat(lifted).ToArray();
            var objects = Objects.Select(o => selection.ObjectIds.Contains(o.Id) ? obj(o) : o).ToArray();
            Do(strokes, objects);
            return BoardSelection.Create(lifted.Select(s => new StrokePick(s, [s], [])).ToList(), selection.ObjectIds, Objects);
        }
    }

    /// <summary>Thêm bản sao lên trên cùng, một bước hoàn tác. Trả về vùng chọn gồm đúng các thứ vừa thêm; null nếu đang vẽ dở.</summary>
    public BoardSelection? Insert(BoardClip clip)
    {
        lock (_gate)
        {
            if (_live is not null || clip.Strokes.Count + clip.Objects.Count == 0) return null;
            Do([.. Strokes, .. clip.Strokes], [.. Objects, .. clip.Objects]);
            return BoardSelection.Create(clip.Strokes.Select(s => new StrokePick(s, [s], [])).ToList(),
                clip.Objects.Select(o => o.Id).ToList(), Objects);
        }
    }

    /// <summary>Xoá vùng chọn, một bước hoàn tác. false nếu đang vẽ dở hoặc vùng chọn đã cũ.</summary>
    public bool Remove(BoardSelection selection)
    {
        lock (_gate)
        {
            if (!Holds(selection)) return false;
            Do(selection.Remaining(Strokes).ToArray(),
                Objects.Where(o => !selection.ObjectIds.Contains(o.Id)).ToArray());
            return true;
        }
    }

    private bool Holds(BoardSelection selection) =>
        _live is null
        && selection.Picks.All(p => Strokes.Contains(p.Source))
        && selection.ObjectIds.All(id => Objects.Any(o => o.Id == id));

    private void Do(Stroke[] strokes, ObjectJson[] objects)
    {
        var cmd = new EditCmd(Strokes.ToArray(), strokes, Objects.ToArray(), objects);
        Restore(strokes, objects);
        _undo.Push(cmd);
        _redo.Clear();
    }

    private void Restore(Stroke[] strokes, ObjectJson[] objects)
    {
        Strokes.Clear();
        Strokes.AddRange(strokes);
        if (_live is not null) Strokes.Add(_live); // nét đang vẽ dở luôn ở cuối
        Objects.Clear();
        Objects.AddRange(objects);
    }

    private void Do(ObjectCmd cmd)
    {
        Apply(cmd);
        _undo.Push(cmd);
        _redo.Clear();
    }

    private void Apply(ObjectCmd oc)
    {
        foreach (var (_, stroke) in oc.Removed) Strokes.Remove(stroke);
        if (oc.Before is null) Objects.Insert(oc.ObjectIndex, oc.After!);
        else if (oc.After is null) Objects.RemoveAt(oc.ObjectIndex);
        else Objects[oc.ObjectIndex] = oc.After;
    }

    public bool CanUndo { get { lock (_gate) return _undo.Count > 0; } }
    public bool CanRedo { get { lock (_gate) return _redo.Count > 0; } }

    public void Clear()
    {
        lock (_gate)
        {
            Strokes.Clear();
            Objects.Clear();
            _undo.Clear();
            _redo.Clear();
        }
    }

    /// <summary>Nạp nét và object (mở board) — không push undo.</summary>
    public void Load(IReadOnlyList<Stroke> strokes, IReadOnlyList<ObjectJson>? objects = null)
    {
        lock (_gate)
        {
            _live = null;
            Strokes.Clear();
            Strokes.AddRange(strokes);
            Objects.Clear();
            Objects.AddRange(objects ?? []);
            _undo.Clear();
            _redo.Clear();
        }
    }
}
