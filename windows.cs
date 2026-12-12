// 格式转换器 · Windows x64 | .NET Framework 4.8 WPF + adjacent ffmpeg.exe
// Define TEST to exercise the same media engine without a desktop.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Serialization;
using System.IO.Compression;
#if !TEST
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Windows.Shapes;
using Microsoft.Win32;
using Path = System.IO.Path;
#endif
[assembly: System.Reflection.AssemblyTitle("格式转换器")]
[assembly: System.Reflection.AssemblyVersion("1.1.0.0")]
[assembly: System.Reflection.AssemblyProduct("格式转换器")]
namespace FormatConverter {
public sealed class Clip {
    public string FileName;
    public int W,H,Rotation;
    public double Start,Length,Original,Rate=1,Fps=30,Volume=1;
    public double Left,Top,Right=1,Bottom=1;
    public bool Photo,Gif,Audio,Reverse,Mirror,H264;
    public int Transition;
    public double TransitionSeconds=.5;
    [XmlIgnore] public int Incoming,Outgoing,Sharpness;
    [XmlIgnore] public double InSeconds,OutSeconds,FadeOffset,FadeTotal;
    public double Duration {get{return Length/Rate;}}
    public bool Intact {get{return VideoIntact&&Volume==1;}}
    public bool VideoIntact {get{return Start==0&&Length==Original&&Rate==1&&!Reverse&&!Mirror&&
        Rotation==0&&Left==0&&Right==1&&Top==0&&Bottom==1&&Transition==0;}}
    public Clip Clone(){return (Clip)MemberwiseClone();}
    // The playhead is measured after retiming. Cut boundaries use source time.
    public Clip Slice(double a,double b){
        if(a<0||b>Duration+.000001||b<=a)throw new ArgumentException("截取位置无效");
        var c=Clone();
        if(!Photo)c.Start+=Math.Max(0,Reverse?Length-b*Rate:a*Rate);
        c.Length=(b-a)*Rate;
        return c;
    }
    public double At(double time){
        if(Photo)return 0;
        return Start+Math.Max(0,Math.Min(Math.Max(0,Length-.5/Fps),Reverse?Length-time*Rate-1/Fps:time*Rate));
    }
    public int X {get{return (int)Math.Min(W-1,Math.Round(Left*W));}}
    public int Y {get{return (int)Math.Min(H-1,Math.Round(Top*H));}}
    public int Width {get{return Math.Max(1,(int)Math.Round(Right*W)-X);}}
    public int Height {get{return Math.Max(1,(int)Math.Round(Bottom*H)-Y);}}
    public int OutW {get{return Rotation%180==0?Width:Height;}}
    public int OutH {get{return Rotation%180==0?Height:Width;}}
    public string Transform {
        get{return "crop="+Width+":"+Height+":"+X+":"+Y+":exact=1"+
           (Rotation==90?",transpose=clock":Rotation==180?",hflip,vflip":Rotation==270?",transpose=cclock":"")+
           (Mirror?",hflip":"");}
    }
    public void Validate(){
        if(!(W>0&&H>0&&W<=65535&&H<=65535&&Start>=0&&Length>0&&Original>0&&Length<864000&&
              (Photo||Start+Length<=Original+.01)&&Rate>=.25&&Rate<=8&&Fps>0&&Fps<=1000&&
              Left>=0&&Right<=1&&Right>Left&&Top>=0&&Bottom<=1&&Bottom>Top&&
              Rotation>=0&&Rotation<360&&Rotation%90==0&&Volume>=0&&Volume<=2&&Transition>=0&&Transition<=3&&TransitionSeconds>=.1&&TransitionSeconds<=3))throw new InvalidDataException("项目中的片段参数无效");
    }
}
public sealed class Caption {
    public string Text="";
    public double Start,End,X=.5,Y=.86,Scale=.066;
    public int Face,Color;
    public bool Bold=true,Box;
    internal static readonly string[] Fonts={"Microsoft YaHei","SimSun","Consolas"};
    internal static readonly string[] Colors={"FFFFFF","FFDE66","A5EAFF","AFF3BE","FFA8BC","101014"};
    public Caption Clone(){return (Caption)MemberwiseClone();}
    public void Validate(){
        if(string.IsNullOrWhiteSpace(Text)||!(Start>=0&&End>Start&&End<1e10&&X>=0&&X<=1&&Y>=0&&Y<=1&&Scale>=.02&&Scale<=.22&&Face>=0&&Face<Fonts.Length&&Color>=0&&Color<Colors.Length))
            throw new IOException("字幕内容、时间或样式无效");
    }
    static double Seconds(string stamp){
        double n=0;
        foreach(string part in stamp.Replace(',','.').Split(':'))n=n*60+double.Parse(part,CultureInfo.InvariantCulture);
        return n;
    }
    public static List<Caption> Parse(string text,double duration){
        var result=new List<Caption>();
        string stamp=@"((?:\d+:)?\d{1,2}:\d{2}[.,]\d{1,3})";
        foreach(string block in Regex.Split(text.TrimStart('\ufeff').Replace("\r",""),@"\n[ \t]*\n+")){
            var m=Regex.Match(block,@"(?m)^\s*"+stamp+@"[ \t]*-->[ \t]*"+stamp+@"[^\n]*\n");
            if(!m.Success)continue;
            string body=Regex.Replace(block.Substring(m.Index+m.Length),@"<[^>]*>","").Trim();
            double a=Seconds(m.Groups[1].Value),b=Math.Min(duration,Seconds(m.Groups[2].Value));
            if(a<b&&body.Length>0)result.Add(new Caption{Text=body,Start=a,End=b});
        }
        if(result.Count==0)throw new IOException("没有在成片时长内读到有效的 SRT 或 VTT 字幕");
        return result;
    }
}
public sealed class Inset {
    public Clip Source;
    public double Start,End,Offset,X=.76,Y=.24,Size=.36;
    public Inset Clone(){var o=(Inset)MemberwiseClone();o.Source=Source.Clone();return o;}
    public void Validate(){
        if(Source==null||!(Start>=0&&End>Start&&Offset>=0&&X>=0&&X<=1&&Y>=0&&Y<=1&&Size>=.08&&Size<=1&&
            (Source.Photo||End-Start+Offset<=Source.Original+.001)))throw new IOException("请检查画中画的时间与尺寸");
        Source.Validate();Engine.Local(Source.FileName);
    }
    public void Bounds(double w,double h,out double left,out double top,out double width,out double height){
        double k=Size*Math.Min(w/Source.W,h/Source.H);width=Source.W*k;height=Source.H*k;
        left=Math.Max(0,Math.Min(w-width,w*X-width/2));top=Math.Max(0,Math.Min(h-height,h*Y-height/2));
    }
}
public sealed class Project {
    public int Temperature;
    public List<Caption> Titles=new List<Caption>();
    public Inset Pip;
    public byte[] Poster;
    [XmlIgnore] public bool Layers {get{return Temperature!=0||Pip!=null||Titles.Count>0;}}
    public List<Clip> Clips=new List<Clip>();
    public string Music="";
    public double Gain=.35;
    public int Size,Fps,Quality,Repeat=1,Sharpness;
    public bool Forever=true,AsGif;
    public double Duration {get{return Clips.Sum(x=>x.Duration);}}
    public Project Clone(){
        var p=(Project)MemberwiseClone();p.Clips=Clips.Select(x=>x.Clone()).ToList();
        p.Titles=Titles.Select(t=>t.Clone()).ToList();p.Pip=Pip?.Clone();return p;
    }
    public void Save(string file){
        Engine.Atomic(file,tmp=>{using(var s=File.Create(tmp))new XmlSerializer(typeof(Project)).Serialize(s,this);});
    }
    public static Project Load(string file){
        Project p;
        using(var r=XmlReader.Create(file,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=16777216}))
            p=(Project)new XmlSerializer(typeof(Project)).Deserialize(r);
        if(p==null||p.Clips==null||p.Clips.Count==0||!(p.Gain>=0&&p.Gain<=1)||p.Size<0||p.Size>4||
           p.Fps<0||p.Fps>4||p.Quality<0||p.Quality>4||p.Sharpness<0||p.Sharpness>100||p.Repeat<1||p.Repeat>100)throw new InvalidDataException("项目无效");
        foreach(var c in p.Clips){c.Validate();Engine.Local(c.FileName);}
        if(!string.IsNullOrEmpty(p.Music))Engine.Local(p.Music);
        if(p.Temperature< -100||p.Temperature>100||p.Titles==null)throw new IOException("调色或字幕无效");
        foreach(var t in p.Titles)t.Validate();
        p.Titles=p.Titles.OrderBy(c=>c.Start).ToList();
        p.Pip?.Validate();
        return p;
    }
}

// Stream sub-blocks instead of decoding indexed pixels or scanning inside LZW data.
static class GifBlocks {
    static int Table(int flags){return (flags&128)==0?0:6<<(flags&7);}
    public static double ProcessFile(string path,string output,int repeats,bool loop,CancellationToken ct){
        var buf=new byte[131072];
        using(var input=new BufferedStream(File.OpenRead(path),131072))
        using(var dest=output==null?Stream.Null:new FileStream(output,FileMode.Create,FileAccess.ReadWrite,FileShare.None,131072)){
            Action<int> read=n=>{int pos=0;while(pos<n){int got=input.Read(buf,pos,n-pos);if(got==0)throw new EndOfStreamException();pos+=got;}};
            Func<int> one=()=>{int n=input.ReadByte();if(n<0)throw new EndOfStreamException();return n;};
            Action<int> copy=n=>{read(n);dest.Write(buf,0,n);};
            Action<bool> blocks=keep=>{for(;;){int len=one();read(len);if(keep){dest.WriteByte((byte)len);dest.Write(buf,0,len);}if(len==0)return;}};
            read(13);
            if(!Regex.IsMatch(Encoding.ASCII.GetString(buf,0,6),"^GIF8[79]a$"))throw new InvalidDataException("GIF 文件头损坏");
            if(loop)buf[4]=57;
            dest.Write(buf,0,13);copy(Table(buf[10]));
            if(loop){var ext=Encoding.ASCII.GetBytes("NETSCAPE2.0");dest.Write(new byte[]{33,255,11},0,3);dest.Write(ext,0,11);dest.Write(new byte[]{3,1,0,0,0},0,5);}
            long begin=dest.Position,control=-1,last=-1;
            int frames=0,delay=10,flags=0,lastFlags=0;double seconds=0;bool transparent=false;
            for(;;){
                ct.ThrowIfCancellationRequested();
                int tag=one();if(tag==59)break;if(tag==0)continue;
                if(tag==44){
                    dest.WriteByte(44);copy(9);copy(Table(buf[8]));copy(1);blocks(true);
                    if(frames++==0)transparent=(flags&1)!=0;
                    seconds+=(delay<2?10:delay)/100.0;delay=10;
                    last=control;lastFlags=flags;flags=0;control=-1;
                }else if(tag==33){
                    int label=one();
                    if(label==255){
                        int n=one();read(n);string name=Encoding.ASCII.GetString(buf,0,n);
                        bool keep=name!="NETSCAPE2.0"&&name!="ANIMEXTS1.0";
                        if(keep){dest.WriteByte(33);dest.WriteByte(255);dest.WriteByte((byte)n);dest.Write(buf,0,n);}
                        if(n>0)blocks(keep);
                    }else{
                        dest.WriteByte(33);dest.WriteByte((byte)label);
                        if(label==249){
                            if(one()!=4)throw new InvalidDataException("GIF 帧信息损坏");
                            dest.WriteByte(4);control=dest.Position;copy(4);flags=buf[0];delay=buf[1]+256*buf[2];
                            if(one()!=0)throw new InvalidDataException("GIF 帧信息损坏");dest.WriteByte(0);
                        }else blocks(true);
                    }
                }else throw new InvalidDataException("GIF 数据损坏");
            }
            if(frames==0)throw new InvalidDataException("GIF 没有画面");
            if(output!=null){
                long end=dest.Position;
                if(repeats>1&&transparent&&last>=0&&(lastFlags&1)!=0&&(lastFlags&28)<8){
                    dest.Position=last;dest.WriteByte((byte)((lastFlags&~28)|8));dest.Position=end;
                }
                for(int n=1;n<repeats;n++)for(long offset=begin;offset<end;){
                    ct.ThrowIfCancellationRequested();long append=dest.Position;dest.Position=offset;
                    int got=dest.Read(buf,0,(int)Math.Min(buf.Length,end-offset));if(got<=0)throw new EndOfStreamException();
                    dest.Position=append;dest.Write(buf,0,got);offset+=got;
                }
                dest.WriteByte(59);
            }
            return seconds;
        }
    }
}
static class TimelineInsert {
    public static int NearestBoundary(double[] times,double at){
        if(at<=times[0])return 0;
        int last=times.Length-1;
        if(at>=times[last])return last;
        int right=Array.BinarySearch(times,at);
        if(right>=0)return right;
        right=~right;
        return at-times[right-1]<times[right]-at?right-1:right;
    }
    public static void Insert(List<Clip> clips,int slot,List<Clip> added){
        if(added.Count==0)return;
        if(slot>0){clips[slot-1].Transition=0;clips[slot-1].TransitionSeconds=.5;}
        var copies=added.Select(c=>{var next=c.Clone();next.Transition=0;next.TransitionSeconds=.5;return next;}).ToList();
        clips.InsertRange(slot,copies);
    }
    public static void Check(){
        var times=new[]{0d,2d,8d,9d};
        var points=new[]{-1d,0d,.999999,1d,2d,4.999999,5d,7.999999,8d,8.5,9d,10d};
        var expected=new[]{0,0,0,1,1,1,2,2,2,3,3,3};
        for(int i=0;i<points.Length;i++)if(NearestBoundary(times,points[i])!=expected[i])throw new IOException("插入位置异常");
        if(NearestBoundary(new[]{0d},1)!=0)throw new IOException("空时间轴插入异常");
        var a=new Clip{FileName="A",Transition=1};var b=new Clip{FileName="B",Transition=2};var c=new Clip{FileName="C"};
        var x=new Clip{FileName="X",Transition=3};var y=new Clip{FileName="Y"};var clips=new List<Clip>{a,b,c};
        Insert(clips,1,new List<Clip>{x,y});
        if(string.Join("",clips.Select(v=>v.FileName))!="AXYBC"||a.Transition!=0||b.Transition!=2||clips[1].Transition!=0||x.Transition!=3)throw new IOException("插入顺序或转场异常");
    }
}
static class BoundaryEffect {
    public static double Half(double seconds,double left,double right){return Math.Max(0,Math.Min(seconds,Math.Min(left,right))*.5);}
    public static void Resolve(List<Clip> clips,int i,Clip c){
        c.Incoming=i>0?clips[i-1].Transition:0;c.Outgoing=i+1<clips.Count?c.Transition:0;
        c.InSeconds=c.Incoming==0?0:Half(clips[i-1].TransitionSeconds,clips[i-1].Duration,c.Duration);
        c.OutSeconds=c.Outgoing==0?0:Half(c.TransitionSeconds,c.Duration,clips[i+1].Duration);
    }
    public static double Effective(int kind,double seconds){return kind==3?seconds*.5:seconds;}
    public static double Opacity(Clip c,double pos,out int kind){
        kind=0;double alpha=0,a=Effective(c.Incoming,c.InSeconds),b=Effective(c.Outgoing,c.OutSeconds);
        if(c.Incoming!=0&&a>0&&pos<a){kind=c.Incoming;alpha=1-pos/a;}
        if(c.Outgoing!=0&&b>0&&pos>c.Duration-b){kind=c.Outgoing;alpha=(pos-c.Duration+b)/b;}
        return Math.Max(0,Math.Min(1,alpha));
    }
    public static string Filters(Clip c){
        string f="";double a=Effective(c.Incoming,c.InSeconds),b=Effective(c.Outgoing,c.OutSeconds);
        double total=c.FadeTotal>0?c.FadeTotal:c.Duration;
        if(c.FadeOffset>0&&(a>0||b>0))f+=",setpts=PTS+"+Engine.N(c.FadeOffset)+"/TB";
        if(c.Incoming!=0&&a>0)f+=",fade=t=in:st=0:d="+Engine.N(a)+":color="+(c.Incoming==1?"black":"white");
        if(c.Outgoing!=0&&b>0)f+=",fade=t=out:st="+Engine.N(Math.Max(0,total-b))+":d="+Engine.N(b)+":color="+(c.Outgoing==1?"black":"white");
        if(c.FadeOffset>0&&(a>0||b>0))f+=",setpts=PTS-STARTPTS";
        return f;
    }
}
static class Engine {
#if TEST
    internal static string Tool="/usr/bin/ffmpeg";
#else
    internal static string Tool=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ffmpeg.exe");
#endif
    internal static CultureInfo Inv=CultureInfo.InvariantCulture;
    internal static string N(double v){return v.ToString("0.########",Inv);}
    internal static string Q(string s){if(s.IndexOfAny(new[]{'"','\n','\r'})>=0)throw new IOException("路径无效");return "\""+s+"\"";}
    internal static void Local(string s){
        if(string.IsNullOrWhiteSpace(s)||!Path.IsPathRooted(s)||!File.Exists(s))throw new FileNotFoundException("找不到本地素材\n"+s);
    }
    internal static string Input(string path){Local(path);return "-protocol_whitelist file,pipe -i "+Q(path)+" ";}
    public static void Atomic(string target,Action<string> write){
        string path=Path.GetFullPath(target);
        string tmp=Path.Combine(Path.GetDirectoryName(path),"fc-"+Guid.NewGuid().ToString("N")+Path.GetExtension(path));
        try{
            write(tmp);
            if(!File.Exists(tmp)||new FileInfo(tmp).Length==0)throw new IOException("没有生成有效内容");
            if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    internal static Process Start(string args,bool pipe=false){
        var si=new ProcessStartInfo(Tool,"-nostdin -hide_banner -nostats -y "+args){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,StandardErrorEncoding=Encoding.UTF8,
            RedirectStandardOutput=pipe};
        return Process.Start(si);
    }
    internal static void Stop(Process p){try{if(!p.HasExited)p.Kill();}catch{}}
    public static string Run(string args,CancellationToken ct,Action<double> progress=null,double duration=1,bool probe=false){
        ct.ThrowIfCancellationRequested();
        using(var p=Start((probe?"":"-loglevel error -progress pipe:2 ")+args))
        using(ct.Register(()=>Stop(p))){
            string line;var log=new StringBuilder();
            while((line=p.StandardError.ReadLine())!=null){
                long us;
                if(line.StartsWith("out_time_us=")&&long.TryParse(line.Substring(12),out us)){
                    if(progress!=null)progress(Math.Min(.999,Math.Max(0,us/1000000.0/duration)));
                }else if(probe||!Regex.IsMatch(line,@"^\w+=")){
                    if(log.Length<32768)log.AppendLine(line);
                }
            }
            p.WaitForExit();ct.ThrowIfCancellationRequested();
            if(!probe&&p.ExitCode!=0)throw new IOException(log.Length==0?"无法转换该文件":log.ToString().Trim());
            return log.ToString();
        }
    }
    public static Clip Probe(string file,CancellationToken ct){
        string ext=Path.GetExtension(file).ToLowerInvariant();
        bool gif=ext==".gif",photo=Regex.IsMatch(ext,@"^\.(png|jpe?g|bmp|tiff?|webp|avif|heic|tga|ico|ppm|pgm|jxl|jfif)$");
        string log=Run((gif?"-ignore_loop 1 ":"")+Input(file),ct,null,1,true);
        var v=Regex.Match(log,@"Stream #0:\d+.*?Video:[^\r\n]*?\b(\d{1,5})x(\d{1,5})\b[^\r\n]*");
        var d=Regex.Match(log,@"Duration: (\d+):(\d+):([\d.]+)");
        if(!v.Success||v.Value.Contains("attached pic"))throw new InvalidDataException("无法读取画面，音频请用配乐或批量转换");
        int w=int.Parse(v.Groups[1].Value),h=int.Parse(v.Groups[2].Value);
        var rotate=Regex.Match(log,@"rotation of (-?[\d.]+)");
        if(rotate.Success&&Math.Abs(Math.Round(double.Parse(rotate.Groups[1].Value,Inv)/90))%2==1){int z=h;h=w;w=z;}
        var f=Regex.Match(v.Value,@"([\d.]+) fps");
        double fps=f.Success?double.Parse(f.Groups[1].Value,Inv):30;
        double seconds=photo?3:gif?GifBlocks.ProcessFile(file,null,1,false,ct):
            d.Success?int.Parse(d.Groups[1].Value)*3600+int.Parse(d.Groups[2].Value)*60+double.Parse(d.Groups[3].Value,Inv):0;
        if(seconds<=0)throw new InvalidDataException("无法读取时长");
        Clip c=new Clip{FileName=file,W=w,H=h,Length=seconds,Original=seconds,Fps=fps>0&&fps<=1000?fps:30,
            Photo=photo,Gif=gif,H264=v.Value.Contains("Video: h264"),Audio=!photo&&!gif&&Regex.IsMatch(log,@"Stream #0:\d+[^\n]*Audio:")};
        c.Validate();return c;
    }
    static string Tempo(double speed){
        string result="";
        while(speed>2){result+=",atempo=2";speed/=2;}
        while(speed<.5){result+=",atempo=0.5";speed*=2;}
        return result+(speed==1?"":",atempo="+N(speed));
    }
    static string Source(Clip c){
        return (c.Gif?"-ignore_loop 1 ":"")+(c.Start>0&&!c.Photo?"-ss "+N(c.Start)+" ":"")+
            (c.Photo?"":"-t "+N(c.Length)+" ")+"-threads 2 "+Input(c.FileName);
    }

    internal static string SharpFilter(int sharpness){return sharpness<=0?"":",unsharp=3:3:"+N(sharpness*.008)+":3:3:0";}
    static string Encoder(int mode){
        switch(mode){
            case 1:return "-c:v libx264 -crf 15 -preset slow";
            case 2:return "-c:v libx264 -crf 21 -preset veryfast";
            case 3:return "-c:v libx265 -crf 19 -preset medium -tag:v hvc1";
            default:return "-c:v libx264 -crf 18 -preset medium";
        }
    }
    // Selecting a compiled-in accelerator alone is unreliable. Encode a tiny sample once.
    static string hardware;
    static string Hardware(CancellationToken ct){
        if(hardware!=null)return hardware;
        foreach(string s in new[]{"-c:v h264_nvenc -preset p5 -rc vbr -cq 18 -b:v 0","-c:v h264_qsv -global_quality 18","-c:v h264_amf -quality quality -rc cqp -qp_i 17 -qp_p 19"}){
            try{Run("-f lavfi -i color=size=320x240 -frames:v 1 "+s+" -f null -",ct);return hardware=s;}
            catch(IOException){}
        }
        return hardware=Encoder(0);
    }
    // Palette/framesync filters may negotiate a different time base on different FFmpeg builds.
    // Rebuild the GIF timestamps in centiseconds after paletteuse, not before it.
    static int GifFrames(double seconds,int fps){return Math.Max(1,(int)Math.Round(seconds*fps,MidpointRounding.AwayFromZero));}
    static string GifClock(int fps){return ",settb=1/100,setpts=round(N*100/"+fps+")";}
    static string GifMux(double seconds,int fps){
        int count=GifFrames(seconds,fps);
        int delay=Math.Max(1,(int)Math.Round(count*100.0/fps,MidpointRounding.AwayFromZero)-(int)Math.Round((count-1)*100.0/fps,MidpointRounding.AwayFromZero));
        return "-loop -1 -final_delay "+delay+" -enc_time_base 1:100 -frames:v "+count;
    }
    internal static bool HasAudio(string path,CancellationToken ct){
        return Regex.IsMatch(Run(Input(path),ct,null,1,true),@"Stream #0:\d+[^\n]*Audio:");
    }
    internal static string Warm(int value){
        if(value==0)return "";
        double k=value*.002;
        return ",colorchannelmixer=rr="+N(1+k)+":gg="+N(1-.16*k)+":bb="+N(1-1.25*k);
    }
    static string AssTime(double t){
        long cs=(long)Math.Max(0,Math.Round(100*t));
        return string.Format(Inv,"{0}:{1:00}:{2:00}.{3:00}",cs/360000,cs/6000%60,cs/100%60,cs%100);
    }
    static bool WriteCaptions(Project p,string file,int w,int h,double first,double duration){
        if(p.Titles.Count==0)return false;
        var data=new StringBuilder("[Script Info]\nScriptType: v4.00+\nPlayResX: "+w+"\nPlayResY: "+h+"\nScaledBorderAndShadow: yes\nWrapStyle: 0\n\n[V4+ Styles]\n");
        data.Append("Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding\n");
        for(int i=0;i<2;i++)data.Append("Style: S"+i+",Microsoft YaHei,28,&H00FFFFFF,&H00FFFFFF,&H00000000,&H80000000,-1,0,0,0,100,100,0,0,"+(i==1?"3":"1")+",1,0,5,0,0,0,1\n");
        data.Append("\n[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\n");
        bool any=false;
        var stack=new List<Caption>();
        foreach(var t in p.Titles){
            double a=Math.Max(0,t.Start-first),b=Math.Min(duration,t.End-first);if(a>=b)continue;
            t.Validate();any=true;
            string rgb=Caption.Colors[t.Color],bgr=rgb.Substring(4)+rgb.Substring(2,2)+rgb.Substring(0,2);
            double font=Math.Min(w,h)*t.Scale;
            double cx=t.X*w,cy=t.Y*h;
            int lines=t.Text.Count(ch=>ch=='\n')+1;
            if(t.X==.5&&t.Y==.86){
                stack.RemoveAll(earlier=>earlier.End<=t.Start);
                foreach(var earlier in stack)cy-=Math.Min(w,h)*earlier.Scale*(1.18*(1+earlier.Text.Count(ch=>ch=='\n'))+.24);
                stack.Add(t);
            }
            double padY=Math.Min(h*.5,font*(.59*lines+.15));
            cy=Math.Max(padY,Math.Min(h-padY,cy));
            double padX=Math.Min(w*.47,font*(.15+t.Text.Split('\n').Max((string line)=>line.Sum((char ch)=>ch<128?.55:1.0))*.5));
            cx=Math.Max(padX,Math.Min(w-padX,cx));
            string body=t.Text.Replace("\\","＼").Replace("{","｛").Replace("}","｝").Replace("\r","").Replace("\n",@"\N");
            data.Append("Dialogue: 0,"+AssTime(a)+","+AssTime(Math.Max(a+.01,b))+",S"+(t.Box?1:0)+",,0,0,0,,{"+
                @"\an5\pos("+N(Math.Round(cx))+","+N(Math.Round(cy))+@")\fn"+Caption.Fonts[t.Face]+
                @"\fs"+N(Math.Max(1,Math.Round(font)))+@"\b"+(t.Bold?"1":"0")+@"\c&H"+bgr+@"&\3c&H"+(t.Color==5?"FFFFFF":"000000")+
                @"&\3a&H"+(t.Box?"55":"10")+@"&\bord"+N(Math.Max(.5,font*(t.Box?.16:.045)))+"}"+body+"\n");
        }
        if(any)File.WriteAllText(file,data.ToString(),new UTF8Encoding(false));
        return any;
    }
    static string AssPath(string file){
        return "ass=filename='"+file.Replace("\\","/").Replace(":","\\:").Replace("'","'\\\\\\''")+"'";
    }
    // Compose after concatenation and before the palette or the final encoder.
    static int Layers(Project p,StringBuilder args,StringBuilder g,int inputs,int w,int h,double start,double duration,string ass){
        string src="base";var q=p.Pip;
        if(q!=null&&q.Start<start+duration&&q.End>start){
            double left,top,iw,ih;q.Bounds(w,h,out left,out top,out iw,out ih);
            double a=Math.Max(0,q.Start-start),b=Math.Min(duration,q.End-start),offset=q.Offset+Math.Max(0,start-q.Start);
            if(!q.Source.Photo)args.Append((q.Source.Gif?"-ignore_loop 1 ":"")+"-ss "+N(offset)+" -t "+N(Math.Max(.08,b-a))+" ");
            args.Append("-threads 2 "+Input(q.Source.FileName));
            g.Append(";["+inputs+":v:0]scale="+Math.Max(2,(int)Math.Round(iw))+":"+Math.Max(2,(int)Math.Round(ih))+":flags=bicubic,setsar=1,settb=AVTB,setpts=PTS-STARTPTS+"+N(a)+"/TB[inset]");
            g.Append(";[base][inset]overlay=x="+(int)left+":y="+(int)top+":eof_action=repeat:enable='gte(t,"+N(a)+")*lt(t,"+N(b)+")'[composite]");
            inputs++;src="composite";
        }
        bool words=WriteCaptions(p,ass,w,h,start,duration);
        g.Append(";["+src+"]"+(words?AssPath(ass):"null")+"[cfr]");
        return inputs;
    }
    public static byte[] Cover(Project p,double time,string album,CancellationToken ct,bool png=false){
        string root=Path.Combine(Path.GetTempPath(),"poster-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try{
            var first=p.Clips[0];double scale=png?1:Math.Min(1,1440.0/Math.Max(first.OutW,first.OutH));
            int w=Math.Max(2,(int)Math.Round(first.OutW*scale)&~1),h=Math.Max(2,(int)Math.Round(first.OutH*scale)&~1);
            if(png){w=first.OutW;h=first.OutH;}
            double t=Math.Max(0,Math.Min(p.Duration-.001,time)),local=t;int i=0;
            while(i+1<p.Clips.Count&&local>=p.Clips[i].Duration)local-=p.Clips[i++].Duration;
            var clip=p.Clips[i];string jpg=Path.Combine(root,png?"still.png":"cover.jpg");
            var args=new StringBuilder("-filter_complex_threads 2 ");
            var graph=new StringBuilder("[0:v:0]");
            if(album!=null){args.Append(Input(album));graph.Append("null");}
            else{
                var effect=clip.Clone();BoundaryEffect.Resolve(p.Clips,i,effect);
                int kind;double alpha=BoundaryEffect.Opacity(effect,local,out kind);
                if(!clip.Photo)args.Append((clip.Gif?"-ignore_loop 1 ":"")+"-ss "+N(Math.Max(0,Math.Min(clip.At(local),clip.Original-1/clip.Fps)))+" ");
                args.Append(Input(clip.FileName));graph.Append(clip.Transform+Warm(p.Temperature)+SharpFilter(p.Sharpness));
                if(alpha>0)graph.Append(",drawbox=c="+(kind==1?"black":"white")+"@"+N(alpha)+":t=fill");
            }
            graph.Append(",scale="+w+":"+h+":force_original_aspect_ratio=decrease,pad="+w+":"+h+":(ow-iw)/2:(oh-ih)/2,setsar=1,setpts=PTS-STARTPTS[base]");
            if(album==null)Layers(p,args,graph,1,w,h,t,.08,Path.Combine(root,"cover.ass"));
            else graph.Append(";[base]null[cfr]");
            Run(args+"-filter_complex "+Q(graph.ToString())+" -map [cfr] -frames:v 1 -q:v 2 -threads 1 -update 1 "+Q(jpg),ct);
            if(!File.Exists(jpg))throw new IOException("该位置没有可用画面，请稍向前移动");
            return File.ReadAllBytes(jpg);
        }finally{Directory.Delete(root,true);}
    }
    static void Graph(Project p,double start,List<Clip> clips,int w,int h,int fps,bool gif,bool audio,string music,double gain,
                     string output,string encoder,bool partial,CancellationToken ct,Action<double> progress){
        string ass=Path.Combine(Path.GetTempPath(),"captions-"+Guid.NewGuid().ToString("N")+".ass");
        try{
        var args=new StringBuilder("-filter_complex_threads 4 ");
        var graph=new StringBuilder();var join=new StringBuilder();
        double duration=clips.Sum(c=>c.Duration);
        string fmt=gif?"bgra":"yuv420p";
        for(int i=0;i<clips.Count;i++){
            var c=clips[i];args.Append(Source(c));
            string span=N(c.Duration);
            // Scale the photo once. tpad repeats references to the scaled frame.
            graph.Append("["+i+":v:0]"+c.Transform+",scale="+w+":"+h+":force_original_aspect_ratio=decrease:flags=lanczos,"+
               "format="+fmt+",pad="+w+":"+h+":(ow-iw)/2:(oh-ih)/2:color=black,setsar=1,"+
               (c.Reverse&&!c.Photo?"reverse,":"")+"settb=AVTB,setpts=(PTS-STARTPTS)/"+N(c.Rate)+
               (c.Photo?",loop=loop=-1:size=1:start=0,setpts=N/("+fps+"*TB)":"")+
               ",tpad=stop_mode=clone:stop_duration="+span+",fps="+fps+":round=near,trim=duration="+span+",setpts=PTS-STARTPTS"+Warm(p.Temperature)+SharpFilter(c.Sharpness)+BoundaryEffect.Filters(c)+",format="+fmt+(gif?",settb=1/"+fps+",setpts=N":"")+"[v"+i+"];");
            join.Append("[v"+i+"]");
            if(audio){
                graph.Append(c.Audio&&c.Volume>0?
                  "["+i+":a:0]atrim=duration="+N(c.Length)+",aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo,"+
                  (c.Reverse?"areverse,":"")+"asetpts=PTS-STARTPTS"+Tempo(c.Rate)+",volume="+N(c.Volume)+",apad,":
                  "anullsrc=r=48000:cl=stereo,aformat=sample_fmts=fltp,");
                graph.Append("atrim=duration="+span+",asetpts=PTS-STARTPTS[a"+i+"];");join.Append("[a"+i+"]");
            }
        }
        graph.Append(join+"concat=n="+clips.Count+":v=1:a="+(audio?1:0)+"[vid]"+(audio?"[aud]":""));
        graph.Append(";[vid]tpad=stop_mode=clone:stop_duration=0.25,fps="+fps+",trim=end_frame="+GifFrames(duration,fps)+",setpts=N[base]");
        int inputs=Layers(p,args,graph,clips.Count,w,h,start,duration,ass);
        string map=" -map [cfr] ";
        if(gif&&!partial){
            // Per-frame palettes avoid buffering a whole film during palette generation.
            graph.Append(";[cfr]split[g0][g1];[g0]palettegen=stats_mode=single:reserve_transparent=1[pal];[g1][pal]paletteuse=new=1:dither=sierra2_4a"+GifClock(fps)+"[out]");
            map=" -map [out] ";
        }
        if(audio){
            if(!string.IsNullOrEmpty(music)){
                args.Append("-stream_loop -1 "+Input(music));
                graph.Append(";["+inputs+":a:0]aresample=48000,atrim=duration="+N(duration)+",asetpts=PTS-STARTPTS,volume="+N(gain)+"[bg];[aud][bg]amix=inputs=2:duration=first:normalize=0,alimiter=limit=0.97:latency=1[mix]");
                map+=" -map [mix] ";
            }else map+=" -map [aud] ";
        }
        string codec=partial?(gif?"-c:v ffv1 -level 3 -threads 4 ":encoder+" -pix_fmt yuv420p ")+(audio?"-c:a pcm_s16le":"-an"):
            gif?GifMux(duration,fps):encoder+" -pix_fmt yuv420p -movflags +faststart "+(audio?"-c:a aac -b:a 224k":"-an");
        string script=Path.GetTempFileName();
        try{
            File.WriteAllText(script,graph.ToString(),new UTF8Encoding(false));
            Run(args+"-filter_complex_script "+Q(script)+map+codec+(gif?" -fps_mode passthrough ":" -fps_mode cfr -r "+fps+" -t "+N(duration)+" ")+Q(output),ct,progress,duration);
        }finally{File.Delete(script);}
        }finally{File.Delete(ass);}
    }
    static void Render(Project p,string output,string work,bool gif,CancellationToken ct,Action<double> progress){
        var first=p.Clips[0];int w=first.OutW,h=first.OutH;
        int bound=new[]{0,720,1080,1440,2160}[p.Size];
        if(bound>0){double k=(double)bound/Math.Min(w,h);w=(int)Math.Round(w*k);h=(int)Math.Round(h*k);}
        if(!gif){w=Math.Max(2,w&~1);h=Math.Max(2,h&~1);}
        if((long)w*h>40000000)throw new IOException("画布过大，请降低输出尺寸");
        int fps=new[]{0,24,30,50,60}[p.Fps];
        if(fps==0)fps=gif?20:(int)Math.Max(24,Math.Min(60,Math.Round(p.Clips.Where(c=>!c.Photo&&!c.Gif).Select(c=>c.Fps).DefaultIfEmpty(30).Max())));
        bool sound=!gif&&(p.Clips.Any(c=>c.Audio&&c.Volume>0)||!string.IsNullOrEmpty(p.Music));
        string codec=gif?"":p.Quality==4?Hardware(ct):Encoder(p.Quality);
        var parts=new List<Clip>();
        for(int i=0;i<p.Clips.Count;i++){
            Clip c=p.Clips[i].Clone();c.Sharpness=p.Sharpness;BoundaryEffect.Resolve(p.Clips,i,c);
            // Bound the reverse filter's frame store even on 4K inputs.
            int capacity=Math.Max(1,(int)(201326592L/Math.Max(1L,(long)w*h*(gif?4:2))));
            int count=c.Reverse&&!c.Photo?(int)Math.Ceiling(c.Length*c.Fps/capacity):1;
            if(count<=1){parts.Add(c);continue;}
            for(int n=0;n<count;n++){
                var part=c.Slice(c.Duration*n/count,c.Duration*(n+1)/count);
                // Use the original playback position for each chunk's fade.
                part.FadeOffset=c.Duration*n/count;part.FadeTotal=c.Duration;parts.Add(part);
            }
        }
        if(parts.Count<=6&&parts.Sum(x=>x.FileName.Length)<22000&&parts.Count(x=>x.Reverse)<=1){
            Graph(p,0,parts,w,h,fps,gif,sound,p.Music,p.Gain,output,codec,false,ct,progress);return;
        }
        // Bound concurrent decoders and command-line length. Keep compressed video packets
        // for MP4 and join uncompressed audio before the single AAC encode.
        var manifest=new StringBuilder();double done=0,total=p.Duration;
        for(int i=0;i<parts.Count;){
            int n=1;
            while(n<6&&i+n<parts.Count&&!parts[i].Reverse&&!parts[i+n].Reverse&&parts.GetRange(i,n+1).Sum(c=>c.FileName.Length)<22000)n++;
            var batch=parts.GetRange(i,n);string name=i+".mkv";
            double d=batch.Sum(x=>x.Duration);
            Graph(p,done,batch,w,h,fps,gif,sound,"",0,Path.Combine(work,name),codec,true,ct,x=>progress((done+x*d)/total*.88));
            manifest.AppendLine("file "+name);done+=d;i+=n;
        }
        string list=Path.Combine(work,"list.txt");File.WriteAllText(list,manifest.ToString(),new UTF8Encoding(false));
        string cmd="-filter_complex_threads 4 -f concat -safe 1 "+Input(list);
        if(gif)cmd+="-filter_complex \"[0:v]settb=AVTB,setpts=N/("+fps+"*TB),tpad=stop_mode=clone:stop_duration=1,fps="+fps+",trim=end_frame="+GifFrames(total,fps)+",split[a][b];[a]palettegen=stats_mode=single[p];[b][p]paletteuse=new=1:dither=sierra2_4a"+GifClock(fps)+"\" -an "+GifMux(total,fps)+" ";
        else{
            if(!string.IsNullOrEmpty(p.Music))cmd+="-stream_loop -1 "+Input(p.Music)+"-filter_complex \"[1:a]volume="+N(p.Gain)+"[bg];[0:a][bg]amix=inputs=2:duration=first:normalize=0,alimiter=limit=0.97:latency=1[m]\" -map 0:v -map [m] ";
            cmd+="-c:v copy "+(p.Quality==3?"-tag:v hvc1 ":"")+(sound?"-c:a aac -b:a 224k ":"-an ")+"-movflags +faststart ";
        }
        Run(cmd+(gif?"-fps_mode passthrough ":"-t "+N(total)+" ")+Q(output),ct,x=>progress(.88+x*.12),total);
    }
    // Leave the editor history untouched, including cuts that can be coalesced for export.
    internal static Project JoinCuts(Project input){
        if(input.Clips.Count<2)return input;
        var p=input.Clone();var outClips=new List<Clip>(p.Clips.Count);
        foreach(var c in p.Clips){
            var a=outClips.LastOrDefault();
            if(a!=null&&!a.Photo&&!a.Gif&&!c.Gif&&!c.Photo&&!c.Reverse&&!a.Reverse&&a.Transition==0&&
                a.FileName==c.FileName&&Math.Abs(a.Start+a.Length-c.Start)<.0000005&&
                a.Rate==c.Rate&&a.Volume==c.Volume&&a.Rotation==c.Rotation&&a.Mirror==c.Mirror&&
                a.Left==c.Left&&a.Top==c.Top&&a.Right==c.Right&&a.Bottom==c.Bottom){
                a.Length=c.Start+c.Length-a.Start;
                if(a.Start==0&&Math.Abs(a.Length-a.Original)<.0000005)a.Length=a.Original;
                a.Transition=c.Transition;a.TransitionSeconds=c.TransitionSeconds;
            }else outClips.Add(c);
        }
        p.Clips=outClips;return p;
    }
    static void AudioOnly(Project p,Clip c,string tmp,CancellationToken ct,Action<double> progress){
        string cmd=Input(c.FileName),duration=N(c.Original);
        bool original=c.Audio&&c.Volume>0,bg=!string.IsNullOrEmpty(p.Music)&&p.Gain>0;
        if(bg)cmd+="-stream_loop -1 "+Input(p.Music);
        if(original||bg){
            string fmt="aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo,apad,atrim=duration="+duration+",asetpts=PTS-STARTPTS,volume=";
            string fx=(original?"[0:a:0]"+fmt+N(c.Volume)+"[main];":"")+(bg?"[1:a:0]"+fmt+N(p.Gain)+"[bg];":"");
            fx+=(original&&bg?"[main][bg]amix=inputs=2:duration=first:normalize=0,":original?"[main]":"[bg]")+"alimiter=limit=0.97:latency=1[mix]";
            cmd+="-filter_complex "+Q(fx)+" -map 0:v:0 -map [mix] -c:a aac -b:a 224k ";
        }else cmd+="-map 0:v:0 -an ";
        Run(cmd+"-c:v copy -movflags +faststart -t "+duration+" "+Q(tmp),ct,progress,c.Original);
    }
    public static void Export(Project p,string path,CancellationToken ct,Action<double> progress){
        if(p.Clips.Count==0)throw new IOException("请先添加素材");
        if(p.Repeat<1||p.Repeat>100)throw new IOException("重复次数超出范围");
        foreach(var c in p.Clips){c.Validate();Local(c.FileName);}
        if(p.Clips.Any(c=>string.Equals(c.FileName,path,StringComparison.OrdinalIgnoreCase))||string.Equals(p.Music,path,StringComparison.OrdinalIgnoreCase))throw new IOException("请另存为新文件");
        p=JoinCuts(p);
        bool gif=Path.GetExtension(path).ToLowerInvariant()==".gif";var a=p.Clips[0];
        bool intact=!p.Layers&&p.Clips.Count==1&&a.VideoIntact&&p.Fps==0&&p.Size==0&&p.Sharpness==0;
        p.Pip?.Validate();
        if(p.Pip!=null&&string.Equals(p.Pip.Source.FileName,path,StringComparison.OrdinalIgnoreCase))throw new IOException("不能覆盖画中画素材");
        if(!gif&&p.Poster!=null){
            Atomic(path,tmp=>{
                var data=p.Clone();data.Poster=null;
                string video=tmp+".movie.mp4",picture=tmp+".jpg";
                try{
                    Export(data,video,ct,x=>progress(x*.94));File.WriteAllBytes(picture,p.Poster);
                    Run(Input(video)+Input(picture)+"-map 0:v:0 -map 0:a? -map 1:v:0 -c copy -disposition:v:1 attached_pic -movflags +faststart "+Q(tmp),ct,x=>progress(.94+x*.06),p.Duration*p.Repeat);
                }finally{File.Delete(video);File.Delete(picture);}
            });progress(1);return;
        }
        Atomic(path,tmp=>{
            ct.ThrowIfCancellationRequested();
            if(!gif&&p.Repeat>1){
                string once=tmp+".once.mp4";
                try{
                    var single=p.Clone();single.Repeat=1;
                    Export(single,once,ct,x=>progress(x*.78));
                    Run("-stream_loop "+(p.Repeat-1)+" "+Input(once)+"-map 0:v:0 -map 0:a? -c copy -movflags +faststart -t "+
                        N(p.Duration*p.Repeat)+" "+Q(tmp),ct,x=>progress(.78+.22*x),p.Duration*p.Repeat);
                    return;
                }finally{File.Delete(once);}
            }
            if(gif&&!p.Layers&&a.Gif&&p.Fps==0&&p.Size==0&&p.Sharpness==0&&p.Clips.All(c=>c.Intact&&string.Equals(c.FileName,a.FileName,StringComparison.OrdinalIgnoreCase))){
                GifBlocks.ProcessFile(a.FileName,tmp,checked(p.Repeat*p.Clips.Count),p.Forever,ct);return;
            }
            if(!gif&&intact&&a.Volume==1&&a.H264&&p.Quality==0&&string.IsNullOrEmpty(p.Music)&&
                    string.Equals(Path.GetExtension(a.FileName),".mp4",StringComparison.OrdinalIgnoreCase)){
                // No scaling, timing, color or audio changes: keep every original packet.
                using(var input=File.OpenRead(a.FileName))
                using(var dst=File.Create(tmp)){
                    var buffer=new byte[1048576];int n;
                    while((n=input.Read(buffer,0,buffer.Length))>0){
                        ct.ThrowIfCancellationRequested();dst.Write(buffer,0,n);progress((double)input.Position/input.Length);
                    }
                }
                return;
            }
            if(!gif&&intact&&a.H264&&p.Quality==0&&(!string.IsNullOrEmpty(p.Music)||a.Volume!=1)&&
               string.Equals(Path.GetExtension(a.FileName),".mp4",StringComparison.OrdinalIgnoreCase)){
                try{AudioOnly(p,a,tmp,ct,progress);return;}
                catch(IOException){ct.ThrowIfCancellationRequested();File.Delete(tmp);}
            }
            string work=Path.Combine(Path.GetTempPath(),"fc-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(work);
            try{
                string target=gif?Path.Combine(work,"once.gif"):tmp;
                try{Render(p,target,work,gif,ct,progress);}
                catch(IOException) when(!gif&&p.Quality==4&&hardware!=Encoder(0)){
                    var safe=p.Clone();safe.Quality=0;Render(safe,target,work,false,ct,progress);
                }
                if(gif)GifBlocks.ProcessFile(target,tmp,p.Repeat,p.Forever,ct);
                ct.ThrowIfCancellationRequested();
            }finally{try{Directory.Delete(work,true);}catch(IOException){}}
        });progress(1);
    }
    public static void Smoke(){
        TimelineInsert.Check();
        string root=Path.Combine(Path.GetTempPath(),"fc-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try{
            var ct=CancellationToken.None;string path=Path.Combine(root,"test video.mp4");
            Run("-f lavfi -i testsrc2=size=160x120:rate=30:duration=2 -f lavfi -i sine=duration=2 -c:v libx264 -c:a aac "+Q(path),ct);
            var a=Probe(path,ct);var movie=new Project();
            var b=a.Slice(1,2);b.Rate=2;b.Reverse=true;b.Left=.25;
            movie.Clips.Add(a.Slice(0,1));movie.Clips.Add(b);
            string mp4=Path.Combine(root,"cut.mp4"),gif=Path.Combine(root,"cut.gif");
            Export(movie,mp4,ct,x=>{});var result=Probe(mp4,ct);
            if(!result.Audio||Math.Abs(result.Length-1.5)>.06)throw new IOException("混剪时长或音轨异常");
            Export(movie,gif,ct,x=>{});
            if(Math.Abs(Probe(gif,ct).Length-1.5)>.06)throw new IOException("GIF 时长异常");
            movie.Sharpness=60;movie.Clips[0].Transition=2;movie.Clips[0].TransitionSeconds=.6;
            string effect=Path.Combine(root,"effect.mp4"),effectGif=Path.Combine(root,"effect.gif");
            Export(movie,effect,ct,x=>{});var checkedEffect=Probe(effect,ct);
            if(!checkedEffect.Audio||Math.Abs(checkedEffect.Length-1.5)>.06)throw new IOException("转场音画时长异常");
            Export(movie,effectGif,ct,x=>{});
            double actualGif=Probe(effectGif,ct).Length;
            // Exercise the packaged FFmpeg, including libass and Windows path escaping.
            var check=new Project{Music=path};
            check.Clips.Add(a.Slice(0,.8));check.Clips.Add(a.Slice(.8,2));
            if(JoinCuts(check).Clips.Count!=1||check.Clips.Count!=2)throw new IOException("连续片段合并失败");
            string music=Path.Combine(root,"music.mp4");
            Export(check,music,ct,x=>{});
            if(!Probe(music,ct).Audio)throw new IOException("配乐未写入");
            check.Temperature=30;check.Pip=new Inset{Source=a.Clone(),Start=.25,End=1.6};
            check.Titles=Caption.Parse("1\n00:00:00,100 --> 00:00:01,300\nTest",2);
            check.Poster=Cover(check,.5,null,ct);
            string layers=Path.Combine(root,"layers.mp4");
            Export(check,layers,ct,x=>{});
            if(!Probe(layers,ct).Audio||!Run(Input(layers),ct,null,1,true).Contains("attached pic"))
                throw new IOException("画中画、字幕或封面导出不完整");
            if(Math.Abs(actualGif-1.5)>.06)throw new IOException("转场 GIF 时长异常：预期 1.5 秒，实际 "+N(actualGif)+" 秒");
        }finally{Directory.Delete(root,true);}
    }
    public static void Snapshot(Project p,double time,string path,CancellationToken ct){
        if(p.Clips.Any(c=>string.Equals(c.FileName,path,StringComparison.OrdinalIgnoreCase))||
            (p.Pip!=null&&string.Equals(p.Pip.Source.FileName,path,StringComparison.OrdinalIgnoreCase)))
            throw new IOException("请另存为新文件");
        Atomic(path,tmp=>File.WriteAllBytes(tmp,Cover(p,time,null,ct,true)));
    }
    public static void ConvertOne(string file,string path,CancellationToken ct){
        string ext=Path.GetExtension(path).ToLowerInvariant();
        if(string.Equals(path,file,StringComparison.OrdinalIgnoreCase))throw new IOException("不能覆盖源文件");
        if(Documents.Supports(ext)){Documents.ConvertFile(file,path,ct);return;}
        if(ext==".mp4"||ext==".gif"){
            var p=new Project();p.Clips.Add(Probe(file,ct));Export(p,path,ct,x=>{});return;
        }
        string settings;
        switch(ext){
            case ".mp3":settings="-vn -c:a libmp3lame -q:a 1";break;
            case ".m4a":settings="-vn -c:a aac -b:a 256k";break;
            case ".flac":settings="-vn -c:a flac";break;
            case ".wav":settings="-vn -c:a pcm_s24le";break;
            case ".opus":settings="-vn -c:a libopus -b:a 160k";break;
            case ".mkv":settings="-map 0:v? -map 0:a? -c copy";break;
            case ".webp":settings="-frames:v 1 -an -c:v libwebp -lossless 1";break;
            case ".jpg":settings="-frames:v 1 -an -q:v 1 -pix_fmt yuvj444p -update 1";break;
            case ".srt":case ".vtt":settings="-map 0:s:0";break;
            case ".png":case ".tiff":case ".bmp":case ".tga":case ".ppm":settings="-frames:v 1 -an -update 1";break;
            default:throw new IOException("不支持的格式");
        }
        Atomic(path,tmp=>Run(Input(file)+settings+" "+Q(tmp),ct));
    }
}
// Text routes preserve paragraphs, without executing Office macros or fetching external HTML.
static class Documents {
    public static bool Supports(string ext){return ext==".txt"||ext==".html"||ext==".docx"||ext==".pdf";}
    static string Read(string file,CancellationToken ct){
        string ext=Path.GetExtension(file).ToLowerInvariant();
        if(ext==".docx"||ext==".odt"){
            using(var zip=new ZipArchive(File.OpenRead(file),ZipArchiveMode.Read)){
                var entry=zip.GetEntry(ext==".docx"?"word/document.xml":"content.xml");
                if(entry==null||entry.Length>64*1024*1024)throw new IOException("文档内容无效或过大");
                var text=new StringBuilder();
                using(var stream=entry.Open())
                using(var xml=XmlReader.Create(stream,new XmlReaderSettings{XmlResolver=null,DtdProcessing=DtdProcessing.Prohibit,MaxCharactersInDocument=67108864})){
                    while(xml.Read()){
                        ct.ThrowIfCancellationRequested();
                        if(xml.NodeType==XmlNodeType.Text||xml.NodeType==XmlNodeType.CDATA)text.Append(xml.Value);
                        else if(xml.NodeType==XmlNodeType.EndElement&&(xml.LocalName=="p"||xml.LocalName=="h"))text.AppendLine();
                        else if(xml.NodeType==XmlNodeType.Element){
                            if(xml.LocalName=="tab")text.Append('\t');
                            if(xml.LocalName=="br"||xml.LocalName=="line-break")text.AppendLine();
                        }
                    }
                }
                return text.ToString().TrimEnd('\r','\n');
            }
        }
        if(!Regex.IsMatch(ext,@"^\.(txt|md|log|csv|tsv|srt|vtt|json|xml|yml|yaml|html?|ini)$"))throw new IOException("请选择文本、HTML、DOCX 或 ODT");
        if(new FileInfo(file).Length>33554432)throw new IOException("文本超过 32 MB");
        string value;
        try{value=File.ReadAllText(file,new UTF8Encoding(false,true));}
        catch(DecoderFallbackException){value=File.ReadAllText(file,Encoding.GetEncoding("GB18030"));}
        if(ext==".htm"||ext==".html"){
            value=Regex.Replace(value,@"(?is)<(script|style|head)\b[^>]*>.*?</\1\s*>","",RegexOptions.None,TimeSpan.FromSeconds(2));
            value=Regex.Replace(value,@"(?i)<(?:br\b[^>]*|/(?:p|div|h[1-6]|li|tr))>","\r\n",RegexOptions.None,TimeSpan.FromSeconds(2));
            value=System.Net.WebUtility.HtmlDecode(Regex.Replace(value,@"<[^>]*>","",RegexOptions.None,TimeSpan.FromSeconds(2)));
        }
        return value;
    }
    static void WriteDocx(string file,string text,CancellationToken ct){
        using(var zip=new ZipArchive(File.Create(file),ZipArchiveMode.Create)){
            Action<string,string> write=(name,s)=>{using(var stream=new StreamWriter(zip.CreateEntry(name).Open(),new UTF8Encoding(false)))stream.Write(s);};
            write("[Content_Types].xml","<Types xmlns='http://schemas.openxmlformats.org/package/2006/content-types'><Default Extension='rels' ContentType='application/vnd.openxmlformats-package.relationships+xml'/><Override PartName='/word/document.xml' ContentType='application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml'/></Types>");
            write("_rels/.rels","<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'><Relationship Id='rId1' Type='http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument' Target='word/document.xml'/></Relationships>");
            using(var output=zip.CreateEntry("word/document.xml").Open())
            using(var xml=XmlWriter.Create(output,new XmlWriterSettings{Encoding=new UTF8Encoding(false)}))
            using(var lines=new StringReader(text)){
                const string w="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
                xml.WriteStartElement("w","document",w);xml.WriteStartElement("w","body",w);
                string line;while((line=lines.ReadLine())!=null){
                    ct.ThrowIfCancellationRequested();xml.WriteStartElement("w","p",w);xml.WriteStartElement("w","r",w);xml.WriteStartElement("w","t",w);
                    xml.WriteAttributeString("xml","space",null,"preserve");xml.WriteString(line);
                    xml.WriteEndElement();xml.WriteEndElement();xml.WriteEndElement();
                }
                xml.WriteEndElement();xml.WriteEndElement();
            }
        }
    }
    // One image per PDF, stream the JPEG without holding a second copy in memory.
    static void Pdf(string file,string target,CancellationToken ct){
        var c=Engine.Probe(file,ct);if(!c.Photo)throw new IOException("PDF 输出请选择静态图片");
        string jpeg=target+".jpg";
        try{
            Engine.ConvertOne(file,jpeg,ct);
            using(var dst=File.Create(target))
            using(var src=File.OpenRead(jpeg)){
                var offsets=new List<long>();
                Action<string> print=s=>{var data=Encoding.ASCII.GetBytes(s);dst.Write(data,0,data.Length);};
                Action<string> obj=s=>{offsets.Add(dst.Position);print(offsets.Count+" 0 obj\n"+s+"\n");};
                double scale=Math.Min(.75,12000.0/Math.Max(c.W,c.H));
                string w=Engine.N(c.W*scale),h=Engine.N(c.H*scale);
                print("%PDF-1.4\n");
                obj("<< /Type /Catalog /Pages 2 0 R >>\nendobj");
                obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj");
                obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 "+w+" "+h+"] /Resources << /XObject << /Im 4 0 R >> >> /Contents 5 0 R >>\nendobj");
                obj("<< /Type /XObject /Subtype /Image /Width "+c.W+" /Height "+c.H+" /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length "+src.Length+" >>\nstream");
                src.CopyTo(dst);ct.ThrowIfCancellationRequested();print("\nendstream\nendobj\n");
                string ops="q "+w+" 0 0 "+h+" 0 0 cm /Im Do Q";
                obj("<< /Length "+ops.Length+" >>\nstream\n"+ops+"\nendstream\nendobj");
                long xref=dst.Position;print("xref\n0 6\n0000000000 65535 f \n");
                foreach(long pos in offsets)print(pos.ToString("D10",CultureInfo.InvariantCulture)+" 00000 n \n");
                print("trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n"+xref+"\n%%EOF\n");
            }
        }finally{File.Delete(jpeg);}
    }
    public static void ConvertFile(string file,string path,CancellationToken ct){
        Engine.Atomic(path,tmp=>{
            string ext=Path.GetExtension(path).ToLowerInvariant();
            if(ext==".pdf"){Pdf(file,tmp,ct);return;}
            string text=Read(file,ct);ct.ThrowIfCancellationRequested();
            if(ext==".docx"){WriteDocx(tmp,text,ct);return;}
            if(ext==".html")text="<!DOCTYPE html><html lang='zh'><meta charset='utf-8'><title>文档</title><pre style='white-space:pre-wrap'>"+System.Net.WebUtility.HtmlEncode(text)+"</pre></html>";
            File.WriteAllText(tmp,text,new UTF8Encoding(false));
        });
    }
}

// UI start
#if !TEST
sealed class Studio {
    const string Layout=@"
<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
 xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
 Title='格式转换器' Width='1300' Height='832' MinWidth='980' MinHeight='640'
 Background='#101115' Foreground='#F0F1F7' FontFamily='Microsoft YaHei UI' FontSize='13'
 WindowStartupLocation='CenterScreen' AllowDrop='True' UseLayoutRounding='True' TextOptions.TextFormattingMode='Display'>
 <Window.Resources>
  <Style TargetType='Button'>
   <Setter Property='Background' Value='#30323C'/><Setter Property='Foreground' Value='#F2F2F6'/>
   <Setter Property='Padding' Value='12,7'/><Setter Property='Margin' Value='3'/><Setter Property='Cursor' Value='Hand'/>
   <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
    <Border x:Name='base' Background='{TemplateBinding Background}' CornerRadius='6' Padding='{TemplateBinding Padding}'>
     <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
    </Border>
    <ControlTemplate.Triggers>
     <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='base' Property='Opacity' Value='0.82'/></Trigger>
     <Trigger Property='IsPressed' Value='True'><Setter TargetName='base' Property='Opacity' Value='0.58'/></Trigger>
     <Trigger Property='IsEnabled' Value='False'><Setter TargetName='base' Property='Opacity' Value='0.38'/></Trigger>
    </ControlTemplate.Triggers>
   </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='ComboBox'><Setter Property='Height' Value='29'/><Setter Property='Margin' Value='3'/>
   <Setter Property='VerticalContentAlignment' Value='Center'/><Setter Property='Padding' Value='6,2'/></Style>
  <Style TargetType='TextBox'><Setter Property='Background' Value='#111218'/><Setter Property='Foreground' Value='White'/>
   <Setter Property='BorderBrush' Value='#393B47'/><Setter Property='Padding' Value='6,5'/><Setter Property='Margin' Value='3'/></Style>
  <Style TargetType='CheckBox'><Setter Property='Foreground' Value='#D3D5DE'/><Setter Property='Margin' Value='6,7'/><Setter Property='VerticalContentAlignment' Value='Center'/></Style>
  <Style x:Key='head' TargetType='TextBlock'><Setter Property='FontSize' Value='14'/><Setter Property='FontWeight' Value='Bold'/><Setter Property='Margin' Value='5,11,4,9'/></Style>
  <Style x:Key='hint' TargetType='TextBlock'><Setter Property='Foreground' Value='#A8AABB'/><Setter Property='Margin' Value='5,7,4,5'/><Setter Property='TextTrimming' Value='CharacterEllipsis'/></Style>
  <Style TargetType='ListBoxItem'><Setter Property='Padding' Value='4,6'/><Setter Property='Margin' Value='0,2'/><Setter Property='Foreground' Value='#E3E6F1'/>
   <Setter Property='HorizontalContentAlignment' Value='Stretch'/><Setter Property='Template'><Setter.Value>
    <ControlTemplate TargetType='ListBoxItem'><Border x:Name='item' CornerRadius='5' Background='#242630' Padding='{TemplateBinding Padding}'><ContentPresenter/></Border>
    <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='item' Property='Background' Value='#333646'/></Trigger>
    <Trigger Property='IsSelected' Value='True'><Setter TargetName='item' Property='Background' Value='#454266'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
 </Window.Resources>
 <Grid Margin='10,0,10,4'>
  <Grid.RowDefinitions><RowDefinition Height='58'/><RowDefinition/><RowDefinition Height='159'/><RowDefinition Height='30'/></Grid.RowDefinitions>
  <DockPanel>
   <Button x:Name='help' FontSize='18' FontWeight='Bold' Background='Transparent' Padding='4' Margin='0,5,23,5'>格式转换器</Button>
   <Button x:Name='export' DockPanel.Dock='Right' Foreground='#14182B' Background='#88E1CC' FontWeight='Bold' Padding='33,8' Margin='8,10,0,10'>导出</Button>
   <Button x:Name='save' DockPanel.Dock='Right' FontWeight='Bold' Background='#594DB5' Padding='20,8' Margin='3,10'>保存剪辑</Button>
   <StackPanel Orientation='Horizontal' VerticalAlignment='Center'>
    <Button x:Name='open'>打开项目</Button><Button x:Name='fresh'>新建</Button>
    <Button x:Name='batch' Margin='16,3,3,3'>批量转换</Button>
   </StackPanel>
  </DockPanel>
  <Grid Grid.Row='1'>
   <Grid.ColumnDefinitions><ColumnDefinition Width='216'/><ColumnDefinition/><ColumnDefinition Width='254'/></Grid.ColumnDefinitions>
   <Border x:Name='leftPanel' CornerRadius='10' Background='#1D1F26' Padding='10'>
    <DockPanel>
     <TextBlock DockPanel.Dock='Top' x:Name='libTitle' Style='{StaticResource head}'>素材</TextBlock>
     <Button x:Name='import' DockPanel.Dock='Top' Background='#3B385F' Foreground='#DAD4FF' Padding='8,10'>＋  导入素材</Button>
     <Button x:Name='append' DockPanel.Dock='Bottom' Margin='3,9,3,3'>添加到时间轴</Button>
     <ListBox x:Name='library' SelectionMode='Extended' Margin='2,8,1,0' Background='Transparent' BorderThickness='0'
       ScrollViewer.HorizontalScrollBarVisibility='Disabled' VirtualizingStackPanel.IsVirtualizing='True' VirtualizingStackPanel.VirtualizationMode='Recycling'/>
    </DockPanel>
   </Border>
   <Border Grid.Column='1' CornerRadius='10' Background='#191B21' Margin='8,0' Padding='7'>
    <Grid>
     <Grid.RowDefinitions><RowDefinition/><RowDefinition Height='47'/></Grid.RowDefinitions>
     <Grid Background='#0A0B0F' ClipToBounds='True'>
      <Canvas x:Name='stage' Background='Transparent' ClipToBounds='True'>
       <Canvas x:Name='media' IsHitTestVisible='False'>
        <MediaElement x:Name='player' Stretch='Fill' ScrubbingEnabled='True' LoadedBehavior='Manual' UnloadedBehavior='Close'/>
        <Image x:Name='still' Stretch='Uniform'/>
       </Canvas>
       <Rectangle x:Name='transitionOverlay' IsHitTestVisible='False' Opacity='0'/>
       <Canvas x:Name='composite' ClipToBounds='True'/>
       <Canvas x:Name='guides' IsHitTestVisible='False'/>
      </Canvas>
      <StackPanel x:Name='empty' VerticalAlignment='Center' HorizontalAlignment='Center' IsHitTestVisible='False'>
       <TextBlock Text='＋' FontSize='48' HorizontalAlignment='Center' Foreground='#B3ACFF'/>
       <TextBlock FontSize='16' Margin='0,10' HorizontalAlignment='Center'>拖入视频、GIF 或图片</TextBlock>
       <TextBlock Foreground='#83869A' HorizontalAlignment='Center'>也可以按 Ctrl + I 导入</TextBlock>
      </StackPanel>
     </Grid>
     <DockPanel Grid.Row='1' LastChildFill='True' Margin='4,6,4,0'>
      <Button x:Name='expand' DockPanel.Dock='Right' ToolTip='切换大预览  F11'>大预览</Button>
      <Button x:Name='prev' ToolTip='上一帧  ←'>Ⅰ◀</Button>
      <Button x:Name='play' Background='#BDB6FF' Foreground='#1B1931' FontWeight='Bold' Width='56' ToolTip='播放 / 暂停  空格'>播放</Button>
      <Button x:Name='next' ToolTip='下一帧  →'>▶Ⅰ</Button>
      <TextBlock x:Name='clock' FontSize='13' FontFamily='Consolas' VerticalAlignment='Center' HorizontalAlignment='Center'>00:00.00 / 00:00.00</TextBlock>
     </DockPanel>
    </Grid>
   </Border>
   <Border Grid.Column='2' x:Name='rightPanel' CornerRadius='10' Background='#1D1F26' Padding='9,3'>
    <ScrollViewer VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled'>
     <StackPanel>
      <TextBlock x:Name='clipTitle' Style='{StaticResource head}' TextTrimming='CharacterEllipsis'>当前片段</TextBlock>
      <TextBlock x:Name='meta' Foreground='#ACADC0' Margin='5,0,2,6' TextTrimming='CharacterEllipsis'/>
      <DockPanel><TextBlock Style='{StaticResource hint}'>变速</TextBlock><CheckBox x:Name='all' DockPanel.Dock='Right'>全片</CheckBox><ComboBox x:Name='rate'/></DockPanel>
      <DockPanel><TextBlock x:Name='volText' Style='{StaticResource hint}' Width='94'>音量 100%</TextBlock>
       <Slider x:Name='volume' Minimum='0' Maximum='200' TickFrequency='5' IsSnapToTickEnabled='True' VerticalAlignment='Center'/></DockPanel>
      <UniformGrid Columns='3'><Button x:Name='reverse'>倒放</Button><Button x:Name='rotate'>旋转</Button><Button x:Name='mirror'>镜像</Button></UniformGrid>
      <UniformGrid Columns='2'><Button x:Name='crop'>自由裁剪</Button><Button x:Name='uncrop'>复位画面</Button></UniformGrid>
      <DockPanel><Button DockPanel.Dock='Right' x:Name='trim' Padding='10,6'>截取</Button>
       <UniformGrid Columns='2'><TextBox x:Name='start' ToolTip='起点（原片秒数）'/><TextBox x:Name='length' ToolTip='时长（变速后秒数）'/></UniformGrid></DockPanel>
      <Separator Margin='5,9,5,0' Background='#363947'/>
      <TextBlock Style='{StaticResource head}'>调色（全片）</TextBlock>
      <DockPanel><TextBlock x:Name='tempText' Style='{StaticResource hint}' Width='94'>色温 0</TextBlock><Slider x:Name='temp' Minimum='-100' Maximum='100' TickFrequency='1' IsSnapToTickEnabled='True' VerticalAlignment='Center'/></DockPanel>
      <DockPanel><TextBlock x:Name='sharpText' Style='{StaticResource hint}' Width='94'>锐度 0</TextBlock><Slider x:Name='sharp' Minimum='0' Maximum='100' TickFrequency='1' IsSnapToTickEnabled='True' VerticalAlignment='Center'/></DockPanel>
      <UniformGrid Columns='3'><Button x:Name='captions' Padding='3,6'>字幕</Button><Button x:Name='pip' Padding='3,6'>重叠</Button><Button x:Name='poster' Padding='3,6'>封面</Button></UniformGrid>
      <Separator Margin='5,9,5,0' Background='#363947'/>
      <TextBlock Style='{StaticResource head}'>背景音乐</TextBlock>
      <DockPanel><Button x:Name='noMusic' DockPanel.Dock='Right' Padding='10,5'>移除</Button><Button x:Name='music' Padding='6,5'><TextBlock x:Name='musicTitle' MaxWidth='125' TextTrimming='CharacterEllipsis'>选择/导入音乐</TextBlock></Button></DockPanel>
      <DockPanel><TextBlock x:Name='gainText' Width='90' Style='{StaticResource hint}'>音量 35%</TextBlock>
       <Slider x:Name='gain' Maximum='100' VerticalAlignment='Center' TickFrequency='1' IsSnapToTickEnabled='True'/></DockPanel>
      <Separator Margin='5,8,5,0' Background='#363947'/>
      <TextBlock Style='{StaticResource head}'>导出设置</TextBlock>
      <DockPanel><TextBlock Style='{StaticResource hint}'>格式</TextBlock><ComboBox x:Name='format'/></DockPanel>
      <UniformGrid Columns='2'><ComboBox x:Name='size' ToolTip='按首段比例设置短边'/><ComboBox x:Name='fps'/></UniformGrid>
      <ComboBox x:Name='quality'/>
      <StackPanel x:Name='loops'><DockPanel><TextBlock Style='{StaticResource hint}'>内容重复</TextBlock><ComboBox x:Name='times' IsEditable='True'/></DockPanel>
       <CheckBox x:Name='forever' IsChecked='True' Visibility='Collapsed'>循环播放</CheckBox></StackPanel>
     </StackPanel>
    </ScrollViewer>
   </Border>
  </Grid>
  <Border Grid.Row='2' Margin='0,8,0,0' Background='#1D1F26' CornerRadius='10' Padding='9,5'>
   <Grid>
    <Grid.RowDefinitions><RowDefinition Height='42'/><RowDefinition/></Grid.RowDefinitions>
    <DockPanel>
     <Slider x:Name='zoom' DockPanel.Dock='Right' Minimum='1' Maximum='128' Width='105' Margin='10,0' VerticalAlignment='Center' ToolTip='时间轴缩放'/>
     <TextBlock DockPanel.Dock='Right' Style='{StaticResource hint}'>缩放</TextBlock>
     <Button x:Name='add' DockPanel.Dock='Right' ToolTip='添加素材' Padding='13,3' FontSize='19' Background='#443E76'>＋</Button>
     <StackPanel Orientation='Horizontal'>
      <Button x:Name='split' Foreground='#DDD9FF' Background='#45406B' FontWeight='Bold' ToolTip='在光标处切分  S'>分割</Button>
      <Button x:Name='undo' ToolTip='Ctrl + Z'>撤销</Button><Button x:Name='delete' ToolTip='Delete'>删除</Button><Button x:Name='redo' ToolTip='Ctrl + Y'>重做</Button>
      <Button x:Name='copy' ToolTip='Ctrl + D'>复制</Button>
      <Button x:Name='frame' ToolTip='保存原分辨率 PNG'>存帧</Button>
     </StackPanel>
    </DockPanel>
    <ScrollViewer x:Name='scroll' Grid.Row='1' HorizontalScrollBarVisibility='Auto' VerticalScrollBarVisibility='Disabled' Margin='4,1,4,0'>
     <Canvas x:Name='track' Height='78' Background='#16181E' ClipToBounds='True' Cursor='Hand'/>
    </ScrollViewer>
   </Grid>
  </Border>
  <DockPanel Grid.Row='3' Margin='5,4,5,0'>
   <Button x:Name='cancel' DockPanel.Dock='Right' Visibility='Collapsed' Padding='12,0' Margin='3,1'>取消</Button>
   <ProgressBar x:Name='progress' DockPanel.Dock='Right' Width='155' Visibility='Collapsed' Height='6' BorderThickness='0' Maximum='1' Foreground='#88E1CC'/>
   <TextBlock x:Name='status' TextTrimming='CharacterEllipsis' Foreground='#B8BACC' VerticalAlignment='Center' FontSize='12'>就绪</TextBlock>
  </DockPanel>
 </Grid>
</Window>";
    readonly Window win=(Window)XamlReader.Parse(Layout);
    T Get<T>(string name) where T:class{return (T)win.FindName(name);}
    Button B(string n){return Get<Button>(n);}
    TextBlock T(string n){return Get<TextBlock>(n);}
    ComboBox C(string n){return Get<ComboBox>(n);}
    Slider S(string n){return Get<Slider>(n);}
    CheckBox Check(string n){return Get<CheckBox>(n);}
    void Bind(string n,Action f){B(n).Click+=(o,e)=>Guard(f);}
    void Guard(Action f){try{f();}catch(Exception e){Error(e);}}
    void Error(Exception e){MessageBox.Show(win,e.GetBaseException().Message,"格式转换器",MessageBoxButton.OK,MessageBoxImage.Warning);}
    static SolidColorBrush ColorOf(string hex){var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));b.Freeze();return b;}
    static double Limit(double x,double a,double b){return Math.Max(a,Math.Min(b,x));}
    static string Time(double t){int s=(int)(Math.Max(0,t)*100+.0001);return (s/6000).ToString("00")+":"+((s/100)%60).ToString("00")+"."+(s%100).ToString("00");}
    static string Short(double n){return n.ToString("0.###",Engine.Inv);}
    static bool Same(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
    static readonly double[] Rates={.25,.5,.75,.9,1,1.1,1.25,1.5,1.75,2,2.5,3,4,6,8};
    readonly DispatcherTimer ticker=new DispatcherTimer(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(16)};
    readonly DispatcherTimer seekTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(48)};
    readonly Stopwatch watch=new Stopwatch();
    readonly MediaPlayer bg=new MediaPlayer();
    readonly HashSet<string> failed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly List<Clip> library=new List<Clip>();
    readonly List<State> undo=new List<State>(),redo=new List<State>();
    sealed class State{public Project data;public int index;public double at;}
    Project project=new Project();
    int current=-1;
    double position,playStart;
    double[] starts={0},pixels={0};
    bool playing,updating,dirty,cropping,expanded,closing,allowClose;
    string source,bgm,projectPath;
    MediaElement player;
    Image still;
    Canvas track,stage,media,guides;
    ScrollViewer scroll;
    ListBox items;
    CancellationTokenSource job,frameJob;
    Clip Active {get{return current<0||current>=project.Clips.Count?null:project.Clips[current];}}
    double Total {get{return starts[starts.Length-1];}}
    double Global {get{return current<0?0:starts[current]+position;}}
    bool Native {get{return Active!=null&&!Active.Photo&&!Active.Gif&&!Active.Reverse&&!failed.Contains(Active.FileName);}}
    [STAThread] public static int Main(string[] args){
        try{
            var app=new Application();var ui=new Studio();
            if(args.Contains("--check")){
                ui.win.ApplyTemplate();ui.win.Measure(new Size(1280,800));ui.win.Arrange(new Rect(0,0,1280,800));
                ui.C("format").SelectedIndex=1;ui.C("format").SelectedIndex=0;
                Engine.Smoke();return 0;
            }
            ui.win.Loaded+=(s,e)=>{if(args.Length>0)ui.Accept(args);};
            return app.Run(ui.win);
        }catch(Exception e){if(!args.Contains("--check"))MessageBox.Show(e.ToString(),"格式转换器");else File.WriteAllText("check-error.txt",e.ToString());return 1;}
    }
    void Choices(string name,string list,int chosen=0){var box=C(name);box.ItemsSource=list.Split('|');box.SelectedIndex=chosen;}
    Studio(){
        win.Width=Math.Min(win.Width,SystemParameters.WorkArea.Width);
        win.Height=Math.Min(win.Height,SystemParameters.WorkArea.Height);
        if(win.Height<720||win.Width<1080)win.WindowState=WindowState.Maximized;
        player=Get<MediaElement>("player");still=Get<Image>("still");
        stage=Get<Canvas>("stage");media=Get<Canvas>("media");guides=Get<Canvas>("guides");track=Get<Canvas>("track");
        scroll=Get<ScrollViewer>("scroll");items=Get<ListBox>("library");
        Choices("format","MP4  视频|GIF  动图");
        Choices("quality","H.264  ·  高画质|H.264  ·  精细|H.264  ·  快速|H.265  ·  高压缩|H.264  ·  硬件优先");
        Choices("size","原始尺寸|720p|1080p|1440p|2160p");
        Choices("fps","自动帧率|24 FPS|30 FPS|50 FPS|60 FPS");
        Choices("times","1|2");C("times").Text="1";C("times").ToolTip="输入自定义次数 1–100";
        C("rate").ItemsSource=Rates.Select(x=>Short(x)+" ×").ToArray();
        C("format").SelectionChanged+=(s,e)=>{bool gif=C("format").SelectedIndex==1;
            C("quality").Visibility=gif?Visibility.Collapsed:Visibility.Visible;Check("forever").Visibility=gif?Visibility.Visible:Visibility.Collapsed;};
        C("rate").SelectionChanged+=(s,e)=>{if(!updating&&Active!=null&&C("rate").SelectedIndex>=0){
            double next=Rates[C("rate").SelectedIndex],at=position*Active.Rate/next;Remember();
            if(Check("all").IsChecked==true)foreach(var c in project.Clips)c.Rate=next;else Active.Rate=next;
            Refresh(current,at);
        }};
        foreach(string n in new[]{"size","fps","quality","format","times"})C(n).SelectionChanged+=(s,e)=>{if(!updating)dirty=true;};
        Check("forever").Click+=(s,e)=>dirty=true;
        Bind("help",()=>MessageBox.Show(win,"拖入素材或按 Ctrl + I 导入。双击素材可再次添加。选中时间轴后拖动定位，长按拖动或按住 Shift 拖动排序。\n\n空格播放，方向键逐帧，S 分割，Delete 删除，Ctrl + D 复制，Ctrl + Z / Y 撤销和重做。F11 切换大预览。\n\n时间轴可用双指或 Ctrl + 滚轮缩放。点 ＋ 添加封面、字幕或画中画。字幕和重叠按成片时间定位，可用鼠标拖动、滚轮调大小。音量为 0 时关闭该片段原声。\n\n自由裁剪时拖四边或四角，拖中央移动，滚轮缩放。截取框依次填写原片起点和变速后时长，单位秒。\n\n项目保存编辑参数和本地路径。混剪按第一段确定画布。GIF 仅改循环时保留原始尺寸和自动帧率。\n\n批量转换可单独选择要转换的文件。","使用说明"));
        Bind("fresh",()=>{if(Confirm()){Reset(new Project(),null);}});
        Bind("open",Open);Bind("save",()=>Save());Bind("import",Import);Bind("add",AddMenu);
        Bind("append",AppendSelected);Bind("batch",Batch);Bind("cancel",()=>job?.Cancel());
        Bind("play",Toggle);Bind("prev",()=>Step(-1));Bind("next",()=>Step(1));
        Bind("undo",()=>Restore(undo,redo));Bind("redo",()=>Restore(redo,undo));
        Bind("split",Split);
        Bind("copy",Copy);Bind("delete",Delete);Bind("trim",Trim);Bind("frame",Snapshot);Bind("export",Export);
        Bind("reverse",()=>Edit(c=>c.Reverse=!c.Reverse));
        Bind("rotate",()=>Edit(c=>c.Rotation=(c.Rotation+90)%360));Bind("mirror",()=>Edit(c=>c.Mirror=!c.Mirror));
        Bind("uncrop",()=>Edit(c=>{c.Left=c.Top=0;c.Right=c.Bottom=1;c.Rotation=0;c.Mirror=false;}));
        Bind("crop",()=>{Pause();cropping=!cropping;LayoutImage();});
        Bind("expand",Expand);
        Bind("music",ChooseMusic);
        Bind("captions",Subtitles);Bind("pip",PipMenu);Bind("poster",Poster);InitLayers();
        Bind("noMusic",()=>{if(!string.IsNullOrEmpty(project.Music)){Remember();project.Music="";bg.Close();bgm=null;Inspector();}});
        foreach(string name in new[]{"volume","gain","sharp","temp"}){
            var v=S(name);
            v.PreviewMouseLeftButtonDown+=(s,e)=>{if(Active!=null)Remember();};
            v.ValueChanged+=(s,e)=>{
                if(updating)return;
                if(name=="volume"&&Active!=null){
                    Active.Volume=v.Value/100;player.Volume=Math.Min(1,Active.Volume);T("volText").Text="音量 "+v.Value+"%";
                }else if(name=="gain"){project.Gain=v.Value/100;bg.Volume=project.Gain;T("gainText").Text="音量 "+v.Value+"%";}
                else if(name=="temp"&&Active!=null){project.Temperature=(int)v.Value;T("tempText").Text="色温 "+project.Temperature;seekTimer.Stop();seekTimer.Start();}
                else if(name=="sharp"&&Active!=null){project.Sharpness=(int)v.Value;T("sharpText").Text="锐度 "+project.Sharpness;seekTimer.Stop();seekTimer.Start();}
                dirty=true;
            };
            v.PreviewMouseLeftButtonUp+=(s,e)=>{Inspector();Draw();};
        }
        items.MouseDoubleClick+=(s,e)=>AppendSelected();
        win.PreviewKeyDown+=KeyDown;
        win.DragOver+=(s,e)=>{e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;};
        win.Drop+=(s,e)=>{var paths=e.Data.GetData(DataFormats.FileDrop) as string[];if(paths!=null)Accept(paths);};
        win.Closing+=(s,e)=>{
            if(allowClose)return;
            if(!Confirm()){e.Cancel=true;return;}closing=true;Pause();job?.Cancel();StopFrames();ClearPip();player.Close();bg.Close();
            if(job!=null){e.Cancel=true;win.IsEnabled=false;}
        };
        player.MediaOpened+=(s,e)=>{if(!closing&&Native&&Same(Active.FileName,source)){SetNative(true);if(playing)player.Play();}};
        player.MediaFailed+=(s,e)=>{
            if(closing||!Native||!Same(source,Active.FileName))return;
            failed.Add(source);source=null;player.Close();playStart=position;watch.Restart();
            T("status").Text="使用兼容预览，导出时保留原声";Preview(true);
        };
        player.MediaEnded+=(s,e)=>{if(playing&&Native&&player.Position.TotalSeconds>=Active.Start+Active.Length-.08)Advance();};
        bg.MediaEnded+=(s,e)=>{if(playing){bg.Position=TimeSpan.Zero;bg.Play();}};
        bg.MediaOpened+=(s,e)=>SyncMusic();bg.MediaFailed+=(s,e)=>T("status").Text="无法预览这段配乐";
        ticker.Tick+=(s,e)=>Tick();seekTimer.Tick+=(s,e)=>{seekTimer.Stop();Preview(true);};
        stage.SizeChanged+=(s,e)=>LayoutImage();
        scroll.SizeChanged+=(s,e)=>Draw();S("zoom").ValueChanged+=(s,e)=>Draw();
        bool wasMinimized=false;
        win.StateChanged+=(s,e)=>{
            if(win.WindowState==WindowState.Minimized){wasMinimized=true;Pause();seekTimer.Stop();}
            else if(wasMinimized){
                wasMinimized=false;
                if(Active==null||playing||closing)return;
                if(Native){
                    StopFrames();LayoutImage();var c=Active.Clone();c.Sharpness=project.Sharpness;
                    Pump(c,position,false);
                }else Preview(true);
            }
        };
        TrackEvents();CropEvents();Refresh(-1,0);
    }

    static StackPanel Form(){return new StackPanel{Margin=new Thickness(18,12,18,14)};}
    static TextBox Field(Panel panel,string label,string value,bool lines=false){
        panel.Children.Add(new TextBlock{Text=label,Margin=new Thickness(0,6,0,2)});
        var box=new TextBox{Text=value,Padding=new Thickness(6),AcceptsReturn=lines,TextWrapping=TextWrapping.Wrap,
            MinHeight=lines?64:30,MaxHeight=120,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        panel.Children.Add(box);return box;
    }
    static ComboBox Choice(Panel panel,string label,string[] values,int selected){
        panel.Children.Add(new TextBlock{Text=label,Margin=new Thickness(0,6,0,2)});
        var c=new ComboBox{ItemsSource=values,SelectedIndex=selected,Padding=new Thickness(6)};
        panel.Children.Add(c);return c;
    }
    static Slider Range(Panel panel,string label,double value,int min,int max){
        var t=new TextBlock{Margin=new Thickness(0,5,0,1)};
        var bar=new Slider{Minimum=min,Maximum=max,Value=value,TickFrequency=1,IsSnapToTickEnabled=true};
        Action update=()=>t.Text=label+"   "+Math.Round(bar.Value)+"%";
        bar.ValueChanged+=(s,e)=>update();update();panel.Children.Add(t);panel.Children.Add(bar);return bar;
    }
    Window Dialog(string title,StackPanel form,Action save,Action remove=null){
        var w=new Window{Title=title,Owner=win,Width=430,MaxHeight=Math.Max(340,SystemParameters.WorkArea.Height-60),
            SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Brushes.WhiteSmoke,
            Content=new ScrollViewer{Content=form,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};
        var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};
        Action<string,Action> button=(name,action)=>{
            var b=new Button{Content=name,MinWidth=78,Padding=new Thickness(12,6,12,6),Margin=new Thickness(4,0,0,0)};
            b.Click+=(s,e)=>{try{if(action!=null)action();w.DialogResult=action!=null;}catch(Exception err){MessageBox.Show(w,err.GetBaseException().Message);}};
            row.Children.Add(b);
        };
        if(remove!=null)button("删除",remove);
        button("取消",null);button("确认",save);form.Children.Add(row);return w;
    }
    static double Number(TextBox field){
        double d;if(!double.TryParse(field.Text,NumberStyles.Float,Engine.Inv,out d)||double.IsNaN(d)||double.IsInfinity(d))throw new IOException("请填写有效秒数");
        return d;
    }
    void MenuAction(ContextMenu menu,string name,Action click){
        var item=new MenuItem{Header=name};item.Click+=(s,e)=>Guard(click);menu.Items.Add(item);
    }
    async void ChooseMusic(){
        if(job!=null)return;Pause();
        var d=new OpenFileDialog{Title="选择/导入音乐",Filter="音频或视频|*.mp3;*.m4a;*.aac;*.flac;*.wav;*.ogg;*.opus;*.wma;*.mp4;*.mov;*.mkv;*.avi;*.webm;*.m4v;*.wmv;*.ts|所有文件|*.*"};
        if(d.ShowDialog(win)!=true)return;
        string selected=d.FileName;
        await Work("正在检查音轨",(ct,pr)=>{if(!Engine.HasAudio(selected,ct))throw new IOException("所选文件没有可用音轨");},
            ()=>{Remember();project.Music=selected;bg.Close();bgm=null;Inspector();T("status").Text="已导入音轨  ·  "+Path.GetFileName(selected);});
    }
    void Subtitles(){
        if(Active==null||job!=null)return;Pause();var menu=new ContextMenu();
        MenuAction(menu,"＋ 添加字幕",()=>EditText(null));
        var active=project.Titles.FirstOrDefault(t=>t.Start<=Global&&t.End>Global);
        if(active!=null)MenuAction(menu,"编辑当前字幕",()=>EditText(active));
        MenuAction(menu,"自动识别视频原声",Recognize);
        MenuAction(menu,"导入 SRT / VTT",()=>Guard(()=>{
            var d=new OpenFileDialog{Filter="字幕|*.srt;*.vtt|所有文件|*.*"};
            if(d.ShowDialog(win)!=true)return;
            if(new FileInfo(d.FileName).Length>4194304)throw new IOException("字幕文件过大");
            OfferTitles(Caption.Parse(File.ReadAllText(d.FileName),Total));
        }));
        if(project.Titles.Count>0){
            MenuAction(menu,"全部字幕（"+project.Titles.Count+"）",()=>{
                var f=Form();var box=new ListBox{Height=320,Width=360,ItemsSource=project.Titles.Select(t=>Time(t.Start)+"    "+t.Text.Replace("\n"," ")).ToArray(),SelectedIndex=0};
                f.Children.Add(box);Caption selected=null;
                var dialog=Dialog("选择要编辑的字幕",f,()=>selected=project.Titles[box.SelectedIndex]);
                box.MouseDoubleClick+=(s,e)=>{if(box.SelectedIndex>=0){selected=project.Titles[box.SelectedIndex];dialog.DialogResult=true;}};
                if(dialog.ShowDialog()==true){Seek(selected.Start);EditText(selected);}
            });
            MenuAction(menu,"清空字幕",()=>{
                if(MessageBox.Show(win,"清空全部字幕？","字幕",MessageBoxButton.YesNo)==MessageBoxResult.Yes){
                    Remember();project.Titles.Clear();Draw();
                }
            });
        }
        menu.IsOpen=true;
    }
    void OfferTitles(List<Caption> incoming){
        if(incoming.Count==0)throw new IOException("未能识别出字幕，请检查识别语言或导入 SRT / VTT");
        string label="共 "+incoming.Count+" 条。第一条  "+incoming[0].Text;
        var answer=project.Titles.Count>0?MessageBox.Show(win,label+"\n\n替换原字幕？选择“否”可追加。","字幕",MessageBoxButton.YesNoCancel):
            MessageBox.Show(win,label+"\n\n添加到成片时间轴？","字幕",MessageBoxButton.OKCancel);
        if(answer==MessageBoxResult.Cancel)return;
        Remember();if(answer==MessageBoxResult.Yes)project.Titles.Clear();
        project.Titles.AddRange(incoming);project.Titles.Sort((a,b)=>a.Start.CompareTo(b.Start));
        Draw();Seek(incoming[0].Start);
    }
    void EditText(Caption old){
        Pause();var pane=Form();double at=Global>=Total-.01?0:Global;
        var c=old?.Clone()??new Caption{Start=at,End=Math.Min(Total,at+3)};
        var words=Field(pane,"字幕内容",c.Text,true);
        var from=Field(pane,"开始时间（秒）",Short(c.Start));var to=Field(pane,"结束时间（秒）",Short(Math.Min(c.End,Total)));
        var face=Choice(pane,"系统字体",new[]{"微软雅黑","宋体","Consolas"},c.Face);
        var color=Choice(pane,"文字颜色",new[]{"白色","黄色","天蓝","浅绿","粉色","黑色"},c.Color);
        var size=Range(pane,"字号",c.Scale/.00066,35,333);
        var x=Range(pane,"水平位置",c.X*100,0,100);var y=Range(pane,"垂直位置",c.Y*100,0,100);
        var checks=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,10,0,0)};pane.Children.Add(checks);
        var bold=new CheckBox{Content="加粗   ",IsChecked=c.Bold};var box=new CheckBox{Content="底色   ",IsChecked=c.Box};
        var all=new CheckBox{Content="样式应用到全部字幕"};checks.Children.Add(bold);checks.Children.Add(box);checks.Children.Add(all);
        Dialog("字幕 · 确认后可拖动位置，滚轮缩放",pane,()=>{
            c.Text=words.Text.Trim();c.Start=Number(from);c.End=Number(to);c.Face=face.SelectedIndex;c.Color=color.SelectedIndex;
            c.X=x.Value/100;c.Y=y.Value/100;c.Scale=size.Value*.00066;c.Bold=bold.IsChecked==true;c.Box=box.IsChecked==true;
            c.Validate();if(c.End>Total+.0006)throw new IOException("字幕结束时间超出成片时长");
            Remember();if(old!=null)project.Titles.Remove(old);
            if(all.IsChecked==true)foreach(var t in project.Titles){
                t.X=c.X;t.Y=c.Y;t.Scale=c.Scale;t.Face=c.Face;t.Color=c.Color;t.Bold=c.Bold;t.Box=c.Box;
            }
            project.Titles.Add(c);project.Titles.Sort((a,b)=>a.Start.CompareTo(b.Start));Draw();Seek(c.Start);
        },old==null?null:(Action)(()=>{Remember();project.Titles.Remove(old);Draw();})).ShowDialog();
    }
    async void Recognize(){
        if(Active==null||job!=null)return;
        try{
            var installed=System.Speech.Recognition.SpeechRecognitionEngine.InstalledRecognizers();
            if(installed.Count==0)throw new IOException("系统没有离线听写引擎，请安装 Windows 语音识别语言包，或导入 SRT / VTT");
            var pane=Form();
            var lang=Choice(pane,"本机离线听写引擎",installed.Select(x=>x.Description+" · "+x.Culture.Name).ToArray(),
                Math.Max(0,installed.ToList().FindIndex(x=>x.Culture.Name.StartsWith("zh"))));
            var scope=Choice(pane,"识别范围",new[]{"全片原声","当前片段原声"},0);
            pane.Children.Add(new TextBlock{Text="跳过倒放、图片、配乐和画中画。结果按成片时间定位，可逐条校对。",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,4)});
            if(Dialog("自动字幕",pane,()=>{}).ShowDialog()!=true)return;
            var info=installed[lang.SelectedIndex];bool one=scope.SelectedIndex==1;int active=current;
            var clips=project.Clone().Clips;var offsets=(double[])starts.Clone();var found=new List<Caption>();
            await Work("正在识别原声",(ct,pr)=>{
                string temp=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".wav");
                try{
                    for(int i=0;i<clips.Count;i++){
                        var c=clips[i];if((one&&i!=active)||c.Reverse||!c.Audio)continue;
                        for(double t=0;t<c.Length;t+=90){
                            ct.ThrowIfCancellationRequested();double span=Math.Min(90,c.Length-t);
                            Engine.Run("-ss "+Engine.N(c.Start+t)+" "+Engine.Input(c.FileName)+"-t "+Engine.N(span)+" -map 0:a:0 -ac 1 -ar 16000 -c:a pcm_s16le "+Engine.Q(temp),ct);
                            using(var r=new System.Speech.Recognition.SpeechRecognitionEngine(info))
                            using(var done=new ManualResetEventSlim()){
                                Exception failure=null;
                                r.LoadGrammar(new System.Speech.Recognition.DictationGrammar());
                                r.SetInputToWaveFile(temp);
                                r.SpeechRecognized+=(s,e)=>{
                                    var audio=e.Result.Audio;if(audio==null||string.IsNullOrWhiteSpace(e.Result.Text))return;
                                    double a=t+audio.AudioPosition.TotalSeconds,b=Math.Min(c.Length,a+audio.Duration.TotalSeconds);
                                    if(a<b)found.Add(new Caption{Text=e.Result.Text,Start=offsets[i]+a/c.Rate,End=offsets[i]+b/c.Rate});
                                };
                                r.RecognizeCompleted+=(s,e)=>{failure=e.Error;try{done.Set();}catch(ObjectDisposedException){}};
                                r.RecognizeAsync(System.Speech.Recognition.RecognizeMode.Multiple);
                                try{if(!done.Wait(TimeSpan.FromSeconds(210),ct))throw new IOException("语音识别超时");}
                                finally{if(!done.IsSet){r.RecognizeAsyncCancel();done.Wait(2000);}}
                                if(failure!=null)throw failure;
                            }
                            pr(one?(t+span)/c.Length:(i+(t+span)/c.Length)/clips.Count);
                        }
                    }
                }finally{File.Delete(temp);}
            },()=>OfferTitles(found));
        }catch(Exception err){Error(err);}
    }
    void PipMenu(){
        if(job!=null||Active==null)return;Pause();var m=new ContextMenu();
        var sources=new MenuItem{Header="从已导入素材选择"};
        foreach(var c in library){var source=c;var entry=new MenuItem{Header=Path.GetFileName(c.FileName),ToolTip=c.FileName};
            entry.Click+=(s,e)=>AddPip(source);sources.Items.Add(entry);}
        m.Items.Add(sources);
        MenuAction(m,"从电脑选择",PickPip);
        if(project.Pip!=null){
            MenuAction(m,"编辑画中画",()=>EditPip(project.Pip.Clone()));
            MenuAction(m,"移除画中画",()=>{Remember();project.Pip=null;Display();});
        }
        m.IsOpen=true;
    }
    async void PickPip(){
        var d=new OpenFileDialog{Filter="视频或图片|*.mp4;*.mov;*.mkv;*.webm;*.avi;*.gif;*.jpg;*.jpeg;*.png;*.webp;*.bmp;*.heic|所有文件|*.*"};
        if(d.ShowDialog(win)!=true)return;Clip c=null;
        await Work("读取画中画",(ct,pr)=>c=Engine.Probe(d.FileName,ct),()=>{LibraryAdd(c);AddPip(c);});
    }
    void AddPip(Clip c){
        double at=Global>=Total-.01?0:Global;
        EditPip(new Inset{Source=c.Clone(),Start=at,End=Math.Min(Total,at+c.Original)});
    }
    void EditPip(Inset q){
        var pane=Form();var a=Field(pane,"开始时间（秒）",Short(q.Start));var b=Field(pane,"结束时间（秒）",Short(Math.Min(Total,q.End)));
        TextBox o=q.Source.Photo?null:Field(pane,"素材起点（秒）  ·  原长 "+Short(q.Source.Original),Short(q.Offset));
        var x=Range(pane,"水平位置",q.X*100,0,100);var y=Range(pane,"垂直位置",q.Y*100,0,100);var size=Range(pane,"大小",q.Size*100,8,100);
        pane.Children.Add(new TextBlock{Text="保留主轨声音。确认后可拖动画面或用滚轮缩放。",Margin=new Thickness(0,10,0,0)});
        Dialog("重叠 · 画中画",pane,()=>{
            q.Start=Number(a);q.End=Number(b);q.Offset=o==null?0:Number(o);q.Size=size.Value/100;q.X=x.Value/100;q.Y=y.Value/100;q.Validate();
            if(q.End>Total+.0006)throw new IOException("重叠结束时间超出成片时长");
            Remember();project.Pip=q;Seek(q.Start);Draw();
        }).ShowDialog();
    }
    static BitmapSource ReadPhoto(byte[] content){
        using(var s=new MemoryStream(content)){
            var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=s;
            image.EndInit();image.Freeze();return image;
        }
    }
    void Poster(){
        if(Active==null||job!=null)return;Pause();
        var pane=Form();var view=new Image{Height=224,Stretch=Stretch.Uniform};pane.Children.Add(view);
        var slider=new Slider{Minimum=0,Maximum=Total,Value=Global,Margin=new Thickness(0,10,0,8),SmallChange=1/30.0};
        var title=new TextBlock();pane.Children.Add(title);pane.Children.Add(slider);
        var album=new Button{Content="＋ 从电脑添加封面",Padding=new Thickness(5)};pane.Children.Add(album);
        pane.Children.Add(new TextBlock{Text="仅写入 MP4。部分播放器会自行截取缩略图。",Margin=new Thickness(0,10,0,0)});
        byte[] ready=null;string file=null;var snapshot=project.Clone();CancellationTokenSource loading=null;
        var dialog=Dialog("封面 · 拖动时间轴选帧",pane,()=>{
            if(ready==null)throw new IOException("请等待封面读取完成");
            Remember();project.Poster=ready;
        },project.Poster==null?null:(Action)(()=>{Remember();project.Poster=null;}));
        Action refresh=async ()=>{
            loading?.Cancel();var owner=new CancellationTokenSource();loading=owner;var ct=owner.Token;
            double time=slider.Value;string stillFile=file;ready=null;
            title.Text=stillFile==null?Time(time)+"  /  "+Time(Total):Path.GetFileName(stillFile);
            try{
                await Task.Delay(90,ct);
                var bytes=await Task.Run(()=>Engine.Cover(snapshot,time,stillFile,ct),ct);
                if(ct.IsCancellationRequested)return;
                view.Source=ReadPhoto(bytes);ready=bytes;
            }catch(OperationCanceledException){}catch(Exception e){if(!ct.IsCancellationRequested)title.Text=e.Message;}
            finally{if(loading==owner)loading=null;owner.Dispose();}
        };
        album.Click+=(s,e)=>{var d=new OpenFileDialog{Filter="图片|*.jpg;*.jpeg;*.png;*.webp;*.bmp;*.heic"};if(d.ShowDialog(dialog)==true){file=d.FileName;refresh();}};
        slider.ValueChanged+=(s,e)=>{file=null;refresh();};
        dialog.Closed+=(s,e)=>loading?.Cancel();
        if(project.Poster!=null){ready=project.Poster;view.Source=ReadPhoto(ready);title.Text="当前封面  ·  滑动可重新选择";}else refresh();
        dialog.ShowDialog();
    }
    Canvas compositing;
    readonly List<Border> wordsOnScreen=new List<Border>();
    readonly MediaElement pipPlayer=new MediaElement{LoadedBehavior=MediaState.Manual,UnloadedBehavior=MediaState.Close,
        ScrubbingEnabled=true,IsMuted=true,Volume=0,Stretch=Stretch.Uniform};
    readonly Image pipImage=new Image{Stretch=Stretch.Uniform};
    readonly Border pipBox=new Border{Background=Brushes.Transparent};
    string pipFile;
    Rect canvas;
    bool pipStill,pipBusy;
    double pipLast=-100;
    int pipId;
    CancellationTokenSource pipCancel;
    readonly HashSet<string> pipFallback=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public void InitLayers(){
        compositing=Get<Canvas>("composite");
        var grid=new Grid();grid.Children.Add(pipPlayer);grid.Children.Add(pipImage);pipBox.Child=grid;
        compositing.Children.Add(pipBox);Draggable(pipBox);
        pipPlayer.MediaOpened+=(s,e)=>{pipLast=-100;Display();};
        pipPlayer.MediaFailed+=(s,e)=>{if(pipFile!=null&&!closing){pipFallback.Add(pipFile);ClearPip();Display();}};
    }
    void ClearPip(){
        pipId++;pipCancel?.Cancel();pipCancel=null;pipBusy=false;pipLast=-100;
        pipFile=null;pipPlayer.Close();pipImage.Source=null;pipBox.Visibility=Visibility.Collapsed;
    }
    async void PipStill(Clip c,double at){
        if(pipBusy)return;
        int id=pipId;pipBusy=true;var owner=new CancellationTokenSource();pipCancel=owner;
        string path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".png");
        try{
            byte[] data=await Task.Run(()=>{
                Engine.Run((c.Gif?"-ignore_loop 1 ":"")+(c.Photo?"":"-ss "+Engine.N(at)+" ")+Engine.Input(c.FileName)+
                    "-vf \"scale=720:720:force_original_aspect_ratio=decrease\" -frames:v 1 -threads 1 -update 1 "+Engine.Q(path),owner.Token);
                return File.ReadAllBytes(path);
            });
            if(!closing&&id==pipId){pipImage.Source=ReadPhoto(data);pipLast=at;}
        }catch(Exception e){if(!closing&&id==pipId)T("status").Text="画中画预览  ·  "+e.Message;}
        finally{
            try{File.Delete(path);}catch{}
            if(id==pipId){pipBusy=false;pipCancel=null;}
            owner.Dispose();
            if(!playing&&!closing&&id==pipId&&project.Pip!=null&&!c.Photo&&Math.Abs(Global-project.Pip.Start+project.Pip.Offset-at)>.04)Display();
        }
    }
    void Draggable(Border element){
        Point down=new Point();double ox=0,oy=0;
        element.Cursor=Cursors.SizeAll;
        element.MouseLeftButtonDown+=(s,e)=>{
            if(cropping||job!=null||canvas.Width<=0||canvas.Height<=0)return;
            var t=element.Tag as Caption;var q=project.Pip;if(t==null&&q==null)return;
            Remember();down=e.GetPosition(stage);ox=t!=null?t.X:q.X;oy=t!=null?t.Y:q.Y;
            element.CaptureMouse();e.Handled=true;
        };
        element.MouseMove+=(s,e)=>{
            if(!element.IsMouseCaptured||canvas.Width<=0||canvas.Height<=0)return;
            var v=e.GetPosition(stage)-down;
            double x=Limit(ox+v.X/canvas.Width,0,1),y=Limit(oy+v.Y/canvas.Height,0,1);
            var t=element.Tag as Caption;
            if(t!=null){t.X=x;t.Y=y;}else if(project.Pip!=null){project.Pip.X=x;project.Pip.Y=y;}
            Display();e.Handled=true;
        };
        element.MouseLeftButtonUp+=(s,e)=>{element.ReleaseMouseCapture();e.Handled=true;};
        element.MouseWheel+=(s,e)=>{
            if(cropping||job!=null)return;Remember();double k=e.Delta>0?1.1:1/1.1;
            var t=element.Tag as Caption;
            if(t!=null)t.Scale=Limit(t.Scale*k,.023,.22);
            else if(project.Pip!=null)project.Pip.Size=Limit(project.Pip.Size*k,.08,1);
            Display();e.Handled=true;
        };
    }
    List<Caption> cueIndex;
    double[] cueMax=new double[0];
    void IndexTitles(){
        cueIndex=project.Titles;
        if(cueMax.Length!=cueIndex.Count)cueMax=new double[cueIndex.Count];
        double end=0;
        for(int i=0;i<cueIndex.Count;i++)cueMax[i]=end=Math.Max(end,cueIndex[i].End);
    }
    void DisplayLayers(){
        if(compositing==null)return;
        bool active=Active!=null&&!cropping&&stage.ActualWidth>18&&stage.ActualHeight>18;
        compositing.Visibility=active?Visibility.Visible:Visibility.Hidden;
        if(!active){if(pipFile!=null)ClearPip();return;}
        if(project.Pip==null&&project.Titles.Count==0){
            if(pipFile!=null)ClearPip();
            foreach(var word in wordsOnScreen)word.Visibility=Visibility.Collapsed;
            return;
        }
        var first=project.Clips[0];
        double k=Math.Min((stage.ActualWidth-18)/first.OutW,(stage.ActualHeight-18)/first.OutH);
        double w=first.OutW*k,h=first.OutH*k;
        canvas=new Rect((stage.ActualWidth-w)/2,(stage.ActualHeight-h)/2,w,h);
        Canvas.SetLeft(compositing,canvas.X);Canvas.SetTop(compositing,canvas.Y);
        compositing.Width=w;compositing.Height=h;
        double time=Math.Min(Total-.000001,Global);var q=project.Pip;
        if(q!=null&&time>=q.Start&&time<q.End){
            double l,t,iw,ih;q.Bounds(w,h,out l,out t,out iw,out ih);
            pipBox.Width=iw;pipBox.Height=ih;Canvas.SetLeft(pipBox,l);Canvas.SetTop(pipBox,t);
            if(!Same(q.Source.FileName,pipFile)){
                ClearPip();pipFile=q.Source.FileName;pipBox.Visibility=Visibility.Visible;
                pipStill=q.Source.Photo||q.Source.Gif||pipFallback.Contains(pipFile);
                pipPlayer.Visibility=pipStill?Visibility.Hidden:Visibility.Visible;
                pipImage.Visibility=pipStill?Visibility.Visible:Visibility.Hidden;
                if(!pipStill)pipPlayer.Source=new Uri(pipFile);
            }
            double at=q.Source.Photo?0:time-q.Start+q.Offset;
            if(pipStill){
                if(Math.Abs(pipLast-at)>(playing?.12:.01))PipStill(q.Source,at);
            }else{
                if(pipLast<0||(!playing&&Math.Abs(pipLast-at)>.001)||(playing&&Math.Abs(pipPlayer.Position.TotalSeconds-at)>.2))
                    pipPlayer.Position=TimeSpan.FromSeconds(at);
                pipLast=at;if(playing)pipPlayer.Play();else pipPlayer.Pause();
            }
        }else if(pipFile!=null)ClearPip();
        int n=0;double stack=0;
        if(cueIndex!=project.Titles||cueMax.Length!=project.Titles.Count)IndexTitles();
        int lo=0,hi=cueMax.Length;
        while(lo<hi){int mid=(lo+hi)>>1;if(cueMax[mid]<=time)lo=mid+1;else hi=mid;}
        for(int i=lo;i<project.Titles.Count;i++){
            var cue=project.Titles[i];
            if(cue.Start>time)break;if(time>=cue.End)continue;
            if(n>=wordsOnScreen.Count){
                var item=new Border{Child=new TextBlock{TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center}};
                wordsOnScreen.Add(item);compositing.Children.Add(item);Draggable(item);
            }
            var b=wordsOnScreen[n++];var text=(TextBlock)b.Child;b.Visibility=Visibility.Visible;
            double sz=Math.Max(1,Math.Min(w,h)*cue.Scale);
            if(b.Tag!=cue||Math.Abs(sz-text.FontSize)>.01||Math.Abs(b.MaxWidth-w*.94)>.01){
                b.Tag=cue;b.MaxWidth=w*.94;b.MaxHeight=h;b.Padding=new Thickness(sz*.12);
                b.Background=cue.Box?ColorOf(cue.Color==5?"#CEFFFFFF":"#AE000000"):Brushes.Transparent;
                text.Text=cue.Text;text.FontSize=sz;text.FontWeight=cue.Bold?FontWeights.Bold:FontWeights.Normal;
                text.Foreground=ColorOf("#"+Caption.Colors[cue.Color]);text.FontFamily=new FontFamily(Caption.Fonts[cue.Face]);
                text.Effect=cue.Box?null:new System.Windows.Media.Effects.DropShadowEffect{ShadowDepth=0,BlurRadius=3,Color=cue.Color==5?Colors.White:Colors.Black};
                b.Measure(new Size(w*.94,h));
            }
            double bw=b.DesiredSize.Width,bh=b.DesiredSize.Height;bool common=cue.X==.5&&cue.Y==.86;
            Canvas.SetLeft(b,Limit(cue.X*w-bw/2,0,Math.Max(0,w-bw)));
            Canvas.SetTop(b,Limit(cue.Y*h-bh/2-(common?stack:0),0,Math.Max(0,h-bh)));
            if(common)stack+=bh;
        }
        for(;n<wordsOnScreen.Count;n++)wordsOnScreen[n].Visibility=Visibility.Collapsed;
    }
    void KeyDown(object s,KeyEventArgs e){
        bool ctrl=Keyboard.Modifiers==ModifierKeys.Control;
        if(e.Key==Key.Escape){if(cropping){cropping=false;LayoutImage();}else if(expanded)Expand();else Keyboard.ClearFocus();return;}
        if(e.OriginalSource is TextBox||e.OriginalSource is ComboBoxItem||((e.OriginalSource as ComboBox)?.IsDropDownOpen??false))return;
        string n=null;
        if(ctrl)switch(e.Key){case Key.Z:n="undo";break;case Key.Y:n="redo";break;case Key.S:n="save";break;
            case Key.D:n="copy";break;case Key.I:n="import";break;case Key.O:n="open";break;case Key.E:n="export";break;}
        else switch(e.Key){case Key.Space:n="play";break;case Key.Left:n="prev";break;case Key.Right:n="next";break;
            case Key.F11:n="expand";break;case Key.Delete:n="delete";break;case Key.S:n="split";break;
            case Key.Home:Seek(0);e.Handled=true;return;case Key.End:Seek(Total);e.Handled=true;return;}
        if(n!=null&&B(n).IsEnabled){B(n).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));e.Handled=true;}
    }
    void Expand(){
        expanded=!expanded;
        foreach(string n in new[]{"leftPanel","rightPanel"}){
            Border panel=Get<Border>(n);var def=((Grid)panel.Parent).ColumnDefinitions[Grid.GetColumn(panel)];
            def.Width=new GridLength(expanded?0:n=="leftPanel"?216:254);
            panel.Visibility=expanded?Visibility.Collapsed:Visibility.Visible;
        }
        B("expand").Content=expanded?"还原":"大预览";
    }
    void ReadOptions(){
        project.AsGif=C("format").SelectedIndex==1;project.Size=C("size").SelectedIndex;project.Fps=C("fps").SelectedIndex;project.Quality=C("quality").SelectedIndex;
        project.Forever=Check("forever").IsChecked==true;
        int times;if(!int.TryParse(C("times").Text,out times)||times<1||times>100){
            throw new IOException("内容重复次数为 1 至 100");}
        project.Repeat=times;
    }
    bool Confirm(){
        if(job!=null&&MessageBox.Show(win,"停止当前任务？","格式转换器",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return false;
        if(!dirty||project.Clips.Count==0)return true;
        var r=MessageBox.Show(win,"保存本次剪辑？","格式转换器",MessageBoxButton.YesNoCancel);
        return r==MessageBoxResult.No||(r==MessageBoxResult.Yes&&Save());
    }
    bool Save(){
        if(Active==null)return true;
        try{
            ReadOptions();var d=new SaveFileDialog{Filter="剪辑项目|*.fcproj",FileName=projectPath??"剪辑.fcproj"};
            if(d.ShowDialog(win)!=true)return false;
            string path=SelectedPath(d.FileName,".fcproj");if(path==null)return false;project.Save(path);projectPath=path;dirty=false;T("status").Text="项目已保存  ·  "+path;return true;
        }catch(Exception e){Error(e);return false;}
    }
    void Reset(Project p,string path){
        Pause();StopFrames();ClearPip();photos.Clear();pipFallback.Clear();failed.Clear();
        player.Close();source=bgm=null;bg.Close();current=-1;
        project=p;projectPath=path;undo.Clear();redo.Clear();library.Clear();items.Items.Clear();
        foreach(var c in p.Clips.GroupBy(x=>x.FileName).Select(x=>x.First())){
            var original=new Clip{W=c.W,H=c.H,Fps=c.Fps,Original=c.Original,Length=c.Original,Photo=c.Photo,Gif=c.Gif,H264=c.H264,Audio=c.Audio,FileName=c.FileName};
            LibraryAdd(original);
        }
        if(p.Pip!=null)LibraryAdd(p.Pip.Source.Clone());
        C("format").SelectedIndex=p.AsGif?1:0;C("size").SelectedIndex=p.Size;C("fps").SelectedIndex=p.Fps;C("quality").SelectedIndex=p.Quality;
        C("times").Text=p.Repeat.ToString();Check("forever").IsChecked=p.Forever;
        dirty=false;Refresh(p.Clips.Count>0?0:-1,0);T("status").Text=path??"就绪";
    }
    void Open(){var d=new OpenFileDialog{Filter="剪辑项目|*.fcproj"};if(d.ShowDialog(win)==true)Accept(d.FileNames);}
    void AddMenu(){
        if(job!=null)return;Pause();
        var m=new ContextMenu();var a=new MenuItem{Header="从已添加的素材导入",IsEnabled=items.SelectedItems.Count>0};
        a.Click+=(s,e)=>AppendSelected();m.Items.Add(a);var b=new MenuItem{Header="从电脑导入"};b.Click+=(s,e)=>Import();m.Items.Add(b);
        if(Active!=null){MenuAction(m,"封面",Poster);MenuAction(m,"重叠（画中画）",PipMenu);MenuAction(m,"字幕",Subtitles);}
        m.IsOpen=true;
    }
    void Import(){
        if(job!=null)return;Pause();
        var d=new OpenFileDialog{Multiselect=true,Filter="视频与图片|*.mp4;*.mov;*.avi;*.mkv;*.webm;*.m4v;*.ts;*.wmv;*.flv;*.gif;*.jpeg;*.jpg;*.png;*.webp;*.bmp;*.tif;*.tiff;*.avif;*.heic|所有文件|*.*"};
        if(d.ShowDialog(win)==true)Accept(d.FileNames);
    }
    void LibraryAdd(Clip c){
        if(library.Any(x=>Same(x.FileName,c.FileName)))return;
        library.Add(c);var panel=new StackPanel{ToolTip=c.FileName};
        panel.Children.Add(new TextBlock{Text=Path.GetFileName(c.FileName),TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(5,1,4,3)});
        panel.Children.Add(new TextBlock{Text=(c.Photo?"图片":c.Gif?"GIF":"视频")+"    "+c.W+" × "+c.H+"    "+Time(c.Original),
            Foreground=ColorOf("#ACADC3"),FontSize=11,Margin=new Thickness(5,1,4,1)});
        items.Items.Add(panel);items.SelectedIndex=items.Items.Count-1;
    }
    void AppendSelected(){
        if(job!=null)return;Pause();
        InsertSources(items.SelectedItems.Cast<object>().Select(x=>library[items.Items.IndexOf(x)]).ToList(),Global);
    }
    void InsertSources(List<Clip> added,double at){
        if(added.Count==0)return;
        int index=TimelineInsert.NearestBoundary(starts,at);Remember();
        foreach(var c in added)LibraryAdd(c);
        TimelineInsert.Insert(project.Clips,index,added);
        Refresh(index,0);
    }
    async Task Work(string label,Action<CancellationToken,Action<double>> f,Action end){
        if(job!=null||closing)return;
        Pause();job=new CancellationTokenSource();var token=job.Token;
        var bar=Get<ProgressBar>("progress");bar.Visibility=B("cancel").Visibility=Visibility.Visible;
        bar.Value=0;T("status").Text=label;
        foreach(string n in new[]{"open","fresh","batch","export","import","add","frame"})B(n).IsEnabled=false;
        var updates=new Progress<double>(x=>{if(!closing&&job!=null&&job.Token==token&&!token.IsCancellationRequested)bar.Value=x;});
        try{
            await Task.Run(()=>f(token,((IProgress<double>)updates).Report),token);
            if(!closing){token.ThrowIfCancellationRequested();end();}
        }catch(OperationCanceledException){if(!closing)T("status").Text="已取消";}
        catch(Exception e){if(!closing){T("status").Text="未完成";Error(e);}}
        finally{
            job.Dispose();job=null;if(closing){allowClose=true;_ = win.Dispatcher.BeginInvoke(new Action(win.Close));}bar.Visibility=B("cancel").Visibility=Visibility.Collapsed;
            foreach(string n in new[]{"open","fresh","batch","import","add"})B(n).IsEnabled=true;
            Inspector();
        }
    }
    async void Accept(string[] paths){
        if(job!=null||paths.Length==0)return;
        if(paths.Length==1&&Same(Path.GetExtension(paths[0]),".fcproj")){
            if(!Confirm())return;Project p=null;
            await Work("读取项目",(ct,pr)=>p=Project.Load(paths[0]),()=>Reset(p,paths[0]));return;
        }
        Pause();double insertAt=Global;
        var results=new Clip[paths.Length];var errors=new string[paths.Length];int done=0;
        var cache=library.ToDictionary(c=>c.FileName,StringComparer.OrdinalIgnoreCase);
        await Work("读取素材",(ct,pr)=>{
            Parallel.For(0,paths.Length,new ParallelOptions{MaxDegreeOfParallelism=Math.Min(3,Environment.ProcessorCount),CancellationToken=ct},i=>{
                try{
                    Clip value;results[i]=cache.TryGetValue(paths[i],out value)?value:Engine.Probe(Path.GetFullPath(paths[i]),ct);
                }catch(Exception ex){ct.ThrowIfCancellationRequested();errors[i]=Path.GetFileName(paths[i])+"  "+ex.Message;}
                pr((double)Interlocked.Increment(ref done)/paths.Length);
            });
        },()=>{
            var ok=results.Where(x=>x!=null).ToList();InsertSources(ok,insertAt);
            T("status").Text="已导入 "+ok.Count+" 个素材";
            if(ok.Count!=paths.Length)MessageBox.Show(win,string.Join("\n",errors.Where(x=>x!=null).Take(8)),"未导入的文件");
        });
    }
    string SelectedPath(string proposed,string extension){
        string target=Path.ChangeExtension(proposed,extension);
        if(!Same(proposed,target)&&File.Exists(target)&&MessageBox.Show(win,"替换已有文件？\n"+target,"格式转换器",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return null;
        if(library.Any(c=>Same(c.FileName,target))||Same(target,project.Music)||(project.Pip!=null&&Same(target,project.Pip.Source.FileName))){
            MessageBox.Show(win,"为保护源文件，请选择其他名称。","格式转换器");return null;
        }
        return target;
    }
    async void Batch(){
        var d=new OpenFileDialog{Title="选择批量转换的源文件",Multiselect=true,Filter="所有文件|*.*"};
        if(d.ShowDialog(win)!=true)return;
        string[] exts="png jpg webp bmp tiff tga ppm mp3 m4a flac wav opus mp4 gif mkv srt vtt txt html docx pdf".Split(' ');
        var o=new SaveFileDialog{Title="选择输出格式和位置，多个文件会保留原名",FileName=Path.GetFileNameWithoutExtension(d.FileName)+"_转换",
            Filter=string.Join("|",exts.Select(x=>(x=="pdf"?"PDF（图片）":x.ToUpperInvariant())+"|*."+x))};
        if(o.ShowDialog(win)!=true)return;
        string ext="."+exts[o.FilterIndex-1];
        var outputs=new List<string>();var paths=new HashSet<string>(d.FileNames,StringComparer.OrdinalIgnoreCase);
        foreach(string f in d.FileNames){
            string stem=Path.Combine(Path.GetDirectoryName(o.FileName),Path.GetFileNameWithoutExtension(f)),name=stem+ext;int n=1;
            while(paths.Contains(name)||File.Exists(name))name=stem+"_"+(n++)+ext;
            if(d.FileNames.Length==1){name=SelectedPath(o.FileName,ext);if(name==null)return;if(paths.Contains(name)){Error(new IOException("请选择不同的文件名"));return;}}
            outputs.Add(name);paths.Add(name);
        }
        int completed=0;var errors=new List<string>();var inputs=d.FileNames;
        await Work("批量转换",(ct,pr)=>{
            Parallel.For(0,inputs.Length,new ParallelOptions{CancellationToken=ct,MaxDegreeOfParallelism=ext==".mp4"||ext==".gif"?1:2},i=>{
                try{Engine.ConvertOne(inputs[i],outputs[i],ct);}
                catch(Exception ex){ct.ThrowIfCancellationRequested();lock(errors)errors.Add(Path.GetFileName(inputs[i])+"  "+ex.Message);}
                pr((double)Interlocked.Increment(ref completed)/inputs.Length);
            });
        },()=>{
            T("status").Text="已转换 "+(completed-errors.Count)+" 个文件  ·  "+Path.GetDirectoryName(outputs[0]);
            if(errors.Count>0)MessageBox.Show(win,string.Join("\n",errors.Take(5)),"转换失败");
        });
    }
    async void Export(){
        if(Active==null)return;
        try{ReadOptions();}catch(Exception ex){Error(ex);return;}
        bool gif=C("format").SelectedIndex==1;
        var d=new SaveFileDialog{FileName="剪辑_"+DateTime.Now.ToString("yyyyMMdd_HHmmss"),Filter=gif?"GIF|*.gif":"MP4|*.mp4"};
        if(d.ShowDialog(win)!=true)return;
        var data=project.Clone();string path=SelectedPath(d.FileName,gif?".gif":".mp4");if(path==null)return;
        await Work("正在导出  ·  "+path,(ct,progress)=>Engine.Export(data,path,ct,progress),()=>T("status").Text="已导出  ·  "+path);
    }
    async void Snapshot(){
        if(Active==null)return;Pause();
        var d=new SaveFileDialog{FileName="画面_"+DateTime.Now.ToString("HHmmss"),Filter="PNG 图片|*.png"};
        if(d.ShowDialog(win)!=true)return;
        string path=SelectedPath(d.FileName,".png");if(path==null)return;
        var scene=project.Clone();double offset=Global;
        await Work("保存画面",(ct,pr)=>Engine.Snapshot(scene,offset,path,ct),()=>T("status").Text="已保存  ·  "+path);
    }
    State Capture(){return new State{data=project.Clone(),index=current,at=position};}
    void Remember(){
        Pause();dirty=true;undo.Add(Capture());redo.Clear();if(undo.Count>60)undo.RemoveAt(0);
        B("undo").IsEnabled=true;B("redo").IsEnabled=false;
    }
    void Restore(List<State> from,List<State> to){
        if(from.Count==0)return;Pause();to.Add(Capture());var state=from.Last();from.RemoveAt(from.Count-1);
        project=state.data;dirty=true;Refresh(state.index,state.at);
    }
    void Edit(Action<Clip> act){if(Active==null)return;Remember();act(Active);Refresh(current,position);}
    void Copy(){if(Active==null)return;Remember();var copy=Active.Clone();Active.Transition=0;project.Clips.Insert(current+1,copy);Refresh(current+1,0);}
    void Delete(){if(Active==null)return;Remember();if(current>0)project.Clips[current-1].Transition=0;project.Clips.RemoveAt(current);Refresh(Math.Min(current,project.Clips.Count-1),0);}
    void Split(){
        if(Active==null)return;Pause();var c=Active;
        if(position<.01||c.Duration-position<.01){T("status").Text="请将光标移到片段内部";return;}
        Remember();var left=c.Slice(0,position);var right=c.Slice(position,c.Duration);
        left.Transition=0;project.Clips[current]=left;
        project.Clips.Insert(current+1,right);
        Refresh(current+1,0);
    }
    void Trim(){
        if(Active==null)return;
        double a,b;
        if(!double.TryParse(Get<TextBox>("start").Text,NumberStyles.Float,Engine.Inv,out a)||
           !double.TryParse(Get<TextBox>("length").Text,NumberStyles.Float,Engine.Inv,out b)||
           !(a>=0&&b>=.01&&b<86400&&(Active.Photo||a+b*Active.Rate<=Active.Original+.002)))throw new IOException("请检查起点和时长（秒）");
        Remember();Active.Start=Active.Photo?0:a;Active.Length=Active.Photo?b*Active.Rate:Math.Min(Active.Original-a,b*Active.Rate);Refresh(current,0);
    }
    void Refresh(int index,double offset){
        if(index!=current)Check("all").IsChecked=false;
        current=index;position=Active==null?0:Limit(offset,0,Active.Duration);cropping=false;
        starts=new double[project.Clips.Count+1];
        for(int i=0;i<project.Clips.Count;i++)starts[i+1]=starts[i]+project.Clips[i].Duration;
        Inspector();Draw();Preview(true);Display();
    }
    void Inspector(){
        updating=true;var c=Active;bool has=c!=null;
        T("libTitle").Text="素材  ·  "+library.Count;
        T("clipTitle").Text=has?Path.GetFileName(c.FileName):"当前片段";
        T("meta").Text=has?c.OutW+" × "+c.OutH+"    "+Short(c.Duration)+" 秒"+(c.Reverse?"    倒放":""):"";
        T("musicTitle").Text=string.IsNullOrEmpty(project.Music)?"选择/导入音乐":Path.GetFileName(project.Music);
        S("sharp").Value=project.Sharpness;S("sharp").IsEnabled=has;T("sharpText").Text="锐度 "+project.Sharpness;
        S("gain").Value=project.Gain*100;T("gainText").Text="音量 "+S("gain").Value+"%";
        Get<StackPanel>("empty").Visibility=has?Visibility.Collapsed:Visibility.Visible;
        B("undo").IsEnabled=undo.Count>0;B("redo").IsEnabled=redo.Count>0;
        foreach(string n in "copy delete split play prev next rotate mirror trim uncrop crop save".Split(' '))B(n).IsEnabled=has;
        B("export").IsEnabled=B("frame").IsEnabled=has&&job==null;
        B("reverse").IsEnabled=has&&!c.Photo;S("volume").IsEnabled=has&&c.Audio;
        B("captions").IsEnabled=B("pip").IsEnabled=B("poster").IsEnabled=has&&job==null;
        S("temp").Value=project.Temperature;S("temp").IsEnabled=has;T("tempText").Text="色温 "+project.Temperature;
        B("reverse").Content=has&&c.Reverse?"正放":"倒放";B("trim").Content=has&&c.Photo?"时长":"截取";
        S("volume").Value=has?c.Volume*100:100;T("volText").Text="音量 "+S("volume").Value+"%";
        C("rate").IsEnabled=has;C("rate").SelectedIndex=has?Array.IndexOf(Rates,c.Rate):4;
        var start=Get<TextBox>("start");start.IsEnabled=has&&!c.Photo;start.Text=has?Short(c.Start):"";
        Get<TextBox>("length").Text=has?Short(c.Duration):"";
        updating=false;
    }
    Rectangle cursor,dropLine;
    readonly TranslateTransform markerShift=new TranslateTransform();
    readonly List<Border> cells=new List<Border>();
    static readonly Brush accent=ColorOf("#CABFFF"),plain=ColorOf("#464956");
    void EditTransition(int index){
        if(index<0||index+1>=project.Clips.Count)return;Pause();var c=project.Clips[index];
        var pane=new StackPanel{Margin=new Thickness(18)};
        var types=new ComboBox{ItemsSource=new[]{"无","淡黑","淡白","闪白"},SelectedIndex=c.Transition,Margin=new Thickness(0,0,0,10)};
        var seconds=new TextBox{Text=Short(c.TransitionSeconds),Margin=new Thickness(0,5,0,10)};
        pane.Children.Add(types);pane.Children.Add(new TextBlock{Text="转场时长（秒，0.10–3.00）"});pane.Children.Add(seconds);
        pane.Children.Add(new TextBlock{Text="两段各占一半，过短的片段自动缩短转场。",TextWrapping=TextWrapping.Wrap});
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};
        var ok=new Button{Content="确定",Width=80,IsDefault=true};var cancel=new Button{Content="取消",Width=80,IsCancel=true,Margin=new Thickness(8,0,0,0)};
        buttons.Children.Add(ok);buttons.Children.Add(cancel);pane.Children.Add(buttons);
        var dialog=new Window{Title="片段转场",Owner=win,Width=360,SizeToContent=SizeToContent.Height,Content=pane,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        ok.Click+=(o,e)=>{double value;if(types.SelectedIndex==0)value=.5;else if(!double.TryParse(seconds.Text,NumberStyles.Float,Engine.Inv,out value)||!(value>=.1&&value<=3)){MessageBox.Show(dialog,"请输入 0.10–3.00 秒");return;}Remember();c.Transition=types.SelectedIndex;c.TransitionSeconds=value;dialog.DialogResult=true;};
        if(dialog.ShowDialog()==true){Draw();Display();}
    }
    void Draw(){
        if(track==null)return;
        track.Children.Clear();cells.Clear();IndexTitles();
        int count=project.Clips.Count;pixels=new double[count+1];
        double width=Math.Max(250,scroll.ActualWidth-2)*S("zoom").Value;
        double remaining=Math.Max(0,width-count*68);
        for(int i=0;i<count;i++)pixels[i+1]=pixels[i]+68+remaining*project.Clips[i].Duration/Total;
        track.Width=Math.Max(width,pixels[count]+1);
        for(int i=0;i<count;i++){
            Clip c=project.Clips[i];double x=pixels[i],w=pixels[i+1]-x;
            var label=new TextBlock{Text=Time(starts[i]),FontSize=10,FontFamily=new FontFamily("Consolas"),Foreground=ColorOf("#B2B5C4")};
            Canvas.SetLeft(label,x+4);Canvas.SetTop(label,3);track.Children.Add(label);
            var panel=new StackPanel();
            panel.Children.Add(new TextBlock{Text=Path.GetFileName(c.FileName),FontSize=12,Foreground=Brushes.White,TextTrimming=TextTrimming.CharacterEllipsis});
            panel.Children.Add(new TextBlock{Text=Short(c.Duration)+"s"+(c.Rate!=1?"   "+Short(c.Rate)+"×":"")+(c.Reverse?"  倒放":"")+
                (c.Audio&&c.Volume==0?"  静音":""),Foreground=ColorOf("#DCDFEF"),FontSize=11,TextTrimming=TextTrimming.CharacterEllipsis});
            var cell=new Border{Child=panel,CornerRadius=new CornerRadius(5),BorderThickness=new Thickness(2),BorderBrush=i==current?accent:plain,
                Width=w-3,Height=52,Padding=new Thickness(7,5,4,4),Background=ColorOf(c.Photo?"#275350":c.Gif?"#59415F":"#343C62"),ToolTip=c.FileName};
            Canvas.SetLeft(cell,x+1);Canvas.SetTop(cell,19);track.Children.Add(cell);cells.Add(cell);
        }
        for(int i=0;i<count-1;i++){
            int slot=i;var c=project.Clips[i];
            var button=new Button{Content=c.Transition==0?"+":"◇",Width=25,Height=25,Padding=new Thickness(0),Margin=new Thickness(0),FontSize=15,Foreground=ColorOf("#232331"),Background=c.Transition==0?Brushes.White:accent,ToolTip="设置转场"};
            button.Click+=(o,e)=>EditTransition(slot);Canvas.SetLeft(button,pixels[i+1]-12.5);Canvas.SetTop(button,32);track.Children.Add(button);
        }
        // Draw all time ranges as two geometry paths instead of creating a
        // visual for each lyric or subtitle in a long recording.
        if(count>0&&(project.Pip!=null||project.Titles.Count>0)){
            Func<double,double> px=time=>{
                if(time<=0)return 0;if(time>=Total)return pixels[count];
                int i=Array.BinarySearch(starts,time);if(i<0)i=~i-1;
                return pixels[i]+(time-starts[i])/project.Clips[i].Duration*(pixels[i+1]-pixels[i]);
            };
            var lines=new StreamGeometry();
            using(var ctx=lines.Open())foreach(var t in project.Titles){
                if(t.Start>=Total)break;
                ctx.BeginFigure(new Point(px(t.Start),73),false,false);
                ctx.LineTo(new Point(px(t.End),73),true,false);
            }
            lines.Freeze();track.Children.Add(new System.Windows.Shapes.Path{Data=lines,Stroke=ColorOf("#F8D670"),StrokeThickness=2,IsHitTestVisible=false});
            if(project.Pip!=null)track.Children.Add(new Line{X1=px(project.Pip.Start),X2=px(project.Pip.End),Y1=76,Y2=76,Stroke=ColorOf("#85E1CC"),StrokeThickness=2,IsHitTestVisible=false});
        }
        cursor=new Rectangle{Fill=Brushes.White,Width=2,Height=77,IsHitTestVisible=false,RenderTransform=markerShift};
        dropLine=new Rectangle{Fill=ColorOf("#88E1CC"),Width=4,Height=77,IsHitTestVisible=false,Visibility=Visibility.Hidden};
        track.Children.Add(cursor);track.Children.Add(dropLine);Display();
    }
    void Display(){
        DisplayLayers();
        T("clock").Text=Time(Global)+" / "+Time(Total);
        var overlay=Get<Rectangle>("transitionOverlay");
        if(Active==null||cropping)overlay.Opacity=0;
        else{var c=Active;BoundaryEffect.Resolve(project.Clips,current,c);int kind;
            overlay.Opacity=BoundaryEffect.Opacity(c,position,out kind);
            if(overlay.Opacity>0){overlay.Fill=kind==1?Brushes.Black:Brushes.White;
            c=project.Clips[0];
            double scale=Math.Max(.00001,Math.Min((stage.ActualWidth-18)/c.OutW,(stage.ActualHeight-18)/c.OutH));
            overlay.Width=c.OutW*scale;overlay.Height=c.OutH*scale;Canvas.SetLeft(overlay,(stage.ActualWidth-overlay.Width)/2);Canvas.SetTop(overlay,(stage.ActualHeight-overlay.Height)/2);}
        }
        if(Active==null||current+1>=pixels.Length||cursor==null)return;
        double x=pixels[current]+position/Active.Duration*(pixels[current+1]-pixels[current]);
        markerShift.X=Math.Min(track.Width-2,x);
        if(!track.IsMouseCaptured&&(x<scroll.HorizontalOffset||x>=scroll.HorizontalOffset+scroll.ViewportWidth-2))
            scroll.ScrollToHorizontalOffset(Math.Max(0,x-scroll.ViewportWidth*.2));
    }
    void Locate(int index,double at,bool drag){
        if(index<0||index>=project.Clips.Count)return;
        bool changed=index!=current;
        if(changed){
            if(current>=0&&current<cells.Count)cells[current].BorderBrush=plain;
            current=index;cells[index].BorderBrush=accent;cropping=false;Check("all").IsChecked=false;Inspector();
        }
        position=Limit(at,0,Active.Duration);Display();
        if(drag){if(!seekTimer.IsEnabled)seekTimer.Start();}
        else{seekTimer.Stop();Preview(true);}
    }
    void Seek(double seconds){
        if(Active==null)return;Pause();seconds=Limit(seconds,0,Total);
        int n=Array.BinarySearch(starts,seconds);if(n<0)n=~n-1;
        n=Math.Min(n,project.Clips.Count-1);Locate(n,seconds-starts[n],false);
    }
    void Step(int direction){if(Active!=null)Seek(Global+direction/(Active.Photo?30:Active.Fps*Active.Rate));}
    void TrackEvents(){
        Point down=new Point();int from=-1,to=-1;bool sort=false;
        var hold=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(360)};
        Func<double,int> index=x=>{int i=Array.BinarySearch(pixels,x);return Math.Min(project.Clips.Count-1,Math.Max(0,i<0?~i-1:i));};
        Action<double,bool> scrub=(x,moving)=>{
            int i=index(x);if(i>=0)Locate(i,project.Clips[i].Duration*(x-pixels[i])/(pixels[i+1]-pixels[i]),moving);
        };
        Action reorder=()=>{hold.Stop();if(from<0||from>=cells.Count)return;sort=true;cells[from].Opacity=.45;track.Cursor=Cursors.SizeWE;};
        hold.Tick+=(s,e)=>reorder();
        track.MouseLeftButtonDown+=(s,e)=>{
            if(Active==null)return;
            Pause();down=e.GetPosition(track);from=to=index(down.X);track.CaptureMouse();sort=false;
            if(Keyboard.Modifiers==ModifierKeys.Shift)reorder();else{scrub(down.X,true);hold.Start();}
        };
        track.MouseMove+=(s,e)=>{
            if(!track.IsMouseCaptured||Active==null)return;
            var pt=e.GetPosition(track);if((pt-down).Length>5)hold.Stop();
            double screen=pt.X-scroll.HorizontalOffset;
            if(screen<18)scroll.ScrollToHorizontalOffset(Math.Max(0,scroll.HorizontalOffset-20));
            if(screen>scroll.ViewportWidth-18)scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset+20);
            if(!sort)scrub(pt.X,true);
            else{
                to=index(pt.X);dropLine.Visibility=Visibility.Visible;Canvas.SetLeft(dropLine,Math.Max(0,pixels[to+(to>from?1:0)]-2));
            }
        };
        track.MouseLeftButtonUp+=(s,e)=>{
            if(!track.IsMouseCaptured)return;hold.Stop();int a=from,b=to;bool move=sort;
            track.ReleaseMouseCapture();
            if(!move&&Active!=null)scrub(e.GetPosition(track).X,false);
            else if(a!=b&&a>=0&&b>=0&&a<project.Clips.Count&&b<project.Clips.Count){
                Remember();var c=project.Clips[a];project.Clips.RemoveAt(a);project.Clips.Insert(b,c);Refresh(b,0);
            }
        };
        track.LostMouseCapture+=(s,e)=>{
            hold.Stop();sort=false;if(from>=0&&from<cells.Count)cells[from].Opacity=1;
            from=-1;track.Cursor=Cursors.Hand;if(dropLine!=null)dropLine.Visibility=Visibility.Hidden;
        };
        var touches=new Dictionary<int,Point>();double distance=0,startZoom=1,pivot=0,beforeTouch=0;
        scroll.PreviewTouchDown+=(s,e)=>{
            if(Active==null)return;
            if(touches.Count==0)beforeTouch=Global;
            var pt=e.GetTouchPoint(scroll).Position;touches[e.TouchDevice.Id]=pt;
            if(touches.Count==2){
                Pause();hold.Stop();track.ReleaseMouseCapture();seekTimer.Stop();
                if(Math.Abs(Global-beforeTouch)>.000001)Seek(beforeTouch);
                foreach(var device in scroll.TouchesOver.ToArray())device.Capture(scroll);
                var two=touches.Values.ToArray();distance=Math.Max(8,(two[0]-two[1]).Length);
                startZoom=S("zoom").Value;pivot=(scroll.HorizontalOffset+(two[0].X+two[1].X)*.5)/track.Width;e.Handled=true;
            }
        };
        scroll.PreviewTouchMove+=(s,e)=>{
            if(!touches.ContainsKey(e.TouchDevice.Id))return;
            touches[e.TouchDevice.Id]=e.GetTouchPoint(scroll).Position;
            if(touches.Count==2&&distance>0){
                var two=touches.Values.ToArray();S("zoom").Value=startZoom*(two[0]-two[1]).Length/distance;
                scroll.ScrollToHorizontalOffset(Math.Max(0,pivot*track.Width-(two[0].X+two[1].X)*.5));e.Handled=true;
            }
        };
        scroll.PreviewTouchUp+=(s,e)=>{
            if(distance>0)e.Handled=true;
            touches.Remove(e.TouchDevice.Id);if(touches.Count==0)distance=0;
            if(e.TouchDevice.Captured==scroll)e.TouchDevice.Capture(null);
        };
        scroll.LostTouchCapture+=(s,e)=>{
            if(e.OriginalSource==scroll){touches.Remove(e.TouchDevice.Id);if(touches.Count==0)distance=0;}
        };
        win.Deactivated+=(s,e)=>{touches.Clear();distance=0;hold.Stop();};
        scroll.PreviewMouseWheel+=(s,e)=>{
            if(Keyboard.Modifiers==ModifierKeys.Control){
                double mouse=e.GetPosition(scroll).X,ratio=(scroll.HorizontalOffset+mouse)/track.Width;
                S("zoom").Value*=e.Delta>0?1.25:.8;scroll.ScrollToHorizontalOffset(Math.Max(0,ratio*track.Width-mouse));
            }
            else scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset-e.Delta);
            e.Handled=true;
        };
    }

    // The preview and the encoder crop in original pixel coordinates before rotation.
    Rect imageBounds,cropRect;
    void LayoutImage(){
        var c=Active;if(c==null||stage.ActualWidth<2||stage.ActualHeight<2)return;
        B("crop").Content=cropping?"完成裁剪":"自由裁剪";
        double w=cropping?c.W:c.OutW,h=cropping?c.H:c.OutH;
        double midX=stage.ActualWidth/2,midY=stage.ActualHeight/2;
        double roomW=2*midX-18,roomH=2*midY-18;
        if(!cropping){
            var first=project.Clips[0];
            double fit=Math.Min(roomW/first.OutW,roomH/first.OutH);
            roomW=first.OutW*fit;roomH=first.OutH*fit;
        }
        double scale=Math.Max(.00001,Math.Min(roomW/w,roomH/h));
        var m=Matrix.Identity;media.Width=player.Width=still.Width=c.W;media.Height=player.Height=still.Height=c.H;
        if(cropping){
            media.Clip=null;m.Translate(-c.W*.5,-c.H*.5);
            imageBounds=new Rect(midX-w*scale/2,midY-h*scale/2,w*scale,h*scale);
        }else{
            media.Clip=new RectangleGeometry(new Rect(c.X,c.Y,c.Width,c.Height));
            m.Translate(-c.X-c.Width*.5,-c.Y-c.Height*.5);m.Rotate(c.Rotation);
            if(c.Mirror)m.Scale(-1,1);
        }
        m.Scale(scale,scale);m.Translate(midX,midY);media.RenderTransform=new MatrixTransform(m);
        guides.Children.Clear();if(cropping)Guides();Display();
    }
    void Guides(){
        var c=Active;var box=imageBounds;
        cropRect=new Rect(box.X+c.Left*box.Width,box.Y+c.Top*box.Height,box.Width*(c.Right-c.Left),box.Height*(c.Bottom-c.Top));
        var r=cropRect;guides.Children.Clear();
        var shade=new System.Windows.Shapes.Path{Data=new CombinedGeometry(GeometryCombineMode.Exclude,new RectangleGeometry(box),new RectangleGeometry(r)),Fill=ColorOf("#A4000000")};
        guides.Children.Add(shade);
        Action<double,double,double,double,Brush> line=(x,y,w,h,brush)=>{
            var a=new Rectangle{Width=w,Height=h,Fill=brush};Canvas.SetLeft(a,x);Canvas.SetTop(a,y);guides.Children.Add(a);
        };
        for(int i=0;i<=3;i++){
            Brush b=i==0||i==3?Brushes.White:ColorOf("#7CFFFFFF");
            line(r.Left+r.Width*i/3,r.Top,1,r.Height,b);line(r.Left,r.Top+r.Height*i/3,r.Width,1,b);
        }
        for(int i=0;i<9;i++)if(i!=4)line(r.Left+i%3*r.Width*.5-3.5,r.Top+(i/3)*r.Height*.5-3.5,7,7,Brushes.White);
        T("meta").Text=c.OutW+" × "+c.OutH+"   ·   "+Short(c.Duration)+" 秒";
    }
    void CropEvents(){
        int edge=0;Point down=new Point();Clip saved=null;
        Func<Point,int> hit=pt=>{
            var r=cropRect;double x=Math.Min(12,r.Width*.31),y=Math.Min(12,r.Height*.31);
            return (pt.X<=r.Left+x?1:pt.X>=r.Right-x?4:0)|(pt.Y<=r.Top+y?2:pt.Y>=r.Bottom-y?8:0);
        };
        stage.MouseLeftButtonDown+=(s,e)=>{
            if(!cropping||Active==null)return;Remember();saved=Active.Clone();down=e.GetPosition(stage);edge=hit(down);stage.CaptureMouse();
        };
        stage.MouseLeftButtonUp+=(s,e)=>stage.ReleaseMouseCapture();
        stage.LostMouseCapture+=(s,e)=>saved=null;
        stage.MouseMove+=(s,e)=>{
            var c=Active;if(!cropping||c==null){stage.Cursor=Cursors.Arrow;return;}
            var pt=e.GetPosition(stage);int v=saved==null?hit(pt):edge;
            stage.Cursor=v==0?Cursors.SizeAll:v==1||v==4?Cursors.SizeWE:v==2||v==8?Cursors.SizeNS:v==3||v==12?Cursors.SizeNWSE:Cursors.SizeNESW;
            if(saved==null||!stage.IsMouseCaptured)return;
            double dx=(pt.X-down.X)/imageBounds.Width,dy=(pt.Y-down.Y)/imageBounds.Height;
            double mx=Math.Min(1,Math.Max(.02,2.0/c.W)),my=Math.Min(1,Math.Max(.02,2.0/c.H));
            if(v==0){
                dx=Limit(dx,-saved.Left,1-saved.Right);dy=Limit(dy,-saved.Top,1-saved.Bottom);
                c.Left=saved.Left+dx;c.Right=saved.Right+dx;c.Top=saved.Top+dy;c.Bottom=saved.Bottom+dy;
            }else{
                if((v&1)!=0)c.Left=Limit(saved.Left+dx,0,c.Right-mx);
                if((v&4)!=0)c.Right=Limit(saved.Right+dx,c.Left+mx,1);
                if((v&2)!=0)c.Top=Limit(saved.Top+dy,0,c.Bottom-my);
                if((v&8)!=0)c.Bottom=Limit(saved.Bottom+dy,c.Top+my,1);
            }
            Guides();
        };
        stage.MouseWheel+=(s,e)=>{
            var c=Active;if(!cropping||c==null||stage.IsMouseCaptured)return;Remember();e.Handled=true;
            double k=e.Delta>0?.9:1/.9,w=Limit((c.Right-c.Left)*k,Math.Min(1,Math.Max(.02,2.0/c.W)),1),
                h=Limit((c.Bottom-c.Top)*k,Math.Min(1,Math.Max(.02,2.0/c.H)),1);
            c.Left=Limit((c.Left+c.Right-w)/2,0,1-w);c.Top=Limit((c.Top+c.Bottom-h)/2,0,1-h);
            c.Right=c.Left+w;c.Bottom=c.Top+h;Guides();
        };
    }
    void StopFrames(){
        if(frameJob!=null){var old=frameJob;frameJob=null;old.Cancel();}
    }
    readonly Dictionary<string,BitmapSource> photos=new Dictionary<string,BitmapSource>(StringComparer.OrdinalIgnoreCase);
    void SetNative(bool seek){
        var c=Active;if(c==null)return;
        player.Volume=Math.Min(1,c.Volume);player.SpeedRatio=c.Rate;
        if(seek)player.Position=TimeSpan.FromSeconds(c.At(position));
    }
    void Preview(bool seek){
        StopFrames();var c=Active;media.Visibility=c==null?Visibility.Hidden:Visibility.Visible;
        if(c==null){player.Pause();still.Source=null;return;}
        LayoutImage();
        if(Native&&project.Temperature==0&&(playing||project.Sharpness==0)){
            bool fresh=!Same(source,c.FileName);
            if(fresh){source=c.FileName;player.Source=new Uri(source,UriKind.Absolute);}
            still.Visibility=Visibility.Hidden;
            SetNative(fresh||seek);if(playing)player.Play();else player.Pause();
        }else{
            if(Native&&playing){
                if(!Same(source,c.FileName)){source=c.FileName;player.Source=new Uri(source);}
                SetNative(true);player.Play();
            }else player.Pause();
            still.Visibility=Visibility.Visible;
            BitmapSource saved;
            if(c.Photo&&project.Sharpness==0&&project.Temperature==0&&photos.TryGetValue(c.FileName,out saved)){still.Source=saved;return;}
            var snapshot=c.Clone();snapshot.Sharpness=project.Sharpness;Pump(snapshot,position,playing&&!c.Photo);
        }
    }
    // One bounded raw-video stream, a reusable BGRA buffer and one outstanding
    // UI dispatch. Reverse playback only buffers short chunks, never a whole movie.
    async void Pump(Clip c,double offset,bool animate){
        int warmth=project.Temperature;
        if(animate&&!Native)watch.Reset();
        var owner=new CancellationTokenSource();frameJob=owner;var ct=owner.Token;
        int fps=animate?Math.Max(1,(int)Math.Min(30,Math.Ceiling(c.Fps*c.Rate))):1;
        double scale=Math.Min(1.0,(animate?960.0:1440.0)/Math.Max(c.W,c.H));
        int w=Math.Max(1,(int)Math.Round(c.W*scale)),h=Math.Max(1,(int)Math.Round(c.H*scale));
        var bitmap=new WriteableBitmap(w,h,96,96,PixelFormats.Bgra32,null);
        bool first=true;
        try{
            await Task.Run(()=>{
                byte[] buf=new byte[w*h*4];int frame=0;var pace=new Stopwatch();
                double left=Math.Max(0,c.Duration-offset);int num=animate?Math.Max(1,(int)Math.Ceiling(left*fps)):1;
                while(frame<num){
                    ct.ThrowIfCancellationRequested();
                    int count=animate&&c.Reverse?Math.Min(num-frame,Math.Max(1,(int)(67108864L/buf.Length))):num-frame;
                    double time=offset+frame/(double)fps,span=Math.Min(left-frame/(double)fps,count/(double)fps);
                    double begin=animate&&c.Reverse?Math.Max(c.Start,c.Start+c.Length-(time+span)*c.Rate):c.At(time);
                    string filter="scale="+w+":"+h+":flags=fast_bilinear"+Engine.Warm(warmth)+Engine.SharpFilter(c.Sharpness);
                    if(animate)filter="settb=AVTB,setpts=(PTS-STARTPTS)/"+Engine.N(c.Rate)+",fps="+fps+","+filter+(c.Reverse?",reverse":"");
                    string args="-loglevel error -threads 2 "+(c.Gif?"-ignore_loop 1 ":"")+(begin>0?"-ss "+Engine.N(begin)+" ":"")+
                        (animate?"-t "+Engine.N(Math.Max(.001,span*c.Rate))+" ":"")+Engine.Input(c.FileName)+
                        "-an -vf "+Engine.Q(filter)+" -frames:v "+count+" -threads 1 -pix_fmt bgra -f rawvideo pipe:1";
                    int until=frame+count;
                    using(var proc=Engine.Start(args,true))
                    using(ct.Register(()=>Engine.Stop(proc))){
                        proc.BeginErrorReadLine();var pipe=proc.StandardOutput.BaseStream;
                        try{
                            while(frame<until){
                                int pos=0;
                                while(pos<buf.Length){int n=pipe.Read(buf,pos,buf.Length-pos);if(n<=0)break;pos+=n;}
                                ct.ThrowIfCancellationRequested();
                                if(pos<buf.Length)break;
                                if(!pace.IsRunning)pace.Start();
                                double lag=frame*1000.0/fps-pace.Elapsed.TotalMilliseconds;frame++;
                                if(!first&&lag < -1000.0/fps&&frame<num)continue;
                                if(lag>1)ct.WaitHandle.WaitOne((int)lag);
                                ct.ThrowIfCancellationRequested();
                                win.Dispatcher.Invoke(()=>{
                                    if(ct.IsCancellationRequested||closing||frameJob!=owner)return;
                                    bitmap.WritePixels(new Int32Rect(0,0,w,h),buf,w*4,0);
                                    if(first){
                                        still.Source=bitmap;still.Visibility=Visibility.Visible;first=false;
                                        if(c.Photo&&c.Sharpness==0&&warmth==0){if(photos.Count>=6)photos.Remove(photos.Keys.First());photos[c.FileName]=bitmap;}
                                        if(animate&&playing){playStart=offset;watch.Restart();}
                                    }
                                },DispatcherPriority.Render);
                            }
                        }finally{Engine.Stop(proc);}
                    }
                    frame=until;
                }
            },ct);
            if(first&&!ct.IsCancellationRequested)T("status").Text="当前画面无法预览";
        }catch(Exception ex){if(!closing&&!ct.IsCancellationRequested)T("status").Text="预览失败  ·  "+ex.Message;}
        finally{
            if(frameJob==owner){
                frameJob=null;
                if(first&&animate&&playing&&!closing)watch.Restart();
            }
            owner.Dispose();
        }
    }
    void SyncMusic(){
        if(!playing||string.IsNullOrEmpty(project.Music)){if(bgm!=null)bg.Pause();return;}
        if(!Same(bgm,project.Music)){bgm=project.Music;bg.Open(new Uri(bgm));}
        bg.Volume=project.Gain;
        if(bg.NaturalDuration.HasTimeSpan&&bg.NaturalDuration.TimeSpan.TotalSeconds>0)
            bg.Position=TimeSpan.FromSeconds(Global%bg.NaturalDuration.TimeSpan.TotalSeconds);
        bg.Play();
    }
    void Pause(){
        if(!playing)return;playing=false;ticker.Stop();watch.Stop();player.Pause();bg.Pause();pipPlayer.Pause();StopFrames();B("play").Content="播放";
    }
    void Toggle(){
        if(Active==null)return;
        if(playing){Pause();if(project.Sharpness>0)Preview(true);return;}
        if(Global>=Total-.001)Seek(0);
        seekTimer.Stop();cropping=false;playing=true;playStart=position;watch.Restart();
        Preview(true);SyncMusic();ticker.Start();B("play").Content="暂停";
    }
    void Tick(){
        if(!playing||Active==null)return;
        if(!Native&&!Active.Photo&&!watch.IsRunning)return;
        double now=Native?(player.Position.TotalSeconds-Active.Start)/Active.Rate:playStart+watch.Elapsed.TotalSeconds;
        position=Limit(now,0,Active.Duration);
        if(now>=Active.Duration-.0005)Advance();else Display();
    }
    void Advance(){
        if(!playing||Active==null)return;
        if(current+1>=project.Clips.Count){position=Active.Duration;Pause();Display();return;}
        var c=Active;bool native=Native;
        cells[current].BorderBrush=plain;current++;cells[current].BorderBrush=accent;
        bool seamless=native&&Native&&Same(c.FileName,Active.FileName)&&Math.Abs(c.Start+c.Length-Active.Start)<.0001;
        playStart=position=0;watch.Restart();Check("all").IsChecked=false;Inspector();Preview(!seamless);Display();
    }
}
#endif
}
// UI done
