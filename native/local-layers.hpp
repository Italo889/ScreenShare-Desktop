#pragma once
// Use the production libwebrtc adapter in local tests too. No peer or network.
struct LocalLayers final:EncodedImageCallback {
    Environment env=CreateEnvironment();
    RtcFactory factory;
    std::unique_ptr<VideoEncoder> encoder;
    std::vector<VideoFrameType> types;
    int count=0;
    LocalLayers(AvLib& api,Counters& counters,Config cfg):factory(api,counters,cfg.cap,cfg.multi!=0),
        encoder(factory.Create(env,factory.GetSupportedFormats()[0])),types(cfg.multi?3:1,VideoFrameType::kVideoFrameKey){
        encoder->RegisterEncodeCompleteCallback(this);
        VideoCodec codec{};
        codec.codecType=kVideoCodecH264;codec.width=cfg.width;codec.height=cfg.height;
        codec.maxFramerate=cfg.fps;codec.numberOfSimulcastStreams=cfg.multi?3:1;codec.active=true;
        codec.minBitrate=100;codec.qpMax=51;
        VideoBitrateAllocation rates;
        codec.maxBitrate=0;
        for(int i=0;i<(cfg.multi?3:1);++i){
            int level=cfg.multi?i:2;
            auto& s=codec.simulcastStream[i];
            s.width=(cfg.width*(level+1)/3)&~1;s.height=cfg.height*(level+1)/3;
            s.maxFramerate=level==0?20.f:level==1?30.f:float(cfg.fps);s.active=true;s.qpMax=51;
            s.maxBitrate=s.targetBitrate=layerRates(cfg)[level]/1000;
            s.minBitrate=100;s.SetNumberOfTemporalLayers(1);
            rates.SetBitrate(i,0,s.maxBitrate*1000);
            codec.maxBitrate+=s.maxBitrate;
        }
        codec.startBitrate=codec.maxBitrate;
        if(encoder->InitEncode(&codec,VideoEncoder::Settings(VideoEncoder::Capabilities(false),4,1200))!=0)
            throw std::runtime_error("Cannot start the three test layers");
        encoder->SetRates(VideoEncoder::RateControlParameters(rates,cfg.fps));
    }
    Result OnEncodedImage(const EncodedImage&,const CodecSpecificInfo*) override{
        return Result(Result::OK);
    }
    void push(scoped_refptr<VideoFrameBuffer> buffer){
        auto now=TimeMicros();
        auto frame=VideoFrame::Builder().set_timestamp_us(now).set_rtp_timestamp(uint32_t(now*9/100))
            .set_video_frame_buffer(buffer).build();
        if(encoder->Encode(frame,&types)!=0)throw std::runtime_error("Layer encoding failed");
        if(count++==0)types.assign(types.size(),VideoFrameType::kVideoFrameDelta);
    }
    ~LocalLayers(){encoder->Release();}
};
