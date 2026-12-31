using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ScreenShare;

public partial class MainWindow {
    VideoMeter viewerMeter=new();
    long lastPoll;
    readonly Queue<int> estimates=new();
    int observations;
    bool suggesting;
    VideoMetrics? latest;
    Window? metricsWindow;
    Action? refreshMetrics;
    void SuggestProfile(){
        if(!preferences.Automatic||retry!=null||viewStop!=null)return;
        var age=DateTimeOffset.UtcNow-preferences.Observed;
        int kbps=age.TotalHours is >=0 and <=6?preferences.EstimatedKbps:0;
        int initial=StartupProfile.Select(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes,
            Environment.ProcessorCount,StartupProfile.VideoMemory());
        int selected=StartupProfile.Fit(initial,kbps,Layers.IsChecked==true);
        var state=State.Text;var details=Details.Text;var dot=Dot.Fill;
        suggesting=true;
        try{Modes.SelectedIndex=selected;}finally{suggesting=false;}
        ShowProfile();
        State.Text=state;Details.Text=details;Dot.Fill=dot;
        Tip.Text=kbps>0?$"Automático · Banda recente de {kbps/1000d:0.0} Mbps. Clique em um perfil para escolher.":
            "Automático · Sugestão para este PC. A banda será estimada durante a transmissão.";
        if(kbps>0&&kbps<(Profile.All[selected].TotalKbps(Layers.IsChecked==true)+160)*1.15)
            Tip.Text=Layers.IsChecked==true?"Pouca banda para três camadas. Desative a qualidade no navegador.":
                "Pouca banda até para 720p30. O vídeo pode perder nitidez.";
    }
    void EndObservation(){
        if(testing||estimates.Count<12)return;
        var sorted=estimates.Order().ToArray();
        preferences=preferences with {EstimatedKbps=sorted[sorted.Length/4],Observed=DateTimeOffset.UtcNow};
    }
    void ResetMetrics(){latest=null;refreshMetrics?.Invoke();}
    void ShowMetrics(VideoMetrics? m){
        if(m==null)return;
        latest=m;
        if(retry!=null&&!testing&&!directSession&&m.Bandwidth>0&&++observations>10){
            if(estimates.Count==90)estimates.Dequeue();
            estimates.Enqueue(m.Bandwidth);
        }
        refreshMetrics?.Invoke();
    }
    void OpenMetrics(object sender,RoutedEventArgs e){
        if(metricsWindow!=null){metricsWindow.Activate();return;}
        var pane=new StackPanel{Margin=new Thickness(24)};
        var window=new Window{Owner=this,Title="Estatísticas",Background=Background,Foreground=Foreground,
            Width=458,MinWidth=360,MaxHeight=SystemParameters.WorkArea.Height-32,SizeToContent=SizeToContent.Height,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,
            Content=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=pane}};
        TextBlock Row(double size,string color){
            var block=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=size,Foreground=Ink(color),Margin=new Thickness(0,4,0,5)};
            pane.Children.Add(block);
            return block;
        }
        var title=Row(14,"#CBB7FF");
        var format=Row(22,"#FFFFFF");format.FontWeight=FontWeights.SemiBold;
        var fields=Enumerable.Range(0,6).Select(_=>Row(14,"#E4E0F1")).ToArray();
        var hint=Row(14,"#CEBBFF");
        var copy=new Button{Style=(Style)FindResource(typeof(Button)),Tag="\uE8C8",Content="Copiar relatório",Margin=new Thickness(0,16,0,6)};
        copy.Click+=(_,_)=>{
            if(latest==null)return;
            try{Clipboard.SetText(latest.Report);copy.Content="Relatório copiado";}
            catch(ExternalException){copy.Content="Tentar copiar novamente";}
        };
        pane.Children.Add(copy);
        Row(12,"#B4B3C6").Text="Só métricas e versão do app. Sem nome do jogo, endereço IP, código ou link. RTT mede a ida e volta até o outro ponto da conexão.";
        refreshMetrics=()=>{
            var m=latest;
            title.Text=m?.Role??"ScreenShare P2P";
            format.Text=m?.Format??"Aguardando uma sessão";
            string?[] values=[m?.Rate,m?.Fps,m?.Network,m?.Loss,m?.Freezes,m?.Encode];
            for(int i=0;i<fields.Length;i++){
                fields[i].Text=values[i]??"";
                fields[i].Visibility=string.IsNullOrEmpty(values[i])?Visibility.Collapsed:Visibility.Visible;
            }
            hint.Text=m?.Hint??"As métricas aparecem durante o teste local, a transmissão ou a reprodução.";
            copy.IsEnabled=m!=null;
        };
        refreshMetrics();
        window.Closed+=(_,_)=>{metricsWindow=null;refreshMetrics=null;};
        metricsWindow=window;
        window.Show();
    }
}
