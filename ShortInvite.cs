using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace ScreenShare;

sealed partial class Room
{
    internal record Invite(string Code,long Deadline);
    static readonly HttpClient Invitations=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){
        Timeout=TimeSpan.FromSeconds(8),MaxResponseContentBufferSize=4096
    };

    static async Task<JsonElement> InviteRequest(string action,object body,int testPort,CancellationToken ct)
    {
        var origin="https://"+Host;
        var device=testPort==0?Device():action=="resolve"?TestDevice:RandomId()+RandomId();
#if LOCAL_WATCH
        if(testPort is >1024 and <=65535)origin=$"http://127.0.0.1:{testPort}";
#endif
        using var request=new HttpRequestMessage(HttpMethod.Post,origin+"/api/invite/"+action);
        request.Headers.Add("Origin","https://screensharep2p.netlify.app");
        request.Headers.Add("X-Device-Token",device);
        request.Content=JsonContent.Create(body);
        try{
            using var response=await Invitations.SendAsync(request,ct);
            if(response.StatusCode==HttpStatusCode.TooManyRequests)
                throw new Notice("Muitas tentativas. Aguarde um minuto ou use o link completo.");
            if(response.StatusCode==HttpStatusCode.NotFound)
                throw new Notice("Código ainda indisponível no servidor. Use o link.");
            if(response.StatusCode==HttpStatusCode.Gone)
                throw new Notice("Código inválido ou expirado. Peça outro a quem está transmitindo.");
            if(!response.IsSuccessStatusCode)throw new Notice(Unavailable);
            return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        }catch(OperationCanceledException)when(ct.IsCancellationRequested){throw;}
        catch(Exception ex)when(ex is OperationCanceledException or HttpRequestException or IOException or JsonException){
            throw new Notice(Unavailable);
        }
    }
    const string Unavailable="Código indisponível. Use o link completo.";

    internal static async Task<Invite> IssueInvite(string roomId,int testPort,CancellationToken ct)
    {
        if(!RoomCode.Valid(roomId))throw new Notice(Unavailable);
        var started=Environment.TickCount64;
        var data=await InviteRequest("issue",new {roomId},testPort,ct);
        if(data.ValueKind!=JsonValueKind.Object||Value(data,"code") is not string code||!RoomCode.IsShort(code)||
           !data.TryGetProperty("ttlMs",out var ttl)||ttl.ValueKind!=JsonValueKind.Number||
           !ttl.TryGetInt32(out var ms)||ms is <=0 or >600000||started+ms<=Environment.TickCount64)
            throw new Notice(Unavailable);
        return new Invite(code,started+ms);
    }
    static bool ValidTicket(string ticket)=>ticket.Length==64&&ticket.All(char.IsAsciiHexDigitLower);
    internal static async Task<string> ResolveInvite(string code,int testPort,CancellationToken ct)
    {
        if(!RoomCode.IsShort(code))throw new Notice(Unavailable);
        var data=await InviteRequest("resolve",new {code},testPort,ct);
        if(data.ValueKind!=JsonValueKind.Object||Value(data,"ticket") is not string ticket||!ValidTicket(ticket))
            throw new Notice(Unavailable);
        return ticket;
    }
}
