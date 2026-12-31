using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading.Channels;

namespace ScreenShare;

static partial class Transport
{
    const string Lib="ScreenShareTransport";
    public static nint Picture,Sound;
    internal static bool HasMetrics { get;private set; }
    internal static bool HasDirectLayers { get;private set; }
    internal static bool HasDirectPeer { get;private set; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Config { public int Width,Height,Fps,Cap,Multi,Backend; }
    internal delegate void Notify([MarshalAs(UnmanagedType.LPUTF8Str)] string message);
    [DllImport(Lib,CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int Run(string dir,Config cfg,Notify cb,int local);
    [DllImport(Lib,ExactSpelling=true)]
    internal static extern void Answer([MarshalAs(UnmanagedType.LPUTF8Str)] string sdp);
    [DllImport(Lib,ExactSpelling=true)]
    internal static extern void PeerIce([MarshalAs(UnmanagedType.LPUTF8Str)] string mid,int line,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string candidate);
    [DllImport(Lib)] internal static extern int AdapterVendor();
    [DllImport(Lib,CharSet=CharSet.Unicode,ExactSpelling=true)]
    internal static extern int TryTexture(string dir,[MarshalAs(UnmanagedType.LPUTF8Str)] string id,
        nint settings,int width,int height,int rate,int cap,int backend);
    [DllImport(Lib,CharSet=CharSet.Unicode,ExactSpelling=true)]
    internal static extern int TryTextureLayers(string dir,[MarshalAs(UnmanagedType.LPUTF8Str)] string id,
        nint high,nint medium,nint low,Config config,int initialRate);
    [DllImport(Lib)] internal static extern void CloseTexture();
    [DllImport(Lib)] internal static extern void Viewer();
    [DllImport(Lib)] internal static extern void Stop();
    [DllImport(Lib)] internal static extern int Stats(out long bytes,out int high,out int medium,out int low);
    internal static readonly Channel<string> Events=Channel.CreateUnbounded<string>();
    static readonly Notify notify=s=>Events.Writer.TryWrite(s);
    public static void Load(bool viewer=false)
    {
        if(Picture!=0)return;
        CaptureBundle.Prepare(viewer);
        var app=Assembly.GetExecutingAssembly();
        using var source=app.GetManifestResourceStream("Transport.dll")!;
        var hash=SHA256.HashData(source);source.Position=0;
        var folder=Directory.CreateDirectory(Path.Combine(EngineHost.Root,".local")).FullName;
        var path=Path.Combine(folder,"rtc-"+Convert.ToHexString(hash)+".dll");
        if(!File.Exists(path)){
            var tmp=Path.Combine(folder,Path.GetRandomFileName());
            using(var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write))source.CopyTo(output);
            try { File.Move(tmp,path); } catch(IOException) when(File.Exists(path)) {File.Delete(tmp);}
        }
        using var file=File.OpenRead(path);
        if(!hash.AsSpan().SequenceEqual(SHA256.HashData(file)))throw new Notice("Biblioteca local corrompida.");
        nint dll=NativeLibrary.Load(path);
        HasMetrics=NativeLibrary.TryGetExport(dll,"ReadMetrics",out _);
        HasDirectLayers=NativeLibrary.TryGetExport(dll,"TryTextureLayers",out _);
        HasDirectPeer=NativeLibrary.TryGetExport(dll,"PeerIce",out _);
        Picture=NativeLibrary.GetExport(dll,"OnPicture");
        Sound=NativeLibrary.GetExport(dll,"OnSound");
        NativeLibrary.SetDllImportResolver(app,(name,_,_)=>name switch {
            Lib=>dll,"obs.dll"=>CaptureBundle.Obs,_=>0
        });
    }
    public static Task<int> Start(Profile p,bool local,bool multi,int backend,bool direct=false)=>
        Task.Factory.StartNew(()=>Run(Engine.Bin,new Config {Width=(int)p.Width,Height=(int)p.Height,
            Fps=(int)p.Fps,Cap=p.Kbps*1000,Multi=multi?1:0,Backend=backend},notify,local?1:direct?3:0),TaskCreationOptions.LongRunning);
}
