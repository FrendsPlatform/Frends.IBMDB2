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
                AddToPath(Path.Combine(baseDir, "runtimes", rid, "native"));

            var managedPath = Path.Combine(baseDir, "runtimes", rid, "lib", "net8.0", DriverAssemblyName + ".dll");
            AssemblyLoadContext.Default.Resolving += (context, name) =>
                name.Name == DriverAssemblyName && File.Exists(managedPath)
                    ? context.LoadFromAssemblyPath(managedPath)
                    : null;

            initialized = true;
        }
    }

    private static void AddToPath(string directory)
    {
        if (!Directory.Exists(directory))
            throw new DirectoryNotFoundException($"Db2 native libraries folder was not found: {directory}");

        var current = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        if (current.IndexOf(directory, StringComparison.OrdinalIgnoreCase) < 0)
            Environment.SetEnvironmentVariable("PATH", current + Path.PathSeparator + directory);
    }
}
