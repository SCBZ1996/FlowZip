using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FlowZip.Services;

public class UpdateCheckResult
{
    public bool HasUpdate { get; set; }
    public bool IsMandatory { get; set; }
    public string MandatoryReason { get; set; } = string.Empty;
    public string SourceName { get; set; } = string.Empty;
    public string CurrentVersion { get; set; } = string.Empty;
    public string LatestVersion { get; set; } = string.Empty;
    public string ReleaseNotes { get; set; } = string.Empty;
    public string ReleasePageUrl { get; set; } = string.Empty;
    public string? SetupDownloadUrl { get; set; }
    public string? SetupFileName { get; set; }
    public string? LanzouUrl { get; set; }
    public string Message { get; set; } = string.Empty;
}

/// <summary>
/// Multi-source concurrent update engine modeled after DeskCabin (ReleaseUpdateSource.cs):
/// Races Gitee + GitCode (AtomGit) + GitHub concurrently with an 800ms grace period to pick the highest version,
/// and extracts Lanzou cloud links from release notes for fast domestic downloads.
/// </summary>
public static class UpdateService
{
    public const string GitHubRepoUrl = "https://github.com/SCBZ1996/FlowZip";
    public const string GiteeRepoUrl = "https://gitee.com/zhuocang/flowzip-releases";
    public const string GitCodeRepoUrl = "https://gitcode.com/zhuocang/flowzip-releases";
    public const string DefaultLanzouUrl = "https://wwaqu.lanzoub.com/b0j20f6pi";
    public const string DefaultLanzouPwd = "c1ue";

    private static readonly (string Name, string ApiUrl, string FallbackPage)[] Sources =
    {
        ("Gitee 国内源",   "https://gitee.com/api/v5/repos/zhuocang/flowzip-releases/releases/latest",  $"{GiteeRepoUrl}/releases"),
        ("GitCode 国内源", "https://api.gitcode.com/api/v5/repos/zhuocang/flowzip-releases/releases/latest", $"{GitCodeRepoUrl}/releases"),
        ("GitHub 官方源",  "https://api.github.com/repos/SCBZ1996/FlowZip/releases/latest",             $"{GitHubRepoUrl}/releases")
    };

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("FlowZip-Updater/0.0.1");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return c;
    }

    public static string GetCurrentVersionString()
    {
        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        return ver == null ? "0.0.1" : $"{ver.Major}.{ver.Minor}.{ver.Build}";
    }

    public static async Task<UpdateCheckResult> CheckForUpdateAsync()
    {
        string currentStr = GetCurrentVersionString();
        var pending = Sources.Select(s => QuerySourceAsync(s.Name, s.ApiUrl, s.FallbackPage, currentStr)).ToList();

        UpdateCheckResult? best = null;
        Version bestVer = new(0, 0, 0);
        DateTime? graceDeadline = null;

        while (pending.Count > 0)
        {
            Task finished;
            if (graceDeadline.HasValue)
            {
                var remain = graceDeadline.Value - DateTime.UtcNow;
                if (remain <= TimeSpan.Zero) break;
                var delay = Task.Delay(remain);
                finished = await Task.WhenAny(pending.Cast<Task>().Append(delay));
                if (finished == delay) break;
            }
            else
            {
                finished = await Task.WhenAny(pending);
            }

            if (finished is Task<UpdateCheckResult?> doneTask)
            {
                pending.Remove(doneTask);
                try
                {
                    var candidate = await doneTask;
                    if (candidate != null && Version.TryParse(candidate.LatestVersion, out var v))
                    {
                        if (best == null || v > bestVer)
                        {
                            best = candidate;
                            bestVer = v;
                        }
                        graceDeadline ??= DateTime.UtcNow.AddMilliseconds(800);
                    }
                }
                catch { }
            }
        }

        if (best != null) return best;

        return new UpdateCheckResult
        {
            CurrentVersion = currentStr,
            LatestVersion = currentStr,
            ReleasePageUrl = $"{GitHubRepoUrl}/releases",
            Message = $"当前版本 v{currentStr} 已是最新（或各发布源暂未推送新 Release）。"
        };
    }

    private static async Task<UpdateCheckResult?> QuerySourceAsync(string sourceName, string apiUrl, string fallbackPage, string currentStr)
    {
        using var resp = await Http.GetAsync(apiUrl);
        if (!resp.IsSuccessStatusCode) return null;

        string json = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        string tag = root.TryGetProperty("tag_name", out var t) ? (t.GetString() ?? "") : "";
        string cleanLatest = tag.TrimStart('v', 'V');
        if (string.IsNullOrWhiteSpace(cleanLatest)) return null;

        string notes = root.TryGetProperty("body", out var b) ? (b.GetString() ?? "") : "";
        string pageUrl = root.TryGetProperty("html_url", out var u) ? (u.GetString() ?? fallbackPage) : fallbackPage;

        string? setupUrl = null;
        string? setupName = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                string name = asset.TryGetProperty("name", out var n) ? (n.GetString() ?? "") : "";
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && name.Contains("Setup", StringComparison.OrdinalIgnoreCase))
                {
                    setupName = name;
                    setupUrl = asset.TryGetProperty("browser_download_url", out var d) ? d.GetString() : null;
                    break;
                }
            }
        }

        // Extract Lanzou cloud link from release body if present, fallback to official FlowZip Lanzou folder
        string lanzou = DefaultLanzouUrl;
        var m = Regex.Match(notes, @"https?://[a-zA-Z0-9.-]*lanzou[a-zA-Z0-9.-]*/[^\s)\]>]+", RegexOptions.IgnoreCase);
        if (m.Success) lanzou = m.Value;

        bool hasUpdate = false;
        bool isMandatory = false;
        string mandatoryReason = string.Empty;

        if (Version.TryParse(currentStr, out var curV) && Version.TryParse(cleanLatest, out var latV))
        {
            EvaluateUpdatePolicy(curV, latV, notes, out hasUpdate, out isMandatory, out mandatoryReason);
        }

        return new UpdateCheckResult
        {
            HasUpdate = hasUpdate,
            IsMandatory = isMandatory,
            MandatoryReason = mandatoryReason,
            SourceName = sourceName,
            CurrentVersion = currentStr,
            LatestVersion = cleanLatest,
            ReleaseNotes = notes,
            ReleasePageUrl = pageUrl,
            SetupDownloadUrl = setupUrl,
            SetupFileName = setupName,
            LanzouUrl = lanzou,
            Message = hasUpdate
                ? (isMandatory
                    ? $"[{sourceName}] 发现重要大版本 v{cleanLatest}（当前 v{currentStr}），需强制更新！"
                    : $"[{sourceName}] 发现新版本 v{cleanLatest}（当前 v{currentStr}），可选择更新。")
                : $"[{sourceName}] 当前 v{currentStr} 已是最新版本。"
        };
    }

    /// <summary>
    /// DeskCabin-aligned update policy:
    /// - Major version bump (e.g. 0.x.x -> 1.0.0), or [FORCE]/[强制更新] tag, or min_version > current => Mandatory update.
    /// - Minor / Patch bump => Optional update.
    /// </summary>
    public static void EvaluateUpdatePolicy(
        Version current,
        Version latest,
        string releaseNotes,
        out bool hasUpdate,
        out bool isMandatory,
        out string reason)
    {
        hasUpdate = latest > current;
        isMandatory = false;
        reason = string.Empty;
        if (!hasUpdate) return;

        if (latest.Major > current.Major)
        {
            isMandatory = true;
            reason = $"大版本跨越（v{current.Major}.x → v{latest.Major}.x），包含底层架构升级，必须更新后继续使用。";
            return;
        }

        if (!string.IsNullOrWhiteSpace(releaseNotes))
        {
            if (releaseNotes.Contains("[FORCE]", StringComparison.OrdinalIgnoreCase) ||
                releaseNotes.Contains("[强制更新]", StringComparison.OrdinalIgnoreCase))
            {
                isMandatory = true;
                reason = "当前版本已被标记为必须更新的重要安全/修复版本。";
                return;
            }

            var minMatch = Regex.Match(releaseNotes, @"min_version\s*[:=]\s*v?(\d+\.\d+\.\d+)", RegexOptions.IgnoreCase);
            if (minMatch.Success && Version.TryParse(minMatch.Groups[1].Value, out var minVer) && current < minVer)
            {
                isMandatory = true;
                reason = $"当前版本低于最低兼容要求（最低需要 v{minVer}），必须更新后继续使用。";
            }
        }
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
