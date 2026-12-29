using System.Runtime.InteropServices;

namespace ScreenShare;

// A conservative first selection only. The user can always choose another
// profile. The encoder is selected separately using OBS's actual D3D device.
internal static class StartupProfile
{
    const long GiB=1L<<30;
    internal static int Select(long ram,int threads,long? dedicated)
    {
        if(threads<=4 || ram<6*GiB || (dedicated<=2*GiB && ram<12*GiB))return 0;
        if(threads<=8 || ram<12*GiB || !dedicated.HasValue || dedicated<=3*GiB)return 1;
        return 3;
    }

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct AdapterDesc
    {
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Description;
        public uint Vendor,Device,Subsystem,Revision;
        public nuint DedicatedVideoMemory,DedicatedSystemMemory,SharedMemory;
        public long Luid;
    }
    [DllImport("dxgi.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int CreateDXGIFactory(in Guid iid,out nint factory);
    delegate int EnumAdapters(nint self,uint index,out nint adapter);
    delegate int GetDesc(nint self,out AdapterDesc desc);
    static T Method<T>(nint instance,int slot) where T:Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance),slot*IntPtr.Size));

    internal static long? VideoMemory()
    {
        var iid=new Guid("7b7166ec-21c7-44ae-b21a-c9ae321ae369"); // IDXGIFactory
        if(CreateDXGIFactory(in iid,out var factory)<0)return null;
        try{
            // IDXGIFactory::EnumAdapters(0), then IDXGIAdapter::GetDesc.
            if(Method<EnumAdapters>(factory,7)(factory,0,out var adapter)<0)return null;
            try{
                return Method<GetDesc>(adapter,8)(adapter,out var info)<0?null:(long)info.DedicatedVideoMemory;
            }finally{Marshal.Release(adapter);}
        }finally{Marshal.Release(factory);}
    }
}
