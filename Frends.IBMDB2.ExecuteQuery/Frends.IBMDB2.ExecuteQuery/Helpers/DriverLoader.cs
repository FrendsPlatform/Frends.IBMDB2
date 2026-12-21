namespace Frends.IBMDB2.ExecuteQuery.Helpers;

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

/// <summary>
/// Makes the OS specific IBM Db2 managed driver and native clidriver available.
/// </summary>
internal static class DriverLoader
{
    private const string DriverAssemblyName = "IBM.Data.Db2";
    private const uint LoadWithAlteredSearchPath = 0x8;
    private static readonly object Lock = new();
    private static bool initialized;
    private static IntPtr linuxDb2Handle;

    internal static void Initialize()
    {
        if (initialized) return;

        lock (Lock)
        {
            if (initialized) return;

            var baseDir = Path.GetDirectoryName(typeof(DriverLoader).Assembly.Location) ?? AppContext.BaseDirectory;

            // The driver expects the clidriver folder next to IBM.Data.Db2.dll, so it is loaded from the extracted folder.
            string managedPath;
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                var extracted = PrepareClidriver(baseDir, "win-x64", Path.Combine("clidriver", "bin", "db2app64.dll"), TryLoadWindows, required: true);
                managedPath = Path.Combine(extracted, DriverAssemblyName + ".dll");
            }
            else
            {
                // Without the zip (e.g. in the test project) the driver resolves the libraries through LD_LIBRARY_PATH as before.
                var extracted = PrepareClidriver(baseDir, "linux-x64", Path.Combine("clidriver", "lib", "libdb2.so"), TryLoadLinux, required: false);
                managedPath = extracted != null
                    ? Path.Combine(extracted, DriverAssemblyName + ".dll")
                    : Array.Find(
                        new[] { Path.Combine(baseDir, DriverAssemblyName + ".dll"), Path.Combine(baseDir, "runtimes", "linux-x64", "native", DriverAssemblyName + ".dll") },
                        File.Exists);
            }

            if (managedPath != null)
            {
                // The Agent loads each Process into its own load context, which may resolve IBM.Data.Db2 to a different build
                // (e.g. the Windows one). Loading the driver into that context up front makes the runtime bind to it first.
                var taskContext = AssemblyLoadContext.GetLoadContext(typeof(DriverLoader).Assembly) ?? AssemblyLoadContext.Default;
                var driver = LoadDriver(taskContext, managedPath);
                Func<AssemblyLoadContext, AssemblyName, Assembly> resolve = (_, name) => name.Name == DriverAssemblyName ? driver : null;
                taskContext.Resolving += resolve;
                if (taskContext != AssemblyLoadContext.Default) AssemblyLoadContext.Default.Resolving += resolve;
            }

            VerifyBoundDriver();
            initialized = true;
        }
    }

    private static Assembly LoadDriver(AssemblyLoadContext context, string managedPath)
    {
        Assembly assembly;
        try
        {
            assembly = context.LoadFromAssemblyPath(managedPath);
        }
        catch (FileLoadException)
        {
            // A driver with the same name is already loaded in the context; VerifyBoundDriver checks whether it is usable.
            return null;
        }

        if (linuxDb2Handle != IntPtr.Zero)
        {
            try
            {
                // LD_LIBRARY_PATH is only read at process start, so the driver's "libdb2.so" import is pointed to the extracted library.
                NativeLibrary.SetDllImportResolver(assembly, (library, _, _) =>
                    library.StartsWith("libdb2", StringComparison.Ordinal) ? linuxDb2Handle : IntPtr.Zero);
            }
            catch (InvalidOperationException)
            {
                // A resolver is already registered for the assembly.
            }
        }

        return assembly;
    }

    // Fails early with a clear message when the Task would use an IBM.Data.Db2 built for another OS.
    private static void VerifyBoundDriver()
    {
        var taskAssembly = typeof(DriverLoader).Assembly;
        var reference = Array.Find(taskAssembly.GetReferencedAssemblies(), a => a.Name == DriverAssemblyName);
        var context = AssemblyLoadContext.GetLoadContext(taskAssembly) ?? AssemblyLoadContext.Default;
        Assembly bound;
        try
        {
            bound = context.LoadFromAssemblyName(reference ?? new AssemblyName(DriverAssemblyName));
        }
        catch (Exception)
        {
            return;
        }

        var nativeLibrary = GetNativeLibraryName(bound);
        var expected = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "db2app64.dll" : "libdb2.so";
        if (nativeLibrary == null || nativeLibrary.Equals(expected, StringComparison.OrdinalIgnoreCase)) return;

        throw new DllNotFoundException(
            $"The Task is bound to an IBM.Data.Db2 built for another OS (it uses {nativeLibrary}, this OS needs {expected}). " +
            $"Loaded from: '{bound.Location}' in load context '{context.Name}'. " +
            "Make sure no other IBM.Data.Db2.dll is provided by the Agent or other Tasks in the same Process.");
    }

    private static string GetNativeLibraryName(Assembly driver)
    {
        var type = driver.GetType("IBM.Data.Db2.UnsafeNativeMethods+DB232", false);
        return type?.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Select(m => m.GetCustomAttribute<DllImportAttribute>()?.Value)
            .FirstOrDefault(v => v != null);
    }

    // Some hosts block loading libraries from Temp folders, so locations next to the Task and the Agent are tried first,
    // and the first location where the driver really loads is used.
    private static string PrepareClidriver(string baseDir, string rid, string marker, Func<string, string, string> tryLoad, bool required)
    {
        var zipName = $"clidriver-{rid}.zip";
        var zipPath = Array.Find(
            new[] { Path.Combine(baseDir, zipName), Path.Combine(baseDir, "runtimes", rid, "native", zipName) },
            File.Exists);
        if (zipPath == null)
        {
            if (!required) return null;
            throw new FileNotFoundException($"Db2 clidriver package {zipName} was not found in {baseDir}.");
        }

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
        report.AppendLine($"Unable to load the IBM Db2 clidriver ({rid}). Agent user: {Environment.UserDomainName}\\{Environment.UserName}.");
        foreach (var root in roots.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var target = Path.Combine(root, version);
            try
            {
                Extract(zipPath, target, marker);
                var failure = tryLoad(zipPath, target);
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

    // libdb2.so loads its XML helper libraries by name at runtime, so they are loaded from the extracted folder first.
    private static string TryLoadLinux(string zipPath, string extracted)
    {
        var libDir = Path.Combine(extracted, "clidriver", "lib");
        var report = new System.Text.StringBuilder();
        foreach (var name in new[] { "libDB2xml4c.so.58", "libdb2clixml4c.so", "libdb2.so" })
        {
            try
            {
                var handle = NativeLibrary.Load(Path.Combine(libDir, name));
                if (name == "libdb2.so") linuxDb2Handle = handle;
            }
            catch (Exception ex)
            {
                report.AppendLine($"Cannot load {name}: {ex.Message}");
            }
        }

        if (linuxDb2Handle != IntPtr.Zero) return null;

        report.AppendLine("libdb2.so requires the system libraries libxml2.so.2 and libpam.so.0 (packages libxml2 and libpam0g/pam). Install them on the Agent host, e.g. with linux_install_db2_deps.sh.");
        return report.ToString();
    }

    private static string TryLoadWindows(string zipPath, string extracted)
    {
        var binDir = Path.Combine(extracted, "clidriver", "bin");
        AddToPath(binDir);
        return TryLoadWindowsClidriver(zipPath, extracted, binDir);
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
