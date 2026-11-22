namespace WbxEngine.Ink;

/// <summary>
/// Engine ink dùng chung: quản lý danh sách stroke + undo/redo (command pattern),
/// snap/straighten tự động khi thêm nét (trừ eraser).
/// </summary>
public sealed class InkEngine
{
    public List<Stroke> Strokes { get; } = new();
    public bool SnapEnabled { get; set; } = true;

    private readonly object _gate = new();

    /// <summary>Lệnh undo/redo.</summary>
    private abstract record Command;
    private sealed record AddCmd(Stroke Stroke, int Index) : Command;
    private sealed record RemoveCmd(Stroke Stroke, int Index) : Command;

    private readonly Stack<Command> _undo = new();
    private readonly Stack<Command> _redo = new();

    /// <summary>Thêm nét. RDP + snap (nếu bật). Trả về nét đã lưu (có thể đã straighten).</summary>
    public Stroke AddStroke(Stroke stroke)
    {
        lock (_gate)
        {
            Stroke s = stroke.Clone();
            if (SnapEnabled && s.Tool != InkTool.Eraser && s.Points.Count > 1)
            {
                var simplified = Rdp.Simplify(s.Points);
                var snap = Snap.Detect(simplified);
                s.Points = snap.Points.ToList();
                s.Snapped = snap.Source;
            }
            else if (SnapEnabled && s.Tool != InkTool.Eraser)
            {
                s.Points = Rdp.Simplify(s.Points).ToList();
            }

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
            if (SnapEnabled && s.Tool != InkTool.Eraser && s.Points.Count > 1)
            {
                var simplified = Rdp.Simplify(s.Points);
                var snap = Snap.Detect(simplified);
                s.Points = snap.Points.ToList();
                s.Snapped = snap.Source;
            }
            else if (SnapEnabled && s.Tool != InkTool.Eraser)
            {
                s.Points = Rdp.Simplify(s.Points).ToList();
            }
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

    public bool CanUndo { get { lock (_gate) return _undo.Count > 0; } }
    public bool CanRedo { get { lock (_gate) return _redo.Count > 0; } }

    public void Clear()
    {
        lock (_gate)
        {
            Strokes.Clear();
            _undo.Clear();
            _redo.Clear();
        }
    }

    /// <summary>Nạp stroke (mở board) — không push undo.</summary>
    public void Load(IReadOnlyList<Stroke> strokes)
    {
        lock (_gate)
        {
            Strokes.Clear();
            Strokes.AddRange(strokes);
            _undo.Clear();
            _redo.Clear();
        }
    }
}
