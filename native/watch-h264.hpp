#pragma once
#include "api/video_codecs/video_decoder_factory.h"

#include "libyuv/convert.h"
#include <d3d11_4.h>
extern "C" {
#include <libavcodec/avcodec.h>
#include <libavutil/hwcontext.h>
#include <libavutil/hwcontext_d3d11va.h>
}
static_assert(offsetof(AVFrame,pts)==offsetof(FrameView,pts));
static_assert(offsetof(AVPacket,flags)==offsetof(PacketView,flags));

// The bundled M146 build has VP8/VP9 but no H.264 decoder. Hold a reference
// to each decoded FFmpeg frame until WebRTC and the display release it.
namespace watch {
struct DecodedFrame: I420BufferInterface {
    std::shared_ptr<AvLib> av;
    FrameView* f;
    explicit DecodedFrame(std::shared_ptr<AvLib> lib):av(std::move(lib)),f(av->frame()){}
    ~DecodedFrame() override{if(f)av->frameFree(&f);}
    int width()const override{return f->width;}
    int height()const override{return f->height;}
    const uint8_t* DataY()const override{return f->planes[0];}
    const uint8_t* DataU()const override{return f->planes[1];}
    const uint8_t* DataV()const override{return f->planes[2];}
    int StrideY()const override{return f->stride[0];}
    int StrideU()const override{return f->stride[1];}
    int StrideV()const override{return f->stride[2];}
};

// One adapter per receiver. The decoder and swap chain use the same device,
// including on PCs where the default adapter is integrated graphics.
struct DecodeState {
    std::shared_ptr<AvLib> av;
    std::atomic<int> hardware{0},software{0},path{0},gpuDraws{0},readbacks{0};
    std::atomic<bool> disable{false};
    AVBufferRef* hw=nullptr;
    ID3D11Device* device=nullptr;
    decltype(&av_buffer_ref) ref=nullptr;
    decltype(&av_buffer_unref) unref=nullptr;
    decltype(&av_hwframe_transfer_data) transfer=nullptr;
    explicit DecodeState(const wchar_t* dir,bool forceCpu):av(std::make_shared<AvLib>(dir)){
        if(forceCpu||av->get<decltype(&avcodec_version)>(av->codec,"avcodec_version")()!=LIBAVCODEC_VERSION_INT||
           av->get<decltype(&avutil_version)>(av->util,"avutil_version")()!=LIBAVUTIL_VERSION_INT)return;
        try{
            auto codec=av->get<decltype(&avcodec_find_decoder)>(av->codec,"avcodec_find_decoder")(AV_CODEC_ID_H264);
            auto config=av->get<decltype(&avcodec_get_hw_config)>(av->codec,"avcodec_get_hw_config");
            if(!codec)return;
            for(int i=0;;i++){
                auto c=config(codec,i);
                if(!c)return;
                if(c->device_type==AV_HWDEVICE_TYPE_D3D11VA&&c->pix_fmt==AV_PIX_FMT_D3D11&&
                   (c->methods&AV_CODEC_HW_CONFIG_METHOD_HW_DEVICE_CTX))break;
            }
            ref=av->get<decltype(ref)>(av->util,"av_buffer_ref");
            unref=av->get<decltype(unref)>(av->util,"av_buffer_unref");
            transfer=av->get<decltype(transfer)>(av->util,"av_hwframe_transfer_data");
            auto create=av->get<decltype(&av_hwdevice_ctx_create)>(av->util,"av_hwdevice_ctx_create");
            if(create(&hw,AV_HWDEVICE_TYPE_D3D11VA,nullptr,nullptr,0)<0)return;
            auto dx=static_cast<AVD3D11VADeviceContext*>(reinterpret_cast<AVHWDeviceContext*>(hw->data)->hwctx);
            Microsoft::WRL::ComPtr<ID3D11Multithread> guard;
            if(FAILED(dx->device_context->QueryInterface(IID_PPV_ARGS(&guard))))return;
            guard->SetMultithreadProtected(TRUE);
            if(guard->GetMultithreadProtected())device=dx->device;
        }catch(const std::exception&){/* Optional hardware API. Keep the CPU decoder available. */}
    }
    ~DecodeState(){if(hw)unref(&hw);}
};

struct GpuFrame: VideoFrameBuffer {
    std::shared_ptr<DecodeState> state;
    scoped_refptr<DecodedFrame> storage;
    GpuFrame(std::shared_ptr<DecodeState> s,scoped_refptr<DecodedFrame> p):state(std::move(s)),storage(std::move(p)){}
    Type type()const override{return Type::kNative;}
    int width()const override{return storage->width();}
    int height()const override{return storage->height();}
    ID3D11Texture2D* texture()const{return reinterpret_cast<ID3D11Texture2D*>(storage->f->planes[0]);}
    UINT slice()const{return UINT(reinterpret_cast<uintptr_t>(storage->f->planes[1]));}
    // Only for consumers without D3D11. Normal playback never maps a texture.
    scoped_refptr<I420BufferInterface> ToI420() override{
        ++state->readbacks;
        auto tmp=make_ref_counted<DecodedFrame>(state->av);
        if(!tmp->f||state->transfer(reinterpret_cast<AVFrame*>(tmp->f),reinterpret_cast<AVFrame*>(storage->f),0)<0||
           tmp->f->format!=AV_PIX_FMT_NV12||tmp->width()<width()||tmp->height()<height())return nullptr;
        auto out=I420Buffer::Create(width(),height());
        if(libyuv::NV12ToI420(tmp->DataY(),tmp->StrideY(),tmp->DataU(),tmp->StrideU(),
           out->MutableDataY(),out->StrideY(),out->MutableDataU(),out->StrideU(),
           out->MutableDataV(),out->StrideV(),width(),height()))return nullptr;
        return out;
    }
};

struct H264 final: VideoDecoder {
    std::shared_ptr<DecodeState> state;
    std::shared_ptr<AvLib> av;
    void* ctx=nullptr;
    PacketView* packet=nullptr;
    DecodedImageCallback* callback=nullptr;
    int (*sendPacket)(void*,const PacketView*);
    int (*readFrame)(void*,FrameView*);
    int (*allocate)(PacketView*,int);
    int threads=1;
    bool accelerated=false;
    explicit H264(std::shared_ptr<DecodeState> s):state(std::move(s)),av(state->av){
        sendPacket=av->get<decltype(sendPacket)>(av->codec,"avcodec_send_packet");
        readFrame=av->get<decltype(readFrame)>(av->codec,"avcodec_receive_frame");
        allocate=av->get<decltype(allocate)>(av->codec,"av_new_packet");
    }
    static AVPixelFormat preferGpu(AVCodecContext*,const AVPixelFormat* formats){
        for(;*formats!=AV_PIX_FMT_NONE;++formats)if(*formats==AV_PIX_FMT_D3D11)return *formats;
        return AV_PIX_FMT_NONE;
    }
    bool start(bool gpu){
        Release();
        accelerated=gpu;
        auto decoder=av->get<void*(*)(const char*)>(av->codec,"avcodec_find_decoder_by_name")("h264");
        if(!decoder)return false;
        ctx=av->alloc(decoder);packet=av->packet();
        if(!ctx||!packet)return false;
        if(gpu){
            auto c=static_cast<AVCodecContext*>(ctx);
            c->get_format=preferGpu;
            c->hw_device_ctx=state->ref(state->hw);
            if(!c->hw_device_ctx)return false;
        }
        return av->set(ctx,"threads",gpu?"1":std::to_string(threads).c_str(),1)==0&&
            av->set(ctx,"thread_type","slice",1)==0&&av->set(ctx,"max_pixels","9437184",1)==0&&
            av->open(ctx,decoder,nullptr)==0;
    }
    bool Configure(const Settings& cfg) override{
        threads=std::clamp(cfg.number_of_cores()/2,1,4);
        if(state->device&&!state->disable){
            if(start(true))return true;
            state->disable=true;
        }
        return start(false);
    }
    int32_t RegisterDecodeCompleteCallback(DecodedImageCallback* sink) override{callback=sink;return 0;}
    int32_t Decode(const EncodedImage& in,int64_t) override{
        if(!ctx||!packet||!callback||!in.size()||in.size()>16*1024*1024)return WEBRTC_VIDEO_CODEC_ERROR;
        if(!accelerated)return submit(in);
        if(!state->disable&&SUCCEEDED(state->device->GetDeviceRemovedReason())&&submit(in)==0)return 0;
        // Don't recreate a broken device on every packet. A fresh CPU decoder
        // needs an IDR. Ask WebRTC for one if this packet is a delta.
        state->disable=true;
        if(!start(false)||in.FrameType()!=VideoFrameType::kVideoFrameKey)return WEBRTC_VIDEO_CODEC_ERROR;
        return submit(in);
    }
    int submit(const EncodedImage& in){
        av->packetUnref(packet);
        if(allocate(packet,int(in.size()))<0)return WEBRTC_VIDEO_CODEC_ERROR;
        std::memcpy(packet->data,in.data(),in.size());
        packet->pts=in.RtpTimestamp();
        if(sendPacket(ctx,packet)<0)return WEBRTC_VIDEO_CODEC_ERROR;
        for(;;){
            auto pixels=make_ref_counted<DecodedFrame>(av);
            if(!pixels->f)return WEBRTC_VIDEO_CODEC_ERROR;
            int rc=readFrame(ctx,pixels->f);
            if(rc==-EAGAIN)return 0;
            if(rc<0||pixels->width()<2||pixels->height()<2||pixels->width()>4096||pixels->height()>4096)
                return WEBRTC_VIDEO_CODEC_ERROR;
            scoped_refptr<VideoFrameBuffer> buffer;
            if(accelerated){
                if(pixels->f->format!=AV_PIX_FMT_D3D11||!pixels->f->planes[0])return WEBRTC_VIDEO_CODEC_ERROR;
                auto native=make_ref_counted<GpuFrame>(state,pixels);
                D3D11_TEXTURE2D_DESC desc{};
                native->texture()->GetDesc(&desc);
                if(desc.Format!=DXGI_FORMAT_NV12||native->slice()>=desc.ArraySize||
                    desc.Width<UINT(pixels->width())||desc.Height<UINT(pixels->height()))return WEBRTC_VIDEO_CODEC_ERROR;
                buffer=native;
                ++state->hardware;state->path=1;
            }else{
                if(pixels->f->format!=AV_PIX_FMT_YUV420P&&pixels->f->format!=AV_PIX_FMT_YUVJ420P)
                    return WEBRTC_VIDEO_CODEC_ERROR;
                buffer=pixels;
                ++state->software;state->path=2;
            }
            auto frame=VideoFrame::Builder().set_video_frame_buffer(buffer)
                .set_rtp_timestamp(uint32_t(pixels->f->pts)).build();
            callback->Decoded(frame);
        }
    }
    const char* ImplementationName()const override{return accelerated?"FFmpeg H264 D3D11VA":"FFmpeg H264 CPU";}
    DecoderInfo GetDecoderInfo()const override{
        DecoderInfo info;
        info.implementation_name=ImplementationName();
        info.is_hardware_accelerated=accelerated;
        return info;
    }
    int32_t Release() override{
        if(ctx)av->freeContext(&ctx);
        if(packet)av->packetFree(&packet);
        return 0;
    }
    ~H264() override{Release();}
};
struct Decoders final: VideoDecoderFactory {
    std::unique_ptr<VideoDecoderFactory> builtin=CreateBuiltinVideoDecoderFactory();
    std::shared_ptr<DecodeState> state;
    explicit Decoders(std::shared_ptr<DecodeState> s):state(std::move(s)){}
    std::vector<SdpVideoFormat> GetSupportedFormats()const override{
        auto formats=builtin->GetSupportedFormats();
        for(auto profile:{"42e02a","42002a","4d002a","640c2a","64002a"})
            for(auto mode:{"1","0"})
                formats.push_back(SdpVideoFormat("H264",{{"level-asymmetry-allowed","1"},{"profile-level-id",profile},{"packetization-mode",mode}}));
        return formats;
    }
    std::unique_ptr<VideoDecoder> Create(const Environment& env,const SdpVideoFormat& fmt) override{
        if(fmt.name=="H264")return std::make_unique<H264>(state);
        state->path=0;
        return builtin->Create(env,fmt);
    }
};
}
