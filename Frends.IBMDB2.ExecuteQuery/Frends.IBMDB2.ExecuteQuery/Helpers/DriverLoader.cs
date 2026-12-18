namespace Frends.IBMDB2.ExecuteQuery.Helpers;

using System;
using System.IO;
using System.IO.Compression;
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

            string managedPath;
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                // The driver expects clidriver\bin next to IBM.Data.Db2.dll, so it is loaded from the extracted folder.
                var extracted = ExtractWindowsClidriver(baseDir);
                AddToPath(Path.Combine(extracted, "clidriver", "bin"));
                managedPath = Path.Combine(extracted, DriverAssemblyName + ".dll");
            }
            else
            {
                managedPath = Array.Find(
                    new[]
                    {
                        Path.Combine(baseDir, DriverAssemblyName + ".dll"),
                        Path.Combine(baseDir, "runtimes", rid, "native", DriverAssemblyName + ".dll"),
                    },
                    File.Exists);
            }

            AssemblyLoadContext.Default.Resolving += (context, name) =>
                name.Name == DriverAssemblyName && managedPath != null
                    ? context.LoadFromAssemblyPath(managedPath)
                    : null;

            initialized = true;
        }
    }

    // RID-specific publish flattens native assets, so the clidriver folder structure is shipped as a zip.
    private static string ExtractWindowsClidriver(string baseDir)
    {
        const string zipName = "clidriver-win-x64.zip";
        var zipPath = Array.Find(
            new[] { Path.Combine(baseDir, zipName), Path.Combine(baseDir, "runtimes", "win-x64", "native", zipName) },
            File.Exists) ?? throw new FileNotFoundException($"Db2 clidriver package {zipName} was not found in {baseDir}.");

        var info = new FileInfo(zipPath);
        var target = Path.Combine(
            Path.GetTempPath(),
            "frends-db2-clidriver",
            $"{info.Length}-{info.LastWriteTimeUtc.Ticks}");

        if (File.Exists(Path.Combine(target, "clidriver", "bin", "db2app64.dll"))) return target;

        var temp = target + "." + Guid.NewGuid().ToString("N");
        ZipFile.ExtractToDirectory(zipPath, temp);
        try
        {
            Directory.Move(temp, target);
        }
        catch (IOException)
        {
            // Another process extracted it first.
            Directory.Delete(temp, true);
        }

        return target;
    }

    private static void AddToPath(string directory)
    {
        if (!Directory.Exists(directory)) return;

        var current = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        if (current.IndexOf(directory, StringComparison.OrdinalIgnoreCase) < 0)
            Environment.SetEnvironmentVariable("PATH", current + Path.PathSeparator + directory);
    }
}
