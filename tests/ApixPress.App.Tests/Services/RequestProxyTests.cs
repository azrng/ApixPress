using System.Net;
using System.Net.Sockets;
using System.Text;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Implementations;
using ApixPress.App.Tests.ViewModels;
using ApixPress.App.ViewModels;
using Microsoft.Extensions.Configuration;

namespace ApixPress.App.Tests.Services;

[CollectionDefinition("默认网络代理", DisableParallelization = true)]
public sealed class DefaultProxyCollection { }

[Collection("默认网络代理")]
public sealed class RequestProxyTests
{
    [Fact]
    public async Task UpdateCheck_ShouldBypassDefaultProxy()
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection().Build();
        configuration["Update:VersionManifestUrl"] = $"http://{server.LocalEndpoint}/versions.json";
        var original = HttpClient.DefaultProxy;
        try
        {
            // 用未监听的本地端口模拟用户已关闭的代理。
            using var proxy = new Socket(SocketType.Stream, ProtocolType.Tcp);
            proxy.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            HttpClient.DefaultProxy = new WebProxy($"http://{proxy.LocalEndPoint}");
            var request = RespondAsync(server, 200, """{"Version":"2.0.0","Url":"https://example.org/app.zip"}""", timeout.Token);
            var result = await new ApplicationUpdateService(configuration).CheckForUpdatesAsync("1.0.0", timeout.Token);
            Assert.True(result.IsSuccess, result.Message);
            Assert.Equal("GET /versions.json HTTP/1.1", await request);
        }
        finally
        {
            HttpClient.DefaultProxy = original;
        }
    }

    private const string Document = """{"openapi":"3.0.3","info":{"title":"代理测试","version":"1"},"paths":{}}""";

    [Theory]
    [InlineData("http://127.0.0.1:7890", true)]
    [InlineData("socks5://[::1]:1080", true)]
    [InlineData("socks5://localhost", false)]
    [InlineData("https://localhost:7890", false)]
    [InlineData("http://user:secret@localhost:7890", false)]
    [InlineData("http://localhost:7890/somewhere", false)]
    public void ManualModeValidatesAddress(string address, bool expected)
    {
        Assert.Equal(expected, RequestProxyOptions.TryCreate(AppShellSettingsDto.ProxyManual, address, true, out _));
    }

    [Fact]
    public async Task DebugRequestAndOpenApiImportUseSavedProxyAndRespectModeChanges()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var settingsPath = Path.Combine(Path.GetTempPath(), $"apix-proxy-{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(settingsPath, """{"BackgroundImageFileName":"preset:doubao"}""", cancellation.Token);
            var settings = new AppShellSettingsService(settingsPath);
            var legacy = await settings.LoadAsync(cancellation.Token);
            Assert.Equal(AppShellSettingsDto.ProxySystem, legacy.Data?.RequestProxyMode);
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var target = new Uri($"http://127.0.0.1:{port}/openapi.json");
            var viewModel = new RequestProxySettingsViewModel(settings)
            {
                SelectedMode = new RequestProxyModeOption(AppShellSettingsDto.ProxyManual, "手动代理"),
                Address = $"http://127.0.0.1:{port}",
                BypassLocal = false,
                TestUrl = target.AbsoluteUri
            };

            await viewModel.SaveCommand.ExecuteAsync(null);
            var reloadedSettings = new AppShellSettingsService(settingsPath);
            var saved = await reloadedSettings.LoadAsync(cancellation.Token);
            Assert.Equal(AppShellSettingsDto.ProxyManual, saved.Data?.RequestProxyMode);
            Assert.Equal("preset:doubao", saved.Data?.BackgroundImageFileName);
            Assert.False(saved.Data?.RequestProxyBypassLocal);

            var proxyRequest = RespondAsync(listener, 200, Document, cancellation.Token);
            await viewModel.TestConnectionCommand.ExecuteAsync(null);
            Assert.Contains("HTTP 200", viewModel.ConnectionStatus);
            Assert.Equal($"GET {target} HTTP/1.1", await proxyRequest);

            var service = new RequestExecutionService(new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
                reloadedSettings, serializer: null!);
            var request = new RequestSnapshotDto { Url = target.AbsoluteUri, Method = "GET" };
            var environment = new ProjectEnvironmentDto { Id = "proxy-test" };
            proxyRequest = RespondAsync(listener, 200, Document, cancellation.Token);
            var result = await service.SendAsync(request, environment, cancellation.Token);
            Assert.True(result.IsSuccess, result.Message);
            Assert.Equal($"GET {target} HTTP/1.1", await proxyRequest);

            var importer = new OpenApiImportSourceReader(reloadedSettings);
            proxyRequest = RespondAsync(listener, 200, Document, cancellation.Token);
            Assert.Equal(Document, await importer.ReadFromUrlAsync(target, cancellation.Token));
            Assert.Equal($"GET {target} HTTP/1.1", await proxyRequest);

            await reloadedSettings.UpdateAsync(current => current with { RequestProxyBypassLocal = true }, cancellation.Token);
            var directRequest = RespondAsync(listener, 200, Document, cancellation.Token);
            result = await service.SendAsync(request, environment, cancellation.Token);
            Assert.True(result.IsSuccess, result.Message);
            Assert.Equal("GET /openapi.json HTTP/1.1", await directRequest);

            await reloadedSettings.UpdateAsync(current => current with { RequestProxyMode = AppShellSettingsDto.ProxyDirect },
                cancellation.Token);
            directRequest = RespondAsync(listener, 200, Document, cancellation.Token);
            Assert.Equal(Document, await importer.ReadFromUrlAsync(target, cancellation.Token));
            Assert.Equal("GET /openapi.json HTTP/1.1", await directRequest);
        }
        finally
        {
            listener.Stop();
            File.Delete(settingsPath);
        }
    }

    [Fact]
    public async Task Socks5ProxyReceivesHostNameAndForwardsConnectionTest()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            Assert.True(RequestProxyOptions.TryCreate(AppShellSettingsDto.ProxyManual, $"socks5://127.0.0.1:{port}",
                false, out var options));
            var server = RespondAsync(listener, 401, string.Empty, cancellation.Token, socks5: true);
            var status = await options.TestConnectionAsync(new Uri("http://apix-proxy-test.invalid/ping"), true);
            Assert.Equal(HttpStatusCode.Unauthorized, status);
            Assert.Equal("GET /ping HTTP/1.1", await server);
        }
        finally
        {
            listener.Stop();
        }
    }

    private static async Task<string?> RespondAsync(TcpListener listener, int status, string body,
        CancellationToken cancellationToken, bool socks5 = false)
    {
        using var client = await listener.AcceptTcpClientAsync(cancellationToken);
        using var stream = client.GetStream();
        if (socks5)
        {
            var greeting = new byte[2];
            await stream.ReadExactlyAsync(greeting, cancellationToken);
            Assert.Equal(5, greeting[0]);
            var methods = new byte[greeting[1]];
            await stream.ReadExactlyAsync(methods, cancellationToken);
            Assert.Contains((byte)0, methods);
            await stream.WriteAsync(new byte[] { 5, 0 }, cancellationToken);

            var connect = new byte[5];
            await stream.ReadExactlyAsync(connect, cancellationToken);
            Assert.Equal(new byte[] { 5, 1, 0, 3 }, connect[..4]);
            var hostAndPort = new byte[connect[4] + 2];
            await stream.ReadExactlyAsync(hostAndPort, cancellationToken);
            Assert.Equal("apix-proxy-test.invalid", Encoding.ASCII.GetString(hostAndPort[..^2]));
            await stream.WriteAsync(new byte[] { 5, 0, 0, 1, 127, 0, 0, 1, 0, 0 }, cancellationToken);
        }

        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        var requestLine = await reader.ReadLineAsync(cancellationToken);
        while (await reader.ReadLineAsync(cancellationToken) is { Length: > 0 }) { }
        var response = $"HTTP/1.1 {status} Test\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nContent-Type: application/json; charset=utf-8\r\nConnection: close\r\n\r\n{body}";
        await stream.WriteAsync(Encoding.UTF8.GetBytes(response), cancellationToken);
        return requestLine;
    }
}
