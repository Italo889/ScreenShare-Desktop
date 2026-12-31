using System.Text.Json;

namespace ScreenShare;

// An opt-in, single-viewer publisher. Recreate the isolated child whenever
// the selected peer changes so no SDP or ICE can cross peer boundaries.
internal sealed class RestartRoom:Exception {}
sealed partial class Room {
    bool directAllowed;
    long reservedUntil;
    volatile string? directPeer;
    volatile bool offered;
    readonly TaskCompletionSource<string> responseSdp=new(TaskCreationOptions.RunContinuationsAsynchronously);
    static bool QuotaReason(string? reason)=>reason is "daily-limit" or "network-daily-limit" or "global-limit";

    async Task<string> DirectAnswer(string sdp,CancellationToken ct){
        var target=directPeer??throw new RestartRoom();
        offered=true;
        await Send(new {type="offer",target,payload=new {type="offer",sdp}},ct);
        await Task.WhenAny(responseSdp.Task,reader!).WaitAsync(ct);
        Check();
        return await responseSdp.Task.WaitAsync(ct);
    }
    void AcceptDirect(JsonElement msg){
        if(!offered||directPeer==null||Value(msg,"from")!=directPeer||
            !msg.TryGetProperty("payload",out var data)||data.ValueKind!=JsonValueKind.Object)return;
        if(Value(msg,"type")=="answer"){
            if(Value(data,"type")=="answer"&&Value(data,"sdp") is {Length:>0 and <=65536} sdp &&
                sdp.StartsWith("v=0",StringComparison.Ordinal))responseSdp.TrySetResult(sdp);
            return;
        }
        if(Value(data,"candidate") is {Length:>0 and <=4096} candidate &&
            Value(data,"sdpMid") is {Length:>0 and <=32} mid &&
            data.TryGetProperty("sdpMLineIndex",out var line)&&line.ValueKind==JsonValueKind.Number&&
            line.TryGetInt32(out int n)&&n is >=0 and <=1)
            Transport.PeerIce(mid,n,candidate);
    }
}
