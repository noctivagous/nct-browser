using System.Net;
using System.Net.Sockets;
using System.Text;
using Nct.Browser.Core;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Rendering;

var mode = args.Length == 0 ? "fetch" : args[0];
Console.WriteLine($"probe start mode={mode} JSC={Nct.Browser.Core.JavaScript.JavaScriptCoreEngine.IsAvailable} Lexbor={LexborHtmlParser.IsAvailable}");
using var server = new ProbeServer(mode);
var fetcher = new PageFetcher();
using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher), fetcher, new PageCapabilities([PageCapability.Network]));
var origin = $"http://127.0.0.1:{server.Port}";
await view.NavigateAsync(new Uri(origin + "/scope/start")).WaitAsync(TimeSpan.FromSeconds(20));
Console.WriteLine("initial loaded " + view.Evaluate("document.title"));
view.Evaluate("window.__probe='pending'; navigator.serviceWorker.register('/scope/sw.js',{scope:'/scope/'}).then(r=>window.__probe='registered',e=>window.__probe='error:'+e.name+':'+e.message);");
string? state = null;
for (var i=0; i<400; i++) { view.PumpScriptTasks(); state=view.Evaluate("window.__probe") as string; if(state != "pending") break; await Task.Delay(25); }
Console.WriteLine("registration " + state);
if (state != "registered") return 2;
if (mode == "subresource" || mode == "direct-subresource") {
    view.Evaluate("window.__fetch='pending'; fetch('/scope/nav').then(r=>r.text()).then(t=>window.__fetch=t,e=>window.__fetch='error:'+e.name);");
    string? result=null;
    for(var i=0;i<800;i++){view.PumpScriptTasks(); result=view.Evaluate("window.__fetch") as string; if(result != "pending") break; await Task.Delay(25);}
    Console.WriteLine("subresource " + result);
    return result is not null && result.Contains(mode == "direct-subresource" ? "network-nav" : "from-network") ? 0 : 3;
}
Console.WriteLine("begin navigation");
await view.NavigateAsync(new Uri(origin + "/scope/nav")).WaitAsync(TimeSpan.FromSeconds(30));
Console.WriteLine("navigation returned title=" + view.Evaluate("document.title"));
if (mode == "repeat") {
    Console.WriteLine("begin second navigation");
    try { await view.NavigateAsync(new Uri(origin + "/scope/nav?round=2")).WaitAsync(TimeSpan.FromSeconds(30)); } catch(Exception ex) { Console.WriteLine("SECOND FAILURE " + ex); return 5; }
    Console.WriteLine("second navigation returned title=" + view.Evaluate("document.title"));
}
return (view.Evaluate("document.title") as string) == (mode == "synthetic" ? "synthetic" : mode == "direct" ? "network-nav" : "from-network") ? 0 : 4;

sealed class ProbeServer : IDisposable {
    readonly TcpListener listener = new(IPAddress.Loopback,0);
    readonly CancellationTokenSource stop = new();
    readonly string mode;
    public int Port {get;}
    public ProbeServer(string mode) { this.mode=mode; listener.Start(); Port=((IPEndPoint)listener.LocalEndpoint).Port; _=Loop(); }
    async Task Loop() { while(!stop.IsCancellationRequested) { TcpClient c; try {c=await listener.AcceptTcpClientAsync(stop.Token);} catch {return;} _=Serve(c); } }
    async Task Serve(TcpClient client) { using(client) try {
        var stream=client.GetStream(); using var reader=new StreamReader(stream, Encoding.ASCII, false, 4096, true);
        var line=await reader.ReadLineAsync(); if(line is null) return; var path=line.Split(' ')[1].Split('?')[0];
        while(!string.IsNullOrEmpty(await reader.ReadLineAsync())) {}
        Console.WriteLine("http " + path);
        string script = mode=="synthetic" ? "onfetch=e=>{if(e.request.url.indexOf('/scope/nav')>=0)e.respondWith(new Response('<title>synthetic</title>',{headers:{'content-type':'text/html'}}));};" : (mode=="direct" || mode=="direct-subresource") ? "onfetch=e=>{if(e.request.url.indexOf('/scope/nav')>=0)e.respondWith(fetch(e.request));};" : mode=="cache" ? "onfetch=e=>{if(e.request.url.indexOf('/scope/nav')>=0)e.respondWith(caches.match(e.request).then(r=>r||fetch('/upstream').then(x=>x.text()).then(t=>new Response('<title>'+t+'</title>',{headers:{'content-type':'text/html'}}))));};" : "onfetch=e=>{if(e.request.url.indexOf('/scope/nav')>=0)e.respondWith(fetch('/upstream').then(r=>r.text()).then(t=>new Response('<title>'+t+'</title>',{headers:{'content-type':'text/html'}})));};";
        if (path == "/upstream" && mode == "delay") await Task.Delay(500);
        var body=path switch { "/scope/sw.js"=>script, "/upstream"=>"from-network", "/scope/nav"=>"<title>network-nav</title>", _=>"<title>initial</title>" };
        var type=path.EndsWith(".js") ? "text/javascript" : "text/html"; var bytes=Encoding.UTF8.GetBytes(body);
        var head=Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: {type}\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(head); await stream.WriteAsync(bytes);
    } catch(Exception ex) { Console.WriteLine("server error " + ex.GetType().Name+": "+ex.Message); } }
    public void Dispose(){ stop.Cancel(); listener.Stop(); stop.Dispose(); }
}
