namespace VehicleQueue.Tests;

/// <summary>
/// Tiny test runner with no NuGet packages, so it builds and runs offline.
/// Run it with: dotnet run --project tests/VehicleQueue.Tests
/// It exits with code 1 if any test fails.
/// </summary>
public static class Harness
{
    public static int Passed, Failed;
    public static string Group = "";

    public static void Section(string name) { Group = name; Console.WriteLine($"\n[{name}]"); }

    public static void Test(string name, Action body)
    {
        try
        {
            body();
            Passed++;
            Console.WriteLine($"  PASS  {name}");
        }
        catch (Exception ex)
        {
            Failed++;
            Console.WriteLine($"  FAIL  {name}\n        {ex.GetType().Name}: {ex.Message}");
        }
    }

    public static void True(bool condition, string message = "condition was false")
    {
        if (!condition) throw new Exception(message);
    }

    public static void Eq<T>(T expected, T actual, string what = "value")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"{what}: expected {expected} but got {actual}");
    }

    public static void SeqEq(int[] expected, int[] actual, string what = "array")
    {
        if (expected.Length != actual.Length)
            throw new Exception($"{what}: expected length {expected.Length} but got {actual.Length} ({Show(actual)})");
        for (int i = 0; i < expected.Length; i++)
            if (expected[i] != actual[i]) throw new Exception($"{what}: expected {Show(expected)} but got {Show(actual)}");
    }

    public static string Show(int[] a) => "[" + string.Join(",", a) + "]";

    public static void Throws<TEx>(Action body, string what = "call") where TEx : Exception
    {
        try { body(); }
        catch (TEx) { return; }
        catch (Exception ex) { throw new Exception($"{what}: expected {typeof(TEx).Name} but got {ex.GetType().Name}"); }
        throw new Exception($"{what}: expected {typeof(TEx).Name} but nothing was thrown");
    }
}
