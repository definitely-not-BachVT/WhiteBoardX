using Xunit;
using WbxEngine.Ai;

namespace WbxEngine.Tests;

public class AiLocateTests
{
    [Fact]
    public void Bundled_python_next_to_app_wins()
    {
        var dir = Directory.CreateTempSubdirectory("wbx-ai");
        try
        {
            Directory.CreateDirectory(Path.Combine(dir.FullName, "ai"));
            File.WriteAllText(Path.Combine(dir.FullName, "ai", "service.py"), "");
            var (python, script) = AiService.Locate(dir.FullName);
            Assert.Equal(Path.Combine(dir.FullName, "ai", "python", "python.exe"), python);
            Assert.Equal(Path.Combine(dir.FullName, "ai", "service.py"), script);
        }
        finally { dir.Delete(true); }
    }
}
