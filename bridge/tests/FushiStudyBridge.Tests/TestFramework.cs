using System.Collections;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace FushiStudyBridge.Tests;

internal sealed class AssertionException : Exception
{
    public AssertionException(string message) : base(message)
    {
    }
}

internal static class Assert
{
    public static void True(bool condition, string? message = null)
    {
        if (!condition)
        {
            throw new AssertionException(message ?? "Expected condition to be true.");
        }
    }

    public static void False(bool condition, string? message = null)
    {
        if (condition)
        {
            throw new AssertionException(message ?? "Expected condition to be false.");
        }
    }

    public static void Equal<T>(T expected, T actual, string? message = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new AssertionException($"{message ?? "Values differ"}.\n  expected: {Show(expected)}\n  actual:   {Show(actual)}");
        }
    }

    public static void NotEqual<T>(T unexpected, T actual, string? message = null)
    {
        if (EqualityComparer<T>.Default.Equals(unexpected, actual))
        {
            throw new AssertionException($"{message ?? "Values should differ"}: both are {Show(actual)}");
        }
    }

    public static void SequenceEqual<T>(IEnumerable<T> expected, IEnumerable<T> actual, string? message = null)
    {
        var expectedList = expected.ToList();
        var actualList = actual.ToList();
        if (!expectedList.SequenceEqual(actualList))
        {
            throw new AssertionException(
                $"{message ?? "Sequences differ"}.\n  expected: [{string.Join(", ", expectedList.Select(item => Show(item)))}]\n  actual:   [{string.Join(", ", actualList.Select(item => Show(item)))}]");
        }
    }

    public static void Contains(string expectedSubstring, string? actual, string? message = null)
    {
        if (actual == null || !actual.Contains(expectedSubstring, StringComparison.Ordinal))
        {
            throw new AssertionException($"{message ?? "Missing substring"}.\n  expected substring: {Show(expectedSubstring)}\n  actual: {Show(actual)}");
        }
    }

    public static void DoesNotContain(string unexpectedSubstring, string? actual, string? message = null)
    {
        if (actual != null && actual.Contains(unexpectedSubstring, StringComparison.Ordinal))
        {
            throw new AssertionException($"{message ?? "Unexpected substring found"}: {Show(unexpectedSubstring)}\n  in: {Show(actual)}");
        }
    }

    public static void StartsWith(string expectedPrefix, string? actual, string? message = null)
    {
        if (actual == null || !actual.StartsWith(expectedPrefix, StringComparison.Ordinal))
        {
            throw new AssertionException($"{message ?? "Missing prefix"}.\n  expected prefix: {Show(expectedPrefix)}\n  actual: {Show(actual)}");
        }
    }

    public static void EndsWith(string expectedSuffix, string? actual, string? message = null)
    {
        if (actual == null || !actual.EndsWith(expectedSuffix, StringComparison.Ordinal))
        {
            throw new AssertionException($"{message ?? "Missing suffix"}.\n  expected suffix: {Show(expectedSuffix)}\n  actual: {Show(actual)}");
        }
    }

    public static void Matches(string pattern, string? actual, string? message = null)
    {
        if (actual == null || !Regex.IsMatch(actual, pattern))
        {
            throw new AssertionException($"{message ?? "Pattern did not match"}.\n  pattern: {pattern}\n  actual:  {Show(actual)}");
        }
    }

    public static void Null(object? value, string? message = null)
    {
        if (value != null)
        {
            throw new AssertionException($"{message ?? "Expected null"}: {Show(value)}");
        }
    }

    public static T NotNull<T>(T? value, string? message = null) where T : class
    {
        if (value == null)
        {
            throw new AssertionException(message ?? "Expected non-null value.");
        }

        return value;
    }

    public static void Empty<T>(IEnumerable<T> collection, string? message = null)
    {
        var list = collection.ToList();
        if (list.Count != 0)
        {
            throw new AssertionException($"{message ?? "Expected empty collection"}: [{string.Join(", ", list.Select(item => Show(item)))}]");
        }
    }

    public static void NotEmpty<T>(IEnumerable<T> collection, string? message = null)
    {
        if (!collection.Any())
        {
            throw new AssertionException(message ?? "Expected non-empty collection.");
        }
    }

    public static void Count<T>(int expected, IEnumerable<T> collection, string? message = null)
    {
        var actual = collection.Count();
        if (actual != expected)
        {
            throw new AssertionException($"{message ?? "Unexpected count"}: expected {expected}, actual {actual}");
        }
    }

    public static void InRange(int actual, int min, int max, string? message = null)
    {
        if (actual < min || actual > max)
        {
            throw new AssertionException($"{message ?? "Value out of range"}: {actual} not in [{min}, {max}]");
        }
    }

    public static TException Throws<TException>(Action action, string? message = null) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException ex)
        {
            return ex;
        }
        catch (Exception ex)
        {
            throw new AssertionException($"{message ?? "Wrong exception type"}: expected {typeof(TException).Name}, got {ex.GetType().Name}: {ex.Message}");
        }

        throw new AssertionException(message ?? $"Expected {typeof(TException).Name} but no exception was thrown.");
    }

    public static async Task<TException> ThrowsAsync<TException>(Func<Task> action, string? message = null) where TException : Exception
    {
        try
        {
            await action();
        }
        catch (TException ex)
        {
            return ex;
        }
        catch (Exception ex)
        {
            throw new AssertionException($"{message ?? "Wrong exception type"}: expected {typeof(TException).Name}, got {ex.GetType().Name}: {ex.Message}");
        }

        throw new AssertionException(message ?? $"Expected {typeof(TException).Name} but no exception was thrown.");
    }

    private static string Show(object? value)
    {
        if (value == null)
        {
            return "<null>";
        }

        if (value is string s)
        {
            s = s.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
            return "\"" + (s.Length <= 700 ? s : s.Substring(0, 700) + "…") + "\"";
        }

        if (value is IEnumerable enumerable and not string)
        {
            var items = new List<string>();
            foreach (var item in enumerable)
            {
                items.Add(Show(item));
                if (items.Count >= 30)
                {
                    items.Add("…");
                    break;
                }
            }

            return "[" + string.Join(", ", items) + "]";
        }

        return value.ToString() ?? "<null>";
    }
}

internal sealed record TestCase(string Name, Func<Task> Run, bool Live = false);

internal static class TestRunner
{
    public static async Task<int> RunAsync(IReadOnlyList<TestCase> tests, string[] args)
    {
        var live = args.Contains("--live") || Environment.GetEnvironmentVariable("FUSHI_STUDY_BRIDGE_LIVE_TEST") == "1";
        string? filter = null;
        foreach (var arg in args)
        {
            if (arg.StartsWith("--filter=", StringComparison.Ordinal))
            {
                filter = arg.Substring("--filter=".Length);
            }
            else if (!arg.StartsWith("--", StringComparison.Ordinal) && filter == null)
            {
                filter = arg;
            }
        }

        var selected = tests.Where(t => filter == null || t.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
        Console.WriteLine($"Fushi Study Bridge tests — selected {selected.Count}, live tests {(live ? "ON" : "off (use --live)")}");
        Console.WriteLine();

        int passed = 0, failed = 0, skipped = 0;
        var failures = new List<(string Name, Exception Error)>();

        foreach (var test in selected)
        {
            if (test.Live && !live)
            {
                skipped++;
                Console.WriteLine($"SKIP  {test.Name}");
                continue;
            }

            var stopwatch = Stopwatch.StartNew();
            try
            {
                await test.Run();
                passed++;
                Console.WriteLine($"PASS  {test.Name} ({stopwatch.ElapsedMilliseconds} ms)");
            }
            catch (Exception ex)
            {
                failed++;
                failures.Add((test.Name, ex));
                Console.WriteLine($"FAIL  {test.Name} ({stopwatch.ElapsedMilliseconds} ms)");
                Console.WriteLine("      " + ex.GetType().Name + ": " + (ex.Message ?? "").Replace("\n", "\n      "));
                if (ex is not AssertionException && ex.StackTrace != null)
                {
                    var firstFrames = ex.StackTrace.Split('\n').Where(l => l.Contains("FushiStudyBridge")).Take(4);
                    foreach (var frame in firstFrames)
                    {
                        Console.WriteLine("      " + frame.Trim());
                    }
                }
            }
        }

        Console.WriteLine();
        Console.WriteLine($"RESULT: {passed} passed, {failed} failed, {skipped} skipped (total selected {selected.Count})");
        if (failures.Count > 0)
        {
            Console.WriteLine("Failed:");
            foreach (var (name, error) in failures)
            {
                Console.WriteLine($"  - {name}: {error.GetType().Name}: {error.Message.Split('\n')[0]}");
            }

            return 1;
        }

        return 0;
    }
}
