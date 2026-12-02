using Microsoft.UI.Xaml;
using WbxEngine.Ai;
using WbxEngine.Board;

namespace Wbx.App;

/// <summary>
/// Giải công thức: chọn một công thức rồi bấm S (hoặc nút "Giải") → dịch vụ tính bằng SymPy,
/// kết quả vẽ ngay bên dưới và hoàn tác được. Phím G (nút "Đồ thị") đi cùng đường, kết quả là đồ thị bên phải.
/// </summary>
public sealed partial class MainWindow
{
    private sealed class Solving(string id)
    {
        public string Id { get; } = id;
        public CancellationTokenSource Cts { get; } = new();
    }

    private Solving? _solving; // tối đa một yêu cầu giải đang chờ

    private void SolveSelected() => RunOnSelected(graph: false);

    private void GraphSelected() => RunOnSelected(graph: true);

    private async void RunOnSelected(bool graph)
    {
        if (_selectedId is not { } id || SelectedProps() is not { } props)
        {
            ShowToast(L.T("solvePick"), ToastKind.Info, duration: TimeSpan.FromSeconds(4));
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
            var reply = graph ? await _ai.GraphAsync(latex, solving.Cts.Token) : await _ai.SolveAsync(latex, solving.Cts.Token);
            if (solving != _solving) return; // đã hủy hoặc đã giải công thức khác
            _solving = null;
            // Công thức đã bị xoá hoặc đổi trong lúc chờ thì bỏ cả kết quả lẫn thông báo lỗi.
            if (_engine.Objects.FirstOrDefault(o => o.Id == id) is { } obj
                && LatexObject.Read(obj) is { } current && current.Latex == props.Latex)
            {
                if (!reply.Ok) ShowSolveError(reply.Error, graph);
                else if (graph) ApplyGraph(id, current, reply);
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
        if (p.Result == result) return; // giải lại ra như cũ: không thêm bước hoàn tác
        var size = MathRenderer.Resize(p.Latex, result, p.Height); // cùng cỡ chữ với công thức
        (p.Result, p.ResultWidth, p.ResultHeight) = (result, size.Width, size.Height);
        if (_engine.UpdateObject(LatexObject.Create(id, p))) ScheduleSave();
    }

    private void ShowSolveError(AiError? error, bool graph = false)
    {
        if (error?.Code == "cancelled") return;
        var key = error?.Code switch
        {
            "unsupported" => graph ? "graphUnsupported" : "solveUnsupported",
            "undefined" => "solveUndefined",
            "too_large" => "solveTooLarge",
            "timeout" => "solveTimeout",
            "unavailable" => "solveUnavailable",
            _ => "solveFailed",
        };
        bool broken = key is "solveUnavailable" or "solveFailed"; // lỗi hệ thống, không phải do công thức
        if (broken && error is not null) App.LogCrash(new InvalidOperationException($"AI {error.Code}: {error.Message}"));
        ShowToast(L.T(key), broken ? ToastKind.Error : ToastKind.Info, duration: TimeSpan.FromSeconds(6));
    }
}
