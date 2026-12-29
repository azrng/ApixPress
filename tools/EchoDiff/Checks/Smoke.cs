using EchoDiff;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Web.WebView2.Core;
using System.Text;
using System.Text.Json;
using System.Diagnostics;

static class Smoke
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        using var initial = new Form { ShowInTaskbar = false, Opacity = 0 };
        initial.Show();
        initial.Hide();
        var desk = new Desk { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-2500, 0) };
        desk.Shown += async (_, _) =>
        {
            var web = (WebView2)desk.Controls[0];
            var path = Path.Combine(Environment.CurrentDirectory, "artifacts", "echodiff", "smoke");
            Directory.CreateDirectory(path);
            var log = Path.Combine(path, "run.log");
            File.WriteAllText(log,"");
            void Log(string s) => File.AppendAllText(log,s + Environment.NewLine);
            async Task<string> Js(string expr) => await web.CoreWebView2!.ExecuteScriptAsync(expr);
            async Task Check(string expr)
            {
                for(int i=0;i<30;i++)
                {
                    if(await Js(expr)=="true"){Log("通过 "+expr);return;}
                    await Task.Delay(100);
                }
                throw new Exception(expr + " 实际页面 " + await Js("document.body.innerText"));
            }
            async Task Shot(string name)
            {
                await Task.Delay(300);
                using var stream = File.Create(Path.Combine(path,name+".png"));
                await web.CoreWebView2!.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream).WaitAsync(TimeSpan.FromSeconds(3));
            }
            try
            {
                for (int i=0;i<80 && web.CoreWebView2==null;i++) await Task.Delay(100);
                web.CoreWebView2!.NavigationStarting += (_,e)=>Log("导航 "+e.Uri[..Math.Min(42,e.Uri.Length)]+" "+e.Cancel);
                web.CoreWebView2!.NavigationCompleted += (_,e)=>Log("完成 "+e.IsSuccess+" "+e.WebErrorStatus);
                Log("位置 "+await Js("document.URL.slice(0,30)"));
                await Check("document.querySelectorAll('.row.mod').length===3");
                await Check("document.querySelectorAll('.row.minus').length===1");
                var url = JsonSerializer.Deserialize<string>(await Js("document.getElementById('address').innerText"))!.Trim();
                Log("监听 "+url);
                await Shot("Demo");
                desk.Size=new(940,630);
                await Task.Delay(200);
                await Shot("Narrow");
                await Check("document.querySelector('.toolbar').scrollWidth<=document.querySelector('.toolbar').clientWidth");
                desk.Size=new(1280,800);
                using var client = new HttpClient(new HttpClientHandler{UseProxy=false}){BaseAddress=new Uri(url)};
                client.DefaultRequestHeaders.Add("Authorization","Bearer test-DO-NOT-PRINT");
                client.DefaultRequestHeaders.Add("User-Agent","ApixPress");
                async Task Post(string target,string body)
                {
                    using var res=await client.PostAsync(target,new StringContent(body,Encoding.UTF8,"application/json"));
                    res.EnsureSuccessStatusCode();
                }
                await Post("/api/orders?q=1&q=C%2B%2B&token=DO-NOT-PRINT","""{"scope":1,"password":"DO-NOT-PRINT"}""");
                await Check("document.querySelector('#count').innerText==='1'");
                client.DefaultRequestHeaders.UserAgent.Clear();
                client.DefaultRequestHeaders.UserAgent.ParseAdd("curl/8.23");
                await Post("/api/orders?q=1&q=C++&token=DO-NOT-PRINT","""{"scope":"1","password":"DO-NOT-PRINT"}""");
                await Check("document.querySelectorAll('.row.mod').length===2");
                await Shot("Live");
                await Js("$('diffOnly').click()");
                await Check("!document.body.innerText.includes('DO-NOT-PRINT') && document.body.innerText.includes('••••')");
                await Js("$('strict').click()");
                await Check("document.body.innerText.includes('user-agent')");
                await Js("$('strict').click();$('diffOnly').click();$('swap').click()");
                await Check("$('slota').innerText.includes('cURL')");
                await Js("$('swap').click();$('settings').click();$('status').value=429;$('delay').value=80;$('body').value='{}';$('form').requestSubmit()");
                await Check("$('settings').innerText.includes('429')");
                var timer=Stopwatch.StartNew();
                var resp=await client.GetAsync("/slow");
                if((int)resp.StatusCode!=429||await resp.Content.ReadAsStringAsync()!="{}"||timer.ElapsedMilliseconds<75)throw new Exception("延迟");
                await Check("$('count').innerText==='3'");
                await Js("$('pause').click()");
                await Check("$('live').innerText==='已暂停'");
                await client.GetAsync("/paused");
                await Check("$('count').innerText==='3'");
                await Js("$('pause').click();$('settings').click();$('reset').click();$('form').requestSubmit();$('clear').click();$('confirm').click()");
                await Check("$('count').innerText==='0' && $('live').innerText==='监听中'");
                async Task Form(string text,byte last)
                {
                    using var parts=new MultipartFormDataContent();
                    parts.Add(new StringContent("x"),"item");
                    parts.Add(new ByteArrayContent([1,2,last]),"upload","a[1].bin");
                    parts.Add(new StringContent(text),"item");
                    using var res=await client.PostAsync("/api/file",parts);
                    res.EnsureSuccessStatusCode();
                }
                await Form("second",3);
                await Form("second",3);
                await Check("$('count').innerText==='2' && $('verdict').innerText.includes('全部一致')");
                await Form("changed",4);
                await Check("document.querySelectorAll('.row.mod').length===2 && $('table').innerText.includes('文件字节')");
                await Js("$('search').value='none';timeline()");
                await Check("$('timeline').innerText.includes('没有匹配')");
                await Js("$('search').value='';timeline();$('follow').click()");
                await client.GetAsync("/added");
                await Check("$('count').innerText==='4' && $('slotb').innerText.includes('file')");
                await Js("$('follow').click()");
                await Check("$('slotb').innerText.includes('added')");
                await Check("!document.querySelector('body').innerText.includes('DO-NOT-PRINT')");
                // 同一条请求重放 90 次，只有每第十条应有差异。
                await Js("$('clear').click();$('confirm').click()");
                await Check("$('count').innerText==='0'");
                await client.GetAsync("/batch?item=0");
                for(int i=1;i<=90;i++)
                {
                    using var item = await client.GetAsync("/batch?item="+(i%10==0 ? "1" : "0"));
                    item.EnsureSuccessStatusCode();
                }
                await Check("$('count').innerText==='91'");
                await Js("$('batch').click()");
                await Check("$('content').innerText.includes('81 条一致，9 条有差异')");
                await Js("$('batchList').firstElementChild.click()");
                await Check("!$('follow').checked && $('table').innerText.includes('item')");
                for(int i=0;i<15;i++)await client.GetAsync("/more");
                await Check("$('count').innerText==='100' && $('slota').innerText.includes('batch') && $('slotb').innerText.includes('batch')");
                using var tooBig = await client.PostAsync("/oversize",new ByteArrayContent(new byte[8388609]));
                if((int)tooBig.StatusCode!=413)throw new Exception("大请求限制 " + tooBig.StatusCode);
                Log("PASS");
            }
            catch(Exception ex){Log(ex.ToString());Environment.ExitCode=1;}
            finally{desk.Close();}
        };
        Application.Run(desk);
    }
}
