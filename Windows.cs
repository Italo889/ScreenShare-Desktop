using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace ScreenShare;

record Target(long Handle,uint Pid,string Title,string Class,string Exe)
{
    static string Escape(string s)=>s.Replace("#","#22").Replace(":","#3A");
    public string Key=>$"{Escape(Title)}:{Escape(Class)}:{Escape(Exe)}";
    public string Label=>$"{Title}   ·   {Exe}";
    public override string ToString()=>Label;
    delegate bool Callback(nint window,nint param);
    [DllImport("user32")] static extern bool EnumWindows(Callback callback,nint p);
    [DllImport("user32")] static extern bool IsWindowVisible(nint h);
    [DllImport("user32")] static extern bool IsIconic(nint h);
    [DllImport("user32")] static extern bool ShowWindowAsync(nint h,int command);
    internal bool Minimized=>IsIconic((nint)Handle);
    public void RequestRestore()
    {
        if(Minimized && GetWindowThreadProcessId((nint)Handle,out uint current)!=0 && current==Pid)
            ShowWindowAsync((nint)Handle,9); // SW_RESTORE
    }
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint h,out uint id);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetWindowText(nint h,StringBuilder s,int max);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetClassName(nint h,StringBuilder s,int max);
    static string Text(nint h) {var s=new StringBuilder(1024);GetWindowText(h,s,s.Capacity);return s.ToString();}
    public bool SameWindow(Target other)=>Handle==other.Handle && Pid==other.Pid &&
        Class==other.Class && string.Equals(Exe,other.Exe,StringComparison.OrdinalIgnoreCase);
    public void CheckWindow()
    {
        var h=(nint)Handle;
        if(GetWindowThreadProcessId(h,out uint pid)==0 || pid!=Pid)
            throw new Notice("A janela foi fechada ou recriada. Atualize a lista e escolha a janela novamente.");
        if(IsIconic(h))throw new Notice("A janela está minimizada. Restaure-a e tente de novo. Pode deixá-la atrás do ScreenShare.");
        if(!IsWindowVisible(h))throw new Notice("A janela está oculta. Abra a janela principal do aplicativo e tente novamente.");
        var cls=new StringBuilder(512);
        if(GetClassName(h,cls,cls.Capacity)==0 || cls.ToString()!=Class)
            throw new Notice("A janela foi substituída. Selecione a janela novamente.");
    }
    // OBS resolves a WGC source by its current title, including minimized windows.
    // Only refresh the caption of this exact HWND. Never pick another tab/process by name.
    public Target Resolve()
    {
        CheckWindow();
        var h=(nint)Handle;
        var title=Text(h);
        if(string.IsNullOrWhiteSpace(title)||title.Length>=1023)throw new Notice("Título indisponível. Aguarde a janela terminar de abrir.");
        bool duplicate=false;
        EnumWindows((other,_)=>{
            if(other!=h && IsWindowVisible(other) && string.Equals(Text(other),title,StringComparison.OrdinalIgnoreCase))
                duplicate=true;
            return !duplicate;
        },0);
        if(duplicate)throw new Notice("Há duas janelas com o mesmo título. Feche ou renomeie uma delas e tente de novo.");
        CheckWindow();
        return this with {Title=title};
    }
    public bool CaptionUnchanged()=>Text((nint)Handle)==Title;
    public static Target[] List(bool includeOwn=false)
    {
        var windows=new List<Target>();
        EnumWindows((h,_)=>{
            if(!IsWindowVisible(h) || IsIconic(h)) return true;
            string title=Text(h);
            if(string.IsNullOrWhiteSpace(title) || title.Length>=1023) return true;
            GetWindowThreadProcessId(h,out uint pid);
            if(pid==0 || !includeOwn && pid==Environment.ProcessId) return true;
            try {
                using var process=Process.GetProcessById((int)pid);
                var exe=process.ProcessName+".exe";
                var cls=new StringBuilder(512);GetClassName(h,cls,512);
                if(cls.ToString() is not ("Progman" or "Shell_TrayWnd" or "WorkerW"))
                    windows.Add(new(h,pid,title,cls.ToString(),exe));
            } catch(Exception) { /* Inaccessible or exited process. */ }
            return true;
        },0);
        return windows.OrderBy(t=>t.Title).ToArray();
    }
}
