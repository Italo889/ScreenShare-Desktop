using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using static ScreenShare.ObsApi;

namespace ScreenShare;

record Profile(uint Width, uint Height, uint Fps, int Kbps, string Preset)
{
    public static readonly Profile[] All = [
        new(1280,720,30,3200,"performance"), new(1280,720,60,6000,"performance"),
        new(1920,1080,30,8000,"balanced"), new(1920,1080,60,11500,"balanced")
    ];
    public int TotalKbps(bool multi)=>Kbps+(multi?(Height==1080?3200:1700):0);
    public string Label => $"{Height}p{Fps}  ·  {Kbps/1000.0:0.#} Mbps";
    public override string ToString() => Label;
}
sealed class Notice(string message) : Exception(message);

sealed partial class Engine : IDisposable
{
    static string Root => CaptureBundle.Root;
    public static string Bin => Path.Combine(Root,"bin","64bit");
    bool initialized,attached;
    internal bool Texture {get;private set;}
    int adapter;
    nint scene, source;
    static nint Check(nint ptr,string what) => ptr != 0 ? ptr : throw new Notice("Não foi possível preparar " + what + ".");
    static nint With(object data, Func<nint,nint> create)
    {
        nint settings=Check(obs_data_create_from_json(JsonSerializer.Serialize(data)), "os parâmetros");
        try { return create(settings); } finally { obs_data_release(settings); }
    }
    static void Load(string name, bool required=true)
    {
        string dll = Path.Combine(Root,"obs-plugins","64bit",name+".dll");
        string data = Path.Combine(Root,"data","obs-plugins",name);
        if ((!File.Exists(dll) || obs_open_module(out var module,dll.Replace('\\','/'),data.Replace('\\','/'))!=0 ||
            !obs_init_module(module)) && required) throw new Notice($"Verifique o módulo {name} do OBS.");
    }
    public void Prepare(Profile p, string? window, bool withAudio, bool direct,bool detail=false)
    {
        Directory.SetCurrentDirectory(Bin);
        obs_add_data_path(Path.Combine(Root,"data","libobs").Replace('\\','/'));
        if (!obs_startup("en-US",0,0)) throw new Notice("Falha ao iniciar o motor do OBS.");
        initialized=true;
        var ai=new Audio { Rate=48000, Layout=2 };
        var vi=new Video { Module="libobs-d3d11", Fps=p.Fps, Den=1, BaseWidth=p.Width, BaseHeight=p.Height,
            Width=p.Width, Height=p.Height, Format=2, Gpu=1, ColorSpace=2, Range=1, Scale=2 };
        if (!obs_reset_audio(ref ai) || obs_reset_video(ref vi)!=0)
            throw new Notice("O Windows não iniciou Direct3D 11 ou o áudio. Verifique o driver.");
        if(window==null) Load("image-source");
        else { if(withAudio) Load("win-wasapi"); Load("win-capture"); }
        if(direct){
            adapter=Transport.AdapterVendor();
            switch(adapter){
                case 0x10DE:Load("obs-nvenc",false);break;
                case 0x1002:Load("obs-ffmpeg",false);break;
                case 0x8086:Load("obs-qsv11",false);break;
            }
        }
        obs_post_load_modules();

        string input=window==null?"color_source":"window_capture";
        var latest=Marshal.PtrToStringUTF8(obs_get_latest_input_type_id(input)) ?? input;
        object sourceData = window==null ? new {width=p.Width,height=p.Height,color=0xffb26835u}
            : new {window, method=2, priority=0, cursor=true, client_area=true, capture_audio=withAudio, force_sdr=true};
#if LAYER_BENCH
        if(window==null&&Motion){
            latest=Marshal.PtrToStringUTF8(obs_get_latest_input_type_id("image_source"))??"image_source";
            sourceData=new {file=Pattern((int)p.Width,(int)p.Height),unload=false};
        }
#endif
        source=Check(With(sourceData,d=>obs_source_create(latest,"Janela",d,0)),"a captura");
        scene=Check(obs_scene_create("Transmissão"),"a cena");
        var item=Check(obs_scene_add(scene,source),"a janela selecionada");
        var size=new Vec2 { X=p.Width,Y=p.Height };
        obs_sceneitem_set_bounds_type(item,2);
        // Lanczos only when downsampling a larger source. Never sharpen a 1:1 capture.
        if(window!=null)obs_sceneitem_set_scale_filter(item,detail&&obs_source_get_width(source)>p.Width?4:2);
        obs_sceneitem_set_bounds_alignment(item,0);
        obs_sceneitem_set_bounds(item,ref size);
#if LAYER_BENCH
        if(window==null&&Motion)Pan(item,p);
#endif
        obs_set_output_source(0,obs_scene_get_source(scene));

    }
    public void TryDirect(Profile p,bool local,bool multi=false,bool detail=false)
    {
        if(multi&&!Transport.HasDirectLayers)return;
        // Use the adapter actually rendering the scene. Hybrid notebooks can
        // enumerate a discrete GPU even when OBS is running on the iGPU.
        var (id,backend)=adapter switch {
            0x10DE=>("obs_nvenc_h264_tex",1),
            0x1002=>("h264_texture_amf",2),
            0x8086=>("obs_qsv11_v2",4),
            _=>("",0)
        };
        if(backend==0)return;
        bool available=false;
        for(nuint i=0;obs_enum_encoder_types(i,out var type);i++)
            if(Marshal.PtrToStringUTF8(type)==id){available=true;break;}
        if(!available){Console.Error.WriteLine($"Texture module unavailable: {id}");return;}
        bool light=p.Height<=720 || Environment.ProcessorCount<=6 ||
            GC.GetGCMemoryInfo().TotalAvailableMemoryBytes<8L*1024*1024*1024;
        int bitrate=local?p.Kbps:Math.Min(p.Kbps,p.Height==1080?6400:4500);
        if(multi&&!local)bitrate=Math.Min(bitrate,p.Height==1080?4400:3900);
        // OBS reconfigures the rate, but keeps the initial VBV size (bits).
        // Size against the profile ceiling, including when starting below it.
        string EncoderOptions(int kbps,bool primary){
            if(!multi||backend!=1)return "";
#if LAYER_BENCH
            if(Environment.GetCommandLineArgs().Contains("--original-vbv"))return "";
#endif
            int windowMs=primary?(p.Fps==60?100:150):150;
            return $"vbvBufferSize={(primary?p.Kbps:kbps)*windowMs}";
        }
        object Settings(int bitrate,bool primary)=>new {
            bitrate,max_bitrate=bitrate,rate_control=backend==1?"cbr":"CBR",
            opts=EncoderOptions(bitrate,primary),
            profile=backend==2?"constrained_baseline":"baseline",keyint_sec=2,
            bf=0,bframes=0,lookahead=false,repeat_headers=true,
            preset=backend==1?(!primary||light?"p3":"p4"):(!primary||light?"speed":"balanced"),
            tune="ull",multipass="disabled",adaptive_quantization=detail&&primary&&backend==1&&!light,
            latency="ultra-low",target_usage=light?"TU6":"TU4"
        };
        if(!multi){
            Texture=With(Settings(bitrate,true),data=>Transport.TryTexture(Bin,id,data,(int)p.Width,(int)p.Height,
                bitrate*1000,p.Kbps*1000,backend))!=0;
            return;
        }
        var cfg=new Transport.Config {Width=(int)p.Width,Height=(int)p.Height,Fps=(int)p.Fps,
            Cap=p.Kbps*1000,Multi=1,Backend=backend};
        Texture=With(Settings(bitrate,true),high=>
            With(Settings(p.Height==1080?2500:1300,false),middle=>
            With(Settings(p.Height==1080?700:400,false),low=>
            Transport.TryTextureLayers(Bin,id,high,middle,low,cfg,bitrate*1000))))!=0;
    }
    public bool HasSource => source!=0 && obs_source_get_width(source)>0 && obs_source_get_height(source)>0;
    public void Attach()
    {
        var audio=new Conversion { Rate=48000,Format=2,Speakers=2 };
        if(!Texture)obs_add_raw_video_callback(0,Transport.Picture,0);
        obs_add_raw_audio_callback(0,ref audio,Transport.Sound,0);
        attached=true;
    }
    static void ReleaseSource(nint handle,bool isScene)
    {
        if(handle==0)return;
        var ptr=isScene?obs_scene_get_source(handle):handle;
        var weak=obs_source_get_weak_source(ptr);
        try{
            obs_source_remove(ptr);
            if(isScene)obs_scene_release(handle);else obs_source_release(handle);
            // Render and mix threads may still own a reference. The destroy
            // queue is empty until the final reference is actually released.
            var deadline=Environment.TickCount64+1000;
            while(weak!=0&&!obs_weak_source_expired(weak)){
                if(Environment.TickCount64>=deadline){
                    Console.Error.WriteLine("OBS source release timeout");
                    break;
                }
                Thread.Sleep(5);
            }
            obs_wait_for_destroy_queue();
        }finally{if(weak!=0)obs_weak_source_release(weak);}
    }
    public void Dispose()
    {
        if(!initialized)return;
        initialized=false;
#if LAYER_BENCH
        if(panTick!=null)obs_remove_tick_callback(panTick,0);
#endif
        if(attached){
            if(!Texture)obs_remove_raw_video_callback(Transport.Picture,0);
            obs_remove_raw_audio_callback(0,Transport.Sound,0);
        }
        if(Texture)Transport.CloseTexture();
        obs_set_output_source(0,0);
        ReleaseSource(scene,true);
        ReleaseSource(source,false);
        obs_shutdown();
    }
}
