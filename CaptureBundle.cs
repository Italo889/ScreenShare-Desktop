using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace ScreenShare;

// Only the engine process loads media libraries. Keep its DLL lookup independent
// of the current directory, PATH, and any installed copy of OBS Studio.
internal static class CaptureBundle
{
    [DllImport("kernel32", SetLastError=true)]
    static extern bool SetDefaultDllDirectories(uint flags);
    [DllImport("kernel32", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern nint AddDllDirectory(string folder);
    static readonly List<FileStream> Locks=[];
    public static string Root {get;private set;}="";
    public static nint Obs {get;private set;}
    const uint UserDirs=0x400, System32=0x800;

    public static void Prepare(bool viewer=false)
    {
        if(Obs!=0)return;
        using var data=Assembly.GetExecutingAssembly().GetManifestResourceStream("capture.zip")
            ?? throw new Notice("O pacote de captura está ausente. Baixe o EXE novamente.");
        var id=Convert.ToHexString(SHA256.HashData(data));
        data.Position=0;
        var folder=Directory.CreateDirectory(Path.Combine(EngineHost.Root,".local",(viewer?"decode-":"capture-")+id)).FullName;
        using var zip=new ZipArchive(data,ZipArchiveMode.Read);
        if(EngineHost.Inside)EngineHost.CheckHost(new DirectoryInfo(AppContext.BaseDirectory));
        var expected=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var e in zip.Entries){
            // Pinned dependencies of the FFmpeg H.264 decoder. No OBS plugins,
            // capture helpers or encoder probes in the viewer's runtime.
            if(viewer&&e.FullName is not ("bin/64bit/avcodec-61.dll" or "bin/64bit/avutil-59.dll"
                or "bin/64bit/swresample-5.dll" or "bin/64bit/libx264-164.dll"
                or "bin/64bit/zlib.dll" or "bin/64bit/vcruntime140.dll"))continue;
            var path=Path.GetFullPath(Path.Combine(folder,e.FullName));
            if(!path.StartsWith(folder+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||!expected.Add(path))
                throw new Notice("Pacote de captura inválido.");
            if(EngineHost.Inside && EngineHost.IsProbe(Path.GetFileName(path)))
                path=Path.Combine(AppContext.BaseDirectory,Path.GetFileName(path));
            var dir=Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            for(var parent=dir;parent!=null&&!parent.FullName.Equals(EngineHost.Root.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase);parent=parent.Parent)
                if((parent.Attributes&FileAttributes.ReparsePoint)!=0)throw new Notice("Escolha uma pasta local sem redirecionamentos.");
            using var original=e.Open();
            var hash=SHA256.HashData(original);
            if(!Valid(path,hash)){
                var tmp=Path.Combine(folder,Path.GetRandomFileName());
                using(var source=e.Open())
                using(var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write))source.CopyTo(output);
                try{File.Move(tmp,path,true);}
                catch(IOException)when(Valid(path,hash)){File.Delete(tmp);}
                if(!Valid(path,hash))throw new Notice("Falha ao verificar o pacote de captura.");
            }
            if(path.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)||path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)){
                var file=File.OpenRead(path);
                if(!SHA256.HashData(file).AsSpan().SequenceEqual(hash))throw new Notice("Biblioteca alterada.");
                Locks.Add(file);
            }
        }
        Root=folder;
        string bin=Path.Combine(folder,"bin","64bit");
        string plugins=Path.Combine(folder,"obs-plugins","64bit");
        foreach(string directory in viewer?new[]{bin}:new[]{bin,plugins}){
            if(Directory.EnumerateFiles(directory).Any(file=>!expected.Contains(file)))
                throw new Notice("Biblioteca inesperada na pasta de captura. Use uma pasta nova.");
        }
        if(viewer)return; // Playback loads only FFmpeg via verified absolute paths.
        if(!SetDefaultDllDirectories(UserDirs|System32)||AddDllDirectory(bin)==0||AddDllDirectory(plugins)==0)
            throw new Notice("O Windows não conseguiu preparar as bibliotecas de captura.");
        try{Obs=NativeLibrary.Load(Path.Combine(bin,"obs.dll"));}
        catch(DllNotFoundException){throw new Notice("O pacote de captura não carregou. Verifique o Windows x64 e o antivírus.");}
    }
    static bool Valid(string file,byte[] hash)
    {
        if(!File.Exists(file))return false;
        if((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)throw new Notice("Arquivo de captura redirecionado.");
        using var stream=File.OpenRead(file);
        return SHA256.HashData(stream).AsSpan().SequenceEqual(hash);
    }
}
