#if LAYER_BENCH
using System.IO;
using System.Runtime.InteropServices;
using static ScreenShare.ObsApi;

namespace ScreenShare;

// Offline stimulus only. The same periodic texture pans in both paths.
sealed partial class Engine {
    internal bool Motion;
    delegate void Tick(nint state,float dt);
    [DllImport("obs.dll")] static extern void obs_add_tick_callback(Tick callback,nint state);
    [DllImport("obs.dll")] static extern void obs_remove_tick_callback(Tick callback,nint state);
    [DllImport("obs.dll")] static extern void obs_sceneitem_set_pos(nint item,ref Vec2 position);
    Tick? panTick;
    static string Pattern(int w,int h){
        var path=Path.Combine(EngineHost.Root,".local","motion-"+w+".bmp");
        var len=w*h*8;
        using var output=new BinaryWriter(File.Create(path));
        output.Write((short)0x4d42);output.Write(54+len);output.Write(0);output.Write(54);
        output.Write(40);output.Write(2*w);output.Write(-h);
        output.Write((short)1);output.Write((short)32);
        output.Write(0);output.Write(len);output.Write(0L);output.Write(0L);
        var row=new byte[w*4];
        for(int y=0;y<h;y++){
            for(int x=0;x<w;x++){
                int block=((x/16)*1231^(y/12)*7351)&63;
                int line=(x%96<2||y%54<2)?60:0;
                int v=block+line+((x*17^y*23)&15);
                row[4*x]=(byte)(v+30+90*y/h);
                row[4*x+1]=(byte)(v+20+80*x/w);
                row[4*x+2]=(byte)(v+10+(x/128%2)*95);
                row[4*x+3]=255;
            }
            output.Write(row);output.Write(row);
        }
        return path.Replace('\\','/');
    }
    void Pan(nint item,Profile profile){
        int phase=0;
        obs_sceneitem_set_bounds_type(item,0);
        panTick=(_,_)=>{
            phase=(phase+(profile.Fps==60?13:26))%(int)profile.Width;
            Vec2 pos=new(){X=-phase,Y=0};
            obs_sceneitem_set_pos(item,ref pos);
        };
        obs_add_tick_callback(panTick,0);
    }
}
#endif
