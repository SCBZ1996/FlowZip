using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace FlowZip.Views;

/// <summary>
/// Option B Hybrid Host (modeled after DeskCabin WebConsoleHost):
/// - Lazily creates a single offline WebView2 Liquid Glass modern console only when visible
/// - Automatically disposes the WebView2 runtime process tree after 120s of inactivity/hidden state
/// - Smoothly falls back to classic WPF DashboardView if WebView2 Runtime is unavailable (e.g. Win7)
/// </summary>
public sealed class WebConsoleHost : System.Windows.Controls.UserControl, IDisposable
{
    private const string ConsoleOrigin = "https://console.flowzip.local/";
    private static readonly TimeSpan IdleSuspendDelay = TimeSpan.FromSeconds(15);

    private WebView2? _webView;
    private Task? _initTask;
    private bool _ready;
    private bool _isSuspended;
    private bool _failedPermanently;
    private bool _disposed;
    private string? _pendingStateJson;
    private double _zoomFactor = 1.0;
    private System.Drawing.Color _bgColor = System.Drawing.Color.FromArgb(255, 11, 16, 29);
    private readonly DispatcherTimer _idleSuspendTimer;

    public event Action<string, JsonElement>? ActionReceived;
    public event Action<string>? FileDropped;
    public event Action? ConsoleReady;
    public event Action? FallbackRequested;

    public bool IsRuntimeLoaded => _webView != null;
    public bool IsFailedPermanently => _failedPermanently;

    public WebConsoleHost()
    {
        Background = System.Windows.Media.Brushes.Transparent;
        _idleSuspendTimer = new DispatcherTimer { Interval = IdleSuspendDelay };
        _idleSuspendTimer.Tick += async (_, _) =>
        {
            _idleSuspendTimer.Stop();
            await SuspendRuntimeAsync();
        };
        Loaded += (_, _) => SetActive(true);
    }

    public void SetZoomPercent(int percent)
    {
        _zoomFactor = Math.Max(0.85, Math.Min(1.35, percent / 100.0));
        if (_webView != null && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
        {
            try { _webView.ZoomFactor = _zoomFactor; } catch { }
        }
    }

    public void SetBackdropColor(string hexColor)
    {
        try
        {
            var wpfColor = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hexColor);
            _bgColor = System.Drawing.Color.FromArgb(255, wpfColor.R, wpfColor.G, wpfColor.B);
            if (_webView != null && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
                _webView.DefaultBackgroundColor = _bgColor;
        }
        catch { }
    }

    public void SetActive(bool active)
    {
        if (_disposed) return;
        if (active)
        {
            _idleSuspendTimer.Stop();
            if (_isSuspended && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763) && _webView?.CoreWebView2 != null)
            {
                try
                {
                    _webView.Visibility = Visibility.Visible;
                    _webView.CoreWebView2.Resume();
                    _isSuspended = false;
                }
                catch { }
            }
            if (!_failedPermanently && _webView == null)
                _ = EnsureLoadedAsync();
        }
        else if (_webView != null)
        {
            _idleSuspendTimer.Stop();
            _idleSuspendTimer.Start();
        }
    }

    private async Task SuspendRuntimeAsync()
    {
        if (_disposed || _isSuspended || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763)) return;
        if (_webView?.CoreWebView2 == null) return;
        try
        {
            // Official WebView2 low-memory suspend (0% CPU, trims working set, zero WPF HwndHost teardown risk)
            _webView.Visibility = Visibility.Hidden;
            await _webView.CoreWebView2.TrySuspendAsync();
            _isSuspended = true;
        }
        catch { }
    }

    public void PostStateJson(string json)
    {
        _pendingStateJson = json;
        if (_ready && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763) && _webView?.CoreWebView2 != null)
        {
            try { _webView.CoreWebView2.PostWebMessageAsJson(json); } catch { }
        }
    }

    public Task EnsureLoadedAsync()
    {
        if (_disposed || _failedPermanently) return Task.CompletedTask;
        if (_initTask != null && !_initTask.IsFaulted && _webView != null)
            return _initTask;
        _initTask = InitializeInternalAsync();
        return _initTask;
    }

    private async Task InitializeInternalAsync()
    {
        if (_disposed || _failedPermanently) return;

        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
        {
            TriggerFallback();
            return;
        }

        // Fast-check WebView2 Runtime availability before creating control
        try
        {
            string ver = CoreWebView2Environment.GetAvailableBrowserVersionString();
            if (string.IsNullOrWhiteSpace(ver))
            {
                TriggerFallback();
                return;
            }
        }
        catch
        {
            TriggerFallback();
            return;
        }

        var wv = new WebView2
        {
            DefaultBackgroundColor = _bgColor,
            AllowExternalDrop = true
        };
        _webView = wv;
        _ready = false;
        Content = wv;

        try
        {
            string cacheDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FlowZip", "WebView2Shared");
            Directory.CreateDirectory(cacheDir);

            var env = await CoreWebView2Environment.CreateAsync(
                null,
                cacheDir,
                new CoreWebView2EnvironmentOptions("--disk-cache-size=16777216"));

            if (_disposed || _webView != wv) return;

            var opts = env.CreateCoreWebView2ControllerOptions();
            opts.IsInPrivateModeEnabled = true;
            await wv.EnsureCoreWebView2Async(env, opts);

            if (_disposed || _webView != wv || wv.CoreWebView2 == null) return;

            try { wv.ZoomFactor = _zoomFactor; } catch { }
            var core = wv.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.IsBuiltInErrorPageEnabled = false;

            core.NavigationStarting += (_, e) =>
            {
                if (e.Uri.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
                {
                    e.Cancel = true;
                    try
                    {
                        string localPath = new Uri(e.Uri).LocalPath;
                        if (File.Exists(localPath) || Directory.Exists(localPath))
                            FileDropped?.Invoke(localPath);
                    }
                    catch { }
                }
            };

            core.AddWebResourceRequestedFilter(ConsoleOrigin + "*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, e) =>
            {
                if (e.Request.Uri.StartsWith(ConsoleOrigin, StringComparison.OrdinalIgnoreCase))
                {
                    var stream = LoadEmbeddedConsoleHtml();
                    if (stream != null)
                    {
                        e.Response = env.CreateWebResourceResponse(
                            stream, 200, "OK",
                            "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
                    }
                }
            };

            core.WebMessageReceived += (_, e) =>
            {
                try
                {
                    using var doc = JsonDocument.Parse(e.WebMessageAsJson);
                    var root = doc.RootElement;
                    if (!root.TryGetProperty("action", out var actProp)) return;
                    string action = actProp.GetString() ?? string.Empty;
                    if (action == "__ready")
                    {
                        _ready = true;
                        if (!string.IsNullOrEmpty(_pendingStateJson))
                            core.PostWebMessageAsJson(_pendingStateJson);
                        ConsoleReady?.Invoke();
                        return;
                    }
                    ActionReceived?.Invoke(action, root.Clone());
                }
                catch { }
            };

            core.ProcessFailed += (_, _) =>
            {
                Dispatcher.Invoke(() =>
                {
                    ReleaseRuntime();
                    TriggerFallback();
                });
            };

            core.Navigate(ConsoleOrigin);
        }
        catch
        {
            ReleaseRuntime();
            TriggerFallback();
        }
    }

    private static Stream? LoadEmbeddedConsoleHtml()
    {
        var asm = Assembly.GetExecutingAssembly();
        string? resName = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(".Assets.WebConsole.ConsoleView.html", StringComparison.OrdinalIgnoreCase));
        return resName != null ? asm.GetManifestResourceStream(resName) : null;
    }

    private void TriggerFallback()
    {
        _failedPermanently = true;
        FallbackRequested?.Invoke();
    }

    public void ReleaseRuntime()
    {
        _idleSuspendTimer.Stop();
        _ready = false;
        _isSuspended = false;
        _initTask = null;
        if (_webView != null)
        {
            try { Content = null; } catch { }
            try { _webView.Dispose(); } catch { }
            _webView = null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleaseRuntime();
    }
}
