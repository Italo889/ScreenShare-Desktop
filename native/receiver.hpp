#pragma once
// Receiver only. Never creates a camera, desktop source, microphone track or encoder.
#include "libyuv/convert_argb.h"
#include "libyuv/scale.h"
#include "api/video/i420_buffer.h"
#include "api/video_codecs/builtin_video_encoder_factory.h"

#include "watch-h264.hpp"
#include "display.hpp"
namespace watch {
using IceFn=void(*)(const char*,int,const char*);
struct Receiver final:PeerConnectionObserver,VideoSinkInterface<VideoFrame>,AudioTrackSinkInterface {
    using P=PeerConnectionInterface;
    std::unique_ptr<webrtc::Thread> network=webrtc::Thread::CreateWithSocketServer(),
        worker=webrtc::Thread::Create(),signal=webrtc::Thread::Create();
    scoped_refptr<PeerConnectionFactoryInterface> factory;
    scoped_refptr<P> pc;
    std::shared_ptr<metrics::Store> stats=std::make_shared<metrics::Store>();
    scoped_refptr<VideoTrackInterface> video;
    scoped_refptr<AudioTrackInterface> audio;
    std::shared_ptr<DecodeState> decode;
    IceFn ice=nullptr;
    std::atomic<int> status{0},frames{0},audioChunks{0};
    std::atomic<double> volume{0.8};
    std::atomic<bool> volumePending{false};
    std::mutex image;
    scoped_refptr<VideoFrameBuffer> latest,display;
    scoped_refptr<I420Buffer> scaledFrame;
    std::thread render;
    std::condition_variable wake;
    std::atomic<int> presented{0},viewWidth{0},viewHeight{0},gpuState{0};
    bool finish=false,dirty=false;
    void paint(HWND window,bool eco){
        try{
            Display screen(window,eco,decode->device);
            auto due=steady_clock::now();
            for(;;){
                std::unique_lock lock(image);
                wake.wait(lock,[&]{return dirty||finish;});
                if(finish)return;
                if(eco)wake.wait_until(lock,due,[&]{return finish;});
                if(finish)return;
                auto frame=latest;
                dirty=false;
                lock.unlock();
                if(!frame||IsIconic(GetAncestor(window,GA_ROOT)))continue;
                due=steady_clock::now()+microseconds(33334);
                bool shown=false;
                if(frame->type()==VideoFrameBuffer::Type::kNative){
                    // The H.264 factory is the only producer of native frames.
                    auto texture=dynamic_cast<GpuFrame*>(frame.get());
                    if(!texture)throw std::runtime_error("Unknown native frame");
                    if(decode->disable)continue;
                    try{
                        shown=screen.draw(*texture);
                        if(shown)++decode->gpuDraws;
                    }catch(...){
                        decode->disable=true;
                        if(FAILED(decode->device->GetDeviceRemovedReason()))throw;
                        continue;
                    }
                }else{
                    auto src=frame->ToI420();
                    if(!src)throw std::runtime_error("No I420");
                    shown=screen.draw(*src);
                }
                if(shown){
                    viewWidth=frame->width();viewHeight=frame->height();
                    ++presented;gpuState=1;
                }
            }
        }catch(...){decode->disable=true;gpuState=-1;}
    }
    bool winsock=false,ssl=false;
    void OnSignalingChange(P::SignalingState) override{}
    void OnIceGatheringChange(P::IceGatheringState) override{}
    void OnDataChannel(scoped_refptr<DataChannelInterface>) override{}
    void OnIceCandidate(const IceCandidate* candidate) override{
        if(ice&&candidate)ice(candidate->sdp_mid().c_str(),candidate->sdp_mline_index(),candidate->ToString().c_str());
    }
    void OnConnectionChange(P::PeerConnectionState state) override{
        using S=P::PeerConnectionState;
        if(state==S::kConnected)status=1;
        else if(state==S::kFailed||state==S::kClosed)status=-1;
        else if(state==S::kDisconnected)status=-2;
    }
    void OnData(const void*,int,int,size_t,size_t) override{++audioChunks;}
    void OnFrame(const VideoFrame& f) override{
        if(f.width()<2||f.height()<2||f.width()>4096||f.height()>4096)return;
        std::lock_guard lock(image);
        latest=f.video_frame_buffer();++frames;dirty=true;wake.notify_one();
    }
    void OnTrack(scoped_refptr<RtpTransceiverInterface> transceiver) override{
        auto track=transceiver->receiver()->track();
        if(track->kind()==MediaStreamTrackInterface::kVideoKind){
            if(video)video->RemoveSink(this);
            video=static_cast<VideoTrackInterface*>(track.get());
            video->AddOrUpdateSink(this,VideoSinkWants{});
        }else if(track->kind()==MediaStreamTrackInterface::kAudioKind){
            if(audio)audio->RemoveSink(this);
            audio=static_cast<AudioTrackInterface*>(track.get());
            audio->GetSource()->SetVolume(volume.load());
            audio->AddSink(this);
        }
    }
    void begin(IceFn fn,bool stun,const wchar_t* bin,bool forceCpu){
        ice=fn;
        WSADATA data{};
        winsock=WSAStartup(MAKEWORD(2,2),&data)==0;
        if(!winsock||!(ssl=InitializeSSL()))throw std::runtime_error("SSL");
        if(!network->Start()||!worker->Start()||!signal->Start())throw std::runtime_error("RTC threads");
        auto env=CreateEnvironment();
        PeerConnectionFactoryDependencies core;
        core.network_thread=network.get();core.worker_thread=worker.get();core.signaling_thread=signal.get();
        core.env=env;
        core.adm=CreateAudioDeviceModule(env,AudioDeviceModule::kWindowsCoreAudio);
        if(!core.adm)throw std::runtime_error("Audio device");
        core.audio_decoder_factory=CreateBuiltinAudioDecoderFactory();
        core.audio_encoder_factory=CreateBuiltinAudioEncoderFactory();
        decode=std::make_shared<DecodeState>(bin,forceCpu);
        core.video_decoder_factory=std::make_unique<Decoders>(decode);
        core.video_encoder_factory=CreateBuiltinVideoEncoderFactory();
        EnableMedia(core);
        factory=CreateModularPeerConnectionFactory(std::move(core));
        if(!factory)throw std::runtime_error("RTC factory");
        P::RTCConfiguration config;
        config.bundle_policy=P::kBundlePolicyMaxBundle;
        config.sdp_semantics=SdpSemantics::kUnifiedPlan;
        if(stun){
            P::IceServer server;
            server.urls.push_back("stun:stun.cloudflare.com:3478");config.servers.push_back(server);
        }
        auto result=factory->CreatePeerConnectionOrError(config,PeerConnectionDependencies(this));
        if(!result.ok())throw std::runtime_error("RTC peer");
        pc=result.MoveValue();
        pc->SetAudioRecording(false);
        pc->SetAudioPlayout(true);
    }
    std::string answer(const char* offer){
        auto description=CreateSessionDescription(SdpType::kOffer,offer);
        if(!description)throw std::runtime_error("Invalid offer");
        auto remote=make_ref_counted<Applied>();
        pc->SetRemoteDescription(remote.get(),description.release());
        if(!awaitResult(remote->p))throw std::runtime_error("Remote description");
        for(auto& t:pc->GetTransceivers()){
            if(!t->stopped()&&!t->SetDirectionWithError(RtpTransceiverDirection::kRecvOnly).ok())
                throw std::runtime_error("Receiver direction");
        }
        auto response=make_ref_counted<Offer>();
        pc->CreateAnswer(response.get(),P::RTCOfferAnswerOptions());
        std::unique_ptr<SessionDescriptionInterface> sdp(awaitResult(response->p));
        if(!sdp)throw std::runtime_error("Answer");
        auto text=sdp->ToString();
        if(text.find("m=video ")==std::string::npos||text.find("m=video 0 ")!=std::string::npos)
            throw std::runtime_error("No video codec");
        auto local=make_ref_counted<Applied>();
        pc->SetLocalDescription(local.get(),sdp.release());
        if(!awaitResult(local->p))throw std::runtime_error("Local description");
        return text;
    }
    ~Receiver(){
        {std::lock_guard lock(image);finish=true;wake.notify_one();}
        if(render.joinable())render.join();
        if(pc){
            signal->BlockingCall([this]{
                if(video)video->RemoveSink(this);
                if(audio)audio->RemoveSink(this);
                video=nullptr;audio=nullptr;
            });
            pc->Close();pc=nullptr;
        }
        latest=nullptr;display=nullptr;scaledFrame=nullptr;
        factory=nullptr;
        signal.reset();worker.reset();network.reset();
        if(ssl)CleanupSSL();
        if(winsock)WSACleanup();
    }
};
}
API void* ViewOpen(const wchar_t* bin,watch::IceFn ice,int stun,int forceCpu){
    try{
        auto r=std::make_unique<watch::Receiver>();
        r->begin(ice,stun!=0,bin,forceCpu!=0);
        return r.release();
    }catch(...){return nullptr;}
}
API int ViewAnswer(watch::Receiver* r,const char* offer,char* out,int size){
    try{
        auto text=r->answer(offer);
        if(text.size()>=size_t(size))return 0;
        std::memcpy(out,text.c_str(),text.size()+1);return int(text.size());
    }catch(const std::exception& e){fprintf(stderr,"Receiver: %s\n",e.what());return 0;}
}
API void ViewCandidate(watch::Receiver* r,const char* mid,int line,const char* sdp){
    std::unique_ptr<IceCandidate> c(CreateIceCandidate(mid,line,sdp,nullptr));
    if(c)r->pc->AddIceCandidate(c.get());
}
API void ViewVolume(watch::Receiver* r,double level){
    r->volume=std::clamp(level,0.,1.);
    // Slider events need not wait for signaling. Coalesce pending updates,
    // clearing the flag before reading so the final value cannot be lost.
    // Receiver teardown drains the signaling thread before releasing the track.
    if(!r->volumePending.exchange(true)){
        r->signal->PostTask([r]{
            r->volumePending=false;
            if(r->audio)r->audio->GetSource()->SetVolume(r->volume.load());
        });
    }
}
API void ViewUseCpu(watch::Receiver* r){r->decode->disable=true;}
API int ViewDecoder(watch::Receiver* r,int* hw,int* cpu,int* draws,int* reads){
    auto& s=*r->decode;
    *hw=s.hardware;*cpu=s.software;*draws=s.gpuDraws;*reads=s.readbacks;
    return s.path;
}
API int ViewStats(watch::Receiver* r,int* frames,int* chunks){
    *frames=r->frames;*chunks=r->audioChunks;return r->status;
}
// UI consumes only the newest frame. No unbounded queue or managed pixel arrays.
API int ViewNext(watch::Receiver* r,int* w,int* h){
    std::lock_guard lock(r->image);
    if(!r->latest)return 0;
    r->display=std::move(r->latest);
    *w=r->display->width();*h=r->display->height();return 1;
}
API int ViewPaint(watch::Receiver* r,uint8_t* dst,int stride,int w,int h){
    try{
        auto frame=std::move(r->display);
        if(!frame||!dst||w<1||h<1||w>frame->width()||h>frame->height()||stride<w*4)return 0;
        auto src=frame->ToI420();
        if(!src)return 0;
        if(w!=src->width()||h!=src->height()){
            if(!r->scaledFrame||r->scaledFrame->width()!=w||r->scaledFrame->height()!=h)r->scaledFrame=I420Buffer::Create(w,h);
            auto& b=r->scaledFrame;
            if(libyuv::I420Scale(src->DataY(),src->StrideY(),src->DataU(),src->StrideU(),src->DataV(),src->StrideV(),
                src->width(),src->height(),b->MutableDataY(),b->StrideY(),b->MutableDataU(),b->StrideU(),
                b->MutableDataV(),b->StrideV(),w,h,libyuv::kFilterBilinear))return 0;
            src=b;
        }
        return libyuv::I420ToARGB(src->DataY(),src->StrideY(),src->DataU(),src->StrideU(),src->DataV(),src->StrideV(),dst,stride,w,h)==0;
    }catch(...){return 0;}
}
API void ViewClose(watch::Receiver* r){delete r;}

API int ViewDisplay(watch::Receiver* r,HWND window,int eco,int* shown,int* w,int* h){
    if(!r->render.joinable()){
        if(!window)return -1;
        try{r->render=std::thread([=]{r->paint(window,eco!=0);});}
        catch(...){return -1;}
    }
    *shown=r->presented;*w=r->viewWidth;*h=r->viewHeight;
    return r->gpuState;
}
