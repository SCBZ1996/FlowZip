using System.IO;
using System.Net.Http;

namespace FlowZip.Services;

/// <summary>
/// Manages community online password books (Gitee / GitCode / GitHub concurrent fetch + custom subscription URLs),
/// import/export (.txt), hit-frequency ranking, and clipboard password sniffing.
/// </summary>
public static class PasswordBookService
{
    private static readonly (string Name, string RawUrl)[] OfficialSources =
    {
        ("Gitee 国内源",   "https://gitee.com/zhuocang/flowzip-releases/raw/master/passwords.txt"),
        ("GitCode 国内源", "https://gitcode.com/zhuocang/flowzip-releases/raw/main/passwords.txt"),
        ("GitHub 官方源",  "https://raw.githubusercontent.com/SCBZ1996/FlowZip/main/passwords.txt")
    };

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("FlowZip-PasswordBook/0.0.3");
        return c;
    }

    public static List<string> ParsePasswordLines(string content)
    {
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string rawLine in content.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith('#')) continue;
            if (seen.Add(line)) list.Add(line);
        }
        return list;
    }

    public static async Task<(bool Ok, int AddedCount, int TotalCommunity, string Message)> UpdateFromOnlineAsync()
    {
        var s = SettingsService.Current;
        var fetched = new List<string>();
        string usedSource = string.Empty;

        // 1. Race official sources concurrently
        var tasks = OfficialSources.Select(async src =>
        {
            try
            {
                string txt = await Http.GetStringAsync(src.RawUrl);
                var parsed = ParsePasswordLines(txt);
                return parsed.Count > 0 ? (src.Name, parsed) : ((string, List<string>)?)null;
            }
            catch { return null; }
        }).ToList();

        while (tasks.Count > 0)
        {
            var done = await Task.WhenAny(tasks);
            tasks.Remove(done);
            var res = await done;
            if (res != null)
            {
                usedSource = res.Value.Item1;
                fetched.AddRange(res.Value.Item2);
                break;
            }
        }

        // 2. Also fetch any custom subscription URLs configured by user
        foreach (string customUrl in s.CustomPasswordUrls.Where(u => u.StartsWith("http", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                string txt = await Http.GetStringAsync(customUrl);
                fetched.AddRange(ParsePasswordLines(txt));
            }
            catch { }
        }

        if (fetched.Count == 0)
            return (false, 0, s.CommunityPasswords.Count, "在线密码本拉取失败，请检查网络或自定义订阅地址。");

        var existing = new HashSet<string>(s.CommunityPasswords, StringComparer.Ordinal);
        int added = 0;
        foreach (string pwd in fetched)
        {
            if (existing.Add(pwd))
            {
                s.CommunityPasswords.Add(pwd);
                added++;
            }
        }
        SettingsService.Save();

        string srcLabel = string.IsNullOrEmpty(usedSource) ? "自定义订阅源" : usedSource;
        return (true, added, s.CommunityPasswords.Count, $"[{srcLabel}] 同步完成！新增 {added} 条，社区库共 {s.CommunityPasswords.Count} 条（未覆盖个人私密密码）。");
    }

    public static int ImportFromFile(string filePath)
    {
        string content = File.ReadAllText(filePath);
        var parsed = ParsePasswordLines(content);
        int added = 0;
        foreach (string pwd in parsed)
        {
            if (!SettingsService.Current.SavedPasswords.Contains(pwd))
            {
                SettingsService.Current.SavedPasswords.Add(pwd);
                added++;
            }
        }
        if (added > 0) SettingsService.Save();
        return added;
    }

    public static void ExportToFile(string filePath)
    {
        var all = SettingsService.Current.SavedPasswords
            .Concat(SettingsService.Current.CommunityPasswords)
            .Distinct()
            .ToList();
        File.WriteAllLines(filePath, all);
    }

    /// <summary>
    /// Builds an ordered candidate list: Clipboard sniff -> Highest hit-count passwords -> User saved -> Community book (capped at 150).
    /// </summary>
    public static List<string> BuildOrderedCandidates(string? clipboardCandidate)
    {
        var s = SettingsService.Current;
        var ordered = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        if (!string.IsNullOrWhiteSpace(clipboardCandidate))
        {
            string clip = clipboardCandidate.Trim();
            if (clip.Length is >= 1 and <= 32 && !clip.Contains('\n') && !clip.Contains('\r') && seen.Add(clip))
                ordered.Add(clip);
        }

        var combined = s.SavedPasswords.Concat(s.CommunityPasswords).Distinct().ToList();
        combined.Sort((a, b) =>
        {
            int ha = s.PasswordHitCounts.TryGetValue(a, out int ca) ? ca : 0;
            int hb = s.PasswordHitCounts.TryGetValue(b, out int cb) ? cb : 0;
            return hb.CompareTo(ha);
        });

        foreach (string pwd in combined)
        {
            if (ordered.Count >= 150) break; // Hard cap for safety & speed
            if (seen.Add(pwd)) ordered.Add(pwd);
        }
        return ordered;
    }

    public static void RecordHit(string password)
    {
        if (string.IsNullOrEmpty(password)) return;
        var map = SettingsService.Current.PasswordHitCounts;
        map[password] = map.TryGetValue(password, out int c) ? c + 1 : 1;
        SettingsService.Save();
    }
}
