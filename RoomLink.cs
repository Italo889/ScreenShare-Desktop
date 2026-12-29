using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ScreenShare;

// Wall-clock expiry is deliberately independent of tests, reconnections and profile changes.
internal sealed record RoomLink(string Id,DateTimeOffset Created)
{
    public DateTimeOffset Expires=>Created.AddHours(24);
    public static string Device(string folder)
    {
        Directory.CreateDirectory(folder);
        string path=Path.Combine(folder,"device");
        if(!File.Exists(path)){
            using var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            output.Write(Encoding.ASCII.GetBytes(Convert.ToHexString(RandomNumberGenerator.GetBytes(32))));
        }
        string value=File.ReadAllText(path);
        if(value.Length!=64||!value.All(char.IsAsciiHexDigit))throw new IOException("Identidade local indisponível.");
        return value;
    }

    // Bind a new link to its publisher before anyone can open the shared URL.
    static string SignedId(string prefix,string device)
    {
        var key=Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(device)));
        var mac=HMACSHA256.HashData(Encoding.ASCII.GetBytes(key),Encoding.ASCII.GetBytes(prefix));
        return prefix+Convert.ToHexStringLower(mac.AsSpan(0,16));
    }
    public static RoomLink Get(string folder,DateTimeOffset now,bool rotate=false)
    {
        Directory.CreateDirectory(folder);
        string path=Path.Combine(folder,"room.json");
        using var gate=new FileStream(path+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        if(!rotate && File.Exists(path)){
            try{
                var saved=JsonSerializer.Deserialize<RoomLink>(File.ReadAllBytes(path));
                if(saved?.Id is string id && ((id.Length==36 && id.All(char.IsAsciiHexDigit)) ||
                    (id.Length==60 && id.StartsWith("ss6_",StringComparison.Ordinal) &&
                     id[4..].All(char.IsAsciiHexDigitLower) && id==SignedId(id[..28],Device(folder))))
                    && saved.Created<=now && now-saved.Created<TimeSpan.FromHours(24))return saved;
            }catch(JsonException){ /* Replace an interrupted or invalid record. */ }
        }
        var next=new RoomLink(SignedId("ss6_"+Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12)),Device(folder)),now);
        string temp=Path.Combine(folder,Path.GetRandomFileName());
        using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            JsonSerializer.Serialize(output,next);
        File.Move(temp,path,true);
        return next;
    }
}
