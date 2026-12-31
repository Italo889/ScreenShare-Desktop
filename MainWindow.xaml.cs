using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ScreenShare;

public partial class MainWindow : Window
{
    Process? child;
    bool stopping, closing, updating;
    readonly StartupUpdate startupUpdate=new();
    CancellationTokenSource? retry;
    string? link;
    string? sessionRoomId;
    Room.Invite? invite;
    CancellationTokenSource? issuing;
    string savedHint="O mesmo link vale por 24 h.";
    string? inviteError;
    string? copyFeedback;
    long feedbackUntil;
    readonly Stopwatch elapsed=new();
    readonly System.Windows.Threading.DispatcherTimer ticker=new(){Interval=TimeSpan.FromSeconds(1)};
    bool testing,directSession;
    void ArrangeStudio()
    {
        bool narrow=ActualWidth<972;
        bool smallPlayer=ActualWidth<610;
        Volume.Width=smallPlayer?72:116;
        VolumeLabel.Visibility=smallPlayer?Visibility.Collapsed:Visibility.Visible;
        LeaveButton.Content=smallPlayer?"":"Sair";
        LeaveButton.Width=smallPlayer?42:double.NaN;
        LeaveButton.Padding=smallPlayer?new Thickness(9,0,0,0):new Thickness(12,6,12,6);
        WatchQuality.Width=161;
        Update.Content=ActualWidth<670?"Atualizar":"Buscar atualizações";
        WatchInfo.Visibility=ActualWidth<620?Visibility.Hidden:Visibility.Visible;
        Grid.SetRow(Nav,narrow?1:0);
        Nav.Margin=narrow?new Thickness(0,12,0,0):new Thickness();
        bool compact=narrow;
        PanelColumn.Width=new GridLength(compact?0:ActualWidth>=1200?452:420);
        Grid.SetRow(Panel,compact?1:0);
        Grid.SetColumn(Panel,compact?0:1);
        Panel.Margin=compact?new Thickness(0,18,0,0):new Thickness(22,0,0,0);
        Studio.MaxWidth=compact?664:1260;
        Stage.MinHeight=compact?234:Math.Clamp(Math.Min((ActualWidth-500)*.50,ActualHeight-406),275,444);
        VersionBadge.Visibility=ActualWidth<670?Visibility.Collapsed:Visibility.Visible;
    }
    void ArrangeInvite(object sender,SizeChangedEventArgs e)
    {
        bool stacked=e.NewSize.Width<590;
        DockPanel.SetDock(InviteActions,stacked?Dock.Bottom:Dock.Right);
        InviteActions.Margin=stacked?new Thickness(0,10,0,0):new Thickness();
    }
    void Figures(double? fps=null,double? mbps=null,int? measuredHeight=null)
    {
        if(Modes.SelectedItem is not Profile mode)return;
        int h=measuredHeight??(int)mode.Height;
        Resolution.Text=$"{(h*16/9)&~1} × {h}";
        FramesLabel.Text=fps.HasValue?"FPS atual":"FPS alvo";
        Frames.Text=$"{fps??mode.Fps:0} FPS";
        BitrateLabel.Text=mbps.HasValue?"Bitrate atual":"Bitrate máximo";
        Bitrate.Text=$"{mbps??mode.TotalKbps(Layers.IsChecked==true)/1000d:0.#} Mbps";
    }
    void Ready()
    {
        if(retry!=null||updating)return;
        bool selected=SourceList.SelectedItem!=null;
        State.Text=selected?"Pronto para transmitir":"Aguardando uma janela";
        Details.Text=selected?"Teste a captura por 10 segundos ou inicie a transmissão.":
            "Escolha um jogo ou aplicativo para transmitir.";
        Dot.Fill=Ink("#C5BADA");
        Badge.Text="Fora do ar";
        TimerLabel.Text="00:00:00";
    }
    static Brush Ink(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;
    [DllImport("dwmapi")]
    static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
    public MainWindow()
    {
        InitializeComponent();
        Stage.Background=Scenery.Create();
        if(Icon is BitmapFrame frame && frame.Decoder is { } icons)
            BrandMark.Source=icons.Frames.MaxBy(image=>image.PixelWidth);
        else BrandMark.Source=Icon;
        SourceInitialized+=(_,_)=>{
            int enabled=1;
            DwmSetWindowAttribute(new WindowInteropHelper(this).Handle,20,ref enabled,4);
        };
        var bounds=SystemParameters.WorkArea;
        Width=Math.Min(bounds.Width,Width);
        SizeChanged+=(_,_)=>ArrangeStudio();
        ticker.Tick+=(_,_)=>{
            TimerLabel.Text=elapsed.Elapsed.ToString(@"hh\:mm\:ss");
            if(invite!=null)RefreshInvite();
        };
        Height=Math.Min(bounds.Height,Height);
        Modes.ItemsSource=Profile.All;
        VersionLabel.Text=Updates.Label;
        long ram=GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        // Extra video layers are opt-in until bandwidth and encoder capacity are known.
        Layers.IsChecked=false;
        Modes.SelectedIndex=StartupProfile.Select(ram,Environment.ProcessorCount,StartupProfile.VideoMemory());
        SetupWatch();
        RefreshList();
        ArrangeStudio();
        Closing+=(_,e)=>{
            if(viewStop!=null){e.Cancel=true;closing=true;viewStop.Cancel();return;}
            if(retry==null) return;
            e.Cancel=true;
            closing=true;
            StopSession();
        };
    }
    void RefreshList()
    {
        var old=SourceList.SelectedItem as Target;
        var windows=Target.List();
        SourceList.ItemsSource=windows;
        SourceList.SelectedItem=old==null?null:windows.FirstOrDefault(old.SameWindow);
        Placeholder.Text=SourceList.Items.Count==0?"Abra o jogo e atualize a lista":"Selecione uma janela";
        Sync();Ready();
    }
    void RefreshClick(object sender,RoutedEventArgs e)=>RefreshList();
    void SourceChanged(object sender,SelectionChangedEventArgs e){Sync();Ready();}
    void Sync()
    {
        var hasTarget=SourceList.SelectedItem!=null;
        ViewTab.IsEnabled=retry==null&&!updating;
        CastTab.IsEnabled=viewStop==null&&!updating;
        Placeholder.Visibility=hasTarget?Visibility.Collapsed:Visibility.Visible;
        Options.IsEnabled=retry==null&&!updating;
        CopySaved.IsEnabled=!updating;
        Rotate.IsEnabled=retry==null&&!updating;
        SyncInvite();
        PreferencesButton.IsEnabled=Update.IsEnabled=retry==null&&viewStop==null&&!updating;
        Test.IsEnabled=retry==null && hasTarget&&!updating;
        Start.IsEnabled=!stopping&&!updating && (hasTarget || retry!=null);
        Options.Opacity=Options.IsEnabled?1:.72;
        Start.Background=retry==null?(Brush)FindResource("Primary"):Ink("#B62643");
        Start.Tag=retry==null?"\uE768":"\uE71A";
        Start.Content=stopping?"Encerrando…":retry==null?"Iniciar transmissão":testing?"Parar teste":"Parar transmissão";
        ScheduleUpdateOffer();
    }
    void SyncInvite()
    {
        if(link==null||directSession){
            issuing?.Cancel();
            issuing=null;
            invite=null;
            inviteError=null;
            copyFeedback=null;
        }
        RefreshInvite();
    }
    void RefreshInvite()
    {
        var seconds=((invite?.Deadline??0)-Environment.TickCount64+999)/1000;
        if(invite!=null&&seconds<=0){
            invite=null;
            inviteError="Código expirado. Clique para gerar outro.";
        }
        CopyCode.IsEnabled=link!=null&&!directSession&&!stopping&&issuing==null;
        CodeNumber.Visibility=invite==null?Visibility.Collapsed:Visibility.Visible;
        CodeLabel.Visibility=invite==null?Visibility.Visible:Visibility.Collapsed;
        CodeLabel.Text=issuing!=null?"Gerando…":"Código da sala";
        CodeNumber.Text=invite==null?"":invite.Code.Insert(3," ");
        CopyCode.ToolTip=directSession?"No P2P use o link completo.":link==null?"Inicie a transmissão para gerar o código.":
            invite==null?"Gerar um código de 6 dígitos válido por até 10 minutos":"Clique para copiar o código da sala";
        System.Windows.Automation.AutomationProperties.SetName(CopyCode,invite==null?CodeLabel.Text:
            "Copiar código da sala "+string.Join(" ",invite.Code.ToCharArray()));
        RoomHint.Text=invite!=null
            ? (copyFeedback!=null&&Environment.TickCount64<feedbackUntil?copyFeedback:$"Expira em {seconds/60:00}:{seconds%60:00}")
            : directSession?"P2P · Use o link completo.":link==null?savedHint:inviteError??"Convite válido por até 10 min.";
    }
    void SettingsChanged(object sender,SelectionChangedEventArgs e)
    {
        if(Tip==null)return;
        if(IsLoaded&&!suggesting&&preferences.Automatic)preferences=preferences with{Automatic=false};
        ShowProfile();
    }
    void LayersChanged(object sender,RoutedEventArgs e){ShowProfile();SuggestProfile();}
    void ShowProfile()
    {
        if(Modes.SelectedItem is not Profile p)return;
        EncoderLabel.Text="Automático · H.264";
        if(Layers.IsChecked==true){
            Figures();Ready();
            Tip.Text=$"Até {p.TotalKbps(true)/1000d:0.#} Mbps de vídeo no total. Desative para reduzir o uso de upload e da GPU.";
            return;
        }
        Figures();Ready();
        Tip.Text=Modes.SelectedIndex switch {
            0=>"Para PCs modestos ou jogos que já exigem muito da GPU.",
            1=>"Boa opção para jogos rápidos em conexões de 8 Mbps ou mais.",
            2=>"Prioriza detalhes em jogos com pouca movimentação.",
            _=>"Para jogos rápidos em Full HD, reserve mais de 11,5 Mbps de upload."
        };
    }
    async void CheckStartupUpdate(object? sender,EventArgs args)
    {
        ContentRendered-=CheckStartupUpdate;
        await startupUpdate.CheckOnce(Updates.Find);
        ScheduleUpdateOffer();
    }
    void ScheduleUpdateOffer()
    {
        if(!startupUpdate.HasOffer||closing||Dispatcher.HasShutdownStarted)return;
        // Recheck after focus changes and session teardown, outside the input event.
        Dispatcher.InvokeAsync(()=>{
            var offer=startupUpdate.TakeIfReady(
                IsLoaded&&IsActive&&IsVisible&&!inTray&&WindowState!=WindowState.Minimized,
                closing||updating||retry!=null||viewStop!=null);
            if(offer!=null)ShowUpdate(offer);
        },System.Windows.Threading.DispatcherPriority.Background);
    }
    void UpdateClick(object sender,RoutedEventArgs args)
    {
        startupUpdate.Cancel();
        ShowUpdate(null);
    }
    void ShowUpdate(Updates.Release? offer)
    {
        if(closing||retry!=null||viewStop!=null||updating)return;
        updating=true;Sync();
        try{
            var dialog=new UpdateWindow{Owner=this};
            if(offer!=null)dialog.Offer(offer);
            if(dialog.ShowDialog()==true)Close();
        }catch(Exception e){ShowStatus(new("Não foi possível atualizar.",e is Notice?e.Message:"Verifique a conexão, a pasta do aplicativo e a disponibilidade do GitHub.",Error:true));}
        finally{updating=false;Sync();}
    }
    void LicensesClick(object sender,RoutedEventArgs e){
        try {Process.Start(new ProcessStartInfo("https://github.com/Italo889/ScreenShare-Desktop"){UseShellExecute=true});}
        catch {MessageBox.Show(this,"github.com/Italo889/ScreenShare-Desktop","Código e licenças");}
    }
    void TestClick(object sender,RoutedEventArgs e)=>Begin(true);
    void StartClick(object sender,RoutedEventArgs e)
    {
        if(retry!=null) StopSession();
        else Begin(false);
    }
    void StopSession()
    {
        if(retry==null || stopping)return;retry.Cancel();
        stopping=true; link=null; Sync();
        ShowStatus(new("Encerrando…"));
        try { child?.StandardInput.Close(); } catch(IOException) { }
    }
    string? ChooseRoom(bool rotate)
    {
        try{
            var saved=RoomLink.Get(Path.Combine(AppContext.BaseDirectory,".local"),DateTimeOffset.UtcNow,rotate);
            RoomHint.Text=savedHint=$"Mesmo link até {saved.Expires.LocalDateTime:dd/MM 'às' HH:mm}.";
            return saved.Id;
        }catch(Exception error)when(error is IOException or UnauthorizedAccessException){
            ShowStatus(new("Falha ao salvar o link.","Verifique a permissão de gravação na pasta do EXE e tente de novo.",Error:true));
            return null;
        }
    }
    void RotateClick(object sender,RoutedEventArgs e)
    {
        if(updating||retry!=null)return;
        if(MessageBox.Show(this,"Quem tem o link anterior deixará de acessar as próximas transmissões. Gerar um novo link agora?",
            "Novo link",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        if(ChooseRoom(true)!=null)ShowStatus(new("Novo link reservado","Clique em Copiar link para compartilhar a próxima transmissão.",Done:true));
    }
    void CopySavedClick(object sender,RoutedEventArgs e)
    {
        if(updating)return;
        // Status messages can omit the link while connecting or reconnecting.
        // Keep the original room even if the saved invitation expires mid-stream.
        var id=sessionRoomId??ChooseRoom(false);
        if(id!=null)CopyLink(Room.LinkFor(id));
    }
    async void ShortCodeClick(object sender,RoutedEventArgs e)
    {
        if(link==null||stopping||issuing!=null||RoomCode.Parse(link) is not string id)return;
        RefreshInvite();
        if(invite!=null){
            try{Clipboard.SetText(invite.Code);copyFeedback="Código copiado";}
            catch(ExternalException){copyFeedback="Falha ao copiar. Tente de novo.";}
            feedbackUntil=Environment.TickCount64+1500;
            RefreshInvite();
            return;
        }
        using var request=new CancellationTokenSource();
        issuing=request;
        inviteError=null;
        copyFeedback=null;
        RefreshInvite();
        try{
            var result=await Room.IssueInvite(id,localPort,request.Token);
            if(request.IsCancellationRequested||issuing!=request)return;
            invite=result;
        }catch(OperationCanceledException)when(request.IsCancellationRequested){}
        catch(Exception ex){
            if(issuing==request)inviteError=ex is Notice?ex.Message:"Código indisponível. Use o link completo.";
        }finally{
            if(issuing==request){issuing=null;RefreshInvite();}
        }
    }
    async void Begin(bool test)
    {
        if(retry!=null || updating || SourceList.SelectedItem is not Target target)return;
        try{
            if(target.Minimized){
                if(MessageBox.Show(this,"A janela selecionada está minimizada. Restaurar para continuar?",
                    "Restaurar janela",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                target.RequestRestore();
                for(int i=0;i<12 && target.Minimized;i++)await Task.Delay(100);
                if(!IsLoaded||retry!=null||updating||SourceList.SelectedItem is not Target same||!target.SameWindow(same))return;
            }
            var resolved=target.Resolve();
            if(resolved.Title!=target.Title){
                RefreshList();
                if(SourceList.SelectedItem is not Target current||!target.SameWindow(current)){
                    ShowStatus(new("Selecione novamente a janela.",Error:true));return;
                }
                target=current;
            }
        }catch(Notice error){ShowStatus(new(error.Message,Error:true));return;}
        var roomId=test?Room.NewId():ChooseRoom(false);
        if(roomId==null)return;
        await RunChild(new(Modes.SelectedIndex,target,Audio.IsChecked==true,test,roomId,Layers.IsChecked==true,
            Approval:preferences.Approval,DirectLayers:preferences.DirectLayers,Detail:preferences.Detail,
            AllowDirect:preferences.Approval&&preferences.AllowDirect&&Layers.IsChecked!=true));
    }
    bool retryable,compatibilityRetry;
    async Task<bool> RunChild(Request req){
        using var cancel=new CancellationTokenSource();
        retry=cancel;
        testing=req.Test;
        estimates.Clear();observations=0;ResetMetrics();
        sessionRoomId=req.Test?null:req.RoomId;
        Monitor.BringIntoView();
        TimerLabel.Text="00:00:00";
        try{
            for(int i=0;i<4;i++){
                retryable=compatibilityRetry=false;
                ResetMetrics();
                if(await Attempt(req))return true;
                if(compatibilityRetry&&!stopping&&req.Multi&&req.DirectLayers&&!req.Compatibility){
                    req=req with {Compatibility=true,DirectLayers=false};
                    ShowStatus(new("Alternando para o modo compatível","As três qualidades continuam disponíveis."));
                    i--;continue;
                }
                if(!retryable||stopping||req.Test||i>=3)break;
                ShowStatus(new($"Reconectando… tentativa {i+1} de 3","A sala mantém o mesmo link."));
                await Task.Delay(1000<<i,cancel.Token);
            }
            return false;
        }catch(OperationCanceledException){ShowStatus(new("Encerrado"));return false;}
        finally{
            EndObservation();
            ticker.Stop();elapsed.Reset();
            Badge.Text="Fora do ar";
            sessionRoomId=null;directSession=false;
            retry=null;link=null;stopping=false;Sync();Figures();
            if(!closing&&!testing&&preferences.Automatic)SuggestProfile();
            if(closing)_=Dispatcher.BeginInvoke(Close);
        }
    }
    void ShowStatus(Status status)
    {
        directSession=status.Direct;
        ShowMetrics(status.Metrics);
        ShowAudience(status);
        link=status.Link;
        if(status.Encoder is string name)EncoderLabel.Text=name+" · H.264";
        if(retry!=null){
            bool active=status.Started || status.Fps.HasValue;
            Badge.Text=status.Error?"Falha":stopping?"Encerrando":testing?"Teste local":active?"Ao vivo":"Conectando";
            if(active&&!elapsed.IsRunning){elapsed.Start();ticker.Start();}
            Figures(status.Fps,status.Mbps,status.VideoHeight);
        }
        SyncInvite();
        Dot.Fill=Ink(status.Error?"#FB7185":link!=null||status.Done?"#5EE29B":"#A78BFA");
        State.Text=status.Text;
        Details.Text=status.Fps.HasValue && SourceList.SelectedItem is Target target
            ? target.Exe+"   ·   "+(Audio.IsChecked==true?"Com áudio do aplicativo":"Sem áudio")
            :status.Detail;
        if(!Title.StartsWith("ScreenShare teste ")) Title=link!=null ? "● Ao vivo  ·  ScreenShare P2P" : "ScreenShare P2P  ·  Transmissor";
    }
    async Task<bool> Attempt(Request req)
    {
        var start=new ProcessStartInfo(Environment.ProcessPath!,"--engine") {
            UseShellExecute=false, CreateNoWindow=true, RedirectStandardInput=true, RedirectStandardOutput=true,
            RedirectStandardError=true, StandardInputEncoding=new UTF8Encoding(false), StandardOutputEncoding=Encoding.UTF8
        };
        using var p=new Process{StartInfo=start};
        bool final=false, ok=false;
        try {
            Sync();ShowStatus(new("Preparando a janela…"));
            if((!req.Multi||req.DirectLayers)&&req.Backend==0&&!req.Compatibility)
                start.FileName=await Task.Run(EngineHost.Prepare);
            if(stopping)return false;
            if(!p.Start()) throw new IOException();
            child=p;
            p.ErrorDataReceived+=(_,_)=>{};
            p.BeginErrorReadLine();
            await p.StandardInput.WriteLineAsync(JsonSerializer.Serialize(req));
            await p.StandardInput.FlushAsync();
            while(await p.StandardOutput.ReadLineAsync() is string line) {
                if(!line.StartsWith("EVENT ")||stopping) continue;
                var status=JsonSerializer.Deserialize<Status>(line[6..])!;
                if(status.AdmissionId!=null){ShowGuest(status);continue;}
                if(status.Error&&status.Detail=="gpu-unavailable"&&req.Multi&&req.DirectLayers){
                    compatibilityRetry=true;final=true;continue;
                }
                ShowStatus(status);
                final=status.Done||status.Error;
                ok=status.Done;retryable=status.Retry;
            }
            await p.WaitForExitAsync();
            if(stopping) ShowStatus(new("Encerrado","A captura parou. Você pode selecionar outra janela."));
            else if(!final || p.ExitCode!=0 && ok) ShowStatus(new("O motor de vídeo foi encerrado.","Verifique o driver de vídeo e a pasta do aplicativo.",Error:true));
            if(!stopping&&!final&&p.ExitCode!=0&&req.Multi&&req.DirectLayers)compatibilityRetry=true;
            return ok && p.ExitCode==0;
        } catch(Exception ex) {
            ShowStatus(new("Não foi possível executar o transmissor.","Confira os arquivos da pasta do aplicativo. "+ex.GetType().Name,Error:true));
            if(req.Target?.Pid==Environment.ProcessId)
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"exercise-error.log"),ex.ToString());
            return false;
        } finally {
            guests.Clear();GateCard.Visibility=Audience.Visibility=Visibility.Collapsed;
            if(trayIcon!=null)trayIcon.Text=TrayText;
            child=null;
        }
    }
    async void CopyLink(string text)
    {
        try {Clipboard.SetText(text);CopySaved.Content="Copiado";}
        catch(ExternalException){CopySaved.Content="Tentar de novo";}
        await Task.Delay(1700);
        CopySaved.Content="Copiar link";
    }

    internal void Snapshot(string path)
    {
        UpdateLayout();
        var surface=(FrameworkElement)Content;
        var img=new RenderTargetBitmap((int)surface.ActualWidth,(int)surface.ActualHeight,96,96,PixelFormats.Pbgra32);
        img.Render((Visual)Content);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(img));
        using var file=File.Create(path);
        png.Save(file);
    }
    internal async Task Exercise()
    {
        Title="ScreenShare teste "+Guid.NewGuid().ToString("N");
        var own=Target.List(true).Single(t=>t.Pid==Environment.ProcessId && t.Title==Title);
        // Exercise a title change between selection and starting the child.
        Title+=" - alterado";
        var animation=new System.Windows.Media.Animation.DoubleAnimation(0.4,1,TimeSpan.FromMilliseconds(720)){
            AutoReverse=true,RepeatBehavior=System.Windows.Media.Animation.RepeatBehavior.Forever
        };
        Dot.BeginAnimation(OpacityProperty,animation);
        var ok=await RunChild(new(1,own,true,true,Room.NewId()));
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"exercise.log"), $"{ok} {State.Text} {Details.Text}");
        Close();
    }
}
