using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace XiaoQiangPet.Services;

internal sealed class WebView2PageReader : IDisposable
{
    private readonly string _profileDirectory = Path.Combine(
        Path.GetTempPath(),
        "XiaoQiangPet",
        "webview-profile-" + Guid.NewGuid().ToString("N"));
    private Window? _hostWindow;
    private WebView2? _webView;
    private bool _unavailable;
    private bool _disposed;

    public async Task<string?> TryRenderAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (_disposed || _unavailable || Application.Current is null) return null;
        if (!Application.Current.Dispatcher.CheckAccess())
        {
            var operation = Application.Current.Dispatcher.InvokeAsync(
                () => TryRenderOnUiThreadAsync(uri, cancellationToken));
            return await (await operation.Task);
        }
        return await TryRenderOnUiThreadAsync(uri, cancellationToken);
    }

    private async Task<string?> TryRenderOnUiThreadAsync(Uri uri, CancellationToken cancellationToken)
    {
        try
        {
            await EnsureInitializedAsync();
            if (_webView?.CoreWebView2 is null) return null;

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(25));
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            void NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs args) =>
                completion.TrySetResult(args.IsSuccess);
            void NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs args)
            {
                if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out var target) ||
                    !string.Equals(target.Host, uri.Host, StringComparison.OrdinalIgnoreCase))
                {
                    args.Cancel = true;
                }
            }

            _webView.NavigationCompleted += NavigationCompleted;
            _webView.NavigationStarting += NavigationStarting;
            using var registration = timeout.Token.Register(() =>
            {
                try { _webView.CoreWebView2.Stop(); }
                catch { }
                completion.TrySetCanceled(timeout.Token);
            });
            try
            {
                _webView.Source = uri;
                if (!await completion.Task) return null;
                await Task.Delay(900, timeout.Token);
                var json = await _webView.CoreWebView2.ExecuteScriptAsync("document.documentElement.outerHTML");
                return JsonSerializer.Deserialize<string>(json);
            }
            finally
            {
                _webView.NavigationCompleted -= NavigationCompleted;
                _webView.NavigationStarting -= NavigationStarting;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch
        {
            _unavailable = true;
            return null;
        }
    }

    private async Task EnsureInitializedAsync()
    {
        if (_webView?.CoreWebView2 is not null) return;
        Directory.CreateDirectory(_profileDirectory);
        _webView = new WebView2();
        _hostWindow = new Window
        {
            Width = 2,
            Height = 2,
            Left = -32_000,
            Top = -32_000,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            Content = _webView
        };
        _hostWindow.Show();

        var environment = await CoreWebView2Environment.CreateAsync(null, _profileDirectory);
        await _webView.EnsureCoreWebView2Async(environment);
        _webView.CoreWebView2.Settings.AreDevToolsEnabled = false;
        _webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
        _webView.CoreWebView2.Settings.AreBrowserAcceleratorKeysEnabled = false;
        _webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
        _webView.CoreWebView2.Settings.IsWebMessageEnabled = false;
        _webView.CoreWebView2.NewWindowRequested += (_, args) => args.Handled = true;
        _webView.CoreWebView2.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
        _webView.CoreWebView2.DownloadStarting += (_, args) => args.Cancel = true;
        _webView.CoreWebView2.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        _webView.CoreWebView2.WebResourceRequested += (_, args) =>
        {
            if (!Uri.TryCreate(args.Request.Uri, UriKind.Absolute, out var resource) || !IsBlockedResource(resource)) return;
            args.Response = _webView.CoreWebView2.Environment.CreateWebResourceResponse(
                Stream.Null,
                403,
                "Blocked",
                "Content-Type: text/plain");
        };
    }

    private static bool IsBlockedResource(Uri uri)
    {
        if (uri.IsLoopback || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
            return true;
        if (!IPAddress.TryParse(uri.Host, out var address)) return false;
        if (IPAddress.IsLoopback(address) || address.IsIPv6LinkLocal || address.IsIPv6SiteLocal) return true;
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var bytes = address.GetAddressBytes();
            return (bytes[0] & 0xFE) == 0xFC;
        }
        var octets = address.GetAddressBytes();
        return octets[0] is 0 or 10 or 127 or >= 224 ||
               octets[0] == 169 && octets[1] == 254 ||
               octets[0] == 172 && octets[1] is >= 16 and <= 31 ||
               octets[0] == 192 && octets[1] == 168 ||
               octets[0] == 100 && octets[1] is >= 64 and <= 127;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        void DisposeOnUiThread()
        {
            try { _webView?.Dispose(); }
            catch { }
            try { _hostWindow?.Close(); }
            catch { }
            _webView = null;
            _hostWindow = null;
        }

        if (Application.Current?.Dispatcher is { HasShutdownStarted: false } dispatcher && !dispatcher.CheckAccess())
        {
            dispatcher.Invoke(DisposeOnUiThread);
        }
        else
        {
            DisposeOnUiThread();
        }

        try { Directory.Delete(_profileDirectory, recursive: true); }
        catch { }
    }
}
