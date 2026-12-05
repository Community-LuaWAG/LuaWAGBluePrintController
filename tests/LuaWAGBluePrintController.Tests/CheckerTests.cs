using System.IO;

using LuaWAGBluePrintController.Protocol;

namespace LuaWAGBluePrintController.Tests;

public sealed class CheckerTests
{
    [Fact]
    public void NegativeFrameIsAnError()
    {
        WithDir(dir =>
        {
            WriteSession(dir);
            WritePerf(dir, frame: -1);

            CheckResult result = Checker.Run(dir);

            Assert.Contains(result.Issues, issue =>
                issue.Severity == Severity.Error && issue.Message.Contains("frame 必须"));
        });
    }

    [Fact]
    public void SessionLightBudgetIsPartOfTheSchema()
    {
        WithDir(dir =>
        {
            WriteSession(dir, includeLight: true);
            WritePerf(dir);

            CheckResult result = Checker.Run(dir);

            Assert.Equal(0, result.ErrorCount);
            Assert.DoesNotContain(result.Issues,
                issue => issue.Message.Contains("light"));
        });
    }

    [Fact]
    public void TimeBeforeStartedAtIsOnlyAWarning()
    {
        WithDir(dir =>
        {
            WriteSession(dir, startedAt: 1_000);
            WritePerf(dir, t: 999);

            CheckResult result = Checker.Run(dir);

            Assert.Equal(0, result.ErrorCount);
            Assert.Contains(result.Issues, issue =>
                issue.Severity == Severity.Warning && issue.Message.Contains("早于会话"));
        });
    }

    [Fact]
    public void EmptyProjectAndEngineAreErrors()
    {
        WithDir(dir =>
        {
            WriteSession(dir, project: "", engine: "");

            CheckResult result = Checker.Run(dir);

            Assert.Contains(result.Issues, issue => issue.Message.Contains("project 必须非空"));
            Assert.Contains(result.Issues, issue => issue.Message.Contains("engine 必须非空"));
        });
    }

    [Fact]
    public void EmptyPoolNameIsAnError()
    {
        WithDir(dir =>
        {
            WriteSession(dir);
            File.WriteAllText(Path.Combine(dir, "pool_log.jsonl"),
                "{\"version\":1,\"session\":1000,\"t\":1001,\"frame\":0,"
                + "\"pools\":[{\"name\":\"\",\"capacity\":10,\"active\":1}]}\n");

            CheckResult result = Checker.Run(dir);

            Assert.Contains(result.Issues, issue =>
                issue.Severity == Severity.Error && issue.Message.Contains("name 必须非空"));
        });
    }

    [Fact]
    public void ErrorRowKeepsStackAndUserFrame()
    {
        WithDir(dir =>
        {
            WriteSession(dir);
            WritePerf(dir, frame: 0);
            File.WriteAllText(Path.Combine(dir, "errors.jsonl"),
                "{\"version\":1,\"session\":1000,\"t\":1001,\"frame\":0,"
                + "\"level\":\"warn\",\"cls\":\"script_error\",\"where\":\"\","
                + "\"got\":\"\",\"want\":\"\",\"file\":\"Luminosa/WagLib/input.lua\","
                + "\"line\":59,\"code\":\"script.runtime_error\","
                + "\"hook\":\"on_frame_main\",\"phase\":\"frame\","
                + "\"source_line\":\"error(...)\","
                + "\"user_file\":\"Luminosa/Project/main.lua\",\"user_line\":46,"
                + "\"user_source_line\":\"input.bind(...)\","
                + "\"stack\":[{\"file\":\"Luminosa/WagLib/input.lua\",\"line\":59,"
                + "\"func\":\"fail\",\"what\":\"Lua\",\"layer\":\"waglib\"}],"
                + "\"sentence\":\"bad\"}\n");

            CheckResult result = Checker.Run(dir);

            ErrorRow row = Assert.Single(result.Errors);
            Assert.Equal("script.runtime_error", row.Code);
            Assert.Equal(46, row.UserLine);
            Assert.Single(row.Stack!);
            Assert.Equal("waglib", row.Stack![0].Layer);
        });
    }

    [Fact]
    public void VersionMismatchKeepsLineCount()
    {
        WithDir(dir =>
        {
            WriteSession(dir);
            File.WriteAllText(Path.Combine(dir, "perf_log.jsonl"),
                "{\"version\":2,\"session\":1000,\"t\":1001,\"frame\":0,"
                + "\"target_fps\":60.0,\"containers\":0,\"draw_calls\":0,\"frame_ms\":0.1}\n");

            CheckResult result = Checker.Run(dir);

            Assert.Equal(1, result.LineCounts["perf_log.jsonl"]);
            Assert.Contains(result.Issues, issue => issue.Message.Contains("协议版本为 2"));
        });
    }

    [Fact]
    public void CrossFileVersionMismatchIsReported()
    {
        WithDir(dir =>
        {
            WriteSession(dir);
            File.WriteAllText(Path.Combine(dir, "perf_log.jsonl"),
                "{\"version\":2,\"session\":1000,\"t\":1001,\"frame\":0,"
                + "\"target_fps\":60.0,\"containers\":0,\"draw_calls\":0,\"frame_ms\":0.1}\n");

            CheckResult result = Checker.Run(dir);

            Assert.Contains(result.Issues, issue =>
                issue.Message.Contains("跨文件 version 不一致"));
        });
    }

    [Fact]
    public void MissingPerfIsErrorAndMissingErrorsIsNormal()
    {
        WithDir(dir =>
        {
            WriteSession(dir);

            CheckResult result = Checker.Run(dir);

            Assert.Contains(result.Issues, issue =>
                issue.Severity == Severity.Error && issue.File == "perf_log.jsonl");
            Assert.DoesNotContain(result.Issues, issue =>
                issue.File == "errors.jsonl" && issue.Severity == Severity.Error);
        });
    }

    private static void WriteSession(
        string dir,
        long startedAt = 1000,
        string project = "Luminosa",
        string engine = "0.2.0",
        bool includeLight = false)
    {
        string light = includeLight
            ? ",\"light\":{\"cap\":4096,\"bands\":64,\"fill_k\":32}"
            : string.Empty;
        File.WriteAllText(Path.Combine(dir, "session.json"),
            "{\"version\":1,\"pid\":1,\"started_at\":" + startedAt
            + ",\"project\":\"" + project + "\",\"engine\":\"" + engine + "\""
            + light + "}\n");
    }

    private static void WritePerf(string dir, long t = 1001, long frame = 0)
    {
        File.WriteAllText(Path.Combine(dir, "perf_log.jsonl"),
            "{\"version\":1,\"session\":1000,\"t\":" + t + ",\"frame\":" + frame
            + ",\"target_fps\":60.0,\"containers\":0,\"draw_calls\":0,\"frame_ms\":0.1}\n");
    }

    private static void WithDir(Action<string> action)
    {
        string dir = Path.Combine(Path.GetTempPath(), "bpc-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            action(dir);
        }
        finally
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException)
            {
                // 测试清理失败不改变被测结果。
            }
        }
    }
}
