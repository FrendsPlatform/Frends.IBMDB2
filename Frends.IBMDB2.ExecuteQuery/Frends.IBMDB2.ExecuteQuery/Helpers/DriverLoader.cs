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
                var extracted = PrepareWindowsClidriver(baseDir);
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

    // Some hosts block loading DLLs from user Temp folders, so locations next to the Task and the Agent are tried first,
    // and the first location where the driver really loads is used.
    private static string PrepareWindowsClidriver(string baseDir)
    {
        const string zipName = "clidriver-win-x64.zip";
        var zipPath = Array.Find(
            new[] { Path.Combine(baseDir, zipName), Path.Combine(baseDir, "runtimes", "win-x64", "native", zipName) },
            File.Exists) ?? throw new FileNotFoundException($"Db2 clidriver package {zipName} was not found in {baseDir}.");

        var info = new FileInfo(zipPath);
        var version = $"{info.Length}-{info.LastWriteTimeUtc.Ticks}";
        var roots = new[]
        {
            Path.Combine(baseDir, "db2-clidriver"),
            Path.Combine(AppContext.BaseDirectory, "db2-clidriver"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "frends-db2-clidriver"),
            Path.Combine(Path.GetTempPath(), "frends-db2-clidriver"),
        };

        var report = new System.Text.StringBuilder();
        report.AppendLine($"Unable to load the IBM Db2 clidriver (db2app64.dll). Agent user: {Environment.UserDomainName}\\{Environment.UserName}.");
        foreach (var root in roots)
        {
            var target = Path.Combine(root, version);
            try
            {
                Extract(zipPath, target);
                var binDir = Path.Combine(target, "clidriver", "bin");
                AddToPath(binDir);
                var failure = TryLoadWindowsClidriver(zipPath, target, binDir);
                if (failure == null) return target;
                report.AppendLine($"--- {target}").Append(failure);
            }
            catch (Exception ex)
            {
                report.AppendLine($"--- {target}").AppendLine($"Not usable: {ex.GetType().Name}: {ex.Message}");
            }
        }

        throw new DllNotFoundException(report.ToString());
    }

    private static void Extract(string zipPath, string target)
    {
        if (File.Exists(Path.Combine(target, "clidriver", "bin", "db2app64.dll"))) return;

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

    // Returns null when the driver loads, otherwise a detailed report (missing/removed files, failing DLLs and Win32 errors).
    private static string TryLoadWindowsClidriver(string zipPath, string extracted, string binDir)
    {
        var dbApp = Path.Combine(binDir, "db2app64.dll");
        var handle = IntPtr.Zero;
        var lastFailures = string.Empty;

        // Freshly extracted files may be briefly locked or scanned by security software, so retry before failing.
        for (var attempt = 0; attempt < 5 && handle == IntPtr.Zero; attempt++)
        {
            if (attempt > 0) System.Threading.Thread.Sleep(1000);
            lastFailures = PreloadDependencies(binDir);
            handle = LoadLibraryEx(dbApp, IntPtr.Zero, LoadWithAlteredSearchPath);
        }

        if (handle != IntPtr.Zero) return null;

        var error = Marshal.GetLastWin32Error();
        var report = new System.Text.StringBuilder();
        report.AppendLine($"Win32 error {error}: {new System.ComponentModel.Win32Exception(error).Message}");
        report.AppendLine($"Failures during the last preload attempt: {(lastFailures.Length == 0 ? "none" : lastFailures)}");
        AppendImportReport(report, dbApp, binDir);

        using (var zip = ZipFile.OpenRead(zipPath))
        {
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

        return report.ToString();
    }
    // Some environments fail to resolve the clidriver's inter-DLL dependencies by search path, so load them explicitly.
    // DLLs are retried until no more progress, which yields a valid dependency order.
    private static string PreloadDependencies(string binDir)
    {
        if (!Directory.Exists(binDir)) return string.Empty;

        var pending = new System.Collections.Generic.List<string>(Directory.GetFiles(binDir, "*.dll"));
        pending.RemoveAll(p => Path.GetFileName(p).Equals("db2app64.dll", StringComparison.OrdinalIgnoreCase));
        var errors = new System.Collections.Generic.Dictionary<string, int>();
        bool progress;
        do
        {
            progress = false;
            foreach (var dll in pending.ToArray())
            {
                if (LoadLibraryEx(dll, IntPtr.Zero, LoadWithAlteredSearchPath) == IntPtr.Zero)
                {
                    errors[dll] = Marshal.GetLastWin32Error();
                    continue;
                }

                pending.Remove(dll);
                progress = true;
            }
        }
        while (progress && pending.Count > 0);

        return string.Join("; ", pending.ConvertAll(p => $"{Path.GetFileName(p)} (error {errors[p]})"));
    }

    // Lists the DLLs imported by db2app64.dll and whether each one can be found.
    private static void AppendImportReport(System.Text.StringBuilder report, string dll, string binDir)
    {
        try
        {
            var system = Environment.SystemDirectory;
            foreach (var import in ReadImports(dll))
            {
                var inBin = File.Exists(Path.Combine(binDir, import));
                var inSystem = File.Exists(Path.Combine(system, import));
                var loaded = GetModuleHandle(import) != IntPtr.Zero;
                if (!inBin && !inSystem && !loaded && !import.StartsWith("api-ms-win-", StringComparison.OrdinalIgnoreCase))
                    report.AppendLine($"Import NOT FOUND: {import}");
            }
        }
        catch (Exception ex)
        {
            report.AppendLine($"Import analysis failed: {ex.Message}");
        }
    }

    private static System.Collections.Generic.List<string> ReadImports(string path)
    {
        var data = File.ReadAllBytes(path);
        var pe = BitConverter.ToInt32(data, 0x3C);
        var sections = BitConverter.ToUInt16(data, pe + 6);
        var optionalSize = BitConverter.ToUInt16(data, pe + 20);
        var optional = pe + 24;
        var importRva = BitConverter.ToUInt32(data, optional + 120);
        var sectionTable = optional + optionalSize;

        int ToOffset(uint rva)
        {
            for (var i = 0; i < sections; i++)
            {
                var s = sectionTable + (i * 40);
                var va = BitConverter.ToUInt32(data, s + 12);
                var size = Math.Max(BitConverter.ToUInt32(data, s + 8), BitConverter.ToUInt32(data, s + 16));
                if (rva >= va && rva < va + size) return (int)(rva - va + BitConverter.ToUInt32(data, s + 20));
            }

            return -1;
        }

        var result = new System.Collections.Generic.List<string>();
        var offset = ToOffset(importRva);
        while (offset >= 0 && BitConverter.ToUInt32(data, offset + 12) != 0)
        {
            var nameOffset = ToOffset(BitConverter.ToUInt32(data, offset + 12));
            var end = nameOffset;
            while (data[end] != 0) end++;
            result.Add(System.Text.Encoding.ASCII.GetString(data, nameOffset, end - nameOffset));
            offset += 20;
        }

        return result;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string moduleName);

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
