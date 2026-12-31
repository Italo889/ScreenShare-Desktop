#pragma once
#include "nvenc.hpp"
#include "api/video_codecs/video_encoder_factory.h"
#include "api/video_codecs/video_encoder.h"
#include "api/video/encoded_image.h"
#include "modules/video_coding/include/video_codec_interface.h"
#include "libyuv/convert_from.h"
#include "rtc_base/time_utils.h"
#include "media/engine/simulcast_encoder_adapter.h"
#include "modules/video_coding/include/video_error_codes.h"
#include <atomic>
#include <deque>
#include "texture.hpp"

struct Counters {
    int fps=60,height=1080;
    bool texture=false,textureMulti=false;
    std::atomic<int> skipped{0};
    Backend backend=Backend::Auto;
    std::atomic<int> layerFrames[3]{};
    std::atomic<int> requested{0}, rate{0}, frames{0};
    std::atomic<int> slowFrames{0},maxEncodeMs{0};
    std::atomic<int64_t> bytes{0};
    std::atomic<int64_t> firstViewerMs{-1};
    std::atomic<bool> failed{false};
};
class RtcEncoder final:public webrtc::VideoEncoder {
    AvLib& lib;
    Counters& counts;
    std::unique_ptr<H264Encoder> hw;
    webrtc::EncodedImageCallback* callback=nullptr;
    int maxrate,wanted,layer=0;
    bool synced=false;
    uint64_t next=0;
    int64_t amfChanged=-10000;
    int64_t lastChange=-100;
    int goodFrames=0;
    struct Channel {bool synced=false;uint64_t next=0;int target=0;};
    std::array<Channel,3> rid{};
    struct Stamp { int64_t pts; uint32_t rtp; int64_t captured; };
    std::deque<Stamp> pending;
    int audienceLimit()const{
        // Uplink feedback describes the path to the SFU, not the initial
        // forwarding capacity of a newly subscribed receiver.
        const int initial=counts.textureMulti?(counts.height==1080?4400000:3900000):
            (counts.height==1080?6400000:4500000);
        const auto joined=counts.firstViewerMs.load();
        if(joined<0)return std::min(maxrate,initial);
        const auto ramp=std::clamp<int64_t>(webrtc::TimeMillis()-joined-1800,0,12000);
        return std::min(maxrate,initial+int(ramp*900));
    }
    int fail(const char* reason){
        counts.failed=true;
        fprintf(stderr,"H264 %s\n",reason);
        return -1;
    }
    int compressedLayers(const webrtc::VideoFrame& frame,const std::vector<webrtc::VideoFrameType>* types){
        using namespace webrtc;
        auto buffer=frame.video_frame_buffer();
        if(buffer->type()!=VideoFrameBuffer::Type::kNative)return fail("expected compressed layers");
        auto primary=static_cast<const gpu::Unit*>(buffer.get());
        const gpu::Unit* units[]={primary,primary->lower[0].get(),primary->lower[1].get()};
        // Internal counters are high-to-low. The WebRTC offer is c,b,a.
        int last=-1;
        for(int i=0;i<3;i++){
            auto& channel=rid[i];
            auto& output=gpu::streamAt(i);
            auto* unit=units[i];
            if(!channel.target){channel.synced=false;units[i]=nullptr;continue;}
            output.goal=std::min(channel.target,i==0?audienceLimit():output.cap);
            if((!unit||!unit->key)&&types&&types->size()>size_t(2-i)&&(*types)[2-i]==VideoFrameType::kVideoFrameKey)
                output.requestKey=true;
            if(!unit)continue;
            if(unit->width()!=output.width||unit->height()!=output.height)return fail("wrong RID dimensions");
            if(!unit->key&&(!channel.synced||channel.next!=unit->sequence)){
                if(channel.synced)++counts.skipped;
                channel.synced=false;output.requestKey=true;units[i]=nullptr;continue;
            }
            if(last<0)last=i;
        }
        for(int i=2;i>=0;--i){
            auto* unit=units[i];
            if(!unit)continue;
            auto& channel=rid[i];
            EncodedImage out;
            out.SetEncodedData(unit->bytes);
            out.SetSimulcastIndex(2-i);
            out.SetRtpTimestamp(frame.rtp_timestamp());
            out.capture_time_ms_=frame.render_time_ms();
            out._encodedWidth=unit->width();out._encodedHeight=unit->height();
            out.SetFrameType(unit->key?VideoFrameType::kVideoFrameKey:VideoFrameType::kVideoFrameDelta);
            CodecSpecificInfo info{};info.codecType=kVideoCodecH264;
            info.end_of_picture=i==last;
            info.codecSpecific.H264={H264PacketizationMode::NonInterleaved,0xff,false,unit->key};
            channel.synced=callback->OnEncodedImage(out,&info).error==EncodedImageCallback::Result::OK;
            channel.next=unit->sequence+1;
            if(!channel.synced){gpu::streamAt(i).requestKey=true;continue;}
            ++counts.frames;++counts.layerFrames[i];counts.bytes+=unit->bytes->size();
        }
        return 0;
    }
public:
    RtcEncoder(AvLib& api,Counters& stats,int ceiling):lib(api),counts(stats),maxrate(ceiling),wanted(ceiling){}
    int InitEncode(const webrtc::VideoCodec* codec,const Settings&) override {
        try{
            if(!codec)return fail("no codec");
            if(counts.textureMulti){
                if(codec->numberOfSimulcastStreams!=3)return fail("three RIDs required");
                for(int i=0;i<3;i++){
                    const auto& layerConfig=codec->simulcastStream[2-i];
                    auto& obs=gpu::streamAt(i);
                    // At 1280x720, WebRTC rounds 2/3 and 1/3 to 853 and 427.
                    // OBS uses even NV12 widths. Report the actual bitstream
                    // dimensions in compressedLayers, never the rounded request.
                    const bool evenCrop=counts.height==720 && i>0 &&
                        layerConfig.width==(i==1?853:427) && obs.width==layerConfig.width-1;
                    if((layerConfig.width!=obs.width&&!evenCrop)||layerConfig.height!=obs.height)
                        return fail("RID size mismatch");
                    rid[i]={false,0,obs.cap};
                }
                return 0;
            }
            if(codec->numberOfSimulcastStreams>1)return WEBRTC_VIDEO_CODEC_ERR_SIMULCAST_PARAMETERS_NOT_SUPPORTED;
            layer=codec->height==counts.height?0:codec->height>counts.height/2?1:2;
            const int fps=std::clamp<int>(codec->maxFramerate,1,counts.fps);
            lastChange=-100;goodFrames=0;
            wanted=std::clamp(int(codec->startBitrate)*1000,300000,audienceLimit());
            pending.clear();
            synced=false;
            if(counts.texture)return 0;
            hw.reset();
            hw=H264Encoder::open(lib,counts.backend,codec->width,codec->height,fps,wanted);
            counts.rate=wanted;
            fprintf(stderr,"%s H264 %dx%d %d fps at %d\n",encoderName(hw->backend),int(codec->width),int(codec->height),fps,wanted);
            return 0;
        }catch(const std::exception& e){return fail(e.what());}
    }
    int32_t RegisterEncodeCompleteCallback(webrtc::EncodedImageCallback* c) override{callback=c;return 0;}
    int32_t Release() override{hw.reset();return 0;}
    EncoderInfo GetEncoderInfo() const override {
        EncoderInfo e;
        e.implementation_name=encoderName(counts.backend);
        e.has_trusted_rate_controller=true;
        e.is_hardware_accelerated=counts.backend!=Backend::Cpu;
        e.supports_native_handle=counts.texture;
        e.supports_simulcast=counts.textureMulti;
        if(!counts.texture)e.preferred_pixel_formats={webrtc::VideoFrameBuffer::Type::kNV12};
        return e;
    }
    void SetRates(const RateControlParameters& p) override {
        // Encoder and congestion controller exchange bps. Never read the test timer.
        const int target=(int)p.bitrate.get_sum_bps();
        counts.requested=target;
        if(counts.textureMulti){
            for(int i=0;i<3;i++){
                auto& output=gpu::streamAt(i);
                auto& channel=rid[i];
                int nextRate=std::min(output.cap,int(p.bitrate.GetSpatialLayerSum(2-i)));
                if(!nextRate){channel.synced=false;output.goal=180000;}
                else if(!channel.target)output.requestKey=true;
                channel.target=nextRate;
            }
            return;
        }
        if(target>0)wanted=std::clamp(target,180000,maxrate);
        if(counts.texture)gpu::bridge.goal=std::min(wanted,audienceLimit());
    }
    int32_t Encode(const webrtc::VideoFrame& frame,const std::vector<webrtc::VideoFrameType>* types) override {
        using namespace webrtc;
        if((!counts.texture&&!hw)||!callback)return fail("uninitialized");
        try{
            const auto begin=TimeMicros();
            if(counts.textureMulti)return compressedLayers(frame,types);
            const auto source=frame.video_frame_buffer();

            const bool idr=types&&std::find(types->begin(),types->end(),VideoFrameType::kVideoFrameKey)!=types->end();
            if(counts.texture){
                if(source->type()!=VideoFrameBuffer::Type::kNative)return fail("expected H264 texture output");
                auto unit=static_cast<const gpu::Unit*>(source.get());
                gpu::bridge.goal=std::min(wanted,audienceLimit());
                if(!unit->key&&(idr||!synced||unit->sequence!=next)){
                    if(synced&&unit->sequence!=next)++counts.skipped;
                    // Do not forward a broken prediction chain. PLI also asks the
                    // hardware to refresh, without cutting a healthy stream.
                    gpu::bridge.requestKey=true;
                    if(!synced||unit->sequence!=next){synced=false;return 0;}
                }
                synced=true;next=unit->sequence+1;
                EncodedImage out;
                out.SetEncodedData(unit->bytes);
                out.SetRtpTimestamp(frame.rtp_timestamp());out.capture_time_ms_=frame.render_time_ms();
                out._encodedWidth=unit->width();out._encodedHeight=unit->height();
                out.SetFrameType(unit->key?VideoFrameType::kVideoFrameKey:VideoFrameType::kVideoFrameDelta);
                CodecSpecificInfo info{};info.codecType=kVideoCodecH264;
                info.codecSpecific.H264={H264PacketizationMode::NonInterleaved,0xff,false,unit->key};
                auto result=callback->OnEncodedImage(out,&info);
                if(result.error!=EncodedImageCallback::Result::OK){synced=false;gpu::bridge.requestKey=true;return 0;}
                ++counts.frames;++counts.layerFrames[0];counts.bytes+=unit->bytes->size();
                return 0;
            }
            if(source->width()!=hw->width||source->height()!=hw->height)return fail("wrong dimensions");
            // Reconfiguration forces an IDR on this driver. Avoid repeated small increases.
            // Ignore brief positive estimates while a paced probe is in flight.
            const int target=std::min(wanted,audienceLimit());
            goodFrames=target>hw->rate*1.04?goodFrames+1:0;
            bool reset=false;
            const bool down=target<hw->rate*0.94;
            if(down || (hw->index-lastChange>=hw->fps/2 && goodFrames>=hw->fps/3)){
                int bps=std::min(target,hw->rate+1800000);
                if(hw->backend==Backend::Amd){
                    // FFmpeg 7.1 AMF applies the target when opening the context.
                    // Reopen only for sustained growth or a substantial drop.
                    auto now=TimeMillis();
                    if((target<hw->rate*.80 && now-amfChanged>=550) ||
                       (target>hw->rate*1.18 && now-amfChanged>=2000)){
                        int w=hw->width,h=hw->height,fps=hw->fps;
                        hw.reset();pending.clear();
                        hw=H264Encoder::open(lib,Backend::Amd,w,h,fps,bps);
                        amfChanged=now;reset=true;
                    }
                }else hw->setRate(bps);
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
            const bool refresh=joined>=0&&TimeMillis()-joined<3500&&hw->index%hw->fps==0;
            pending.push_back({hw->index,frame.rtp_timestamp(),frame.render_time_ms()});
            const auto* received=hw->submit(idr||refresh||reset);
            const auto elapsed=TimeMicros()-begin;
            if(elapsed>1000000/hw->fps)++counts.slowFrames;
            counts.maxEncodeMs=std::max(counts.maxEncodeMs.load(),int(elapsed/1000));
            if(!received)return pending.size()<=6?0:fail("encoder queue stalled");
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
            ++counts.layerFrames[layer];++counts.frames;counts.bytes+=packet.size;
            return 0;
        }catch(const std::exception& e){return fail(e.what());}
    }
};
struct LayerFactory final:webrtc::VideoEncoderFactory{
    AvLib& lib;
    Counters& counts;
    int cap;
    LayerFactory(AvLib& api,Counters& stats,int bitrate):lib(api),counts(stats),cap(bitrate){}
    std::vector<webrtc::SdpVideoFormat> GetSupportedFormats() const override{
        return {webrtc::SdpVideoFormat("H264",{{"profile-level-id","42e02a"},{"level-asymmetry-allowed","1"},{"packetization-mode","1"}})};
    }
    std::unique_ptr<webrtc::VideoEncoder> Create(const webrtc::Environment&,const webrtc::SdpVideoFormat& format) override{
        if(format.name!="H264")return nullptr;
        return std::make_unique<RtcEncoder>(lib,counts,cap);
    }
};

struct RtcFactory final:webrtc::VideoEncoderFactory{
    LayerFactory layers;
    bool simulcast;
    RtcFactory(AvLib& api,Counters& counts,int cap,bool enabled):layers(api,counts,cap),simulcast(enabled){}
    std::vector<webrtc::SdpVideoFormat> GetSupportedFormats() const override{return layers.GetSupportedFormats();}
    std::unique_ptr<webrtc::VideoEncoder> Create(const webrtc::Environment& env,const webrtc::SdpVideoFormat& format) override{
        if(!simulcast||layers.counts.textureMulti)return layers.Create(env,format);
        return std::make_unique<webrtc::SimulcastEncoderAdapter>(env,&layers,nullptr,format);
    }
};
