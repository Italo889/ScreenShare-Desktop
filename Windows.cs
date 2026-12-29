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
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint h,out uint id);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetWindowText(nint h,StringBuilder s,int max);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetClassName(nint h,StringBuilder s,int max);
    static string Text(nint h) {var s=new StringBuilder(1024);GetWindowText(h,s,s.Capacity);return s.ToString();}
    public bool Current()
    {
        var h=(nint)Handle;
        return IsWindowVisible(h) && GetWindowThreadProcessId(h,out uint pid)!=0 && pid==Pid && Text(h)==Title;
    }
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
        return windows.GroupBy(t=>t.Title,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()==1)
            .Select(g=>g.First()).OrderBy(t=>t.Title).ToArray();
    }
}
