using System.Diagnostics;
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
    public string Label => $"{Height}p{Fps}  ·  {Kbps/1000.0:0.#} Mbps";
    public override string ToString() => Label;
}
sealed class Notice(string message) : Exception(message);

sealed class Engine : IDisposable
{
    static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"obs-studio");
    public static string Bin => Path.Combine(Root,"bin","64bit");
    bool initialized,attached;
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
    public void Prepare(Profile p, string? window, bool withAudio)
    {
        var library=Path.Combine(Bin,"obs.dll");
        if (!File.Exists(library) || FileVersionInfo.GetVersionInfo(library).FileMajorPart is not (31 or 32))
            throw new Notice("Este transmissor requer o OBS Studio 31.0.1 ou 32.1.2 x64 instalado na pasta padrão.");
        if (!SetDllDirectory(Bin)) throw new Notice("Bibliotecas do OBS indisponíveis.");
        Directory.SetCurrentDirectory(Bin);
        Environment.SetEnvironmentVariable("PATH", Bin+";"+Path.Combine(Root,"obs-plugins","64bit")+";"+Environment.GetEnvironmentVariable("PATH"));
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
        obs_post_load_modules();

        string input=window==null?"color_source":"window_capture";
        var latest=Marshal.PtrToStringUTF8(obs_get_latest_input_type_id(input)) ?? input;
        object sourceData = window==null ? new {width=p.Width,height=p.Height,color=0xffb26835u}
            : new {window, method=2, priority=0, cursor=true, client_area=true, capture_audio=withAudio, force_sdr=true};
        source=Check(With(sourceData,d=>obs_source_create(latest,"Janela",d,0)),"a captura");
        scene=Check(obs_scene_create("Transmissão"),"a cena");
        var item=Check(obs_scene_add(scene,source),"a janela selecionada");
        var size=new Vec2 { X=p.Width,Y=p.Height };
        obs_sceneitem_set_bounds_type(item,2);
        obs_sceneitem_set_bounds_alignment(item,0);
        obs_sceneitem_set_bounds(item,ref size);
        obs_set_output_source(0,obs_scene_get_source(scene));

    }
    public bool HasSource => source!=0 && obs_source_get_width(source)>0 && obs_source_get_height(source)>0;
    public void Attach()
    {
        var audio=new Conversion { Rate=48000,Format=2,Speakers=2 };
        obs_add_raw_video_callback(0,Transport.Picture,0);
        obs_add_raw_audio_callback(0,ref audio,Transport.Sound,0);
        attached=true;
    }
    public void Dispose()
    {
        if(!initialized)return;
        initialized=false;
        if(attached){
            obs_remove_raw_video_callback(Transport.Picture,0);
            obs_remove_raw_audio_callback(0,Transport.Sound,0);
        }
        obs_set_output_source(0,0);
        if(scene!=0)obs_scene_release(scene);
        if(source!=0)obs_source_release(source);
        obs_shutdown();
    }
}
