// The test support every test project shares: no framework, no reflection.
// A test project is a console app whose Main registers tests with Test.Run
// and returns Test.Exit().

using System.Numerics;

namespace Luno.Testing;

public static class Test
{
    private static int _passed;
    private static int _failed;
    private static string? _current;
    private static readonly List<string> Failures = [];

    /// <summary>Runs a test body, printing whether it passed.</summary>
    public static void Run(string name, Action body)
    {
        _current = name;
        try
        {
            body();
            _passed++;
        }
        catch (Exception e)
        {
            _failed++;
            Failures.Add(name);
            Console.WriteLine($"FAIL {name}");
            Console.WriteLine($"     {e.GetType().Name}: {e.Message}");
            if (Environment.GetEnvironmentVariable("LUNO_TEST_TRACE") is not null)
            {
                Console.WriteLine(e.StackTrace);
            }
            _current = null;
            return;
        }
        _current = null;
        Console.WriteLine($"ok   {name}");
    }

    /// <summary>Runs a test body, printing whether it passed.</summary>
    public static void Run(string name, Action body, bool enabled)
    {
        if (!enabled)
        {
            Console.WriteLine($"skip {name}");
            return;
        }
        Run(name, body);
    }

    /// <summary>The name of the test running, for diagnostics.</summary>
    public static string? Current => _current;

    /// <summary>Prints the summary and returns the process exit code.</summary>
    public static int Exit()
    {
        Console.WriteLine();
        Console.WriteLine($"{_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    internal static void Fail(string message)
    {
        throw new TestFailureException(message);
    }

    private sealed class TestFailureException(string message) : Exception(message);
}

/// <summary>The assertions of the test support.</summary>
public static class Assert
{
    public static void True(bool condition, string message = "expected true")
    {
        if (!condition)
        {
            Test.Fail(message);
        }
    }

    public static void False(bool condition, string message = "expected false")
    {
        if (condition)
        {
            Test.Fail(message);
        }
    }

    public static void Null(object? value, string message = "expected null")
    {
        if (value is not null)
        {
            Test.Fail($"{message}: {value}");
        }
    }

    public static void NotNull(object? value, string message = "expected not null")
    {
        if (value is null)
        {
            Test.Fail(message);
        }
    }

    public static void Equal<T>(T expected, T actual, string message = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            Test.Fail($"{message}expected {expected}, got {actual}");
        }
    }

    public static void NotEqual<T>(T unexpected, T actual, string message = "")
    {
        if (EqualityComparer<T>.Default.Equals(unexpected, actual))
        {
            Test.Fail($"{message}expected anything but {unexpected}");
        }
    }

    /// <summary>Fails the test with the message.</summary>
    public static void Fail(string message) => Test.Fail(message);

    public static void Near(float expected, float actual, float tolerance = 1e-5f, string message = "")
    {
        if (MathF.Abs(expected - actual) > tolerance || float.IsNaN(actual))
        {
            Test.Fail($"{message}expected {expected} ± {tolerance}, got {actual}");
        }
    }

    public static void Near(double expected, double actual, double tolerance = 1e-9, string message = "")
    {
        if (Math.Abs(expected - actual) > tolerance || double.IsNaN(actual))
        {
            Test.Fail($"{message}expected {expected} ± {tolerance}, got {actual}");
        }
    }

    public static void Greater<T>(T a, T b, string message = "") where T : IComparisonOperators<T, T, bool>
    {
        if (!(a > b))
        {
            Test.Fail($"{message}expected {a} > {b}");
        }
    }

    public static void Less<T>(T a, T b, string message = "") where T : IComparisonOperators<T, T, bool>
    {
        if (!(a < b))
        {
            Test.Fail($"{message}expected {a} < {b}");
        }
    }

    public static void Between(float v, float min, float max, string message = "")
    {
        if (!(min <= v && v <= max))
        {
            Test.Fail($"{message}expected {v} in [{min}, {max}]");
        }
    }

    public static void EqualBytes(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual, string message = "")
    {
        if (expected.Length != actual.Length)
        {
            Test.Fail($"{message}lengths differ: {expected.Length} vs {actual.Length}");
        }
        for (int i = 0; i < expected.Length; i++)
        {
            if (expected[i] != actual[i])
            {
                Test.Fail($"{message}byte {i}: expected {expected[i]}, got {actual[i]}");
            }
        }
    }

    public static void Throws<TException>(Action body, string message = "") where TException : Exception
    {
        try
        {
            body();
        }
        catch (TException)
        {
            return;
        }
        catch (Exception e)
        {
            Test.Fail($"{message}expected {typeof(TException).Name}, got {e.GetType().Name}: {e.Message}");
        }
        Test.Fail($"{message}expected {typeof(TException).Name}, nothing was thrown");
    }
}
