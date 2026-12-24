using Microsoft.UI.Xaml;
using WbxEngine.Ai;
using WbxEngine.Board;

namespace Wbx.App;

/// <summary>
/// Giải công thức: chọn một công thức rồi bấm S (hoặc nút "Giải") → dịch vụ tính bằng SymPy,
/// kết quả vẽ ngay bên dưới và hoàn tác được. Phím G (nút "Đồ thị") và B (nút "BBT") đi cùng đường, kết quả là
/// đồ thị bên phải hoặc bảng biến thiên bên dưới.
/// </summary>
public sealed partial class MainWindow
{
    private sealed class Solving(string id)
    {
        public string Id { get; } = id;
        public CancellationTokenSource Cts { get; } = new();
    }

    private enum AiOp { Solve, Steps, Graph, Table, Signs }

    private Solving? _solving; // tối đa một yêu cầu giải đang chờ

    private void SolveSelected()
    {
        // Đáp án đã có mà đang đậy: S mở ra, không tính lại.
        if (_selectedId is { } id && SelectedProps() is { } p && Covered(id, p)) Reveal(true, id);
        else RunOnSelected(AiOp.Solve);
    }

    /// <summary>Shift+S: thay kết quả bằng lời giải từng bước; bấm S để về đáp án ngắn.</summary>
    private void StepsSelected()
    {
        if (_selectedId is { } id && SelectedProps() is { } p && Covered(id, p) && p.Result!.StartsWith(@"\begin{aligned}", StringComparison.Ordinal)) Reveal(true, id);
        else RunOnSelected(AiOp.Steps);
    }

    private void GraphSelected() => RunOnSelected(AiOp.Graph);

    private void TableSelected()
    {
        if (_selectedId is { } id && SelectedProps() is { } covered && TableCovered(id, covered)) Reveal(true, TableKey(id));
        else RunOnSelected(SelectedProps() is { } p && LatexObject.IsInequality(p.Latex) ? AiOp.Signs : AiOp.Table);
    }

    private async void RunOnSelected(AiOp op)
    {
        if (_selectedId is not { } id || SelectedProps() is not { } props)
        {
            ShowToast(L.T("solvePick", op switch { AiOp.Graph => "G", AiOp.Table => "B", AiOp.Steps => "Shift+S", _ => "S" }), ToastKind.Info, duration: TimeSpan.FromSeconds(4));
            return;
        }
        if (_solving?.Id == id || EditorOpen) return;
        CancelSolve();
        var solving = new Solving(id);
        _solving = solving;
        _overlay.Focus(FocusState.Programmatic); // thanh công thức sắp dựng lại, giữ phím tắt hoạt động
        MarkFrame();
        try
        {
            var latex = props.LatexCompute.Length > 0 ? props.LatexCompute : props.Latex;
            var reply = await (op switch
            {
                AiOp.Graph => _ai.GraphAsync(latex, solving.Cts.Token),
                AiOp.Steps => _ai.StepsAsync(latex, solving.Cts.Token),
                AiOp.Table or AiOp.Signs => _ai.TableAsync(latex, solving.Cts.Token),
                _ => _ai.SolveAsync(latex, solving.Cts.Token),
            });
            if (solving != _solving) return; // đã hủy hoặc đã giải công thức khác
            _solving = null;
            // Công thức đã bị xoá hoặc đổi trong lúc chờ thì bỏ cả kết quả lẫn thông báo lỗi.
            if (_engine.Objects.FirstOrDefault(o => o.Id == id) is { } obj
                && LatexObject.Read(obj) is { } current && current.Latex == props.Latex)
            {
                if (!reply.Ok) ShowSolveError(reply.Error, op);
                else if (op == AiOp.Graph) ApplyGraph(id, current, reply);
                else if (op is AiOp.Table or AiOp.Signs) ApplyTable(id, current, reply);
                else ApplyResult(id, current, reply.Result);
            }
        }
        catch (Exception ex)
        {
            App.LogCrash(ex);
            if (solving != _solving) return;
            _solving = null;
            ShowSolveError(null);
        }
        MarkFrame();
    }

    private void CancelSolve()
    {
        _solving?.Cts.Cancel();
        _solving = null;
    }

    private void ApplyResult(string id, LatexProps p, string? result)
    {
        if (string.IsNullOrWhiteSpace(result)) { ShowSolveError(null); return; }
        _revealed.Remove(id); // đáp án mới: đậy lại nếu đang bật
        if (p.Result == result) return; // giải lại ra như cũ: không thêm bước hoàn tác
        var size = MathRenderer.Resize(p.Latex, result, p.Height); // cùng cỡ chữ với công thức
        (p.Result, p.ResultWidth, p.ResultHeight) = (result, size.Width, size.Height);
        if (UpdateFormula(id, p)) ScheduleSave();
    }

    private void ShowSolveError(AiError? error, AiOp op = AiOp.Solve)
    {
        if (error?.Code == "cancelled") return;
        var key = error?.Code switch
        {
            "unsupported" => op switch { AiOp.Graph => "graphUnsupported", AiOp.Table => "tableUnsupported", AiOp.Signs => "signUnsupported", AiOp.Steps => "stepsUnsupported", _ => "solveUnsupported" },
            "undefined" => "solveUndefined",
            "too_large" => op switch { AiOp.Table => "tableTooLarge", AiOp.Signs => "signTooLarge", _ => "solveTooLarge" },
            "timeout" => "solveTimeout",
            "unavailable" => "solveUnavailable",
            _ => "solveFailed",
        };
        bool broken = key is "solveUnavailable" or "solveFailed"; // lỗi hệ thống, không phải do công thức
        if (broken && error is not null) App.LogCrash(new InvalidOperationException($"AI {error.Code}: {error.Message}"));
        ShowToast(L.T(key), broken ? ToastKind.Error : ToastKind.Info, duration: TimeSpan.FromSeconds(6));
    }
}
