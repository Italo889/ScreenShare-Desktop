#pragma once
#include "api/stats/rtc_stats_collector_callback.h"
#include "api/stats/rtcstats_objects.h"
#include <cmath>

// Only numeric fields cross the process boundary. No SDP, ICE addresses,
// room, peer IDs, captures, titles or raw RTC reports.
namespace metrics {
using namespace webrtc;
struct Sample {
    int64_t time=0,bytes=0,frames=0,packets=0,lost=0,freezes=-1,freezeMs=-1;
    int width=0,height=0,rtt=-1,availableKbps=-1,late=-1,skipped=0,peakMs=-1,jitterMs=-1;
};
static_assert(sizeof(Sample)==88);
struct Store {
    std::mutex guard;
    Sample value;
    std::atomic<bool> pending{false};
    Sample read(){std::lock_guard lock(guard);return value;}
};
inline auto sender=std::make_shared<Store>();
struct Collect:RTCStatsCollectorCallback {
    std::shared_ptr<Store> store;
    bool inbound;
    Collect(std::shared_ptr<Store> state,bool receiving):store(std::move(state)),inbound(receiving){}
    void OnStatsDelivered(const scoped_refptr<const RTCStatsReport>& report) override{
        Sample s;
        s.time=TimeMillis();
        for(auto* t:report->GetStatsOfType<RTCTransportStats>()){
            if(!t->selected_candidate_pair_id)continue;
            auto* path=report->GetAs<RTCIceCandidatePairStats>(*t->selected_candidate_pair_id);
            if(!path)continue;
            if(path->current_round_trip_time)s.rtt=int(std::round(*path->current_round_trip_time*1000));
            if(path->available_outgoing_bitrate)s.availableKbps=int(*path->available_outgoing_bitrate/1000);
        }
        if(inbound){
            for(auto* v:report->GetStatsOfType<RTCInboundRtpStreamStats>()){
                if(v->kind!="video")continue;
                s.bytes+=v->bytes_received.value_or(0);
                s.frames+=v->frames_decoded.value_or(0);
                s.packets+=v->packets_received.value_or(0);
                s.lost+=v->packets_lost.value_or(0);
                if(v->freeze_count)s.freezes=std::max<int64_t>(0,s.freezes)+*v->freeze_count;
                if(v->total_freezes_duration)s.freezeMs=std::max<int64_t>(0,s.freezeMs)+int64_t(*v->total_freezes_duration*1000);
                if(v->jitter)s.jitterMs=int(std::round(*v->jitter*1000));
                if(v->frames_per_second.value_or(0)>0||!s.height){
                    s.width=v->frame_width.value_or(0);s.height=v->frame_height.value_or(0);
                }
            }
        }else{
            for(auto* v:report->GetStatsOfType<RTCOutboundRtpStreamStats>()){
                if(v->kind!="video")continue;
                s.bytes+=v->bytes_sent.value_or(0);
                s.frames+=v->frames_sent.value_or(0);
                if(v->frames_per_second.value_or(0)>0&&int(v->frame_height.value_or(0))>s.height){
                    s.height=*v->frame_height;s.width=v->frame_width.value_or(0);
                }
            }
        }
        {std::lock_guard lock(store->guard);store->value=s;}
        store->pending=false;
    }
};
inline void request(PeerConnectionInterface* pc,const std::shared_ptr<Store>& store,bool inbound){
    if(!pc||store->pending.exchange(true))return;
    auto callback=make_ref_counted<Collect>(store,inbound);
    pc->GetStats(callback.get());
}
}
