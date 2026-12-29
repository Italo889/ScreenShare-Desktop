// Offline diagnostic. Generate a few synthetic frames without a room, screen or microphone.
#include <winsock2.h>
#include "../native/rtc-encoder.hpp"
#include "api/video/nv12_buffer.h"
#include "api/environment/environment_factory.h"
#include <filesystem>
using namespace webrtc;
struct Sink final:EncodedImageCallback{
    int received[3]{},keys[3]{};
    bool invalid=false;
    Result OnEncodedImage(const EncodedImage& frame,const CodecSpecificInfo*) override{
        auto id=frame.SimulcastIndex().value_or(-1);
        if(id<0||id>2||frame.size()==0||frame._encodedHeight!=std::array<int,3>{360,720,1080}[id])invalid=true;
        else {++received[id];if(frame.IsKey())++keys[id];}
        return Result(Result::OK);
    }
};
// No GPU driver or peer required. Exercise the compressed frame hand-off
// independently of the three-layer NV12 path below.
static bool testCompressed(AvLib& api){
    struct CompressedSink final:EncodedImageCallback{
        std::vector<uint32_t> timestamps;
        Result OnEncodedImage(const EncodedImage& out,const CodecSpecificInfo*)override{
            timestamps.push_back(out.RtpTimestamp());
            return Result(Result::OK);
        }
    } sink;
    Counters stats;
    stats.texture=true;stats.firstViewerMs=TimeMillis()-30000;
    RtcEncoder enc(api,stats,11500000);
    enc.RegisterEncodeCompleteCallback(&sink);
    VideoCodec codec{};
    codec.codecType=kVideoCodecH264;codec.width=1920;codec.height=1080;
    codec.maxFramerate=60;codec.numberOfSimulcastStreams=1;codec.startBitrate=6400;
    if(enc.InitEncode(&codec,VideoEncoder::Settings(VideoEncoder::Capabilities(false),4,1200)))return false;
    auto set=[&](int bps){
        VideoBitrateAllocation rates;rates.SetBitrate(0,0,bps);
        enc.SetRates(VideoEncoder::RateControlParameters(rates,60));
        return gpu::bridge.goal.load();
    };
    if(set(8000000)!=8000000||set(15000000)!=11500000)return false;
    auto send=[&](int seq,bool key){
        auto u=make_ref_counted<gpu::Unit>(1920,1080,seq,key);
        uint8_t sample[]={0,0,0,1,uint8_t(key?0x65:0x41)};
        u->bytes=EncodedImageBuffer::Create(sample,sizeof(sample));
        auto frame=VideoFrame::Builder().set_timestamp_us(1000000+seq*16667)
            .set_rtp_timestamp(seq*1500).set_video_frame_buffer(u).build();
        return enc.Encode(frame,nullptr)==0;
    };
    if(!send(1,true)||!send(2,false)||!send(4,false)||!send(5,false))return false;
    if(!gpu::bridge.requestKey||stats.skipped!=1||stats.frames!=2)return false;
    if(!send(6,true)||!send(7,false))return false;
    enc.Release();
    return !stats.failed&&sink.timestamps==std::vector<uint32_t>{1500,3000,9000,10500};
}
int wmain(int argc,wchar_t** argv){
    if(argc!=3)return 2;
    SetPriorityClass(GetCurrentProcess(),BELOW_NORMAL_PRIORITY_CLASS);
    SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32|LOAD_LIBRARY_SEARCH_USER_DIRS);
    AddDllDirectory(argv[1]);
    AvLib api(argv[1]);
    if(!testCompressed(api))return 7;
    printf("PASS bitrate cap, missing frame, keyframe request and RTP order\n");
    auto env=CreateEnvironment();
    Counters counts;
    auto probe=H264Encoder::open(api,static_cast<Backend>(_wtoi(argv[2])),1920,1080,60,6400000);
    counts.backend=probe->backend;probe.reset();
    RtcFactory factory(api,counts,11500000,true);
    Sink sink;
    auto enc=factory.Create(env,factory.GetSupportedFormats()[0]);
    enc->RegisterEncodeCompleteCallback(&sink);
    VideoCodec codec{};
    codec.codecType=kVideoCodecH264;codec.width=1920;codec.height=1080;
    codec.maxFramerate=60;codec.numberOfSimulcastStreams=3;codec.active=true;
    codec.maxBitrate=14700;codec.startBitrate=8100;codec.minBitrate=100;codec.qpMax=51;
    VideoBitrateAllocation rates;
    for(int i=0;i<3;++i){
        auto& s=codec.simulcastStream[i];
        s.width=640*(i+1);s.height=360*(i+1);
        s.maxFramerate=i==0?20.f:i==1?30.f:60.f;s.active=true;s.qpMax=51;
        s.maxBitrate=s.targetBitrate=i==0?700:i==1?2500:11500;
        s.minBitrate=100;s.SetNumberOfTemporalLayers(1);
        rates.SetBitrate(i,0,s.maxBitrate*1000);
    }
    int result=enc->InitEncode(&codec,VideoEncoder::Settings(VideoEncoder::Capabilities(false),4,1200));
    if(result){fprintf(stderr,"Init error %d\n",result);return 3;}
    enc->SetRates(VideoEncoder::RateControlParameters(rates,60));
    std::vector<VideoFrameType> types(3,VideoFrameType::kVideoFrameKey);
    for(int k=0;k<48;k++){
        auto image=NV12Buffer::Create(1920,1080);
        memset(image->MutableDataUV(),128,image->StrideUV()*540);
        for(int y=0;y<1080;y++){
            auto row=image->MutableDataY()+y*image->StrideY();
            memset(row,16+(y%210),1920);
            memset(row+k*32,225,245);
        }
        auto frame=VideoFrame::Builder().set_timestamp_us(1000000+k*1000000LL/60)
            .set_rtp_timestamp(90000+k*1500).set_video_frame_buffer(image).build();
        if(enc->Encode(frame,&types)!=0){fprintf(stderr,"encode failure\n");return 4;}
        types.assign(3,VideoFrameType::kVideoFrameDelta);
        Sleep(65);
    }
    enc->Release();
    for(int i=0;i<3;++i){
        printf("layer=%dp frames=%d keyframes=%d\n",360*(i+1),sink.received[i],sink.keys[i]);
        if(!sink.received[i]||!sink.keys[i])return 5;
    }
    return sink.invalid||counts.failed?6:0;
}
