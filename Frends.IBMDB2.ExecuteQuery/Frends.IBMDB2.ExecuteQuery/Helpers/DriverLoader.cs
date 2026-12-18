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
                var binDir = Path.Combine(extracted, "clidriver", "bin");
                AddToPath(binDir);
                VerifyWindowsClidriver(baseDir, extracted, binDir);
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

    // Fails early with a detailed report (missing/removed files, failing DLL and Win32 error) instead of a generic DllNotFoundException.
    private static void VerifyWindowsClidriver(string baseDir, string extracted, string binDir)
    {
        var dbApp = Path.Combine(binDir, "db2app64.dll");
        var handle = IntPtr.Zero;

        // Freshly extracted files may be briefly locked or scanned by security software, so retry before failing.
        for (var attempt = 0; attempt < 10 && handle == IntPtr.Zero; attempt++)
        {
            if (attempt > 0) System.Threading.Thread.Sleep(500);
            PreloadDependencies(binDir);
            handle = LoadLibraryEx(dbApp, IntPtr.Zero, LoadWithAlteredSearchPath);
        }

        if (handle != IntPtr.Zero) return;

        var error = Marshal.GetLastWin32Error();
        var report = new System.Text.StringBuilder();
        report.AppendLine($"Unable to load '{dbApp}' (Win32 error {error}: {new System.ComponentModel.Win32Exception(error).Message}).");
        report.AppendLine($"Agent user: {Environment.UserDomainName}\\{Environment.UserName}; extraction folder: {extracted}.");

        var zipPath = Array.Find(
            new[] { Path.Combine(baseDir, "clidriver-win-x64.zip"), Path.Combine(baseDir, "runtimes", "win-x64", "native", "clidriver-win-x64.zip") },
            File.Exists);
        if (zipPath != null)
        {
            using var zip = ZipFile.OpenRead(zipPath);
            foreach (var entry in zip.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue;
                var file = Path.Combine(extracted, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(file))
                    report.AppendLine($"MISSING (removed by antivirus or never extracted): {entry.FullName}");
                else if (new FileInfo(file).Length != entry.Length)
                    report.AppendLine($"SIZE MISMATCH (modified or truncated): {entry.FullName}");
            }
        }

        if (Directory.Exists(binDir))
        {
            foreach (var dll in Directory.GetFiles(binDir, "*.dll"))
            {
                var h = LoadLibraryEx(dll, IntPtr.Zero, LoadWithAlteredSearchPath);
                if (h != IntPtr.Zero) continue;
                var e = Marshal.GetLastWin32Error();
                report.AppendLine($"Cannot load {Path.GetFileName(dll)}: Win32 error {e} ({new System.ComponentModel.Win32Exception(e).Message})");
            }
        }

        throw new DllNotFoundException(report.ToString());
    }

    // Some environments fail to resolve the clidriver's inter-DLL dependencies by search path, so load them explicitly.
    // DLLs are retried until no more progress, which yields a valid dependency order.
    private static void PreloadDependencies(string binDir)
    {
        if (!Directory.Exists(binDir)) return;

        var pending = new System.Collections.Generic.List<string>(Directory.GetFiles(binDir, "*.dll"));
        pending.RemoveAll(p => Path.GetFileName(p).Equals("db2app64.dll", StringComparison.OrdinalIgnoreCase));
        bool progress;
        do
        {
            progress = false;
            foreach (var dll in pending.ToArray())
            {
                if (LoadLibraryEx(dll, IntPtr.Zero, LoadWithAlteredSearchPath) == IntPtr.Zero) continue;
                pending.Remove(dll);
                progress = true;
            }
        }
        while (progress && pending.Count > 0);
    }

    private const uint LoadWithAlteredSearchPath = 0x8;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryEx(string fileName, IntPtr file, uint flags);

    private static void AddToPath(string directory)
    {
        if (!Directory.Exists(directory)) return;

        var current = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        if (current.IndexOf(directory, StringComparison.OrdinalIgnoreCase) < 0)
            Environment.SetEnvironmentVariable("PATH", current + Path.PathSeparator + directory);
    }
}
