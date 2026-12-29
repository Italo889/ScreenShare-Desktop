using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;

namespace ScreenShare;

// OBS locates its GPU probes relative to the executable, ignoring the plugin
// directory. Never run a probe dropped next to the download by another app.
internal static class EngineHost
{
    const string Name="ScreenShare.Engine.exe";
    static readonly HashSet<string> Probes=new(StringComparer.OrdinalIgnoreCase){
        "obs-nvenc-test.exe","obs-amf-test.exe","obs-qsv-test.exe"
    };
    static readonly DirectoryInfo Home=new(AppContext.BaseDirectory);
    public static bool Inside=>Path.GetFileName(Environment.ProcessPath)==Name &&
        Home.Name.StartsWith("engine-",StringComparison.Ordinal) && Home.Parent?.Name==".local";
    public static string Root=>Inside?Home.Parent!.Parent!.FullName:Home.FullName;
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("SingleFile","IL3000",
        Justification="An empty location identifies the self-contained bundle.")]
    public static bool Bundled=>typeof(EngineHost).Assembly.Location.Length==0;
    static void Check(DirectoryInfo dir){
        if((dir.Attributes&FileAttributes.ReparsePoint)!=0)throw new Notice("Pasta do motor redirecionada.");
    }
    public static bool IsProbe(string name)=>Probes.Contains(name);
    public static void CheckHost(DirectoryInfo dir){
        Check(dir.Parent!);
        Check(dir);
        foreach(var file in dir.EnumerateFileSystemInfos()){
            if((file.Attributes&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0 ||
               file.Name!=Name&&!IsProbe(file.Name))throw new Notice("Arquivo inesperado na pasta do motor. Use uma pasta nova.");
        }
    }
    public static string Prepare(){
        string exe=Environment.ProcessPath!;
        if(!Bundled||Inside)return exe;
        using var input=File.OpenRead(exe);
        var hash=SHA256.HashData(input);
        var local=Directory.CreateDirectory(Path.Combine(Root,".local"));
        Check(local);
        var dir=local.CreateSubdirectory("engine-"+Convert.ToHexString(hash));
        CheckHost(dir);
        var path=Path.Combine(dir.FullName,Name);
        if(!File.Exists(path)){
            input.Position=0;
            string temp=Path.Combine(local.FullName,Path.GetRandomFileName());
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write))input.CopyTo(output);
            try{File.Move(temp,path);}
            catch(IOException)when(File.Exists(path)){File.Delete(temp);}
        }
        using var cached=File.OpenRead(path);
        if(!SHA256.HashData(cached).AsSpan().SequenceEqual(hash))throw new Notice("Motor de captura alterado. Use uma pasta nova.");
        return path;
    }
    public static async Task<int> Diagnostic(string[] args){
        var start=new ProcessStartInfo(Prepare()){
            CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true
        };
        foreach(string arg in args)start.ArgumentList.Add(arg);
        using var child=Process.Start(start)??throw new IOException();
        await Task.WhenAll(child.StandardOutput.BaseStream.CopyToAsync(Console.OpenStandardOutput()),
            child.StandardError.BaseStream.CopyToAsync(Console.OpenStandardError()),child.WaitForExitAsync());
        return child.ExitCode;
    }
}
