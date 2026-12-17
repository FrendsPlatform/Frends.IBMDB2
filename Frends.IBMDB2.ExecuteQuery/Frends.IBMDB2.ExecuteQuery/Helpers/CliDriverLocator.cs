namespace Frends.IBMDB2.ExecuteQuery.Helpers
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Runtime.InteropServices;
    using IBM.Data.Db2;

    /// <summary>
    /// The Linux Db2 driver loads libdb2.so from '[task assembly folder]/clidriver/lib'. Frends agents only deliver
    /// native assets through the runtime asset resolution, so the clidriver is linked into the expected location.
    /// </summary>
    internal static class CliDriverLocator
    {
        private const string LibraryName = "libdb2.so";
        private static readonly object Lock = new object();
        private static bool done;

        internal static void EnsureAvailable()
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Linux) || done) return;

            lock (Lock)
            {
                if (done) return;

                try
                {
                    Link();
                }
                catch (Exception)
                {
                    // The driver reports a detailed error if the library still cannot be loaded.
                }

                done = true;
            }
        }

        private static void Link()
        {
            var assembly = typeof(DB2Connection).Assembly;
            var assemblyDir = Path.GetDirectoryName(assembly.Location);
            if (string.IsNullOrEmpty(assemblyDir)) return;

            var target = Path.Combine(assemblyDir, "clidriver", "lib");
            if (File.Exists(Path.Combine(target, LibraryName))) return;

            var source = FindLibraryDirectory(assembly, assemblyDir);
            if (source == null) return;

            LinkDirectory(source, target);
        }

        private static string FindLibraryDirectory(Assembly assembly, string assemblyDir)
        {
            if (File.Exists(Path.Combine(assemblyDir, LibraryName))) return assemblyDir;

            // Lets the runtime resolve the library from the native assets of the packages, then reads where it came from.
            if (!NativeLibrary.TryLoad(LibraryName, assembly, null, out _)) return null;

            return File.ReadLines("/proc/self/maps")
                .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault())
                .Where(path => path != null && Path.GetFileName(path) == LibraryName)
                .Select(Path.GetDirectoryName)
                .FirstOrDefault();
        }

        private static void LinkDirectory(string source, string target)
        {
            Directory.CreateDirectory(target);

            foreach (var file in Directory.GetFiles(source))
            {
                var link = Path.Combine(target, Path.GetFileName(file));
                if (!File.Exists(link)) File.CreateSymbolicLink(link, file);
            }

            foreach (var directory in Directory.GetDirectories(source))
            {
                if (Path.GetFileName(directory) == "clidriver") continue;
                LinkDirectory(directory, Path.Combine(target, Path.GetFileName(directory)));
            }
        }
    }
}
