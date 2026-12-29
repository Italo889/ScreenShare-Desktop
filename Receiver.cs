using System.Runtime.InteropServices;
using System.Text;

namespace ScreenShare;

static partial class Transport
{
    internal delegate void Candidate([MarshalAs(UnmanagedType.LPUTF8Str)] string mid,int index,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string sdp);
    [DllImport(Lib,ExactSpelling=true,CharSet=CharSet.Unicode)]
    internal static extern nint ViewOpen(string dir,Candidate? ice,int stun,int forceCpu);
    [DllImport(Lib)] internal static extern void ViewUseCpu(nint player);
    [DllImport(Lib)] internal static extern int ViewDecoder(nint player,out int hw,out int cpu,out int draws,out int reads);
    [DllImport(Lib)] static extern int ViewAnswer(nint player,[MarshalAs(UnmanagedType.LPUTF8Str)] string offer,
        [Out] byte[] result,int size);
    [DllImport(Lib)] internal static extern void ViewCandidate(nint player,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string mid,int index,[MarshalAs(UnmanagedType.LPUTF8Str)] string sdp);
    [DllImport(Lib)] internal static extern void ViewVolume(nint player,double level);
    [DllImport(Lib)] internal static extern int ViewStats(nint player,out int frames,out int chunks);
    [DllImport(Lib)] internal static extern int ViewDisplay(nint player,nint window,int eco,out int shown,out int width,out int height);
    [DllImport(Lib)] internal static extern int ViewNext(nint player,out int w,out int h);
    [DllImport(Lib)] internal static extern int ViewPaint(nint player,nint pixels,int stride,int w,int h);
    [DllImport(Lib)] internal static extern void ViewClose(nint player);

    internal static string Respond(nint player,string offer)
    {
        var bytes=new byte[65536];
        var n=ViewAnswer(player,offer,bytes,bytes.Length);
        if(n<=0)throw new Notice("Não foi possível negociar os formatos de áudio e vídeo.");
        return Encoding.UTF8.GetString(bytes,0,n);
    }
}
