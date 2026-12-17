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

        /// <summary>
        /// Makes sure the driver finds the clidriver. Must run before the first DB2Connection is created, because the driver resolves the location once.
        /// </summary>
        internal static void EnsureAvailable()
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Linux)) return;

            var assembly = typeof(DB2Connection).Assembly;
            var assemblyDir = Path.GetDirectoryName(assembly.Location);
            if (string.IsNullOrEmpty(assemblyDir)) return;

            var target = Path.Combine(assemblyDir, "clidriver", "lib");

            lock (Lock)
            {
                if (File.Exists(Path.Combine(target, LibraryName))) return;

                try
                {
                    var source = FindLibraryDirectory(assembly, assemblyDir)
                        ?? throw new FileNotFoundException($"{LibraryName} was not found in the loaded modules or under '{assemblyDir}'.");
                    LinkDirectory(source, target);
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException($"Could not make the Db2 clidriver available at '{target}': {ex.Message}", ex);
                }
            }
        }

        private static string FindLibraryDirectory(Assembly assembly, string assemblyDir)
        {
            var loaded = FindLoadedLibraryDirectory();
            if (loaded != null) return loaded;

            // Lets the runtime resolve the library from the native assets of the packages, then reads where it came from.
            if (NativeLibrary.TryLoad(LibraryName, assembly, null, out _))
            {
                loaded = FindLoadedLibraryDirectory();
                if (loaded != null) return loaded;
            }

            var searchDirectories = ((AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string) ?? string.Empty)
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                .Concat(new[] { assemblyDir, Path.Combine(assemblyDir, "runtimes", "linux-x64", "native") })
                .Distinct()
                .Where(Directory.Exists);

            return searchDirectories
                .SelectMany(directory => Directory.EnumerateFiles(directory, LibraryName))
                .Select(Path.GetDirectoryName)
                .FirstOrDefault();
        }

        private static string FindLoadedLibraryDirectory()
        {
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
                if (File.Exists(link)) continue;

                try
                {
                    File.CreateSymbolicLink(link, file);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    File.Copy(file, link);
                }
            }

            foreach (var directory in Directory.GetDirectories(source))
            {
                if (Path.GetFileName(directory) == "clidriver") continue;
                LinkDirectory(directory, Path.Combine(target, Path.GetFileName(directory)));
            }
        }
    }
}
