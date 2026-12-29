using System.Diagnostics;
using System.IO;
using System.Net.WebSockets;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace ScreenShare;
record Request(int Mode,Target? Target,bool Audio,bool Test,string RoomId,bool Multi=false,int Backend=0,bool Compatibility=false);
record Status(string Text,string Detail="",string? Link=null,bool Done=false,bool Error=false,bool Retry=false,double? Fps=null,double? Mbps=null,bool Started=false,string? Encoder=null,int? VideoHeight=null);
static class Program
{
    static void Report(Status value){
        Console.WriteLine("EVENT "+JsonSerializer.Serialize(value));Console.Out.Flush();
    }
    [STAThread]
    public static int Main(string[] args){
        if(args.Length>0&&args[0]=="--apply")return Updates.Apply(args);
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
            else if(EngineHost.Bundled && !EngineHost.Inside)
                window.Loaded+=(_,_)=>StartMenuShortcut.Register();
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
                _=Task.Run(()=>{Console.ReadLine();stop.Cancel();});
            }else if(args[0] is "--test-color" or "--test-sfu-color"){
                if(EngineHost.Bundled&&!EngineHost.Inside&&!args.Any(a=>a is "--cpu" or "--compat" or "--amf" or "--layers"))
                    return EngineHost.Diagnostic(args).GetAwaiter().GetResult();
                req=new(args.Length>1&&int.TryParse(args[1],out int index)?index:3,null,false,args[0]=="--test-color",Room.NewId(),args.Contains("--layers"),
                    args.Contains("--cpu")?3:args.Contains("--amf")?2:0,args.Contains("--compat"));
            }else return 2;
            Run(req,stop.Token).GetAwaiter().GetResult();
            return 0;
        }catch(Exception e){
            if(stop.IsCancellationRequested)return 0;
            var msg=e switch {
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
    static bool Recoverable(Exception e)=>e is HttpRequestException or WebSocketException or TimeoutException or OperationCanceledException;
    static async Task Run(Request req,CancellationToken ct){
        var p=Profile.All[req.Mode];
        using var engine=new Engine();
        req.Target?.CheckWindow();
        Transport.Load();
        var target=req.Target?.Resolve();
        bool direct=EngineHost.Inside&&!req.Multi&&req.Backend==0&&!req.Compatibility;
        engine.Prepare(p,target?.Key,req.Audio,direct);
        for(int i=0;i<70&&!engine.HasSource;i++)await Task.Delay(100,ct);
        target?.CheckWindow();
        if(target!=null&&!target.CaptionUnchanged())
            throw new Notice("O título mudou durante a abertura da captura. Tente novamente com a janela estável.");
        if(!engine.HasSource)throw new Notice("Sem imagem. Restaure a janela ou use o modo sem bordas.");
        if(direct)engine.TryDirect(p,req.Test);
        ct.ThrowIfCancellationRequested();
        target?.CheckWindow();
        await using Room? room=req.Test?null:new Room(p,req.RoomId,req.Multi);
        if(room!=null){Report(new("Abrindo sala…"));await room.Connect(ct);}
        var transport=Transport.Start(p,req.Test,req.Multi,req.Backend);
        string encoder="H.264";
        int highBefore=0,mediumBefore=0,lowBefore=0;
        var timer=Stopwatch.StartNew();
        bool attached=false,viewer=false,live=false;
        double last=0;
        long lastBytes=0;
        int lastFrames=0,firstFrames=0,stalls=0;
        try{
            while(true){
                await Task.Delay(100,ct);
                target?.CheckWindow();
                room?.Check();
                if(transport.IsCompleted)throw new Notice("Falha no codificador H.264. Teste 720p30 com uma camada e verifique o driver.");
                while(Transport.Events.Reader.TryRead(out var msg)){
                    if(msg.StartsWith("ENCODER "))encoder=msg[8..];
                    else if(msg.StartsWith("OFFER ")&&room!=null){
                        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
                        limit.CancelAfter(14000);
                        Transport.Answer(await room.Answer(msg[6..],limit.Token));
                    }else if(!attached&&msg is "CONNECTED" or "LOCAL"){
                        engine.Attach();attached=true;
                    }else if(msg is "FAILED" or "DISCONNECTED")throw new WebSocketException();
                }
                var frames=Transport.Stats(out long bytes,out int high,out int medium,out int low);
                if(frames<0)throw new Notice("O codificador parou. Teste uma camada ou reduza o perfil.");
                double sec=timer.Elapsed.TotalSeconds;
                if(!live){
                    if(sec>25)throw new TimeoutException();
                    if(!attached||frames<3)continue;
                    if(req.Multi && (high==0 || medium==0 || low==0)){
                        if(sec>12)throw new Notice("As três qualidades não iniciaram. Desative a escolha no navegador e tente novamente.");
                        continue;
                    }
                    if(room!=null)await room.Publish(ct);
                    live=true;timer.Restart();firstFrames=high;lastFrames=frames;lastBytes=bytes;
                    highBefore=high;mediumBefore=medium;lowBefore=low;
                    Report(new(room==null?"Testando captura…":"Ao vivo",p.Label,room?.Link,Started:true,Encoder:encoder));
                    continue;
                }
                if(!viewer&&room?.Viewers>0){Transport.Viewer();viewer=true;}
                var dt=sec-last;
                if(dt<1)continue;
                int top=high-highBefore,mid=medium-mediumBefore,bottom=low-lowBefore;
                int height=(int)p.Height;
                if(top==0&&req.Multi)height=mid>0?height*2/3:height/3;
                double fps=(top>0?top:mid>0?mid:bottom)/dt,mbps=(bytes-lastBytes)*8e-6/dt;
                stalls=frames==lastFrames?stalls+1:0;
                if(stalls>=4||!engine.HasSource)throw new Notice("Janela sem imagem. Restaure o jogo e tente de novo.");
                var detail=$"{encoder}   {height}p   {fps:0} FPS   {mbps:0.0} Mbps";
                if(req.Multi)detail+=$"   [{top}/{mid}/{bottom}]";
                Report(new(room==null?$"Teste local · {Math.Max(0,10-(int)sec)} s restantes":$"Ao vivo · {room.Viewers} assistindo",detail,room?.Link,Fps:fps,Mbps:mbps,Encoder:encoder,VideoHeight:height));
                if((req.Test||req.Target==null)&&sec>=10){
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
