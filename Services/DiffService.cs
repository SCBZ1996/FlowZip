using System.IO;
using System.Security.Cryptography;

namespace FlowZip.Services;

public class DiffLineItem
{
    public string Prefix { get; set; } = " ";
    public string LeftLineNo { get; set; } = string.Empty;
    public string RightLineNo { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string RowBgHex { get; set; } = "Transparent";
}

public class FolderDiffItem
{
    public string RelativePath { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string LeftFullPath { get; set; } = string.Empty;
    public string RightFullPath { get; set; } = string.Empty;
}

public static class DiffService
{
    public static List<DiffLineItem> DiffTextFiles(string leftPath, string rightPath, out int added, out int removed)
    {
        // Stream only up to 2500 lines instead of loading giant log files into RAM
        string[] a = File.ReadLines(leftPath).Take(2500).ToArray();
        string[] b = File.ReadLines(rightPath).Take(2500).ToArray();
        added = 0;
        removed = 0;

        // Strip common prefix & suffix lines first (10x-100x faster & ~95% less DP memory for typical edits)
        int prefix = 0;
        int minLen = Math.Min(a.Length, b.Length);
        while (prefix < minLen && string.Equals(a[prefix], b[prefix], StringComparison.Ordinal))
            prefix++;

        int suffix = 0;
        while (suffix < minLen - prefix &&
               string.Equals(a[a.Length - 1 - suffix], b[b.Length - 1 - suffix], StringComparison.Ordinal))
            suffix++;

        var result = new List<DiffLineItem>(Math.Max(a.Length, b.Length));
        for (int i = 0; i < prefix; i++)
            result.Add(new DiffLineItem { Prefix = " ", LeftLineNo = (i + 1).ToString(), RightLineNo = (i + 1).ToString(), Content = a[i], RowBgHex = "Transparent" });

        int m = a.Length - prefix - suffix;
        int n = b.Length - prefix - suffix;
        int[,] dp = new int[m + 1, n + 1];

        for (int i = m - 1; i >= 0; i--)
        {
            for (int j = n - 1; j >= 0; j--)
            {
                dp[i, j] = string.Equals(a[prefix + i], b[prefix + j], StringComparison.Ordinal)
                    ? dp[i + 1, j + 1] + 1
                    : Math.Max(dp[i + 1, j], dp[i, j + 1]);
            }
        }

        int x = 0, y = 0;
        while (x < m && y < n)
        {
            if (string.Equals(a[prefix + x], b[prefix + y], StringComparison.Ordinal))
            {
                result.Add(new DiffLineItem { Prefix = " ", LeftLineNo = (prefix + x + 1).ToString(), RightLineNo = (prefix + y + 1).ToString(), Content = a[prefix + x], RowBgHex = "Transparent" });
                x++; y++;
            }
            else if (dp[x + 1, y] >= dp[x, y + 1])
            {
                result.Add(new DiffLineItem { Prefix = "-", LeftLineNo = (prefix + x + 1).ToString(), RightLineNo = "", Content = a[prefix + x], RowBgHex = "#38EF4444" });
                removed++; x++;
            }
            else
            {
                result.Add(new DiffLineItem { Prefix = "+", LeftLineNo = "", RightLineNo = (prefix + y + 1).ToString(), Content = b[prefix + y], RowBgHex = "#3810B981" });
                added++; y++;
            }
        }

        while (x < m)
        {
            result.Add(new DiffLineItem { Prefix = "-", LeftLineNo = (prefix + x + 1).ToString(), RightLineNo = "", Content = a[prefix + x], RowBgHex = "#38EF4444" });
            removed++; x++;
        }
        while (y < n)
        {
            result.Add(new DiffLineItem { Prefix = "+", LeftLineNo = "", RightLineNo = (prefix + y + 1).ToString(), Content = b[prefix + y], RowBgHex = "#3810B981" });
            added++; y++;
        }

        for (int s = 0; s < suffix; s++)
        {
            int ai = a.Length - suffix + s;
            int bi = b.Length - suffix + s;
            result.Add(new DiffLineItem { Prefix = " ", LeftLineNo = (ai + 1).ToString(), RightLineNo = (bi + 1).ToString(), Content = a[ai], RowBgHex = "Transparent" });
        }

        return result;
    }

    public static List<FolderDiffItem> DiffFolders(string leftDir, string rightDir)
    {
        var leftMap = Directory.EnumerateFiles(leftDir, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(leftDir, f), f => f, StringComparer.OrdinalIgnoreCase);
        var rightMap = Directory.EnumerateFiles(rightDir, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(rightDir, f), f => f, StringComparer.OrdinalIgnoreCase);

        var allKeys = leftMap.Keys.Union(rightMap.Keys, StringComparer.OrdinalIgnoreCase)
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase);

        var results = new List<FolderDiffItem>();
        foreach (string rel in allKeys)
        {
            bool inL = leftMap.TryGetValue(rel, out string? lf);
            bool inR = rightMap.TryGetValue(rel, out string? rf);

            if (inL && !inR)
            {
                results.Add(new FolderDiffItem { RelativePath = rel, Status = "⬅ 仅左侧存在", LeftFullPath = lf! });
            }
            else if (!inL && inR)
            {
                results.Add(new FolderDiffItem { RelativePath = rel, Status = "➡ 仅右侧存在", RightFullPath = rf! });
            }
            else
            {
                bool same = FilesHaveSameContent(lf!, rf!);
                results.Add(new FolderDiffItem
                {
                    RelativePath = rel,
                    Status = same ? "✅ 完全一致" : "⚠️ 内容不同",
                    LeftFullPath = lf!,
                    RightFullPath = rf!
                });
            }
        }
        return results;
    }

    private static bool FilesHaveSameContent(string a, string b)
    {
        var fa = new FileInfo(a);
        var fb = new FileInfo(b);
        if (fa.Length != fb.Length) return false;

        using var sha = SHA256.Create();
        using var s1 = File.OpenRead(a);
        byte[] h1 = sha.ComputeHash(s1);
        using var s2 = File.OpenRead(b);
        byte[] h2 = sha.ComputeHash(s2);
        return h1.SequenceEqual(h2);
    }
}
