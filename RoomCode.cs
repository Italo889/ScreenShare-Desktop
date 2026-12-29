namespace ScreenShare;

static class RoomCode
{
    public static bool Valid(string value)=>value.Length is >=16 and <=64 &&
        value.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_');

    public static string? Parse(string input)
    {
        var text=input.Trim();
        if(text.StartsWith('#'))text=text[1..];
        if(Valid(text))return text;
        if(!Uri.TryCreate(text,UriKind.Absolute,out var url) || url.Scheme!="https" ||
           !url.IsDefaultPort || url.UserInfo.Length!=0 || url.Host!="screensharep2p.netlify.app" ||
           url.AbsolutePath is not ("/" or "/index.html") || url.Fragment.Length<2)return null;
        var code=url.Fragment[1..];
        return Valid(code)?code:null;
    }
}
