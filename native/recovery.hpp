#pragma once
#include "api/transport/goog_cc_factory.h"
#include "api/create_modular_peer_connection_factory.h"
#include "api/enable_media.h"

namespace recovery {
using namespace webrtc;
// This process hosts exactly one publisher. Record only packet counts.
inline std::atomic<int64_t> delivered{0},missing{0};
struct Options final:FieldTrialsView {
    std::string Lookup(absl::string_view key)const override{
        if(key=="WebRTC-PcFactoryDefaultBitrates")return "start:5500kbps,max:12200kbps";
        return key=="WebRTC-Bwe-InjectedCongestionController"?"Enabled":"";
    }
    std::unique_ptr<FieldTrialsView> CreateCopy()const override{return std::make_unique<Options>();}
};
// Keep GCC in charge of the send rate. When bandwidth is reduced for an
// extended period, request brief paced probes instead of waiting for the
// additive increase alone. Only fresh transport feedback can trigger a probe.
class Controller final:public NetworkControllerInterface {
    std::unique_ptr<NetworkControllerInterface> gcc;
    const int ceiling;
    int sequence=1000000;
    int64_t rate=0;
    Timestamp next=Timestamp::MinusInfinity(),feedback=Timestamp::MinusInfinity();
    NetworkControlUpdate track(NetworkControlUpdate u){
        if(u.target_rate){
            auto target=u.target_rate->target_rate.bps();
            // Never inject a new probe into the initial burst of congestion.
            if(target<rate*.9&&u.target_rate->at_time.IsFinite())
                next=std::max(next,u.target_rate->at_time+TimeDelta::Millis(950));
            rate=target;
        }
        for(auto& p:u.probe_cluster_configs){
            p.target_data_rate=std::min(p.target_data_rate,DataRate::BitsPerSec(ceiling));
            next=std::max(next,p.at_time+TimeDelta::Millis(1600));
        }
        return u;
    }
public:
    Controller(std::unique_ptr<NetworkControllerInterface> base,int max):gcc(std::move(base)),ceiling(max){}
    NetworkControlUpdate OnProcessInterval(ProcessInterval p)override{
        auto u=track(gcc->OnProcessInterval(p));
        if(rate>=1000000&&rate<ceiling*.86&&p.at_time>=next&&
           feedback.IsFinite()&&p.at_time-feedback<TimeDelta::Millis(300)&&
           (!p.pacer_queue||*p.pacer_queue<DataSize::Bytes(rate/200))){
            ProbeClusterConfig c;
            c.id=sequence++;
            c.at_time=p.at_time;
            // Limit the extra queued media if a constrained uplink has not
            // recovered yet. Let GCC decide whether the probe succeeded.
            c.target_data_rate=DataRate::BitsPerSec(std::min<int64_t>(ceiling,std::min(rate*2,rate+4000000)));
            c.target_duration=TimeDelta::Millis(60);
            c.target_probe_count=10;
            u.probe_cluster_configs.push_back(c);
            next=p.at_time+TimeDelta::Millis(2000);
            fprintf(stderr,"RTC probe %lld -> %lld\n",(long long)rate,(long long)c.target_data_rate.bps());
        }
        return u;
    }
    NetworkControlUpdate OnTransportPacketsFeedback(TransportPacketsFeedback f)override{
#ifdef SCREENSHARE_LOOP
        for(const auto& p:f.packet_feedbacks){
            const auto& s=p.sent_packet;
            if(s.pacing_info.probe_cluster_id>=1000000&&p.IsReceived()&&s.send_time.IsFinite())
                fprintf(stderr,"PROBE %d %lld %lld %lld\n",s.pacing_info.probe_cluster_id,
                    (long long)s.send_time.us(),(long long)p.receive_time.us(),(long long)s.size.bytes());
        }
#endif
        if(!f.packet_feedbacks.empty()){
            feedback=f.feedback_time;
            int lost=0;
            for(const auto& p:f.packet_feedbacks)if(!p.IsReceived())++lost;
            if(lost)next=std::max(next,feedback+TimeDelta::Millis(950));
            delivered+=f.packet_feedbacks.size()-lost;
            missing+=lost;
        }
        return track(gcc->OnTransportPacketsFeedback(std::move(f)));
    }
    NetworkControlUpdate OnNetworkRouteChange(NetworkRouteChange c)override{
        rate=0;feedback=Timestamp::MinusInfinity();next=Timestamp::MinusInfinity();
        return track(gcc->OnNetworkRouteChange(c));
    }
    bool SupportsEcnAdaptation()const override{return gcc->SupportsEcnAdaptation();}
#define PASS(Type) NetworkControlUpdate On##Type(Type v)override{return track(gcc->On##Type(std::move(v)));}
    PASS(NetworkAvailability)
    PASS(RemoteBitrateReport)
    PASS(RoundTripTimeUpdate)
    PASS(SentPacket)
    PASS(ReceivedPacket)
    PASS(StreamsConfig)
    PASS(TargetRateConstraints)
    PASS(TransportLossReport)
    PASS(NetworkStateEstimate)
#undef PASS
};
struct Factory final:NetworkControllerFactoryInterface{
    GoogCcNetworkControllerFactory base;
    int ceiling;
    explicit Factory(int cap):ceiling(cap){}
    std::unique_ptr<NetworkControllerInterface> Create(NetworkControllerConfig config)override{
        fprintf(stderr,"RTC using custom controller\n");
        return std::make_unique<Controller>(base.Create(std::move(config)),ceiling);
    }
    TimeDelta GetProcessInterval()const override{return base.GetProcessInterval();}
};
}
