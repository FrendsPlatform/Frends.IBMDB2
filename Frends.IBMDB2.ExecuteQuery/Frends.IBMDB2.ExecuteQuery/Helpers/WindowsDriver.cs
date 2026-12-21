namespace Frends.IBMDB2.ExecuteQuery.Helpers;

using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;

/// <summary>
/// Windows only handling of an IBM Db2 clidriver that is already loaded in the Agent process.
/// Windows binds DLL imports by name to modules already loaded in the process, so a different clidriver version
/// loaded earlier (e.g. by another Task or a manually installed driver) cannot be used side by side with this one.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Windows only; the tests run on Linux.")]
internal static class WindowsDriver
{
    internal static string DescribeConflicts(string[] binDirs)
    {
        try
        {
            var ourBin = binDirs.FirstOrDefault(Directory.Exists);
            if (ourBin == null) return string.Empty;

            var names = Directory.GetFiles(ourBin, "*.dll").Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var conflicts = Process.GetCurrentProcess().Modules.Cast<ProcessModule>()
                .Where(m => names.Contains(m.ModuleName) && !binDirs.Any(d => string.Equals(Path.GetDirectoryName(m.FileName), d, StringComparison.OrdinalIgnoreCase)))
                .Select(m => $"    {m.FileName} ({m.FileVersionInfo.FileVersion})")
                .ToList();
            if (conflicts.Count == 0) return string.Empty;

            return "Another IBM Db2 clidriver is already loaded in the Agent process, and only one clidriver version can be loaded per process:" + Environment.NewLine +
                string.Join(Environment.NewLine, conflicts) + Environment.NewLine +
                $"It can be reused only if {DriverLoader.DriverAssemblyName}.dll version {GetReferencedDriverVersion()} or newer is located next to its clidriver folder. " +
                "Otherwise make sure all Processes on this Agent use the same version of this Task and no other Db2 driver, then restart the Agent.";
        }
        catch (Exception ex)
        {
            return $"Unable to list loaded modules: {ex.Message}";
        }
    }

    // Returns the managed driver matching a clidriver that is already loaded in the process (IBM's layout is
    // <dir>\IBM.Data.Db2.dll with <dir>\clidriver\bin\db2app64.dll), or null if there is no compatible one.
    internal static string FindLoadedDriver()
    {
        try
        {
            var native = Process.GetCurrentProcess().Modules.Cast<ProcessModule>()
                .FirstOrDefault(m => m.ModuleName.Equals("db2app64.dll", StringComparison.OrdinalIgnoreCase));
            if (native == null) return null;

            var managedPath = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(native.FileName)!, "..", "..", DriverLoader.DriverAssemblyName + ".dll"));
            return File.Exists(managedPath) && AssemblyName.GetAssemblyName(managedPath).Version >= GetReferencedDriverVersion() ? managedPath : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static Version GetReferencedDriverVersion()
    {
        return typeof(WindowsDriver).Assembly.GetReferencedAssemblies().First(a => a.Name == DriverLoader.DriverAssemblyName).Version;
    }
}
