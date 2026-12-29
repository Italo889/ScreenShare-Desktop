using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ScreenShare;
static class Updates
{
    const string Repo="Italo889/ScreenShare-Desktop";
    const string Asset="ScreenShare.exe";
    const int Limit=180*1024*1024;
    static readonly Version Current=Assembly.GetExecutingAssembly().GetName().Version!;
    internal static string Label=>$"{Current.Major}.{Current.Minor}.{Current.Build} beta {Current.Revision}";
    internal record Release(string Tag,Version Number);
    static readonly HttpClient Http=new(){Timeout=TimeSpan.FromMinutes(3)};
    static Updates(){Http.DefaultRequestHeaders.UserAgent.ParseAdd("ScreenShare-Desktop/"+Current);}
    internal static Version? Parse(string tag){
        var m=Regex.Match(tag,@"^v([0-9]{1,4}\.[0-9]{1,4}\.[0-9]{1,4})-beta\.([0-9]{1,4})\z");
        return m.Success&&Version.TryParse(m.Groups[1].Value+"."+m.Groups[2].Value,out var v)?v:null;
    }
    internal static async Task<Release?> Find(){
        using var timeout=new CancellationTokenSource(15000);
        using var doc=JsonDocument.Parse(await Http.GetByteArrayAsync($"https://api.github.com/repos/{Repo}/releases?per_page=30",timeout.Token));
        Release? best=null;
        foreach(var item in doc.RootElement.EnumerateArray()){
            if(item.GetProperty("draft").GetBoolean())continue;
            var tag=item.GetProperty("tag_name").GetString()??"";
            var v=Parse(tag);
            if(v==null||v<=(best?.Number??Current))continue;
            var names=item.GetProperty("assets").EnumerateArray().Select(a=>a.GetProperty("name").GetString()).ToArray();
            if(names.Contains(Asset)&&names.Contains(Asset+".sig"))best=new(tag,v);
        }
        return best;
    }
    internal static async Task<int> CheckCli(){
        try{var r=await Find();Console.WriteLine(r?.Tag??"current");return r==null?0:10;}catch{return 1;}
    }
    static async Task Download(string url,string dest,long limit){
        using var ct=new CancellationTokenSource(TimeSpan.FromMinutes(4));
        using var r=await Http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,ct.Token);
        r.EnsureSuccessStatusCode();
        if(r.Content.Headers.ContentLength>limit)throw new Notice("Tamanho inválido.");
        using var input=await r.Content.ReadAsStreamAsync(ct.Token);
        await using var output=new FileStream(dest,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        byte[] buffer=new byte[81920];int n;
        while((n=await input.ReadAsync(buffer,ct.Token))!=0){
            if(output.Length+n>limit)throw new Notice("Tamanho inválido.");
            await output.WriteAsync(buffer.AsMemory(0,n),ct.Token);
        }
    }
    static Version FileNumber(string path){
        var v=FileVersionInfo.GetVersionInfo(path);
        return new Version(v.FileMajorPart,v.FileMinorPart,v.FileBuildPart,v.FilePrivatePart);
    }
    static void Verify(string file,string sig,Version expected){
        using var key=ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(ReleaseKey.Public),out _);
        using var stream=File.OpenRead(file);
        if(!key.VerifyData(stream,File.ReadAllBytes(sig),HashAlgorithmName.SHA256)||FileNumber(file)!=expected)
            throw new Notice("Assinatura ou versão inválida. A versão atual foi preservada.");
    }
    internal static async Task Install(Release release){
        if(release.Number<=Current||Parse(release.Tag)!=release.Number)throw new Notice("Versão inválida.");
        var dir=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,".update-"+Guid.NewGuid().ToString("N"))).FullName;
        var path=Path.Combine(dir,Asset);
        string url=$"https://github.com/{Repo}/releases/download/{release.Tag}/{Asset}";
        await Download(url+".sig",path+".sig",128);
        await Download(url,path,Limit);
        using var locked=File.OpenRead(path);
        Verify(path,path+".sig",release.Number);
        var start=new ProcessStartInfo(path){UseShellExecute=false,WorkingDirectory=dir};
        start.ArgumentList.Add("--apply");start.ArgumentList.Add(Environment.ProcessId.ToString());
        start.ArgumentList.Add(Path.GetFileName(Environment.ProcessPath!));
        if(Process.Start(start)==null)throw new Notice("Falha ao iniciar a atualização.");
    }
    internal static int Apply(string[] args){
        try{
            var dir=new DirectoryInfo(AppContext.BaseDirectory);
            if(args.Length!=3||dir.Parent==null||!Regex.IsMatch(dir.Name,@"^\.update-[0-9a-f]{32}$")||
                args[2]!=Path.GetFileName(args[2])||!args[2].EndsWith(".exe",StringComparison.OrdinalIgnoreCase))return 2;
            var self=Environment.ProcessPath!;
            var dest=Path.Combine(dir.Parent.FullName,args[2]);
            Verify(self,self+".sig",Current);
            if(FileNumber(dest)>=Current||FileVersionInfo.GetVersionInfo(dest).ProductName!="ScreenShare Desktop")return 3;
            try{
                using var parent=Process.GetProcessById(int.Parse(args[1]));
                if(!string.Equals(parent.MainModule?.FileName,dest,StringComparison.OrdinalIgnoreCase)||!parent.WaitForExit(20000))return 4;
            }catch(ArgumentException){}catch(InvalidOperationException){}
            string temp=Path.Combine(dir.FullName,"ready.exe");
            File.Copy(self,temp);
            Verify(temp,self+".sig",Current);
            string backup=dest+".bak";
            File.Replace(temp,dest,backup);
            try{
                using var app=Process.Start(new ProcessStartInfo(dest){UseShellExecute=false,WorkingDirectory=dir.Parent.FullName});
                if(app==null||app.WaitForExit(2000)&&app.ExitCode!=0)throw new IOException();
            }catch{
                File.Replace(backup,dest,null);
                Process.Start(new ProcessStartInfo(dest){UseShellExecute=false,WorkingDirectory=dir.Parent.FullName});
                throw;
            }
            return 0;
        }catch{
            System.Windows.MessageBox.Show("Falha ao aplicar a atualização. Verifique a pasta de instalação.","ScreenShare");
            return 1;
        }
    }
}
