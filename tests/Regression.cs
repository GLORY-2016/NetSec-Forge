using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace NetSecSetup
{
    // Offline by default. The opt-in package test fetches a release without running it.
    internal static class Regression
    {
        static int checks;
        static void Check(bool condition, string name)
        {
            if (!condition) throw new Exception("FAIL: " + name);
            Console.WriteLine("PASS: " + name);
            checks++;
        }

        static void Reject(Action action, string name)
        {
            bool rejected = false;
            try { action(); }
            catch (InvalidDataException) { rejected = true; }
            catch (EndOfStreamException) { rejected = true; }
            Check(rejected, name);
        }

        [STAThread]
        static int Main(string[] args)
        {
            string root = Path.Combine(Path.GetTempPath(), "Forge Test " + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var exe = Assembly.Load(File.ReadAllBytes(Path.Combine(args[0], "NetSecSetup.exe")));
                using (var stream = exe.GetManifestResourceStream("NetSecSetup.packages.json"))
                using (var reader = new StreamReader(stream))
                    Check(reader.ReadToEnd() == Catalog.Embedded(), "built EXE contains exact source catalog");
                Check(exe.GetManifestResourceNames().Contains("NetSecSetup.logo.png"), "standalone logo");
                var c = Catalog.Load(root);
                var sidecar = Catalog.Load(args[0]);
                Check(c.Items.Count == 34 && c.Items.Select(p => p.Name).SequenceEqual(sidecar.Items.Select(p => p.Name)), "standalone and publish catalogs agree");
                for (int i = 0; i < 4; i++)
                {
                    var preset = SetupForm.PresetNames(i);
                    Check(c.Plan(preset).Count >= preset.Length, "valid preset " + i);
                }
                Check(Program.RunCommand(c, new[] { "--plan", "ghidra", "Docker Desktop" }) == 0, "CLI dry run");
                Check(c.Plan(new[] { "Visual Studio Community" })[0].Name == "Visual Studio", "legacy CLI alias");
                Reject(() => c.Plan(new[] { "Git", "missing" }), "unknown selection is not silently dropped");
                string custom = Path.Combine(root, "custom-packages.json");
                File.WriteAllText(custom, "{\"Packages\":[{\"Name\":\"Git\",\"Id\":\"Git.Git\",\"Category\":\"Custom\",\"InstallerKind\":\"Winget\"}]}");
                Check(Catalog.Load(root).Find("git").Category == "Custom", "custom catalog override");
                File.WriteAllText(custom, "{\"Packages\":[],\"Dependencies\":{\"Git\":[\"Python\"],\"Python\":[\"Git\"]}}");
                Reject(() => Catalog.Load(root), "circular graph rejected");
                File.WriteAllText(custom, "{\"Packages\":[],\"Dependencies\":{\"Git\":[\"Unknown\"]}}");
                Reject(() => Catalog.Load(root), "missing dependency rejected");
                File.Delete(custom);

                Interface(c);
                Plans(c);
                Engine(c);
                Transfer(root);
                Archives(root);
                Console.WriteLine("ALL " + checks + " OFFLINE CHECKS PASSED");
                if (Environment.GetEnvironmentVariable("FORGE_PACKAGE_CHECK") == "1")
                {
                    PublishedArchive(c, root);
                    Console.WriteLine("ALL " + checks + " CHECKS PASSED INCLUDING PUBLISHER ARCHIVE");
                }
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
            finally { Directory.Delete(Portable.DiskPath(root), true); }
        }

        // Optional hosted-Windows packaging check. No application code from the ZIP is executed.
        static void PublishedArchive(Catalog catalog, string root)
        {
            System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
            string chrome = Path.Combine(root, "chrome.msi");
            Downloads.Fetch(catalog.Find("Google Chrome").DirectUrl, chrome, 0, null, n => {}, Console.WriteLine);
            var engine = new Installer(Console.WriteLine, (p, n) => {}, false);
            Check(engine.HasSignature(chrome, true), "Chrome MSI is signed by Google and trusted by Windows");
            File.Delete(chrome);
            string jdk = Environment.GetEnvironmentVariable("JAVA_HOME_25_X64") ?? Portable.LocateJdk();
            Check(Portable.IsJdk25(jdk), "hosted Windows 64-bit JDK 25 recognized");
            string hash;
            var asset = Downloads.Latest(catalog.Find("Ghidra"), out hash);
            Check(asset.name == "ghidra_12.2_PUBLIC_20261016.zip" &&
                hash == "2c2cd776db3c1f6a097ba418922378ac3649cadd5e844a6f5f088ae628a7be67",
                "published archive and digest match reviewed metadata");
            string archive = Path.Combine(root, "published.zip");
            Downloads.Fetch(asset.browser_download_url, archive, asset.size, hash, n => {}, Console.WriteLine);
            Check(new FileInfo(archive).Length == 569712708, "verified full publisher download");
            string launcher = Portable.Extract(archive, Path.Combine(root, "Ghidra"), true, jdk, Console.WriteLine);
            Check(File.Exists(launcher), "verified real package layout and generated starter without running it");
        }

        static IEnumerable<Control> Children(Control parent)
        {
            foreach (Control control in parent.Controls)
            {
                yield return control;
                foreach (var child in Children(control)) yield return child;
            }
        }

        static void Interface(Catalog c)
        {
            Application.EnableVisualStyles();
            using (var form = new SetupForm(c, false))
            {
                form.Show();
                Application.DoEvents();
                var children = Children(form).ToList();
                var rows = children.OfType<CheckBox>().ToList();
                var preset = children.OfType<ComboBox>().Single();
                var apply = children.OfType<Button>().Single(b => b.Text == "Use preset");
                Check(form.Text == "NetSec Forge" && rows.Count == c.Items.Count && preset.Items.Count == 4, "Windows form shows full catalog");
                var install = children.OfType<Button>().Single(b => b.Text.StartsWith("Install selected apps"));
                Check(install.Enabled && install.Text.EndsWith("(7)") && rows.Count(r => r.Checked) == 7, "Fresh PC defaults and count");
                children.OfType<Button>().Single(b => b.Text == "Deselect all").PerformClick();
                Check(!install.Enabled && rows.All(r => !r.Checked), "cannot submit empty selection");
                for (int i = 0; i < 4; i++)
                {
                    preset.SelectedIndex = i;
                    apply.PerformClick();
                    var names = SetupForm.PresetNames(i);
                    Check(rows.Count(r => r.Checked) == names.Length &&
                        names.All(n => rows.Any(r => r.Checked && r.Text.StartsWith(n + "  "))), "preset button selects exact profile " + i);
                }
                var search = children.OfType<TextBox>().Single();
                search.Text = "SumatraPDF";
                Check(rows.Count(r => r.Visible) == 1 && rows.Single(r => r.Visible).Text.StartsWith("SumatraPDF"), "search filters rows");
                search.Clear();
                Check(rows.All(r => r.Visible), "clear restores catalog");
                form.Close();
            }
        }

        static void Plans(Catalog c)
        {
            var p = new InstallPlan(c, new[] { "Docker Desktop", "Ghidra", "Git", "Java JDK 25" });
            Check(String.Join("|", p.Items.Select(i => i.Name)) == "WSL + Ubuntu|Docker Desktop|Java JDK 25|Ghidra|Git", "topological order, deduplication");
            var called = new List<string>();
            p.Run(item =>
            {
                called.Add(item.Name);
                if (item.Name == "WSL + Ubuntu") return Outcome.Restart;
                if (item.Name == "Java JDK 25") throw new IOException("simulated failure");
                return Outcome.Present;
            }, Console.WriteLine, (i,r) => {});
            Check(!called.Contains("Ghidra") && !called.Contains("Docker Desktop"), "failed and pending prerequisites block dependents");
            Check(called.Contains("Git") && p.CanRetry && p.ExitCode() == 1, "independent selection continues after exception");
            called.Clear();
            p.Run(item => { called.Add(item.Name); return Outcome.Installed; }, Console.WriteLine, (i,r) => {});
            Check(String.Join("|", called) == "Java JDK 25|Ghidra", "retry prerequisites before previously blocked package");
            Check(p.ExitCode() == 3010 && !p.CanRetry && !p.Summary().Contains("Failed"), "retry updates final status and preserves reboot");
            var q = new InstallPlan(c, new[] { "Git" });
            q.Run(i => Outcome.Unverified, Console.WriteLine, (i,r) => {});
            Check(q.CanRetry && q.ExitCode() != 0, "uncertain results are not successes");
            q.Run(i => Outcome.Installed, Console.WriteLine, (i,r) => {});
            Check(q.ExitCode() == 0 && q.Summary() == "Installed: 1", "successful retry removes previous warning");
        }

        static void Engine(Catalog c)
        {
            var engine = new Installer(Console.WriteLine, (i,n) => {}, false);
            engine.Delay = n => {};
            engine.Run = (file, args) => new Installer.Result { Code = 0, Output = "Git.Git" };
            Check(engine.Install(c.Find("Git")) == Outcome.Present, "skip already-present WinGet package");
            engine.Run = (file, args) => new Installer.Result { Code = 0, Output = "unrelated" };
            Check(engine.Install(c.Find("Git")) == Outcome.Unverified, "success code without matching installed record");
            engine.FindJava = () => null;
            Check(engine.Install(c.Find("Java JDK 25")) == Outcome.Unverified, "WinGet status cannot stand in for a JDK");
            int calls = 0;
            engine.Run = (file, args) =>
            {
                if (args.StartsWith("list ")) return new Installer.Result { Code = calls < 2 ? 1 : 0, Output = "Git.Git" };
                calls++;
                return new Installer.Result { Code = calls < 2 ? 1618 : 0, Output = "" };
            };
            Check(engine.Install(c.Find("Git")) == Outcome.Installed && calls == 2, "busy MSI followed by verified install");
            engine.Run = (file, args) => new Installer.Result { Code = 3010, Output = "" };
            Check(engine.Install(c.Find("Git")) == Outcome.Restart, "3010 does not report ready");
            Check(Installer.Restart(unchecked((int)0x8A150109)) && !Installer.Restart(unchecked((int)0x8A15010A)), "WinGet reboot needs finish vs retry");
            engine.Run = (file, args) => new Installer.Result { Code = 0, Output = "Ubuntu\r\n" };
            Check(engine.Install(c.Find("WSL + Ubuntu")) == Outcome.Present, "WSL checks for actual Ubuntu entry");
        }

        static void Transfer(string root)
        {
            string dest = Path.Combine(root, "setup.exe");
            var bytes = Encoding.ASCII.GetBytes("abc");
            Reject(() => Downloads.CopyChecked(new MemoryStream(bytes), dest, 4, null, x=>{}), "truncated file");
            Reject(() => Downloads.CopyChecked(new MemoryStream(bytes), dest, 3, new string('a',64), x=>{}), "wrong digest");
            Reject(() => Downloads.CopyChecked(new MemoryStream(), dest, -1, null, x=>{}), "empty file");
            Check(!File.Exists(dest) && !File.Exists(dest + ".part"), "failed download leaves no runnable file");
            int percent = 0;
            Downloads.CopyChecked(new MemoryStream(bytes), dest, 3, "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", n=>percent=n);
            Check(percent == 100 && File.ReadAllText(dest) == "abc", "download committed after hash verification");
            var release = new JavaScriptSerializer().Deserialize<ReleaseInfo>("{\"assets\":[{\"name\":\"unrelated.exe\",\"size\":4},{\"name\":\"ghidra_12.2_PUBLIC_20261016.zip\",\"size\":10,\"digest\":\"sha256:" + new string('a',64) + "\"}]}");
            var asset = Downloads.Choose("Ghidra", release.assets);
            Check(asset.size == 10 && Downloads.Hash(asset,release.assets,s=>"") == new string('a',64), "typed release JSON and digest");
            Reject(() => Downloads.Choose("GNS3", release.assets), "never pick unrelated installer");
            Reject(() => Downloads.Hash(release.assets[0],release.assets,s=>""), "missing checksum");
            Reject(() => Downloads.Https("http://example.invalid/file"), "unencrypted URL");
            Reject(() => Downloads.FolderName(".."), "unsafe folder name");
        }

        static void Archives(string root)
        {
            string jdk = Path.Combine(root, "fake-jdk"); string bin = Path.Combine(jdk,"bin");
            Directory.CreateDirectory(bin);
            File.WriteAllText(Path.Combine(bin,"java.exe"),"fixture");
            string release = Path.Combine(jdk,"release");
            File.WriteAllText(release,"JAVA_VERSION=\"25.0.1\"\nOS_ARCH=\"x86_64\"");
            Check(!Portable.IsJdk25(jdk), "JRE alone cannot satisfy JDK dependency");
            File.WriteAllText(Path.Combine(bin,"javac.exe"),"fixture");
            Check(Portable.IsJdk25(jdk), "complete x64 JDK metadata");
            string target = Path.Combine(root,"installed");
            Directory.CreateDirectory(target);
            string old = Path.Combine(target,"old.txt");
            File.WriteAllText(old,"keep");
            string fixture = Path.Combine(root,"input");
            Directory.CreateDirectory(fixture);
            string zip = Path.Combine(root,"download.zip");
            File.WriteAllText(Path.Combine(fixture,"pyghidraRun.bat"),"fixture");
            ZipFile.CreateFromDirectory(fixture,zip);
            Reject(() => Portable.Extract(zip,target,true,jdk, Console.WriteLine), "incorrect launcher");
            Check(File.Exists(old), "invalid archive keeps previous working copy");
            File.Delete(zip);
            using (var z = ZipFile.Open(zip, ZipArchiveMode.Create)) z.CreateEntry("../outside.txt");
            Reject(() => Portable.Extract(zip,target,false,null, Console.WriteLine), "archive traversal rejected before applying extended prefix");
            Check(File.Exists(old) && !File.Exists(Path.Combine(root,"outside.txt")), "path rejection leaves existing copy intact");
            File.Delete(zip);
            Directory.CreateDirectory(Path.Combine(fixture,"support"));
            Directory.CreateDirectory(Path.Combine(fixture,"Ghidra"));
            File.WriteAllText(Path.Combine(fixture,"ghidraRun.bat"),"fixture");
            File.WriteAllText(Path.Combine(fixture,"support","launch.bat"),"fixture");
            File.WriteAllText(Path.Combine(fixture,"Ghidra","application.properties"),"application.java.min=25\napplication.java.max=\n");
            ZipFile.CreateFromDirectory(fixture, zip, CompressionLevel.Fastest, true);
            string deep = String.Join("/", Enumerable.Repeat("long-component", 20)) + "/file.txt";
            using (var z = ZipFile.Open(zip, ZipArchiveMode.Update))
            using (var writer = new StreamWriter(z.CreateEntry(deep).Open())) writer.Write("fixture");
            string launcher = Portable.Extract(zip, target, true, jdk, Console.WriteLine);
            Check(File.ReadAllText(Portable.DiskPath(Path.Combine(target, deep))) == "fixture", "extract and open paths longer than 260 characters");
            Check(File.ReadAllText(launcher).Contains("JAVA_HOME=" + jdk) && File.ReadAllText(launcher).Contains("input\\ghidraRun.bat"), "local launcher points at the exact nested entry point");
            Check(Directory.GetDirectories(root, "installed.previous-*").Length == 1, "previous version retained");
            File.WriteAllText(release,"JAVA_VERSION=\"21.0.2\"\nOS_ARCH=\"x86_64\"");
            Reject(() => Portable.Extract(zip, target, true, jdk, Console.WriteLine), "reject obsolete JDK and retain launcher");
            Check(File.Exists(launcher), "bad upgrade cannot remove current files");
        }
    }
}
