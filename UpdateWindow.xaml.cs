using System.Windows;
using System.Windows.Input;
using System.Windows.Automation;
using System.Windows.Media;

namespace ScreenShare;

public partial class UpdateWindow : Window {
    enum Step { Check, Offer, Download, Verify, Retry, Done }
    Step step;
    Updates.Release? release;
    readonly CancellationTokenSource lifetime=new();
    bool closed;
    static string SizeText(long bytes)=>$"{bytes/1_000_000d:N1} MB";

    public UpdateWindow(){
        InitializeComponent();
        Landscape.Background=Scenery.Create();
        Current.Text=Updates.Label;
        ShowStep(Step.Check,"Buscando atualizações…","Consultando as versões disponíveis no GitHub.");
        Loaded+=async (_,_)=>{if(step==Step.Check)await Check();};
        PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){e.Handled=true;Close();}};
        Closing+=(_,_)=>{closed=true;lifetime.Cancel();};
        Closed+=(_,_)=>lifetime.Dispose();
    }

    void DragHeader(object sender,MouseButtonEventArgs e){
        if(!e.Handled&&e.LeftButton==MouseButtonState.Pressed)DragMove();
    }
    void DismissClick(object sender,RoutedEventArgs e)=>Close();

    void ShowStep(Step next,string heading,string description){
        step=next;
        Heading.Text=heading;
        Description.Text=description;
        bool transfer=next is Step.Download or Step.Verify;
        bool showVersion=release!=null&&next!=Step.Done;
        Versions.Visibility=showVersion||next==Step.Done?Visibility.Visible:Visibility.Collapsed;
        Arrow.Visibility=Badge.Visibility=SizeLabel.Visibility=showVersion?Visibility.Visible:Visibility.Collapsed;
        if(showVersion){
            Target.Text=Updates.Format(release!.Number);
            SizeLabel.Text=release.Size>0?SizeText(release.Size):"";
        }
        Meter.Visibility=transfer?Visibility.Visible:Visibility.Collapsed;
        Later.Visibility=next==Step.Done?Visibility.Collapsed:Visibility.Visible;
        System.Windows.Controls.Grid.SetColumnSpan(Later,transfer||next==Step.Check?2:1);
        System.Windows.Controls.Grid.SetColumn(Primary,next==Step.Done?0:1);
        System.Windows.Controls.Grid.SetColumnSpan(Primary,next==Step.Done?2:1);
        Primary.Margin=next==Step.Done?new Thickness(0):new Thickness(12,0,0,0);
        Later.Content=next==Step.Offer?"Agora não":next==Step.Retry?"Fechar":"Cancelar";
        Primary.Visibility=transfer||next==Step.Check?Visibility.Collapsed:Visibility.Visible;
        (Glyph.Text,ActionText.Text)=next switch {
            Step.Offer=>("\uE896","Baixar e reiniciar"),
            Step.Retry=>("\uE72C","Tentar novamente"),
            _=>("\uE73E","Concluir")
        };
        AutomationProperties.SetName(Primary,ActionText.Text);
    }

    async Task Check(){
        release=null;
        ShowStep(Step.Check,"Buscando atualizações…","Consultando as versões disponíveis no GitHub.");
        try{
            var found=await Updates.Find(lifetime.Token);
            if(!closed)Offer(found);
        }catch(Exception e){if(!closed)Failed(e);}
    }
    internal void Offer(Updates.Release? found){
        release=found;
        if(release==null)
            ShowStep(Step.Done,"Tudo atualizado","Você já está usando a versão mais recente do ScreenShare.");
        else
            ShowStep(Step.Offer,"Atualização disponível",
                "O ScreenShare vai verificar a assinatura do arquivo e reiniciar. Suas preferências serão mantidas.");
    }

    internal void RenderProgress(Updates.Transfer info){
        if(closed)return;
        if(info.Verifying){
            ShowStep(Step.Verify,"Verificando a assinatura…","Conferindo a versão e a integridade do arquivo antes de reiniciar.");
        }else if(step!=Step.Download){
            ShowStep(Step.Download,"Baixando atualização…","O aplicativo vai reiniciar após a verificação do arquivo.");
        }
        long total=info.Total??release?.Size??0;
        Bar.Value=total>0?Math.Clamp(100d*info.Received/total,0,100):0;
        Amount.Text=SizeText(info.Received)+(total>0?" de "+SizeText(total):"");
        Percent.Text=total>0?$"{Math.Floor(Bar.Value)}%":"";
    }

    void Failed(Exception e){
        bool downloading=release!=null;
        ShowStep(Step.Retry,downloading?"Não foi possível atualizar":"Não foi possível buscar atualizações",
            e is Notice?e.Message:downloading?
            "A versão atual foi mantida. Confira a conexão e a permissão de gravação na pasta do aplicativo.":
            "Confira a conexão com a internet e tente novamente.");
    }

    async void PrimaryClick(object sender,RoutedEventArgs args){
        if(step==Step.Done){Close();return;}
        if(step==Step.Retry){await Check();return;}
        if(step!=Step.Offer||release==null)return;
        RenderProgress(new(0,release.Size));
        try{
            var progress=new Progress<Updates.Transfer>(p=>{
                if(step is Step.Download or Step.Verify)RenderProgress(p);
            });
            await Updates.Install(release,progress,lifetime.Token);
            if(!closed)DialogResult=true;
        }catch(Exception e){if(!closed)Failed(e);}
    }

    internal static void ApplyError(){
        var dialog=new UpdateWindow{ShowInTaskbar=true,WindowStartupLocation=WindowStartupLocation.CenterScreen};
        dialog.ShowStep(Step.Done,"Não foi possível reiniciar",
            "Feche outras cópias do ScreenShare e confira a permissão de gravação na pasta do aplicativo antes de tentar de novo.");
        dialog.Versions.Visibility=Visibility.Collapsed;
        dialog.ShowDialog();
    }
}
