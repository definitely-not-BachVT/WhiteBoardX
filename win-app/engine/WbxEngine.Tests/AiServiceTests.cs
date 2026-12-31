using System.Text.Json.Nodes;
using WbxEngine.Ai;
using WbxEngine.Board;
using Xunit;

namespace WbxEngine.Tests;

public class AiServiceTests : IDisposable
{
    // Dịch vụ giả theo hợp đồng service.py: recognize trả lại đường dẫn ảnh làm latex; sleep/die để thử lỗi.
    private const string FakeService = """
        import json, sys, time
        sys.stdin.reconfigure(encoding="utf-8"); sys.stdout.reconfigure(encoding="utf-8")
        print(json.dumps({"v": 1, "ready": True}), flush=True)
        for line in sys.stdin:
            req = json.loads(line)
            op = req["op"]
            if op == "die":
                sys.exit(3)
            if op == "sleep":
                time.sleep(req["s"])
            if op == "badreply":
                print(json.dumps({"v": 1, "id": req["id"], "ok": True, "ms": "not a number"}), flush=True)
                continue
            if op == "solve":
                body = ({"ok": False, "error": {"code": "unsupported", "message": "no"}} if req["latex"] == "?"
                        else {"ok": True, "result": "= " + req["latex"]})
                print(json.dumps({"v": 1, "id": req["id"], **body}), flush=True)
                continue
            if op == "alternatives":
                body = {"choices": [{"latex": "3 . 4", "latexCompute": "3\\cdot 4"}, {"latex": "34", "latexCompute": "34"}]}
                print(json.dumps({"v": 1, "id": req["id"], "ok": True, **body}), flush=True)
                continue
            if op == "graph":
                body = {"curves": [{"row": 0, "y": {"op": "mul", "args": [{"v": "a"}, {"v": "x"}]}}, {"row": 1, "x": 2.0}],
                        "params": ["a"], "points": [[2.0, 4.0]]}
                print(json.dumps({"v": 1, "id": req["id"], "ok": True, **body}), flush=True)
                continue
            if op == "table":
                body = {"derivative": "2 x", "signs": ["-", "+"], "columns": [{"x": "-\\infty", "y": "+\\infty"},
                        {"x": "0", "d": "0", "y": "0"}, {"x": "+\\infty", "y": "+\\infty"}]}
                print(json.dumps({"v": 1, "id": req["id"], "ok": True, **body}), flush=True)
                continue
            out = {"v": 1, "id": req["id"], "ok": True, "latex": req.get("image", op), "latexCompute": "x", "ms": 1}
            print(json.dumps(out, ensure_ascii=False), flush=True)
        """;

    private readonly string _dir = Directory.CreateTempSubdirectory("wbx-ai-test").FullName;
    private readonly string _script;

    public AiServiceTests()
    {
        _script = Path.Combine(_dir, "fake_service.py");
        File.WriteAllText(_script, FakeService);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>Python của venv trong repo nếu có, không thì python trên PATH.</summary>
    private static string Python()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            string p = Path.Combine(d.FullName, "tools", "hwr_bench", ".venv", "Scripts", "python.exe");
            if (File.Exists(p)) return p;
        }
        return "python.exe";
    }

    private AiService Service() => new(Python(), _script);

    private static JsonObject Op(string op, double s = 0) => new() { ["op"] = op, ["s"] = s };

    [Fact]
    public async Task Recognize_RoundTripsUtf8()
    {
        using var ai = Service();
        var r = await ai.RecognizeAsync("C:/ảnh/bảng 1.png");
        Assert.True(r.Ok, r.Error?.Message);
        Assert.Equal("C:/ảnh/bảng 1.png", r.Latex);
        Assert.Equal("x", r.LatexCompute);
    }

    [Fact]
    public async Task Solve_ReturnsResultOrErrorCode()
    {
        using var ai = Service();
        var r = await ai.SolveAsync(@"\frac{1}{2}");
        Assert.True(r.Ok, r.Error?.Message);
        Assert.Equal(@"= \frac{1}{2}", r.Result);
        Assert.Equal("unsupported", (await ai.SolveAsync("?")).Error!.Code);
    }

    [Fact]
    public async Task Alternatives_ReturnsChoicesInOrder()
    {
        using var ai = Service();
        var r = await ai.AlternativesAsync();
        Assert.True(r.Ok, r.Error?.Message);
        Assert.Equal([new AiChoice("3 . 4", @"3\cdot 4"), new AiChoice("34", "34")], r.Choices!);
        Assert.Null((await ai.RecognizeAsync("a.png")).Choices);
    }

    [Fact]
    public async Task Graph_ReturnsCurvesParamsAndPoints()
    {
        using var ai = Service();
        var r = await ai.GraphAsync("y=ax");
        Assert.True(r.Ok, r.Error?.Message);
        Assert.Equal(["a"], r.Params);
        Assert.Equal([2.0, 4.0], Assert.Single(r.Points!));
        Assert.NotNull(WbxEngine.Graph.GraphExpr.TryParse(r.Curves![0].Y));
        Assert.Equal(2.0, r.Curves[1].X);
    }

    [Fact]
    public async Task Table_ReturnsDerivativeColumnsAndSigns()
    {
        using var ai = Service();
        var r = await ai.TableAsync("y=x^2");
        Assert.True(r.Ok, r.Error?.Message);
        Assert.Equal("2 x", r.Derivative);
        Assert.Equal(["-", "+"], r.Signs);
        Assert.Equal("0", r.Columns![1].D);
        Assert.True(new WbxEngine.Table.TableData { Derivative = r.Derivative!, Columns = r.Columns, Signs = r.Signs! }.IsValid());
    }

    [Fact]
    public async Task MissingPython_IsUnavailable()
    {
        using var ai = new AiService(Path.Combine(_dir, "no-python.exe"), _script);
        var r = await ai.RecognizeAsync("a.png");
        Assert.False(r.Ok);
        Assert.Equal("unavailable", r.Error!.Code);
    }

    [Fact]
    public async Task ScriptFailingAtStartup_IsUnavailable()
    {
        File.WriteAllText(_script, "raise SystemExit('model missing')");
        using var ai = Service();
        var r = await ai.RecognizeAsync("a.png");
        Assert.Equal("unavailable", r.Error!.Code);
        Assert.Contains("model missing", r.Error.Message);
    }

    [Fact]
    public async Task Timeout_KillsAndNextCallRestarts()
    {
        using var ai = Service();
        var slow = await ai.SendAsync(Op("sleep", 30), TimeSpan.FromSeconds(1));
        Assert.Equal("timeout", slow.Error!.Code);
        var next = await ai.RecognizeAsync("b.png");
        Assert.True(next.Ok, next.Error?.Message);
        Assert.Equal("b.png", next.Latex);
    }

    [Fact]
    public async Task SideRequestTimeout_KeepsServiceAndQueuedRequest()
    {
        using var ai = Service();
        Assert.True((await ai.WarmUpAsync()).Ok);
        var side = ai.SendAsync(Op("sleep", 1), TimeSpan.FromMilliseconds(200), killOnTimeout: false);
        var main = ai.RecognizeAsync("q.png"); // xếp hàng sau yêu cầu phụ
        Assert.Equal("timeout", (await side).Error!.Code);
        var r = await main;
        Assert.True(r.Ok, r.Error?.Message);
        Assert.Equal("q.png", r.Latex);
    }

    [Fact]
    public async Task Timeout_QueuedRequestOnKilledProcessReportsCrashed()
    {
        using var ai = Service();
        Assert.True((await ai.WarmUpAsync()).Ok);
        var slow = ai.SendAsync(Op("sleep", 30), TimeSpan.FromMilliseconds(300));
        var queued = ai.SendAsync(Op("ping"), TimeSpan.FromSeconds(30));
        Assert.Equal("timeout", (await slow).Error!.Code);
        Assert.True((await ai.RecognizeAsync("n.png")).Ok); // tiến trình mới, gọi ngay sau khi giết
        Assert.Equal("crashed", (await queued.WaitAsync(TimeSpan.FromSeconds(10))).Error!.Code);
    }

    [Fact]
    public async Task Crash_ReportsCrashedAndNextCallRestarts()
    {
        using var ai = Service();
        var dead = await ai.SendAsync(Op("die"), TimeSpan.FromSeconds(10));
        Assert.Equal("crashed", dead.Error!.Code);
        var next = await ai.RecognizeAsync("c.png");
        Assert.True(next.Ok, next.Error?.Message);
    }

    [Fact]
    public async Task MalformedReply_FailsOnlyThatRequest()
    {
        using var ai = Service();
        var bad = await ai.SendAsync(Op("badreply"), TimeSpan.FromSeconds(10));
        Assert.Equal("internal", bad.Error!.Code);
        var next = await ai.RecognizeAsync("e.png"); // vòng đọc vẫn sống
        Assert.Equal("e.png", next.Latex);
    }

    [Fact]
    public async Task Cancel_LateReplyDoesNotLeakIntoNextRequest()
    {
        using var ai = Service();
        Assert.True((await ai.RecognizeAsync("warm.png")).Ok); // khởi động trước, để chỉ hủy phần chờ trả lời
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        var cancelled = await ai.SendAsync(Op("sleep", 1), TimeSpan.FromSeconds(10), cts.Token);
        Assert.Equal("cancelled", cancelled.Error!.Code);
        var next = await ai.RecognizeAsync("d.png");
        Assert.Equal("d.png", next.Latex);
    }

    [Fact]
    public void LatexObject_RoundTripsThroughBoardJson()
    {
        var props = new LatexProps
        {
            Latex = "3 . 4", LatexCompute = "3\\cdot 4", X = 120, Y = 80, Width = 160, Height = 48,
            SourceStrokeIds = ["s1", "s2"], Model = "texteller3-int8",
        };
        var doc = new BoardDocument { Id = "b", Objects = [LatexObject.Create("o1", props)] };
        var back = BoardJson.Deserialize(BoardJson.Serialize(doc))!;
        var obj = Assert.Single(back.Objects);
        Assert.Equal("latex", obj.Type);
        Assert.True(obj.Props.ContainsKey("latexCompute")); // khóa camelCase theo hợp đồng §3.2
        Assert.False(obj.Props.ContainsKey("result"));      // null không ghi ra
        var p = LatexObject.Read(obj)!;
        Assert.Equal("3\\cdot 4", p.LatexCompute);
        Assert.Equal(["s1", "s2"], p.SourceStrokeIds);
        Assert.Null(p.Result);
    }

    [Fact]
    public void LatexObject_ReadRejectsOtherTypesAndBrokenProps()
    {
        Assert.Null(LatexObject.Read(new ObjectJson { Type = "shape" }));
        var broken = BoardJson.Deserialize("""{"Objects":[{"Id":"o","Type":"latex","Props":{"x":"abc"}}]}""")!;
        Assert.Null(LatexObject.Read(broken.Objects[0]));
    }
}
