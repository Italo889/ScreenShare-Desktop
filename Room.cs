using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ScreenShare;

sealed partial class Room : IAsyncDisposable
{
    const string Host="screenshare-p2p-signaling.screensharep2p.workers.dev";
    static string RandomId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(18));
    readonly string room, peerId=RandomId();
    public static string NewId()=>RandomId();
    public bool Reconnecting {get;set;}
    readonly ClientWebSocket socket=new();
    readonly CancellationTokenSource stop=new();
    readonly HttpClient http=new(new HttpClientHandler {AllowAutoRedirect=false, UseCookies=false});
    readonly string api;
    readonly Uri ws;
    readonly Profile profile;
    readonly bool viewer;
    readonly bool simulcast;
    readonly HashSet<string> viewers=[];
    volatile int count;
    public int Viewers=>count;
    string? sessionId;
    record Track(string kind,string mid,string trackName);
    Track[] tracks=[];
    Task? reader;
    public static string LinkFor(string id)=>"https://screensharep2p.netlify.app/#"+id;
    public string Link=>LinkFor(room);

    static string Device()=>RoomLink.Device(Path.Combine(EngineHost.Root,".local"));
    static readonly string TestDevice=RandomId()+RandomId();
    public Room(Profile profile,string roomId,bool simulcast,bool viewer=false,int testPort=0,string? ticket=null)
    {
        this.profile=profile;this.simulcast=simulcast;
        this.viewer=viewer;
        if(ticket==null ? !RoomCode.Valid(roomId) : !viewer||!ValidTicket(ticket))throw new Notice("Sala inválida.");
        room=roomId;
        var device=testPort==0?Device():TestDevice;
        var route=ticket!=null?"guest":"direct";
        var header=ticket!=null?"X-Viewer-Pass":"X-Room-Id";
        api="https://"+Host+"/api/realtime/"+route;
        ws=new Uri("wss://"+Host+"/ws/"+route);
#if LOCAL_WATCH
        if(viewer && testPort is >1024 and <=65535){
            api=$"http://127.0.0.1:{testPort}/api/realtime/{route}";
            ws=new Uri($"ws://127.0.0.1:{testPort}/ws/{route}");
        }
#endif
        socket.Options.SetRequestHeader("X-Device-Token",device);
        socket.Options.SetRequestHeader(header,ticket??room);
        http.DefaultRequestHeaders.Add(header,ticket??room);
        socket.Options.SetRequestHeader("Origin","https://screensharep2p.netlify.app");
        socket.Options.KeepAliveInterval=TimeSpan.FromSeconds(12);
        socket.Options.KeepAliveTimeout=TimeSpan.FromSeconds(10);
        http.DefaultRequestHeaders.Add("Origin","https://screensharep2p.netlify.app");
        http.DefaultRequestHeaders.Add("X-Device-Token",device);
    }
    async Task Send(object msg,CancellationToken ct) =>
        await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(msg).AsMemory(),WebSocketMessageType.Text,true,ct);
    async Task<JsonElement> Receive(CancellationToken ct)
    {
        var buffer=new byte[viewer?98304:32768]; int n=0;
        while(n<buffer.Length) {
            var result=await socket.ReceiveAsync(buffer.AsMemory(n),ct);
            if(result.MessageType!=WebSocketMessageType.Text) break;
            n+=result.Count;
            if(result.EndOfMessage) return JsonSerializer.Deserialize<JsonElement>(buffer.AsSpan(0,n));
        }
        throw new WebSocketException(WebSocketError.ConnectionClosedPrematurely);
    }
    const string Quota="SFU indisponível ou cota atingida. A versão web oferece P2P.";
    public async Task Connect(CancellationToken ct)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(16000);
        await socket.ConnectAsync(ws,timeout.Token);
        await Send(new {type="join", role="broadcaster",peerId,presetKey=profile.Preset},timeout.Token);
        var joined=await Receive(timeout.Token);
        if(Value(joined,"code")=="not-owner")throw new Notice("Esta sala pertence a outro dispositivo. Clique em Novo link.");
        if(Value(joined,"code")=="rate-limited")throw new Notice("Limite de novas salas atingido. Aguarde um minuto.");
        if(joined.GetProperty("type").GetString()!="joined") throw new Notice("A Cloudflare recusou a entrada na sala.");
        if(joined.GetProperty("transportMode").GetString()!="sfu") throw new Notice(Quota);
        foreach(var id in joined.GetProperty("viewerIds").EnumerateArray()) viewers.Add(id.GetString()!);
        count=viewers.Count;
        reader=Watch();
        var session=await Call("create-session",null,timeout.Token);
        sessionId=session.GetProperty("sessionId").GetString() ?? throw new Notice("Sessão SFU ausente.");
    }
    async Task Watch()
    {
        while(true) {
            var msg=await Receive(stop.Token);
            switch(msg.GetProperty("type").GetString()) {
                case "viewer-joined": viewers.Add(msg.GetProperty("peerId").GetString()!); break;
                case "viewer-left": viewers.Remove(msg.GetProperty("peerId").GetString()!); break;
                case "transport-mode" when msg.GetProperty("mode").GetString()=="p2p": throw new Notice(Quota);
                case "error": throw new Notice("A sinalização da sala falhou. Tente novamente.");
            }
            count=viewers.Count;
        }
    }
    public void Check() { if(reader?.IsCompleted==true) reader.GetAwaiter().GetResult(); }
    async Task<JsonElement> Call(string action,object? payload,CancellationToken ct)
    {
        using var response=await http.PostAsJsonAsync(api,new {action,peerId,sessionId,payload},ct);
        if(!response.IsSuccessStatusCode) throw new Notice($"SFU recusou {action} (HTTP {(int)response.StatusCode}).");
        var result=await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        if(result.TryGetProperty("error",out _) || result.TryGetProperty("errorCode",out _))
            throw new Notice("Erro do SFU em "+action+".");
        return result;
    }
    public async Task<string> Answer(string offer,CancellationToken ct)
    {
        var list=new List<Track>();
        string? kind=null;
        foreach(string line in offer.Split('\n',StringSplitOptions.TrimEntries)) {
            if(line.StartsWith("m=")) kind=line[2..].Split(' ')[0];
            if(line.StartsWith("a=mid:") && kind is "video" or "audio")
                list.Add(new(kind,line[6..],RandomId()));
        }
        if(list.Count!=2 || list.Select(t=>t.kind).Distinct().Count()!=2 ||
           !offer.Contains("H264/90000",StringComparison.OrdinalIgnoreCase)) throw new Notice("Oferta H.264/Opus incompatível.");
        var result=await Call("tracks-new",new {
            sessionDescription=new {type="offer",sdp=offer},
            tracks=list.Select(t=>new {location="local",t.mid,t.trackName})
        },ct);
        var items=result.GetProperty("tracks").EnumerateArray().ToArray();
        tracks=list.Where(t=>items.Any(x=> !x.TryGetProperty("errorCode",out _) &&
            x.TryGetProperty("mid",out var mid) && mid.GetString()==t.mid &&
            (!x.TryGetProperty("trackName",out var name) || name.GetString()==t.trackName))).ToArray();
        if(tracks.Length!=2) throw new Notice("O SFU não confirmou as duas faixas.");
        var description=result.GetProperty("sessionDescription");
        if(description.GetProperty("type").GetString()!="answer" ||
           description.GetProperty("sdp").GetString() is not string answer || !answer.StartsWith("v=0"))
            throw new Notice("Resposta de mídia inválida.");
        if(simulcast && !answer.Contains("a=simulcast:recv",StringComparison.Ordinal))
            throw new Notice("O servidor não aceitou as camadas. Desative a escolha de qualidade e tente de novo.");
        return answer;
    }
    public Task Publish(CancellationToken ct) => Send(new {type="sfu-published",publication=new {
        sessionId,simulcast, source=new {width=profile.Width,height=profile.Height,frameRate=profile.Fps},
        tracks=tracks.Select(t=>new {t.kind,t.trackName})
    }},ct);
    public async ValueTask DisposeAsync()
    {
        using var timeout=new CancellationTokenSource(3000);
        if(tracks.Length>0) {
            try { await Call("tracks-close",new {tracks=tracks.Select(t=>new {t.mid}),force=true},timeout.Token); } catch { }
        }
        if(socket.State==WebSocketState.Open) {
            try {
                using var finish=new CancellationTokenSource(1500);
                if(viewer)await Send(new {type="leave"},finish.Token);
                else if(!Reconnecting)await Send(new {type="end"},finish.Token);
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure,"end",finish.Token);
            } catch { }
        }
        stop.Cancel();
        if(reader!=null) try {await reader;} catch { }
        socket.Dispose(); http.Dispose(); stop.Dispose();
    }
}
