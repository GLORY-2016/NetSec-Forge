using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace NetSecSetup
{
    // Use typed arrays. The untyped serializer can return ArrayList or object[].
    internal sealed class PackageFile
    {
        public PackageRecord[] Packages { get; set; }
        public Dictionary<string, string[]> Dependencies { get; set; }
    }

    internal sealed class PackageRecord
    {
        public string Name { get; set; }
        public string Id { get; set; }
        public string Description { get; set; }
        public string Category { get; set; }
        public string InstallerKind { get; set; }
        public bool SelectedByDefault { get; set; }
        public bool UseNameLookup { get; set; }
        public string GitHubUrl { get; set; }
        public string DirectUrl { get; set; }
    }

    internal sealed class Catalog
    {
        internal readonly List<PackageEntry> Items = new List<PackageEntry>();
        private readonly Dictionary<string, string[]> requires =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        internal string Origin;

        internal static string Embedded()
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("NetSecSetup.packages.json"))
            {
                if (stream == null) throw new InvalidDataException("Rebuild with Build-PortableExe.cmd to include the catalog.");
                using (var reader = new StreamReader(stream)) return reader.ReadToEnd();
            }
        }

        internal static Catalog Load(string directory)
        {
            string main = Path.Combine(directory, "packages.json");
            string custom = Path.Combine(directory, "custom-packages.json");
            var result = new Catalog();
            bool external = File.Exists(main);
            result.Apply(external ? File.ReadAllText(main) : Embedded());
            result.Origin = external ? "packages.json" : "embedded catalog";
            if (File.Exists(custom))
            {
                result.Apply(File.ReadAllText(custom));
                result.Origin += " + custom-packages.json";
            }
            result.Validate();
            return result;
        }

        internal void Apply(string json)
        {
            var file = new JavaScriptSerializer().Deserialize<PackageFile>(json);
            if (file == null || file.Packages == null) throw new InvalidDataException("Missing Packages array.");
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in file.Packages)
            {
                InstallerKind kind;
                if (p == null || String.IsNullOrWhiteSpace(p.Name) || !seen.Add(p.Name) ||
                    String.IsNullOrWhiteSpace(p.Category) || !Enum.TryParse(p.InstallerKind, true, out kind) ||
                    !Enum.IsDefined(typeof(InstallerKind), kind))
                    throw new InvalidDataException("Invalid or duplicate package name, category or installer kind.");
                if (kind == InstallerKind.Winget &&
                    !Regex.IsMatch(p.Id ?? "", p.UseNameLookup ? @"^[a-zA-Z0-9][a-zA-Z0-9 _+().-]*$" : @"^[a-zA-Z0-9][a-zA-Z0-9._+-]*$"))
                    throw new InvalidDataException("Invalid WinGet identifier for " + p.Name);
                if (kind == InstallerKind.GitHub &&
                    !Regex.IsMatch(p.GitHubUrl ?? "", @"^https://github\.com/[\w.-]+/[\w.-]+/?$"))
                    throw new InvalidDataException("Expected https://github.com/owner/repository for " + p.Name);
                if (kind == InstallerKind.DirectUrl) Downloads.Https(p.DirectUrl);
                if (kind == InstallerKind.GitHub) Downloads.FolderName(p.Name);
                var entry = new PackageEntry(p.Name, p.Id, p.Description ?? "", p.Category, kind,
                    p.SelectedByDefault, p.UseNameLookup, p.GitHubUrl, p.DirectUrl);
                int index = Items.FindIndex(x => Eq(x.Name, p.Name));
                if (index < 0) Items.Add(entry);
                else Items[index] = entry;
            }
            if (file.Dependencies != null)
                foreach (var pair in file.Dependencies) requires[pair.Key] = pair.Value ?? new string[0];
        }

        internal static bool Eq(string a, string b) { return String.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        internal PackageEntry Find(string name)
        {
            if (Eq(name, "Visual Studio Community")) name = "Visual Studio";
            return Items.FirstOrDefault(p => Eq(p.Name, name));
        }

        internal IEnumerable<PackageEntry> Prerequisites(PackageEntry item)
        {
            string[] names;
            if (!requires.TryGetValue(item.Name, out names)) yield break;
            foreach (string name in names)
            {
                var found = Find(name);
                if (found == null) throw new InvalidDataException("Missing prerequisite for " + item.Name + ": " + name);
                yield return found;
            }
        }

        internal void Validate()
        {
            if (Items.Count == 0) throw new InvalidDataException("No packages in the catalog.");
            foreach (string name in requires.Keys)
                if (Find(name) == null) throw new InvalidDataException("Unknown dependency owner: " + name);
            if (Find("Ghidra") != null && Find("Java JDK 25") == null)
                throw new InvalidDataException("Old catalog detected. Use the matching packages.json or run the new EXE alone in a clean folder.");
            Plan(Items.Select(x => x.Name));
        }

        internal List<PackageEntry> Plan(IEnumerable<string> requested)
        {
            var ordered = new List<PackageEntry>();
            var visiting = new HashSet<PackageEntry>();
            foreach (string name in requested)
            {
                var item = Find(name);
                if (item == null) throw new InvalidDataException("Unknown package: " + name);
                Visit(item, ordered, visiting);
            }
            return ordered;
        }

        private void Visit(PackageEntry item, List<PackageEntry> ordered, HashSet<PackageEntry> visiting)
        {
            if (ordered.Contains(item)) return;
            if (!visiting.Add(item)) throw new InvalidDataException("Circular dependency at " + item.Name);
            foreach (var dep in Prerequisites(item)) Visit(dep, ordered, visiting);
            visiting.Remove(item);
            ordered.Add(item);
        }
    }

    internal enum Outcome { Installed, Present, Restart, Blocked, Unverified, Failed, Manual }

    internal sealed class InstallPlan
    {
        private readonly Catalog catalog;
        internal readonly List<PackageEntry> Items;
        internal readonly Dictionary<PackageEntry, Outcome> Results = new Dictionary<PackageEntry, Outcome>();

        internal InstallPlan(Catalog source, IEnumerable<string> names)
        {
            catalog = source;
            Items = catalog.Plan(names);
        }

        internal static bool Ready(Outcome result)
        {
            return result == Outcome.Installed || result == Outcome.Present;
        }

        internal static bool Retryable(Outcome result)
        {
            return result == Outcome.Failed || result == Outcome.Unverified || result == Outcome.Blocked;
        }

        internal bool CanRetry
        {
            get { return Results.Values.Any(r => r == Outcome.Failed || r == Outcome.Unverified); }
        }

        // Run one installer at a time. A dependent is never attempted after an unresolved
        // prerequisite. Retrying uses the same order and retains earlier successes.
        internal void Run(Func<PackageEntry, Outcome> install, Action<string> log,
            Action<PackageEntry, Outcome?> notify)
        {
            foreach (var item in Items)
            {
                Outcome result;
                if (Results.TryGetValue(item, out result) && !Retryable(result)) continue;
                var blocked = catalog.Prerequisites(item).FirstOrDefault(x => !Ready(Results[x]));
                if (blocked != null)
                {
                    result = Outcome.Blocked;
                    log(item.Name + " is waiting for " + blocked.Name + " (" + Results[blocked] + ").");
                }
                else
                {
                    notify(item, null);
                    log("Checking " + item.Name + "...");
                    try { result = install(item); }
                    catch (Exception e)
                    {
                        log(item.Name + ": " + e.GetBaseException().Message);
                        result = Outcome.Failed;
                    }
                }
                Results[item] = result;
                log(item.Name + " - " + result);
                notify(item, result);
            }
        }

        internal string Summary()
        {
            return String.Join("   |   ", Results.Values.GroupBy(r => r).Select(g => g.Key + ": " + g.Count()));
        }

        internal int ExitCode()
        {
            if (Results.Values.Any(r => r == Outcome.Failed || r == Outcome.Unverified)) return 1;
            if (Results.Values.Contains(Outcome.Restart)) return 3010;
            if (Results.Values.Any(r => !Ready(r))) return 2;
            return 0;
        }
    }
}
