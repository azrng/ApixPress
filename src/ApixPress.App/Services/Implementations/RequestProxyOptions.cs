using System.Net;
using ApixPress.App.Models.DTOs;

namespace ApixPress.App.Services.Implementations;

internal readonly record struct RequestProxyOptions(bool UseProxy, Uri? Address, bool BypassLocal)
{
    internal static RequestProxyOptions System { get; } = new(true, null, false);

    internal static RequestProxyOptions FromSettings(AppShellSettingsDto settings)
    {
        if (TryCreate(settings.RequestProxyMode, settings.RequestProxyAddress, settings.RequestProxyBypassLocal, out var options))
            return options;

        throw new InvalidOperationException("网络代理配置无效，请在通用设置中重新保存。");
    }

    internal static bool TryCreate(string? mode, string? address, bool bypassLocal, out RequestProxyOptions options)
    {
        options = System;
        switch (mode)
        {
            case AppShellSettingsDto.ProxySystem:
                return true;
            case AppShellSettingsDto.ProxyDirect:
                options = new(false, null, false);
                return true;
            case AppShellSettingsDto.ProxyManual when TryParseAddress(address, out var uri):
                options = new(true, uri, bypassLocal);
                return true;
            default:
                return false;
        }
    }

    internal static bool TryParseAddress(string? address, out Uri uri)
    {
        var value = address?.Trim() ?? string.Empty;
        if (!value.Any(char.IsWhiteSpace) && !value.Contains('@') && !value.Contains('\\')
            && !value.Contains('?') && !value.Contains('#')
            && Uri.TryCreate(value, UriKind.Absolute, out var parsed)
            && parsed.Scheme is "http" or "socks5" && parsed.Host.Length > 0
            && parsed.Port is > 0 and <= 65535 && parsed.AbsolutePath == "/")
        {
            uri = parsed;
            return true;
        }

        uri = null!;
        return false;
    }

    internal void ApplyTo(SocketsHttpHandler handler)
    {
        handler.UseProxy = UseProxy;
        if (Address is not null)
            handler.Proxy = new ManualProxy(Address, BypassLocal);
    }

    internal async Task<HttpStatusCode> TestConnectionAsync(Uri destination, bool validateSslCertificate)
    {
        var handler = new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false };
        ApplyTo(handler);
        if (!validateSslCertificate)
            handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;

        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(12) };
        using var response = await client.GetAsync(destination, HttpCompletionOption.ResponseHeadersRead);
        return response.StatusCode;
    }

    private sealed class ManualProxy : IWebProxy
    {
        private readonly Uri _address;
        private readonly bool _bypassLocal;

        internal ManualProxy(Uri address, bool bypassLocal)
        {
            _address = address;
            _bypassLocal = bypassLocal;
        }

        public ICredentials? Credentials { get; set; }

        public Uri GetProxy(Uri destination) => IsBypassed(destination) ? destination : _address;

        public bool IsBypassed(Uri host) =>
            _bypassLocal && (host.IsLoopback || (host.HostNameType == UriHostNameType.Dns && !host.Host.Contains('.')));
    }
}
