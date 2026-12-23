using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace FlowZip.Services;

public class UpdateCheckResult
{
    public bool HasUpdate { get; set; }
    public string CurrentVersion { get; set; } = string.Empty;
    public string LatestVersion { get; set; } = string.Empty;
    public string ReleaseNotes { get; set; } = string.Empty;
    public string ReleasePageUrl { get; set; } = string.Empty;
    public string? SetupDownloadUrl { get; set; }
    public string? SetupFileName { get; set; }
    public string Message { get; set; } = string.Empty;
}

/// <summary>
/// GitHub Releases auto-update checker & downloader modeled after DeskCabin's update strategy.
/// Target repository: https://github.com/SCBZ1996/FlowZip
/// </summary>
public static class UpdateService
{
    public const string RepoOwner = "SCBZ1996";
    public const string RepoName = "FlowZip";
    public static string RepoUrl => $"https://github.com/{RepoOwner}/{RepoName}";
    public static string ReleasesApiUrl => $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("FlowZip-Updater/0.2.0");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    public static string GetCurrentVersionString()
    {
        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        return ver == null ? "0.2.0" : $"{ver.Major}.{ver.Minor}.{ver.Build}";
    }

    public static async Task<UpdateCheckResult> CheckForUpdateAsync()
    {
        string currentStr = GetCurrentVersionString();
        var result = new UpdateCheckResult
        {
            CurrentVersion = currentStr,
            ReleasePageUrl = $"{RepoUrl}/releases"
        };

        try
        {
            using var resp = await Http.GetAsync(ReleasesApiUrl);
            if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                result.LatestVersion = currentStr;
                result.Message = $"当前版本 v{currentStr} 已是最新（仓库暂未发布新 Release）。";
                return result;
            }
            resp.EnsureSuccessStatusCode();

            string json = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string tag = root.TryGetProperty("tag_name", out var t) ? (t.GetString() ?? "") : "";
            string cleanLatest = tag.TrimStart('v', 'V');
            result.LatestVersion = string.IsNullOrEmpty(cleanLatest) ? currentStr : cleanLatest;
            result.ReleaseNotes = root.TryGetProperty("body", out var b) ? (b.GetString() ?? "") : "";
            result.ReleasePageUrl = root.TryGetProperty("html_url", out var u) ? (u.GetString() ?? result.ReleasePageUrl) : result.ReleasePageUrl;

            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out var n) ? (n.GetString() ?? "") : "";
                    if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && name.Contains("Setup", StringComparison.OrdinalIgnoreCase))
                    {
                        result.SetupFileName = name;
                        result.SetupDownloadUrl = asset.TryGetProperty("browser_download_url", out var d) ? d.GetString() : null;
                        break;
                    }
                }
            }

            if (Version.TryParse(currentStr, out var curVer) &&
                Version.TryParse(cleanLatest, out var latestVer) &&
                latestVer > curVer)
            {
                result.HasUpdate = true;
                result.Message = $"发现新版本 v{result.LatestVersion}（当前 v{currentStr}）！";
            }
            else
            {
                result.HasUpdate = false;
                result.Message = $"当前 v{currentStr} 已是最新版本。";
            }
        }
        catch (Exception ex)
        {
            result.Message = $"检查更新失败：{ex.Message}";
        }

        return result;
    }

    public static async Task<string> DownloadAndLaunchInstallerAsync(string downloadUrl, string fileName, IProgress<int>? progress = null)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "FlowZip_Updates");
        Directory.CreateDirectory(tempDir);
        string destPath = Path.Combine(tempDir, fileName);

        using var resp = await Http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead);
        resp.EnsureSuccessStatusCode();

        long? total = resp.Content.Headers.ContentLength;
        using var src = await resp.Content.ReadAsStreamAsync();
        using var dst = File.Create(destPath);

        byte[] buf = new byte[65536];
        long downloaded = 0;
        int read;
        while ((read = await src.ReadAsync(buf, 0, buf.Length)) > 0)
        {
            await dst.WriteAsync(buf, 0, read);
            downloaded += read;
            if (total.HasValue && total.Value > 0)
                progress?.Report((int)(downloaded * 100 / total.Value));
        }

        dst.Close();
        Process.Start(new ProcessStartInfo(destPath) { UseShellExecute = true });
        return destPath;
    }
}
