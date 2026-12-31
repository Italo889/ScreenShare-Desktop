using System.Diagnostics;
using System.IO;
using System.Net.WebSockets;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace ScreenShare;
record Request(int Mode,Target? Target,bool Audio,bool Test,string RoomId,bool Multi=false,int Backend=0,bool Compatibility=false,bool Approval=false,bool DirectLayers=false,bool Detail=false,bool AllowDirect=false);
record Decision(string Id,bool Allow);
sealed class LayerFallback:Exception {}
record Status(string Text,string Detail="",string? Link=null,bool Done=false,bool Error=false,bool Retry=false,double? Fps=null,double? Mbps=null,bool Started=false,string? Encoder=null,int? VideoHeight=null,int? Viewers=null,double? Remaining=null,string? AdmissionId=null,string? Guest=null,VideoMetrics? Metrics=null,bool Direct=false);
static class Program
{
    // Accurate wakeups for libwebrtc's packet pacer during direct simulcast.
    // Older Windows builds would change the system-wide timer resolution.
    sealed class PacerTimer : IDisposable {
        [System.Runtime.InteropServices.DllImport("winmm.dll")]
        static extern uint timeBeginPeriod(uint ms);
        [System.Runtime.InteropServices.DllImport("winmm.dll")]
        static extern uint timeEndPeriod(uint ms);
        readonly bool active;
        public PacerTimer(bool enabled){
            if(enabled&&OperatingSystem.IsWindowsVersionAtLeast(10,0,19041))
                active=timeBeginPeriod(1)==0;
        }
        public void Dispose(){if(active)timeEndPeriod(1);}
    }
    static readonly System.Collections.Concurrent.ConcurrentQueue<Decision> decisions=new();
    internal static void Report(Status value){
        Console.WriteLine("EVENT "+JsonSerializer.Serialize(value));Console.Out.Flush();
    }
    [STAThread]
    public static int Main(string[] args){
        if(args.Length>0&&args[0]=="--apply"){
            int result=Updates.Apply(args);
            if(result is 1 or 3 or 4)UpdateWindow.ApplyError();
            return result;
        }
#if LOCAL_WATCH
        if(args.Length>0&&args[0]=="--watch-test"){
            var testApp=new System.Windows.Application();
            var testWindow=new MainWindow();
            testWindow.ContentRendered+=async (_,_)=>await testWindow.ExerciseViewer(args);
            return testApp.Run(testWindow);
        }
#endif
        if(args.Length==0||args[0] is "--exercise" or "--preview"){
            var app=new System.Windows.Application();
            var window=new MainWindow();
            if(args.Length>0&&args[0]=="--exercise")window.ContentRendered+=async (_,_)=>await window.Exercise();
            else if(args.Length>0)window.ContentRendered+=(_,_)=>{
                window.Snapshot(Path.Combine(AppContext.BaseDirectory,"preview.png"));window.Close();
            };
            else {
                window.EnableDesktopFeatures();
                if(EngineHost.Bundled && !EngineHost.Inside)
                    window.Loaded+=(_,_)=>StartMenuShortcut.Register();
            }
            return app.Run(window);
        }
        if(args[0]=="--check-update")return Updates.CheckCli().GetAwaiter().GetResult();
        Console.OutputEncoding=new UTF8Encoding(false);
        Console.InputEncoding=new UTF8Encoding(false);
        using var stop=new CancellationTokenSource();
        try{
            Request req;
            if(args[0]=="--engine"){
                req=JsonSerializer.Deserialize<Request>(Console.ReadLine()!)!;
                if(req.Target==null)return 2;
                _=Task.Run(()=>{
                    try{
                        while(Console.ReadLine() is string line){
                            var decision=JsonSerializer.Deserialize<Decision>(line);
                            if(decision?.Id is {Length:32} id && id.All(Uri.IsHexDigit))decisions.Enqueue(decision);
                        }
                    }finally{stop.Cancel();}
                });
            }else if(args[0] is "--test-color" or "--test-sfu-color"){
                if(EngineHost.Bundled&&!EngineHost.Inside&&!args.Any(a=>a is "--cpu" or "--compat" or "--amf")&&
                    (!args.Contains("--layers")||args.Contains("--gpu-layers")))
                    return EngineHost.Diagnostic(args).GetAwaiter().GetResult();
                req=new(args.Length>1&&int.TryParse(args[1],out int index)?index:3,null,false,args[0]=="--test-color",Room.NewId(),args.Contains("--layers"),
                    args.Contains("--cpu")?3:args.Contains("--amf")?2:0,args.Contains("--compat"),
                    DirectLayers:args.Contains("--gpu-layers"),Detail:args.Contains("--detail"));
            }else return 2;
            Run(req,stop.Token).GetAwaiter().GetResult();
            return 0;
        }catch(Exception e){
            if(stop.IsCancellationRequested)return 0;
            if(e is LayerFallback){
                Report(new("GPU indisponível nas três camadas","gpu-unavailable",Error:true,Retry:true));
                return 1;
            }
            var msg=e switch {
                RestartRoom=>"Reabrindo a sala na modalidade disponível…",
                Notice=>e.Message,
                TimeoutException or OperationCanceledException=>"Tempo limite excedido. Verifique a conexão.",
                IOException or UnauthorizedAccessException=>"Verifique a pasta do aplicativo e as permissões de gravação.",
                HttpRequestException or WebSocketException=>"Falha de conexão com a sala.",
                _=>"Falha no transmissor ("+e.GetType().Name+"). Verifique a pasta do aplicativo."
            };
            Report(new(msg,Error:true,Retry:Recoverable(e)));
            return 1;
        }
    }
    static bool Recoverable(Exception e)=>e is HttpRequestException or WebSocketException or TimeoutException or OperationCanceledException or RestartRoom or LayerFallback;
    static async Task Run(Request req,CancellationToken ct){
        var p=Profile.All[req.Mode];
        using var engine=new Engine();
        int localSeconds=10;
#if LAYER_BENCH
        if(req.Test&&req.Multi&&
           int.TryParse(Environment.GetEnvironmentVariable("SCREENSHARE_BENCH_SECONDS"),out var duration))
            localSeconds=Math.Clamp(duration,10,660);
        engine.Motion=req.Target==null&&req.Test&&Environment.GetCommandLineArgs().Contains("--motion");
        using var meterProcess=Process.GetCurrentProcess();
        TimeSpan cpuStart=TimeSpan.Zero;
        var sampleStart=0d;
        var initial=new int[3];
        long initialBytes=0;
#endif
        req.Target?.CheckWindow();
        Transport.Load();
        var target=req.Target?.Resolve();
        bool direct=EngineHost.Inside&&(!req.Multi||req.DirectLayers)&&req.Backend==0&&!req.Compatibility;
        bool pace=direct&&req.Multi&&!req.Test;
#if LAYER_BENCH
        pace|=engine.Motion&&direct&&req.Multi&&Environment.GetEnvironmentVariable("SCREENSHARE_TEST_UPLINK")!=null
            &&!Environment.GetCommandLineArgs().Contains("--coarse");
#endif
        using var timerResolution=new PacerTimer(pace);
        engine.Prepare(p,target?.Key,req.Audio,direct,req.Detail);
        for(int i=0;i<70&&!engine.HasSource;i++)await Task.Delay(100,ct);
        target?.CheckWindow();
        if(target!=null&&!target.CaptionUnchanged())
            throw new Notice("O título mudou durante a abertura da captura. Tente novamente com a janela estável.");
        if(!engine.HasSource)throw new Notice("Sem imagem. Restaure a janela ou use o modo sem bordas.");
        bool localEncoder=req.Test;
#if LAYER_BENCH
        if(engine.Motion&&Environment.GetEnvironmentVariable("SCREENSHARE_TEST_UPLINK")!=null)localEncoder=false;
#endif
        if(direct)engine.TryDirect(p,localEncoder,req.Multi,req.Detail);
        if(direct&&req.Multi&&!engine.Texture){
            // Tear down all OBS contexts before falling back. No room exists yet.
            throw new LayerFallback();
        }
        ct.ThrowIfCancellationRequested();
        target?.CheckWindow();
        await using Room? room=req.Test?null:new Room(p,req.RoomId,req.Multi);
        if(room!=null){
            Report(new("Abrindo sala…"));
            await room.Connect(ct,req.Approval,req.AllowDirect&&Transport.HasDirectPeer);
            if(room.Direct){
                Report(new("P2P · Aguardando aprovação","Compartilhe o link. Uma vaga disponível.",room.Link,Direct:true));
                try{
                    while(room.Viewers==0){
                        await Task.Delay(120,ct);
                        target?.CheckWindow();room.Check();
                        while(decisions.TryDequeue(out var d))await room.Decide(d,ct);
                    }
                    Report(new("P2P · Conectando…","Uma vaga ocupada.",room.Link,Viewers:1,Direct:true));
                }catch(Exception ex){room.Reconnecting=!ct.IsCancellationRequested&&Recoverable(ex);throw;}
            }
        }
        var p2p=room?.Direct==true;
        var transport=Transport.Start(p,req.Test,req.Multi,req.Backend,p2p);
        string encoder="H.264";
        int highBefore=0,mediumBefore=0,lowBefore=0;
        var timer=Stopwatch.StartNew();
        bool attached=false,viewer=false,live=false;
        double last=0;
        long lastBytes=0;
        int lastFrames=0,firstFrames=0,stalls=0;
        var meter=new VideoMeter();
        long disconnectedAt=0;
        try{
            while(true){
                await Task.Delay(100,ct);
                target?.CheckWindow();
                room?.Check();
                while(room!=null && decisions.TryDequeue(out var decision))
                    await room.Decide(decision,ct);
                if(transport.IsCompleted){
                    if(req.Multi&&engine.Texture)throw new LayerFallback();
                    throw new Notice("Falha no codificador H.264. Teste 720p30 com uma camada e verifique o driver.");
                }
                while(Transport.Events.Reader.TryRead(out var msg)){
                    if(msg.StartsWith("ENCODER "))encoder=msg[8..];
                    else if(msg.StartsWith("OFFER ")&&room!=null){
                        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
                        limit.CancelAfter(14000);
                        Transport.Answer(await room.Answer(msg[6..],limit.Token));
                    }else if(!attached&&msg is "CONNECTED" or "LOCAL"){
                        engine.Attach();attached=true;disconnectedAt=0;
                    }else if(msg=="CONNECTED")disconnectedAt=0;
                    else if(msg=="DISCONNECTED"&&disconnectedAt==0)disconnectedAt=Environment.TickCount64;
                    else if(msg=="FAILED")throw new WebSocketException();
                }
                // Allow transient ICE interruptions without destroying the encoder.
                if(disconnectedAt!=0&&Environment.TickCount64-disconnectedAt>1800)throw new WebSocketException();
                var frames=Transport.Stats(out long bytes,out int high,out int medium,out int low);
                if(frames<0){
                    if(req.Multi&&engine.Texture)throw new LayerFallback();
                    throw new Notice("O codificador parou. Teste uma camada ou reduza o perfil.");
                }
                double sec=timer.Elapsed.TotalSeconds;
                if(!live){
                    if(sec>12&&attached&&req.Multi&&engine.Texture&&(high==0||medium==0||low==0))throw new LayerFallback();
                    if(sec>25)throw new TimeoutException();
                    if(!attached||frames<3)continue;
                    if(req.Multi && (high==0 || medium==0 || low==0)){
                        if(sec>12)throw new Notice("As três qualidades não iniciaram. Desative a escolha no navegador e tente novamente.");
                        continue;
                    }
                    if(room!=null&&!p2p)await room.Publish(ct);
                    live=true;timer.Restart();firstFrames=high;lastFrames=frames;lastBytes=bytes;
                    highBefore=high;mediumBefore=medium;lowBefore=low;
                    Report(new(room==null?"Testando captura…":p2p?"Ao vivo · P2P":"Ao vivo",p.Label,room?.Link,Started:true,Encoder:encoder,Direct:p2p));
                    continue;
                }
                if(!viewer&&room?.Viewers>0){Transport.Viewer();viewer=true;}
                var dt=sec-last;
                if(dt<1)continue;
                int top=high-highBefore,mid=medium-mediumBefore,bottom=low-lowBefore;
#if LAYER_BENCH
                if(engine.Motion){
                    meterProcess.Refresh();
                    var cpu=meterProcess.TotalProcessorTime;
                    if(sampleStart==0&&sec>=2){
                        cpuStart=cpu;sampleStart=sec;
                        initial=[high,medium,low];initialBytes=bytes;
                    }
                    if(sec>sampleStart&&sampleStart>0){
                        double span=sec-sampleStart;
                        Console.WriteLine("SAMPLE "+JsonSerializer.Serialize(new {
                            seconds=span,high=(high-initial[0])/span,medium=(medium-initial[1])/span,low=(low-initial[2])/span,
                            mbps=(bytes-initialBytes)*8e-6/span,cpuMs=(cpu-cpuStart).TotalMilliseconds/span,
                            cores=Environment.ProcessorCount,privateMiB=meterProcess.PrivateMemorySize64/1048576d,
                            workingMiB=meterProcess.WorkingSet64/1048576d,encoder
                        }));
                    }
                }
#endif
                int height=(int)p.Height;
                if(top==0&&req.Multi)height=mid>0?height*2/3:height/3;
                double fps=(top>0?top:mid>0?mid:bottom)/dt,mbps=(bytes-lastBytes)*8e-6/dt;
                stalls=frames==lastFrames?stalls+1:0;
                if(stalls>=4&&req.Multi&&engine.Texture&&engine.HasSource)throw new LayerFallback();
                if(stalls>=4||!engine.HasSource)throw new Notice("Janela sem imagem. Restaure o jogo e tente de novo.");
                var detail=$"{encoder}   {height}p   {fps:0} FPS   {mbps:0.0} Mbps";
                if(req.Multi)detail+=$"   [{top}/{mid}/{bottom}]";
                var metrics=meter.Poll(0,room==null?"Teste local":p2p?"Transmissor P2P":"Transmissor SFU",fps,mbps,height,
                    req.Multi,req.Test,engine.Texture,(int)p.Fps);
                Report(new(room==null?$"Teste local · {Math.Max(0,localSeconds-(int)sec)} s restantes":p2p?"Ao vivo · P2P":"Ao vivo",detail,room?.Link,
                    Fps:fps,Mbps:mbps,Encoder:encoder,VideoHeight:height,Viewers:room?.Viewers,Remaining:p2p?null:room?.Remaining,Metrics:metrics,Direct:p2p));
                if((req.Test||req.Target==null)&&sec>=localSeconds){
                    double average=(high-firstFrames)/sec;
                    Report(new(average<p.Fps*.94?"Pouca folga. Teste um perfil mais leve.":"Teste concluído",
                        $"{p.Height}p   {average:0.0} FPS médios   {encoder} H.264",Done:true,Encoder:encoder));
                    return;
                }
                highBefore=high;mediumBefore=medium;lowBefore=low;
                lastFrames=frames;lastBytes=bytes;last=sec;
            }
        }catch(Exception ex){
            if(room!=null)room.Reconnecting=!ct.IsCancellationRequested&&Recoverable(ex);
            throw;
        }finally{
            engine.Dispose();
            Transport.Stop();
            await transport.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }
}
