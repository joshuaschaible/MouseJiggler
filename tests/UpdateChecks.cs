using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace MouseJigglerApp
{
    static class UpdateChecks
    {
        const string Exe = "MouseJiggler.exe", Manifest = "app-build.json";
        const string Downloads = "https://github.com/joshuaschaible/MouseJiggler/releases/download/";
        static readonly Version Zero = new Version(0, 0, 0);
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        static int checks;

        static int Main(string[] args)
        {
            try
            {
                if (args.Length == 0)
                {
                    CheckMetadata();
                    CheckPackage();
                    Console.WriteLine("PASS: " + checks + " offline update checks. No app launched.");
                }
                else if (args.Length == 2 && args[0] == "--live")
                {
                    // Only compare bytes. Never stage, install, or execute a downloaded file.
                    var expected = File.ReadAllBytes(args[1]);
                    var release = GitHubUpdates.Check(Zero);
                    Assert(release != null, "A stable release is available");
                    var package = GitHubUpdates.Download(release);
                    Assert(package.Executable.SequenceEqual(expected), "Release differs from " + args[1]);
                    Console.WriteLine("PASS: GitHub v{0} matches {1} (SHA-256 {2})", release.Version, args[1], Hash(expected));
                }
                else throw new ArgumentException("Expected no arguments or --live <expected executable>.");
                return 0;
            }
            catch (Exception error) { Console.WriteLine(error); return 1; }
        }

        static string Hash(byte[] bytes)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
        }

        static Dictionary<string, object> Asset(string tag, string name, byte[] data)
        {
            return new Dictionary<string, object> {
                { "name", name }, { "state", "uploaded" }, { "size", data.Length },
                { "digest", "sha256:" + Hash(data).ToLowerInvariant() },
                { "browser_download_url", Downloads + tag + "/" + name }
            };
        }

        static string Release(string tag, params object[] assets)
        {
            return Json.Serialize(new { tag_name = tag, draft = false, prerelease = false, assets = assets });
        }

        static void CheckMetadata()
        {
            const string tag = "v2.10.3";
            var current = new Version(2, 9, 8);
            foreach (string ignored in new[] { "v2.9.8", "v2.9.7", "v2.11.0-rc1", "latest", "v3.0.0.1" })
                Assert(GitHubUpdates.Parse(Release(ignored), current) == null, "Ignore " + ignored);
            foreach (bool draft in new[] { true, false })
            {
                string json = Json.Serialize(new { tag_name = tag, draft = draft, prerelease = !draft, assets = new object[0] });
                Assert(GitHubUpdates.Parse(json, current) == null, draft ? "Ignore drafts" : "Ignore prereleases");
            }

            var exe = Asset(tag, Exe, new byte[1]);
            var manifest = Asset(tag, Manifest, new byte[1]);
            Assert(GitHubUpdates.Parse(Release(tag, manifest, exe), current).Version == new Version(2, 10, 3),
                "Compare version components numerically");
            foreach (var asset in new[] { exe, manifest })
            {
                string name = (string)asset["name"];
                Reject(delegate { GitHubUpdates.Parse(Release(tag, asset), current); }, "Only " + name);
                Action<string, object> invalid = delegate(string key, object value) {
                    object saved = asset[key];
                    asset[key] = value;
                    Reject(delegate { GitHubUpdates.Parse(Release(tag, exe, manifest), current); }, name + " " + key + "=" + value);
                    asset[key] = saved;
                };
                invalid("name", name + ".bak");
                invalid("state", "new");
                invalid("size", 0);
                invalid("size", 1 + (name == Exe ? 16 * 1024 * 1024 : 64 * 1024));
                invalid("digest", "sha256:" + new string('z', 64));
                invalid("digest", "missing");
                invalid("browser_download_url", Downloads + "v2.9.8/" + name);
                invalid("browser_download_url", "https://example.org/" + name);
            }

            Assert(GitHubUpdates.TrustedRedirect(new Uri("https://release-assets.githubusercontent.com/asset?token=test")),
                "Allow GitHub release assets");
            foreach (string url in new[] { "http://release-assets.githubusercontent.com/a",
                "https://release-assets.githubusercontent.com:8443/a", "https://release-assets.githubusercontent.com.example.org/a",
                "https://example.org/a", "https://raw.githubusercontent.com/a" })
                Assert(!GitHubUpdates.TrustedRedirect(new Uri(url)), "Reject " + url);
        }

        static byte[] BuildInfo(Version version, byte[] exe, int schema = 1, int protocol = 1)
        {
            return Encoding.UTF8.GetBytes(Json.Serialize(new {
                schemaVersion = schema, protocolVersion = protocol, appVersion = version.ToString(3), executableSHA256 = Hash(exe)
            }));
        }

        static UpdateRelease Describe(Version version, byte[] exe, byte[] manifest)
        {
            string tag = "v" + version.ToString(3);
            return GitHubUpdates.Parse(Release(tag, Asset(tag, Exe, exe), Asset(tag, Manifest, manifest)), Zero);
        }

        static void CheckPackage()
        {
            // This test executable has the production product and version resources.
            string self = Assembly.GetExecutingAssembly().Location;
            var info = FileVersionInfo.GetVersionInfo(self);
            var version = new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart);
            var other = new Version(version.Major, version.Minor, version.Build + 1);
            byte[] exe = File.ReadAllBytes(self), manifest = BuildInfo(version, exe);
            var release = Describe(version, exe, manifest);
            foreach (var data in new[] { exe, manifest })
            {
                bool binary = data == exe;
                byte[] altered = (byte[])data.Clone();
                altered[0] ^= 1;
                foreach (var bad in new[] { altered, new byte[data.Length - 1] })
                    Reject(delegate { GitHubUpdates.Validate(release, binary ? bad : exe, binary ? manifest : bad); },
                        (binary ? Exe : Manifest) + (bad == altered ? " digest" : " length"));
            }
            // Recompute the asset digests so these tests reach manifest validation.
            foreach (var bad in new[] { BuildInfo(version, exe, schema: 2), BuildInfo(version, exe, protocol: 2),
                BuildInfo(other, exe), BuildInfo(version, new byte[1]), Encoding.UTF8.GetBytes("{") })
                Reject(delegate { GitHubUpdates.Validate(Describe(version, exe, bad), exe, bad); }, "Inconsistent manifest");

            var valid = GitHubUpdates.Validate(release, exe, manifest);
            string folder = Path.Combine(Path.GetTempPath(), "MouseJiggler-install-" + Guid.NewGuid().ToString("N"));
            string app = Path.Combine(folder, Exe), sidecar = Path.Combine(folder, Manifest);
            string backup = app + ".previous", backupInfo = backup + ".json";
            byte[] old = Encoding.UTF8.GetBytes("old app"), oldInfo = BuildInfo(Zero, old);
            Directory.CreateDirectory(folder);
            try
            {
                File.WriteAllBytes(app, old);
                File.WriteAllBytes(sidecar, oldInfo);
                foreach (var candidate in new[] { new byte[] { 77, 90, 0, 0 }, exe })
                {
                    Version claimed = candidate == exe ? other : version;
                    byte[] metadata = BuildInfo(claimed, candidate);
                    var package = GitHubUpdates.Validate(Describe(claimed, candidate, metadata), candidate, metadata);
                    Reject(delegate { package.Install(app); }, candidate == exe ? "Wrong file version" : "Invalid executable");
                    Assert(File.ReadAllBytes(app).SequenceEqual(old) && File.ReadAllBytes(sidecar).SequenceEqual(oldInfo),
                        "Rejected update preserves both original files");
                }
                valid.Install(app);
                Assert(File.ReadAllBytes(app).SequenceEqual(exe) && File.ReadAllBytes(sidecar).SequenceEqual(manifest),
                    "Replace both files with the verified package");
                Assert(File.ReadAllBytes(backup).SequenceEqual(old) && File.ReadAllBytes(backupInfo).SequenceEqual(oldInfo),
                    "Keep the previous executable and its matching manifest");
                valid.RollBack();
                Assert(File.ReadAllBytes(app).SequenceEqual(old) && File.ReadAllBytes(sidecar).SequenceEqual(oldInfo),
                    "Restore both originals when relaunch fails");
                using (File.Open(app, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    bool failed = false;
                    try { GitHubUpdates.Validate(release, exe, manifest).Install(app); }
                    catch (IOException) { failed = true; }
                    catch (UnauthorizedAccessException) { failed = true; }
                    Assert(failed && File.ReadAllBytes(sidecar).SequenceEqual(oldInfo),
                        "Restore the original build record if Windows blocks executable replacement");
                }
                File.WriteAllText(sidecar, "{}");
                Reject(delegate { GitHubUpdates.Validate(release, exe, manifest).Install(app); }, "Unrelated local record");
                Assert(File.ReadAllText(sidecar) == "{}" && File.ReadAllBytes(app).SequenceEqual(old),
                    "Leave unrelated local files untouched");
                File.Delete(sidecar);
                File.WriteAllText(app, "standalone");
                GitHubUpdates.Validate(release, exe, manifest).Install(app);
                Assert(File.ReadAllBytes(app).SequenceEqual(exe) && !File.Exists(sidecar), "Keep standalone installs portable");
            }
            finally
            {
                File.Delete(app);
                File.Delete(sidecar);
                File.Delete(backup);
                File.Delete(backupInfo);
                // Windows can hold the directory briefly after the sharing-violation test.
                for (int attempt = 0; ; attempt++)
                {
                    try { Directory.Delete(folder); break; }
                    catch (IOException error)
                    {
                        if ((error.HResult & 0xffff) != 32 || attempt >= 10) throw;
                        System.Threading.Thread.Sleep(100);
                    }
                }
            }
        }

        static void Reject(Action operation, string name)
        {
            try { operation(); }
            catch (InvalidDataException) { checks++; return; }
            throw new InvalidOperationException("Expected rejection: " + name);
        }

        static void Assert(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("FAIL: " + name);
            checks++;
        }
    }
}
