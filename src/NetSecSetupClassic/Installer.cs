using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NetSecSetup
{
    internal sealed class Installer
    {
        internal sealed class Result
        {
            internal int Code;
            internal string Output;
        }
        private readonly Action<string> log;
        private readonly Action<PackageEntry, int> progress;
        private readonly bool interactive;
        private readonly string system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        private readonly string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        internal Func<string, string, Result> Run;
        internal Action<int> Delay = Thread.Sleep;
        internal Func<string> FindJava = Portable.LocateJdk;

        internal Installer(Action<string> write, Action<PackageEntry, int> show, bool allowInteraction)
        {
            log = write;
            progress = show;
            interactive = allowInteraction;
            Run = Execute;
        }

        private Result Execute(string executable, string args)
        {
            if (executable == WingetPath() && !File.Exists(executable))
                throw new FileNotFoundException("Install or update App Installer in Microsoft Store and enable the WinGet app execution alias.");
            bool wsl = executable.EndsWith("wsl.exe", StringComparison.OrdinalIgnoreCase);
            var info = new ProcessStartInfo(executable, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = wsl ? Encoding.Unicode : Encoding.UTF8,
                StandardErrorEncoding = wsl ? Encoding.Unicode : Encoding.UTF8
            };
            using (var p = Process.Start(info))
            {
                // Drain both pipes simultaneously, including in headless mode.
                var stdout = p.StandardOutput.ReadToEndAsync();
                var stderr = p.StandardError.ReadToEndAsync();
                p.WaitForExit();
                Task.WaitAll(stdout, stderr);
                return new Result { Code = p.ExitCode, Output = (stdout.Result + "\n" + stderr.Result).Trim() };
            }
        }

        internal static bool Restart(int code)
        {
            return code == 3010 || code == 1641 || code == unchecked((int)0x8A150109) ||
                   code == unchecked((int)0x8A15010B);
        }

        private Outcome Failure(int code)
        {
            log("Installer exit code " + code + " (0x" + code.ToString("X8") + ").");
            if (code == unchecked((int)0x8A15010A)) log("Restart Windows before retrying this installation.");
            return Outcome.Failed;
        }

        private Result InstallCommand(string exe, string args)
        {
            for (int i = 1; ; i++)
            {
                var result = Run(exe, args);
                if (!String.IsNullOrWhiteSpace(result.Output)) log(result.Output);
                if (i >= 3 || (result.Code != 1618 && result.Code != unchecked((int)0x8A150102))) return result;
                log("Another installation is in progress. Waiting before retry " + i + " of 2.");
                Delay(5000 * i);
            }
        }

        private Outcome Confirm(int code, Func<bool> verify)
        {
            if (Restart(code))
            {
                log("Restart Windows to finish. Re-run the selection afterwards for dependent applications.");
                return Outcome.Restart;
            }
            if (code != 0) return Failure(code);
            for (int i = 0; i < 3; i++)
            {
                if (i > 0) Delay(1500);
                if (verify()) return Outcome.Installed;
            }
            log("Setup returned success but installation could not be verified. Check Apps > Installed apps before retrying.");
            return Outcome.Unverified;
        }

        private bool Probe(string exe, string args, Func<string, bool> check)
        {
            try
            {
                var r = Run(exe, args);
                return r.Code == 0 && !String.IsNullOrWhiteSpace(r.Output) && check(r.Output);
            }
            catch (Exception ex)
            {
                log("Verification unavailable: " + ex.Message);
                return false;
            }
        }

        internal static string WingetPath()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Microsoft", "WindowsApps", "winget.exe");
        }

        private Outcome Winget(PackageEntry item)
        {
            string path = WingetPath();
            string target = (item.UseNameLookup ? "--name " : "--id ") + "\"" + item.Id +
                "\" --exact --source winget --disable-interactivity --accept-source-agreements";
            bool jdk = Catalog.Eq(item.Id, "EclipseAdoptium.Temurin.25.JDK");
            Func<bool> installed = delegate
            {
                return jdk ? FindJava() != null : Probe(path, "list " + target,
                    output => output.IndexOf(item.Id, StringComparison.OrdinalIgnoreCase) >= 0);
            };
            if (installed()) return Outcome.Present;
            log("Installing " + item.Id + " via WinGet...");
            var result = InstallCommand(path, "install " + target + " --silent --accept-package-agreements --no-upgrade");
            if ((result.Code == unchecked((int)0x8A15010D) || result.Code == unchecked((int)0x8A15002B)) &&
                installed()) return Outcome.Present;
            if (jdk && !Restart(result.Code) && !installed())
                log("Could not find a complete 64-bit JDK 25 under Program Files. Repair Temurin 25, then retry.");
            return Confirm(result.Code, installed);
        }

        private Outcome Wsl()
        {
            string path = Path.Combine(system, "wsl.exe");
            Func<bool> installed = () => Probe(path, "--list --quiet",
                s => s.Replace("\0", "").Split('\r', '\n').Any(x => Catalog.Eq(x.Trim(), "Ubuntu")));
            if (installed()) return Outcome.Present;
            var result = InstallCommand(path, "--install -d Ubuntu --no-launch");
            var state = Confirm(result.Code, installed);
            if (state == Outcome.Installed) log("Start Ubuntu once to finish creating your Linux account.");
            if (state == Outcome.Unverified) log("Ubuntu is not registered yet. Restart Windows, then retry.");
            return state;
        }

        internal bool HasSignature(string path, bool google)
        {
            // Only the signature is inspected. Never evaluate content from the downloaded file.
            var ps = Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe");
            var script = "$s=Get-AuthenticodeSignature -LiteralPath '" + path.Replace("'", "''") +
                "'; if($s.Status -ne 'Valid'){exit 1}; " +
                (google ? "if($s.SignerCertificate.Subject -notmatch '(^|,\\s*)O=Google LLC(,|$)'){exit 1}; " : "") +
                "exit 0";
            return Run(ps, "-NoProfile -NonInteractive -Command \"" + script + "\"").Code == 0;
        }

        private bool ChromePresent()
        {
            return new[] { programFiles, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) }
                .Any(root => File.Exists(Path.Combine(root, "Google", "Chrome", "Application", "chrome.exe")));
        }

        private Outcome DownloadPackage(PackageEntry item)
        {
            bool github = item.Kind == InstallerKind.GitHub;
            bool chrome = !github && Catalog.Eq(item.Name, "Google Chrome");
            bool gns = github && Catalog.Eq(item.Id, "GNS3");
            bool ghidra = github && Catalog.Eq(item.Id, "Ghidra");
            string home = ghidra ? FindJava() : null;
            if (ghidra && home == null) throw new InvalidDataException("Install a complete 64-bit JDK 25 first.");
            if (chrome && ChromePresent()) return Outcome.Present;
            string hash = null;
            var asset = github ? Downloads.Latest(item, out hash) :
                new Asset { name = Downloads.Https(item.DirectUrl).AbsolutePath, browser_download_url = item.DirectUrl };
            string ext = Path.GetExtension(asset.name).ToLowerInvariant();
            if (ext != ".msi" && ext != ".exe" && !(github && ext == ".zip"))
                throw new InvalidDataException("Unsupported installer format.");
            string root = Path.Combine(programFiles, "NetSecSetup Tools");
            string work = Path.Combine(root, ".download-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            string file = Path.Combine(work, "setup" + ext);
            try
            {
                log("Downloading " + asset.name + "...");
                Downloads.Fetch(asset.browser_download_url, file, asset.size, hash, n => progress(item, n), log);
                progress(item, -1);
                if (!github && !HasSignature(file, chrome))
                    throw new InvalidDataException("Installer signature verification failed. Nothing was launched.");
                log(github ? "SHA-256 verified." : "Authenticode signature verified.");
                if (ext == ".zip")
                {
                    var target = Path.Combine(root, Downloads.FolderName(item.Name));
                    Portable.Extract(file, target, ghidra, home, log);
                    return ghidra ? Outcome.Installed : Outcome.Manual;
                }
                var result = ext == ".msi"
                    ? InstallCommand(Path.Combine(system, "msiexec.exe"), "/i \"" + file + "\" /qn /norestart")
                    : InstallCommand(file, gns && interactive ? "" : "/S");
                if (chrome) return Confirm(result.Code, ChromePresent);
                if (gns) return Confirm(result.Code, () => File.Exists(Path.Combine(programFiles, "GNS3", "gns3.exe")));
                if (result.Code == 0) { log("No verification rule for this custom installer."); return Outcome.Unverified; }
                return Restart(result.Code) ? Outcome.Restart : Failure(result.Code);
            }
            finally
            {
                try { Directory.Delete(work, true); }
                catch (Exception ex) { log("Temporary folder retained: " + ex.Message); }
            }
        }

        internal Outcome Install(PackageEntry item)
        {
            if (item.Kind == InstallerKind.Winget) return Winget(item);
            if (item.Kind == InstallerKind.Wsl) return Wsl();
            return DownloadPackage(item);
        }
    }
}
