using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Threading;

namespace ZoomHelper
{
    internal sealed class GitHubRelease
    {
        internal readonly Version Version;
        internal readonly string Notes;
        internal readonly GitHubUpdate Update;

        internal GitHubRelease(Version version, string notes, GitHubUpdate update)
        {
            Version = version;
            Notes = notes;
            Update = update;
        }
    }

    internal sealed class GitHubUpdate
    {
        private const long MaximumPackageSize = 32 * 1024 * 1024;
        private const int TimeoutMilliseconds = 12000;
        private const int DownloadTimeoutMilliseconds = 45000;
        private const string AssetName = "Zoom-Phone-Helper.exe";
        private const string LegacyAssetName = "Zoom-Helper.exe";
        internal readonly Version Version;
        internal readonly string Digest;
        internal readonly bool IsImportant;
        private readonly Uri downloadUrl;
        private readonly long size;

        private GitHubUpdate(Version version, string digest, Uri downloadUrl, long size, bool isImportant)
        {
            Version = version;
            Digest = digest;
            this.downloadUrl = downloadUrl;
            this.size = size;
            IsImportant = isImportant;
        }

        internal static GitHubRelease Check(string projectUrl, Version installed)
        {
            var project = new Uri(projectUrl);
            var endpoint = new Uri("https://api.github.com/repos" + project.AbsolutePath.TrimEnd('/') + "/releases/latest");
            using (var response = Request(endpoint, "application/vnd.github+json").GetResponse())
            using (var metadata = ReadLimited(response.GetResponseStream(), 256 * 1024))
                return ReadRelease(metadata, project, installed);
        }

        internal static GitHubRelease ReadRelease(Stream document, Uri project, Version installed)
        {
            var release = (Release)new DataContractJsonSerializer(typeof(Release)).ReadObject(document);
            Version version;
            if (release == null || release.Draft || release.Prerelease || !TryReadTag(release.Tag, out version))
                throw new InvalidDataException("Invalid GitHub release.");
            if (version <= installed)
                return new GitHubRelease(version, release.Body, null);

            var assets = release.Assets ?? new Asset[0];
            var matches = assets.Where(asset => asset != null && asset.Name == AssetName).ToArray();
            if (matches.Length == 0)
                matches = assets.Where(asset => asset != null && asset.Name == LegacyAssetName).ToArray();
            if (matches.Length != 1)
                throw new InvalidDataException("The release does not identify a unique update EXE.");

            var assetFile = matches[0];
            var expected = new Uri(project.AbsoluteUri.TrimEnd('/') + "/releases/download/" + release.Tag + "/" + assetFile.Name);
            if (assetFile.Url != expected.AbsoluteUri || assetFile.Size <= 0 || assetFile.Size > MaximumPackageSize ||
                assetFile.Digest == null || !assetFile.Digest.StartsWith("sha256:", StringComparison.Ordinal) ||
                !IsDigest(assetFile.Digest.Substring(7)))
                throw new InvalidDataException("Invalid GitHub release asset.");

            bool important = version.Major != installed.Major || version.Minor != installed.Minor ||
                (release.Body ?? "").IndexOf("<!-- zoom-helper:important -->", StringComparison.OrdinalIgnoreCase) >= 0;
            var update = new GitHubUpdate(version, assetFile.Digest.Substring(7), expected, assetFile.Size, important);
            return new GitHubRelease(version, release.Body, update);
        }

        internal void Download(string destination)
        {
            using (var content = ReadPackage())
            {
                if (content.Length != size || !MatchesDigest(content, Digest))
                    throw new InvalidDataException("The downloaded file failed its size or SHA-256 check.");

                content.Position = 0;
                AtomicFile.Write(destination, File.Exists(destination), content.CopyTo);
            }
            VerifyFile(destination, Version, Digest);
        }

        private MemoryStream ReadPackage()
        {
            Uri url = downloadUrl;
            using (var deadline = new CancellationTokenSource(DownloadTimeoutMilliseconds))
            {
                try
                {
                    for (int hop = 0; hop < 5; hop++)
                    {
                        var request = Request(url, "application/octet-stream");
                        using (deadline.Token.Register(request.Abort))
                        using (var response = (HttpWebResponse)request.GetResponse())
                        {
                            if (response.StatusCode == HttpStatusCode.OK)
                                return ReadLimited(response.GetResponseStream(), size, DownloadTimeoutMilliseconds);

                            Uri redirect;
                            int status = (int)response.StatusCode;
                            if (status < 300 || status > 399 ||
                                !Uri.TryCreate(url, response.Headers[HttpResponseHeader.Location], out redirect) ||
                                !IsDownloadHost(redirect))
                                throw new InvalidDataException("Unexpected release download response.");
                            url = redirect;
                        }
                    }
                }
                catch (Exception error)
                {
                    if (!deadline.IsCancellationRequested ||
                        !(error is WebException || error is IOException || error is ObjectDisposedException))
                        throw;
                    throw new WebException("The release download timed out.", error, WebExceptionStatus.Timeout, null);
                }
            }

            throw new InvalidDataException("Too many release download redirects.");
        }

        internal static bool IsDownloadHost(Uri url)
        {
            return url.Scheme == Uri.UriSchemeHttps && url.IsDefaultPort && url.UserInfo.Length == 0 &&
                (url.Host == "github.com" || url.Host == "release-assets.githubusercontent.com" ||
                 url.Host == "objects.githubusercontent.com");
        }

        private static HttpWebRequest Request(Uri url, string accept)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "Zoom-Helper";
            request.Accept = accept;
            request.AllowAutoRedirect = false;
            request.Timeout = TimeoutMilliseconds;
            request.ReadWriteTimeout = TimeoutMilliseconds;
            return request;
        }

        private static MemoryStream ReadLimited(Stream input, long limit, int timeoutMilliseconds = TimeoutMilliseconds)
        {
            var result = new MemoryStream();
            try
            {
                using (input)
                {
                    var buffer = new byte[8192];
                    var elapsed = Stopwatch.StartNew();
                    int read;
                    while ((read = input.Read(buffer, 0, buffer.Length)) != 0)
                    {
                        if (elapsed.ElapsedMilliseconds > timeoutMilliseconds)
                            throw new WebException("The response timed out.", WebExceptionStatus.Timeout);
                        if (result.Length + read > limit)
                            throw new InvalidDataException("The response exceeded the size limit.");
                        result.Write(buffer, 0, read);
                    }
                }
                result.Position = 0;
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }

        internal static Version FileVersion(string path)
        {
            var file = FileVersionInfo.GetVersionInfo(path);
            return new Version(file.FileMajorPart, file.FileMinorPart, file.FileBuildPart, file.FilePrivatePart);
        }

        internal static void VerifyFile(string path, Version version, string digest)
        {
            using (var stream = File.OpenRead(path))
            {
                if (stream.Length > MaximumPackageSize || !MatchesDigest(stream, digest) || FileVersion(path) != version)
                    throw new InvalidDataException("The update EXE does not match the release.");
            }
        }

        internal static bool IsDigest(string value)
        {
            return value.Length == 64 && value.All(Uri.IsHexDigit);
        }

        private static bool MatchesDigest(Stream stream, string digest)
        {
            using (var sha256 = SHA256.Create())
            {
                string actual = BitConverter.ToString(sha256.ComputeHash(stream)).Replace("-", "");
                return string.Equals(actual, digest, StringComparison.OrdinalIgnoreCase);
            }
        }

        private static bool TryReadTag(string tag, out Version version)
        {
            version = null;
            return !string.IsNullOrEmpty(tag) && tag[0] == 'v' &&
                Version.TryParse(tag.Substring(1), out version) && version.Revision >= 0 &&
                tag == "v" + version;
        }

        [DataContract]
        private sealed class Release
        {
            [DataMember(Name = "tag_name")]
            public string Tag { get; set; }
            [DataMember(Name = "draft")]
            public bool Draft { get; set; }
            [DataMember(Name = "prerelease")]
            public bool Prerelease { get; set; }
            [DataMember(Name = "body")]
            public string Body { get; set; }
            [DataMember(Name = "assets")]
            public Asset[] Assets { get; set; }
        }

        [DataContract]
        private sealed class Asset
        {
            [DataMember(Name = "name")]
            public string Name { get; set; }
            [DataMember(Name = "browser_download_url")]
            public string Url { get; set; }
            [DataMember(Name = "size")]
            public long Size { get; set; }
            [DataMember(Name = "digest")]
            public string Digest { get; set; }
        }
    }
}
