#pragma once
// libobs 32.1.2, Windows x64. The only ABI structures consumed here are
// the required prefix of obs_output_info and the public encoder_packet fields.
#include <d3d11.h>
#include <dxgi.h>
#include <wrl/client.h>
#include <atomic>
#include <mutex>
#include <condition_variable>
#include <chrono>
#include <memory>
#include <vector>
#include <array>
#include <deque>
#include "api/make_ref_counted.h"
#include "api/video/video_frame.h"
#include "api/video/encoded_image.h"
#include "rtc_base/time_utils.h"

namespace gpu {
struct Packet {
    const uint8_t* data; size_t size;
    int64_t pts,dts;
    int num,den,type;
    bool key;
};
struct Output {
    const char* id;
    uint32_t flags;
    const char* (*name)(void*);
    void* (*create)(void*,void*);
    void (*destroy)(void*);
    bool (*start)(void*);
    void (*stop)(void*,uint64_t);
    void (*rawVideo)(void*,void*);
    void (*rawAudio)(void*,void*);
    void (*packet)(void*,Packet*);
};
static_assert(sizeof(Output)==80 && offsetof(Packet,key)==44);
struct Obs {
    HMODULE dll=GetModuleHandleW(L"obs.dll");
    template<class T> T bind(const char* name){
        auto p=GetProcAddress(dll,name);
        if(!p)throw std::runtime_error(name);
        return reinterpret_cast<T>(p);
    }
#define FN(type,name,...) type (*name)(__VA_ARGS__)=bind<decltype(name)>(#name)
    FN(void,obs_enter_graphics);
    FN(void,obs_leave_graphics);
    FN(ID3D11Device*,gs_get_device_obj);
    FN(void*,obs_get_video);
    FN(bool,video_output_active,void*);
    FN(void,obs_register_output_s,const Output*,size_t);
    FN(void*,obs_output_create,const char*,const char*,void*,void*);
    FN(void,obs_output_release,void*);
    FN(bool,obs_output_start,void*);
    FN(void,obs_output_stop,void*);
    FN(bool,obs_output_active,void*);
    FN(bool,obs_output_can_begin_data_capture,void*,uint32_t);
    FN(bool,obs_output_initialize_encoders,void*,uint32_t);
    FN(bool,obs_output_begin_data_capture,void*,uint32_t);
    FN(void,obs_output_end_data_capture,void*);
    FN(void,obs_output_set_video_encoder,void*,void*);
    FN(void*,obs_video_encoder_create,const char*,const char*,void*,void*);
    FN(void,obs_encoder_set_video,void*,void*);
    FN(void*,obs_encoder_video,void*);
    FN(void,obs_encoder_set_scaled_size,void*,uint32_t,uint32_t);
    FN(void,obs_encoder_set_gpu_scale_type,void*,int);
    FN(bool,obs_encoder_set_frame_rate_divisor,void*,uint32_t);
    FN(bool,obs_encoder_video_tex_active,void*,int);
    FN(uint32_t,obs_encoder_get_caps,void*);
    FN(void,obs_encoder_release,void*);
    FN(bool,obs_encoder_get_extra_data,void*,uint8_t**,size_t*);
    FN(void,obs_encoder_update,void*,void*);
    FN(void*,obs_data_create);
    FN(void,obs_data_set_int,void*,const char*,int64_t);
    FN(void,obs_data_release,void*);
#undef FN
    int vendor(){
        using Microsoft::WRL::ComPtr;
        obs_enter_graphics();
        auto device=gs_get_device_obj();
        ComPtr<IDXGIDevice> dx;ComPtr<IDXGIAdapter> adapter;
        DXGI_ADAPTER_DESC desc{};
        if(device && SUCCEEDED(device->QueryInterface(IID_PPV_ARGS(&dx))) &&
            SUCCEEDED(dx->GetAdapter(&adapter)))adapter->GetDesc(&desc);
        obs_leave_graphics();
        return int(desc.VendorId);
    }
};
inline Obs& api(){static Obs singleton;return singleton;}

// The RTC queue owns only Annex B access units. No raw pixel buffer crosses
// this boundary and the output callback never waits for a network operation.
class Unit:public webrtc::VideoFrameBuffer {
public:
    int w,h;
    uint64_t sequence;
    bool key;
    std::array<webrtc::scoped_refptr<Unit>,2> lower;
    webrtc::scoped_refptr<webrtc::EncodedImageBuffer> bytes;
    Unit(int width,int height,uint64_t seq,bool idr):w(width),h(height),sequence(seq),key(idr){}
    int width()const override{return w;}
    int height()const override{return h;}
    Type type()const override{return Type::kNative;}
    webrtc::scoped_refptr<webrtc::I420BufferInterface> ToI420() override{return nullptr;}
};
using Sink=void(*)(webrtc::scoped_refptr<Unit>);
inline int nals(const uint8_t* src,size_t len){
    int mask=0;
    for(size_t i=2;i+1<len;i++){
        if(src[i]==1 && src[i-1]==0 && src[i-2]==0){
            auto type=src[i+1]&31;
            if(type==1 || type==5 || type==7 || type==8)mask|=1<<type;
            if(type==5||type==1)break;
        }
    }
    return mask;
}
struct Bridge {
    Sink deliver=nullptr;
    void* output=nullptr;
    void* encoder=nullptr;
    int width=0,height=0,rate=0,cap=0;
    std::mutex mutex;
    std::condition_variable ready;
    bool receiving=false,failed=false,validated=false;
    uint64_t serial=0;
    std::vector<uint8_t> headers;
    webrtc::scoped_refptr<Unit> first;
    std::atomic<bool> active{false},requestKey{false};
    std::atomic<int> goal{0};
    int64_t changed=0,lastKey=0,upSince=0;
    std::atomic<int64_t> receivedKey{0};
    static bool start(void* out){
        auto& obs=api();
        return obs.obs_output_can_begin_data_capture(out,0)&&obs.obs_output_initialize_encoders(out,0)
            &&obs.obs_output_begin_data_capture(out,0);
    }
    static void stop(void* out,uint64_t){api().obs_output_end_data_capture(out);}
    template<int index> static void encoded(void*,Packet* p);
    void accept(Packet* p){
        std::unique_lock lock(mutex);
        if(!receiving)return;
        if(!p||!p->data||!p->size||p->size>16*1024*1024)throw std::runtime_error("invalid OBS packet");
        if(p->type!=1)return;
        const int flags=nals(p->data,p->size);
        if(!(flags&((1<<1)|(1<<5))))throw std::runtime_error("not Annex B");
        const bool key=(flags&(1<<5))!=0;
        if(key){receivedKey=webrtc::TimeMillis();requestKey=false;}
        if(!key&&!first&&!validated)return;
        size_t prefix=0;
        if(key && (flags&384)!=384){
            if(headers.empty()){
                uint8_t* extra=nullptr;size_t len=0;
                if(!api().obs_encoder_get_extra_data(encoder,&extra,&len)||!extra||len>65536||
                   (nals(extra,len)&384)!=384)throw std::runtime_error("missing SPS or PPS");
                headers.assign(extra,extra+len);
            }
            prefix=headers.size();
        }
        auto unit=webrtc::make_ref_counted<Unit>(width,height,serial++,key);
        unit->bytes=webrtc::EncodedImageBuffer::Create(p->size+prefix);
        if(prefix)std::memcpy(unit->bytes->data(),headers.data(),prefix);
        std::memcpy(unit->bytes->data()+prefix,p->data,p->size);
        if(!validated&&!first){first=unit;ready.notify_one();}
        if(active.load()&&deliver)deliver(std::move(unit));
    }
    void close(){
        active=false;
        auto& obs=api();
        {std::lock_guard lock(mutex);receiving=false;first=nullptr;}
        if(output){
            if(obs.obs_output_active(output))obs.obs_output_stop(output);
            obs.obs_output_release(output);output=nullptr;
        }
        if(encoder){obs.obs_encoder_release(encoder);encoder=nullptr;}
    }
    // Validate the real SPS, IDR and decoded dimensions, not just driver enumeration.
    bool decodes(AvLib& av,const Unit& u){
        auto decoder=av.get<void*(*)(const char*)>(av.codec,"avcodec_find_decoder_by_name")("h264");
        auto send=av.get<int(*)(void*,const PacketView*)>(av.codec,"avcodec_send_packet");
        auto get=av.get<int(*)(void*,FrameView*)>(av.codec,"avcodec_receive_frame");
        auto alloc=av.get<int(*)(PacketView*,int)>(av.codec,"av_new_packet");
        if(!decoder)return false;
        // The WebRTC offer only advertises H.264 baseline. Reject drivers
        // that silently switch to another profile before advertising a room.
        bool baseline=false;
        auto bytes=u.bytes->data();
        for(size_t i=2;i+2<u.bytes->size();++i){
            if(bytes[i]==1&&!bytes[i-1]&&!bytes[i-2]&&(bytes[i+1]&31)==7){
                baseline=bytes[i+2]==66;break;
            }
        }
        if(!baseline)return false;
        void* ctx=av.alloc(decoder);auto pic=av.frame();auto pkt=av.packet();
        bool ok=false;
        if(ctx&&pic&&pkt&&av.set(ctx,"threads","1",1)==0&&av.open(ctx,decoder,nullptr)==0&&
            alloc(pkt,int(u.bytes->size()))==0){
            std::memcpy(pkt->data,u.bytes->data(),u.bytes->size());
            ok=send(ctx,pkt)==0&&get(ctx,pic)==0&&pic->width==width&&pic->height==height;
        }
        av.packetFree(&pkt);av.frameFree(&pic);av.freeContext(&ctx);
        return ok;
    }
    template<int index=0>
    bool open(const wchar_t* bin,const char* id,void* settings,int w,int h,int bps,int maxRate,int divisor=1){
        auto& obs=api();
        static constexpr const char* ids[]={"screenshare_texture","screenshare_middle","screenshare_low"};
        static const Output info{
            ids[index],5,[](void*){return "ScreenShare H264";},
            [](void*,void* out){return out;},[](void*){},start,stop,nullptr,nullptr,encoded<index>
        };
        obs.obs_register_output_s(&info,sizeof(info));
        width=w;height=h;rate=goal=bps;cap=maxRate;
        encoder=obs.obs_video_encoder_create(id,info.id,settings,nullptr);
        if(!encoder || (obs.obs_encoder_get_caps(encoder)&6)!=6)return false;
        auto video=obs.obs_get_video();
        obs.obs_encoder_set_video(encoder,video);
        if constexpr(index!=0){
            obs.obs_encoder_set_scaled_size(encoder,w,h);
            obs.obs_encoder_set_gpu_scale_type(encoder,2); // OBS_SCALE_BICUBIC
            if(divisor>1&&!obs.obs_encoder_set_frame_rate_divisor(encoder,divisor))return false;
        }
        if(!obs.obs_encoder_video_tex_active(encoder,2))return false;
        output=obs.obs_output_create(info.id,info.id,nullptr,nullptr);
        if(!output)return false;
        obs.obs_output_set_video_encoder(output,encoder);
        {std::lock_guard lock(mutex);receiving=true;}
        if(!obs.obs_output_start(output))return false;
        // There should be no raw video consumer in this process. libobs may
        // reroute to a RAM encoder while keeping the original ID and flags.
        if(obs.video_output_active(video))throw std::runtime_error("OBS requested raw video");
        if constexpr(index!=0){
            auto actual=obs.obs_encoder_video(encoder);
            if(!actual||obs.video_output_active(actual)||!obs.obs_encoder_video_tex_active(encoder,2))
                throw std::runtime_error("OBS requested raw scaled video");
        }
        std::unique_lock lock(mutex);
        ready.wait_for(lock,std::chrono::seconds(3),[this]{return first||failed;});
        auto idr=first;
        if(!idr||failed)return false;
        lock.unlock();
        AvLib av(bin);
        if(!decodes(av,*idr))throw std::runtime_error("H264 profile or IDR decode failed");
        fprintf(stderr,"Texture ok: %s raw=0 H264 decoded %dx%d\n",id,w,h);
        {std::lock_guard guard(mutex);if(failed)return false;validated=true;first=nullptr;}
        active=true;
        return true;
    }
    void tick(){
        if(!active)return;
        auto now=webrtc::TimeMillis();
        int target=std::clamp(goal.load(),180000,cap);
        if(target<=rate*1.04)upSince=0;else if(!upSince)upSince=now;
        const bool up=upSince&&now-upSince>=300&&now-changed>=480;
        const bool down=target<rate*.94;
        if(!down&&!up&&(!requestKey.load()||now-lastKey<700||now-receivedKey.load()<350))return;
        if(down||up)rate=std::min(target,rate+1800000);
        requestKey=false;lastKey=changed=now;upSince=0;
        auto& obs=api();void* data=obs.obs_data_create();
        if(data){
            obs.obs_data_set_int(data,"bitrate",rate/1000);
            obs.obs_data_set_int(data,"max_bitrate",rate/1000);
            obs.obs_encoder_update(encoder,data);
            obs.obs_data_release(data);
        }
    }
    bool healthy(){
        std::lock_guard guard(mutex);
        return !failed&&receiving;
    }
};
inline Bridge bridge,middle,low;
inline Bridge& streamAt(int index){return index==0?bridge:index==1?middle:low;}
template<int index> void Bridge::encoded(void*,Packet* p){
    auto& channel=streamAt(index);
    try{channel.accept(p);}
    catch(const std::exception& ex){
        std::lock_guard lock(channel.mutex);
        if(!channel.failed)fprintf(stderr,"Texture %d: %s\n",index,ex.what());
        channel.failed=true;channel.receiving=false;channel.ready.notify_one();
    }
}
// Encoders can finish on different threads. Only compressed packets are queued.
struct Pairing {
    std::mutex lock;
    std::array<std::deque<webrtc::scoped_refptr<Unit>>,2> queues;
    void add(int i,webrtc::scoped_refptr<Unit> u){
        std::lock_guard guard(lock);
        auto& q=queues[i];
        if(u->key)q.clear();
        if(q.size()>=2)q.pop_front();
        q.push_back(std::move(u));
    }
    void attach(Unit& high){
        std::lock_guard guard(lock);
        for(int i=0;i<2;++i){
            auto& q=queues[i];
            if(q.empty())continue;
            high.lower[i]=std::move(q.front());
            q.pop_front();
        }
    }
    void reset(){std::lock_guard guard(lock);for(auto& q:queues)q.clear();}
};
inline Pairing pairing;
inline void closeAll(){
    bridge.close();middle.close();low.close();pairing.reset();
}
inline bool multi(){return middle.active&&low.active;}
}
