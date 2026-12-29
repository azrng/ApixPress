using System.Net;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace EchoDiff;

static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new Desk());
    }
}

sealed record Reply(int Status, int Delay, string Body, bool Paused);
sealed class Desk : Form
{
    readonly WebView2 web = new() { Dock = DockStyle.Fill };
    readonly JsonSerializerOptions json = new(JsonSerializerDefaults.Web);
    readonly SemaphoreSlim slots = new(8);
    readonly List<string> pending = [];
    volatile Reply reply = new(200, 0, """{"ok":true}""", false);
    WebApplication? server;
    string address = "";
    bool ready;
    int counter;
    long characters;
    int generation;

    public Desk()
    {
        Text = "对拍  ·  EchoDiff";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        var area = Screen.PrimaryScreen!.WorkingArea;
        Size = new(Math.Min(area.Width, 1370), Math.Min(area.Height, 900));
        MinimumSize = new(930, 620);
        Controls.Add(web);
        Shown += Open;
        FormClosed += (_, _) => { if (server != null) _ = server.StopAsync(); };
    }

    static string Asset(string name)
    {
        using var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("EchoDiff." + name)!);
        return reader.ReadToEnd();
    }

    async void Open(object? sender, EventArgs args)
    {
        try
        {
            var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EchoDiff", "WebView");
            var environment = await CoreWebView2Environment.CreateAsync(null, data);
            await web.EnsureCoreWebView2Async(environment);
            var core = web.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.NewWindowRequested += (_, e) => e.Handled = true;
            // 只放行首次载入的内嵌页面，禁止捕获内容触发导航。
            bool initial = true;
            core.NavigationStarting += (_, e) =>
            {
                e.Cancel = !initial || !e.Uri.StartsWith("data:text/html;", StringComparison.OrdinalIgnoreCase);
                initial = false;
            };
            core.WebMessageReceived += Receive;
            try { await Listen(5286); }
            catch (IOException) { await Listen(0); }
            if (IsDisposed) return;
            var page = Asset("index.html").Replace("/*样式*/", Asset("style.css")).Replace("/*程序*/", Asset("app.js"));
            core.NavigateToString(page);
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            MessageBox.Show("启动失败，请检查 Edge WebView2 运行时和本机端口。\n" + ex.Message, Text);
            Close();
        }
    }

    async Task Listen(int port)
    {
        var b = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { Args = [] });
        b.Logging.ClearProviders();
        b.WebHost.UseKestrel(o =>
        {
            o.AddServerHeader = false;
            o.Limits.MaxRequestBodySize = 8 * 1024 * 1024;
            o.Limits.MaxConcurrentConnections = 40;
            o.Listen(IPAddress.Loopback, port, lo => lo.Protocols = HttpProtocols.Http1);
        });
        var app = b.Build();
        app.Run(HandleRequest);
        try { await app.StartAsync(); }
        catch { await app.DisposeAsync(); throw; }
        server = app;
        address = app.Urls.Single();
    }

    void Send(object message) => web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(message, json));

    void Receive(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        using var doc = JsonDocument.Parse(args.WebMessageAsJson);
        var m = doc.RootElement;
        switch (m.GetProperty("action").GetString())
        {
            case "ready":
                ready = true;
                Send(new { address, reply, demos = Examples.All() });
                foreach (var s in pending) web.CoreWebView2.PostWebMessageAsJson(s);
                pending.Clear();
                characters = 0;
                break;
            case "clear":
                Interlocked.Increment(ref generation);
                characters = 0;
                pending.Clear();
                Send(new { cleared = true });
                break;
            case "pause":
                reply = reply with { Paused = !reply.Paused };
                Send(new { reply });
                break;
            case "configure":
                var r = m.GetProperty("reply").Deserialize<Reply>(json);
                if (r is { Status: >= 200 and <= 599, Delay: >= 0 and <= 30000, Body.Length: <= 64000 })
                    reply = r with { Paused = reply.Paused };
                Send(new { reply });
                break;
            case "copy":
                try
                {
                    Clipboard.SetText(m.GetProperty("text").GetString()!);
                    Send(new { toast = m.GetProperty("notice").GetString() });
                }
                catch { Send(new { toast = "剪贴板暂时不可用，请重试" }); }
                break;
        }
    }

    async Task HandleRequest(HttpContext ctx)
    {
        if (!await slots.WaitAsync(0)) { ctx.Response.StatusCode = 503; return; }
        try
        {
            var version = Volatile.Read(ref generation);
            var cfg = reply;
            var request = ctx.Request;
            using var buffer = new MemoryStream();
            await request.Body.CopyToAsync(buffer, ctx.RequestAborted);
            var bytes = buffer.ToArray();
            var target = ctx.Features.Get<IHttpRequestFeature>()!.RawTarget!;
            if (!cfg.Paused)
            {
                var record = Inspector.Read(request.Method, target, request.Headers, bytes);
                // 持有名额直到界面接收，以免突发请求堆积在窗口消息队列。
                await InvokeAsync(() =>
                {
                    if (version != generation || IsDisposed) return;
                    var payload = JsonSerializer.Serialize(new { record, id = ++counter }, json);
                    if (ready)
                    {
                        web.CoreWebView2.PostWebMessageAsJson(payload);
                        return;
                    }
                    // 启动阶段暂存，界面就绪后只保留一份记录。
                    pending.Add(payload);
                    characters += payload.Length;
                    while (pending.Count > 100 || (characters > 12000000 && pending.Count > 1))
                    {
                        characters -= pending[0].Length;
                        pending.RemoveAt(0);
                    }
                }, ctx.RequestAborted);
            }
            if (cfg.Delay > 0) await Task.Delay(cfg.Delay, ctx.RequestAborted);
            var res = ctx.Response;
            res.StatusCode = cfg.Status;
            res.Headers.CacheControl = "no-store";
            res.Headers["X-Content-Type-Options"] = "nosniff";
            res.Headers["Content-Security-Policy"] = "default-src 'none'";
            if (cfg.Status is not (204 or 205 or 304) && !HttpMethods.IsHead(request.Method))
            {
                res.ContentType = "application/json; charset=utf-8";
                await res.WriteAsync(cfg.Body, ctx.RequestAborted);
            }
        }
        catch (Microsoft.AspNetCore.Http.BadHttpRequestException ex) when (!ctx.Response.HasStarted)
        {
            ctx.Response.StatusCode = ex.StatusCode;
        }
        finally { slots.Release(); }
    }
}
