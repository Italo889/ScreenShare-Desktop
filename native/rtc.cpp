#include <winsock2.h>
#include "rtc-encoder.hpp"

#include "api/audio/create_audio_device_module.h"
#include "api/audio_codecs/builtin_audio_decoder_factory.h"
#include "api/audio_codecs/builtin_audio_encoder_factory.h"
#include "recovery.hpp"
#include "api/environment/environment_factory.h"
#include "api/make_ref_counted.h"
#include "api/notifier.h"
#include "api/video/nv12_buffer.h"
#include "common_video/include/video_frame_buffer_pool.h"
#include "api/video_codecs/builtin_video_decoder_factory.h"
#include "media/base/video_broadcaster.h"
#include "pc/video_track_source.h"
#include "rtc_base/ssl_adapter.h"
#include "rtc_base/thread.h"
#include "rtc_base/time_utils.h"



#include <iostream>
#include <filesystem>
#include <future>
#include <mutex>
#include <set>
#include <thread>

using namespace webrtc;
using namespace std::chrono;
namespace {
using Notify=void(*)(const char*);
Notify notify=nullptr;
void emit(const std::string& text){notify(text.c_str());}
class Video:public VideoTrackSource {
    VideoBroadcaster broadcaster;
    VideoSourceInterface<VideoFrame>* source() override{return &broadcaster;}
public:
    Video():VideoTrackSource(false){SetState(kLive);}
    void push(scoped_refptr<VideoFrameBuffer> buffer){
        broadcaster.OnFrame(VideoFrame::Builder().set_video_frame_buffer(buffer).set_timestamp_us(TimeMicros()).build());
    }
};
class Audio:public Notifier<AudioSourceInterface> {
    std::mutex mutex_;
    std::set<AudioTrackSinkInterface*> sinks;
public:
    SourceState state()const override{return kLive;}
    bool remote()const override{return false;}
    void AddSink(AudioTrackSinkInterface* s)override{std::lock_guard l(mutex_);sinks.insert(s);}
    void RemoveSink(AudioTrackSinkInterface* s)override{std::lock_guard l(mutex_);sinks.erase(s);}
    void push(const int16_t* data){
        std::lock_guard l(mutex_);
        for(auto* s:sinks)s->OnData(data,16,48000,2,480,TimeMillis());
    }
};
struct PeerEvents:PeerConnectionObserver{
    using P=PeerConnectionInterface;
    void OnSignalingChange(P::SignalingState)override{}
    void OnIceGatheringChange(P::IceGatheringState s)override{fprintf(stderr,"RTC gathering %d\n",int(s));}
    void OnIceCandidate(const IceCandidate*)override{fprintf(stderr,"RTC candidate ready\n");}
    void OnDataChannel(scoped_refptr<DataChannelInterface>)override{}
    void OnConnectionChange(P::PeerConnectionState s)override{
        using S=P::PeerConnectionState;
        if(s==S::kConnected)emit("CONNECTED");
        if(s==S::kDisconnected)emit("DISCONNECTED");
        if(s==S::kFailed)emit("FAILED");
    }
};
struct Offer:CreateSessionDescriptionObserver{
    std::promise<SessionDescriptionInterface*> p;
    void OnSuccess(SessionDescriptionInterface* d)override{p.set_value(d);}
    void OnFailure(RTCError)override{p.set_value(nullptr);}
};
struct Applied:SetSessionDescriptionObserver{
    std::promise<bool> p;
    void OnSuccess()override{p.set_value(true);}
    void OnFailure(RTCError e)override{fprintf(stderr,"RTC SDP error %d\n",int(e.type()));p.set_value(false);}
};
template<class T>T awaitResult(std::promise<T>& p){
    auto f=p.get_future();
    if(f.wait_for(seconds(10))!=std::future_status::ready)throw std::runtime_error("RTC timeout");
    return f.get();
}
// One session per child process. OBS detaches both callbacks before shutdown.
struct Config { int width,height,fps,cap,multi,backend; };
std::array<int,3> layerRates(Config c){
    return {c.height==1080?700000:400000,c.height==1080?2500000:1300000,c.cap};
}
#include "local-layers.hpp"
std::unique_ptr<LocalLayers> localLayers;
Config cfg{};
Counters counts;
std::mutex state,audioState;
std::condition_variable cv;
bool stopped=false;
std::string answerText;
scoped_refptr<Video> screen;
scoped_refptr<Audio> sound;
std::unique_ptr<H264Encoder> test;
VideoFrameBufferPool pool(false,6);
int stream(AvLib& api,bool offerOnly=false){
    const int cap=cfg.cap;
    auto network=Thread::CreateWithSocketServer(),worker=Thread::Create(),signaling=Thread::Create();
    if(!network->Start()||!worker->Start()||!signaling->Start())throw std::runtime_error("RTC threads");
    auto env=CreateEnvironment(std::make_unique<recovery::Options>());
    auto dummy=CreateAudioDeviceModule(env,AudioDeviceModule::kDummyAudio);
    if(!dummy)throw std::runtime_error("No virtual ADM");
    PeerConnectionFactoryDependencies core;
    core.network_thread=network.get();core.worker_thread=worker.get();core.signaling_thread=signaling.get();
    core.env=env;core.adm=dummy;
    core.audio_encoder_factory=CreateBuiltinAudioEncoderFactory();
    core.audio_decoder_factory=CreateBuiltinAudioDecoderFactory();
    core.video_encoder_factory=std::make_unique<RtcFactory>(api,counts,cap,cfg.multi!=0);
    core.video_decoder_factory=CreateBuiltinVideoDecoderFactory();
    const auto [low,middle,highest]=layerRates(cfg);
    const int transportCap=cap+700000+(cfg.multi?middle+low:0);
    core.network_controller_factory=std::make_unique<recovery::Factory>(transportCap);
    EnableMedia(core);
    auto factory=CreateModularPeerConnectionFactory(std::move(core));
    if(!factory)throw std::runtime_error("RTC factory");
    PeerEvents events;
    using P=PeerConnectionInterface;
    P::RTCConfiguration config;
    config.pacer_burst_interval=TimeDelta::Millis(3);
    config.bundle_policy=P::kBundlePolicyMaxBundle;
    config.tcp_candidate_policy=P::kTcpCandidatePolicyDisabled;
    config.sdp_semantics=SdpSemantics::kUnifiedPlan;
    PeerConnectionDependencies deps(&events);
    auto result=factory->CreatePeerConnectionOrError(config,std::move(deps));
    if(!result.ok())throw std::runtime_error("Peer creation");
    auto pc=result.MoveValue();
    auto video=make_ref_counted<Video>();
    auto audio=make_ref_counted<Audio>();
    RtpTransceiverInit init;
    init.direction=RtpTransceiverDirection::kSendOnly;init.stream_ids={"share"};
    init.send_encodings.resize(1);init.send_encodings[0].max_bitrate_bps=160000;
    auto at=pc->AddTransceiver(factory->CreateAudioTrack("sound",audio.get()),init);
    if(!at.ok())throw std::runtime_error("Audio track");
    init.send_encodings[0].max_bitrate_bps=cap;init.send_encodings[0].max_framerate=cfg.fps;
    if(cfg.multi){
        // libwebrtc allocates low to high. The viewer prioritises a, b, c.
        init.send_encodings.resize(3);
        auto layer=[&](int index,const char* rid,double scale,int fps,int bps){
            auto& enc=init.send_encodings[index];
            enc.rid=rid;enc.scale_resolution_down_by=scale;
            enc.max_bitrate_bps=bps;enc.max_framerate=fps;
            enc.num_temporal_layers=1;
        };
        layer(0,"c",3,20,low);layer(1,"b",1.5,30,middle);layer(2,"a",1,cfg.fps,highest);
    }
    auto vt=pc->AddTransceiver(factory->CreateVideoTrack(video,"picture"),init);
    if(!vt.ok())throw std::runtime_error("Video track");
    BitrateSettings rates;
    rates.start_bitrate_bps=std::min(cfg.multi?8100000:6600000,transportCap-700000);rates.max_bitrate_bps=transportCap;
    if(!pc->SetBitrate(rates).ok())throw std::runtime_error("RTC bitrate");
    auto offer=make_ref_counted<Offer>();
    pc->CreateOffer(offer.get(),P::RTCOfferAnswerOptions());
    std::unique_ptr<SessionDescriptionInterface> desc(awaitResult(offer->p));
    if(!desc)throw std::runtime_error("CreateOffer");
    std::string sdp=desc->ToString();
    if(cfg.multi&&sdp.find("a=simulcast:send c;b;a")==std::string::npos)
        throw std::runtime_error("Simulcast offer missing");
    if(offerOnly){
        for(auto rid:{"a","b","c"})
            if(sdp.find(std::string("a=rid:")+rid+" send")==std::string::npos)
                throw std::runtime_error("missing RID");
        pc->Close();emit("OFFER_OK");return 0;
    }
    auto local=make_ref_counted<Applied>();
    pc->SetLocalDescription(local.get(),desc.release());
    if(!awaitResult(local->p))throw std::runtime_error("SetLocalDescription");
    emit("OFFER "+sdp);
    std::unique_lock lock(state);
    if(!cv.wait_for(lock,seconds(30),[]{return stopped||!answerText.empty();})||stopped){
        lock.unlock();pc->Close();return 2;
    }
    auto answer=CreateSessionDescription(SdpType::kAnswer,answerText);
    lock.unlock();
    if(!answer)throw std::runtime_error("Invalid answer");
    auto remote=make_ref_counted<Applied>();
    pc->SetRemoteDescription(remote.get(),answer.release());
    if(!awaitResult(remote->p))throw std::runtime_error("SetRemoteDescription");
    lock.lock(); screen=video;
    {std::lock_guard guard(audioState);sound=audio;}
    cv.wait(lock,[]{return stopped;});
    screen=nullptr;
    {std::lock_guard guard(audioState);sound=nullptr;}
    lock.unlock();
    pc->Close();
    return counts.failed?3:0;
}
}

#define API extern "C" __declspec(dllexport)
API int Run(const wchar_t* dir, Config config, Notify cb,int local){
    cfg=config;counts.fps=cfg.fps;counts.height=cfg.height;notify=cb;
    WSADATA wsa{};
    if(WSAStartup(MAKEWORD(2,2),&wsa))return 3;
    if(!InitializeSSL()){WSACleanup();return 3;}
    int rc=1;
    try{
        AvLib api(dir);
        counts.texture=gpu::bridge.active;
        std::unique_ptr<H264Encoder> hw;
        if(!counts.texture){
            hw=H264Encoder::open(api,static_cast<Backend>(cfg.backend),cfg.width,cfg.height,cfg.fps,cfg.cap);
            counts.backend=hw->backend;
        }
        emit(std::string("ENCODER ")+encoderName(counts.backend)+(counts.texture?" · GPU":""));
        if(local==2){hw.reset();rc=stream(api,true);}
        else if(local){
            std::unique_lock lock(state);
            if(cfg.multi||counts.texture){
                hw.reset();
                counts.firstViewerMs=TimeMillis()-30000;
                localLayers=std::make_unique<LocalLayers>(api,counts,cfg);
            }else test=std::move(hw);
            emit("LOCAL");
            cv.wait(lock,[]{return stopped;});
            test.reset();localLayers.reset();
            rc=counts.failed?3:0;
        }else {hw.reset();rc=stream(api);}
    }catch(const std::exception& e){fprintf(stderr,"Transport %s\n",e.what());}
    CleanupSSL();WSACleanup();
    return rc;
}
// Called by the engine on its control thread, never by the OBS callback.
API int AdapterVendor(){
    try{return gpu::api().vendor();}catch(...){return 0;}
}
static void deliverCompressed(webrtc::scoped_refptr<gpu::Unit>);
API int TryTexture(const wchar_t* bin,const char* id,void* settings,int w,int h,int rate,int cap,int backend){
    try{
        gpu::bridge.deliver=deliverCompressed;
        if(gpu::bridge.open(bin,id,settings,w,h,rate,cap)){
            counts.backend=static_cast<Backend>(backend);
            return 1;
        }
    }catch(const std::exception& e){fprintf(stderr,"Texture: %s\n",e.what());}
    try{gpu::bridge.close();}catch(...){}
    return 0;
}
API void CloseTexture(){if(gpu::bridge.active)gpu::bridge.close();}
API void Answer(const char* text){std::lock_guard l(state);answerText=text;cv.notify_all();}
API void Viewer(){if(counts.firstViewerMs<0)counts.firstViewerMs=TimeMillis();}
API void Stop(){std::lock_guard l(state);stopped=true;cv.notify_all();}
API int Stats(int64_t* bytes,int* high,int* medium,int* low){
    gpu::bridge.tick();
    *high=counts.layerFrames[0];*medium=counts.layerFrames[1];*low=counts.layerFrames[2];
    *bytes=counts.bytes;
    return counts.failed?-1:counts.frames.load();
}
struct Picture{uint8_t* data[8];uint32_t stride[8];uint64_t timestamp;};
struct Samples{int16_t* data[8];uint32_t frames;uint64_t timestamp;};
API void OnPicture(void*,Picture* p){
    std::lock_guard l(state);
    if((!screen&&!test&&!localLayers)||counts.failed||!p||!p->data[0]||!p->data[1])return;
    try{
        if(p->stride[0]<unsigned(cfg.width)||p->stride[1]<unsigned(cfg.width))throw std::runtime_error("invalid stride");
        auto copy=[&](uint8_t* y,int sy,uint8_t* uv,int su){
            for(int j=0;j<cfg.height;j++)std::memcpy(y+j*sy,p->data[0]+j*p->stride[0],cfg.width);
            for(int j=0;j<cfg.height/2;j++)std::memcpy(uv+j*su,p->data[1]+j*p->stride[1],cfg.width);
        };
        if(test){
            auto f=test->prepare();
            copy(f->planes[0],f->stride[0],f->planes[1],f->stride[1]);
            if(auto packet=test->submit(false)){++counts.layerFrames[0];++counts.frames;counts.bytes+=packet->size;}
        }else{
            auto f=pool.CreateNV12Buffer(cfg.width,cfg.height);
            if(!f)return;
            copy(f->MutableDataY(),f->StrideY(),f->MutableDataUV(),f->StrideUV());
            if(localLayers)localLayers->push(std::move(f));else screen->push(std::move(f));
        }
    }catch(...){counts.failed=true;}
}
API void OnSound(void*,size_t,Samples* p){
    static int16_t chunk[960];static int used=0;
    std::lock_guard l(audioState);
    if(!sound||!p||!p->data[0])return;
    for(unsigned i=0;i<p->frames*2;i++){
        chunk[used++]=p->data[0][i];
        if(used==960){sound->push(chunk);used=0;}
    }
}

static void deliverCompressed(webrtc::scoped_refptr<gpu::Unit> unit){
    // Never block OBS on an encode or a peer shutdown.
    webrtc::scoped_refptr<Video> target;
    {
        std::lock_guard guard(state);
        if(stopped)return;
        if(localLayers){localLayers->push(std::move(unit));return;}
        target=screen;
    }
    if(target)target->push(std::move(unit));
}

#include "receiver.hpp"
