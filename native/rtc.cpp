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
    void push(scoped_refptr<NV12Buffer> buffer){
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
struct Config { int width,height,fps,cap; };
Config cfg{};
Counters counts;
std::mutex state;
std::condition_variable cv;
bool stopped=false;
std::string answerText;
scoped_refptr<Video> screen;
scoped_refptr<Audio> sound;
std::unique_ptr<NvEncoder> test;
VideoFrameBufferPool pool(false,6);
int stream(AvLib& api){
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
    core.video_encoder_factory=std::make_unique<NvFactory>(api,counts,cap);
    core.video_decoder_factory=CreateBuiltinVideoDecoderFactory();
    const int transportCap=cap+700000;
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
    auto vt=pc->AddTransceiver(factory->CreateVideoTrack(video,"picture"),init);
    if(!vt.ok())throw std::runtime_error("Video track");
    BitrateSettings rates;
    rates.start_bitrate_bps=std::min(5500000,cap);rates.max_bitrate_bps=transportCap;
    if(!pc->SetBitrate(rates).ok())throw std::runtime_error("RTC bitrate");
    auto offer=make_ref_counted<Offer>();
    pc->CreateOffer(offer.get(),P::RTCOfferAnswerOptions());
    std::unique_ptr<SessionDescriptionInterface> desc(awaitResult(offer->p));
    if(!desc)throw std::runtime_error("CreateOffer");
    std::string sdp=desc->ToString();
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
    lock.lock(); screen=video;sound=audio;
    cv.wait(lock,[]{return stopped;});
    screen=nullptr;sound=nullptr;
    lock.unlock();
    pc->Close();
    return counts.failed?3:0;
}
}

#define API extern "C" __declspec(dllexport)
API int Run(const wchar_t* dir, Config config, Notify cb,int local){
    cfg=config;counts.fps=cfg.fps;notify=cb;
    WSADATA wsa{};
    if(WSAStartup(MAKEWORD(2,2),&wsa))return 3;
    if(!InitializeSSL()){WSACleanup();return 3;}
    int rc=1;
    try{
        AvLib api(dir);
        if(local){
            auto hw=std::make_unique<NvEncoder>(api);
            hw->start(cfg.width,cfg.height,cfg.fps,cfg.cap,"p3",3);
            std::unique_lock lock(state);
            test=std::move(hw);
            emit("LOCAL");
            cv.wait(lock,[]{return stopped;});
            test.reset();
            rc=counts.failed?3:0;
        }else rc=stream(api);
    }catch(const std::exception& e){fprintf(stderr,"Transport %s\n",e.what());}
    CleanupSSL();WSACleanup();
    return rc;
}
API void Answer(const char* text){std::lock_guard l(state);answerText=text;cv.notify_all();}
API void Viewer(){if(counts.firstViewerMs<0)counts.firstViewerMs=TimeMillis();}
API void Stop(){std::lock_guard l(state);stopped=true;cv.notify_all();}
API int Stats(int64_t* bytes){
    *bytes=counts.bytes;
    return counts.failed?-1:counts.frames.load();
}
struct Picture{uint8_t* data[8];uint32_t stride[8];uint64_t timestamp;};
struct Samples{int16_t* data[8];uint32_t frames;uint64_t timestamp;};
API void OnPicture(void*,Picture* p){
    std::lock_guard l(state);
    if((!screen&&!test)||counts.failed||!p||!p->data[0]||!p->data[1])return;
    try{
        if(p->stride[0]<cfg.width||p->stride[1]<cfg.width)throw std::runtime_error("invalid stride");
        auto copy=[&](uint8_t* y,int sy,uint8_t* uv,int su){
            for(int j=0;j<cfg.height;j++)std::memcpy(y+j*sy,p->data[0]+j*p->stride[0],cfg.width);
            for(int j=0;j<cfg.height/2;j++)std::memcpy(uv+j*su,p->data[1]+j*p->stride[1],cfg.width);
        };
        if(test){
            auto f=test->prepare();
            copy(f->planes[0],f->stride[0],f->planes[1],f->stride[1]);
            if(auto packet=test->submit(false)){++counts.frames;counts.bytes+=packet->size;}
        }else{
            auto f=pool.CreateNV12Buffer(cfg.width,cfg.height);
            if(!f)return;
            copy(f->MutableDataY(),f->StrideY(),f->MutableDataUV(),f->StrideUV());
            screen->push(std::move(f));
        }
    }catch(...){counts.failed=true;}
}
API void OnSound(void*,size_t,Samples* p){
    static int16_t chunk[960];static int used=0;
    std::lock_guard l(state);
    if(!sound||!p||!p->data[0])return;
    for(unsigned i=0;i<p->frames*2;i++){
        chunk[used++]=p->data[0][i];
        if(used==960){sound->push(chunk);used=0;}
    }
}
