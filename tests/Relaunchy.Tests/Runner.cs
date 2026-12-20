// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Relaunchy.Tests;

/// <summary>A test. The project has no package references, so it brings the few lines a test runner needs.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class TestAttribute : Attribute;

internal sealed class CheckFailed(string message) : Exception(message);

internal static class Check
{
    public static void True(bool condition, [CallerArgumentExpression(nameof(condition))] string what = "") { if (!condition) throw new CheckFailed($"not true: {what}"); }
    public static void False(bool condition, [CallerArgumentExpression(nameof(condition))] string what = "") { if (condition) throw new CheckFailed($"not false: {what}"); }

    public static void Equal<T>(T expected, T actual, [CallerArgumentExpression(nameof(actual))] string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new CheckFailed($"{what}: expected \"{expected}\", got \"{actual}\"");
    }

    public static void Sequence<T>(IEnumerable<T> expected, IEnumerable<T> actual, [CallerArgumentExpression(nameof(actual))] string what = "") =>
        Equal(string.Join(" | ", expected), string.Join(" | ", actual), what);
}

/// <summary>A folder that is gone after the test.</summary>
internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("relaunchy-test-").FullName;
    public string File(string name, string content = "") { string file = System.IO.Path.Combine(Path, name); Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!); System.IO.File.WriteAllText(file, content); return file; }
    public void Dispose() { try { Directory.Delete(Path, true); } catch (IOException) { } }
}

internal static class Runner
{
    /// <summary>Runs all tests, or those whose name contains the argument.</summary>
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--pictures", var folder, ..])
        {
            Pictures.Draw(SkinTests.AllSkins(), folder, args.Length > 2 ? double.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture) : 1);
            return 0;
        }

        int passed = 0, failed = 0;
        var tests = Assembly.GetExecutingAssembly().GetTypes().SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            .Where(m => m.GetCustomAttribute<TestAttribute>() is not null);
        foreach (var test in tests)
        {
            string name = $"{test.DeclaringType!.Name}.{test.Name}";
            if (args.Length > 0 && !args.Any(a => name.Contains(a, StringComparison.OrdinalIgnoreCase))) continue;
            var watch = Stopwatch.StartNew();
            try { test.Invoke(null, null); passed++; Console.WriteLine($"ok    {name} ({watch.ElapsedMilliseconds} ms)"); }
            catch (TargetInvocationException e)
            {
                failed++;
                Console.WriteLine($"FAIL  {name}: {(e.InnerException is CheckFailed c ? c.Message + "\n" + c.StackTrace!.Split('\n').FirstOrDefault(l => !l.Contains("Check."))?.Trim() : e.InnerException)}");
            }
        }
        Console.WriteLine($"{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
