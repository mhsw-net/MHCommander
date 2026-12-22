using System.Globalization;
using System.Net.Http;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace MHCommander;

/// <summary>
/// The once-per-start question to mhsw.net: is there a newer MHCommander? One GET on a
/// background thread, a short timeout, and any failure - no network, no server yet, a
/// firewall - is swallowed, so the user never sees it and the window never waits for it.
///
/// What goes out is written in the F1 help and on the web page, so it has to stay this
/// and nothing more: the program name, its version and the Windows build. No machine
/// name, no user, no paths. The server counts these checks, which is how the site
/// knows the program is in use at all; the user can switch it off (right-click,
/// Check for updates at start, or CheckUpdates=0 in the ini).
/// </summary>
internal static class UpdateCheck
{
    /// <summary>The catalogue key of this program on mhsw.net.</summary>
    public const string AppId = "mhcommander";

    /// <summary>Where the question goes. Settings.UpdateUrl overrides it for testing.</summary>
    public const string DefaultUrl = "https://www.mhsw.net/update.php";

    /// <summary>The page a newer version is downloaded from, when the answer names none.</summary>
    public const string PageUrl = "https://www.mhsw.net/mhcommander/";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    /// <summary>A newer version is only ever opened on the site itself.</summary>
    private static readonly string[] TrustedPrefixes = { "https://www.mhsw.net/", "https://mhsw.net/" };

    /// <summary>What the server said: the version it offers and where to get it.</summary>
    public sealed class Result
    {
        public Result(Version latest, string url) { Latest = latest; Url = url; }
        public Version Latest { get; }
        public string Url { get; }
        public bool IsNewer => Latest > Current;
    }

    /// <summary>This build's version, the same number the footer shows.</summary>
    public static Version Current
    {
        get
        {
            var v = typeof(UpdateCheck).Assembly.GetName().Version;
            return v == null ? new Version(0, 0, 0) : new Version(v.Major, v.Minor, v.Build);
        }
    }

    /// <summary>
    /// Asks the server. Null when it could not be reached or did not answer sensibly -
    /// the caller treats both as "nothing to say".
    /// </summary>
    public static async Task<Result?> Run(string? endpoint = null)
    {
        try
        {
            var url = BuildUrl(string.IsNullOrWhiteSpace(endpoint) ? DefaultUrl : endpoint!.Trim());
            using var client = new HttpClient { Timeout = Timeout };
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
                $"MHCommander/{Current.ToString(3)} (Windows NT {WindowsBuild}; update check)");
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json");

            using var response = await client.GetAsync(url).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            return Parse(body);
        }
        catch
        {
            // offline, DNS, timeout, TLS, a hosting without PHP - all the same: no news
            return null;
        }
    }

    /// <summary>update.php?app=mhcommander&amp;v=1.1.2&amp;os=10.0.22000</summary>
    private static string BuildUrl(string endpoint)
    {
        var sep = endpoint.IndexOf('?') >= 0 ? "&" : "?";
        return endpoint + sep + "app=" + AppId
             + "&v=" + Uri.EscapeDataString(Current.ToString(3))
             + "&os=" + Uri.EscapeDataString(WindowsBuild);
    }

    /// <summary>
    /// The answer is a small JSON object: {"app":"mhcommander","version":"1.1.3",
    /// "url":"https://www.mhsw.net/mhcommander/"}. 4.8 has no JSON reader without a
    /// package and two fields do not justify one, so a pair of patterns reads them.
    /// </summary>
    internal static Result? Parse(string body)
    {
        if (string.IsNullOrWhiteSpace(body) || body.Length > 4096) return null;

        var version = Regex.Match(body, "\"version\"\\s*:\\s*\"([0-9]+(?:\\.[0-9]+){1,3})\"");
        if (!version.Success || !Version.TryParse(version.Groups[1].Value, out var latest)) return null;
        if (latest.Build < 0) latest = new Version(latest.Major, latest.Minor, 0);

        var url = PageUrl;
        var link = Regex.Match(body, "\"url\"\\s*:\\s*\"([^\"]{1,300})\"");
        if (link.Success)
        {
            var candidate = link.Groups[1].Value.Replace("\\/", "/");
            if (TrustedPrefixes.Any(p => candidate.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
                url = candidate;
        }

        return new Result(latest, url);
    }

    /// <summary>
    /// "10.0.22000" - major.minor.build from the registry. Environment.OSVersion would
    /// do, but it answers for the version the manifest declares, not the one running.
    /// </summary>
    private static string WindowsBuild
    {
        get
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
                if (key != null)
                {
                    var major = key.GetValue("CurrentMajorVersionNumber") as int?;
                    var minor = key.GetValue("CurrentMinorVersionNumber") as int?;
                    var build = key.GetValue("CurrentBuild") as string;
                    if (major is { } ma && minor is { } mi
                        && int.TryParse(build, NumberStyles.Integer, CultureInfo.InvariantCulture, out var b))
                        return Join(ma, mi, b);
                }
            }
            catch
            {
                // fall through to what the runtime believes
            }
            var v = Environment.OSVersion.Version;
            return Join(v.Major, v.Minor, v.Build);
        }
    }

    private static string Join(int major, int minor, int build) =>
        major.ToString(CultureInfo.InvariantCulture) + "." + minor.ToString(CultureInfo.InvariantCulture)
        + "." + build.ToString(CultureInfo.InvariantCulture);
}
