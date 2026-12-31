using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ScreenShare;

public partial class MainWindow
{
    CancellationTokenSource? viewStop;
    Room? watching;
    WriteableBitmap? surface;
    long lastPaint,lastReadout;
    int painted,priorPainted;
    bool fullscreen;
    WindowState oldState;
    double previousVolume=80;
    string castHint="";
    readonly VideoHost nativeView=new(){Visibility=Visibility.Hidden,Focusable=false};
    int displayWidth,displayHeight;
    bool directDisplay,softwareOnly;
    bool cpuDecode=false,forceSoftware=false;
    readonly System.Windows.Threading.DispatcherTimer displayPoll=new(){Interval=TimeSpan.FromMilliseconds(125)};
    int localPort=0;
    void SetupWatch(){
        displayPoll.Tick+=RenderVideo;
        VideoArea.Children.Add(nativeView);
        castHint=FootHint.Text;
        WatchArt.Background=Stage.Background;
        Eco.IsChecked=Modes.SelectedIndex<2;
        WatchQuality.ItemsSource=new[]{"Automática","Alta","Média","Econômica"};
        WatchQuality.SelectedIndex=0;
        PreviewKeyDown+=Shortcut;
    }
    void SelectWatch(object sender,RoutedEventArgs e)=>SelectPage(true);
    void SelectCast(object sender,RoutedEventArgs e)=>SelectPage(false);
    void SelectPage(bool view){
        if(viewStop!=null||retry!=null||updating)return;
        var primary=(Brush)FindResource("Primary");
        CastTab.Background=view?Brushes.Transparent:primary;
        ViewTab.Background=view?primary:Brushes.Transparent;
        CastPage.Visibility=view?Visibility.Collapsed:Visibility.Visible;
        WatchLobby.Visibility=view?Visibility.Visible:Visibility.Collapsed;
        Title="ScreenShare P2P  ·  "+(view?"Assistir":"Transmissor");
        FootHint.Text=view?"Você recebe áudio e vídeo sem compartilhar sua tela ou usar o microfone.":castHint;
        if(view){RoomInput.Focus();RoomInput.SelectAll();}
        else RefreshList();
    }
    void RoomEdited(object sender,TextChangedEventArgs e){
        if(RoomPlaceholder==null)return;
        RoomPlaceholder.Visibility=RoomInput.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        RoomError.Visibility=Visibility.Collapsed;
    }
    void ShowRoomError(string msg){
        RoomError.Text=msg;
        RoomError.Visibility=Visibility.Visible;
        RoomInput.Focus();
    }
    void PasteRoom(object sender,RoutedEventArgs e){
        try{RoomInput.Text=Clipboard.GetText().Trim();RoomInput.Focus();RoomInput.SelectAll();}
        catch(ExternalException){ShowRoomError("Não foi possível colar. Tente novamente.");}
    }
    void RoomKey(object sender,KeyEventArgs e){
        if(e.Key==Key.Enter){e.Handled=true;JoinRoom(sender,e);}
    }
    async void JoinRoom(object sender,RoutedEventArgs e)=>await WatchNow();
    void LeaveRoom(object sender,RoutedEventArgs e)=>viewStop?.Cancel();
    void MuteClick(object sender,RoutedEventArgs e){
        if(Volume.Value>0){previousVolume=Volume.Value;Volume.Value=0;}
        else Volume.Value=previousVolume;
    }
    void VolumeWheel(object sender,MouseWheelEventArgs e){
        Volume.Value=Math.Clamp(Volume.Value+e.Delta*Volume.SmallChange/Mouse.MouseWheelDeltaForOneLine,0,100);
        e.Handled=true;
    }
    void VolumeChanged(object sender,RoutedPropertyChangedEventArgs<double> e){
        if(SoundToggle==null)return;
        SoundToggle.Tag=e.NewValue==0?"\uE74F":"\uE995";
        SoundToggle.ToolTip=e.NewValue==0?"Ativar som":"Silenciar";
        if(watching is { } room){
            room.Volume=e.NewValue/100;
            if(room.Player!=0)Transport.ViewVolume(room.Player,room.Paused?0:room.Volume);
        }
    }
    void QualityChanged(object sender,SelectionChangedEventArgs e){
        if(watching!=null){
            watching.Quality=WatchQuality.SelectedIndex;
            preferredLayer=WatchQuality.SelectedIndex;
        }
    }
    void VideoClick(object sender,MouseButtonEventArgs e){if(e.ClickCount==2)ToggleFull();}
    void FullClick(object sender,RoutedEventArgs e)=>ToggleFull();
    void ToggleFull(){
        if(floating){ToggleFloat();return;}
        fullscreen=!fullscreen;
        if(fullscreen){
            oldState=WindowState;
            WindowState=WindowState.Normal;
            WindowStyle=WindowStyle.None;
            ResizeMode=ResizeMode.NoResize;
            WindowState=WindowState.Maximized;
        }else{
            WindowState=WindowState.Normal;
            WindowStyle=WindowStyle.SingleBorderWindow;
            ResizeMode=ResizeMode.CanResize;
            WindowState=oldState;
        }
        TopBar.Visibility=PlayerBar.Visibility=fullscreen?Visibility.Collapsed:Visibility.Visible;
        Grid.SetRow(WatchScreen,fullscreen?0:1);
        Grid.SetRowSpan(WatchScreen,fullscreen?3:2);
    }
    void PlayerMessage(string text){
        viewerMeter=new VideoMeter();lastPoll=0;
        nativeView.Visibility=Visibility.Hidden;
        directDisplay=false;
        WatchStatus.Text=text;
        WatchStatus.Visibility=Visibility.Visible;
        WatchInfo.Text="";
        Picture.Source=surface=null;
        lastPaint=lastReadout=priorPainted=painted=0;
    }
    void RenderVideo(object? sender,EventArgs e){
        if(watching is not { } room)return;
        if(WatchQuality.IsEnabled!=room.HasLayers){
            WatchQuality.Visibility=room.HasLayers?Visibility.Visible:Visibility.Collapsed;
            SingleQuality.Visibility=room.HasLayers?Visibility.Collapsed:Visibility.Visible;
            WatchQuality.IsEnabled=room.HasLayers;
            WatchQuality.ToolTip=room.HasLayers?"Escolha a camada de vídeo":"Esta sala envia uma qualidade.";
        }
        if(room.Player==0||room.Paused||WindowState==WindowState.Minimized)return;
        var now=Stopwatch.GetTimestamp();
        if(lastPoll==0||Stopwatch.GetElapsedTime(lastPoll,now).TotalSeconds>=1){
            lastPoll=now;
            ShowMetrics(viewerMeter.Poll(room.Player,room.Direct?"Espectador P2P":"Espectador SFU"));
        }
        bool eco=Eco.IsChecked==true;
        if(!softwareOnly&&nativeView.Handle!=0){
            var state=Transport.ViewDisplay(room.Player,nativeView.Handle,eco?1:0,out var total,out var sourceWidth,out var sourceHeight);
            if(state==0)return;
            if(state>0&&sourceWidth>0&&sourceHeight>0){
                double fit=Math.Min(VideoArea.ActualWidth/sourceWidth,VideoArea.ActualHeight/sourceHeight);
                nativeView.Width=Math.Floor(fit*sourceWidth);
                nativeView.Height=Math.Floor(fit*sourceHeight);
                nativeView.Visibility=Visibility.Visible;
                var scale=eco?Math.Min(1,Math.Min(1280d/sourceWidth,720d/sourceHeight)):1;
                displayHeight=(int)(sourceHeight*scale);
                displayWidth=(int)(sourceWidth*scale);
                if(!directDisplay){
                    directDisplay=true;
                    CompositionTarget.Rendering-=RenderVideo;
                    displayPoll.Start();
                }
                painted=total;
                Readout(room,eco,now);
                return;
            }
            if(state<0){
                directDisplay=false;
                nativeView.Visibility=Visibility.Hidden;
                softwareOnly=true;
                Transport.ViewUseCpu(room.Player);
            }
        }
        if(displayPoll.IsEnabled){
            displayPoll.Stop();CompositionTarget.Rendering+=RenderVideo;
        }
        if(lastPaint!=0 && Stopwatch.GetElapsedTime(lastPaint,now).TotalMilliseconds<(eco?33.33:12))return;
        if(Transport.ViewNext(room.Player,out int w,out int h)==0)return;
        var ratio=eco?Math.Min(1,Math.Min(1280d/w,720d/h)):1;
        var width=(int)(w*ratio);var height=(int)(h*ratio);
        if(width<1||height<1)return;
        if(surface==null||surface.PixelWidth!=width||surface.PixelHeight!=height){
            surface=new WriteableBitmap(width,height,96,96,PixelFormats.Bgr32,null);
            Picture.Source=surface;
        }
        if(!surface.TryLock(new Duration(TimeSpan.Zero)))return;
        try{
            if(Transport.ViewPaint(room.Player,surface.BackBuffer,surface.BackBufferStride,width,height)==0)return;
            surface.AddDirtyRect(new Int32Rect(0,0,width,height));
        }finally{surface.Unlock();}
        lastPaint=now;
        painted++;
        displayWidth=width;displayHeight=height;
        Readout(room,eco,now);
    }
    void Readout(Room room,bool eco,long now){
        WatchStatus.Visibility=Visibility.Collapsed;
        var seconds=Stopwatch.GetElapsedTime(lastReadout,now).TotalSeconds;
        if(lastReadout==0||seconds>=1){
            var fps=lastReadout==0?"":$"  ·  {(painted-priorPainted)/seconds:0} FPS";
            var decoder=Transport.ViewDecoder(room.Player,out _,out _,out _,out _) switch {
                1=>"  ·  H.264 GPU",2=>"  ·  H.264 CPU",_=>""
            };
            WatchInfo.Text=$"{(room.Direct?"P2P":"SFU")}  ·  {displayHeight}p{fps}{decoder}"+(eco?"  ·  Leve":"");
            lastReadout=now;priorPainted=painted;
        }
    }
    async Task WatchNow(){
        if(viewStop!=null||retry!=null||updating)return;
        if(RoomCode.Parse(RoomInput.Text) is not string code){
            ShowRoomError("Cole o link do ScreenShare ou digite o código de 6 dígitos.");return;
        }
        RoomError.Visibility=Visibility.Collapsed;
        using var cancel=new CancellationTokenSource();
        ResetMetrics();
        softwareOnly=forceSoftware;
        viewStop=cancel;
        WatchLobby.Visibility=FootBar.Visibility=Visibility.Collapsed;
        WatchScreen.Visibility=Visibility.Visible;
        WatchQuality.IsEnabled=false;
        WatchQuality.Visibility=Visibility.Collapsed;
        SingleQuality.Visibility=Visibility.Visible;
        WatchQuality.SelectedIndex=preferredLayer??(Eco.IsChecked==true?2:0);
        WatchQuality.ToolTip="A seleção depende das camadas disponíveis na sala.";
        Sync();
        CompositionTarget.Rendering+=RenderVideo;
        try{
            string? ticket=null;
            if(RoomCode.IsShort(code)){
                PlayerMessage("Conferindo código…");
                ticket=await Room.ResolveInvite(code,localPort,cancel.Token);
            }
            for(int attempt=0;attempt<4;attempt++){
                try{
                    cancel.Token.ThrowIfCancellationRequested();
                    PlayerMessage(attempt==0?"Entrando na sala…":$"Reconectando… tentativa {attempt} de 3");
                    if(attempt>0)await Task.Delay(1000<<(attempt-1),cancel.Token);
                    await using var room=new Room(Profile.All[0],code,false,viewer:true,testPort:localPort,ticket:ticket){
                        DisplayName=preferences.Alias,ForceCpu=softwareOnly||cpuDecode,Quality=WatchQuality.SelectedIndex,Volume=Volume.Value/100,Message=PlayerMessage
                    };
                    watching=room;
                    await room.WatchVideo(cancel.Token);
                    return;
                }catch(Exception ex)when(!cancel.IsCancellationRequested&&attempt<3&&
                    ex is IOException or WebSocketException or HttpRequestException or OperationCanceledException){
                    watching=null;
                }
            }
        }catch(Exception)when(cancel.IsCancellationRequested){}
        catch(Exception ex){
            ShowRoomError(ex is Notice?ex.Message:"Não foi possível receber a transmissão. Verifique o link e a conexão.");
#if LOCAL_WATCH
            if(localPort!=0)File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"receiver-error.log"),ex.GetType().Name+" "+ex.StackTrace);
#endif
        }finally{
            displayPoll.Stop();
            CompositionTarget.Rendering-=RenderVideo;
            nativeView.Visibility=Visibility.Hidden;
            watching=null;viewStop=null;
            Picture.Source=surface=null;
            if(floating)ToggleFloat();
            if(fullscreen)ToggleFull();
            WatchScreen.Visibility=Visibility.Collapsed;
            WatchLobby.Visibility=FootBar.Visibility=Visibility.Visible;
            Sync();RoomInput.Focus();
            if(closing)_=Dispatcher.BeginInvoke(Close);
        }
    }
#if LOCAL_WATCH
    internal async Task ExerciseViewer(string[] args){
        SelectPage(true);
        await Task.Delay(220);
        var dir=AppContext.BaseDirectory;
        Snapshot(Path.Combine(dir,"watch.png"));
        if(args.Length<2){Close();return;}
        localPort=int.Parse(args[1]);
        if(localPort<=1024||localPort>65535){Close();return;}
        Eco.IsChecked=args.Contains("--eco");
        RoomInput.Text="https://screensharep2p.netlify.app/#0123456789abcdef0123456789abcdef0123";
        cpuDecode=args.Contains("--cpu");
        forceSoftware=args.Contains("--software");
        Volume.Value=0;
        if(args.Contains("--code"))RoomInput.Text="0123456789abcdef0123456789abcdef0123";
        if(args.Contains("--short")){
            var invite=await Room.IssueInvite("0123456789abcdef0123456789abcdef0123",localPort,CancellationToken.None);
            RoomInput.Text=invite.Code.Insert(3," ");
        }
        var session=WatchNow();
        int hw=0,cpu=0,draws=0,reads=0,frames=0,audio=0,width=0,height=0,shown=0;
        bool changed=false;
        bool volumeTest=args.Contains("--volume-test");
        bool adjusted=false;
        bool measure=args.Contains("--measure");
        using var process=Process.GetCurrentProcess();
        var timer=new Stopwatch();
        var startCpu=TimeSpan.Zero;
        int startShown=0,startFrames=0;
        string metrics="";
        for(int i=0;i<150&&!session.IsCompleted;i++){
            await Task.Delay(100);
            if(watching is not { } room||room.Player==0)continue;
            Transport.ViewStats(room.Player,out frames,out audio);
            Transport.ViewDecoder(room.Player,out hw,out cpu,out draws,out reads);
            if(volumeTest&&!adjusted&&audio>=30){
                var start=Stopwatch.GetTimestamp();
                for(int j=1;j<=100;j++)Volume.Value=j;
                for(int j=99;j>=0;j--)Volume.Value=j;
                var elapsedMs=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                adjusted=room.Volume==0;
                metrics=FormattableString.Invariant($" volumeUpdates={(adjusted?200:0)} uiMs={elapsedMs:F2}");
            }
            if(hw>=25&&args.Contains("--fallback"))Transport.ViewUseCpu(room.Player);
            if(painted>=10&&!changed){
                if(!directDisplay)Snapshot(Path.Combine(dir,"playback.png"));
                if(room.HasLayers)WatchQuality.SelectedIndex=3;
                changed=true;
            }
            if(measure){
                if(!timer.IsRunning&&painted>=45){
                    startCpu=process.TotalProcessorTime;
                    startShown=painted;startFrames=frames;
                    timer.Start();
                }
                if(timer.Elapsed.TotalSeconds<8)continue;
                var seconds=timer.Elapsed.TotalSeconds;
                var pct=100*(process.TotalProcessorTime-startCpu).TotalSeconds/seconds/Environment.ProcessorCount;
                metrics=FormattableString.Invariant($" seconds={seconds:F2} processPct={pct:F2} displayedFps={(painted-startShown)/seconds:F1} inputFps={(frames-startFrames)/seconds:F1}");
                break;
            }
            if(changed&&i==33)ToggleFull();
            if(fullscreen&&i==40)ToggleFull();
            if(painted>=100&&audio>20&&i>46)break;
        }
        width=displayWidth;height=displayHeight;shown=painted;
        viewStop?.Cancel();
        await session;
        File.WriteAllText(Path.Combine(dir,"watch.log"),$"gpu={directDisplay} hw={hw} cpu={cpu} gpuDraws={draws} reads={reads} decoded={frames} shown={shown} audio={audio} size={width}x{height} {WatchInfo.Text}{metrics} {RoomError.Text}");
        Close();
    }
#endif
}
