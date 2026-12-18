using System.Diagnostics;

namespace SimpleDiskAnalyzer.Tests;

public static class Assert
{
    public static void True(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception($"Assertion failed: {message}");
        }
    }

    public static void False(bool condition, string message)
    {
        if (condition)
        {
            throw new Exception($"Assertion failed (expected false): {message}");
        }
    }

    public static void Equal<T>(T expected, T actual, string message = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new Exception($"Assertion failed: {message} Expected <{expected}>, Actual <{actual}>.");
        }
    }

    public static void Throws<TException>(Action action, string message = "") where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }
        throw new Exception($"Expected exception {typeof(TException).Name} was not thrown. {message}");
    }

    public static async Task ThrowsAsync<TException>(Func<Task> action, string message = "") where TException : Exception
    {
        try
        {
            await action();
        }
        catch (TException)
        {
            return;
        }
        throw new Exception($"Expected async exception {typeof(TException).Name} was not thrown. {message}");
    }
}

public static class TestRunner
{
    private static readonly List<(string Name, Func<Task> Body)> Cases = [];

    public static void Test(string name, Action body)
        => Cases.Add((name, () => { body(); return Task.CompletedTask; }));

    public static void TestAsync(string name, Func<Task> body)
        => Cases.Add((name, body));

    public static async Task<int> RunAllAsync()
    {
        int passed = 0;
        int failed = 0;
        var sw = Stopwatch.StartNew();

        foreach (var (name, body) in Cases)
        {
            try
            {
                await body();
                passed++;
                Console.WriteLine($"[PASS] {name}");
            }
            catch (Exception ex)
            {
                failed++;
                Console.Error.WriteLine($"[FAIL] {name}: {ex.Message}");
            }
        }

        sw.Stop();
        Console.WriteLine($"Summary: {passed} passed, {failed} failed in {sw.ElapsedMilliseconds} ms.");
        return failed == 0 ? 0 : 1;
    }
}
