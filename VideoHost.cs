using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace ScreenShare;

internal sealed class VideoHost : HwndHost
{
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    static extern nint CreateWindowEx(int exStyle,string cls,string text,uint style,int x,int y,int width,int height,
        nint parent,nint menu,nint instance,nint param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(nint window);
    protected override nint WndProc(nint hwnd,int msg,nint wParam,nint lParam,ref bool handled){
        // Let the WPF parent receive double clicks over the native video surface.
        if(msg==0x84){handled=true;return -1;} // WM_NCHITTEST, HTTRANSPARENT
        return base.WndProc(hwnd,msg,wParam,lParam,ref handled);
    }
    protected override HandleRef BuildWindowCore(HandleRef parent)=>
        new(this,CreateWindowEx(0,"STATIC","",0x40000000|0x08000000|0x04000000,0,0,1,1,parent.Handle,0,0,0));
    protected override void DestroyWindowCore(HandleRef handle)=>DestroyWindow(handle.Handle);
}
