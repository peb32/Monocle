using System.Net.Http;
using System.Runtime.InteropServices;

namespace Monocle;

public record Update(Version Version, string Url);

public static class Updates
{
    const string Latest = "https://api.github.com/repos/peb32/Monocle/releases/latest";

    public static Version Current => typeof(Updates).Assembly.GetName().Version!;

    /// <summary>The newer release on GitHub with the download for this computer, or null. Being offline is not an error.</summary>
    public static async Task<Update?> Find()
    {
        var suffix = OperatingSystem.IsWindows() ? "windows-x64-setup.exe"
            : RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "macos-arm64.dmg" : "macos-x64.dmg";
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Monocle"); // GitHub refuses requests without one
            return Logic.NewerRelease(await http.GetStringAsync(Latest), Current, suffix);
        }
        catch (Exception) { return null; } // offline, rate limited or an unexpected answer: try again next start
    }
}
