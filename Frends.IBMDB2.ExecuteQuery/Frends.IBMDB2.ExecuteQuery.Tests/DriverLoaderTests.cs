namespace Frends.IBMDB2.ExecuteQuery.Tests
{
    using System;
    using System.IO;
    using System.IO.Compression;
    using Frends.IBMDB2.ExecuteQuery.Helpers;
    using NUnit.Framework;

    [TestFixture]
    [Platform("Linux")]
    internal class DriverLoaderTests
    {
        private const string ZipName = "clidriver-linux-x64.zip";
        private string baseDir;

        // The other tests use the driver from the test output. Loading the extracted driver keeps that driver and points its
        // libdb2.so to the extracted copy (as on an Agent), so the extracted folders stay in the test output until it is cleaned.
        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            Assert.That(typeof(IBM.Data.Db2.DB2Connection).Assembly.Location, Does.StartWith(AppContext.BaseDirectory));
        }

        [SetUp]
        public void SetUp()
        {
            baseDir = Path.Combine(AppContext.BaseDirectory, "DriverLoaderTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(baseDir);
        }

        [Test]
        public void Load_ExtractsZipOnceAndLoadsDriver()
        {
            CreateDriverZip(Path.Combine(baseDir, ZipName), true);

            DriverLoader.Load(baseDir);
            DriverLoader.Load(baseDir);

            var extracted = Directory.GetDirectories(Path.Combine(baseDir, "db2-clidriver"));
            Assert.That(extracted, Has.Length.EqualTo(1));
            Assert.That(File.Exists(Path.Combine(extracted[0], "clidriver", "lib", "libdb2.so")), Is.True);
            Assert.That(File.Exists(Path.Combine(extracted[0], "IBM.Data.Db2.dll")), Is.True);
        }

        [Test]
        public void Load_FindsZipInRuntimesFolder()
        {
            var nativeDir = Path.Combine(baseDir, "runtimes", "linux-x64", "native");
            Directory.CreateDirectory(nativeDir);
            CreateDriverZip(Path.Combine(nativeDir, ZipName), true);

            DriverLoader.Load(baseDir);

            Assert.That(Directory.GetDirectories(Path.Combine(baseDir, "db2-clidriver")), Has.Length.EqualTo(1));
        }

        [Test]
        public void Load_WithoutZip_DoesNothing()
        {
            Assert.DoesNotThrow(() => DriverLoader.Load(baseDir));
            Assert.That(Directory.Exists(Path.Combine(baseDir, "db2-clidriver")), Is.False);
        }

        [Test]
        public void Load_ZipWithoutNativeLibraries_ThrowsWithHint()
        {
            var zipPath = Path.Combine(baseDir, ZipName);
            CreateDriverZip(zipPath, false);
            var info = new FileInfo(zipPath);
            var tempTarget = Path.Combine(Path.GetTempPath(), "frends-db2-clidriver", $"{info.Length}-{info.LastWriteTimeUtc.Ticks}");

            try
            {
                var ex = Assert.Throws<DllNotFoundException>(() => DriverLoader.Load(baseDir));
                Assert.That(ex.Message, Does.Contain("Unable to load the IBM Db2 clidriver (linux-x64)"));
                Assert.That(ex.Message, Does.Contain(tempTarget));
                Assert.That(ex.Message, Does.Contain("libxml2.so.2"));
            }
            finally
            {
                if (Directory.Exists(tempTarget)) Directory.Delete(tempTarget, true);
            }
        }

        private static void CopyDirectory(string source, string target)
        {
            Directory.CreateDirectory(target);
            foreach (var file in Directory.GetFiles(source))
                File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
            foreach (var dir in Directory.GetDirectories(source))
                CopyDirectory(dir, Path.Combine(target, Path.GetFileName(dir)));
        }

        // The test output contains the Linux clidriver and IBM.Data.Db2.dll in the same layout as the shipped zip.
        private void CreateDriverZip(string zipPath, bool includeClidriver)
        {
            var staging = Path.Combine(baseDir, "staging");
            Directory.CreateDirectory(staging);
            File.Copy(Path.Combine(AppContext.BaseDirectory, "IBM.Data.Db2.dll"), Path.Combine(staging, "IBM.Data.Db2.dll"));
            if (includeClidriver)
                CopyDirectory(Path.Combine(AppContext.BaseDirectory, "clidriver"), Path.Combine(staging, "clidriver"));

            ZipFile.CreateFromDirectory(staging, zipPath);
            Directory.Delete(staging, true);
        }
    }
}
