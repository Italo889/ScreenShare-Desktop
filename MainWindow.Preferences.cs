using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Forms=System.Windows.Forms;

namespace ScreenShare;

internal sealed record Preferences {
    public int Mode {get;init;}=-1;
    public int? Layer {get;init;}
    public bool Audio {get;init;}
    public bool Multi {get;init;}
    public bool Eco {get;init;}
    public double Volume {get;init;}=80;
    public bool Tray {get;init;}=true;
    public bool Approval {get;init;}
    public bool DirectLayers {get;init;}
    public bool Detail {get;init;}
    public bool Automatic {get;init;}
    public bool AllowDirect {get;init;}
    public int EstimatedKbps {get;init;}
    public DateTimeOffset Observed {get;init;}
    public string Alias {get;init;}="";
    public string[] Keys {get;init;}=["F11","Ctrl+Shift+P","Ctrl+Shift+M","Ctrl+Shift+L"];
    public static Preferences Load(string path){
        try{
            var p=JsonSerializer.Deserialize<Preferences>(File.ReadAllText(path));
            if(p!=null)return p with{
                Alias=p.Alias is {Length:<=32}?p.Alias:"",
                Layer=p.Layer is >=0 and <=3?p.Layer:null,
                Keys=p.Keys is {Length:4} && p.Keys.All(k=>k is {Length:>0 and <=40})?p.Keys:new Preferences().Keys
            };
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or JsonException){}
        return new();
    }
    public void Save(string path){
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllText(temp,JsonSerializer.Serialize(this));
        File.Move(temp,path,true);
    }
}

public partial class MainWindow {
    Preferences preferences=new();
    string? preferencesFile;
    int? preferredLayer;
    Forms.NotifyIcon? trayIcon;
    bool floating;
    Rect priorBounds;
    WindowState priorState,lastNormal;
    bool inTray;
    readonly Dictionary<string,string> guests=[];

    internal void EnableDesktopFeatures(){
        preferencesFile=Path.Combine(EngineHost.Root,".local","preferences.json");
        preferences=Preferences.Load(preferencesFile);
        if(preferences.Mode>=0&&preferences.Mode<Modes.Items.Count){
            Audio.IsChecked=preferences.Audio;
            Layers.IsChecked=preferences.Multi;
            Eco.IsChecked=preferences.Eco;
            Volume.Value=Math.Clamp(preferences.Volume,0,100);
            Modes.SelectedIndex=preferences.Mode;
            preferredLayer=preferences.Layer;
            ShowProfile();
        }
        SuggestProfile();
        RefreshPrivacy();
        StateChanged+=MinimizeToTray;
        ContentRendered+=CheckStartupUpdate;
        Activated+=(_,_)=>ScheduleUpdateOffer();
        Closed+=(_,_)=>startupUpdate.Cancel();
        // Save before closing the UI, including when the updater takes over.
        Closing+=(_,args)=>{if(!args.Cancel)SavePreferences();};
        Closed+=(_,_)=>RemoveIcon();
    }
    void RefreshPrivacy(){
        PreferencesButton.ToolTip=preferences.Approval?"Preferências · Aprovação de entrada ativa":"Preferências e atalhos";
        PreferencesButton.BorderBrush=Ink(preferences.Approval?"#AA86FF":"#383746");
        Start.ToolTip=preferences.Approval?"Cada espectador precisa de aprovação.":"Quem tiver o link poderá assistir.";
        castHint=preferences.Approval?"Aprovação ativa. Confirme a referência com o visitante antes de permitir a entrada.":"Qualquer pessoa com o link pode assistir. A transmissão usa a cota do Cloudflare SFU.";
        if(CastPage.IsVisible||CastPage.Visibility==Visibility.Visible)FootHint.Text=castHint;
    }
    bool SavePreferences(){
        preferences=preferences with {Mode=Modes.SelectedIndex,Audio=Audio.IsChecked==true,Multi=Layers.IsChecked==true,
            Eco=Eco.IsChecked==true,Volume=Volume.Value,Layer=preferredLayer};
        if(preferencesFile==null)return true;
        try{preferences.Save(preferencesFile);return true;}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){return false;}
    }
    void MinimizeToTray(object? sender,EventArgs e){
        if(inTray)return;
        if(WindowState!=WindowState.Minimized){lastNormal=WindowState;return;}
        if(!preferences.Tray||trayIcon!=null||closing)return;
        try{
            using var stream=Application.GetResourceStream(new Uri("pack://application:,,,/Assets/ScreenShare.ico")).Stream;
            trayIcon=new Forms.NotifyIcon{Text=TrayText,Icon=new System.Drawing.Icon(stream,32,32),ContextMenuStrip=new Forms.ContextMenuStrip()};
            trayIcon.ContextMenuStrip.Items.Add("Abrir ScreenShare",null,(_,_)=>Dispatcher.BeginInvoke(RestoreTray));
            trayIcon.ContextMenuStrip.Items.Add("Sair",null,(_,_)=>Dispatcher.BeginInvoke(Close));
            trayIcon.MouseClick+=(_,a)=>{if(a.Button==Forms.MouseButtons.Left)Dispatcher.BeginInvoke(RestoreTray);};
            trayIcon.Visible=true;
            inTray=true;
            Hide();
        }catch{inTray=false;RemoveIcon();}
    }
    void RemoveIcon(){
        if(trayIcon==null)return;
        trayIcon.Visible=false;
        trayIcon.ContextMenuStrip?.Dispose();trayIcon.Icon?.Dispose();trayIcon.Dispose();trayIcon=null;
    }
    void RestoreTray(){
        if(trayIcon==null||closing)return;
        RemoveIcon();inTray=false;Show();WindowState=lastNormal;Activate();
    }
    void FloatClick(object sender,RoutedEventArgs e)=>ToggleFloat();
    void ToggleFloat(){
        if(fullscreen)ToggleFull();
        floating=!floating;
        if(floating){
            priorState=WindowState;WindowState=WindowState.Normal;
            priorBounds=new Rect(Left,Top,Width,Height);
            MinWidth=290;MinHeight=200;
            Width=420;Height=304;
            var area=SystemParameters.WorkArea;
            Left=area.Right-Width-16;Top=area.Bottom-Height-16;
        }else{
            WindowState=WindowState.Normal;
            MinWidth=494;MinHeight=490;
            Left=priorBounds.Left;Top=priorBounds.Top;Width=priorBounds.Width;Height=priorBounds.Height;
            if(inTray)lastNormal=priorState;
            else WindowState=priorState;
        }
        Topmost=floating;
        FloatBar.Visibility=floating?Visibility.Visible:Visibility.Collapsed;
        TopBar.Visibility=PlayerBar.Visibility=floating?Visibility.Collapsed:Visibility.Visible;
        Grid.SetRow(WatchScreen,floating?0:1);
        Grid.SetRowSpan(WatchScreen,floating?3:2);
    }
    static string? KeyName(KeyEventArgs e){
        var key=e.Key==Key.System?e.SystemKey:e.Key;
        var mods=Keyboard.Modifiers;
        if((mods&ModifierKeys.Windows)!=0||key==Key.F4&&mods.HasFlag(ModifierKeys.Alt))return null;
        if(key is not (>=Key.F1 and <=Key.F24) &&
          (key is not (>=Key.A and <=Key.Z or >=Key.D0 and <=Key.D9)||
          (mods&(ModifierKeys.Control|ModifierKeys.Alt))==0))return null;
        return new KeyGestureConverter().ConvertToInvariantString(new KeyGesture(key,mods));
    }
    void Shortcut(object sender,KeyEventArgs e){
        if(e.IsRepeat)return;
        if(e.Key==Key.Escape&&(fullscreen||floating)){ToggleFull();e.Handled=true;return;}
        if(KeyName(e) is not string name)return;
        switch(Array.IndexOf(preferences.Keys,name)){
            case 0 when viewStop!=null:ToggleFull();break;
            case 1 when viewStop!=null:ToggleFloat();break;
            case 2 when viewStop!=null:MuteClick(this,e);break;
            case 3 when CastPage.IsVisible&&CopySaved.IsEnabled:CopySavedClick(this,e);break;
            default:return;
        }
        e.Handled=true;
    }
    void OpenPreferences(object sender,RoutedEventArgs e){
        var panel=new StackPanel{Margin=new Thickness(24,16,24,20)};
        var dialog=new Window{Owner=this,Title="Preferências",Width=452,SizeToContent=SizeToContent.Height,
            MaxHeight=SystemParameters.WorkArea.Height-32,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,Background=Background,Foreground=Foreground,FontSize=14,
            Content=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=panel}};
        TextBlock Label(string text,int size=14){
            var label=new TextBlock{Text=text,FontSize=size,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,8)};
            panel.Children.Add(label);return label;
        }
        CheckBox Switch(string text,string note,bool value){
            var box=new CheckBox{Content=text,Tag=note,IsChecked=value,Template=(ControlTemplate)FindResource("Switch"),Margin=new Thickness(0,6,0,12)};
            panel.Children.Add(box);return box;
        }
        Label("Vídeo",19);
        var auto=Switch("Escolha automática do perfil","Usa o hardware e a banda observada na sessão anterior. A escolha manual tem prioridade.",preferences.Automatic);
        var gpu=Switch("GPU nas três qualidades · Experimental","Requer três codificadores simultâneos. Faça um teste local antes de transmitir.",preferences.DirectLayers);
        var detail=Switch("Detalhes em movimento · Experimental","Pode aumentar o uso de GPU. Deixe desligado em PCs modestos.",preferences.Detail);
        Label("Privacidade e janela",19);
        var gate=Switch("Aprovar espectadores · Experimental","Exige servidor compatível. A sala só abre se ele confirmar a aprovação.",preferences.Approval);
        var peer=Switch("P2P ao atingir a cota · Experimental","Uma camada e um espectador por link. O outro PC poderá ver seu IP. Exige aprovação de entrada.",preferences.AllowDirect);
        peer.Checked+=(_,_)=>gate.IsChecked=true;
        gate.Unchecked+=(_,_)=>peer.IsChecked=false;
        var tray=Switch("Minimizar para a bandeja","Clique no ícone perto do relógio para voltar.",preferences.Tray);
        Label("Nome ao pedir entrada (opcional)");
        var alias=new TextBox{Text=preferences.Alias,MaxLength=32,Padding=new Thickness(10,7,10,7),Foreground=Foreground,
            Background=Ink("#191923"),BorderBrush=Ink("#4C475D"),CaretBrush=Brushes.White,Margin=new Thickness(0,0,0,12)};
        panel.Children.Add(alias);
        Label("Atalhos no aplicativo",19);
        var hint=Label("Clique em um atalho e pressione a nova combinação.",13);
        hint.Foreground=Ink("#BFBBD4");
        string[] names=["Tela cheia","Janela flutuante","Silenciar ou ativar som","Copiar link"];
        var keys=preferences.Keys.ToArray();
        var buttons=new List<Button>();
        for(int i=0;i<names.Length;i++){
            int index=i;
            var row=new DockPanel{Margin=new Thickness(0,3,0,3)};
            var button=new Button{Content=keys[i],Style=(Style)FindResource(typeof(Button)),Height=34,Width=160,FontSize=13};
            button.Click+=(_,_)=>{button.Focus();button.Content="Pressione as teclas…";};
            button.LostKeyboardFocus+=(_,_)=>button.Content=keys[index];
            button.PreviewKeyDown+=(_,a)=>{
                if(a.Key is Key.Tab or Key.Escape or Key.Enter or Key.Space)return;
                if(a.SystemKey==Key.F4)return;
                a.Handled=true;
                var name=KeyName(a);
                if(name==null){hint.Text="Use F1 a F24 ou Ctrl/Alt com letra ou número.";return;}
                if(keys.Where((_,n)=>n!=index).Contains(name)){hint.Text="Essa combinação já está em uso.";return;}
                keys[index]=name;button.Content=name;hint.Text="Atalho alterado. Clique em Salvar para confirmar.";
            };
            buttons.Add(button);DockPanel.SetDock(button,Dock.Right);row.Children.Add(button);
            row.Children.Add(new TextBlock{Text=names[i],VerticalAlignment=VerticalAlignment.Center});
            panel.Children.Add(row);
        }
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};
        var reset=new Button{Style=(Style)FindResource(typeof(Button)),Content="Restaurar atalhos",FontSize=13,Margin=new Thickness(0,0,8,0)};
        reset.Click+=(_,_)=>{keys=new Preferences().Keys;for(int i=0;i<keys.Length;i++)buttons[i].Content=keys[i];};
        var save=new Button{Style=(Style)FindResource(typeof(Button)),Content="Salvar",Tag="\uE74E",Background=(Brush)FindResource("Primary"),IsDefault=true};
        save.Click+=(_,_)=>{
            preferences=preferences with{Alias=alias.Text.Trim(),Approval=gate.IsChecked==true,Tray=tray.IsChecked==true,Keys=keys,
                DirectLayers=gpu.IsChecked==true,Detail=detail.IsChecked==true,Automatic=auto.IsChecked==true,
                AllowDirect=peer.IsChecked==true&&gate.IsChecked==true};
            SuggestProfile();
            RefreshPrivacy();
            if(!SavePreferences())MessageBox.Show(dialog,"Preferências aplicadas só nesta sessão. Verifique as permissões da pasta.");
            dialog.Close();
        };
        dialog.PreviewKeyDown+=(_,a)=>{if(a.Key==Key.Escape)dialog.Close();};
        actions.Children.Add(reset);actions.Children.Add(save);panel.Children.Add(actions);
        dialog.ShowDialog();
    }
    void ShowAudience(Status status){
        AllowEntry.IsEnabled=!status.Direct||!(status.Started||status.Viewers>0);
        AllowEntry.ToolTip=AllowEntry.IsEnabled?null:"A vaga do P2P está ocupada.";
        Audience.Visibility=status.Viewers.HasValue?Visibility.Visible:Visibility.Collapsed;
        if(status.Viewers is not int count)return;
        var seconds=status.Remaining;
        Audience.Foreground=Ink(seconds<=900?"#FFD18A":"#E2D6FF");
        var remaining=seconds is not double s?"":s<60?"menos de 1 min":$"{(int)s/3600}h {(int)s/60%60:00} min";
        Audience.Text=$"{count} "+(count==1?"espectador":"espectadores")+
            (remaining.Length>0?"   ·   SFU restante hoje "+remaining:"");
    }
    string TrayText=>guests.Count>0?$"ScreenShare P2P · Pedidos de entrada ({guests.Count})":"ScreenShare P2P";
    void ShowGuest(Status status){
        if(status.AdmissionId is not {Length:32} id)return;
        if(status.Guest==null)guests.Remove(id);else guests[id]=status.Guest;
        if(directSession&&guests.Count==0&&latest==null)AllowEntry.IsEnabled=true;
        if(trayIcon!=null)trayIcon.Text=TrayText;
        GateCard.Visibility=guests.Count==0?Visibility.Collapsed:Visibility.Visible;
        if(guests.Count==0)return;
        var guest=guests.First();
        GateTitle.Text=(directSession?"P2P · ":"Entrada · ")+guest.Key[..4].ToUpperInvariant()+(guests.Count>1?$" (+{guests.Count-1})":"");
        GuestName.Text=guest.Value;
    }
    void AllowGuest(object sender,RoutedEventArgs e)=>Respond(true);
    void RejectGuest(object sender,RoutedEventArgs e)=>Respond(false);
    async void Respond(bool allow){
        if(guests.Count==0||child==null||stopping||!GateCard.IsEnabled)return;
        var id=guests.First().Key;
        var engine=child;
        try{
            GateCard.IsEnabled=false;
            if(directSession&&allow)AllowEntry.IsEnabled=false;
            await engine.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new Decision(id,allow)));
            await engine.StandardInput.FlushAsync();
        }catch(Exception ex)when(ex is IOException or InvalidOperationException){}
        finally{GateCard.IsEnabled=true;}
    }
}
