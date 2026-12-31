using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ScreenShare;

// Owned by the main window. All state changes run on its dispatcher.
internal sealed class StartupUpdate
{
    bool started;
    CancellationTokenSource? request;
    Updates.Release? pending;
    internal bool HasOffer=>pending!=null;

    internal async Task CheckOnce(Func<CancellationToken,Task<Updates.Release?>> find){
        if(started)return;
        started=true;
        using var cancel=new CancellationTokenSource();
        request=cancel;
        try{
            var result=await find(cancel.Token);
            if(!cancel.IsCancellationRequested)pending=result;
        }catch(Exception e)when(e is HttpRequestException or OperationCanceledException or IOException
                                 or JsonException or KeyNotFoundException or InvalidOperationException
                                 or FormatException){
            // The manual dialog still offers error details and a retry.
        }finally{request=null;}
    }

    internal Updates.Release? TakeIfReady(bool foreground,bool busy){
        if(!foreground||busy)return null;
        var release=pending;
        pending=null;
        return release;
    }

    internal void Cancel(){
        started=true;
        pending=null;
        request?.Cancel();
    }
}

static class Updates
{
    const string Repo="Italo889/ScreenShare-Desktop";
    const string Asset="ScreenShare.exe";
    const int Limit=180*1024*1024;
    static readonly Version Current=Assembly.GetExecutingAssembly().GetName().Version!;
    internal static string Format(Version v)=>$"{v.Major}.{v.Minor}.{v.Build} beta {v.Revision}";
    internal static string Label=>Format(Current);
    internal record Release(string Tag,Version Number,long Size=0);
    internal readonly record struct Transfer(long Received,long? Total,bool Verifying=false);
    static readonly HttpClient Http=new(){Timeout=TimeSpan.FromMinutes(3)};
    static Updates(){Http.DefaultRequestHeaders.UserAgent.ParseAdd("ScreenShare-Desktop/"+Current);}
    internal static Version? Parse(string tag){
        var m=Regex.Match(tag,@"^v([0-9]{1,4}\.[0-9]{1,4}\.[0-9]{1,4})-beta\.([0-9]{1,4})\z");
        return m.Success&&Version.TryParse(m.Groups[1].Value+"."+m.Groups[2].Value,out var v)?v:null;
    }
    internal static async Task<Release?> Find(CancellationToken cancel=default){
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(15000);
        using var doc=JsonDocument.Parse(await Http.GetByteArrayAsync($"https://api.github.com/repos/{Repo}/releases?per_page=30",timeout.Token).ConfigureAwait(false));
        Release? best=null;
        foreach(var item in doc.RootElement.EnumerateArray()){
            if(item.GetProperty("draft").GetBoolean())continue;
            var tag=item.GetProperty("tag_name").GetString()??"";
            var v=Parse(tag);
            if(v==null||v<=(best?.Number??Current))continue;
            long size=0;bool signed=false;
            foreach(var asset in item.GetProperty("assets").EnumerateArray()){
                if(asset.GetProperty("state").GetString()!="uploaded")continue;
                var name=asset.GetProperty("name").GetString();
                var length=asset.GetProperty("size").GetInt64();
                if(name==Asset)size=length;
                if(name==Asset+".sig"&&length==64)signed=true;
            }
            if(size is >0 and <=Limit&&signed)best=new(tag,v,size);
        }
        return best;
    }
    internal static async Task<int> CheckCli(){
        try{var r=await Find();Console.WriteLine(r?.Tag??"current");return r==null?0:10;}catch{return 1;}
    }
    static async Task Download(string url,string dest,long limit,CancellationToken cancel,IProgress<Transfer>? progress=null){
        using var ct=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        ct.CancelAfter(TimeSpan.FromMinutes(4));
        using var r=await Http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,ct.Token).ConfigureAwait(false);
        r.EnsureSuccessStatusCode();
        if(r.Content.Headers.ContentLength>limit)throw new Notice("Tamanho inválido.");
        using var input=await r.Content.ReadAsStreamAsync(ct.Token).ConfigureAwait(false);
        await using var output=new FileStream(dest,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        byte[] buffer=new byte[81920];int n;
        var clock=Stopwatch.StartNew();
        while((n=await input.ReadAsync(buffer,ct.Token).ConfigureAwait(false))!=0){
            if(output.Length+n>limit)throw new Notice("Tamanho inválido.");
            await output.WriteAsync(buffer.AsMemory(0,n),ct.Token).ConfigureAwait(false);
            if(progress!=null&&clock.ElapsedMilliseconds>=80){
                progress.Report(new(output.Length,r.Content.Headers.ContentLength));
                clock.Restart();
            }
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
    internal static async Task Install(Release release,IProgress<Transfer>? progress=null,CancellationToken cancel=default){
        if(release.Number<=Current||Parse(release.Tag)!=release.Number)throw new Notice("Versão inválida.");
        var dir=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,".update-"+Guid.NewGuid().ToString("N"))).FullName;
        var path=Path.Combine(dir,Asset);
        string url=$"https://github.com/{Repo}/releases/download/{release.Tag}/{Asset}";
        try{
            await Download(url+".sig",path+".sig",128,cancel);
            await Download(url,path,Limit,cancel,progress);
            using var locked=File.OpenRead(path);
            progress?.Report(new(locked.Length,locked.Length,true));
            await Task.Run(()=>Verify(path,path+".sig",release.Number),cancel);
            cancel.ThrowIfCancellationRequested();
            var start=new ProcessStartInfo(path){UseShellExecute=false,WorkingDirectory=dir};
            start.ArgumentList.Add("--apply");start.ArgumentList.Add(Environment.ProcessId.ToString());
            start.ArgumentList.Add(Path.GetFileName(Environment.ProcessPath!));
            using var process=Process.Start(start)??throw new Notice("Falha ao iniciar a atualização.");
        }catch{
            try{File.Delete(path);File.Delete(path+".sig");Directory.Delete(dir);}
            catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
            throw;
        }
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
            ReplaceAndRestart(self,dest,Current,exe=>{
                using var app=Process.Start(new ProcessStartInfo(exe){UseShellExecute=false,WorkingDirectory=dir.Parent.FullName});
                return app!=null&&(!app.WaitForExit(2000)||app.ExitCode==0);
            });
            return 0;
        }catch{
            return 1;
        }
    }
    internal static void ReplaceAndRestart(string source,string dest,Version expected,Func<string,bool> launch){
        string temp=Path.Combine(Path.GetDirectoryName(source)!,"ready.exe");
        File.Copy(source,temp);
        Verify(temp,source+".sig",expected);
        string backup=dest+".bak";
        File.Replace(temp,dest,backup);
        try{
            if(!launch(dest))throw new IOException();
        }catch{
            File.Replace(backup,dest,null);
            launch(dest);
            throw;
        }
    }
}
