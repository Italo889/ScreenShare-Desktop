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
    CancellationTokenSource? retry;
    string? link;
    static Brush Ink(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;
    [DllImport("dwmapi")]
    static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized+=(_,_)=>{
            int enabled=1;
            DwmSetWindowAttribute(new WindowInteropHelper(this).Handle,20,ref enabled,4);
        };
        var bounds=SystemParameters.WorkArea;
        Height=Math.Min(bounds.Height,Height);
        Modes.ItemsSource=Profile.All;
        VersionLabel.Text=Updates.Label;
        long ram=GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        Modes.SelectedIndex=ram<6L*1024*1024*1024 || Environment.ProcessorCount<=4 ? 0 :
            ram<12L*1024*1024*1024 || Environment.ProcessorCount<=8 ? 1 : 3;
        RefreshList();
        Closing+=(_,e)=>{
            if(retry==null) return;
            e.Cancel=true;
            closing=true;
            StopSession();
        };
    }
    void RefreshList()
    {
        var old=SourceList.SelectedItem;
        SourceList.ItemsSource=Target.List();
        SourceList.SelectedItem=old;
        Placeholder.Text=SourceList.Items.Count==0?"Abra o jogo e clique em Atualizar":"Selecione uma janela";
        Sync();
    }
    void RefreshClick(object sender,RoutedEventArgs e)=>RefreshList();
    void SourceChanged(object sender,SelectionChangedEventArgs e)=>Sync();
    void Sync()
    {
        var hasTarget=SourceList.SelectedItem!=null;
        Placeholder.Visibility=hasTarget?Visibility.Collapsed:Visibility.Visible;
        Options.IsEnabled=retry==null&&!updating;
        Update.IsEnabled=retry==null&&!updating;
        Test.IsEnabled=retry==null && hasTarget&&!updating;
        Start.IsEnabled=!stopping&&!updating && (hasTarget || retry!=null);
        Start.Background=Ink(retry==null?"#7140D3":"#B62643");
        Start.Content=stopping?"Encerrando…":retry==null?"Iniciar transmissão":"Parar";
        Copy.Visibility=link==null?Visibility.Collapsed:Visibility.Visible;
    }
    void SettingsChanged(object sender,SelectionChangedEventArgs e)
    {
        if(Tip==null)return;
        Tip.Text=Modes.SelectedIndex switch {
            0=>"Menor carga de vídeo. Indicado se o jogo já ocupa quase toda a GPU.",
            1=>"Boa opção para jogos rápidos em conexões de 8 Mbps ou mais.",
            2=>"Prioriza detalhes em jogos com pouca movimentação.",
            _=>"Para jogos rápidos. Reserve folga acima de 11,5 Mbps de upload."
        };
    }
    async void UpdateClick(object sender,RoutedEventArgs args)
    {
        if(retry!=null||updating)return;
        updating=true;Sync();
        try{
            ShowStatus(new("Consultando o GitHub…"));
            var release=await Updates.Find();
            if(release==null){ShowStatus(new("Você está na versão mais recente.",Updates.Label,Done:true));return;}
            if(MessageBox.Show(this,$"Baixar {release.Tag} e reiniciar o ScreenShare?","Atualização disponível",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes){
                ShowStatus(new("Atualização adiada."));return;
            }
            ShowStatus(new("Baixando e verificando a assinatura…"));
            await Updates.Install(release);
            Close();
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
    async void Begin(bool test)
    {
        if(retry!=null || updating || SourceList.SelectedItem is not Target target)return;
        await RunChild(new(Modes.SelectedIndex,target,Audio.IsChecked==true,test,Room.NewId()));
    }
    bool retryable;
    async Task<bool> RunChild(Request req){
        using var cancel=new CancellationTokenSource();
        retry=cancel;
        try{
            for(int i=0;i<4;i++){
                retryable=false;
                if(await Attempt(req))return true;
                if(!retryable||stopping||req.Test||i>=3)break;
                ShowStatus(new($"Reconectando… tentativa {i+1} de 3","A sala mantém o mesmo link."));
                await Task.Delay(1000<<i,cancel.Token);
            }
            return false;
        }catch(OperationCanceledException){ShowStatus(new("Encerrado"));return false;}
        finally{
            retry=null;link=null;stopping=false;Sync();
            if(closing)_=Dispatcher.BeginInvoke(Close);
        }
    }
    void ShowStatus(Status status)
    {
        link=status.Link;
        Dot.Fill=Ink(status.Error?"#FB7185":link!=null||status.Done?"#5EE29B":"#A78BFA");
        State.Text=status.Text; Details.Text=status.Detail;
        Copy.Visibility=link==null?Visibility.Collapsed:Visibility.Visible;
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
            if(!p.Start()) throw new IOException();
            child=p;
            Copy.Content="Copiar link para assistir";
            Sync();
            ShowStatus(new("Preparando a janela…"));
            p.ErrorDataReceived+=(_,_)=>{};
            p.BeginErrorReadLine();
            await p.StandardInput.WriteLineAsync(JsonSerializer.Serialize(req));
            await p.StandardInput.FlushAsync();
            while(await p.StandardOutput.ReadLineAsync() is string line) {
                if(!line.StartsWith("EVENT ")||stopping) continue;
                var status=JsonSerializer.Deserialize<Status>(line[6..])!;
                ShowStatus(status);
                final=status.Done||status.Error;
                ok=status.Done;retryable=status.Retry;
            }
            await p.WaitForExitAsync();
            if(stopping) ShowStatus(new("Encerrado","A captura parou. Você pode selecionar outra janela."));
            else if(!final || p.ExitCode!=0 && ok) ShowStatus(new("O motor de vídeo foi encerrado.","Verifique o driver NVIDIA e a pasta do aplicativo.",Error:true));
            return ok && p.ExitCode==0;
        } catch(Exception ex) {
            ShowStatus(new("Não foi possível executar o transmissor.","Confira os arquivos da pasta do aplicativo. "+ex.GetType().Name,Error:true));
            if(req.Target?.Pid==Environment.ProcessId)
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"exercise-error.log"),ex.ToString());
            return false;
        } finally {
            child=null;
        }
    }
    async void CopyClick(object sender,RoutedEventArgs e)
    {
        if(link==null) return;
        try {Clipboard.SetText(link);Copy.Content="Link copiado";}
        catch(ExternalException){ Copy.Content="Tentar copiar novamente"; }
        await Task.Delay(2000);
        Copy.Content="Copiar link para assistir";
    }

    internal void Snapshot(string path)
    {
        UpdateLayout();
        var img=new RenderTargetBitmap((int)ActualWidth,(int)ActualHeight,96,96,PixelFormats.Pbgra32);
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
        var animation=new System.Windows.Media.Animation.DoubleAnimation(0.4,1,TimeSpan.FromMilliseconds(720)){
            AutoReverse=true,RepeatBehavior=System.Windows.Media.Animation.RepeatBehavior.Forever
        };
        Dot.BeginAnimation(OpacityProperty,animation);
        var ok=await RunChild(new(1,own,true,true,Room.NewId()));
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"exercise.log"), $"{ok} {State.Text} {Details.Text}");
        Close();
    }
}
