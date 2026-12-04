namespace CableTray.Acceptance;

/// <summary>
/// 极简断言框架。验收程序要能在没有测试框架的环境里直接双击运行，
/// 所以自己不引 xUnit：只记 通过 / 失败 / 跳过，末尾给出结论行。
/// </summary>
internal sealed class Harness
{
    private readonly List<string> _failures = [];
    private int _passed;
    private int _skipped;
    private string _stage = "启动";

    public bool HasFailure => _failures.Count > 0;

    public int Passed => _passed;
    public int Failed => _failures.Count;

    /// <summary>进入一个阶段，后续输出都带上阶段名，失败时能一眼看出断在哪。</summary>
    public void Stage(string name)
    {
        _stage = name;
        Console.WriteLine();
        Console.WriteLine($"── {name} ──────────────────────────────────────────");
    }

    /// <summary>断言成立。<paramref name="detail"/> 会在通过时也打印，用于肉眼核对数值是否合理。</summary>
    public void Check(string what, bool ok, string? detail = null)
    {
        if (ok)
        {
            _passed++;
            Console.WriteLine($"  OK   {what}{(detail is null ? string.Empty : "  · " + detail)}");
            return;
        }

        _failures.Add($"{_stage} / {what}{(detail is null ? string.Empty : "  · " + detail)}");
        Console.WriteLine($"  FAIL {what}{(detail is null ? string.Empty : "  · " + detail)}");
    }

    public void Equal(string what, double expected, double actual, double tolerance = 0.05)
        => Check(what, Math.Abs(expected - actual) <= tolerance, $"期望 {expected:0.###}，实际 {actual:0.###}");

    public void Equal(string what, int expected, int actual)
        => Check(what, expected == actual, $"期望 {expected}，实际 {actual}");

    public void Equal(string what, string? expected, string? actual)
        => Check(what, string.Equals(expected, actual, StringComparison.Ordinal),
            $"期望「{expected}」，实际「{actual}」");

    /// <summary>期望某段代码抛异常——用来验证坏输入是被拒绝，而不是静默吞掉。</summary>
    public void Throws<T>(string what, Action action) where T : Exception
    {
        try
        {
            action();
            Check(what, false, "没有抛出异常，坏输入被放过了");
        }
        catch (T ex)
        {
            Check(what, true, ex.Message.Length > 60 ? ex.Message[..60] + "…" : ex.Message);
        }
        catch (Exception ex)
        {
            Check(what, false, $"抛的是 {ex.GetType().Name} 而不是 {typeof(T).Name}");
        }
    }

    /// <summary>期望调用安全返回（不抛）。界面里的 TryXxx 都该走这条。</summary>
    public void NoThrow(string what, Action action)
    {
        try
        {
            action();
            Check(what, true);
        }
        catch (Exception ex)
        {
            Check(what, false, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    public void Skip(string what, string why)
    {
        _skipped++;
        Console.WriteLine($"  SKIP {what}  · {why}");
    }

    public void Note(string text) => Console.WriteLine($"       {text}");

    /// <summary>打印结论。有失败时返回非 0 退出码，便于脚本串联。</summary>
    public int Report()
    {
        Console.WriteLine();
        Console.WriteLine("══════════════════════════════════════════════════════════");

        if (!HasFailure)
        {
            Console.WriteLine($"验收通过：{_passed} 项断言全部成立" +
                              (_skipped > 0 ? $"，{_skipped} 项跳过" : string.Empty));
            return 0;
        }

        Console.WriteLine($"验收未通过：{_passed} 项通过，{_failures.Count} 项失败" +
                          (_skipped > 0 ? $"，{_skipped} 项跳过" : string.Empty));
        Console.WriteLine();
        foreach (string f in _failures) Console.WriteLine($"  × {f}");
        return 1;
    }
}
