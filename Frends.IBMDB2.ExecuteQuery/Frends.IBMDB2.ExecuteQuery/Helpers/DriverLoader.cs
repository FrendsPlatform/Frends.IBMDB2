namespace Frends.IBMDB2.ExecuteQuery.Helpers;

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text;

/// <summary>
/// Makes the OS specific IBM Db2 managed driver and native clidriver available.
/// </summary>
internal static class DriverLoader
{
    internal const string DriverAssemblyName = "IBM.Data.Db2";
    private static readonly object Lock = new();
    private static readonly string[] LinuxLibraries = ["libDB2xml4c.so.58", "libdb2clixml4c.so", "libdb2.so"];
    private static bool initialized;

    internal static void Initialize()
    {
        if (initialized) return;

        lock (Lock)
        {
            if (initialized) return;

            Load(Path.GetDirectoryName(typeof(DriverLoader).Assembly.Location) ?? AppContext.BaseDirectory);
            initialized = true;
        }
    }

    // Without the clidriver zip in baseDir (e.g. in the test project) the driver is resolved by the runtime as usual.
    internal static void Load(string baseDir)
    {
        var isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        var rid = isWindows ? "win-x64" : "linux-x64";

        // Native libraries in load order. On Linux, libdb2.so opens its XML libraries by name at runtime, so they are loaded first.
        var nativeLibraries = isWindows
            ? new[] { Path.Combine("clidriver", "bin", "db2app64.dll") }
            : LinuxLibraries.Select(l => Path.Combine("clidriver", "lib", l)).ToArray();

        var zipName = $"clidriver-{rid}.zip";
        var zipPath = new[] { Path.Combine(baseDir, zipName), Path.Combine(baseDir, "runtimes", rid, "native", zipName) }.FirstOrDefault(File.Exists);
        if (zipPath == null) return;

        string managedPath;
        var db2Handle = IntPtr.Zero;
        try
        {
            var (extracted, handles) = ExtractAndLoad(zipPath, baseDir, rid, nativeLibraries);
            managedPath = Path.Combine(extracted, DriverAssemblyName + ".dll");
            if (!isWindows) db2Handle = handles[^1];
        }
        catch (DllNotFoundException) when (isWindows && WindowsDriver.FindLoadedDriver() is { } loadedDriver)
        {
            managedPath = loadedDriver;
        }

        LoadManagedDriver(managedPath, db2Handle);
    }

    // The Task folder is preferred; the temp folder is a fallback when it is not writable.
    private static (string Path, IntPtr[] Handles) ExtractAndLoad(string zipPath, string baseDir, string rid, string[] nativeLibraries)
    {
        var info = new FileInfo(zipPath);
        var version = $"{info.Length}-{info.LastWriteTimeUtc.Ticks}";
        var report = new StringBuilder($"Unable to load the IBM Db2 clidriver ({rid}).").AppendLine();
        var targets = new[] { Path.Combine(baseDir, "db2-clidriver"), Path.Combine(Path.GetTempPath(), "frends-db2-clidriver") }
            .Select(root => Path.Combine(root, version)).ToArray();

        foreach (var target in targets)
        {
            try
            {
                Extract(zipPath, target, nativeLibraries[^1]);
                return (target, nativeLibraries.Select(l => NativeLibrary.Load(Path.Combine(target, l))).ToArray());
            }
            catch (Exception ex)
            {
                report.AppendLine($"--- {target}: {ex.Message}");
            }
        }

        report.AppendLine(rid == "linux-x64"
            ? "libdb2.so requires the system libraries libxml2.so.2 and libpam.so.0. Install them on the Agent host (e.g. apt install libxml2 libpam0g)."
            : WindowsDriver.DescribeConflicts(targets.Select(t => Path.Combine(t, "clidriver", "bin")).ToArray()));

        throw new DllNotFoundException(report.ToString());
    }

    private static void Extract(string zipPath, string target, string marker)
    {
        if (File.Exists(Path.Combine(target, marker))) return;

        var temp = target + "." + Guid.NewGuid().ToString("N");
        ZipFile.ExtractToDirectory(zipPath, temp);
        try
        {
            if (Directory.Exists(target)) Directory.Delete(target, true);
            Directory.Move(temp, target);
        }
        catch (IOException)
        {
            // Another process extracted it first.
            Directory.Delete(temp, true);
        }
    }

    // The Agent loads each Process into its own load context, which may resolve IBM.Data.Db2 to a different build
    // (e.g. the Windows one). Loading the driver into that context first makes the runtime bind the Task to it.
    private static void LoadManagedDriver(string managedPath, IntPtr db2Handle)
    {
        var context = AssemblyLoadContext.GetLoadContext(typeof(DriverLoader).Assembly) ?? AssemblyLoadContext.Default;
        Assembly driver;
        try
        {
            driver = context.LoadFromAssemblyPath(managedPath);
        }
        catch (FileLoadException)
        {
            driver = context.Assemblies.FirstOrDefault(a => a.GetName().Name == DriverAssemblyName);
            if (driver == null) throw;
            var expected = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "db2app64.dll" : "libdb2.so";
            var actual = GetNativeLibraryName(driver);
            if (actual != null && !actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
            {
                throw new DllNotFoundException(
                    $"Another IBM.Data.Db2 built for a different OS (it uses {actual}, this OS needs {expected}) is already loaded from '{driver.Location}' " +
                    $"in load context '{context.Name}'. Make sure no other IBM.Data.Db2.dll is provided by the Agent or other Tasks in the same Process.");
            }

            return;
        }

        // LD_LIBRARY_PATH is only read at process start, so the driver's "libdb2.so" import is pointed to the extracted library.
        // The same driver may already have a resolver from an earlier load (e.g. another Task version), which is kept.
        if (db2Handle == IntPtr.Zero) return;
        try
        {
            NativeLibrary.SetDllImportResolver(driver, (library, _, _) => library.StartsWith("libdb2", StringComparison.Ordinal) ? db2Handle : IntPtr.Zero);
        }
        catch (InvalidOperationException)
        {
        }
    }

    private static string GetNativeLibraryName(Assembly driver)
    {
        return driver.GetType("IBM.Data.Db2.UnsafeNativeMethods+DB232", false)?
            .GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Select(m => m.GetCustomAttribute<DllImportAttribute>()?.Value)
            .FirstOrDefault(v => v != null);
    }
}
