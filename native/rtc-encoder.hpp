#pragma once
#include "nvenc.hpp"
#include "api/video_codecs/video_encoder_factory.h"
#include "api/video_codecs/video_encoder.h"
#include "api/video/encoded_image.h"
#include "modules/video_coding/include/video_codec_interface.h"
#include "libyuv/convert_from.h"
#include "rtc_base/time_utils.h"
#include <atomic>
#include <deque>

struct Counters {
    int fps=60;
    std::atomic<int> requested{0}, rate{0}, frames{0};
    std::atomic<int> slowFrames{0},maxEncodeMs{0};
    std::atomic<int64_t> bytes{0};
    std::atomic<int64_t> firstViewerMs{-1};
    std::atomic<bool> failed{false};
};
class NvRtc final:public webrtc::VideoEncoder {
    AvLib& lib;
    Counters& counts;
    std::unique_ptr<NvEncoder> hw;
    webrtc::EncodedImageCallback* callback=nullptr;
    int maxrate,wanted;
    int64_t lastChange=-100;
    int goodFrames=0;
    struct Stamp { int64_t pts; uint32_t rtp; int64_t captured; };
    std::deque<Stamp> pending;
    int audienceLimit()const{
        // Uplink feedback describes the path to the SFU, not the initial
        // forwarding capacity of a newly subscribed receiver.
        constexpr int initial=5200000;
        const auto joined=counts.firstViewerMs.load();
        if(joined<0)return std::min(maxrate,initial);
        const auto ramp=std::clamp<int64_t>(webrtc::TimeMillis()-joined-15000,0,15000);
        return std::min(maxrate,initial+int(ramp*450));
    }
    int fail(const char* reason){
        counts.failed=true;
        fprintf(stderr,"NVENC %s\n",reason);
        return -1;
    }
public:
    NvRtc(AvLib& api,Counters& stats,int ceiling):lib(api),counts(stats),maxrate(ceiling),wanted(ceiling){}
    int InitEncode(const webrtc::VideoCodec* codec,const Settings&) override {
        try{
            if(!codec||codec->numberOfSimulcastStreams>1)return fail("single stream required");
            hw=std::make_unique<NvEncoder>(lib);
            wanted=std::clamp(int(codec->startBitrate)*1000,300000,audienceLimit());
            pending.clear();
            hw->start(codec->width,codec->height,counts.fps,wanted,"p3",3);
            counts.rate=wanted;
            fprintf(stderr,"NVENC H264 %dx%d at %d\n",int(codec->width),int(codec->height),wanted);
            return 0;
        }catch(const std::exception& e){return fail(e.what());}
    }
    int32_t RegisterEncodeCompleteCallback(webrtc::EncodedImageCallback* c) override{callback=c;return 0;}
    int32_t Release() override{hw.reset();return 0;}
    EncoderInfo GetEncoderInfo() const override {
        EncoderInfo e;
        e.implementation_name="Native-NVENC";
        e.has_trusted_rate_controller=true;
        e.is_hardware_accelerated=true;
        e.supports_simulcast=false;
        e.preferred_pixel_formats={webrtc::VideoFrameBuffer::Type::kNV12};
        return e;
    }
    void SetRates(const RateControlParameters& p) override {
        // Encoder and congestion controller exchange bps. Never read the test timer.
        const int target=(int)p.bitrate.get_sum_bps();
        counts.requested=target;
        if(target>0)wanted=std::clamp(target,180000,maxrate);
    }
    int32_t Encode(const webrtc::VideoFrame& frame,const std::vector<webrtc::VideoFrameType>* types) override {
        using namespace webrtc;
        if(!hw||!callback)return fail("uninitialized");
        try{
            const auto begin=TimeMicros();
            const auto source=frame.video_frame_buffer();
            if(source->width()!=hw->width||source->height()!=hw->height)return fail("wrong dimensions");
            const bool idr=types&&std::find(types->begin(),types->end(),VideoFrameType::kVideoFrameKey)!=types->end();
            // Reconfiguration forces an IDR on this driver. Avoid repeated small increases.
            // Ignore brief positive estimates while a paced probe is in flight.
            const int target=std::min(wanted,audienceLimit());
            goodFrames=target>hw->rate*1.04?goodFrames+1:0;
            if(target<hw->rate*0.94 || (hw->index-lastChange>=21 && goodFrames>=15)){
                hw->setRate(std::min(target,hw->rate+1800000));
                goodFrames=0;
                lastChange=hw->index;
                counts.rate=hw->rate;
            }
            auto* f=hw->prepare();
            if(source->type()==VideoFrameBuffer::Type::kNV12){
                const auto* in=source->GetNV12();
                for(int j=0;j<hw->height;++j)std::memcpy(f->planes[0]+j*f->stride[0],in->DataY()+j*in->StrideY(),hw->width);
                for(int j=0;j<hw->height/2;++j)std::memcpy(f->planes[1]+j*f->stride[1],in->DataUV()+j*in->StrideUV(),hw->width);
            }else{
                auto i=source->ToI420();
                if(!i||libyuv::I420ToNV12(i->DataY(),i->StrideY(),i->DataU(),i->StrideU(),i->DataV(),i->StrideV(),
                  f->planes[0],f->stride[0],f->planes[1],f->stride[1],hw->width,hw->height)!=0)return fail("I420 conversion");
            }
            // Bound reference-chain length while a new subscriber starts.
            const auto joined=counts.firstViewerMs.load();
            const bool refresh=joined>=0&&TimeMillis()-joined<15000&&hw->index%(counts.fps/2)==0;
            pending.push_back({hw->index,frame.rtp_timestamp(),frame.render_time_ms()});
            const auto* received=hw->submit(idr||refresh);
            const auto elapsed=TimeMicros()-begin;
            if(elapsed>16667)++counts.slowFrames;
            counts.maxEncodeMs=std::max(counts.maxEncodeMs.load(),int(elapsed/1000));
            if(!received)return pending.size()<=3?0:fail("encoder queue stalled");
            const auto& packet=*received;
            const Stamp stamp=pending.front();
            pending.pop_front();
            if(stamp.pts!=packet.pts)return fail("unexpected frame order");
            const bool key=(packet.flags&1)!=0;
            EncodedImage out;
            out.SetEncodedData(EncodedImageBuffer::Create(packet.data,packet.size));
            out.SetRtpTimestamp(stamp.rtp);
            out.capture_time_ms_=stamp.captured;
            out._encodedWidth=hw->width;out._encodedHeight=hw->height;
            out.SetFrameType(key?VideoFrameType::kVideoFrameKey:VideoFrameType::kVideoFrameDelta);
            CodecSpecificInfo info;
            info.codecType=kVideoCodecH264;
            info.codecSpecific.H264={H264PacketizationMode::NonInterleaved,0xff,false,key};
            callback->OnEncodedImage(out,&info);
            ++counts.frames;counts.bytes+=packet.size;
            return 0;
        }catch(const std::exception& e){return fail(e.what());}
    }
};
struct NvFactory final:webrtc::VideoEncoderFactory{
    AvLib& lib;
    Counters& counts;
    int cap;
    NvFactory(AvLib& api,Counters& stats,int bitrate):lib(api),counts(stats),cap(bitrate){}
    std::vector<webrtc::SdpVideoFormat> GetSupportedFormats() const override{
        return {webrtc::SdpVideoFormat("H264",{{"profile-level-id","42e02a"},{"level-asymmetry-allowed","1"},{"packetization-mode","1"}})};
    }
    std::unique_ptr<webrtc::VideoEncoder> Create(const webrtc::Environment&,const webrtc::SdpVideoFormat& format) override{
        if(format.name!="H264")return nullptr;
        return std::make_unique<NvRtc>(lib,counts,cap);
    }
};
