using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Web.Script.Serialization;

namespace NetSecSetup
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (args.Length > 0 && (args[0] == "--install" || args[0] == "-i"))
            {
                RunSilentInstall(args);
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm());
        }

        private static void RunSilentInstall(string[] args)
        {
            var packagesToInstall = new List<string>();
            bool autoYes = false;

            for (int i = 1; i < args.Length; i++)
            {
                if (args[i] == "--yes" || args[i] == "-y")
                {
                    autoYes = true;
                }
                else if (!args[i].StartsWith("-"))
                {
                    packagesToInstall.Add(args[i]);
                }
            }

            if (packagesToInstall.Count == 0)
            {
                Console.WriteLine("Usage: NetSecSetup.exe --install <package1> [package2...] [--yes]");
                Console.WriteLine("Example: NetSecSetup.exe --install \"WSL + Ubuntu\" \"Visual Studio Code\" \"Docker Desktop\" --yes");
                return;
            }

            Console.WriteLine("NetSec Windows Setup - Silent Mode");
            Console.WriteLine("Packages to install: " + string.Join(", ", packagesToInstall));

            if (!autoYes)
            {
                Console.Write("Continue? (y/N): ");
                var input = Console.ReadLine();
                if (string.IsNullOrEmpty(input) || !input.Equals("y", StringComparison.OrdinalIgnoreCase))
                {
                    Console.WriteLine("Cancelled.");
                    return;
                }
            }

            var form = new SetupForm();
            form.RunSilentInstall(packagesToInstall).Wait();
        }
    }

    internal sealed class SetupForm : Form
    {
        private readonly List<PackageEntry> packages = new List<PackageEntry>();
        private readonly Dictionary<string, List<string>> dependencies = new Dictionary<string, List<string>>();

        private string startupNotice;

        private void LoadPackagesFromJson()
        {
            try
            {
                var jsonPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "packages.json");
                if (File.Exists(jsonPath))
                {
                    var json = File.ReadAllText(jsonPath);
                    var serializer = new JavaScriptSerializer();
                    var data = serializer.Deserialize<Dictionary<string, object>>(json);

                    var packagesList = (List<object>)data["Packages"];
                    foreach (var pkgObj in packagesList)
                    {
                        packages.Add(ParsePackageEntry((Dictionary<string, object>)pkgObj));
                    }

                    var depsObj = (Dictionary<string, object>)data["Dependencies"];
                    foreach (var kvp in depsObj)
                    {
                        dependencies[kvp.Key] = ((List<object>)kvp.Value).ConvertAll(o => (string)o);
                    }
                }
                else
                {
                    LoadDefaultPackages();
                }
            }
            catch
            {
                LoadDefaultPackages();
            }
        }

        private static PackageEntry ParsePackageEntry(Dictionary<string, object> pkg)
        {
            var kind = (string)pkg["InstallerKind"];
            InstallerKind installerKind;
            if (kind == "Wsl")
            {
                installerKind = InstallerKind.Wsl;
            }
            else if (kind == "GitHub")
            {
                installerKind = InstallerKind.GitHub;
            }
            else if (kind == "DirectUrl")
            {
                installerKind = InstallerKind.DirectUrl;
            }
            else
            {
                installerKind = InstallerKind.Winget;
            }

            return new PackageEntry(
                (string)pkg["Name"],
                pkg.ContainsKey("Id") ? (string)pkg["Id"] : null,
                pkg.ContainsKey("Description") ? (string)pkg["Description"] : string.Empty,
                (string)pkg["Category"],
                installerKind,
                pkg.ContainsKey("SelectedByDefault") && Convert.ToBoolean(pkg["SelectedByDefault"]),
                pkg.ContainsKey("UseNameLookup") && Convert.ToBoolean(pkg["UseNameLookup"]),
                pkg.ContainsKey("GitHubUrl") ? (string)pkg["GitHubUrl"] : null,
                pkg.ContainsKey("DirectUrl") ? (string)pkg["DirectUrl"] : null
            );
        }

        // Lets someone bolt on their own tools, or patch a broken winget id, by dropping
        // a custom-packages.json next to the exe — no rebuild needed. A "Name" that
        // matches an existing catalog entry replaces it; anything else is appended.
        private void LoadCustomPackagesIfPresent()
        {
            var customPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "custom-packages.json");
            if (!File.Exists(customPath))
            {
                return;
            }

            try
            {
                var serializer = new JavaScriptSerializer();
                var data = serializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(customPath));
                var packagesList = (List<object>)data["Packages"];
                var mergedCount = 0;

                foreach (var pkgObj in packagesList)
                {
                    var entry = ParsePackageEntry((Dictionary<string, object>)pkgObj);
                    var existingIndex = packages.FindIndex(p => p.Name == entry.Name);
                    if (existingIndex >= 0)
                    {
                        packages[existingIndex] = entry;
                    }
                    else
                    {
                        packages.Add(entry);
                    }
                    mergedCount++;
                }

                if (data.ContainsKey("Dependencies"))
                {
                    foreach (var kvp in (Dictionary<string, object>)data["Dependencies"])
                    {
                        dependencies[kvp.Key] = ((List<object>)kvp.Value).ConvertAll(o => (string)o);
                    }
                }

                if (mergedCount > 0)
                {
                    startupNotice = "Loaded " + mergedCount + " entr" + (mergedCount == 1 ? "y" : "ies") + " from custom-packages.json.";
                }
            }
            catch (Exception ex)
            {
                startupNotice = "Could not read custom-packages.json: " + ex.Message;
            }
        }

        private void LoadDefaultPackages()
        {
            packages.AddRange(new[]
            {
                new PackageEntry("WinRAR", "RARLab.WinRAR", "Archive manager (commercial, trial available).", "Essentials", InstallerKind.Winget, true),
                new PackageEntry("7-Zip", "7zip.7zip", "Free, open-source archive manager.", "Essentials", InstallerKind.Winget, false),
                new PackageEntry("Python", "Python.Python.3.13", "Python programming language.", "Development", InstallerKind.Winget, true),
                new PackageEntry("Git", "Git.Git", "Version-control system.", "Development", InstallerKind.Winget, true),
                new PackageEntry(".NET SDK", "Microsoft.DotNet.SDK.10", ".NET 10 SDK (LTS).", "Development", InstallerKind.Winget, true),
                new PackageEntry("Visual Studio Code", "Microsoft.VisualStudioCode", "Lightweight code editor.", "Development", InstallerKind.Winget, false),
                new PackageEntry("Visual Studio", "Microsoft.VisualStudio.2022.Community", "Full-featured IDE for .NET and C++ development (Community edition).", "Development", InstallerKind.Winget, true),
                new PackageEntry("Docker Desktop", "Docker.DockerDesktop", "Containers and local development environments.", "Development", InstallerKind.Winget, false),
                new PackageEntry("WSL + Ubuntu", "Ubuntu", "Linux environment for Windows.", "Development", InstallerKind.Wsl, false),
                new PackageEntry("Google Chrome", null, "Google web browser. Installed from Google's official direct download (bypasses an unrelated, intermittently-broken community winget listing).", "Web Browsers", InstallerKind.DirectUrl, false, false, null, "https://dl.google.com/chrome/install/GoogleChromeStandaloneEnterprise64.msi"),
                new PackageEntry("Brave", "Brave.Brave", "Privacy-focused browser.", "Web Browsers", InstallerKind.Winget, false),
                new PackageEntry("Mozilla Firefox", "Mozilla.Firefox", "Open-source privacy-focused browser.", "Web Browsers", InstallerKind.Winget, false),
                new PackageEntry("DuckDuckGo Browser", "DuckDuckGo.DesktopBrowser", "Privacy-focused web browser.", "Web Browsers", InstallerKind.Winget, false),
                new PackageEntry("Wireshark", "WiresharkFoundation.Wireshark", "Network traffic analyzer.", "Networking & Security", InstallerKind.Winget, false),
                new PackageEntry("Nmap", "Insecure.Nmap", "Network discovery and port scanner.", "Networking & Security", InstallerKind.Winget, false),
                new PackageEntry("GNS3", "GNS3", "Network emulation platform. Installed from the official GNS3 all-in-one installer on GitHub (not published on winget).", "Networking & Security", InstallerKind.GitHub, false, false, "https://github.com/GNS3/gns3-gui"),
                new PackageEntry("Proton VPN", "Proton.ProtonVPN", "Privacy VPN client; sign-in required after installation.", "Networking & Security", InstallerKind.Winget, false),
                new PackageEntry("Maltego CE", "Maltego.Maltego", "Open-source intelligence and graph analysis; choose the free Community Edition during first-run setup.", "Networking & Security", InstallerKind.Winget, false),
                new PackageEntry("Win11Debloat", "Win11Debloat", "Remove Windows bloatware, telemetry, and unwanted apps. (Recommended for advanced users)", "System Utilities", InstallerKind.GitHub, false, false, "https://github.com/raphire/Win11Debloat"),
                new PackageEntry("Java JDK 21", "EclipseAdoptium.Temurin.21.JDK", "Required by Ghidra; added automatically when needed.", "Reverse Engineering", InstallerKind.Winget, false),
                new PackageEntry("Ghidra", "Ghidra", "Reverse-engineering framework. Installed from the official NSA GitHub releases (not published on winget).", "Reverse Engineering", InstallerKind.GitHub, false, false, "https://github.com/NationalSecurityAgency/ghidra")
            });

            dependencies["Docker Desktop"] = new List<string> { "WSL + Ubuntu" };
            dependencies["Ghidra"] = new List<string> { "Java JDK 21" };
        }

        private readonly Dictionary<PackageEntry, CheckBox> selection = new Dictionary<PackageEntry, CheckBox>();
        private readonly Dictionary<PackageEntry, ProgressBar> progressBars = new Dictionary<PackageEntry, ProgressBar>();
        private readonly Dictionary<PackageEntry, Label> statusIcons = new Dictionary<PackageEntry, Label>();
        private readonly Dictionary<PackageEntry, FlowLayoutPanel> packageRows = new Dictionary<PackageEntry, FlowLayoutPanel>();
        private readonly Dictionary<string, Label> categoryLabelsByName = new Dictionary<string, Label>();
        private readonly List<Label> categoryLabels = new List<Label>();
        private readonly Label title = new Label { Text = "NetSec Windows Setup", Font = new Font("Segoe UI Semibold", 20), AutoSize = true, Margin = new Padding(0, 0, 0, 3) };
        private readonly Label subtitle = new Label { Text = "Select the tools you need, then let Windows install them for you.", AutoSize = true, ForeColor = Color.DimGray };
        private readonly TextBox searchBox = new TextBox { Width = 260, Margin = new Padding(0, 3, 0, 8) };
        private readonly Button installButton = new Button { Text = "Install selected apps", AutoSize = true, Padding = new Padding(14, 7, 14, 7) };
        private readonly Button selectRecommendedButton = new Button { Text = "Select recommended", AutoSize = true, Padding = new Padding(8, 5, 8, 5) };
        private readonly Button selectAllButton = new Button { Text = "Select all", AutoSize = true, Padding = new Padding(8, 5, 8, 5) };
        private readonly Button deselectAllButton = new Button { Text = "Deselect all", AutoSize = true, Padding = new Padding(8, 5, 8, 5) };
        private readonly Button saveProfileButton = new Button { Text = "Save profile", AutoSize = true, Padding = new Padding(8, 5, 8, 5) };
        private readonly Button loadProfileButton = new Button { Text = "Load profile", AutoSize = true, Padding = new Padding(8, 5, 8, 5) };
        private readonly Button themeButton = new Button { AutoSize = true, Padding = new Padding(8, 5, 8, 5) };
        private readonly LinkLabel updateLink = new LinkLabel { AutoSize = true, Visible = false, Margin = new Padding(0, 6, 0, 0) };
        private readonly RichTextBox log = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9) };
        private readonly Label status = new Label { AutoSize = true, Text = "Ready to install your selected tools." };
        private readonly Label logLabel = new Label { Text = "Installation log", AutoSize = true, Font = new Font("Segoe UI Semibold", 10), Margin = new Padding(0, 8, 0, 5) };
        private readonly FlowLayoutPanel selections = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Dock = DockStyle.Top, Padding = new Padding(12, 8, 12, 8) };
        private readonly Panel selectionPanel = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(8) };
        private readonly Panel logPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
        private readonly TableLayoutPanel shell = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(26), ColumnCount = 1, RowCount = 6 };
        private readonly PictureBox logoBox = new PictureBox { SizeMode = PictureBoxSizeMode.Zoom, Width = 48, Height = 48, Margin = new Padding(0, 0, 12, 0) };
        private const string AppVersion = "1.2.0"; // keep in sync with the GitHub release tag (e.g. v1.2.0)
        private const string ProjectRepoUrl = "https://github.com/GLORY-2016/NetSec-Forge";
        private const int MaxConcurrentInstalls = 2;
        private Color cardBorderColor = Color.FromArgb(51, 65, 85);
        private bool darkMode = true;
        private bool installing;

        public SetupForm()
        {
            Text = "NetSec Windows Setup";
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(780, 690);
            Size = new Size(900, 820);
            Font = new Font("Segoe UI", 10);

            LoadPackagesFromJson();
            LoadCustomPackagesIfPresent();

            var heading = new FlowLayoutPanel
            {
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Dock = DockStyle.Fill,
                Margin = new Padding(0)
            };

            // Load logo
            try
            {
                var logoPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logo.png");
                if (File.Exists(logoPath))
                {
                    using (var original = Image.FromFile(logoPath))
                    {
                        var resized = new Bitmap(original, new Size(48, 48));
                        logoBox.Image = resized;
                    }
                }
            }
            catch { }

            heading.Controls.Add(logoBox);
            heading.Controls.Add(title);
            heading.Controls.Add(subtitle);

            themeButton.Click += delegate
            {
                darkMode = !darkMode;
                ApplyTheme();
            };
            var header = new TableLayoutPanel
            {
                AutoSize = true,
                Dock = DockStyle.Top,
                ColumnCount = 2,
                Margin = new Padding(0, 0, 0, 12)
            };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.Controls.Add(heading, 0, 0);
            header.Controls.Add(themeButton, 1, 0);

            var searchRow = new FlowLayoutPanel
            {
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Dock = DockStyle.Top,
                Margin = new Padding(0, 0, 0, 4)
            };
            var searchLabel = new Label { Text = "Search:", AutoSize = true, Margin = new Padding(0, 8, 6, 0) };
            searchBox.TextChanged += delegate { ApplyFilter(); };
            searchRow.Controls.Add(searchLabel);
            searchRow.Controls.Add(searchBox);

            BuildPackageList();
            selectionPanel.Controls.Add(selections);

            var buttons = new FlowLayoutPanel
            {
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                Dock = DockStyle.Top,
                Padding = new Padding(0, 8, 0, 2)
            };
            installButton.Click += async delegate { await InstallSelectedAsync(); };
            selectRecommendedButton.Click += delegate { SelectRecommended(); };
            selectAllButton.Click += delegate { SelectAll(true); };
            deselectAllButton.Click += delegate { SelectAll(false); };
            saveProfileButton.Click += delegate { SaveProfile(); };
            loadProfileButton.Click += delegate { LoadProfile(); };
            buttons.Controls.Add(installButton);
            buttons.Controls.Add(selectRecommendedButton);
            buttons.Controls.Add(selectAllButton);
            buttons.Controls.Add(deselectAllButton);
            buttons.Controls.Add(saveProfileButton);
            buttons.Controls.Add(loadProfileButton);
            buttons.Controls.Add(updateLink);

            shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
            shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
            shell.Controls.Add(header, 0, 0);
            shell.Controls.Add(searchRow, 0, 1);
            shell.Controls.Add(selectionPanel, 0, 2);
            shell.Controls.Add(buttons, 0, 3);
            shell.Controls.Add(status, 0, 4);
            logPanel.Controls.Add(log);
            var logContainer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0) };
            logContainer.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            logContainer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            logContainer.Controls.Add(logLabel, 0, 0);
            logContainer.Controls.Add(logPanel, 0, 1);
            shell.Controls.Add(logContainer, 0, 5);
            Controls.Add(shell);

            // Soft rounded "card" borders around the tool list and the log, matching
            // the pill-shaped buttons for a slightly more polished, cohesive look.
            selectionPanel.Paint += DrawCardBorder;
            logPanel.Paint += DrawCardBorder;

            ApplyTheme();
            AppendLog("Ready. Docker Desktop automatically includes WSL, and Ghidra automatically includes Java JDK 21.");
            if (!string.IsNullOrEmpty(startupNotice))
            {
                AppendLog(startupNotice);
            }
            CheckForUpdatesAsync();
        }

        private void BuildPackageList()
        {
            foreach (var category in packages.Select(item => item.Category).Distinct())
            {
                var categoryLabel = new Label
                {
                    Text = category.ToUpperInvariant(),
                    AutoSize = true,
                    Font = new Font("Segoe UI Semibold", 9),
                    Margin = new Padding(0, categoryLabels.Count == 0 ? 0 : 11, 0, 2)
                };
                categoryLabels.Add(categoryLabel);
                categoryLabelsByName[category] = categoryLabel;
                selections.Controls.Add(categoryLabel);

                foreach (var item in packages.Where(package => package.Category == category))
                {
                    var panel = new FlowLayoutPanel
                    {
                        AutoSize = true,
                        FlowDirection = FlowDirection.LeftToRight,
                        WrapContents = false,
                        Margin = new Padding(4, 3, 4, 3)
                    };

                    var checkBox = new CheckBox
                    {
                        Text = item.Name + "  —  " + item.Description,
                        Checked = item.SelectedByDefault,
                        AutoSize = true,
                        Margin = new Padding(0, 3, 8, 3)
                    };
                    var capturedItem = item;
                    checkBox.CheckedChanged += delegate { EnforceCompressionChoice(capturedItem, checkBox); };
                    selection[item] = checkBox;

                    var progressBar = new ProgressBar
                    {
                        Width = 200,
                        Height = 18,
                        Style = ProgressBarStyle.Marquee,
                        Visible = false,
                        Margin = new Padding(0, 2, 0, 2)
                    };
                    progressBars[item] = progressBar;

                    var statusIcon = new Label
                    {
                        Text = string.Empty,
                        AutoSize = true,
                        Width = 20,
                        Font = new Font("Segoe UI", 10, FontStyle.Bold),
                        Margin = new Padding(4, 3, 0, 3)
                    };
                    statusIcons[item] = statusIcon;

                    panel.Controls.Add(checkBox);
                    panel.Controls.Add(progressBar);
                    panel.Controls.Add(statusIcon);
                    selections.Controls.Add(panel);
                    packageRows[item] = panel;
                }
            }
        }

        private void ApplyFilter()
        {
            var query = searchBox.Text.Trim();
            foreach (var category in packages.Select(item => item.Category).Distinct())
            {
                var anyVisible = false;
                foreach (var item in packages.Where(package => package.Category == category))
                {
                    var matches = string.IsNullOrEmpty(query)
                        || item.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                        || item.Description.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
                    packageRows[item].Visible = matches;
                    anyVisible = anyVisible || matches;
                }
                categoryLabelsByName[category].Visible = anyVisible;
            }
        }

        private void EnforceCompressionChoice(PackageEntry changedItem, CheckBox changedCheckBox)
        {
            if (!changedCheckBox.Checked || (changedItem.Name != "WinRAR" && changedItem.Name != "7-Zip"))
            {
                return;
            }

            foreach (var item in packages)
            {
                if (item != changedItem && (item.Name == "WinRAR" || item.Name == "7-Zip"))
                {
                    selection[item].Checked = false;
                }
            }
        }

        private void SelectRecommended()
        {
            foreach (var item in packages)
            {
                selection[item].Checked = item.SelectedByDefault;
            }
        }

        private void SelectAll(bool check)
        {
            foreach (var item in packages)
            {
                selection[item].Checked = check;
            }
        }

        private void SetStatusIcon(PackageEntry item, string text, Color color)
        {
            Label icon;
            if (!statusIcons.TryGetValue(item, out icon))
            {
                return;
            }
            if (icon.InvokeRequired)
            {
                icon.BeginInvoke(new Action(delegate { SetStatusIcon(item, text, color); }));
                return;
            }
            icon.Text = text;
            icon.ForeColor = color;
        }

        private void SaveProfile()
        {
            var chosen = packages.Where(item => selection[item].Checked).Select(item => item.Name).ToList();
            if (chosen.Count == 0)
            {
                MessageBox.Show("Select at least one app first.", "Nothing to save", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (var dialog = new SaveFileDialog { Filter = "NetSecSetup profile (*.json)|*.json", FileName = "my-profile.json" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                var serializer = new JavaScriptSerializer();
                File.WriteAllText(dialog.FileName, serializer.Serialize(chosen));
                AppendLog("Saved profile with " + chosen.Count + " app(s) to " + dialog.FileName);
            }
        }

        private void LoadProfile()
        {
            using (var dialog = new OpenFileDialog { Filter = "NetSecSetup profile (*.json)|*.json" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    var serializer = new JavaScriptSerializer();
                    var names = serializer.Deserialize<List<string>>(File.ReadAllText(dialog.FileName));
                    var nameSet = new HashSet<string>(names);
                    var matched = 0;
                    foreach (var item in packages)
                    {
                        var shouldCheck = nameSet.Contains(item.Name);
                        selection[item].Checked = shouldCheck;
                        if (shouldCheck)
                        {
                            matched++;
                        }
                    }
                    AppendLog("Loaded profile from " + dialog.FileName + " (" + matched + " of " + names.Count + " app(s) matched the current catalog).");
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Couldn't read that profile file: " + ex.Message, "Load failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private async void CheckForUpdatesAsync()
        {
            try
            {
                System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
                string response;
                using (var client = new WebClient())
                {
                    client.Headers.Add("User-Agent", "NetSecSetup");
                    var apiUrl = ProjectRepoUrl.Replace("https://github.com/", "https://api.github.com/repos/") + "/releases/latest";
                    response = await client.DownloadStringTaskAsync(apiUrl);
                }

                var serializer = new JavaScriptSerializer();
                var release = serializer.Deserialize<Dictionary<string, object>>(response);
                var tag = ((string)release["tag_name"] ?? string.Empty).TrimStart('v', 'V');

                if (!string.IsNullOrEmpty(tag) && tag != AppVersion)
                {
                    var releaseUrl = (string)release["html_url"];
                    updateLink.Text = "Version " + tag + " is available (you have " + AppVersion + ")";
                    updateLink.Visible = true;
                    updateLink.LinkClicked += delegate { Process.Start(new ProcessStartInfo(releaseUrl) { UseShellExecute = true }); };
                }
            }
            catch
            {
                // No internet, GitHub rate limit, or the repo got renamed — an update
                // check is a nicety, not something worth bothering the user about.
            }
        }

        private List<PackageEntry> GetSelectedPackagesWithDependencies()
        {
            var names = new HashSet<string>(packages.Where(item => selection[item].Checked).Select(item => item.Name));

            var added = true;
            while (added)
            {
                added = false;
                foreach (var kvp in dependencies)
                {
                    if (names.Contains(kvp.Key))
                    {
                        foreach (var dep in kvp.Value)
                        {
                            if (!names.Contains(dep))
                            {
                                names.Add(dep);
                                added = true;
                            }
                        }
                    }
                }
            }

            return packages.Where(item => names.Contains(item.Name)).ToList();
        }

        internal async Task RunSilentInstall(List<string> packageNames)
        {
            var selected = packages.Where(p => packageNames.Contains(p.Name)).ToList();
            if (selected.Count == 0)
            {
                Console.WriteLine("No matching packages found.");
                return;
            }

            var names = new HashSet<string>(packageNames);

            var added = true;
            while (added)
            {
                added = false;
                foreach (var kvp in dependencies)
                {
                    if (names.Contains(kvp.Key))
                    {
                        foreach (var dep in kvp.Value)
                        {
                            if (!names.Contains(dep))
                            {
                                names.Add(dep);
                                Console.WriteLine("Auto-adding dependency: " + dep);
                                added = true;
                            }
                        }
                    }
                }
            }

            var withDeps = packages.Where(p => names.Contains(p.Name)).ToList();

            if (withDeps.Any(item => item.Kind == InstallerKind.Winget) && !IsWingetAvailable())
            {
                Console.WriteLine("ERROR: winget not found. Install App Installer from Microsoft Store first.");
                return;
            }

            if (withDeps.Any(item => item.Kind == InstallerKind.Winget))
            {
                Console.WriteLine("Updating winget sources...");
                await RunProcessAsync("winget.exe", "source update");
            }

            foreach (var item in withDeps)
            {
                Console.Write("Installing " + item.Name + "... ");
                var exitCode = await DispatchInstallAsync(item);
                Console.WriteLine(IsSuccessExitCode(exitCode) ? "OK" : "FAILED (code " + exitCode + ")");
            }

            Console.WriteLine("Done. Restart if WSL or Docker Desktop was installed.");
        }

        private async Task InstallSelectedAsync()
        {
            if (installing)
            {
                return;
            }

            var selected = GetSelectedPackagesWithDependencies();
            if (selected.Count == 0)
            {
                MessageBox.Show("Select at least one app first.", "Nothing selected", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (MessageBox.Show("The application will install " + selected.Count + " item(s). Continue?", "Confirm installation", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            installing = true;
            ToggleControls(false);
            log.Clear();
            foreach (var item in selected)
            {
                SetStatusIcon(item, string.Empty, Color.Gray);
            }
            try
            {
                var automaticDependencies = selected.Where(item => !selection[item].Checked).ToList();
                if (automaticDependencies.Count > 0)
                {
                    AppendLog("Automatic dependencies: " + string.Join(", ", automaticDependencies.Select(item => item.Name)) + ".");
                }

                if (selected.Any(item => item.Kind == InstallerKind.Winget) && !IsWingetAvailable())
                {
                    const string message = "Windows Package Manager (winget) is missing. Open App Installer in Microsoft Store, install it, then start this application again.";
                    AppendLog(message);
                    if (MessageBox.Show(message, "App Installer required", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                    {
                        Process.Start(new ProcessStartInfo("ms-windows-store://pdp/?ProductId=9NBLGGH4NNS1") { UseShellExecute = true });
                    }
                    return;
                }

                if (selected.Any(item => item.Kind == InstallerKind.Winget))
                {
                    status.Text = "Updating winget sources...";
                    AppendLog("Updating winget sources...");
                    await RunProcessAsync("winget.exe", "source update");
                }

                var failedPackages = new List<PackageEntry>();

                // Java/WSL install first (things may depend on them being in place),
                // then everything else runs concurrently. Concurrency is capped at
                // MaxConcurrentInstalls because Windows Installer only ever runs one
                // MSI-based setup at a time system-wide (the global _MSIExecute lock) —
                // going higher just means installs queue up behind each other anyway,
                // and it makes the log harder to follow for no real speed gain.
                var dependencyNames = new HashSet<string>(dependencies.Values.SelectMany(names => names));
                var dependencyBatch = selected.Where(item => dependencyNames.Contains(item.Name)).ToList();
                var restBatch = selected.Where(item => !dependencyNames.Contains(item.Name)).ToList();

                status.Text = "Installing " + selected.Count + " item(s)...";
                if (dependencyBatch.Count > 0)
                {
                    failedPackages.AddRange(await RunBatchAsync(dependencyBatch, false));
                }
                failedPackages.AddRange(await RunBatchAsync(restBatch, false));

                if (failedPackages.Count > 0)
                {
                    var retry = MessageBox.Show(
                        failedPackages.Count + " package(s) failed. Retry failed installations?",
                        "Installation complete with errors",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question);

                    if (retry == DialogResult.Yes)
                    {
                        status.Text = "Retrying " + failedPackages.Count + " item(s)...";
                        await RunBatchAsync(failedPackages, true);
                    }
                }

                status.Text = "Finished. Restart Windows if WSL or Docker Desktop was selected.";
                AppendLog("Finished. Restart Windows if WSL or Docker Desktop was selected.");
            }
            catch (Exception exception)
            {
                status.Text = "Installation stopped unexpectedly.";
                AppendLog("Error: " + exception.Message);
                MessageBox.Show("The setup encountered an error. See the installation log for details.", "Setup error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                installing = false;
                ToggleControls(true);
            }
        }

        // Installs a batch of independent items with up to MaxConcurrentInstalls
        // running at once, and returns whichever ones didn't succeed.
        private async Task<List<PackageEntry>> RunBatchAsync(List<PackageEntry> items, bool isRetry)
        {
            var failed = new List<PackageEntry>();
            if (items.Count == 0)
            {
                return failed;
            }

            using (var gate = new SemaphoreSlim(MaxConcurrentInstalls))
            {
                var tasks = items.Select(async item =>
                {
                    await gate.WaitAsync();
                    try
                    {
                        var exitCode = await InstallItemWithUiAsync(item, isRetry);
                        if (!IsSuccessExitCode(exitCode))
                        {
                            lock (failed)
                            {
                                failed.Add(item);
                            }
                        }
                    }
                    finally
                    {
                        gate.Release();
                    }
                }).ToList();

                await Task.WhenAll(tasks);
            }

            return failed;
        }

        private async Task<int> InstallItemWithUiAsync(PackageEntry item, bool isRetry)
        {
            AppendLog((isRetry ? "Retrying " : "Installing ") + item.Name + "...");
            SetStatusIcon(item, "…", Color.Gray);

            ProgressBar pb;
            if (progressBars.TryGetValue(item, out pb))
            {
                pb.Visible = true;
                pb.Style = ProgressBarStyle.Marquee;
            }

            var exitCode = await DispatchInstallAsync(item);
            var success = IsSuccessExitCode(exitCode);

            if (success && item.Kind == InstallerKind.Winget)
            {
                var confirmed = await VerifyWingetInstalledAsync(item);
                if (!confirmed)
                {
                    AppendLog("⚠ " + item.Name + " reported success, but couldn't be confirmed via winget list.");
                }
            }

            if (progressBars.TryGetValue(item, out pb))
            {
                pb.Visible = false;
                pb.Style = ProgressBarStyle.Blocks;
                pb.Value = success ? 100 : 0;
            }

            SetStatusIcon(item, success ? "✓" : "✗", success ? Color.FromArgb(34, 197, 94) : Color.FromArgb(239, 68, 68));

            if (success)
            {
                AppendLog("✓ " + item.Name + (isRetry ? " completed on retry." : " completed."));
            }
            else
            {
                AppendLog("✗ " + item.Name + (isRetry ? " failed again with code " : " ended with code ") + exitCode + ".");
            }

            return exitCode;
        }

        private async Task<bool> VerifyWingetInstalledAsync(PackageEntry item)
        {
            try
            {
                var arguments = item.UseNameLookup
                    ? "list --name \"" + item.Id + "\" --source winget"
                    : "list --id " + item.Id + " --exact --source winget";

                var info = new ProcessStartInfo("winget.exe", arguments)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    StandardOutputEncoding = Encoding.UTF8
                };

                using (var process = new Process { StartInfo = info })
                {
                    process.Start();
                    var output = await process.StandardOutput.ReadToEndAsync();
                    await Task.Factory.StartNew(process.WaitForExit);
                    return process.ExitCode == 0 && output.IndexOf(item.Id, StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch
            {
                // If winget list itself misbehaves, don't let that turn a real
                // success into a reported failure — fail open on the check itself.
                return true;
            }
        }

        private async Task<int> DispatchInstallAsync(PackageEntry item)
        {
            if (item.Kind == InstallerKind.Wsl)
            {
                return await RunProcessAsync("wsl.exe", "--install -d Ubuntu");
            }
            if (item.Kind == InstallerKind.GitHub)
            {
                return await InstallFromGitHubAsync(item);
            }
            if (item.Kind == InstallerKind.DirectUrl)
            {
                return await InstallFromDirectUrlAsync(item);
            }
            return await RunProcessAsync("winget.exe", BuildWingetArguments(item));
        }

        private static string BuildWingetArguments(PackageEntry item)
        {
            var target = item.UseNameLookup
                ? "--name \"" + item.Id + "\""
                : "--id " + item.Id;
            return "install " + target + " --exact --source winget --silent --accept-package-agreements --accept-source-agreements";
        }

        private static bool IsSuccessExitCode(int code)
        {
            // 3010 = ERROR_SUCCESS_REBOOT_REQUIRED. Several MSI/EXE installers in this
            // catalog (Docker Desktop, Visual Studio, .NET SDK) legitimately return this
            // instead of 0 when they need a reboot to finish — treating it as a failure
            // was flagging perfectly successful installs as broken.
            return code == 0 || code == 3010;
        }

        private static bool IsWingetAvailable()
        {
            var localPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "winget.exe");
            return File.Exists(localPath) || FindOnPath("winget.exe") != null;
        }

        private static string FindOnPath(string executable)
        {
            var pathEntries = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                .Split(new[] { Path.PathSeparator }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var path in pathEntries)
            {
                var candidate = Path.Combine(path.Trim(), executable);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            return null;
        }

        private async Task<int> RunProcessAsync(string executable, string arguments)
        {
            var info = new ProcessStartInfo(executable, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            using (var process = new Process { StartInfo = info })
            {
                process.OutputDataReceived += delegate(object sender, DataReceivedEventArgs eventArgs)
                {
                    if (!string.IsNullOrWhiteSpace(eventArgs.Data))
                    {
                        AppendLog(eventArgs.Data);
                    }
                };
                process.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs eventArgs)
                {
                    if (!string.IsNullOrWhiteSpace(eventArgs.Data))
                    {
                        AppendLog(eventArgs.Data);
                    }
                };
                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                await Task.Factory.StartNew(process.WaitForExit);
                return process.ExitCode;
            }
        }

        private async Task<int> InstallFromGitHubAsync(PackageEntry item)
        {
            if (string.IsNullOrEmpty(item.GitHubUrl))
            {
                AppendLog("No GitHub URL specified for " + item.Name);
                return -1;
            }

            try
            {
                // Enable TLS 1.2 for GitHub API (required for HTTPS)
                System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;

                AppendLog("Fetching latest release from GitHub...");

                string response;
                using (var client = new WebClient())
                {
                    client.Headers.Add("User-Agent", "NetSecSetup");
                    var apiUrl = item.GitHubUrl.Replace("https://github.com/", "https://api.github.com/repos/") + "/releases/latest";
                    response = client.DownloadString(apiUrl);
                }

                var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
                var release = serializer.Deserialize<Dictionary<string, object>>(response);

                // Some GitHub-hosted tools (e.g. Win11Debloat) don't publish a compiled
                // .exe/.msi/.zip installer — they publish the raw PowerShell script itself
                // as the release asset. Recognize those too instead of failing outright.
                var assets = (ArrayList)release["assets"];
                string downloadUrl = null;
                string assetName = null;
                foreach (var extension in new[] { ".exe", ".msi", ".zip", ".ps1" })
                {
                    foreach (var assetObj in assets)
                    {
                        var asset = (Dictionary<string, object>)assetObj;
                        var name = (string)asset["name"];
                        if (name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                        {
                            downloadUrl = (string)asset["browser_download_url"];
                            assetName = name;
                            break;
                        }
                    }
                    if (downloadUrl != null)
                    {
                        break;
                    }
                }

                if (string.IsNullOrEmpty(downloadUrl))
                {
                    AppendLog("No suitable installer asset found for " + item.Name);
                    return -1;
                }

                // If the maintainers publish a sibling checksum file for this asset
                // (a common convention: "<file>.sha256" / "<file>.sha256sum"), verify
                // the download against it before running anything. Not every project
                // publishes one — when they don't, we say so rather than pretending.
                string expectedHash = null;
                foreach (var suffix in new[] { ".sha256", ".sha256sum", ".sha256.txt" })
                {
                    foreach (var assetObj in assets)
                    {
                        var asset = (Dictionary<string, object>)assetObj;
                        var name = (string)asset["name"];
                        if (!name.Equals(assetName + suffix, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        using (var hashClient = new WebClient())
                        {
                            hashClient.Headers.Add("User-Agent", "NetSecSetup");
                            var hashText = hashClient.DownloadString((string)asset["browser_download_url"]);
                            var match = System.Text.RegularExpressions.Regex.Match(hashText, "[0-9a-fA-F]{64}");
                            if (match.Success)
                            {
                                expectedHash = match.Value;
                            }
                        }
                        break;
                    }
                    if (expectedHash != null)
                    {
                        break;
                    }
                }

                AppendLog("Downloading " + item.Name + "...");
                var extensionUsed = Path.GetExtension(assetName);
                var tempPath = Path.Combine(Path.GetTempPath(), "NetSecSetup_" + item.Name.Replace(" ", "_") + extensionUsed);

                using (var client = new WebClient())
                {
                    client.Headers.Add("User-Agent", "NetSecSetup");
                    client.DownloadFile(downloadUrl, tempPath);
                }

                if (expectedHash != null)
                {
                    var actualHash = ComputeSha256(tempPath);
                    if (!actualHash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
                    {
                        AppendLog("✗ " + item.Name + " download does not match its published checksum — aborting for safety.");
                        return -1;
                    }
                    AppendLog("Checksum verified for " + item.Name + ".");
                }
                else
                {
                    AppendLog(item.Name + " does not publish a checksum file for this release; skipping verification.");
                }

                AppendLog("Installing " + item.Name + "...");

                if (extensionUsed.Equals(".ps1", StringComparison.OrdinalIgnoreCase))
                {
                    // Scripts like Win11Debloat present their own interactive menu and
                    // request their own elevation, so launch them in a visible window
                    // rather than trying to run them silently like a binary installer.
                    var scriptArguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + tempPath + "\"";
                    return await RunInteractiveProcessAsync("powershell.exe", scriptArguments);
                }

                if (extensionUsed.Equals(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    // Unlike Win11Debloat's disposable script, tools like Ghidra ship as a
                    // portable application archive with no real installer — extract them
                    // somewhere permanent (Program Files) instead of Temp, or the "install"
                    // vanishes on the next reboot/cleanup and the user can never find it again.
                    var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                    var extractPath = Path.Combine(programFiles, "NetSecSetup Tools", item.Name.Replace(" ", "_"));
                    if (Directory.Exists(extractPath))
                    {
                        Directory.Delete(extractPath, true);
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(extractPath));
                    ZipFile.ExtractToDirectory(tempPath, extractPath);

                    // Archives sometimes wrap everything in a single top-level folder
                    // (e.g. ghidra_11.2_PUBLIC/...); look for the launcher wherever it is.
                    // "*Run.bat" catches both a plain "Run.bat" and Ghidra's "ghidraRun.bat".
                    var runBat = Directory.GetFiles(extractPath, "*Run.bat", SearchOption.AllDirectories).FirstOrDefault();
                    if (runBat != null)
                    {
                        var launchResult = await RunInteractiveProcessAsync(runBat, string.Empty);
                        AppendLog(item.Name + " was installed to " + extractPath + ". Run \"" + Path.GetFileName(runBat) + "\" there to launch it again later.");
                        return launchResult;
                    }

                    var ps1 = Directory.GetFiles(extractPath, "*.ps1", SearchOption.AllDirectories).FirstOrDefault();
                    if (ps1 != null)
                    {
                        var scriptArguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + ps1 + "\"";
                        return await RunInteractiveProcessAsync("powershell.exe", scriptArguments);
                    }

                    AppendLog(item.Name + " was extracted to " + extractPath + ", but no runnable script (Run.bat/*.ps1) was found inside.");
                    return 0;
                }

                return await RunProcessAsync(tempPath, "/S");
            }
            catch (Exception ex)
            {
                AppendLog("GitHub install failed for " + item.Name + ": " + ex.Message);
                return -1;
            }
        }

        private static string ComputeSha256(string filePath)
        {
            using (var sha256 = System.Security.Cryptography.SHA256.Create())
            using (var stream = File.OpenRead(filePath))
            {
                var hash = sha256.ComputeHash(stream);
                var builder = new StringBuilder();
                foreach (var b in hash)
                {
                    builder.Append(b.ToString("x2"));
                }
                return builder.ToString();
            }
        }

        private async Task<int> InstallFromDirectUrlAsync(PackageEntry item)
        {
            if (string.IsNullOrEmpty(item.DirectUrl))
            {
                AppendLog("No direct download URL specified for " + item.Name);
                return -1;
            }

            try
            {
                System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;

                AppendLog("Downloading " + item.Name + " from its official source...");
                var extensionUsed = Path.GetExtension(item.DirectUrl);
                if (string.IsNullOrEmpty(extensionUsed))
                {
                    extensionUsed = ".exe";
                }
                var tempPath = Path.Combine(Path.GetTempPath(), "NetSecSetup_" + item.Name.Replace(" ", "_") + extensionUsed);

                using (var client = new WebClient())
                {
                    client.Headers.Add("User-Agent", "NetSecSetup");
                    client.DownloadFile(item.DirectUrl, tempPath);
                }

                // Google doesn't publish a fetchable checksum for this file, so there's
                // nothing to verify it against — but logging the hash still gives an
                // audit trail if you ever need to compare it against a known-good copy.
                AppendLog(item.Name + " SHA256: " + ComputeSha256(tempPath));

                AppendLog("Installing " + item.Name + "...");

                if (extensionUsed.Equals(".msi", StringComparison.OrdinalIgnoreCase))
                {
                    return await RunProcessAsync("msiexec.exe", "/i \"" + tempPath + "\" /qn /norestart");
                }

                return await RunProcessAsync(tempPath, "/S");
            }
            catch (Exception ex)
            {
                AppendLog("Direct download install failed for " + item.Name + ": " + ex.Message);
                return -1;
            }
        }

        private async Task<int> RunInteractiveProcessAsync(string executable, string arguments)
        {
            // NetSecSetup itself already requires "requireAdministrator" (see app.manifest),
            // so a direct child process inherits that elevated token — no extra "runas"
            // verb needed here, which would otherwise risk a redundant UAC prompt.
            var info = new ProcessStartInfo(executable, arguments)
            {
                UseShellExecute = true
            };

            using (var process = new Process { StartInfo = info })
            {
                try
                {
                    process.Start();
                }
                catch (System.ComponentModel.Win32Exception ex)
                {
                    AppendLog("Failed to launch " + executable + ": " + ex.Message);
                    return -1;
                }

                await Task.Factory.StartNew(process.WaitForExit);
                return process.ExitCode;
            }
        }

        private void ToggleControls(bool enabled)
        {
            installButton.Enabled = enabled;
            selectRecommendedButton.Enabled = enabled;
            selectAllButton.Enabled = enabled;
            deselectAllButton.Enabled = enabled;
            themeButton.Enabled = enabled;
            foreach (var checkBox in selection.Values)
            {
                checkBox.Enabled = enabled;
            }
        }

        private void ApplyTheme()
        {
            var background = darkMode ? Color.FromArgb(15, 23, 42) : Color.FromArgb(246, 248, 252);
            var surface = darkMode ? Color.FromArgb(30, 41, 59) : Color.White;
            var primaryText = darkMode ? Color.FromArgb(241, 245, 249) : Color.FromArgb(15, 23, 42);
            var secondaryText = darkMode ? Color.FromArgb(148, 163, 184) : Color.FromArgb(71, 85, 105);
            var accent = darkMode ? Color.FromArgb(56, 189, 248) : Color.FromArgb(2, 132, 199);
            var subtleButton = darkMode ? Color.FromArgb(51, 65, 85) : Color.FromArgb(226, 232, 240);

            BackColor = background;
            shell.BackColor = background;
            selectionPanel.BackColor = surface;
            selections.BackColor = surface;
            title.ForeColor = primaryText;
            subtitle.ForeColor = secondaryText;
            status.ForeColor = secondaryText;
            logLabel.ForeColor = primaryText;
            log.BackColor = darkMode ? Color.FromArgb(10, 16, 29) : Color.FromArgb(235, 240, 246);
            log.ForeColor = primaryText;

            foreach (var categoryLabel in categoryLabels)
            {
                categoryLabel.ForeColor = accent;
                categoryLabel.BackColor = surface;
            }
            foreach (var checkBox in selection.Values)
            {
                checkBox.ForeColor = primaryText;
                checkBox.BackColor = surface;
            }

            var searchLabelControl = searchBox.Parent != null ? searchBox.Parent.Controls.OfType<Label>().FirstOrDefault() : null;
            if (searchLabelControl != null)
            {
                searchLabelControl.ForeColor = secondaryText;
            }
            searchBox.BackColor = surface;
            searchBox.ForeColor = primaryText;
            updateLink.LinkColor = accent;
            updateLink.ActiveLinkColor = accent;

            foreach (var pb in progressBars.Values)
            {
                pb.BackColor = darkMode ? Color.FromArgb(10, 16, 29) : Color.FromArgb(235, 240, 246);
                pb.ForeColor = accent;
            }

            StyleButton(installButton, accent, Color.White);
            StyleButton(selectRecommendedButton, subtleButton, primaryText);
            StyleButton(selectAllButton, subtleButton, primaryText);
            StyleButton(deselectAllButton, subtleButton, primaryText);
            StyleButton(saveProfileButton, subtleButton, primaryText);
            StyleButton(loadProfileButton, subtleButton, primaryText);
            StyleButton(themeButton, subtleButton, primaryText);
            themeButton.Text = darkMode ? "Light mode" : "Dark mode";

            logPanel.BackColor = log.BackColor;
            cardBorderColor = subtleButton;
            selectionPanel.Invalidate();
            logPanel.Invalidate();
        }

        private void DrawCardBorder(object sender, PaintEventArgs e)
        {
            var control = (Control)sender;
            if (control.Width <= 2 || control.Height <= 2)
            {
                return;
            }

            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, control.Width - 1, control.Height - 1);
            using (var path = RoundedRectangle(rect, 10))
            using (var pen = new Pen(cardBorderColor, 1))
            {
                e.Graphics.DrawPath(pen, path);
            }
        }

        private static void StyleButton(Button button, Color background, Color foreground)
        {
            button.UseVisualStyleBackColor = false;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.BackColor = background;
            button.ForeColor = foreground;
            button.Cursor = Cursors.Hand;
            button.FlatAppearance.MouseOverBackColor = Lighten(background, 0.12f);
            button.FlatAppearance.MouseDownBackColor = Darken(background, 0.12f);

            // Give buttons a soft pill shape instead of Windows' default hard rectangle.
            ApplyRoundedRegion(button);
            button.SizeChanged -= ButtonOnSizeChanged;
            button.SizeChanged += ButtonOnSizeChanged;
        }

        private static void ButtonOnSizeChanged(object sender, EventArgs e)
        {
            ApplyRoundedRegion((Button)sender);
        }

        private static void ApplyRoundedRegion(Button button)
        {
            if (button.Width <= 0 || button.Height <= 0)
            {
                return;
            }

            const int radius = 8;
            var bounds = new Rectangle(0, 0, button.Width, button.Height);
            using (var path = RoundedRectangle(bounds, radius))
            {
                var oldRegion = button.Region;
                button.Region = new Region(path);
                if (oldRegion != null)
                {
                    oldRegion.Dispose();
                }
            }
        }

        private static GraphicsPath RoundedRectangle(Rectangle bounds, int radius)
        {
            var diameter = radius * 2;
            var path = new GraphicsPath();
            var arc = new Rectangle(bounds.Location, new Size(diameter, diameter));

            path.AddArc(arc, 180, 90);
            arc.X = bounds.Right - diameter;
            path.AddArc(arc, 270, 90);
            arc.Y = bounds.Bottom - diameter;
            path.AddArc(arc, 0, 90);
            arc.X = bounds.Left;
            path.AddArc(arc, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static Color Lighten(Color color, float amount)
        {
            return Color.FromArgb(
                color.A,
                (int)Math.Min(255, color.R + (255 - color.R) * amount),
                (int)Math.Min(255, color.G + (255 - color.G) * amount),
                (int)Math.Min(255, color.B + (255 - color.B) * amount));
        }

        private static Color Darken(Color color, float amount)
        {
            return Color.FromArgb(
                color.A,
                (int)Math.Max(0, color.R * (1 - amount)),
                (int)Math.Max(0, color.G * (1 - amount)),
                (int)Math.Max(0, color.B * (1 - amount)));
        }

        private void AppendLog(string message)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<string>(AppendLog), message);
                return;
            }

            log.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message + Environment.NewLine);
            log.SelectionStart = log.TextLength;
            log.ScrollToCaret();
        }
    }

    internal enum InstallerKind
    {
        Winget,
        Wsl,
        GitHub,
        DirectUrl
    }

    internal sealed class PackageEntry
    {
        public PackageEntry(string name, string id, string description, string category, InstallerKind kind, bool selectedByDefault, bool useNameLookup = false, string githubUrl = null, string directUrl = null)
        {
            Name = name;
            Id = id;
            Description = description;
            Category = category;
            Kind = kind;
            SelectedByDefault = selectedByDefault;
            UseNameLookup = useNameLookup;
            GitHubUrl = githubUrl;
            DirectUrl = directUrl;
        }

        public string Name { get; private set; }
        public string Id { get; private set; }
        public string Description { get; private set; }
        public string Category { get; private set; }
        public InstallerKind Kind { get; private set; }
        public bool SelectedByDefault { get; private set; }
        public bool UseNameLookup { get; private set; }
        public string GitHubUrl { get; private set; }
        public string DirectUrl { get; private set; }
    }
}
