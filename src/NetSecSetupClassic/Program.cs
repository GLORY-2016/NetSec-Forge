using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Web.Script.Serialization;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: System.Reflection.AssemblyVersion("1.3.0.0")]
[assembly: System.Reflection.AssemblyProduct("NetSec Forge")]

namespace NetSecSetup
{
    internal static class Program
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern bool AttachConsole(uint processId);

        [STAThread]
        private static int Main(string[] args)
        {
            bool cli = args.Length != 0;
            if (cli) AttachConsole(0xffffffff);
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            try
            {
                var catalog = Catalog.Load(AppDomain.CurrentDomain.BaseDirectory);
                if (cli) return RunCommand(catalog, args);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var form = new SetupForm(catalog)) Application.Run(form);
                return 0;
            }
            catch (Exception error)
            {
                if (cli) Console.Error.WriteLine(error.Message);
                else MessageBox.Show(error.Message, "NetSec Forge", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        internal static int RunCommand(Catalog catalog, string[] args)
        {
            if (args[0] != "--install" && args[0] != "-i" && args[0] != "--plan")
            {
                Console.Error.WriteLine("Usage: NetSecSetup.exe --plan|--install <names...> [--yes]");
                return 1;
            }
            bool yes = args.Contains("--yes") || args.Contains("-y");
            var requested = args.Skip(1).Where(s => s != "--yes" && s != "-y").ToList();
            if (requested.Count == 0) { Console.Error.WriteLine("Specify at least one package."); return 1; }
            var plan = new InstallPlan(catalog, requested);
            Console.WriteLine("Installation order: " + String.Join(", ", plan.Items.Select(p => p.Name)));
            if (args[0] == "--plan") return 0;
            if (!yes)
            {
                Console.Write("Continue? (y/N): ");
                if (!Catalog.Eq(Console.ReadLine(), "y")) return 2;
            }
            var engine = new Installer(Console.WriteLine, (p, n) => { }, false);
            plan.Run(engine.Install, Console.WriteLine, (p, r) => { });
            Console.WriteLine(plan.Summary());
            return plan.ExitCode();
        }
    }

    internal sealed class SetupForm : Form
    {
        private readonly Catalog catalog;
        private readonly List<PackageEntry> packages;
        private readonly ComboBox preset = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 172 };
        private readonly Button presetButton = new Button { Text = "Use preset", AutoSize = true };
        private readonly Button saveLogButton = new Button { Text = "Save log", AutoSize = true };
        private readonly Button toolsButton = new Button { Text = "Open tools", AutoSize = true };

        private readonly Dictionary<PackageEntry, CheckBox> selection = new Dictionary<PackageEntry, CheckBox>();
        private readonly Dictionary<PackageEntry, ProgressBar> progressBars = new Dictionary<PackageEntry, ProgressBar>();
        private readonly Dictionary<PackageEntry, Label> statusIcons = new Dictionary<PackageEntry, Label>();
        private readonly Dictionary<PackageEntry, FlowLayoutPanel> packageRows = new Dictionary<PackageEntry, FlowLayoutPanel>();
        private readonly Dictionary<string, Label> categoryLabelsByName = new Dictionary<string, Label>();
        private readonly List<Label> categoryLabels = new List<Label>();
        private readonly Label title = new Label { Text = "NetSec Forge", Font = new Font("Segoe UI Semibold", 20), AutoSize = true, Margin = new Padding(0, 0, 0, 3) };
        private readonly Label subtitle = new Label { Text = "Windows setup  /  1.3.0", AutoSize = true, ForeColor = Color.DimGray };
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
        private const string AppVersion = "1.3.0";
        private const string ProjectRepoUrl = "https://github.com/GLORY-2016/NetSec-Forge";
        private Color cardBorderColor = Color.FromArgb(51, 65, 85);
        private bool darkMode = true;
        private bool installing;

        public SetupForm(Catalog source, bool checkUpdates = true)
        {
            Text = "NetSec Forge";
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(780, 690);
            Size = new Size(900, 820);
            Font = new Font("Segoe UI", 10);

            catalog = source;
            packages = source.Items;
            FormClosing += delegate(object sender, FormClosingEventArgs e)
            {
                if (installing && e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    MessageBox.Show("An installation is still running. Wait for the summary before closing NetSec Forge.");
                }
            };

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
                using (var stream = typeof(SetupForm).Assembly.GetManifestResourceStream("NetSecSetup.logo.png"))
                using (var original = Image.FromStream(stream))
                    logoBox.Image = new Bitmap(original, new Size(48, 48));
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
            preset.Items.AddRange(new object[] { "Fresh PC", "Office & study", "Developer", "Network student" });
            preset.SelectedIndex = 0;
            presetButton.Click += delegate { UsePreset(); };
            toolsButton.Click += delegate
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NetSecSetup Tools");
                if (Directory.Exists(dir)) Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
                else MessageBox.Show("Portable tools will appear here after extraction.");
            };
            saveLogButton.Click += delegate
            {
                using (var d = new SaveFileDialog { Filter = "Text log (*.txt)|*.txt", FileName = "NetSec-Forge-log.txt" })
                {
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    try { File.WriteAllText(d.FileName, log.Text, Encoding.UTF8); }
                    catch (Exception ex) { MessageBox.Show(ex.Message, "Could not save the log"); }
                }
            };
            searchRow.WrapContents = true;
            searchRow.Controls.Add(preset);
            searchRow.Controls.Add(presetButton);
            searchRow.Controls.Add(toolsButton);
            searchRow.Controls.Add(saveLogButton);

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
            AppendLog(packages.Count + " packages from " + catalog.Origin + ". Choose a preset or select individual apps.");
            AppendLog("Use preset replaces your current selection. Ghidra includes JDK 25. Docker includes WSL + Ubuntu.");
            if (PresetNames(0).All(name => catalog.Find(name) != null)) UsePreset();
            UpdateCount();
            if (checkUpdates) CheckForUpdatesAsync();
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
                        MaximumSize = new Size(540, 0),
                        Margin = new Padding(0, 3, 8, 3)
                    };
                    var capturedItem = item;
                    checkBox.CheckedChanged += delegate { EnforceCompressionChoice(capturedItem, checkBox); UpdateCount(); };
                    selection[item] = checkBox;

                    var progressBar = new ProgressBar
                    {
                        Width = 110,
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

                    panel.Controls.Add(statusIcon);
                    panel.Controls.Add(checkBox);
                    panel.Controls.Add(progressBar);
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

        private void UpdateCount()
        {
            int count = selection.Values.Count(c => c.Checked);
            installButton.Text = "Install selected apps (" + count + ")";
            installButton.Enabled = !installing && count > 0;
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

                try
                {
                    var serializer = new JavaScriptSerializer();
                    File.WriteAllText(dialog.FileName, serializer.Serialize(chosen));
                    AppendLog("Saved profile with " + chosen.Count + " app(s) to " + dialog.FileName);
                }
                catch (Exception ex) { MessageBox.Show(ex.Message, "Could not save profile"); }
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
                    if (names == null || names.Count == 0) throw new InvalidDataException("This profile is empty.");
                    var nameSet = new HashSet<string>(names.Select(n => catalog.Find(n)).Where(p => p != null).Select(p => p.Name));
                    if (nameSet.Count == 0) throw new InvalidDataException("No packages in this profile matched the current catalog.");
                    searchBox.Clear();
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

                Version remote;
                if (Version.TryParse(tag, out remote) && remote > new Version(AppVersion))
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

        internal static string[] PresetNames(int index)
        {
            switch (index)
            {
                case 0: return new[] { "7-Zip", "Google Chrome", "VLC", "SumatraPDF", "Notepad++", "Visual C++ x64", "Visual C++ x86" };
                case 1: return new[] { "7-Zip", "Mozilla Firefox", "LibreOffice", "SumatraPDF", "VLC", "Everything" };
                case 2: return new[] { "7-Zip", "Git", "Python", "Visual Studio Code", "Node.js LTS", ".NET SDK", "Windows Terminal" };
                default: return new[] { "7-Zip", "Windows Terminal", "Wireshark", "GNS3", "Visual Studio Code", "Python" };
            }
        }

        private void UsePreset()
        {
            var chosen = new HashSet<string>(PresetNames(preset.SelectedIndex), StringComparer.OrdinalIgnoreCase);
            searchBox.Clear();
            foreach (var item in packages) selection[item].Checked = chosen.Contains(item.Name);
            AppendLog("Selected preset: " + preset.Text + ". Review the selection before installing.");
        }

        private void ShowProgress(PackageEntry item, int percent)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<PackageEntry, int>(ShowProgress), item, percent);
                return;
            }
            var bar = progressBars[item];
            bar.Style = percent < 0 ? ProgressBarStyle.Marquee : ProgressBarStyle.Blocks;
            if (percent >= 0) bar.Value = Math.Min(100, percent);
        }

        private void ShowOutcome(PackageEntry item, Outcome? result)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<PackageEntry, Outcome?>(ShowOutcome), item, result);
                return;
            }
            progressBars[item].Visible = result == null;
            if (!result.HasValue)
            {
                ShowProgress(item, -1);
                status.Text = "Working on " + item.Name + "...";
                SetStatusIcon(item, "...", Color.SteelBlue);
                return;
            }
            Color color = InstallPlan.Ready(result.Value) ? Color.SeaGreen :
                result == Outcome.Failed ? Color.IndianRed : Color.DarkOrange;
            SetStatusIcon(item, result.ToString(), color);
        }

        private async Task InstallSelectedAsync()
        {
            if (installing) return;
            var plan = new InstallPlan(catalog, packages.Where(p => selection[p].Checked).Select(p => p.Name));
            if (plan.Items.Count == 0)
            {
                MessageBox.Show("Select at least one app first.", "Nothing selected");
                return;
            }
            if (plan.Items.Any(p => p.Kind == InstallerKind.Winget) && !File.Exists(Installer.WingetPath()))
            {
                var choice = MessageBox.Show(this,
                    "Some selected apps need WinGet. On a new PC, allow Windows to finish registering App Installer. " +
                    "You can also update it in the Microsoft Store and check the WinGet app execution alias.\n\n" +
                    "Open Microsoft's App Installer page and pause setup?\n" +
                    "Choose No to continue. Packages that need WinGet may fail.",
                    "WinGet is not ready", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
                if (choice == DialogResult.Yes)
                {
                    const string url = "https://apps.microsoft.com/detail/9nblggh4nns1";
                    AppendLog("Update App Installer, then select Install again. " + url);
                    try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
                    catch (Exception ex) { AppendLog(ex.Message); }
                }
                if (choice != DialogResult.No) return;
            }
            string list = String.Join(", ", plan.Items.Select(p => p.Name));
            if (MessageBox.Show("Install or check these " + plan.Items.Count + " items including prerequisites?\n\n" + list +
                "\n\nWinGet installations accept the selected packages' agreements. Interactive setups may need your input.",
                "Review installation", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            installing = true;
            ToggleControls(false);
            log.Clear();
            searchBox.Clear();
            foreach (var item in packages) SetStatusIcon(item, "", Color.Gray);
            try
            {
                var engine = new Installer(AppendLog, ShowProgress, true);
                await Task.Run(() => plan.Run(engine.Install, AppendLog, ShowOutcome));
                if (plan.CanRetry && MessageBox.Show(plan.Summary() +
                    "\n\nRetry failed and unverified items, then recheck blocked dependents?",
                    "Review results", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                {
                    AppendLog("Retrying unresolved items...");
                    await Task.Run(() => plan.Run(engine.Install, AppendLog, ShowOutcome));
                }
                status.Text = plan.Summary();
                AppendLog(status.Text);
                if (plan.Results.Values.Contains(Outcome.Restart))
                    AppendLog("Restart Windows, then run the same selection again.");
                if (plan.Results.Values.Contains(Outcome.Manual))
                    AppendLog("Manual = files prepared for review only. Use Open tools to find them.");
            }
            catch (Exception ex)
            {
                status.Text = "Installation stopped unexpectedly.";
                AppendLog("Error: " + ex.Message);
            }
            finally
            {
                installing = false;
                ToggleControls(true);
            }
        }

        private void ToggleControls(bool enabled)
        {
            UpdateCount();
            selectRecommendedButton.Enabled = enabled;
            selectAllButton.Enabled = enabled;
            deselectAllButton.Enabled = enabled;
            themeButton.Enabled = enabled;
            preset.Enabled = presetButton.Enabled = toolsButton.Enabled = enabled;
            saveProfileButton.Enabled = loadProfileButton.Enabled = enabled;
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

            StyleButton(installButton, accent, darkMode ? background : Color.White);
            StyleButton(selectRecommendedButton, subtleButton, primaryText);
            StyleButton(selectAllButton, subtleButton, primaryText);
            StyleButton(deselectAllButton, subtleButton, primaryText);
            StyleButton(saveProfileButton, subtleButton, primaryText);
            StyleButton(loadProfileButton, subtleButton, primaryText);
            StyleButton(themeButton, subtleButton, primaryText);
            StyleButton(presetButton, subtleButton, primaryText);
            StyleButton(toolsButton, subtleButton, primaryText);
            StyleButton(saveLogButton, subtleButton, primaryText);
            preset.BackColor = surface;
            preset.ForeColor = primaryText;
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
