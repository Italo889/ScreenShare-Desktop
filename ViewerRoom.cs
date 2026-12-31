using System.Collections.Concurrent;
using System.IO;
using System.Net.WebSockets;
using System.Text.Json;

namespace ScreenShare;

sealed partial class Room
{
    // The window owns this session. Native callbacks only enqueue outbound ICE.
    internal nint Player {get;private set;}
    internal bool ForceCpu {get;init;}
    internal int Quality {get;set;}
    internal bool HasLayers {get;private set;}
    internal bool Paused {get;private set;}
    internal bool Direct {get;private set;}
    internal double Volume {get;set;}=0.8;
    internal Action<string>? Message {get;set;}
    string? broadcaster,publicationId;
    Track? videoTrack;
    int applied;
    bool answered;
    readonly ConcurrentQueue<object> localIce=new();
    readonly List<JsonElement> remoteIce=[];
    Transport.Candidate? sendIce;

    static object Selection(int quality)=>new {
        preferredRid=quality switch {2=>"b",3=>"c",_=>"a"},
        priorityOrdering=quality==0?"asciibetical":"none",ridNotAvailable="asciibetical"
    };
    static string? Value(JsonElement msg,string key)=>
        msg.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString():null;

    async Task StartPlayer(CancellationToken ct)
    {
        if(Player!=0)return;
        if(Direct)sendIce=(mid,index,sdp)=>localIce.Enqueue(new {sdpMid=mid,sdpMLineIndex=index,candidate=sdp});
        Player=await Task.Run(()=>{
            Transport.Load(viewer:true);
            return Transport.ViewOpen(Engine.Bin,sendIce,Direct&&ws.Scheme=="wss"?1:0,ForceCpu?1:0);
        },ct);
        if(Player==0)throw new Notice("Não foi possível abrir o receptor. Verifique a saída de áudio e os arquivos do app.");
        Transport.ViewVolume(Player,Paused?0:Volume);
        ct.ThrowIfCancellationRequested();
    }
    async Task ReleasePlayer()
    {
        var p=Player;Player=0;answered=false;HasLayers=false;
        if(p!=0)await Task.Run(()=>Transport.ViewClose(p));
        GC.KeepAlive(sendIce);sendIce=null;
        localIce.Clear();remoteIce.Clear();
        if(tracks.Length!=0){
            using var deadline=new CancellationTokenSource(2000);
            try{await Call("tracks-close",new {tracks=tracks.Select(t=>new {t.mid}),force=true},deadline.Token);}
            catch(Exception){ /* The server also removes subscriptions on leave. */ }
        }
        tracks=[];sessionId=null;publicationId=null;videoTrack=null;
    }
    async Task Respond(JsonElement offer,CancellationToken ct)
    {
        if(Value(offer,"type")!="offer"||Value(offer,"sdp") is not string sdp||
            sdp.Length>65536||!sdp.StartsWith("v=0")||sdp.Contains('\0'))throw new Notice("Oferta de vídeo inválida.");
        await StartPlayer(ct);
        var answer=await Task.Run(()=>Transport.Respond(Player,sdp),ct);
        ct.ThrowIfCancellationRequested();
        var description=new {type="answer",sdp=answer};
        if(Direct){
            await Send(new {type="answer",target=broadcaster,payload=description},ct);
            answered=true;
            foreach(var ice in remoteIce)AddIce(ice);
            remoteIce.Clear();
        }else await Call("renegotiate",new {sessionDescription=description},ct);
    }
    void AddIce(JsonElement data)
    {
        if(!answered){if(remoteIce.Count<128)remoteIce.Add(data);return;}
        if(Value(data,"candidate") is not {Length:>0 and <=4096} line)return;
        var index=data.TryGetProperty("sdpMLineIndex",out var idx)&&idx.ValueKind==JsonValueKind.Number?idx.GetInt32():0;
        Transport.ViewCandidate(Player,Value(data,"sdpMid")??"",index,line);
    }
    async Task Subscribe(JsonElement info,CancellationToken ct)
    {
        if(Direct||info.ValueKind!=JsonValueKind.Object)return;
        var id=Value(info,"sessionId")??throw new Notice("Publicação sem sessão de vídeo.");
        if(id==publicationId&&Player!=0)return;
        await ReleasePlayer();
        Message?.Invoke("Conectando ao vídeo…");
        publicationId=id;
        var layers=info.TryGetProperty("simulcast",out var flag)&&flag.ValueKind==JsonValueKind.True;
        var source=info.GetProperty("tracks").EnumerateArray().ToArray();
        if(source.Length is <1 or >2||!source.Any(t=>Value(t,"kind")=="video"))throw new Notice("Sala sem vídeo.");
        applied=Quality;
        var requested=source.Select(t=>{
            var name=t.GetProperty("trackName").GetString();
            return layers&&Value(t,"kind")=="video"
                ?(object)new {location="remote",sessionId=id,trackName=name,simulcast=Selection(applied)}
                :new {location="remote",sessionId=id,trackName=name};
        }).ToArray();
        var session=await Call("create-session",null,ct);
        sessionId=Value(session,"sessionId")??throw new Notice("Sessão de recepção indisponível.");
        var response=await Call("tracks-new",new {tracks=requested},ct);
        var received=response.GetProperty("tracks").EnumerateArray().ToArray();
        var subscribed=new List<Track>();
        for(int i=0;i<received.Length&&i<source.Length;i++){
            var item=received[i];
            if(item.TryGetProperty("errorCode",out _)||Value(item,"mid") is not string mid)continue;
            var name=Value(item,"trackName")??Value(source[i],"trackName");
            var kind=source.Where(t=>Value(t,"trackName")==name).Select(t=>Value(t,"kind")).FirstOrDefault();
            if(name!=null&&kind!=null)subscribed.Add(new(kind,mid,name));
        }
        tracks=subscribed.ToArray();
        videoTrack=tracks.FirstOrDefault(t=>t.kind=="video")??throw new IOException("Video unavailable");
        await Respond(response.GetProperty("sessionDescription"),ct);
        HasLayers=layers;
    }
    async Task Adjust(CancellationToken ct)
    {
        if(!HasLayers||videoTrack==null||applied==Quality)return;
        int next=Quality;
        var result=await Call("tracks-update",new {tracks=new[]{
            new {location="remote",sessionId=publicationId,videoTrack.mid,videoTrack.trackName,simulcast=Selection(next)}
        }},ct);
        if(result.TryGetProperty("tracks",out var list)&&list.EnumerateArray().Any(t=>t.TryGetProperty("errorCode",out _)))
            throw new Notice("Não foi possível trocar a qualidade.");
        if(result.TryGetProperty("requiresImmediateRenegotiation",out var renegotiate)&&renegotiate.ValueKind==JsonValueKind.True)
            await Respond(result.GetProperty("sessionDescription"),ct);
        applied=next;
    }
    async Task Handle(JsonElement msg,CancellationToken ct)
    {
        switch(Value(msg,"type")){
            case "pending-approval":
                await ReleasePlayer();
                var reference=Value(msg,"requestId");
                Message?.Invoke("Aguardando aprovação · "+(reference is {Length:32}?reference[..4].ToUpperInvariant():""));break;
            case "waiting":Message?.Invoke("Aguardando o transmissor…");break;
            case "broadcaster-away":
                await ReleasePlayer();Message?.Invoke("Aguardando o transmissor voltar…");break;
            case "joined":case "broadcaster-returned":
                broadcaster=Value(msg,"broadcasterId");
                Direct=Value(msg,"transportMode")=="p2p";
                Paused=Value(msg,"broadcastState") is "paused" or "source-ended";
                Message?.Invoke(Paused?"Transmissão pausada":"Aguardando o vídeo…");
                if(msg.TryGetProperty("publication",out var publication))await Subscribe(publication,ct);
                break;
            case "broadcast-state":
                Paused=Value(msg,"state")!="live";
                if(Paused){
                    if(!Direct)await ReleasePlayer();
                    else if(Player!=0)Transport.ViewVolume(Player,0);
                    Message?.Invoke("Transmissão pausada");
                }
                else {
                    if(Player!=0)Transport.ViewVolume(Player,Volume);
                    Message?.Invoke("Retomando o vídeo…");
                }
                break;
            case "transport-mode":
                await ReleasePlayer();Direct=Value(msg,"mode")=="p2p";Message?.Invoke("Reconectando ao vídeo…");break;
            case "sfu-published":
                Paused=false;await Subscribe(msg.GetProperty("publication"),ct);break;
            case "offer" when Direct&&Value(msg,"from")==broadcaster:
                await Respond(msg.GetProperty("payload"),ct);break;
            case "ice" when Direct&&Value(msg,"from")==broadcaster:
                AddIce(msg.GetProperty("payload"));break;
            case "broadcaster-left":throw new Notice("A transmissão foi encerrada.");
            case "removed":throw new Notice("O transmissor removeu você da sala.");
            case "error":throw new Notice(Value(msg,"code") switch{
                "viewer-already-active"=>"Este dispositivo já está assistindo a outra sala.",
                "admission-denied"=>"Pedido recusado ou expirado. Peça autorização ao transmissor.",
                "room-full"=>"A sala está cheia.",
                "room-not-found"=>"Sala não encontrada. Confira o link.",
                _=>"Não foi possível entrar. Confira o link e tente novamente."
            });
        }
    }

    internal string DisplayName {get;init;}="";
    internal async Task WatchVideo(CancellationToken ct)
    {
        if(!viewer)throw new InvalidOperationException();
        try{
            using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct)){
                deadline.CancelAfter(15000);
                await socket.ConnectAsync(ws,deadline.Token);
                await Send(new {type="join",role="viewer",peerId,displayName=DisplayName},deadline.Token);
            }
            var pending=Receive(stop.Token);
            reader=pending;
            int seen=0;
            long last=Environment.TickCount64;
            while(true){
                ct.ThrowIfCancellationRequested();
                await Task.WhenAny(pending,Task.Delay(100,ct));
                ct.ThrowIfCancellationRequested();
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(20000);
                if(pending.IsCompleted){
                    await Handle(await pending,timeout.Token);
                    pending=Receive(stop.Token);reader=pending;
                }
                while(Direct&&localIce.TryDequeue(out var payload))
                    await Send(new {type="ice",target=broadcaster,payload},timeout.Token);
                await Adjust(timeout.Token);
                if(Player==0||Paused){last=Environment.TickCount64;seen=0;continue;}
                var status=Transport.ViewStats(Player,out var count,out _);
                if(count!=seen){seen=count;last=Environment.TickCount64;}
                if(status==-1||Environment.TickCount64-last>20000)throw new IOException("No video");
            }
        }finally{await ReleasePlayer();}
    }
}
