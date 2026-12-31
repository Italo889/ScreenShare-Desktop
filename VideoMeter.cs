using System.Runtime.InteropServices;

namespace ScreenShare;

static partial class Transport {
    [StructLayout(LayoutKind.Sequential)]
    internal struct Sample {
        internal long Time,Bytes,Frames,Packets,Lost,Freezes,FreezeMs;
        internal int Width,Height,Rtt,AvailableKbps,Late,Skipped,PeakMs,Jitter;
    }
    [DllImport(Lib,ExactSpelling=true)]
    internal static extern void ReadMetrics(nint receiver,out Sample value);
}

// Never serialize Status, the room, the capture target or native logs into this report.
internal record VideoMetrics(string Role,string Format,string Rate,string Fps,string Network,
    string Loss,string Freezes,string Encode,string Hint,int Bandwidth){
    internal string Report=>string.Join(Environment.NewLine,
        "ScreenShare Desktop · "+Updates.Label,Role+" · "+Format,Rate,Fps,Network,Loss,Freezes,Encode,Hint);
}

internal sealed class VideoMeter {
    Transport.Sample previous;
    int lowFpsSeconds;
    static string Millis(int n)=>n>=0?n+" ms":"—";
    internal VideoMetrics? Poll(nint player,string role,double fps=0,double mbps=0,int height=0,
        bool multi=false,bool local=false,bool texture=false,int targetFps=0){
        if(!Transport.HasMetrics)return null;
        Transport.ReadMetrics(player,out var s);
        bool receive=player!=0;
        if(!local&&s.Time<=previous.Time)return null;
        var prior=previous;
        previous=s;
        var dt=(s.Time-prior.Time)/1000d;
        bool valid=!local&&prior.Time>0&&dt is >0 and <5&&s.Bytes>=prior.Bytes&&s.Frames>=prior.Frames;
        var throughput=valid?(s.Bytes-prior.Bytes)*8e-6/dt:-1;
        var speed=valid?(s.Frames-prior.Frames)/dt:-1;
        long lost=Math.Max(0,s.Lost-prior.Lost),total=lost+Math.Max(0,s.Packets-prior.Packets);
        double loss=valid&&total>0&&s.Packets>=prior.Packets?lost*100d/total:-1;
        string format=s.Height>0?$"{s.Width} × {s.Height}":height>0?$"{height}p":"Sem resolução";
        if(!receive)format+=multi?" · 3 camadas":" · 1 camada";
        string rate=local?$"Vídeo codificado   {mbps:0.00} Mbps":throughput>=0?
            $"Vídeo RTP   {throughput:0.00} Mbps"+(multi?" no total":""):"Vídeo RTP   —";
        string frames=receive?(speed>=0?$"Decodificação   {speed:0.0} FPS":"Decodificação   —"):
            $"Codificação   {fps:0.0} FPS"+(valid?$"   ·   Envio   {speed:0.0} FPS"+(multi?" somados":""):"");
        string network=local?"Sem rede no teste local":$"RTT   {Millis(s.Rtt)}"+
            (receive?$"   ·   Jitter   {Millis(s.Jitter)}":s.AvailableKbps>0?$"   ·   Banda estimada   {s.AvailableKbps/1000d:0.0} Mbps":"");
        string packets=loss>=0?$"Perda recente   {loss:0.00}%   ·   {lost} de {total} pacotes":"Perda recente   —";
        string freezes=receive&&s.Freezes>=0?$"Congelamentos   {s.Freezes}"+(s.FreezeMs>=0?$"   ·   {s.FreezeMs/1000d:0.00} s":""):
            receive?"Congelamentos   —":"Congelamentos são medidos no receptor";
        var late=Math.Max(0,s.Late-prior.Late);
        string encode=receive?"":texture?$"GPU direta   ·   {s.Skipped} interrupções na sequência H.264":
            s.Late>=0?$"Codificador   {late} quadros lentos   ·   Pico {Millis(s.PeakMs)}":"Tempo do codificador indisponível";
        lowFpsSeconds=!receive&&targetFps>0&&fps<targetFps*.85?lowFpsSeconds+1:0;
        var hint=loss>=2?"Perda elevada no trajeto. Verifique a rede.":
            late>=3&&lowFpsSeconds>=2?"Possível sobrecarga do codificador.":
            !local&&valid&&speed==0?"Sem novos quadros nesta amostra.":
            receive&&valid&&prior.Freezes>=0&&s.Freezes>prior.Freezes?"Congelamento recente. A causa ainda é incerta.":
            lowFpsSeconds>=3?"FPS abaixo do alvo. Confira a captura e a banda.":
            valid||local?"Nenhum gargalo evidente nesta amostra.":"Coletando amostras…";
        return new(role,format,rate,frames,network,packets,freezes,encode,hint,s.AvailableKbps);
    }
}
