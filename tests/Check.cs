using System.Reflection;
using System.IO;
using ScreenShare;

if(Updates.Parse("v0.1.0-beta.1")!=new Version(0,1,0,1)||
   Updates.Parse("v0.1.0-beta.1/extra")!=null||Updates.Parse("v0.1.0-beta.2")<=Updates.Parse("v0.1.0-beta.1"))
    throw new Exception("Version check failed");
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
