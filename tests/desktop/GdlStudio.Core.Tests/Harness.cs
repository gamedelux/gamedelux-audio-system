using System.Reflection;

namespace GdlStudio.Core.Tests;

[AttributeUsage(AttributeTargets.Method)]
public sealed class TestAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

public sealed class AssertionException(string message) : Exception(message);

public static class Assert
{
    public static void False(bool condition, string? message = null) => True(!condition, message);

    public static void True(bool condition, string? what = null)
    {
        if (!condition) throw new AssertionException(what ?? "Bedingung nicht erfüllt");
    }

    public static void Equal<T>(T expected, T actual, string? what = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new AssertionException($"{what ?? "Wert"}: erwartet {expected}, erhalten {actual}");
    }

    public static void Near(double expected, double actual, double eps, string? what = null)
    {
        if (!(Math.Abs(expected - actual) <= eps))
            throw new AssertionException($"{what ?? "Wert"}: erwartet {expected}±{eps}, erhalten {actual}");
    }
}

public static class Program
{
    public static int Main()
    {
        int run = 0, failed = 0;
        var methods = typeof(Program).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Select(m => (Method: m, Attr: m.GetCustomAttribute<TestAttribute>()))
            .Where(x => x.Attr is not null);
        foreach (var (method, attr) in methods)
        {
            run++;
            try
            {
                method.Invoke(null, null);
                Console.WriteLine($"[ OK ] {attr!.Name}");
            }
            catch (TargetInvocationException ex)
            {
                failed++;
                Console.WriteLine($"[FAIL] {attr!.Name}\n    {ex.InnerException?.Message}");
            }
        }
        Console.WriteLine($"\n{run} Tests ausgeführt, {failed} Fehlschläge");
        return failed == 0 ? 0 : 1;
    }
}
