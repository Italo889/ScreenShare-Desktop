using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace ScreenShare;

// Wall-clock expiry is deliberately independent of tests, reconnections and profile changes.
internal sealed record RoomLink(string Id,DateTimeOffset Created)
{
    public DateTimeOffset Expires=>Created.AddHours(24);
    public static RoomLink Get(string folder,DateTimeOffset now,bool rotate=false)
    {
        Directory.CreateDirectory(folder);
        string path=Path.Combine(folder,"room.json");
        using var gate=new FileStream(path+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        if(!rotate && File.Exists(path)){
            try{
                var saved=JsonSerializer.Deserialize<RoomLink>(File.ReadAllBytes(path));
                if(saved?.Id is {Length:36} id && id.All(char.IsAsciiHexDigit)
                    && saved.Created<=now && now-saved.Created<TimeSpan.FromHours(24))return saved;
            }catch(JsonException){ /* Replace an interrupted or invalid record. */ }
        }
        var next=new RoomLink(Convert.ToHexString(RandomNumberGenerator.GetBytes(18)),now);
        string temp=Path.Combine(folder,Path.GetRandomFileName());
        using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            JsonSerializer.Serialize(output,next);
        File.Move(temp,path,true);
        return next;
    }
}
