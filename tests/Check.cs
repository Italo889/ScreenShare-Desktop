using System.Reflection;
using System.IO;
using ScreenShare;

if(StartupProfile.Fit(3,8000,false)!=1||StartupProfile.Fit(3,8000,true)!=0||
   StartupProfile.Fit(0,50000,true)!=0||StartupProfile.Fit(1,0,false)!=1||
   StartupProfile.Fit(3,18000,true)!=3)throw new Exception("Automatic profile budget");

if(Updates.Parse("v0.1.0-beta.1")!=new Version(0,1,0,1)||
   Updates.Parse("v0.1.0-beta.1/extra")!=null||Updates.Parse("v0.1.0-beta.2")<=Updates.Parse("v0.1.0-beta.1"))
    throw new Exception("Version check failed");
if(args[0]=="--startup-update"){
    var available=new Updates.Release("v0.1.0-beta.7",new Version(0,1,0,7),103410597);
    int calls=0;
    Task<Updates.Release?> Found(CancellationToken ct){
        calls++;
        return Task.FromResult<Updates.Release?>(available);
    }
    var check=new StartupUpdate();
    await check.CheckOnce(Found);
    await check.CheckOnce(Found);
    if(calls!=1||check.TakeIfReady(false,false)!=null||check.TakeIfReady(true,true)!=null||
       check.TakeIfReady(true,false)!=available||check.HasOffer)throw new Exception("Foreground gate");
    await check.CheckOnce(Found);
    if(calls!=1||check.TakeIfReady(true,false)!=null)throw new Exception("Repeated offer");
    var noUpdate=new StartupUpdate();
    await noUpdate.CheckOnce(_=>Task.FromResult<Updates.Release?>(null));
    if(noUpdate.HasOffer)throw new Exception("Unnecessary notification");
    foreach(var error in new Exception[]{new System.Net.Http.HttpRequestException(),new TaskCanceledException(),new System.Text.Json.JsonException()}){
        var offline=new StartupUpdate();
        await offline.CheckOnce(_=>Task.FromException<Updates.Release?>(error));
        if(offline.HasOffer)throw new Exception("Failed lookup offered update");
    }
    var slow=new StartupUpdate();
    var response=new TaskCompletionSource<Updates.Release?>();
    CancellationToken pendingToken=default;
    var lookup=slow.CheckOnce(token=>{pendingToken=token;return response.Task;});
    await slow.CheckOnce(Found);
    slow.Cancel();
    response.SetResult(available);
    await lookup;
    if(!pendingToken.IsCancellationRequested||slow.HasOffer||calls!=1)throw new Exception("Late result");
    var manual=new StartupUpdate();
    await manual.CheckOnce(Found);
    manual.Cancel();
    if(manual.HasOffer)throw new Exception("Manual lookup duplicated notification");
    Console.WriteLine("PASS startup lookup, focus, busy, once per launch, no newer version, errors, cancellation and manual override");
    return;
}
if(args[0]=="--startup-live"){
    var check=new StartupUpdate();
    await check.CheckOnce(Updates.Find);
    var offer=check.TakeIfReady(true,false);
    if(offer==null||check.HasOffer)throw new Exception("Expected one newer release from GitHub");
    Console.WriteLine("PASS startup offer "+offer.Tag);
    return;
}
if(args[0]=="--shortcut"){
    var folder=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,Guid.NewGuid().ToString("N"))).FullName;
    var programs=Directory.CreateDirectory(Path.Combine(folder,"Iniciar")).FullName;
    var exe=Path.Combine(folder,"Aplicação portátil.exe");
    var path=Path.Combine(programs,StartMenuShortcut.Name);
    var other=Path.Combine(Directory.CreateDirectory(Path.Combine(folder,"other")).FullName,"ScreenShare.exe");
    File.Copy(Environment.ProcessPath!,exe);
    File.Copy(exe,other);
    Exception? failure=null;
    var thread=new Thread(()=>{
        try{
            if(StartMenuShortcut.Ensure("",exe))throw new Exception("Empty folder accepted");
            File.WriteAllText(path,"user shortcut");
            if(StartMenuShortcut.Ensure(programs,exe)||File.ReadAllText(path)!="user shortcut")
                throw new Exception("Overwrote an existing shortcut");
            File.Move(path,Path.Combine(folder,"untouched"));
            if(!StartMenuShortcut.Ensure(programs,exe))throw new Exception("Shortcut missing");
            var stamp=File.GetLastWriteTimeUtc(path);
            if(StartMenuShortcut.Ensure(programs,exe)||StartMenuShortcut.Ensure(programs,other)||
                File.GetLastWriteTimeUtc(path)!=stamp||Directory.GetFiles(programs).Length!=1)
                throw new Exception("Duplicate or replaced shortcut");
            File.Move(exe,exe+".old");
            if(!StartMenuShortcut.Ensure(programs,other))throw new Exception("Broken shortcut not repaired");
            var saved=Path.Combine(folder,"saved.lnk");
            File.Move(path,saved);
            if(StartMenuShortcut.Ensure(programs,other)||File.Exists(path))throw new Exception("Manual removal ignored");
            Console.WriteLine(saved);
        }catch(Exception e){failure=e;}
    });
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();
    if(failure!=null)throw failure;
    Console.WriteLine("PASS isolated shortcut, conflict, duplicate, repair, manual removal");
    return;
}
if(args[0]=="--room-code"){
    const string code="0123456789ABCDef-A_B";
    const string site="https://screensharep2p.netlify.app/";
    foreach(string value in new[]{code," #"+code+" ",site+"#"+code,site+"index.html?test=1#"+code})
        if(RoomCode.Parse(value)!=code)throw new Exception("Valid invitation rejected");
    foreach(string bad in new[]{"",site,"#123",new string('A',65),"javascript:"+code,
        "https://screensharep2p.netlify.app.example.com/#"+code,"https://you@screensharep2p.netlify.app/#"+code,
        "https://screensharep2p.netlify.app:9999/#"+code,site+"#"+code+"?bad",site+"#"+code+"/other",
        "http://screensharep2p.netlify.app/#"+code,"https://other.test/#"+code})
        if(RoomCode.Parse(bad)!=null)throw new Exception("Invalid invitation accepted");
    foreach(var input in new[]{"001234","001 234","#001234"," 001-234 "})
        if(RoomCode.Parse(input)!="001234"||RoomCode.Valid("001234"))throw new Exception("Short code mismatch");
    foreach(var input in new[]{"12345","1234567","123a56","１２３４５６","12 3456",site+"#123456"})
        if(RoomCode.Parse(input)!=null)throw new Exception("Invalid short code accepted");
    Console.WriteLine("PASS 26 valid and invalid invitation checks");
    return;
}
if(args[0]=="--profiles"){
    const long gb=1L<<30;
    foreach(var (ram,threads,vram,mode) in new[]{
        (4,4,0,0),(8,8,0,0),(8,12,2,0),(16,12,0,1),(16,12,2,1),(16,8,4,1),(16,12,6,3),(32,24,12,3)
    }){
        if(StartupProfile.Select(gb*ram,threads,gb*vram)!=mode)throw new Exception("Unexpected profile");
    }
    if(StartupProfile.Select(16*gb,12,null)!=1)throw new Exception("Missing adapter");
    Console.WriteLine($"PASS 9 profiles. Adapter memory (MiB) {StartupProfile.VideoMemory()>>20}");
    return;
}
if(args[0]=="--check-selection"){
    // Only inspect selection metadata. Do not start OBS or print any window title.
    var source=Target.List().FirstOrDefault(t=>t.Exe.Equals(args[1],StringComparison.OrdinalIgnoreCase));
    if(source==null){Console.WriteLine("No visible match");return;}
    var selected=System.Text.Json.JsonSerializer.Deserialize<Target>(System.Text.Json.JsonSerializer.Serialize(source))!;
    Console.WriteLine("Old strict match: "+(Target.List().Contains(selected)&&selected.CaptionUnchanged()));
    try{
        var resolved=selected.Resolve();
        Console.WriteLine("Same HWND and process: "+resolved.SameWindow(source));
        if(!(selected with {Title="stale"}).Resolve().SameWindow(source))throw new Exception("Window mismatch");
        try{(selected with {Pid=0}).Resolve();throw new Exception("Unexpected PID accepted");}
        catch(Notice){}
        Console.WriteLine("PASS selection, caption refresh, PID mismatch");
    }catch(Notice error){Console.WriteLine(error.Message);Environment.ExitCode=1;}
    return;
}
if(args[0]=="--links"){
    var folder=Path.Combine(AppContext.BaseDirectory,Guid.NewGuid().ToString("N"));
    var start=DateTimeOffset.UtcNow;
    var first=RoomLink.Get(folder,start);
    var next=RoomLink.Get(folder,start.AddHours(24).AddTicks(-1));
    var expired=RoomLink.Get(folder,start.AddHours(24));
    var rotated=RoomLink.Get(folder,start.AddHours(25),true);
    var reopened=RoomLink.Get(folder,start.AddHours(26));
    if(first!=next || expired.Id==first.Id || expired.Id==rotated.Id || rotated!=reopened ||
        rotated.Expires!=start.AddHours(49) || rotated.Id.Length!=60 || RoomCode.Parse(rotated.Id)!=rotated.Id)
        throw new Exception("Room lifetime failed");
    var legacy=new RoomLink(new string('A',36),start);
    File.WriteAllText(Path.Combine(folder,"room.json"),System.Text.Json.JsonSerializer.Serialize(legacy));
    if(RoomLink.Get(folder,start.AddHours(23))!=legacy)throw new Exception("Lost previous link");
    var device=new string('C',64);
    File.WriteAllText(Path.Combine(folder,"device"),device);
    var upgraded=RoomLink.Get(folder,start.AddHours(24));
    if(!upgraded.Id.StartsWith("ss6_"))throw new Exception("Missing device binding");
    Console.WriteLine("Fixture "+upgraded.Id);
    File.WriteAllText(Path.Combine(folder,"device"),new string('D',64));
    if(RoomLink.Get(folder,start.AddHours(25))==upgraded)throw new Exception("Wrong publisher");
    File.WriteAllText(Path.Combine(folder,"room.json"),"{");
    if(RoomLink.Get(folder,start.AddHours(27)).Id==rotated.Id)throw new Exception("Invalid data reused");
    Console.WriteLine("PASS persist, expiry, rotation, reopen, corrupt file");
    return;
}
if(args[0]=="--swap"){
    var previous=Path.GetFullPath(args[1]);
    var candidate=Path.GetFullPath(args[2]);
    var targetVersion=Updates.Parse(args[3])!;
    static string Digest(string path){
        using var stream=File.OpenRead(path);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
    }
    var prior=Digest(previous);
    var next=Digest(candidate);
    if(prior==next)throw new Exception("Need two versions");
    foreach(bool succeed in new[]{false,true}){
        var fixture=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,Guid.NewGuid().ToString("N")));
        var dest=Path.Combine(fixture.FullName,"ScreenShare.exe");
        var source=Path.Combine(fixture.CreateSubdirectory("staging").FullName,"ScreenShare.exe");
        File.Copy(previous,dest);
        File.Copy(candidate,source);
        File.Copy(candidate+".sig",source+".sig");
        var attempts=new List<string>();
        try{
            Updates.ReplaceAndRestart(source,dest,targetVersion,app=>{
                attempts.Add(Digest(app));
                return succeed||attempts.Count==2;
            });
            if(!succeed)throw new Exception("Failed restart accepted");
        }catch(IOException)when(!succeed&&attempts.Count==2){}
        if(attempts[0]!=next||Digest(dest)!=(succeed?next:prior)||
           (succeed?Digest(dest+".bak")!=prior:attempts[1]!=prior))throw new Exception("Wrong replacement");
    }
    Console.WriteLine("PASS signed replacement, previous binary backup and simulated restart rollback");
    return;
}
if(args[0]=="--live"){
    var newer=await Updates.Find()??throw new Exception("Missing release");
    Console.WriteLine("Installing in disposable test directory: "+newer.Tag);
    await Updates.Install(newer);
    return;
}
var file=Path.GetFullPath(args[0]);
var sig=file+".sig";
var expected=Updates.Parse(args[1])!;
var verify=typeof(Updates).GetMethod("Verify",BindingFlags.Static|BindingFlags.NonPublic)!;
void Check(string path,Version v,bool valid){
    try {verify.Invoke(null,[path,sig,v]);}
    catch(TargetInvocationException e)when(!valid&&e.InnerException is Notice){return;}
    if(!valid)throw new Exception("Unexpectedly accepted update");
}
Check(file,expected,true);
Check(file,new Version(0,0,0,0),false);
var changed=Path.Combine(AppContext.BaseDirectory,"invalid.bin");
File.Copy(file,changed,true);
using(var f=File.Open(changed,FileMode.Open,FileAccess.ReadWrite)){
    int first=f.ReadByte();
    f.Position=0;
    f.WriteByte((byte)(first^1));
}
Check(changed,expected,false);
Console.WriteLine("PASS: signature, altered binary, version mismatch and tag parsing");
namespace ScreenShare {sealed class Notice(string text):Exception(text);}
