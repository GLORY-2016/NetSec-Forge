using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace NetSecSetup
{
    internal static class Portable
    {
        private static string Property(string file, string key)
        {
            var line = File.ReadLines(file).FirstOrDefault(x => x.StartsWith(key + "=", StringComparison.Ordinal));
            return line == null ? "" : line.Substring(key.Length + 1).Trim().Trim('"');
        }

        internal static bool IsJdk25(string home)
        {
            if (String.IsNullOrWhiteSpace(home)) return false;
            string release = Path.Combine(home, "release");
            if (!File.Exists(release) || !File.Exists(Path.Combine(home, "bin", "java.exe")) ||
                !File.Exists(Path.Combine(home, "bin", "javac.exe"))) return false;
            string arch = Property(release, "OS_ARCH");
            return Regex.IsMatch(Property(release, "JAVA_VERSION"), @"^25(\.|$)") &&
                new[] { "x86_64", "amd64", "aarch64" }.Contains(arch, StringComparer.OrdinalIgnoreCase);
        }

        internal static string LocateJdk()
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            foreach (string vendor in new[] { "Eclipse Adoptium", "Java", "Microsoft", "Zulu" })
            {
                string parent = Path.Combine(root, vendor);
                if (!Directory.Exists(parent)) continue;
                foreach (string path in Directory.GetDirectories(parent).OrderByDescending(s => s))
                    if (IsJdk25(path)) return path;
            }
            string home = Environment.GetEnvironmentVariable("JAVA_HOME", EnvironmentVariableTarget.Machine);
            if (!String.IsNullOrWhiteSpace(home) && Path.IsPathRooted(home))
            {
                home = Path.GetFullPath(home);
                if (home.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase) && IsJdk25(home)) return home;
            }
            return null;
        }

        internal static void PrepareGhidra(string stage, string home)
        {
            if (!IsJdk25(home)) throw new InvalidDataException("A 64-bit JDK 25 with java.exe and javac.exe is required.");
            var launchers = Directory.GetFiles(stage, "ghidraRun.bat", SearchOption.AllDirectories);
            if (launchers.Length != 1) throw new InvalidDataException("The application launcher is missing or ambiguous.");
            string root = Path.GetDirectoryName(launchers[0]);
            string properties = Path.Combine(root, "Ghidra", "application.properties");
            if (!File.Exists(properties) || !File.Exists(Path.Combine(root, "support", "launch.bat")))
                throw new InvalidDataException("Incomplete application archive.");
            int min, max;
            string upper = Property(properties, "application.java.max");
            if (!Int32.TryParse(Property(properties, "application.java.min"), out min) || min > 25 ||
                (upper.Length > 0 && (!Int32.TryParse(upper, out max) || max < 25)))
                throw new InvalidDataException("This release requires a different Java version. The previous copy has been kept.");
            string relative = launchers[0].Substring(stage.Length).TrimStart('\\', '/');
            if (!Regex.IsMatch(relative, @"^[A-Za-z0-9_.\\/-]+$") ||
                !Regex.IsMatch(home, @"^[A-Za-z0-9 _:.()\\/-]+$"))
                throw new InvalidDataException("Unsupported path for the local launcher.");
            File.WriteAllText(Path.Combine(stage, "Start Ghidra.cmd"),
                "@echo off\r\nsetlocal DisableDelayedExpansion\r\nset \"JAVA_HOME=" + home +
                "\"\r\nset \"PATH=%JAVA_HOME%\\bin;%PATH%\"\r\n\"%~dp0" + relative + "\"\r\n", Encoding.ASCII);
        }

        // Keep validation on ordinary, fully normalized Windows paths. Apply the
        // extended prefix only for disk access so extraction is independent of
        // the system's optional long-path policy. Targets are local folders.
        internal static string DiskPath(string path)
        {
            string full = Path.GetFullPath(path);
            if (!Regex.IsMatch(full, @"^[A-Za-z]:\\")) throw new InvalidDataException("Expected a local drive.");
            return @"\\?\" + full;
        }

        private static void Unpack(string archive, string stage)
        {
            using (var zip = ZipFile.OpenRead(archive))
            {
                foreach (var entry in zip.Entries)
                {
                    string name = entry.FullName.Replace('/', '\\');
                    if (String.IsNullOrEmpty(name) || name.Contains(":") || Path.IsPathRooted(name) ||
                        name.Split('\\').Any(p => p.EndsWith(".") || p.EndsWith(" ")))
                        throw new InvalidDataException("Invalid path in archive.");
                    string full = Path.GetFullPath(Path.Combine(stage, name));
                    if (!full.StartsWith(stage + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Path outside extraction folder.");
                    string path = DiskPath(full);
                    if (name.EndsWith("\\"))
                    {
                        if (entry.Length != 0) throw new InvalidDataException("Invalid directory entry.");
                        Directory.CreateDirectory(path);
                        continue;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    entry.ExtractToFile(path, false);
                    if (new FileInfo(path).Length != entry.Length)
                        throw new InvalidDataException("Extracted length does not match archive.");
                }
            }
        }

        internal static string Extract(string archive, string target, bool ghidra, string home, Action<string> log)
        {
            string stage = target + ".new-" + Guid.NewGuid().ToString("N");
            string backup = target + ".previous-" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(stage);
            try
            {
                Unpack(archive, stage);
                if (!Directory.EnumerateFiles(DiskPath(stage), "*", SearchOption.AllDirectories).Any())
                    throw new InvalidDataException("Empty archive.");
                if (ghidra) PrepareGhidra(DiskPath(stage), home);

                bool previous = Directory.Exists(target);
                if (previous)
                {
                    if ((File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("Refusing to replace a linked folder.");
                    Directory.Move(target, backup);
                }
                try { Directory.Move(stage, target); }
                catch
                {
                    if (previous && !Directory.Exists(target)) Directory.Move(backup, target);
                    throw;
                }
                if (previous) log("Previous copy retained at " + backup);
                string result = ghidra ? Path.Combine(target, "Start Ghidra.cmd") : target;
                log(ghidra ? "Ready to launch as a normal user: " + result :
                    "Extracted for manual review. No scripts have been run: " + result);
                return result;
            }
            finally { if (Directory.Exists(stage)) Directory.Delete(DiskPath(stage), true); }
        }
    }
}
