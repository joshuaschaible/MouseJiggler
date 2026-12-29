using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyProduct("Mouse Jiggler")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace MouseJigglerApp
{
    internal sealed class UpdateAsset
    {
        public string name { get; set; }
        public string state { get; set; }
        public string browser_download_url { get; set; }
        public string digest { get; set; }
        public int size { get; set; }
    }

    internal sealed class UpdateRelease
    {
        public string tag_name { get; set; }
        public bool? draft { get; set; }
        public bool? prerelease { get; set; }
        public UpdateAsset[] assets { get; set; }
        internal Version Version;
        internal UpdateAsset App, Manifest;
    }

    internal sealed class BuildRecord
    {
        public int schemaVersion { get; set; }
        public int protocolVersion { get; set; }
        public string appVersion { get; set; }
        public string executableSHA256 { get; set; }

        internal static BuildRecord Read(byte[] data, byte[] app)
        {
            var record = GitHubUpdates.Json<BuildRecord>(Encoding.UTF8.GetString(data).TrimStart('\uFEFF'));
            if (record.schemaVersion != 1 || record.protocolVersion != 1 ||
                !String.Equals(record.executableSHA256, GitHubUpdates.Hash(app), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The build record does not match Mouse Jiggler.");
            return record;
        }
    }

    internal static class GitHubUpdates
    {
        private const string Repository = "joshuaschaible/MouseJiggler";
        private const string Latest = "https://api.github.com/repos/" + Repository + "/releases/latest";
        internal const int MaxManifest = 64 * 1024;
        internal const int MaxExecutable = 16 * 1024 * 1024;

        internal static T Json<T>(string json) where T : class
        {
            try
            {
                var value = new JavaScriptSerializer { RecursionLimit = 32 }.Deserialize<T>(json);
                if (value != null) return value;
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            throw new InvalidDataException("The update information is invalid.");
        }

        internal static UpdateRelease Check(Version current)
        {
            var bytes = Get(new Uri(Latest), 1024 * 1024, false);
            return Parse(Encoding.UTF8.GetString(bytes), current);
        }

        internal static UpdateRelease Parse(string json, Version current)
        {
            var release = Json<UpdateRelease>(json);
            Version version;
            string tag = release.tag_name;
            if (release.draft != false || release.prerelease != false || String.IsNullOrEmpty(tag) ||
                tag[0] != 'v' || !Version.TryParse(tag.Substring(1), out version) ||
                version.Build < 0 || version.Revision >= 0 || tag != "v" + version ||
                version.Major > 65534 || version.Minor > 65534 || version.Build > 65534 ||
                version <= current) return null;
            release.Version = version;
            release.App = Asset(release, "MouseJiggler.exe", MaxExecutable);
            release.Manifest = Asset(release, "app-build.json", MaxManifest);
            return release;
        }

        private static UpdateAsset Asset(UpdateRelease release, string name, int limit)
        {
            string url = "https://github.com/" + Repository + "/releases/download/" + release.tag_name + "/" + name;
            UpdateAsset found = null;
            foreach (var asset in release.assets ?? new UpdateAsset[0])
            {
                if (asset == null || asset.name != name) continue;
                if (found != null || asset.browser_download_url != url || asset.state != "uploaded" ||
                    asset.size <= 0 || asset.size > limit || asset.digest == null || asset.digest.Length != 71 ||
                    !asset.digest.StartsWith("sha256:", StringComparison.Ordinal) ||
                    !Array.TrueForAll(asset.digest.Substring(7).ToCharArray(), Uri.IsHexDigit))
                    throw new InvalidDataException("Invalid release file details for " + name + ".");
                found = asset;
            }
            if (found == null) throw new InvalidDataException("This release is missing " + name + ".");
            return found;
        }

        internal static bool TrustedRedirect(Uri uri)
        {
            return uri != null && uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttps &&
                uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
                (uri.Host == "release-assets.githubusercontent.com" || uri.Host == "objects.githubusercontent.com" ||
                 uri.Host == "github-releases.githubusercontent.com");
        }

        private static byte[] Get(Uri uri, int limit, bool asset)
        {
            // Older .NET Framework targets can otherwise default to TLS 1.0.
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            for (int hop = 0; hop <= 3; hop++)
            {
                var request = (HttpWebRequest)WebRequest.Create(uri);
                request.AllowAutoRedirect = false;
                request.UserAgent = "MouseJiggler/" + AppUpdates.Current;
                request.Accept = asset ? "application/octet-stream" : "application/vnd.github+json";
                request.Timeout = request.ReadWriteTimeout = 20000;
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    int status = (int)response.StatusCode;
                    if (asset && (status == 301 || status == 302 || status == 303 || status == 307 || status == 308))
                    {
                        Uri next;
                        if (!Uri.TryCreate(response.Headers["Location"], UriKind.Absolute, out next) || !TrustedRedirect(next))
                            throw new InvalidDataException("Untrusted update download location.");
                        uri = next;
                        continue;
                    }
                    if (status != 200 || response.ContentLength > limit)
                        throw new InvalidDataException("Unexpected update response.");
                    using (var input = response.GetResponseStream())
                    using (var output = new MemoryStream())
                    {
                        var buffer = new byte[16384];
                        int count;
                        while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
                        {
                            if (output.Length + count > limit) throw new InvalidDataException("Update is too large.");
                            output.Write(buffer, 0, count);
                        }
                        return output.ToArray();
                    }
                }
            }
            throw new InvalidDataException("Too many update redirects.");
        }

        internal static string Hash(byte[] data)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "");
        }

        internal static byte[] ReadLocal(string path, int limit)
        {
            if (new FileInfo(path).Length > limit)
                throw new InvalidDataException("Unexpected size for " + Path.GetFileName(path) + ".");
            return File.ReadAllBytes(path);
        }

        internal static UpdatePackage Download(UpdateRelease release)
        {
            var manifest = Get(new Uri(release.Manifest.browser_download_url), release.Manifest.size, true);
            var app = Get(new Uri(release.App.browser_download_url), release.App.size, true);
            return Validate(release, app, manifest);
        }

        internal static UpdatePackage Validate(UpdateRelease release, byte[] exe, byte[] manifest)
        {
            if (exe.Length != release.App.size || manifest.Length != release.Manifest.size ||
                !String.Equals(release.App.digest, "sha256:" + Hash(exe), StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(release.Manifest.digest, "sha256:" + Hash(manifest), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The download failed GitHub SHA-256 verification.");
            if (BuildRecord.Read(manifest, exe).appVersion != release.Version.ToString())
                throw new InvalidDataException("The build record has a different version.");
            return new UpdatePackage(release.Version, exe, manifest);
        }
    }

    internal sealed class UpdatePackage
    {
        private readonly Version version;
        internal readonly byte[] Executable;
        private readonly byte[] manifest;
        private string installedApp, installedRecord;

        internal UpdatePackage(Version version, byte[] app, byte[] manifest)
        {
            this.version = version;
            Executable = app;
            this.manifest = manifest;
        }

        private static void Stage(string path, byte[] bytes)
        {
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(bytes, 0, bytes.Length);
                file.Flush(true);
            }
            if (GitHubUpdates.Hash(File.ReadAllBytes(path)) != GitHubUpdates.Hash(bytes))
                throw new InvalidDataException("Update verification on disk failed.");
        }

        internal void Install(string path)
        {
            string record = Path.Combine(Path.GetDirectoryName(path), "app-build.json");
            string backup = path + ".previous";
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            bool paired = File.Exists(record) && String.Equals(Path.GetFileName(path), "MouseJiggler.exe",
                StringComparison.OrdinalIgnoreCase);
            // Never overwrite an unrelated manifest or backup in a portable app folder.
            if (paired) CheckPair(record, path);
            if (File.Exists(backup) && FileVersionInfo.GetVersionInfo(backup).ProductName != "Mouse Jiggler")
                throw new IOException("Move the existing .previous file before updating.");
            if (paired && File.Exists(backup + ".json"))
            {
                if (!File.Exists(backup)) throw new IOException("Move the orphaned .previous.json file before updating.");
                CheckPair(backup + ".json", backup);
            }

            try
            {
                Stage(temp, Executable);
                var info = FileVersionInfo.GetVersionInfo(temp);
                if (info.ProductName != "Mouse Jiggler" || info.FileVersion != version + ".0")
                    throw new InvalidDataException("The downloaded application or its version is incorrect.");
                if (paired)
                {
                    Stage(temp + ".json", manifest);
                    File.Replace(temp + ".json", record, backup + ".json");
                    installedRecord = record;
                }
                // Same-volume replacement keeps the executable path intact even
                // when Windows still has the old image mapped in this process.
                File.Replace(temp, path, backup);
                installedApp = path;
            }
            catch
            {
                if (installedRecord != null) File.Replace(backup + ".json", record, null);
                throw;
            }
            finally
            {
                try { File.Delete(temp); File.Delete(temp + ".json"); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private static void CheckPair(string record, string app)
        {
            BuildRecord.Read(GitHubUpdates.ReadLocal(record, GitHubUpdates.MaxManifest),
                GitHubUpdates.ReadLocal(app, GitHubUpdates.MaxExecutable));
        }

        internal void RollBack()
        {
            File.Replace(installedApp + ".previous", installedApp, null);
            if (installedRecord != null)
                File.Replace(installedApp + ".previous.json", installedRecord, null);
        }
    }

    internal sealed class AppUpdates : IDisposable
    {
        internal static readonly Version Current = new Version(typeof(AppUpdates).Assembly.GetName().Version.ToString(3));
        private readonly MainForm form;
        private readonly string path = Application.ExecutablePath;
        private readonly string launchHash;
        private readonly Timer timer = new Timer();
        private readonly ToolStripMenuItem check = new ToolStripMenuItem();
        private const int FirstCheck = 30000, Retry = 60000, Interval = 12 * 60 * 60 * 1000;
        private bool busy, disposed, pending;

        internal AppUpdates(MainForm form)
        {
            this.form = form;
            // A sync client or a manual build may replace the file while this
            // process is open. Don't overwrite a different copy on disk.
            try { launchHash = GitHubUpdates.Hash(GitHubUpdates.ReadLocal(path, GitHubUpdates.MaxExecutable)); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (InvalidDataException) { }
            var menu = form.TrayIcon.ContextMenuStrip;
            var automatic = new ToolStripMenuItem("Automatic updates") {
                Checked = form.AutomaticUpdates, CheckOnClick = true, ForeColor = menu.ForeColor
            };
            automatic.CheckedChanged += delegate {
                form.AutomaticUpdates = automatic.Checked;
                Schedule(FirstCheck, null);
            };
            check.ForeColor = menu.ForeColor;
            check.Click += delegate { Check(true); };
            int index = menu.Items.Count - 1;
            menu.Items.Insert(index++, check);
            menu.Items.Insert(index++, automatic);
            menu.Items.Insert(index, new ToolStripSeparator());
            timer.Tick += delegate { if (!pending || CanRestart) Check(false); };
            Schedule(FirstCheck, null);
        }

        private bool CanRestart
        {
            get { return !form.Visible && !form.IsJiggling && !form.TrayIcon.ContextMenuStrip.Visible; }
        }

        private void Schedule(int delay, Version available)
        {
            timer.Stop();
            pending = available != null && form.AutomaticUpdates;
            check.Text = pending ? "Install v" + available + "..." : "Check for updates...  (v" + Current + ")";
            timer.Interval = pending ? Retry : delay;
            timer.Enabled = form.AutomaticUpdates;
        }

        private void Notify(string message, bool error)
        {
            MessageBox.Show(form.Visible ? form : null, message, "Mouse Jiggler", MessageBoxButtons.OK,
                error ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        }

        private async void Check(bool manual)
        {
            if (busy || disposed || (!manual && !form.AutomaticUpdates)) return;
            busy = true;
            timer.Stop();
            check.Enabled = false;
            check.Text = "Checking for updates...";
            Version deferred = null;
            try
            {
                var release = await Task.Run(() => GitHubUpdates.Check(Current));
                if (disposed || (!manual && !form.AutomaticUpdates)) return;
                if (release == null)
                {
                    if (manual) Notify("Mouse Jiggler v" + Current + " is up to date.", false);
                    return;
                }
                if (!manual && !CanRestart)
                {
                    deferred = release.Version;
                    return;
                }
                if (manual)
                {
                    if (form.IsJiggling)
                    {
                        deferred = release.Version;
                        Notify("Version " + release.Version + " is available. Stop jiggling before installing it.", false);
                        return;
                    }
                    if (MessageBox.Show(form.Visible ? form : null,
                        "Install Mouse Jiggler v" + release.Version + " from GitHub and restart now?",
                        "Mouse Jiggler", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                }
                check.Text = "Downloading v" + release.Version + "...";
                var package = await Task.Run(() => GitHubUpdates.Download(release));
                if (disposed || (!manual && !form.AutomaticUpdates)) return;
                // Recheck on the UI thread in case a shortcut or Stream Deck
                // toggle arrived while the files were downloading.
                if (form.IsJiggling || (!manual && !CanRestart))
                {
                    deferred = release.Version;
                    if (manual) Notify("Jiggling started. The update has been postponed.", false);
                    return;
                }
                var installed = FileVersionInfo.GetVersionInfo(path);
                if (installed.ProductName != "Mouse Jiggler" || installed.FileVersion != Current + ".0" ||
                    launchHash != GitHubUpdates.Hash(GitHubUpdates.ReadLocal(path, GitHubUpdates.MaxExecutable)))
                    throw new IOException("The app on disk changed. Restart Mouse Jiggler first.");
                string flags = form.Visible ? "--updated" : "--updated --background";
                package.Install(path);
                try
                {
                    using (var child = Process.Start(new ProcessStartInfo(path, flags) { UseShellExecute = false }))
                        if (child == null || child.WaitForExit(500))
                            throw new IOException("Could not restart Mouse Jiggler.");
                }
                catch
                {
                    package.RollBack();
                    throw;
                }
                Application.Exit();
            }
            catch (Exception ex)
            {
                if (manual && !disposed) Notify("Could not update Mouse Jiggler.\n\n" + ex.Message, true);
            }
            finally
            {
                busy = false;
                if (!disposed && !form.IsDisposed)
                {
                    check.Enabled = true;
                    Schedule(Interval, deferred);
                }
            }
        }

        public void Dispose()
        {
            disposed = true;
            timer.Dispose();
        }
    }
}
