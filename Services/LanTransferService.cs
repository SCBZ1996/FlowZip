using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Media.Imaging;
using FlowZip.Models;
using QRCoder;

namespace FlowZip.Services;

/// <summary>
/// Full-featured LAN Cross-Screen File Hub:
/// - Token-authenticated access & strict root-directory sandbox
/// - Browse, preview (images, HTTP Range video/audio streaming, text/code)
/// - Full CRUD: create folder, rename, safe delete (Recycle Bin), upload, download, copy/move/paste
/// - Bidirectional PC <-> Phone clipboard sync
/// </summary>
public class LanTransferService : IDisposable
{
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private string _rootDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private string _accessToken = string.Empty;

    public bool AllowWrite { get; set; } = true;
    public string? ActiveUrl { get; private set; }
    public string AccessToken => _accessToken;
    public string RootDirectory => _rootDir;
    public bool IsRunning => _listener?.IsListening == true;

    public event Action<string>? LogReceived;
    public Func<string>? ReadPcClipboard;
    public Action<string>? WritePcClipboard;

    public void SetRootDirectory(string dir)
    {
        if (Directory.Exists(dir))
            _rootDir = Path.GetFullPath(dir).TrimEnd('\\');
    }

    public string Start()
    {
        Stop();
        _accessToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();
        string ip = GetLocalIpv4Address();
        int port = FindFreePort();
        ActiveUrl = $"http://{ip}:{port}/?token={_accessToken}";

        _listener = new HttpListener();
        _listener.Prefixes.Add($"http://+:{port}/");
        try
        {
            _listener.Start();
        }
        catch
        {
            _listener = new HttpListener();
            _listener.Prefixes.Add($"http://{ip}:{port}/");
            _listener.Prefixes.Add($"http://localhost:{port}/");
            _listener.Start();
        }

        _cts = new CancellationTokenSource();
        Task.Run(() => ListenLoopAsync(_cts.Token));
        LogReceived?.Invoke($"跨屏互联已启动：{ActiveUrl}");
        LogReceived?.Invoke($"共享根目录：{_rootDir}（权限：{(AllowWrite ? "可读写" : "只读")}）");
        return ActiveUrl;
    }

    public void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); _listener?.Close(); } catch { }
        _listener = null;
        ActiveUrl = null;
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener?.IsListening == true)
        {
            try
            {
                var ctx = await _listener.GetContextAsync();
                _ = Task.Run(() => HandleRequestAsync(ctx));
            }
            catch { break; }
        }
    }

    private bool ValidateToken(HttpListenerRequest req)
    {
        string? qToken = req.QueryString["token"];
        string? hToken = req.Headers["X-FlowZip-Token"];
        string provided = !string.IsNullOrEmpty(hToken) ? hToken : (qToken ?? string.Empty);
        return string.Equals(provided, _accessToken, StringComparison.OrdinalIgnoreCase);
    }

    private string ResolveSafePath(string? relativePath)
    {
        string rel = (relativePath ?? string.Empty).Replace('/', '\\').TrimStart('\\');
        string combined = string.IsNullOrEmpty(rel) ? _rootDir : Path.GetFullPath(Path.Combine(_rootDir, rel));
        string rootWithSep = _rootDir.EndsWith('\\') ? _rootDir : _rootDir + "\\";
        if (!string.Equals(combined, _rootDir, StringComparison.OrdinalIgnoreCase) &&
            !combined.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("路径越权访问被拦截。");
        }
        return combined;
    }

    private async Task HandleRequestAsync(HttpListenerContext ctx)
    {
        var req = ctx.Request;
        var resp = ctx.Response;
        try
        {
            if (!ValidateToken(req))
            {
                await WriteJsonAsync(resp, 403, new { error = "无效的安全令牌，请重新扫描顺压二维码。" });
                return;
            }

            string path = req.Url?.AbsolutePath ?? "/";

            // 1. Mobile Liquid Glass Web App
            if (path == "/" && req.HttpMethod == "GET")
            {
                byte[] html = Encoding.UTF8.GetBytes(BuildMobileWebAppHtml());
                resp.ContentType = "text/html; charset=utf-8";
                resp.ContentLength64 = html.Length;
                await resp.OutputStream.WriteAsync(html);
                resp.Close();
                return;
            }

            // 2. List Directory API
            if (path == "/api/list" && req.HttpMethod == "GET")
            {
                string rel = req.QueryString["path"] ?? string.Empty;
                string fullDir = ResolveSafePath(rel);
                if (!Directory.Exists(fullDir))
                {
                    await WriteJsonAsync(resp, 404, new { error = "目录不存在" });
                    return;
                }

                var items = new List<object>();
                var di = new DirectoryInfo(fullDir);
                foreach (var d in di.EnumerateDirectories().OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
                {
                    if ((d.Attributes & FileAttributes.System) != 0) continue;
                    items.Add(new
                    {
                        name = d.Name,
                        relPath = Path.GetRelativePath(_rootDir, d.FullName).Replace('\\', '/'),
                        isDir = true,
                        kind = "folder",
                        sizeText = "--",
                        modified = d.LastWriteTime.ToString("MM-dd HH:mm")
                    });
                }
                foreach (var f in di.EnumerateFiles().OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
                {
                    if ((f.Attributes & FileAttributes.System) != 0) continue;
                    var kind = FileClassifier.Classify(f.FullName);
                    items.Add(new
                    {
                        name = f.Name,
                        relPath = Path.GetRelativePath(_rootDir, f.FullName).Replace('\\', '/'),
                        isDir = false,
                        kind = kind.ToString().ToLowerInvariant(),
                        sizeText = FileEntryItem.FormatBytes(f.Length),
                        modified = f.LastWriteTime.ToString("MM-dd HH:mm")
                    });
                }

                await WriteJsonAsync(resp, 200, new
                {
                    currentPath = Path.GetRelativePath(_rootDir, fullDir).Replace('\\', '/') is "." ? "" : Path.GetRelativePath(_rootDir, fullDir).Replace('\\', '/'),
                    rootName = Path.GetFileName(_rootDir) is { Length: > 0 } rn ? rn : _rootDir,
                    allowWrite = AllowWrite,
                    items
                });
                return;
            }

            // 3. Stream / Preview / Download File (with HTTP Range 206 for video/audio seeking!)
            if ((path == "/api/file" || path == "/api/download") && req.HttpMethod == "GET")
            {
                string rel = req.QueryString["path"] ?? string.Empty;
                string fullPath = ResolveSafePath(rel);
                if (!File.Exists(fullPath))
                {
                    resp.StatusCode = 404;
                    resp.Close();
                    return;
                }

                bool forceDownload = path == "/api/download";
                await ServeFileWithRangeAsync(req, resp, fullPath, forceDownload);
                return;
            }

            // 3b. Streaming Folder-as-ZIP Download (zero temp file on disk!)
            if (path == "/api/download-zip" && req.HttpMethod == "GET")
            {
                string rel = req.QueryString["path"] ?? string.Empty;
                string fullDir = ResolveSafePath(rel);
                if (!Directory.Exists(fullDir))
                {
                    resp.StatusCode = 404;
                    resp.Close();
                    return;
                }

                string zipName = (Path.GetFileName(fullDir.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : "FlowZip_Folder") + ".zip";
                resp.StatusCode = 200;
                resp.ContentType = "application/zip";
                resp.AddHeader("Content-Disposition", $"attachment; filename*=UTF-8''{Uri.EscapeDataString(zipName)}");
                LogReceived?.Invoke($"📦 手机打包下载目录：{zipName}");

                using (var zip = new System.IO.Compression.ZipArchive(resp.OutputStream, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
                {
                    foreach (string file in Directory.EnumerateFiles(fullDir, "*", SearchOption.AllDirectories))
                    {
                        try
                        {
                            string entryName = Path.GetRelativePath(fullDir, file).Replace('\\', '/');
                            var entry = zip.CreateEntry(entryName, System.IO.Compression.CompressionLevel.Fastest);
                            using var entryStream = entry.Open();
                            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                            await fs.CopyToAsync(entryStream);
                        }
                        catch { }
                    }
                }
                resp.Close();
                return;
            }

            // 4. Bidirectional Clipboard API
            if (path == "/api/clipboard" && req.HttpMethod == "GET")
            {
                string text = ReadPcClipboard?.Invoke() ?? string.Empty;
                await WriteJsonAsync(resp, 200, new { text });
                return;
            }
            if (path == "/api/clipboard" && req.HttpMethod == "POST")
            {
                using var sr = new StreamReader(req.InputStream, Encoding.UTF8);
                string body = await sr.ReadToEndAsync();
                using var doc = JsonDocument.Parse(body);
                string text = doc.RootElement.GetProperty("text").GetString() ?? string.Empty;
                WritePcClipboard?.Invoke(text);
                LogReceived?.Invoke($"📋 收到手机剪贴板 ({text.Length} 字)");
                await WriteJsonAsync(resp, 200, new { ok = true });
                return;
            }

            // Write Operations Gate
            if (!AllowWrite)
            {
                await WriteJsonAsync(resp, 403, new { error = "电脑端当前为「只读模式」，请在顺压中开启读写权限。" });
                return;
            }

            // 5. Upload File to Current Directory
            if (path == "/api/upload" && req.HttpMethod == "POST")
            {
                string targetRel = req.QueryString["dir"] ?? string.Empty;
                string targetDir = ResolveSafePath(targetRel);
                Directory.CreateDirectory(targetDir);

                string rawName = Uri.UnescapeDataString(req.Headers["X-File-Name"] ?? $"phone_{DateTime.Now:HHmmss}.bin");
                string safeName = Path.GetFileName(rawName);
                string dest = GetUniquePath(Path.Combine(targetDir, safeName));

                using (var fs = File.Create(dest))
                    await req.InputStream.CopyToAsync(fs);

                LogReceived?.Invoke($"⬆ 手机上传：{Path.GetFileName(dest)}");
                await WriteJsonAsync(resp, 200, new { ok = true, name = Path.GetFileName(dest) });
                return;
            }

            // 6. Create Folder
            if (path == "/api/mkdir" && req.HttpMethod == "POST")
            {
                var doc = await ReadJsonBodyAsync(req);
                string dirRel = doc.RootElement.GetProperty("dir").GetString() ?? "";
                string name = Path.GetFileName(doc.RootElement.GetProperty("name").GetString() ?? "");
                if (string.IsNullOrWhiteSpace(name)) { await WriteJsonAsync(resp, 400, new { error = "名称不能为空" }); return; }

                string newDir = ResolveSafePath(Path.Combine(dirRel, name));
                Directory.CreateDirectory(newDir);
                LogReceived?.Invoke($"📁 手机新建文件夹：{name}");
                await WriteJsonAsync(resp, 200, new { ok = true });
                return;
            }

            // 7. Rename File / Folder
            if (path == "/api/rename" && req.HttpMethod == "POST")
            {
                var doc = await ReadJsonBodyAsync(req);
                string oldRel = doc.RootElement.GetProperty("path").GetString() ?? "";
                string newName = Path.GetFileName(doc.RootElement.GetProperty("newName").GetString() ?? "");
                if (string.IsNullOrWhiteSpace(newName)) { await WriteJsonAsync(resp, 400, new { error = "新名称无效" }); return; }

                string oldFull = ResolveSafePath(oldRel);
                string parent = Path.GetDirectoryName(oldFull) ?? _rootDir;
                string newFull = ResolveSafePath(Path.GetRelativePath(_rootDir, Path.Combine(parent, newName)));

                if (File.Exists(oldFull)) File.Move(oldFull, newFull);
                else if (Directory.Exists(oldFull)) Directory.Move(oldFull, newFull);
                else { await WriteJsonAsync(resp, 404, new { error = "目标不存在" }); return; }

                LogReceived?.Invoke($"✏️ 手机重命名：{Path.GetFileName(oldFull)} → {newName}");
                await WriteJsonAsync(resp, 200, new { ok = true });
                return;
            }

            // 8. Safe Delete to Windows Recycle Bin
            if (path == "/api/delete" && req.HttpMethod == "POST")
            {
                var doc = await ReadJsonBodyAsync(req);
                string targetRel = doc.RootElement.GetProperty("path").GetString() ?? "";
                string full = ResolveSafePath(targetRel);
                if (string.Equals(full, _rootDir, StringComparison.OrdinalIgnoreCase))
                {
                    await WriteJsonAsync(resp, 400, new { error = "不允许删除共享根目录" });
                    return;
                }
                DiskAnalyzerService.MoveToRecycleBin(full);
                LogReceived?.Invoke($"🗑 手机删除（已入回收站）：{Path.GetFileName(full)}");
                await WriteJsonAsync(resp, 200, new { ok = true });
                return;
            }

            // 9. Copy / Move (Paste) between PC folders
            if (path == "/api/paste" && req.HttpMethod == "POST")
            {
                var doc = await ReadJsonBodyAsync(req);
                string srcRel = doc.RootElement.GetProperty("src").GetString() ?? "";
                string destDirRel = doc.RootElement.GetProperty("destDir").GetString() ?? "";
                string mode = doc.RootElement.GetProperty("mode").GetString() ?? "copy";

                string srcFull = ResolveSafePath(srcRel);
                string destDir = ResolveSafePath(destDirRel);
                string destFull = GetUniquePath(Path.Combine(destDir, Path.GetFileName(srcFull)));

                if (File.Exists(srcFull))
                {
                    if (mode == "cut") File.Move(srcFull, destFull);
                    else File.Copy(srcFull, destFull, false);
                }
                else if (Directory.Exists(srcFull))
                {
                    if (mode == "cut") Directory.Move(srcFull, destFull);
                    else CopyDirectoryRecursive(srcFull, destFull);
                }
                else
                {
                    await WriteJsonAsync(resp, 404, new { error = "源文件不存在" });
                    return;
                }

                LogReceived?.Invoke($"📌 手机{(mode == "cut" ? "移动" : "复制")}：{Path.GetFileName(srcFull)} → {destDirRel}");
                await WriteJsonAsync(resp, 200, new { ok = true });
                return;
            }

            resp.StatusCode = 404;
            resp.Close();
        }
        catch (Exception ex)
        {
            try { await WriteJsonAsync(resp, 500, new { error = ex.Message }); } catch { }
        }
    }

    private async Task ServeFileWithRangeAsync(HttpListenerRequest req, HttpListenerResponse resp, string fullPath, bool forceDownload)
    {
        var fi = new FileInfo(fullPath);
        long totalLen = fi.Length;
        string mime = GetMimeType(fullPath);

        resp.ContentType = forceDownload ? "application/octet-stream" : mime;
        resp.AddHeader("Accept-Ranges", "bytes");
        if (forceDownload)
            resp.AddHeader("Content-Disposition", $"attachment; filename*=UTF-8''{Uri.EscapeDataString(fi.Name)}");

        long start = 0;
        long end = totalLen - 1;
        string? rangeHeader = req.Headers["Range"];

        if (!string.IsNullOrEmpty(rangeHeader) && rangeHeader.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
        {
            string[] parts = rangeHeader["bytes=".Length..].Split('-');
            if (long.TryParse(parts[0], out long s)) start = s;
            if (parts.Length > 1 && long.TryParse(parts[1], out long e)) end = Math.Min(e, totalLen - 1);

            if (start < 0 || start > end || start >= totalLen)
            {
                resp.StatusCode = 416;
                resp.Close();
                return;
            }
            resp.StatusCode = 206;
            resp.AddHeader("Content-Range", $"bytes {start}-{end}/{totalLen}");
        }
        else
        {
            resp.StatusCode = 200;
        }

        long lengthToSend = Math.Max(0, end - start + 1);
        resp.ContentLength64 = lengthToSend;

        using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        fs.Seek(start, SeekOrigin.Begin);
        byte[] buf = new byte[65536];
        long remaining = lengthToSend;
        while (remaining > 0)
        {
            int toRead = (int)Math.Min(buf.Length, remaining);
            int read = await fs.ReadAsync(buf, 0, toRead);
            if (read <= 0) break;
            await resp.OutputStream.WriteAsync(buf, 0, read);
            remaining -= read;
        }
        resp.Close();
    }

    private static async Task<JsonDocument> ReadJsonBodyAsync(HttpListenerRequest req)
    {
        using var sr = new StreamReader(req.InputStream, Encoding.UTF8);
        return JsonDocument.Parse(await sr.ReadToEndAsync());
    }

    private static async Task WriteJsonAsync(HttpListenerResponse resp, int statusCode, object payload)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
        resp.StatusCode = statusCode;
        resp.ContentType = "application/json; charset=utf-8";
        resp.ContentLength64 = bytes.Length;
        await resp.OutputStream.WriteAsync(bytes);
        resp.Close();
    }

    private static string GetUniquePath(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return path;
        string dir = Path.GetDirectoryName(path) ?? string.Empty;
        string name = Path.GetFileNameWithoutExtension(path);
        string ext = Path.GetExtension(path);
        int i = 1;
        string candidate;
        do { candidate = Path.Combine(dir, $"{name} ({i++}){ext}"); }
        while (File.Exists(candidate) || Directory.Exists(candidate));
        return candidate;
    }

    private static void CopyDirectoryRecursive(string srcDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (string file in Directory.GetFiles(srcDir))
            File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), true);
        foreach (string sub in Directory.GetDirectories(srcDir))
            CopyDirectoryRecursive(sub, Path.Combine(destDir, Path.GetFileName(sub)));
    }

    private static string GetMimeType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".bmp" => "image/bmp",
        ".svg" => "image/svg+xml",
        ".mp4" or ".m4v" => "video/mp4",
        ".webm" => "video/webm",
        ".mov" => "video/quicktime",
        ".mp3" => "audio/mpeg",
        ".wav" => "audio/wav",
        ".ogg" => "audio/ogg",
        ".pdf" => "application/pdf",
        ".txt" or ".md" or ".json" or ".xml" or ".csv" or ".log" or ".cs" or ".py" or ".js" or ".html" or ".css" => "text/plain; charset=utf-8",
        _ => "application/octet-stream"
    };

    private string BuildMobileWebAppHtml() => @"<!DOCTYPE html>
<html lang=""zh-CN"">
<head>
<meta charset=""utf-8""/>
<meta name=""viewport"" content=""width=device-width,initial-scale=1,maximum-scale=1""/>
<title>顺压 FlowZip · 跨屏文件互联</title>
<style>
:root{--bg:#090d18;--glass:rgba(22,32,54,.68);--rim:rgba(255,255,255,.18);--cyan:#38bdf8;--blue:#2563eb;--text:#f8fafc;--sub:#94a3b8;}
*{box-sizing:border-box;}
body{margin:0;padding:14px;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',sans-serif;background:radial-gradient(circle at 10% 10%,#1d4ed844,transparent 42%),radial-gradient(circle at 90% 90%,#0ea5e933,transparent 45%),var(--bg);color:var(--text);min-height:100vh;}
.glass{background:var(--glass);backdrop-filter:blur(18px);-webkit-backdrop-filter:blur(18px);border:1px solid var(--rim);border-radius:16px;padding:14px;margin-bottom:12px;}
.top{display:flex;justify-content:space-between;align-items:center;gap:8px;}
h1{font-size:17px;margin:0;color:var(--cyan);}
.path{font-size:12px;color:var(--sub);word-break:break-all;margin-top:4px;}
.bar{display:flex;flex-wrap:wrap;gap:8px;margin-top:10px;}
button,.btn{background:rgba(255,255,255,.1);border:1px solid var(--rim);color:#fff;border-radius:10px;padding:7px 12px;font-size:12.5px;cursor:pointer;text-decoration:none;}
button.primary{background:linear-gradient(135deg,var(--cyan),var(--blue));border-color:rgba(255,255,255,.35);font-weight:600;}
button.danger{background:rgba(239,68,68,.25);border-color:rgba(239,68,68,.5);color:#fecaca;}
.row{display:flex;align-items:center;justify-content:space-between;padding:10px 6px;border-bottom:1px solid rgba(255,255,255,.07);gap:8px;}
.row:last-child{border-bottom:none;}
.main{flex:1;min-width:0;cursor:pointer;}
.name{font-size:14px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;}
.meta{font-size:11px;color:var(--sub);margin-top:2px;}
.acts{display:flex;gap:5px;flex-shrink:0;}
.acts button{padding:5px 8px;font-size:11.5px;}
textarea,input[type=text]{width:100%;background:rgba(9,13,24,.7);border:1px solid var(--rim);border-radius:10px;color:#fff;padding:8px 10px;font-size:13px;}
.modal{position:fixed;inset:0;background:rgba(5,8,16,.86);backdrop-filter:blur(12px);display:none;flex-direction:column;padding:16px;z-index:99;}
.modal.show{display:flex;}
.modal-body{flex:1;overflow:auto;display:flex;align-items:center;justify-content:center;margin:10px 0;}
.modal-body img,.modal-body video{max-width:100%;max-height:78vh;border-radius:10px;}
.modal-body pre{width:100%;height:100%;margin:0;white-space:pre-wrap;word-break:break-all;font-size:12.5px;background:rgba(15,23,42,.8);padding:12px;border-radius:10px;overflow:auto;}
.toast{position:fixed;bottom:18px;left:50%;transform:translateX(-50%);background:#0f172a;border:1px solid var(--cyan);padding:8px 16px;border-radius:999px;font-size:12.5px;display:none;z-index:120;}
</style>
</head>
<body>
<div class=""glass"">
  <div class=""top"">
    <h1>⚡ 顺压 FlowZip · 跨屏互联</h1>
    <span id=""permBadge"" style=""font-size:11px;color:#38bdf8;""></span>
  </div>
  <div id=""curPath"" class=""path"">/</div>
  <div class=""bar"">
    <button onclick=""goUp()"">⬆ 上一级</button>
    <button onclick=""loadDir(state.path)"">↻ 刷新</button>
    <button id=""btnMkdir"" onclick=""mkDir()"">📁 新建文件夹</button>
    <button id=""btnUpload"" class=""primary"" onclick=""document.getElementById('upFile').click()"">⬆ 上传文件</button>
    <button id=""btnPaste"" class=""primary"" style=""display:none;"" onclick=""doPaste()"">📌 粘贴到此处</button>
    <input id=""upFile"" type=""file"" multiple style=""display:none;"" onchange=""uploadFiles(this.files)""/>
  </div>
</div>

<div class=""glass"">
  <div class=""top"" style=""margin-bottom:8px;"">
    <strong style=""font-size:13.5px;"">📋 电脑 ↔ 手机双向剪贴板</strong>
    <div style=""display:flex;gap:6px;"">
      <button onclick=""pullClip()"">⬇ 读取电脑剪贴板</button>
      <button class=""primary"" onclick=""pushClip()"">⬆ 发送到电脑</button>
    </div>
  </div>
  <textarea id=""clipBox"" rows=""2"" placeholder=""在此输入文字发送到电脑剪贴板，或点击读取电脑剪贴板...""></textarea>
</div>

<div class=""glass"" id=""listBox"">加载中...</div>

<div class=""modal"" id=""previewModal"">
  <div class=""top"">
    <strong id=""pvTitle"" style=""font-size:14px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;""></strong>
    <div style=""display:flex;gap:8px;"">
      <a id=""pvDownload"" class=""btn primary"" download>⬇ 下载</a>
      <button onclick=""closePreview()"">✕ 关闭</button>
    </div>
  </div>
  <div class=""modal-body"" id=""pvBody""></div>
</div>
<div class=""toast"" id=""toast""></div>

<script>
const token = new URLSearchParams(location.search).get('token') || '';
const state = { path: '', allowWrite: true, clip: null };

function toast(m){ const t=document.getElementById('toast'); t.textContent=m; t.style.display='block'; setTimeout(()=>t.style.display='none',2200); }
function apiUrl(u){ return u + (u.includes('?') ? '&' : '?') + 'token=' + encodeURIComponent(token); }

async function loadDir(p){
  const res = await fetch(apiUrl('/api/list?path=' + encodeURIComponent(p || '')));
  const data = await res.json();
  if(!res.ok){ toast(data.error || '加载失败'); return; }
  state.path = data.currentPath || '';
  state.allowWrite = data.allowWrite;
  document.getElementById('curPath').textContent = '💻 ' + data.rootName + '/' + state.path;
  document.getElementById('permBadge').textContent = state.allowWrite ? '🔓 可读写' : '🔒 只读';
  document.getElementById('btnMkdir').style.display = state.allowWrite ? '' : 'none';
  document.getElementById('btnUpload').style.display = state.allowWrite ? '' : 'none';
  document.getElementById('btnPaste').style.display = (state.allowWrite && state.clip) ? '' : 'none';

  const box = document.getElementById('listBox');
  if(!data.items.length){ box.innerHTML = '<div style=""color:#64748b;text-align:center;padding:24px;"">空文件夹</div>'; return; }
  const icons = {folder:'📁',archive:'🗜️',image:'🖼️',video:'🎬',audio:'🎵',table:'📊',document:'📘',text:'📄',other:'📦'};
  box.innerHTML = data.items.map(it => {
    const ic = icons[it.kind] || '📦';
    const ep = encodeURIComponent(it.relPath);
    const en = encodeURIComponent(it.name);
    const writeActs = state.allowWrite
      ? `<button onclick=""setClip('${ep}','copy')"">复制</button><button onclick=""setClip('${ep}','cut')"">剪切</button><button onclick=""renameItem('${ep}','${en}')"">改名</button><button class='danger' onclick=""delItem('${ep}','${en}')"">删</button>`
      : '';
    return `<div class=""row"">
      <div class=""main"" onclick=""onOpen('${ep}','${en}',${it.isDir},'${it.kind}')"">
        <div class=""name"">${ic} ${it.name}</div>
        <div class=""meta"">${it.sizeText} · ${it.modified}</div>
      </div>
      <div class=""acts"">${!it.isDir ? `<a class='btn' href='${apiUrl('/api/download?path='+ep)}'>⬇</a>` : `<a class='btn' href='${apiUrl('/api/download-zip?path='+ep)}' title='打包下载整个目录'>📦</a>`}${writeActs}</div>
    </div>`;
  }).join('');
}

function goUp(){
  if(!state.path) return;
  const parts = state.path.split('/').filter(Boolean);
  parts.pop();
  loadDir(parts.join('/'));
}

async function onOpen(ep, en, isDir, kind){
  const rel = decodeURIComponent(ep), name = decodeURIComponent(en);
  if(isDir){ loadDir(rel); return; }
  const url = apiUrl('/api/file?path=' + ep);
  const dlUrl = apiUrl('/api/download?path=' + ep);
  document.getElementById('pvTitle').textContent = name;
  document.getElementById('pvDownload').href = dlUrl;
  const body = document.getElementById('pvBody');
  if(kind === 'image'){
    body.innerHTML = `<img src=""${url}""/>`;
  } else if(kind === 'video'){
    body.innerHTML = `<video src=""${url}"" controls playsinline autoplay></video>`;
  } else if(kind === 'audio'){
    body.innerHTML = `<audio src=""${url}"" controls autoplay style=""width:100%;""></audio>`;
  } else if(kind === 'text' || kind === 'table'){
    const txt = await (await fetch(url)).text();
    body.innerHTML = `<pre>${txt.replace(/</g,'&lt;')}</pre>`;
  } else {
    body.innerHTML = `<div style=""text-align:center;""><p style=""color:#94a3b8;"">该格式暂不支持浏览器内直接渲染</p><a class=""btn primary"" href=""${dlUrl}"">点击下载到手机查看</a></div>`;
  }
  document.getElementById('previewModal').classList.add('show');
}

function closePreview(){ document.getElementById('previewModal').classList.remove('show'); document.getElementById('pvBody').innerHTML=''; }

async function mkDir(){
  const name = prompt('输入新文件夹名称：');
  if(!name) return;
  const res = await fetch(apiUrl('/api/mkdir'), {method:'POST', body:JSON.stringify({dir:state.path, name})});
  if(res.ok){ toast('已新建文件夹'); loadDir(state.path); } else toast('创建失败');
}

async function renameItem(ep, en){
  const oldName = decodeURIComponent(en);
  const newName = prompt('重命名为：', oldName);
  if(!newName || newName === oldName) return;
  const res = await fetch(apiUrl('/api/rename'), {method:'POST', body:JSON.stringify({path:decodeURIComponent(ep), newName})});
  if(res.ok){ toast('重命名成功'); loadDir(state.path); } else toast('重命名失败');
}

async function delItem(ep, en){
  if(!confirm('确定将「' + decodeURIComponent(en) + '」移入电脑回收站吗？')) return;
  const res = await fetch(apiUrl('/api/delete'), {method:'POST', body:JSON.stringify({path:decodeURIComponent(ep)})});
  if(res.ok){ toast('已移入电脑回收站'); loadDir(state.path); } else toast('删除失败');
}

function setClip(ep, mode){
  state.clip = { src: decodeURIComponent(ep), mode };
  document.getElementById('btnPaste').style.display = '';
  toast(mode === 'cut' ? '已剪切，进入目标目录点击粘贴' : '已复制，进入目标目录点击粘贴');
}

async function doPaste(){
  if(!state.clip) return;
  const res = await fetch(apiUrl('/api/paste'), {method:'POST', body:JSON.stringify({src:state.clip.src, destDir:state.path, mode:state.clip.mode})});
  if(res.ok){ toast('粘贴完成！'); if(state.clip.mode==='cut'){ state.clip=null; document.getElementById('btnPaste').style.display='none'; } loadDir(state.path); }
  else toast('粘贴失败');
}

function uploadOneWithProgress(file, idx, total){
  return new Promise((resolve, reject) => {
    const xhr = new XMLHttpRequest();
    const startTs = Date.now();
    xhr.open('POST', apiUrl('/api/upload?dir=' + encodeURIComponent(state.path)));
    xhr.setRequestHeader('X-File-Name', encodeURIComponent(file.name));
    xhr.upload.onprogress = e => {
      if(!e.lengthComputable) return;
      const pct = Math.min(100, Math.round(e.loaded * 100 / e.total));
      const sec = Math.max(0.1, (Date.now() - startTs) / 1000);
      const mbps = (e.loaded / (1024 * 1024) / sec).toFixed(1);
      toast(`⬆ [${idx}/${total}] ${file.name}  ${pct}% (${mbps} MB/s)`);
    };
    xhr.onload = () => xhr.status >= 200 && xhr.status < 300 ? resolve() : reject(new Error('HTTP ' + xhr.status));
    xhr.onerror = () => reject(new Error('网络错误'));
    xhr.send(file);
  });
}

async function uploadFiles(files){
  if(!files || !files.length) return;
  try {
    for(let i = 0; i < files.length; i++){
      await uploadOneWithProgress(files[i], i + 1, files.length);
    }
    toast('✅ 全部上传完成！');
    loadDir(state.path);
  } catch(err) {
    toast('❌ 上传失败：' + (err && err.message ? err.message : err));
  }
}

async function pullClip(){
  const res = await fetch(apiUrl('/api/clipboard'));
  const data = await res.json();
  document.getElementById('clipBox').value = data.text || '';
  if(data.text && navigator.clipboard){ try{ await navigator.clipboard.writeText(data.text); }catch{} }
  toast('已读取电脑剪贴板');
}

async function pushClip(){
  const text = document.getElementById('clipBox').value;
  if(!text) return;
  const res = await fetch(apiUrl('/api/clipboard'), {method:'POST', body:JSON.stringify({text})});
  if(res.ok) toast('✅ 已写入电脑剪贴板！');
}

loadDir('');
</script>
</body></html>";

    public static BitmapImage GenerateQrBitmap(string url)
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(url, QRCodeGenerator.ECCLevel.Q);
        var pngQr = new PngByteQRCode(data);
        byte[] bytes = pngQr.GetGraphic(10);

        var bmp = new BitmapImage();
        using var ms = new MemoryStream(bytes);
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = ms;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    private static string GetLocalIpv4Address()
    {
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up) continue;
            if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            foreach (var addr in ni.GetIPProperties().UnicastAddresses)
            {
                if (addr.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(addr.Address))
                    return addr.Address.ToString();
            }
        }
        return "127.0.0.1";
    }

    private static int FindFreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    public void Dispose() => Stop();
}
