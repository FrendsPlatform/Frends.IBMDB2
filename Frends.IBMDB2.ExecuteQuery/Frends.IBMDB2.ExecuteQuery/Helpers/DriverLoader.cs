namespace Frends.IBMDB2.ExecuteQuery.Helpers;

using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

/// <summary>
/// Makes the OS specific IBM Db2 managed driver and native clidriver available.
/// </summary>
internal static class DriverLoader
{
    private const string DriverAssemblyName = "IBM.Data.Db2";
    private static readonly object Lock = new();
    private static bool initialized;

    internal static void Initialize()
    {
        if (initialized) return;

        lock (Lock)
        {
            if (initialized) return;

            var baseDir = Path.GetDirectoryName(typeof(DriverLoader).Assembly.Location) ?? AppContext.BaseDirectory;
            var rid = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "win-x64" : "linux-x64";

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                AddToPath(baseDir);
                AddToPath(Path.Combine(baseDir, "runtimes", rid, "native"));
            }

            // A RID-specific publish flattens native assets to the root; otherwise they stay under runtimes/<rid>/native.
            var candidates = new[]
            {
                Path.Combine(baseDir, DriverAssemblyName + ".dll"),
                Path.Combine(baseDir, "runtimes", rid, "native", DriverAssemblyName + ".dll"),
            };
            var managedPath = Array.Find(candidates, File.Exists);
            AssemblyLoadContext.Default.Resolving += (context, name) =>
                name.Name == DriverAssemblyName && managedPath != null
                    ? context.LoadFromAssemblyPath(managedPath)
                    : null;

            initialized = true;
        }
    }

    private static void AddToPath(string directory)
    {
        if (!Directory.Exists(directory)) return;

        var current = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        if (current.IndexOf(directory, StringComparison.OrdinalIgnoreCase) < 0)
            Environment.SetEnvironmentVariable("PATH", current + Path.PathSeparator + directory);
    }
}
