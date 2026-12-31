// Test build only. No TURN, STUN server, microphone, room, site or external signaling.
struct LocalPeer:PeerEvents,VideoSinkInterface<VideoFrame> {
    std::atomic<int> frames{0},height{0};
    void OnConnectionChange(P::PeerConnectionState)override{}
    void OnTrack(scoped_refptr<RtpTransceiverInterface> t)override{
        auto track=t->receiver()->track();
        if(track->kind()=="video")static_cast<VideoTrackInterface*>(track.get())->AddOrUpdateSink(this,VideoSinkWants{});
    }
    void OnFrame(const VideoFrame& frame)override{height=frame.height();++frames;}
    static std::string gather(PeerEvents& observer,P* pc,webrtc::Thread* signal){
        for(int i=0;i<100&&!observer.gathered;i++)Sleep(20);
        auto sdp=signal->BlockingCall([&]{return pc->local_description()->ToString();});
        if(sdp.find("a=candidate:")==std::string::npos)throw std::runtime_error("No local ICE");
        return sdp;
    }
    std::string reply(P* pc,const std::string& offer,webrtc::Thread* signal){
        auto description=CreateSessionDescription(SdpType::kOffer,offer);
        if(!description)throw std::runtime_error("Loop offer");
        auto remote=make_ref_counted<Applied>();
        pc->SetRemoteDescription(remote.get(),description.release());
        if(!awaitResult(remote->p))throw std::runtime_error("Loop remote");
        for(auto& t:pc->GetTransceivers())if(!t->SetDirectionWithError(RtpTransceiverDirection::kRecvOnly).ok())
            throw std::runtime_error("Loop recvonly");
        auto answer=make_ref_counted<Offer>();
        pc->CreateAnswer(answer.get(),P::RTCOfferAnswerOptions());
        std::unique_ptr<SessionDescriptionInterface> desc(awaitResult(answer->p));
        if(!desc||desc->ToString().find("m=video 0 ")!=std::string::npos)throw std::runtime_error("Loop H264 rejected");
        auto local=make_ref_counted<Applied>();
        pc->SetLocalDescription(local.get(),desc.release());
        if(!awaitResult(local->p))throw std::runtime_error("Loop local");
        auto result=gather(*this,pc,signal);
        // A consumer normally answers with one encoding. Model the SFU's
        // acceptance of all three RIDs on the publisher side.
        if(result.find("a=simulcast:recv")==std::string::npos)
            result+="a=rid:c recv\r\na=rid:b recv\r\na=rid:a recv\r\na=simulcast:recv c;b;a\r\n";
        return result;
    }
    struct Read:RTCStatsCollectorCallback {
        int64_t elapsed=0;
        void OnStatsDelivered(const scoped_refptr<const RTCStatsReport>& report)override{
            for(auto* v:report->GetStatsOfType<RTCOutboundRtpStreamStats>()){
                if(v->kind!="video")continue;
                fprintf(stderr,"RID %s %ux%u frames=%u bytes=%llu key=%u t=%lld\n",v->rid.value_or("?").c_str(),
                  v->frame_width.value_or(0),v->frame_height.value_or(0),v->frames_sent.value_or(0),
                  (unsigned long long)v->bytes_sent.value_or(0),v->key_frames_encoded.value_or(0),(long long)elapsed);
            }
        }
    };
};
