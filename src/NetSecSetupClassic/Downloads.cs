using System;
using System.IO;
using System.Net;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Threading;
using System.Web.Script.Serialization;

namespace NetSecSetup
{
    internal sealed class ReleaseInfo
    {
        public Asset[] assets { get; set; }
    }

    internal sealed class Asset
    {
        public string name { get; set; }
        public string browser_download_url { get; set; }
        public string digest { get; set; }
        public long size { get; set; }
    }

    internal static class Downloads
    {
        internal static Uri Https(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || uri.Scheme != Uri.UriSchemeHttps ||
                uri.UserInfo.Length != 0) throw new InvalidDataException("Expected an HTTPS download URL.");
            return uri;
        }

        internal static string FolderName(string name)
        {
            if (String.IsNullOrWhiteSpace(name) || name != name.Trim() || name.EndsWith(".") ||
                name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Contains("/") || name.Contains("\\"))
                throw new InvalidDataException("Invalid package folder name.");
            return name.Replace(" ", "_");
        }

        internal static Asset Choose(string id, Asset[] assets)
        {
            if (assets == null) throw new InvalidDataException("Missing release assets.");
            string pattern = @"\.(exe|msi|zip)$";
            if (Catalog.Eq(id, "Ghidra")) pattern = @"^ghidra_[0-9.]+_PUBLIC_[0-9]+\.zip$";
            if (Catalog.Eq(id, "GNS3")) pattern = @"^GNS3-[0-9.]+-all-in-one\.exe$";
            if (Catalog.Eq(id, "Win11Debloat")) pattern = @"^Win11Debloat\.zip$";
            var found = assets.Where(a => a != null && Regex.IsMatch(a.name ?? "", pattern, RegexOptions.IgnoreCase)).ToArray();
            if (found.Length != 1 || found[0].size <= 0)
                throw new InvalidDataException("Cannot identify one complete Windows package for " + id + ". Review the official release.");
            return found[0];
        }

        internal static string Hash(Asset asset, Asset[] assets, Func<string, string> read)
        {
            if (!String.IsNullOrEmpty(asset.digest))
            {
                if (!Regex.IsMatch(asset.digest, @"^sha256:[\da-fA-F]{64}$"))
                    throw new InvalidDataException("Invalid SHA-256 digest.");
                return asset.digest.Substring(7);
            }
            foreach (string suffix in new[] { ".sha256", ".sha256sum", ".sha256.txt" })
            {
                var sidecar = assets.FirstOrDefault(a => Catalog.Eq(a.name, asset.name + suffix));
                if (sidecar == null) continue;
                var m = Regex.Match(read(sidecar.browser_download_url), @"(?<![0-9a-fA-F])[0-9a-fA-F]{64}(?![0-9a-fA-F])");
                if (m.Success) return m.Value;
            }
            throw new InvalidDataException("No published SHA-256 found. Nothing was executed.");
        }

        private static HttpWebResponse Open(string url)
        {
            var request = (HttpWebRequest)WebRequest.Create(Https(url));
            request.Timeout = 30000;
            request.ReadWriteTimeout = 60000;
            request.UserAgent = "NetSec-Forge/1.3";
            var response = (HttpWebResponse)request.GetResponse();
            if (response.ResponseUri.Scheme != Uri.UriSchemeHttps || response.StatusCode != HttpStatusCode.OK ||
                response.ContentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
            {
                response.Close();
                throw new InvalidDataException("Unexpected download response. Check the URL and connection.");
            }
            return response;
        }

        private static string ReadText(string url)
        {
            using (var response = Open(url))
            using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                return reader.ReadToEnd();
        }

        internal static Asset Latest(PackageEntry item, out string sha256)
        {
            string path = Https(item.GitHubUrl).AbsolutePath.TrimEnd('/');
            var release = new JavaScriptSerializer().Deserialize<ReleaseInfo>(
                ReadText("https://api.github.com/repos" + path + "/releases/latest"));
            var asset = Choose(item.Id, release.assets);
            sha256 = Hash(asset, release.assets, ReadText);
            return asset;
        }

        // Never present a partial file as an executable. The caller owns the unique
        // working directory and removes it after the installer finishes.
        internal static void CopyChecked(Stream source, string path, long size, string expected, Action<int> progress)
        {
            string partial = path + ".part";
            try
            {
                long total = 0;
                int last = -1;
                using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var hash = SHA256.Create())
                {
                    var buffer = new byte[128 * 1024];
                    int count;
                    while ((count = source.Read(buffer, 0, buffer.Length)) != 0)
                    {
                        output.Write(buffer, 0, count);
                        hash.TransformBlock(buffer, 0, count, buffer, 0);
                        total += count;
                        if (size > 0)
                        {
                            int percent = (int)Math.Min(99, (100L * total) / size);
                            if (percent != last) { progress(percent); last = percent; }
                        }
                    }
                    if (total == 0 || (size > 0 && size != total))
                        throw new EndOfStreamException("Incomplete download. Received " + total + " of " + size + " bytes.");
                    hash.TransformFinalBlock(new byte[0], 0, 0);
                    if (expected != null && !Catalog.Eq(BitConverter.ToString(hash.Hash).Replace("-", ""), expected))
                        throw new InvalidDataException("SHA-256 mismatch. Download rejected.");
                }
                File.Move(partial, path);
                progress(100);
            }
            finally { if (File.Exists(partial)) File.Delete(partial); }
        }

        internal static void Fetch(string url, string path, long size, string expected, Action<int> progress, Action<string> log)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    using (var response = Open(url))
                    using (var input = response.GetResponseStream())
                    {
                        if (size > 0 && response.ContentLength >= 0 && size != response.ContentLength)
                            throw new EndOfStreamException("Release size differs from the server response.");
                        CopyChecked(input, path, size > 0 ? size : response.ContentLength, expected, progress);
                    }
                    return;
                }
                catch (Exception error)
                {
                    var web = error as WebException;
                    if (web != null && web.Response != null) web.Response.Close();
                    if (attempt >= 3 || error is InvalidDataException ||
                        (web == null && !(error is IOException)) ||
                        (web != null && (web.Status == WebExceptionStatus.ProtocolError ||
                        web.Status == WebExceptionStatus.TrustFailure))) throw;
                    log(error.Message + " Retrying download (" + (attempt + 1) + "/3).");
                    Thread.Sleep(1000 * attempt);
                }
            }
        }
    }
}
