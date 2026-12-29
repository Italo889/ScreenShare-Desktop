using System.Runtime.InteropServices;

namespace ScreenShare;

internal static class ObsApi
{
    // libobs 32.1.2, ABI Windows x64. The GPU conversion flag is a C bool, not BOOL.
    [StructLayout(LayoutKind.Sequential)]
    internal struct Video
    {
        [MarshalAs(UnmanagedType.LPUTF8Str)] public string Module;
        public uint Fps, Den, BaseWidth, BaseHeight, Width, Height;
        public int Format, Adapter;
        public byte Gpu;
        public int ColorSpace, Range, Scale;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Audio { public uint Rate, Layout; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Vec2 { public float X,Y; }

    [DllImport("obs.dll")]
    internal static extern void obs_add_data_path([MarshalAs(UnmanagedType.LPUTF8Str)] string a0);
    [DllImport("obs.dll")] [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool obs_startup([MarshalAs(UnmanagedType.LPUTF8Str)] string a0, nint a1, nint a2);
    [DllImport("obs.dll")]
    internal static extern void obs_shutdown();
    [DllImport("obs.dll")] [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool obs_wait_for_destroy_queue();
    [DllImport("obs.dll")] internal static extern nint obs_source_get_weak_source(nint source);
    [DllImport("obs.dll")] internal static extern void obs_weak_source_release(nint weak);
    [DllImport("obs.dll")] [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool obs_weak_source_expired(nint weak);
    [DllImport("obs.dll")] internal static extern void obs_source_remove(nint source);
    [DllImport("obs.dll")] [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool obs_reset_audio(ref Audio a0);
    [DllImport("obs.dll")]
    internal static extern int obs_reset_video(ref Video a0);
    [DllImport("obs.dll")]
    internal static extern int obs_open_module(out nint a0, [MarshalAs(UnmanagedType.LPUTF8Str)] string a1, [MarshalAs(UnmanagedType.LPUTF8Str)] string a2);
    [DllImport("obs.dll")] [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool obs_init_module(nint a0);
    [DllImport("obs.dll")]
    internal static extern void obs_post_load_modules();
    [DllImport("obs.dll")] [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool obs_enum_encoder_types(nuint a0, out nint a1);
    [DllImport("obs.dll")]
    internal static extern nint obs_get_video();
    [DllImport("obs.dll")]
    internal static extern nint obs_get_audio();
    [DllImport("obs.dll")]
    internal static extern nint obs_data_create_from_json([MarshalAs(UnmanagedType.LPUTF8Str)] string a0);
    [DllImport("obs.dll")]
    internal static extern void obs_data_release(nint a0);
    [DllImport("obs.dll")]
    internal static extern nint obs_get_latest_input_type_id([MarshalAs(UnmanagedType.LPUTF8Str)] string a0);
    [DllImport("obs.dll")]
    internal static extern nint obs_source_create([MarshalAs(UnmanagedType.LPUTF8Str)] string a0, [MarshalAs(UnmanagedType.LPUTF8Str)] string a1, nint a2, nint a3);
    [DllImport("obs.dll")]
    internal static extern void obs_source_release(nint a0);
    [DllImport("obs.dll")]
    internal static extern uint obs_source_get_width(nint a0);
    [DllImport("obs.dll")]
    internal static extern uint obs_source_get_height(nint a0);
    [DllImport("obs.dll")]
    internal static extern nint obs_scene_create([MarshalAs(UnmanagedType.LPUTF8Str)] string a0);
    [DllImport("obs.dll")]
    internal static extern nint obs_scene_get_source(nint a0);
    [DllImport("obs.dll")]
    internal static extern nint obs_scene_add(nint a0, nint a1);
    [DllImport("obs.dll")]
    internal static extern void obs_sceneitem_set_scale_filter(nint item,int filter);
    [DllImport("obs.dll")]
    internal static extern void obs_sceneitem_set_bounds_type(nint a0, int a1);
    [DllImport("obs.dll")]
    internal static extern void obs_sceneitem_set_bounds(nint a0, ref Vec2 a1);
    [DllImport("obs.dll")]
    internal static extern void obs_sceneitem_set_bounds_alignment(nint a0, uint a1);
    [DllImport("obs.dll")]
    internal static extern void obs_scene_release(nint a0);
    [DllImport("obs.dll")]
    internal static extern void obs_set_output_source(uint a0, nint a1);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Conversion {public uint Rate, Format, Speakers, Clip;}
    [DllImport("obs.dll")] internal static extern void obs_add_raw_video_callback(nint format,nint fn,nint param);
    [DllImport("obs.dll")] internal static extern void obs_remove_raw_video_callback(nint fn,nint param);
    [DllImport("obs.dll")] internal static extern void obs_add_raw_audio_callback(nuint mix,ref Conversion format,nint fn,nint param);
    [DllImport("obs.dll")] internal static extern void obs_remove_raw_audio_callback(nuint mix,nint fn,nint param);
}
