using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using WbxEngine.Graph;
using WbxEngine.Table;

namespace WbxEngine.Ai;

/// <summary>Trả lời của dịch vụ AI. Lỗi luôn nằm trong <see cref="Error"/>, không ném lên giao diện.</summary>
public sealed class AiReply
{
    public bool Ok { get; init; }
    public string? Latex { get; init; }
    public string? LatexCompute { get; init; }
    /// <summary>Op "alternatives": cách đọc khác của ảnh vừa nhận diện, chắc nhất trước.</summary>
    public List<AiChoice>? Choices { get; init; }
    public string? Result { get; init; }
    /// <summary>Op "graph": các đường, tham số, giao điểm của hệ.</summary>
    public List<GraphCurve>? Curves { get; init; }
    public List<string>? Params { get; init; }
    public List<double[]>? Points { get; init; }
    /// <summary>Hệ hai phương trình có tham số: <see cref="Points"/> trống, giao điểm tính khi vẽ.</summary>
    public bool Cross { get; init; }
    /// <summary>Op "table": y' (LaTeX), các cột và dấu y' của bảng biến thiên.</summary>
    public string? Derivative { get; init; }
    public List<TableColumn>? Columns { get; init; }
    public List<string>? Signs { get; init; }
    /// <summary>Op "table" với bất phương trình: các hàng của bảng xét dấu và tên ẩn.</summary>
    public List<SignRow>? Rows { get; init; }
    public string? Variable { get; init; }
    public string? Model { get; init; }
    public int Ms { get; init; }
    public AiError? Error { get; init; }

    internal static AiReply Fail(string code, string message) => new() { Error = new AiError { Code = code, Message = message } };
}

public sealed record AiChoice(string Latex, string LatexCompute);

public sealed class AiError
{
    /// <summary>
    /// Từ dịch vụ: bad_request, not_found, internal; giải toán thêm unsupported, undefined, too_large, timeout.
    /// Từ client: unavailable, timeout, cancelled, crashed.
    /// </summary>
    public string Code { get; init; } = "";
    public string Message { get; init; } = "";
}

/// <summary>
/// Gọi tools/hwr_bench/service.py: một tiến trình Python chạy lâu, mỗi dòng stdin/stdout một JSON.
/// Khởi động lười ở yêu cầu đầu (model ~0,7 GB RAM); tiến trình chết hoặc quá giờ thì lần gọi sau tự khởi động lại.
/// </summary>
public sealed class AiService : IDisposable
{
    // Dịch vụ xử lý lần lượt và một phép giải (kể cả đã hủy) giữ chỗ tối đa ~9 s: hạn phải đủ cho yêu cầu
    // xếp hàng phía sau, nếu không client giết cả dịch vụ (phải nạp lại model) chỉ vì chờ.
    // shortcut: Hủy chỉ ngừng chờ, Python vẫn tính nốt (tối đa 5 s); hủy liên tiếp nhiều phép nặng có thể vượt hạn
    // và phải khởi động lại dịch vụ. Cần thì thêm op cancel hoặc xử lý giải toán ở luồng riêng.
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);
    /// <summary>Máy bận thì mỗi ký hiệu mất hơn nửa giây; thẻ chờ có nút Hủy nên chờ lâu vẫn hơn là bỏ kết quả.</summary>
    public static readonly TimeSpan RecognizeTimeout = TimeSpan.FromSeconds(60);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly string _python;
    private readonly string _script;
    private readonly TimeSpan _startTimeout;
    private readonly SemaphoreSlim _startGate = new(1, 1);
    private readonly ConcurrentDictionary<string, (Process Proc, TaskCompletionSource<AiReply> Reply)> _pending = new();
    private Process? _proc;
    private TaskCompletionSource<bool>? _ready;
    private string _lastStderr = "";
    private long _nextId;
    private bool _disposed;

    public AiService(string python, string script, TimeSpan? startTimeout = null)
    {
        _python = python;
        _script = script;
        _startTimeout = startTimeout ?? TimeSpan.FromSeconds(60);
    }

    /// <summary>Đường dẫn lấy từ WBX_AI_PYTHON / WBX_AI_SERVICE, không có thì <see cref="Locate"/> từ thư mục chạy.</summary>
    public static AiService FromEnvironment()
    {
        var (python, script) = Locate(AppContext.BaseDirectory);
        return new AiService(Environment.GetEnvironmentVariable("WBX_AI_PYTHON") ?? python,
            Environment.GetEnvironmentVariable("WBX_AI_SERVICE") ?? script);
    }

    /// <summary>Bản đóng gói (tools/package.ps1) để Python cạnh app trong ai\; bản dev dùng venv trong repo, tìm ngược lên.</summary>
    public static (string Python, string Script) Locate(string baseDir)
    {
        string bundled = Path.Combine(baseDir, "ai", "service.py");
        if (File.Exists(bundled)) return (Path.Combine(baseDir, "ai", "python", "python.exe"), bundled);
        for (var dir = new DirectoryInfo(baseDir); dir is not null; dir = dir.Parent)
        {
            string bench = Path.Combine(dir.FullName, "tools", "hwr_bench");
            if (File.Exists(Path.Combine(bench, "service.py")))
                return (Path.Combine(bench, ".venv", "Scripts", "python.exe"), Path.Combine(bench, "service.py"));
        }
        return ("python.exe", "service.py");
    }

    public Task<AiReply> RecognizeAsync(string pngPath, CancellationToken ct = default) =>
        SendAsync(new JsonObject { ["op"] = "recognize", ["image"] = pngPath }, RecognizeTimeout, ct);

    /// <summary>Nạp model trước khi cần. Quá giờ thì thôi, không đụng tới dịch vụ.</summary>
    public Task<AiReply> WarmUpAsync() =>
        SendAsync(new JsonObject { ["op"] = "ping" }, RequestTimeout, killOnTimeout: false);

    /// <summary>Cách đọc khác của ảnh nhận diện gần nhất; gọi ngay sau <see cref="RecognizeAsync"/>. Quá giờ thì thôi, không đụng tới dịch vụ.</summary>
    public Task<AiReply> AlternativesAsync(CancellationToken ct = default) =>
        SendAsync(new JsonObject { ["op"] = "alternatives" }, RequestTimeout, ct, killOnTimeout: false);

    /// <summary>Nhận chuỗi tính hoặc chuỗi hiển thị: dịch vụ tự áp quy ước ('.' là nhân) lên cả hai.</summary>
    public Task<AiReply> SolveAsync(string latex, CancellationToken ct = default) =>
        SendAsync(new JsonObject { ["op"] = "solve", ["latex"] = latex }, RequestTimeout, ct);

    /// <summary>Lời giải từng bước; <see cref="AiReply.Result"/> là nhiều dòng trong môi trường aligned.</summary>
    public Task<AiReply> StepsAsync(string latex, CancellationToken ct = default) =>
        SendAsync(new JsonObject { ["op"] = "steps", ["latex"] = latex }, RequestTimeout, ct);

    public Task<AiReply> GraphAsync(string latex, CancellationToken ct = default) =>
        SendAsync(new JsonObject { ["op"] = "graph", ["latex"] = latex }, RequestTimeout, ct);

    public Task<AiReply> TableAsync(string latex, CancellationToken ct = default) =>
        SendAsync(new JsonObject { ["op"] = "table", ["latex"] = latex }, RequestTimeout, ct);

    /// <summary>
    /// Gửi một yêu cầu (thêm v, id). Quá giờ thì giết tiến trình để lần sau khởi động sạch, trừ yêu cầu phụ
    /// (<paramref name="killOnTimeout"/> = false): giết vì chúng thì yêu cầu chính đang xếp hàng cũng hỏng.
    /// </summary>
    public async Task<AiReply> SendAsync(JsonObject request, TimeSpan timeout, CancellationToken ct = default, bool killOnTimeout = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var start = await EnsureStartedAsync(ct).ConfigureAwait(false);
        if (start is not null) return start;

        string id = "r" + Interlocked.Increment(ref _nextId);
        request["v"] = 1;
        request["id"] = id;
        var tcs = new TaskCompletionSource<AiReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        var proc = _proc!;
        _pending[id] = (proc, tcs);
        try
        {
            lock (_pending)
            {
                proc.StandardInput.WriteLine(request.ToJsonString());
                proc.StandardInput.Flush();
            }
            return await tcs.Task.WaitAsync(timeout, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            if (killOnTimeout) Kill(proc);
            return AiReply.Fail("timeout", $"no reply in {timeout.TotalSeconds:0} s");
        }
        catch (OperationCanceledException)
        {
            // Tiến trình vẫn sống; câu trả lời đến muộn sẽ bị bỏ vì id không còn trong _pending.
            return AiReply.Fail("cancelled", "cancelled");
        }
        catch (IOException e) // ống stdin đã đóng: tiến trình vừa chết
        {
            return AiReply.Fail("crashed", e.Message);
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    private async Task<AiReply?> EnsureStartedAsync(CancellationToken ct)
    {
        try { await _startGate.WaitAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { return AiReply.Fail("cancelled", "cancelled"); }
        try
        {
            if (_proc is null || _proc.HasExited)
            {
                var psi = new ProcessStartInfo(_python)
                {
                    ArgumentList = { "-u", _script },
                    WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(_script))!,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardInputEncoding = new UTF8Encoding(false),
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                _ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _lastStderr = "";
                Process proc;
                try { proc = Process.Start(psi)!; }
                catch (Win32Exception e) { return AiReply.Fail("unavailable", $"{_python}: {e.Message}"); }
                proc.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) _lastStderr = e.Data; };
                proc.BeginErrorReadLine();
                _proc = proc;
                _ = Task.Run(() => ReadLoop(proc, _ready));
            }
            try
            {
                bool ok = await _ready!.Task.WaitAsync(_startTimeout, ct).ConfigureAwait(false);
                // stderr cuối cùng thường là dòng lỗi Python (thiếu model, thiếu thư viện)
                return ok ? null : AiReply.Fail("unavailable", _lastStderr == "" ? "AI process exited" : _lastStderr);
            }
            catch (TimeoutException)
            {
                Kill(_proc);
                return AiReply.Fail("unavailable", "AI process did not start in time");
            }
            catch (OperationCanceledException) { return AiReply.Fail("cancelled", "cancelled"); }
        }
        finally { _startGate.Release(); }
    }

    private void ReadLoop(Process proc, TaskCompletionSource<bool> ready)
    {
        try
        {
            string? line;
            while ((line = proc.StandardOutput.ReadLine()) is not null)
            {
                JsonNode? node;
                try { node = JsonNode.Parse(line); } catch (JsonException) { continue; }
                if (node?["ready"] is not null) { ready.TrySetResult(true); continue; }
                if (node?["id"] is not JsonValue idNode || !idNode.TryGetValue(out string? id)
                    || !_pending.TryRemove(id, out var asked)) continue;
                AiReply reply;
                try { reply = node.Deserialize<AiReply>(Json) ?? AiReply.Fail("internal", "empty reply"); }
                // Bắt mọi lỗi: một dòng hỏng chỉ làm hỏng yêu cầu đó, không được làm chết vòng đọc
                // (vd. JSON reflection bị tắt khi chạy dạng file-based/AOT -> InvalidOperationException).
                catch (Exception e) { reply = AiReply.Fail("internal", e.Message); }
                asked.Reply.TrySetResult(reply);
            }
        }
        catch (Exception) { /* ống bị đóng khi Kill/Dispose */ }
        ready.TrySetResult(false);
        try { proc.WaitForExit(1000); } catch (Exception) { }
        // Chỉ báo chết cho yêu cầu đã gửi vào chính tiến trình này: tiến trình thay thế có thể đã chạy và có yêu cầu riêng.
        foreach (var (id, asked) in _pending)
            if (ReferenceEquals(asked.Proc, proc) && _pending.TryRemove(id, out _))
                asked.Reply.TrySetResult(AiReply.Fail("crashed", _lastStderr == "" ? "AI process exited" : _lastStderr));
    }

    private static void Kill(Process? proc)
    {
        try
        {
            if (proc is not { HasExited: false }) return;
            proc.Kill(entireProcessTree: true);
            // Kill không đồng bộ: chưa thoát hẳn thì lần gọi kế tiếp gửi vào tiến trình đang chết, và thư mục làm việc còn bị giữ.
            proc.WaitForExit(2000);
        }
        catch (Exception) { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Kill(_proc);
        _proc?.Dispose();
    }
}
