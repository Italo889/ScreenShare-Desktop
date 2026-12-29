#pragma once
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#include <algorithm>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <stdexcept>
#include <string>
#include <vector>

// Windows x64 ABI prefixes, pinned to the FFmpeg libs in OBS 31.0.1 and 32.1.2.
// Only the library allocates the actual structures. Fail closed on mismatched builds.
struct FrameView {
    uint8_t* planes[8];
    int stride[8];
    uint8_t** extended;
    int width,height,samples,format,key,picture,aspectN,aspectD;
    int64_t pts;
};
struct PacketView {
    void* buf;
    int64_t pts,dts;
    uint8_t* data;
    int size,stream,flags;
};
static_assert(offsetof(FrameView,pts)==136&&offsetof(PacketView,flags)==40);
struct AvLib {
    HMODULE util=nullptr,codec=nullptr;
    template<class T> T get(HMODULE lib,const char* name){
        auto f=GetProcAddress(lib,name);
        if(!f)throw std::runtime_error(name);
        return reinterpret_cast<T>(f);
    }
    void* (*find)(const char*);
    void* (*alloc)(const void*);
    void (*freeContext)(void**);
    int (*open)(void*,const void*,void**);
    int (*send)(void*,const FrameView*);
    int (*receive)(void*,PacketView*);
    PacketView* (*packet)();
    void (*packetUnref)(PacketView*);
    void (*packetFree)(PacketView**);
    FrameView* (*frame)();
    void (*frameFree)(FrameView**);
    int (*frameBuffer)(FrameView*,int);
    int (*writable)(FrameView*);
    int (*set)(void*,const char*,const char*,int);
    int (*pixel)(const char*);
    int (*error)(int,char*,size_t);
    explicit AvLib(const std::wstring& dir) {
        const DWORD flags=LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR|LOAD_LIBRARY_SEARCH_SYSTEM32;
        util=LoadLibraryExW((dir+L"\\avutil-59.dll").c_str(),nullptr,flags);
        codec=LoadLibraryExW((dir+L"\\avcodec-61.dll").c_str(),nullptr,flags);
        if(!util||!codec)throw std::runtime_error("FFmpeg DLLs not found");
        const auto u=get<unsigned(*)()>(util,"avutil_version")();
        const auto c=get<unsigned(*)()>(codec,"avcodec_version")();
        if(!((u==((59u<<16)+(39<<8)+100)&&c==((61u<<16)+(19<<8)+101))||
             (u==((59u<<16)+(8<<8)+100)&&c==((61u<<16)+(3<<8)+100))))
            throw std::runtime_error("Unsupported FFmpeg ABI");
#define AV_BIND(member,module,fn) member=get<decltype(member)>(module,#fn)
        AV_BIND(find,codec,avcodec_find_encoder_by_name);
        AV_BIND(alloc,codec,avcodec_alloc_context3);
        AV_BIND(freeContext,codec,avcodec_free_context);
        AV_BIND(open,codec,avcodec_open2);
        AV_BIND(send,codec,avcodec_send_frame);
        AV_BIND(receive,codec,avcodec_receive_packet);
        AV_BIND(packet,codec,av_packet_alloc);
        AV_BIND(packetUnref,codec,av_packet_unref);
        AV_BIND(packetFree,codec,av_packet_free);
        AV_BIND(frame,util,av_frame_alloc);
        AV_BIND(frameFree,util,av_frame_free);
        AV_BIND(frameBuffer,util,av_frame_get_buffer);
        AV_BIND(writable,util,av_frame_make_writable);
        AV_BIND(set,util,av_opt_set);
        AV_BIND(pixel,util,av_get_pix_fmt);
        AV_BIND(error,util,av_strerror);
#undef AV_BIND
    }
    void check(int rc,const char* label) const {
        if(rc>=0)return;
        char reason[256]={};
        error(rc,reason,sizeof(reason));
        throw std::runtime_error(std::string(label)+" "+reason);
    }
    ~AvLib(){FreeLibrary(codec);FreeLibrary(util);}
    AvLib(const AvLib&)=delete;
};
struct NvEncoder {
    AvLib& av;
    void* ctx=nullptr;
    FrameView* input=nullptr;
    PacketView* output=nullptr;
    int fps=0,width=0,height=0;
    int64_t index=0;
    int rate=0;
    explicit NvEncoder(AvLib& api):av(api){}
    NvEncoder(const NvEncoder&)=delete;
    void option(const char* name,std::string value){
        av.check(av.set(ctx,name,value.c_str(),1),name);
    }
    void setRate(int bps){
        if(rate==bps)return;
        option("b",std::to_string(bps));
        option("maxrate",std::to_string(bps));
        option("bufsize",std::to_string(bps*3/fps));
        rate=bps;
    }
    void start(int w,int h,int hz,int bps,const char* preset="p4",int depth=0){
        if(ctx||w<64||h<64||hz<=0||bps<=0)throw std::runtime_error("Invalid encoder settings");
        width=w;height=h;fps=hz;
        auto codec=av.find("h264_nvenc");
        if(!codec)throw std::runtime_error("h264_nvenc unavailable");
        ctx=av.alloc(codec);output=av.packet();input=av.frame();
        if(!ctx||!input||!output)throw std::bad_alloc();
        option("video_size",std::to_string(w)+"x"+std::to_string(h));
        option("pixel_format","nv12");
        option("time_base","1/"+std::to_string(hz));
        option("g",std::to_string(2*hz));option("bf","0");
        option("preset",preset);option("tune","ull");option("rc","cbr");
        option("delay",std::to_string(depth));option("rc-lookahead","0");option("zerolatency","1");
        option("forced-idr","1");
        av.check(av.set(ctx,"profile","baseline",1),"profile");
        setRate(bps);
        av.check(av.open(ctx,codec,nullptr),"nvenc open");
        input->format=av.pixel("nv12");input->width=w;input->height=h;
        av.check(av.frameBuffer(input,32),"NV12 buffer");
    }
    FrameView* prepare(){
        av.check(av.writable(input),"NV12 writable");
        return input;
    }
    const PacketView* submit(bool idr){
        av.packetUnref(output);
        input->picture=idr?1:0;input->pts=index++;
        av.check(av.send(ctx,input),"nvenc send");
        int rc=av.receive(ctx,output);
        if(rc==-EAGAIN)return nullptr;
        av.check(rc,"nvenc receive");
        if(!output->data||output->size<=0)throw std::runtime_error("NVENC empty packet");
        return output;
    }
    const PacketView& encode(bool idr){
        if(!submit(idr)||output->pts!=input->pts)throw std::runtime_error("NVENC delayed a frame");
        return *output;
    }
    ~NvEncoder(){
        if(ctx)av.freeContext(&ctx);
        if(input)av.frameFree(&input);
        if(output)av.packetFree(&output);
    }
};
