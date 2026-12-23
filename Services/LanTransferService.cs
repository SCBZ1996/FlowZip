using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Windows.Media.Imaging;
using QRCoder;

namespace FlowZip.Services;

/// <summary>
/// Built-in zero-install LocalSend-style LAN HTTP server with QR code sharing & phone-to-PC upload.
/// </summary>
public class LanTransferService : IDisposable
{
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private readonly List<string> _sharedFiles = new();
    private string _receiveDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "FlowZip_Receive");

    public string? ActiveUrl { get; private set; }
    public bool IsRunning => _listener?.IsListening == true;
    public event Action<string>? LogReceived;

    public void SetSharedFiles(IEnumerable<string> files)
    {
        lock (_sharedFiles)
        {
            _sharedFiles.Clear();
            _sharedFiles.AddRange(files.Where(File.Exists));
        }
    }

    public void SetReceiveDirectory(string dir)
    {
        if (!string.IsNullOrWhiteSpace(dir))
            _receiveDir = dir;
    }

    public string Start()
    {
        Stop();
        string ip = GetLocalIpv4Address();
        int port = FindFreePort();
        ActiveUrl = $"http://{ip}:{port}/";

        _listener = new HttpListener();
        _listener.Prefixes.Add($"http://+:{port}/");
        try
        {
            _listener.Start();
        }
        catch
        {
            // Fallback without URLACL admin reservation
            _listener = new HttpListener();
            _listener.Prefixes.Add($"http://{ip}:{port}/");
            _listener.Prefixes.Add($"http://localhost:{port}/");
            _listener.Start();
        }

        _cts = new CancellationTokenSource();
        Task.Run(() => ListenLoopAsync(_cts.Token));
        LogReceived?.Invoke($"服务已启动：{ActiveUrl}");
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

    private async Task HandleRequestAsync(HttpListenerContext ctx)
    {
        try
        {
            string path = ctx.Request.Url?.AbsolutePath ?? "/";

            if (path == "/" && ctx.Request.HttpMethod == "GET")
            {
                byte[] html = Encoding.UTF8.GetBytes(BuildMobileHtml());
                ctx.Response.ContentType = "text/html; charset=utf-8";
                ctx.Response.ContentLength64 = html.Length;
                await ctx.Response.OutputStream.WriteAsync(html);
                ctx.Response.Close();
                return;
            }

            if (path.StartsWith("/download/", StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse(path["/download/".Length..], out int idx))
                {
                    string? filePath = null;
                    lock (_sharedFiles)
                    {
                        if (idx >= 0 && idx < _sharedFiles.Count)
                            filePath = _sharedFiles[idx];
                    }

                    if (filePath != null && File.Exists(filePath))
                    {
                        string name = Path.GetFileName(filePath);
                        ctx.Response.ContentType = "application/octet-stream";
                        ctx.Response.AddHeader("Content-Disposition", $"attachment; filename*=UTF-8''{Uri.EscapeDataString(name)}");
                        var fi = new FileInfo(filePath);
                        ctx.Response.ContentLength64 = fi.Length;
                        LogReceived?.Invoke($"⬇ 手机正在下载：{name}");
                        using var fs = File.OpenRead(filePath);
                        await fs.CopyToAsync(ctx.Response.OutputStream);
                        ctx.Response.Close();
                        return;
                    }
                }
            }

            if (path == "/upload" && ctx.Request.HttpMethod == "POST")
            {
                string rawName = Uri.UnescapeDataString(ctx.Request.Headers["X-File-Name"] ?? $"phone_{DateTime.Now:HHmmss}.bin");
                string safeName = Path.GetFileName(rawName);
                Directory.CreateDirectory(_receiveDir);
                string dest = Path.Combine(_receiveDir, safeName);
                int dup = 1;
                while (File.Exists(dest))
                    dest = Path.Combine(_receiveDir, $"{Path.GetFileNameWithoutExtension(safeName)}_{dup++}{Path.GetExtension(safeName)}");

                using (var fs = File.Create(dest))
                    await ctx.Request.InputStream.CopyToAsync(fs);

                LogReceived?.Invoke($"⬆ 已收到手机文件：{Path.GetFileName(dest)}");
                byte[] ok = Encoding.UTF8.GetBytes("OK");
                ctx.Response.StatusCode = 200;
                await ctx.Response.OutputStream.WriteAsync(ok);
                ctx.Response.Close();
                return;
            }

            ctx.Response.StatusCode = 404;
            ctx.Response.Close();
        }
        catch
        {
            try { ctx.Response.Close(); } catch { }
        }
    }

    private string BuildMobileHtml()
    {
        var sb = new StringBuilder();
        sb.Append(@"<!DOCTYPE html>
<html lang=""zh-CN"">
<head>
<meta charset=""utf-8""/>
<meta name=""viewport"" content=""width=device-width, initial-scale=1""/>
<title>顺压 FlowZip · 局域网快传</title>
<style>
body{margin:0;padding:20px;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',sans-serif;background:#0b1120;color:#f8fafc;}
.card{background:rgba(30,41,59,.78);border:1px solid rgba(255,255,255,.16);border-radius:16px;padding:18px;margin-bottom:16px;}
h1{font-size:20px;margin:0 0 6px;color:#38bdf8;}
.sub{font-size:13px;color:#94a3b8;margin-bottom:14px;}
.item{display:flex;justify-content:space-between;align-items:center;padding:10px 0;border-bottom:1px solid rgba(255,255,255,.08);}
.item:last-child{border-bottom:none;}
a.btn,button.btn{background:linear-gradient(135deg,#38bdf8,#2563eb);color:#fff;text-decoration:none;border:none;border-radius:10px;padding:8px 14px;font-size:13px;font-weight:600;cursor:pointer;}
input[type=file]{width:100%;margin:10px 0;color:#cbd5e1;}
#msg{font-size:13px;color:#34d399;margin-top:8px;}
</style>
</head>
<body>
<div class=""card"">
  <h1>⚡ 顺压 FlowZip 局域网快传</h1>
  <div class=""sub"">免装 App · 局域网满速双向收发</div>");
        lock (_sharedFiles)
        {
            if (_sharedFiles.Count == 0)
            {
                sb.Append("<div class='sub'>电脑端暂未添加分享文件，可直接向电脑上传文件。</div>");
            }
            else
            {
                for (int i = 0; i < _sharedFiles.Count; i++)
                {
                    string name = WebUtility.HtmlEncode(Path.GetFileName(_sharedFiles[i]));
                    sb.Append($"<div class='item'><span>📄 {name}</span><a class='btn' href='/download/{i}'>下载</a></div>");
                }
            }
        }
        sb.Append(@"</div>
<div class=""card"">
  <h1>📤 上传文件到电脑</h1>
  <input id=""f"" type=""file"" multiple/>
  <button class=""btn"" onclick=""up()"">立即发送到电脑</button>
  <div id=""msg""></div>
</div>
<script>
async function up(){
  const files = document.getElementById('f').files;
  if(!files.length){ alert('请先选择文件'); return; }
  const msg = document.getElementById('msg');
  for(const file of files){
    msg.textContent = '正在发送 ' + file.name + ' ...';
    await fetch('/upload', { method:'POST', headers:{ 'X-File-Name': encodeURIComponent(file.name) }, body: file });
  }
  msg.textContent = '✅ 全部发送成功！';
}
</script>
</body></html>");
        return sb.ToString();
    }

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
