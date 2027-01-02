// 格式转换器 · Windows x64 | .NET Framework 4.8 WPF + adjacent ffmpeg.exe
// Define TEST to exercise the same media engine without a desktop.
using System;
using System.Runtime.InteropServices;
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
[assembly: System.Reflection.AssemblyVersion("9.0.0.0")]
[assembly: System.Reflection.AssemblyProduct("格式转换器")]
namespace FormatConverter {
public struct Spot {
    public double X,Y,R;
    public int Power;
    public double[] Brush; // immutable relative normalized point pairs; null for regular regions
    public Spot(double radius){X=Y=.5;R=radius;Power=0;Brush=null;}
    [XmlIgnore] public bool Drawn {get{return Brush!=null&&Brush.Length>=2;}}
    #if !TEST
    public Spot Append(Point p,Rect bounds){
        if(bounds.IsEmpty||bounds.Width<=0||bounds.Height<=0)return this;
        double px=Math.Max(0,Math.Min(1,(p.X-bounds.X)/bounds.Width)),py=Math.Max(0,Math.Min(1,(p.Y-bounds.Y)/bounds.Height));
        var next=this;if(!Drawn){next.X=px;next.Y=py;next.Brush=new double[]{0,0};return next;}
        double nx=px-X,ny=py-Y,w=bounds.Width,h=bounds.Height;int n=Brush.Length;
        double ddx=(nx-Brush[n-2])*w,ddy=(ny-Brush[n-1])*h;
        if(Math.Sqrt(ddx*ddx+ddy*ddy)<Math.Max(.5,R*Math.Min(w,h)*.12))return this;
        if(n>=4){double ax=Brush[n-4]*w,ay=Brush[n-3]*h,bx=Brush[n-2]*w,by=Brush[n-1]*h,cx=nx*w,cy=ny*h,dx=cx-ax,dy=cy-ay,len=Math.Sqrt(dx*dx+dy*dy);
            if(len>0&&(bx-ax)*dx+(by-ay)*dy>=0&&(cx-bx)*dx+(cy-by)*dy>=0&&Math.Abs((bx-ax)*dy-(by-ay)*dx)/len<.35){next.Brush=(double[])Brush.Clone();next.Brush[n-2]=nx;next.Brush[n-1]=ny;return next;}}
        next.Brush=new double[n+2];Array.Copy(Brush,next.Brush,n);next.Brush[n]=nx;next.Brush[n+1]=ny;return next;
    }
    public Rect BrushBounds(Rect box){
        if(!Drawn||box.IsEmpty)return Rect.Empty;double r=R*Math.Min(box.Width,box.Height);var rect=Rect.Empty;
        for(int i=0;i<Brush.Length;i+=2){double x=box.Left+(X+Brush[i])*box.Width,y=box.Top+(Y+Brush[i+1])*box.Height;rect.Union(new Rect(x-r,y-r,r*2,r*2));}return rect;
    }
    public bool Hit(Point p,Rect box,int kind,double extra){
        if(box.IsEmpty||!box.Contains(p)||Power<=0)return false;
        double cx=box.Left+X*box.Width,cy=box.Top+Y*box.Height,r=R*Math.Min(box.Width,box.Height)+extra;
        if(kind!=6){double dx=Math.Abs(p.X-cx),dy=Math.Abs(p.Y-cy);return kind<=1||kind==4?dx*dx+dy*dy<=r*r:dx<=r&&dy<=R*Math.Min(box.Width,box.Height)*(kind==3?.4:1)+extra;}
        if(!Drawn)return false;double ax=0,ay=0;
        for(int i=0;i<Brush.Length;i+=2){double bx=cx+Brush[i]*box.Width,by=cy+Brush[i+1]*box.Height;if(i==0){ax=bx;ay=by;}double dx=bx-ax,dy=by-ay;
            if(p.X>=Math.Min(ax,bx)-r&&p.X<=Math.Max(ax,bx)+r&&p.Y>=Math.Min(ay,by)-r&&p.Y<=Math.Max(ay,by)+r&&Math.Abs((p.X-ax)*dy-(p.Y-ay)*dx)<=r*(Math.Abs(dx)+Math.Abs(dy))+.001)return true;ax=bx;ay=by;}return false;
    }
    #endif
    public bool Valid {get{return X>=0&&X<=1&&Y>=0&&Y<=1&&R>=(Brush==null?.035:.005)&&R<=1.25&&Power>=0&&Power<=100&&(Brush==null||Brush.Length<=2000000&&Brush.Length%2==0&&Brush.All(v=>!double.IsNaN(v)&&Math.Abs(v)<=1));}}
    public bool Same(Spot b){return Power==b.Power&&(Power==0||X==b.X&&Y==b.Y&&R==b.R&&(object.ReferenceEquals(Brush,b.Brush)||Brush!=null&&b.Brush!=null&&Brush.SequenceEqual(b.Brush)));}
}
public sealed class RegionCue {
    public double Start,End;
    public int Kind=1;
    public bool Whole;
    [XmlIgnore] public bool IsBlur {get{return Kind==4||Kind==5;}}
    [XmlIgnore] public string Label {get{return IsBlur?"模糊":Kind==1?"圆形":Kind==2?"方形":Kind==6?"自由":"长条";}}
    public string Owner;
    public double Lower,Upper;
    public void Rebase(string owner,double a,double b){
        if(Upper>Lower){
            double ratio=(b-a)/(Upper-Lower);
            Start=Math.Max(a,a+(Start-Lower)*ratio);
            End=Math.Min(b,a+(End-Lower)*ratio);
        }
        Owner=owner;Lower=a;Upper=b;
    }
    public Spot Area=new Spot(.17){Power=55};
    public RegionCue Clone(){return (RegionCue)MemberwiseClone();}
}
public sealed class Clip {
    public string ClipId=Guid.NewGuid().ToString("N");
    public Spot Blur=new Spot(.30);
    [XmlIgnore] public bool Masked {get{return Blur.Power>0;}}
    public bool SameSpots(Clip c){return Blur.Same(c.Blur);}
    public void CopySpots(Clip c){Blur=c.Blur;}
    public string FileName,OriginalName;
    public int W,H,Rotation;
    public double Start,Length,Original,Rate=1,Fps=30,Volume=1;
    public double Left,Top,Right=1,Bottom=1;
    public bool Photo,Gif,Audio,Reverse,Mirror,MirrorVertical,H264,Detached;
    public int Transition;
    public double TransitionSeconds=.5;
    [XmlIgnore] public Clip EdgeFrame;
    [XmlIgnore] public int Incoming,Outgoing;
    public int Exposure,Brightness,Contrast=100,Saturation=100,Temperature,Sharpness;
    [XmlIgnore] public bool Colored {get{return Exposure!=0||Brightness!=0||Contrast!=100||Saturation!=100||Temperature!=0||Sharpness!=0;}}
    public bool SameColor(Clip c){return Exposure==c.Exposure&&Brightness==c.Brightness&&Contrast==c.Contrast&&Saturation==c.Saturation&&Temperature==c.Temperature&&Sharpness==c.Sharpness;}
    public void CopyColor(Clip c){Exposure=c.Exposure;Brightness=c.Brightness;Contrast=c.Contrast;Saturation=c.Saturation;Temperature=c.Temperature;Sharpness=c.Sharpness;}
    public void CopyGeometry(Clip c){Left=c.Left;Top=c.Top;Right=c.Right;Bottom=c.Bottom;Rotation=c.Rotation;Mirror=c.Mirror;MirrorVertical=c.MirrorVertical;}
    [XmlIgnore] public double InSeconds,OutSeconds,FadeOffset,FadeTotal;
    public double Duration {get{return Length/Rate;}}
    public bool Intact {get{return VideoIntact&&Volume==1;}}
    public bool VideoIntact {get{return Start==0&&Length==Original&&Rate==1&&!Reverse&&!Mirror&&!MirrorVertical&&
        Rotation==0&&Left==0&&Right==1&&Top==0&&Bottom==1&&Transition==0&&!Colored&&!Masked;}}
    internal static readonly string[] CropLabels={"不裁切","1:1","4:3","3:4","16:9","9:16","自定义"};
    static readonly double[] Ratios={0,1,4d/3,3d/4,16d/9,9d/16};
    internal void Aspect(int mode){
        double r=Ratios[mode];
        double w=mode==0?1:Math.Min(1,H*r/W),h=mode==0?1:Math.Min(1,W/r/H);
        int width=Math.Max(1,(int)Math.Round(w*W)),height=Math.Max(1,(int)Math.Round(h*H));
        int x=(W-width)/2,y=(H-height)/2;
        Left=x/(double)W;Right=(x+width)/(double)W;Top=y/(double)H;Bottom=(y+height)/(double)H;
    }
    internal void ScaleCrop(Clip from,double x,double y,double targetX,double targetY,double factor){
        double sw=from.Right-from.Left,sh=from.Bottom-from.Top;
        double min=Math.Min(1,Math.Max(.025/sw,.025/sh)),max=Math.Min(1/sw,1/sh);
        double k=Math.Max(min,Math.Min(max,1/Math.Max(.0001,factor)));
        double w=Math.Min(1,sw*k),h=Math.Min(1,sh*k);
        Left=Math.Max(0,Math.Min(1-w,from.Left+x*sw-targetX*w));
        Top=Math.Max(0,Math.Min(1-h,from.Top+y*sh-targetY*h));
        Right=Math.Min(1,Left+w);Bottom=Math.Min(1,Top+h);
    }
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
    static int RotatedWidth(int w,int h,int angle){
        if(angle%180==0)return w;if(angle%90==0)return h;
        double r=angle*Math.PI/180;return Math.Max(1,(int)Math.Ceiling(w*Math.Abs(Math.Cos(r))+h*Math.Abs(Math.Sin(r))-1e-8));
    }
    public int OutW {get{return RotatedWidth(Width,Height,Rotation);}}
    public int OutH {get{return RotatedWidth(Height,Width,Rotation);}}
    public string Transform {
        get{return "crop="+Width+":"+Height+":"+X+":"+Y+":exact=1"+
           (Rotation==90?",transpose=clock":Rotation==180?",hflip,vflip":Rotation==270?",transpose=cclock":Rotation!=0?",rotate="+Rotation+"*PI/180:ow="+OutW+":oh="+OutH+":c=black":"")+
           (Mirror?",hflip":"")+(MirrorVertical?",vflip":"");}
    }
    public void Validate(){
        if(!(Blur.Valid&&W>0&&H>0&&W<=65535&&H<=65535&&Start>=0&&Length>0&&Original>0&&Length<864000&&
              (Photo||Start+Length<=Original+.01)&&Rate>=.25&&Rate<=8&&Fps>0&&Fps<=1000&&
              Left>=0&&Right<=1&&Right>Left&&Top>=0&&Bottom<=1&&Bottom>Top&&
              Exposure>=-50&&Exposure<=50&&Brightness>=-50&&Brightness<=50&&Contrast>=50&&Contrast<=150&&Saturation>=0&&Saturation<=200&&Temperature>=-100&&Temperature<=100&&Sharpness>=0&&Sharpness<=100&&Rotation>=0&&Rotation<360&&Volume>=0&&Volume<=2&&Transition>=0&&Transition<=11&&TransitionSeconds>=.1&&TransitionSeconds<=3))throw new InvalidDataException("项目中的片段参数无效");
    }
}
public sealed class Caption {
    public string Text="";
    public double Start,End,X=.5,Y=.86,Scale=.066;
    public int Face,Color;
    public bool Bold=true,Box,Outline=true,Vertical;
    string verticalSource,verticalText;
    [XmlIgnore] public string DisplayText{get{
        if(!Vertical)return Text;
        if(Text==verticalSource&&verticalText!=null)return verticalText;
        var elements=StringInfo.GetTextElementEnumerator(Text.Replace("\r",""));
        var chars=new List<string>();
        while(elements.MoveNext()){var ch=elements.GetTextElement();if(ch!="\n")chars.Add(ch);}
        verticalSource=Text;
        return verticalText=string.Join("\n",chars);
    }}
    public void Style(Caption t){X=t.X;Y=t.Y;Scale=t.Scale;Face=t.Face;Color=t.Color;Bold=t.Bold;Box=t.Box;Vertical=t.Vertical;Outline=t.Outline;}
    internal static readonly string[] Fonts={"Microsoft YaHei","SimSun","Consolas"};
    internal static readonly string[] Colors={"FFFFFF","FFDE66","A5EAFF","AFF3BE","FFA8BC","101014"};
    public Caption Clone(){return (Caption)MemberwiseClone();}
    public void Validate(){
        if(string.IsNullOrWhiteSpace(Text)||!(Start>=0&&End>Start&&End<1e10&&X>=0&&X<=1&&Y>=0&&Y<=1&&Scale>=.02&&Scale<=.2641&&Face>=0&&Face<Fonts.Length&&Color>=0&&Color<Colors.Length))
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
public sealed class Detached {
    public string File;
    public double At,From,Length,Rate=1,Volume=1,Original;
    public bool Reverse;
    public Detached Clone(){return (Detached)MemberwiseClone();}
    public void Validate(){
        if(!(At>=0&&At<864000&&From>=0&&Length>0&&Length<864000&&From+Length<=Original+.01&&Rate>=.25&&Rate<=8&&Volume>=0&&Volume<=2))
            throw new IOException("独立音轨参数无效");
        Engine.Local(File);
    }
}
public sealed class Project {
    public string RecordTitle;
    public int SelectedClip;
    public double Playhead;
    public int FrameRate,Bitrate,Edge;
    public bool OriginalTier;
    public int AdaptiveTier; // 0: legacy/custom, 1–4: preset
    public bool AdjustedCap;
    public long Target;
    public List<Detached> Tracks=new List<Detached>();
    [XmlIgnore] public int Frequency{get{
        if(FrameRate>0)return FrameRate;
        if(Fps>0)return new[]{0,24,30,50,60}[Fps];
        return AsGif?20:(int)Math.Max(24,Math.Min(60,Math.Round(Clips.Where(c=>!c.Photo&&!c.Gif).Select(c=>c.Fps).DefaultIfEmpty(30).Max())));
    }}
    [XmlIgnore] public int Bound{get{var a=Clips[0];int small=Math.Min(a.OutW,a.OutH);
        return Edge>0?Math.Min(small,Edge):Math.Max(1,(int)Math.Round(small*Resolution.Fit(a.OutW,a.OutH,Size==5?1:Size>0?Size+1:0)));}}
    [XmlIgnore] public bool Sound{get{return !AsGif&&(Tracks.Count>0||!string.IsNullOrEmpty(Music)||Clips.Any(c=>c.Audio&&c.Volume>0));}}
    [XmlIgnore] public int AudioRate{get{
        double rate=Target*8.0/Math.Max(.001,Duration*Repeat);
        return !Sound?0:Target==0?224000:rate<450000?64000:rate<800000?96000:rate<1500000?128000:192000;
    }}
    [XmlIgnore] public double Aspect{get{return Math.Max(Clips[0].OutW,Clips[0].OutH)/(double)Math.Min(Clips[0].OutW,Clips[0].OutH);}}
    [XmlIgnore] public long Estimate{get{
        if(Clips.Count==0)return 0;
        double edge=Bound;
        double pixels=edge*edge*Aspect;
        int fps=AsGif?Math.Min(50,Frequency):Frequency;
        double rate=AsGif?pixels*fps*.39*8:Bitrate>0?Bitrate:Math.Max(100000,pixels*fps*new[]{.14,.21,.10,.09,.14,.08}[Quality]);
        return AsGif?(long)(pixels*fps*.39*VideoDuration*Repeat+1024):(long)((rate+AudioRate+48*fps)*Duration*Repeat/8+4096+(Poster?.Length??0));
    }}
    public long Suggest(int i){
        if(!AsGif&&Quality!=3&&Quality!=5&&Repeat==1&&!Layers&&Tracks.Count==0&&string.IsNullOrEmpty(Music)&&Poster==null&&Clips.Count>0&&Clips.All(c=>c.H264&&!c.Photo&&!c.Gif&&c.Rate==1&&File.Exists(c.FileName))){
            double original=Clips.Sum(c=>new FileInfo(c.FileName).Length*Math.Min(1,c.Length/c.Original));
            return Math.Max(1,(long)Math.Round(original*new[]{.42,.60,.78,1}[i]));
        }
        int edge=Math.Min(Math.Min(Clips[0].OutW,Clips[0].OutH),new[]{480,720,1080,2160}[i]);
        double bpp=AsGif?3.2:new[]{.075,.10,.14,.19}[i]*(Quality==5?.60:Quality==3?.66:1);
        int fps=Math.Min(AsGif?Math.Min(50,Frequency):Frequency,i==0?24:i==3?120:30);
        if(AsGif)return Math.Max(1024,(long)Math.Round((double)edge*edge*Aspect*fps*.41*VideoDuration*Repeat+1024));
        return (long)Math.Max(10000,Math.Round(((Math.Max(110000,(double)edge*edge*Aspect*bpp*fps)+AudioRate+fps*48)*Duration*Repeat/8+4096+(Poster?.Length??0))/.965/1000)*1000);
    }
    public void Plan(long bytes,int tier=4){
        AdjustedCap=false;OriginalTier=tier==3;AdaptiveTier=tier<4?tier+1:0;Target=bytes;
        double seconds=(AsGif?VideoDuration:Duration)*Repeat;
        int fps=tier==4?Frequency:Math.Min(Frequency,tier==0?24:tier==3?120:30);
        if(AsGif)fps=Math.Min(50,fps);
        Bitrate=AsGif?0:(int)Math.Max(100000,Math.Min(120000000,((bytes*.965-4096-(Poster?.Length??0))*8/seconds-AudioRate-48*fps)));
        if(tier==4&&!AsGif&&Bitrate<500000)fps=Math.Min(fps,Bitrate<200000?12:24);
        double pixels=AsGif?bytes*.95/(seconds*fps*.39):Bitrate/((Quality==5?.60:Quality==3?.66:1)*.083*fps);
        int limit=Math.Min(Clips[0].OutW,Clips[0].OutH);
        if(tier<4)limit=Math.Min(limit,new[]{480,720,1080,2160}[tier]);
        Edge=Math.Max(16,Math.Min(limit,(int)Math.Sqrt(pixels/Aspect)))&~1;
        if(tier==3&&!AsGif)Edge=Math.Min(Clips[0].OutW,Clips[0].OutH)&~1;
        FrameRate=fps;Size=Fps=0;
    }
    public Project Part(int index){
        Project p=Clone();double start=Clips.Take(index).Sum(c=>c.Duration),duration=Clips[index].Duration;
        p.Clips=new List<Clip>{Clips[index].Clone()};p.Clips[0].Transition=0;
        p.MusicOffset=start;
        p.Regions.RemoveAll(z=>z.Start>=start+duration||z.End<=start);
        foreach(var z in p.Regions){z.Start=Math.Max(0,z.Start-start);z.End=Math.Min(duration,z.End-start);z.Lower=0;z.Upper=duration;}
        p.Titles.RemoveAll(t=>t.Start>=start+duration||t.End<=start);
        foreach(var t in p.Titles){t.Start=Math.Max(0,t.Start-start);t.End=Math.Min(duration,t.End-start);}
        if(p.Pip!=null){
            var q=p.Pip;
            if(q.End<=start||q.Start>=start+duration)p.Pip=null;
            else{q.Offset+=Math.Max(0,start-q.Start);q.Start=Math.Max(0,q.Start-start);q.End=Math.Min(duration,q.End-start);}
        }
        if(index==Clips.Count-1)duration=Duration-start;
        p.Tracks.RemoveAll(t=>t.At>=start+duration||t.At+t.Length/t.Rate<=start);
        foreach(var t in p.Tracks){
            double a=Math.Max(0,start-t.At)*t.Rate,b=Math.Max(0,t.At+t.Length/t.Rate-start-duration)*t.Rate;
            t.From+=t.Reverse?b:a;t.Length-=a+b;t.At=Math.Max(0,t.At-start);
        }
        if(p.Target>0&&!p.AdjustedCap){int tier=p.AdaptiveTier>0?p.AdaptiveTier-1:4;p.Plan(tier<4?p.Suggest(tier):p.Target,tier);}
        return p;
    }

    // Legacy project-wide fields are migrated on load.
    public int Temperature;
    public void AlignRegions(){
        if(Regions.Count==0)return;
        var bounds=new Dictionary<string,Tuple<double,double>>();double at=0;
        foreach(var c in Clips){bounds[c.ClipId]=Tuple.Create(at,at+c.Duration);at+=c.Duration;}
        Regions.RemoveAll(z=>{
            if(z.Owner==null){
                bool whole=z.Whole;
                z.Lower=0;z.Upper=at;z.Start=Math.Min(z.Start,at);z.End=whole?at:Math.Min(z.End,at);
            }
            else{
                Tuple<double,double> b;if(!bounds.TryGetValue(z.Owner,out b))return true;
                z.Rebase(z.Owner,b.Item1,b.Item2);
            }
            return !(z.End>z.Start);
        });
    }
    public bool BlurConflict(RegionCue old,double start,double end){return old!=null&&old.IsBlur&&Regions.Any(z=>z!=old&&z.IsBlur&&z.Start<end&&start<z.End);}
    public RegionCue SplitRegion(RegionCue z,double at){
        if(z==null||!Regions.Contains(z)||at-z.Start<.01||z.End-at<.01)return null;
        var tail=z.Clone();tail.Start=at;tail.Whole=false;z.End=at;z.Whole=false;Regions.Add(tail);return tail;
    }
    public Caption SplitCaption(Caption cue,double at){
        if(cue==null||!Titles.Contains(cue)||at-cue.Start<.01||cue.End-at<.01)return null;
        var tail=cue.Clone();tail.Start=at;cue.End=at;Titles.Add(tail);Titles.Sort((a,b)=>a.Start.CompareTo(b.Start));return tail;
    }
    public List<RegionCue> Regions=new List<RegionCue>();
    public List<Caption> Titles=new List<Caption>();
    public Inset Pip;
    public byte[] Poster;
    [XmlIgnore] public bool Layers {get{return Temperature!=0||Sharpness!=0||Clips.Any(c=>c.Colored||c.Masked)||Pip!=null||Titles.Count>0||Regions.Count>0;}}
    public List<Clip> Clips=new List<Clip>();
    public string Music="";
    [XmlIgnore] public double MusicOffset;
    public double Gain=.35;
    public int Size,Fps,Quality,Repeat=1,Sharpness;
    public bool Forever=true,AsGif;
    public double VideoDuration {get{return Clips.Sum(x=>x.Duration);}}
    public double Duration {get{return AsGif||Tracks.Count==0?VideoDuration:Math.Max(VideoDuration,Tracks.Max(t=>t.At+t.Length/t.Rate));}}
    public Project Clone(){
        var p=(Project)MemberwiseClone();p.Clips=Clips.Select(x=>x.Clone()).ToList();
        p.Tracks=Tracks.Select(t=>t.Clone()).ToList();p.Regions=Regions.Select(z=>z.Clone()).ToList();p.Titles=Titles.Select(t=>t.Clone()).ToList();p.Pip=Pip?.Clone();return p;
    }
    public void Save(string file){
        Engine.Atomic(file,tmp=>{using(var s=File.Create(tmp))new XmlSerializer(typeof(Project)).Serialize(s,this);});
    }
    public static Project Load(string file){
        Project p;
        using(var r=XmlReader.Create(file,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=16777216}))
            p=(Project)new XmlSerializer(typeof(Project)).Deserialize(r);
        if(p==null||p.Clips==null||p.Clips.Count==0||!(p.Gain>=0&&p.Gain<=1)||p.Size<0||p.Size>5||
           p.Fps<0||p.Fps>4||p.Quality<0||p.Quality>5||p.Sharpness<0||p.Sharpness>100||p.Repeat<1||p.Repeat>100)throw new InvalidDataException("项目无效");
        if(p.AdjustedCap&&(p.AdaptiveTier!=0||p.Target<=0)||p.AdaptiveTier<0||p.AdaptiveTier>4||p.Target<0||p.Target>1000000000000L||p.FrameRate<0||p.FrameRate>120||p.Edge<0||p.Edge>8192||
            p.Bitrate<0||p.Bitrate>120000000||p.Tracks==null)throw new IOException("输出参数无效");
        foreach(var t in p.Tracks)t.Validate();
        foreach(var c in p.Clips){c.Validate();Engine.Local(c.FileName);}
        if(!string.IsNullOrEmpty(p.Music))Engine.Local(p.Music);
        if(p.Temperature< -100||p.Temperature>100||p.Titles==null)throw new IOException("调色或字幕无效");
        if(p.Temperature!=0||p.Sharpness!=0){foreach(var c in p.Clips){c.Temperature=p.Temperature;c.Sharpness=p.Sharpness;}p.Temperature=p.Sharpness=0;}
        if(p.Regions==null||p.Regions.Any(z=>z==null||!(z.Lower>=0&&z.Upper>=z.Lower&&z.Upper<1e10)||!z.Area.Valid||z.Area.Power<1||z.Kind<1||z.Kind>6||!(z.Start>=0&&z.End>z.Start&&z.End<1e10)))throw new IOException("特效时间或形状无效");
        var blurTimes=p.Regions.Where(z=>z.IsBlur).OrderBy(z=>z.Start).ToArray();
        for(int i=1;i<blurTimes.Length;i++)if(blurTimes[i].Start<blurTimes[i-1].End)throw new IOException("同一时间只能有一个模糊区域");
        if(p.Clips.Any(c=>string.IsNullOrEmpty(c.ClipId))||p.Clips.Select(c=>c.ClipId).Distinct().Count()!=p.Clips.Count){
            if(p.Regions.Any(z=>z.Owner!=null))throw new IOException("项目中片段标识无效");
            foreach(var c in p.Clips)c.ClipId=Guid.NewGuid().ToString("N");
        }
        foreach(var t in p.Titles)t.Validate();
        p.Titles=p.Titles.OrderBy(c=>c.Start).ToList();
        p.Pip?.Validate();
        return p;
    }
}

// Stream sub-blocks instead of decoding indexed pixels or scanning inside LZW data.
static class GifBlocks {
    static int Table(int flags){return (flags&128)==0?0:6<<(flags&7);}
    // Only newly rendered GIFs receive a fixed-rate clock. Imported GIFs keep their original delays.
    static int FrameDelay(int frame,int fps){
        return (int)Math.Round((frame+1)*100.0/fps,MidpointRounding.AwayFromZero)-
               (int)Math.Round(frame*100.0/fps,MidpointRounding.AwayFromZero);
    }
    public static double ProcessFile(string path,string output,int repeats,bool loop,CancellationToken ct,int renderedFps=0,int expectedFrames=0){
        if(renderedFps<0||renderedFps>50||renderedFps>0&&(output==null||expectedFrames<=0))throw new ArgumentException("GIF 时间参数无效");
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
                    if(renderedFps>0){
                        delay=FrameDelay(frames,renderedFps);
                        if(control<0){
                            // A generated frame without a GCE still needs its own delay.
                            dest.Write(new byte[]{33,249,4},0,3);control=dest.Position;
                            dest.Write(new byte[]{0,(byte)delay,(byte)(delay>>8),0,0},0,5);
                            flags=0;
                        }
                    }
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
                            dest.WriteByte(4);control=dest.Position;read(4);flags=buf[0];delay=buf[1]+256*buf[2];
                            if(renderedFps>0){
                                delay=FrameDelay(frames,renderedFps);
                                buf[1]=(byte)delay;buf[2]=(byte)(delay>>8);
                            }
                            dest.Write(buf,0,4);
                            if(one()!=0)throw new InvalidDataException("GIF 帧信息损坏");dest.WriteByte(0);
                        }else blocks(true);
                    }
                }else throw new InvalidDataException("GIF 数据损坏");
            }
            if(frames==0)throw new InvalidDataException("GIF 没有画面");
            if(renderedFps>0&&frames!=expectedFrames)throw new IOException("GIF 帧数异常：预期 "+expectedFrames+" 帧，实际 "+frames+" 帧（"+renderedFps+" fps）");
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
        var copies=added.Select(c=>{var next=c.Clone();next.ClipId=Guid.NewGuid().ToString("N");next.Transition=0;next.TransitionSeconds=.5;return next;}).ToList();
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
        c.OutSeconds=c.Outgoing==0||c.Outgoing>=6?0:Half(c.TransitionSeconds,c.Duration,clips[i+1].Duration);
        if(c.Incoming>=6){
            c.EdgeFrame=clips[i-1];c.InSeconds=Math.Min(c.InSeconds*2,c.Duration-c.OutSeconds);
        }
    }
    public static double Effective(int kind,double seconds){return kind==3?seconds*.5:seconds;}
    public static double Opacity(Clip c,double pos,out int kind){
        kind=0;double alpha=0,a=Effective(c.Incoming,c.InSeconds),b=Effective(c.Outgoing,c.OutSeconds);
        if(c.Incoming!=0&&a>0&&pos<a){kind=c.Incoming;alpha=1-pos/a;}
        if(c.Outgoing!=0&&b>0&&pos>c.Duration-b){kind=c.Outgoing;alpha=(pos-c.Duration+b)/b;}
        return Math.Max(0,Math.Min(1,alpha));
    }
    public static string Mask(int kind,string depth,bool incoming,string enable="1"){
        string k="clip("+depth+",0,1)",alpha="(("+k+")*("+k+")*(3-2*("+k+")))";
        string visible=kind==4?(incoming?"lt(X,W*(1-"+alpha+"))":"gte(X,W*"+alpha+")"):
            "lt(hypot((X-W/2)/SW,(Y-H/2)/SH),hypot(W/SW,H/SH)*.5*(1-"+alpha+"))";
        return ",format=yuv444p,geq=lum='if("+visible+",lum(X,Y),16)':cb='if("+visible+",cb(X,Y),128)':cr='if("+visible+",cr(X,Y),128)':enable='"+enable+"'";
    }
    // Only the held layer is scaled, rotated or moved. Coordinates are
    // evaluated once per frame rather than by a script for every colour sample.
    public static string Motion(int kind,double seconds,double offset,string held,string incoming,int fps,bool single=false){
        string d=Engine.N(seconds),start=Engine.N(offset);
        string k=single?start:"min(1,(t+"+start+")/"+d+")";
        string u="(("+k+")*("+k+")*(3-2*("+k+")))";
        string fx="format=yuva444p",x="(W-w)/2",y="(H-h)/2";
        if(kind==6||kind==7)x=(kind==6?"-":"")+"W*"+u;
        else{
            if(kind!=10){
                string v=single?u:u.Replace("(t+","(on/"+fps+"+");
                string zoom="(1"+(kind==8?"+.65":kind==9?"-.58":"-.68")+"*"+v+")";
                string cos=kind==11?"cos(1.256637*"+v+")":"1",sin=kind==11?"sin(1.256637*"+v+")":"0";
                fx+=",pad=iw+4:ih+4:2:2:color=black@0,perspective=sense=destination:eval=frame";
                for(int i=0;i<4;i++){
                    string dx=(i%2==0?"-W":"W")+"/2",dy=(i<2?"-H":"H")+"/2";
                    fx+=":x"+i+"='W/2+("+dx+"*"+cos+"-("+dy+"*"+sin+"))*"+zoom+"'"+
                        ":y"+i+"='H/2+("+dx+"*"+sin+"+("+dy+"*"+cos+"))*"+zoom+"'";
                }
                fx+=",crop=iw-4:ih-4:2:2";
            }
            if(single)fx+=",format=rgba,colorchannelmixer=aa="+Engine.N(1-offset*offset*(3-2*offset));
            else fx+=",setpts=PTS+"+start+"/TB,fade=t=out:alpha=1:d="+d+",setpts=PTS-"+start+"/TB";
        }
        return fx+"["+held+"];["+incoming+"]["+held+"]overlay=x='"+x+"':y='"+y+"':eval=frame:format=auto:repeatlast=0:eof_action=pass"+
            (single?"":":enable='lt(t,"+Engine.N(seconds-offset)+")'");
    }
    public static string Filters(Clip c){
        string f="";double a=Effective(c.Incoming,c.InSeconds),b=Effective(c.Outgoing,c.OutSeconds);
        double total=c.FadeTotal>0?c.FadeTotal:c.Duration;
        if(c.FadeOffset>0&&(a>0||b>0))f+=",setpts=PTS+"+Engine.N(c.FadeOffset)+"/TB";
        if(c.Incoming>=6)a=0;
        if(c.Incoming>=4&&a>0)f+=Mask(c.Incoming,"1-T/"+Engine.N(a),true,"lt(t,"+Engine.N(a)+")");
        else if(c.Incoming!=0&&a>0)f+=",fade=t=in:st=0:d="+Engine.N(a)+":color="+(c.Incoming==1?"black":"white");
        if(c.Outgoing>=4&&b>0)f+=Mask(c.Outgoing,"(T-"+Engine.N(total-b)+")/"+Engine.N(b),false,"gt(t,"+Engine.N(total-b)+")");
        else if(c.Outgoing!=0&&b>0)f+=",fade=t=out:st="+Engine.N(Math.Max(0,total-b))+":d="+Engine.N(b)+":color="+(c.Outgoing==1?"black":"white");
        if(c.FadeOffset>0&&(a>0||b>0))f+=",setpts=PTS-STARTPTS";
        return f;
    }
}
// A static image plan always uses the target encoder. Limits are per image.
static class Resolution {
    internal static readonly int[] Long={0,640,1280,1920,2560,3840};
    internal static readonly int[] Short={0,480,720,1080,1440,2160};
    internal static double Fit(int w,int h,int n){
        return n==0?1:Math.Min(1,Math.Min(Long[n]/(double)Math.Max(w,h),Short[n]/(double)Math.Min(w,h)));
    }
    internal static bool Offer(int w,int h,int n){
        int a=Math.Max(w,h),b=Math.Min(w,h);
        return a>=Long[n]&&b>=Short[n]&&(a!=Long[n]||b!=Short[n]);
    }
    internal static string Label(int w,int h,int n,bool video,bool even){
        double k=Fit(w,h,n);
        if(video)k=Math.Max(1,Math.Round(k*Math.Min(w,h)))/Math.Min(w,h);
        int x=(int)Math.Round(w*k,video?MidpointRounding.ToEven:MidpointRounding.AwayFromZero);
        int y=(int)Math.Round(h*k,video?MidpointRounding.ToEven:MidpointRounding.AwayFromZero);
        return (even?Math.Max(2,x&~1):Math.Max(1,x))+"×"+(even?Math.Max(2,y&~1):Math.Max(1,y));
    }
}
sealed class StillExport {
    public int ManualEdge,ManualQuality;
    public bool Lossy;
    static double EdgeScale(Clip c,int edge){return edge<0?Resolution.Fit(c.W,c.H,-edge):edge==0?1:Math.Min(1,edge/(double)Math.Max(c.W,c.H));}
    static int ImageQ(int quality){return Math.Max(1,Math.Min(31,1+(int)Math.Round((100-quality)*.26)));}
    public int Tier; // 0..3 preset, 4 custom, 5 original dimensions
    public long Limit;
    public static bool Supports(string ext){return ext==".jpg"||ext==".png"||ext==".webp";}
    public static bool Image(string path){return Regex.IsMatch(Path.GetExtension(path),@"^\.(png|jpe?g|bmp|tiff?|webp|avif|heic|tga|ico|ppm|pgm|pam|pbm|jp2|jxl|jfif)$",RegexOptions.IgnoreCase);}
    static double Scale(string ext,int tier){
        if(tier>=3)return 1;
        // The selected quality tier has the same base pixel dimensions for every encoder.
        return new[]{.52,.75,.88}[tier];
    }
    static void Encode(string file,string path,string ext,double scale,int q,CancellationToken ct,bool lossy=false,int manualQuality=0){
        string filter="scale=w='max(1,round(iw*"+Engine.N(scale)+"))':h='max(1,round(ih*"+Engine.N(scale)+"))':flags=lanczos";
        string settings=ext==".png"?"-c:v png -compression_level 7 -update 1":
                        ext==".webp"?(lossy?"-c:v libwebp -lossless 0 -quality "+(manualQuality>0?manualQuality:Math.Max(30,100-5*q))+" -compression_level 4":"-c:v libwebp -lossless 1 -compression_level 4"):
                        "-c:v mjpeg -q:v "+q+" -pix_fmt yuvj444p -update 1";
        // Composite alpha on white before making an opaque JPEG.
        if(ext==".jpg")filter="format=rgba,split=2[color][src];[color]lutrgb=r=255:g=255:b=255:a=255[white];[white][src]overlay=format=rgb,"+filter;
        Engine.Run("-filter_threads 2 -threads 2 "+Engine.Input(file)+"-frames:v 1 -an -vf "+Engine.Q(filter)+" -threads 2 "+settings+" "+Engine.Q(path),ct);
        if(!File.Exists(path)||new FileInfo(path).Length==0)throw new IOException("无法写入图片");
    }
    static bool SameFormat(string file,string ext){
        string src=Path.GetExtension(file).ToLowerInvariant();
        return ext==".png"&&src==ext||ext==".jpg"&&(src==".jpg"||src==".jpeg"||src==".jfif");
    }
    static int Quality(int tier){return new[]{7,4,2,1,2,1}[tier];}
    static bool Preset(string file,string path,string ext,int tier,double fraction,CancellationToken ct,bool lossy=false){
        Encode(file,path,ext,Scale(ext,tier)*fraction,Quality(tier),ct,lossy);
        if(tier>=3||fraction<1)return false;
        long actual=new FileInfo(path).Length;
        if(SameFormat(file,ext)){
            if(new FileInfo(file).Length>actual)return false;
            ct.ThrowIfCancellationRequested();File.Copy(file,path,true);return true;
        }
        if(tier!=2&&actual>16384)return false;
        string full=path+".full"+ext;
        try{
            Encode(file,full,ext,1,Quality(3),ct,lossy);
            if(new FileInfo(full).Length>actual)return false;
            File.Copy(full,path,true);return true;
        }finally{File.Delete(full);}
    }
    public static string Preview(string file,string ext,int tier,CancellationToken ct,bool lossy=false,int edge=0,int quality=0){
        var clip=Engine.Probe(file,ct);
        double scale=Scale(ext,tier)*EdgeScale(clip,edge);
        int w=Math.Max(1,(int)Math.Round(clip.W*scale,MidpointRounding.AwayFromZero)),h=Math.Max(1,(int)Math.Round(clip.H*scale,MidpointRounding.AwayFromZero));
        long size;bool estimated=false;
        if((tier==3||tier==5)&&edge==0&&quality==0&&SameFormat(file,ext))size=new FileInfo(file).Length;
        else{
            string path=Path.Combine(Path.GetTempPath(),"fc-estimate-"+Guid.NewGuid().ToString("N")+ext);
            try{
                double fraction=Math.Min(1,Math.Sqrt(4000000/(w*(double)h)));
                if(tier==5&&(edge!=0||quality>0))Encode(file,path,ext,scale*fraction,quality>0?ImageQ(quality):1,ct,lossy,quality);
                else if(Preset(file,path,ext,tier,fraction,ct,lossy)){w=clip.W;h=clip.H;}
                estimated=fraction<1;size=(long)Math.Round(new FileInfo(path).Length/Math.Pow(fraction,ext==".jpg"?1.64:1.74));
            }finally{File.Delete(path);}
        }
        return w+" × "+h+"  ·  "+(estimated?"约 ":"")+(size<1000000?(size/1000.0).ToString("0.00",Engine.Inv)+" KB":(size/1e6).ToString("0.00",Engine.Inv)+"M");
    }
    public void Save(string file,string path,CancellationToken ct){
        var ext=Path.GetExtension(path).ToLowerInvariant();
        if(ext==".jpeg"||ext==".jfif")ext=".jpg";
        if(!Supports(ext)||Tier<0||Tier>5||Tier==4&&Limit<1000)throw new IOException("请检查图片参数");
        if(string.Equals(Path.GetFullPath(file),Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase))throw new IOException("不能覆盖源文件");
        Engine.Atomic(path,tmp=>{
            ct.ThrowIfCancellationRequested();
            if(Tier==5&&(ManualEdge!=0||ManualQuality>0)){
                double ratio=ManualEdge!=0?EdgeScale(Engine.Probe(file,ct),ManualEdge):1;
                Encode(file,tmp,ext,ratio,ManualQuality>0?ImageQ(ManualQuality):1,ct,Lossy,ManualQuality);return;
            }
            if(SameFormat(file,ext)&&(Tier==3||Tier==5||Tier==4&&new FileInfo(file).Length<=Limit)){File.Copy(file,tmp);return;}
            double scale=Scale(ext,Tier),low=0,high=1;
            int q=Quality(Tier);
            if(Tier!=4){Preset(file,tmp,ext,Tier,1,ct,Lossy);return;}
            string trial=tmp+".trial"+ext;
            try{
                // All passes read the original. Keep the largest passing dimensions and never write an oversize result.
                for(int pass=0;pass<9;pass++){
                    ct.ThrowIfCancellationRequested();
                    Encode(file,trial,ext,scale,q,ct,Lossy);
                    long size=new FileInfo(trial).Length;
                    if(size<=Limit){
                        File.Copy(trial,tmp,true);low=scale;
                        if(scale>=.99999||size>=Limit*.94||high-low<.002)break;
                    }else{
                        if((ext==".jpg"||Lossy)&&scale==1&&q<6){q+=2;continue;}
                        high=scale;
                    }
                    double next=scale*Math.Pow(.95*Limit/size,.56);
                    if(low>0)next=Math.Max(low+(high-low)*.20,Math.Min(next,high-(high-low)*.14));
                    else next=Math.Min(high*.93,next);
                    scale=Math.Max(.00001,next);
                }
                ct.ThrowIfCancellationRequested();
                if(!File.Exists(tmp))throw new IOException("图片无法压到指定大小，请提高上限");
            }finally{File.Delete(trial);}
        });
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
        bool gif=ext==".gif",photo=Regex.IsMatch(ext,@"^\.(png|jpe?g|bmp|tiff?|webp|avif|heic|tga|ico|ppm|pgm|pam|pbm|jp2|jxl|jfif)$");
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
            case 5:return "-c:v libaom-av1 -cpu-used 7 -row-mt 1 -threads 6 -crf 27 -b:v 0";
            case 3:return "-c:v libx265 -crf 19 -preset medium -tag:v hvc1";
            default:return "-c:v libx264 -crf 18 -preset veryfast";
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
    static int GifFrameRate(Project p){return Math.Min(50,p.Frequency);}
    static int GifFrames(double seconds,int fps){return Math.Max(1,(int)Math.Round(seconds*fps,MidpointRounding.AwayFromZero));}
    static string GifClock(int fps,double seconds){
        int count=GifFrames(seconds,fps);
        // Re-establish an exact frame grid after palette framesync. Pad only the tail,
        // then cap the output to the requested count; preserve all existing frames.
        return ",settb=1/"+fps+",setpts=N,tpad=stop_mode=clone:stop="+count+",trim=end_frame="+count+
            ",settb=1/100,setpts=round(N*100/"+fps+")";
    }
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
    // Blend in the cropped, rotated clip's own coordinate system. Repeated labels
    // are consumed locally, before any padding, captions or transition layers.
    internal static string Spots(Clip c,int width,int height,bool square=false){
        if(!c.Masked)return "";
        double scale=Math.Min((double)width/c.OutW,(double)height/c.OutH);
        double side=Math.Min(c.OutW,c.OutH)*scale;
        Spot v=c.Blur;
        string xx="X-W*"+N(v.X),yy="Y-H*"+N(v.Y);
        string d=(square?"max(abs("+xx+"),abs("+yy+"))":"hypot("+xx+","+yy+")")+"/(min(W,H)*"+N(v.R)+")";
        string mix="A+(B-A)*clip(("+d+"-1)/.12,0,1)";
        return ",format=yuva444p,split=2[clean][work];[work]gblur=sigma="+N(Math.Max(1,side*(.005+.00035*v.Power)*.54))+
                ":steps=2[filtered];[clean][filtered]blend=all_expr='"+mix+"'";
    }
    static string UnionExpr(List<string> terms,int start,int count){
        if(count==0)return "0";if(count==1)return terms[start];int k=count/2;return "max("+UnionExpr(terms,start,k)+","+UnionExpr(terms,start+k,count-k)+")";
    }
    internal static string BrushExpr(Spot a){
        if(!a.Drawn)return "0";var terms=new List<string>();string r="(min(W,H)*"+N(a.R)+")";
        double ax=0,ay=0;
        for(int i=0;i<a.Brush.Length;i+=2){double bx=a.X+a.Brush[i],by=a.Y+a.Brush[i+1];if(i==0){ax=bx;ay=by;}
            double dx=bx-ax,dy=by-ay;
            string bounds="between(X,W*"+N(Math.Min(ax,bx))+"-"+r+",W*"+N(Math.Max(ax,bx))+"+"+r+")*between(Y,H*"+N(Math.Min(ay,by))+"-"+r+",H*"+N(Math.Max(ay,by))+"+"+r+")";
            if(Math.Abs(dx)>1e-9&&Math.Abs(dy)>1e-9)bounds+="*lte(abs((X-W*"+N(ax)+")*H*"+N(dy)+"-(Y-H*"+N(ay)+")*W*"+N(dx)+"),"+r+"*(W*"+N(Math.Abs(dx))+"+H*"+N(Math.Abs(dy))+"))";
            terms.Add(bounds);ax=bx;ay=by;
        }return UnionExpr(terms,0,terms.Count);
    }
    internal static string Regions(List<RegionCue> items,int w,int h,double start,double duration){
        var fx=new StringBuilder();
        foreach(var z in items.OrderBy(v=>v.Start)){
            if(z.Start>=start+duration||z.End<=start||z.Kind==6&&!z.Area.Drawn)continue;
            var v=z.Area;int block=Math.Max(2,Math.Min(1024,(int)Math.Round(Math.Min(w,h)*(.012+.00068*v.Power))));
            string x="(X-W*"+N(v.X)+")",y="(Y-H*"+N(v.Y)+")",r="(min(W,H)*"+N(v.R)+")";
            string inside=z.Kind==6?BrushExpr(v):z.Kind==1?"lte(hypot("+x+","+y+"),"+r+")":"lte(abs("+x+"),"+r+")*lte(abs("+y+"),"+r+(z.Kind==3?"*.4":"")+")";
            string enable="gte(t,"+N(z.Start-start)+")*lt(t,"+N(z.End-start)+")";
            if(z.IsBlur){
                string distance=(z.Kind==4?"hypot("+x+","+y+")":"max(abs("+x+"),abs("+y+"))")+"/"+r;
                string mix="A+(B-A)*clip(("+distance+"-1)/.12,0,1)";
                fx.Append(",format=yuva444p,split=2[plain][pix];[pix]gblur=sigma="+N(Math.Max(1,Math.Min(w,h)*(.005+.00035*v.Power)*.54))+":steps=2[blocks];[plain][blocks]blend=all_expr='"+mix+"':enable='"+enable+"'");
            }else fx.Append(",format=yuva444p,split=2[plain][pix];[pix]pixelize=w="+block+":h="+block+"[blocks];[plain][blocks]blend=all_expr='if("+inside+",B,A)':enable='"+enable+"'");
        }
        return fx.ToString();
    }
    internal static string ColorFilter(Clip c){
        string adjust=c.Brightness==0&&c.Contrast==100&&c.Saturation==100?"":",eq=brightness="+N(c.Brightness/100.0)+":contrast="+N(c.Contrast/100.0)+":saturation="+N(c.Saturation/100.0);
        if(c.Exposure!=0){
            string g="val*"+N(Math.Pow(2,c.Exposure/50.0));
            adjust=",lutrgb=r='"+g+"':g='"+g+"':b='"+g+"'"+adjust;
        }
        return adjust+Warm(c.Temperature)+SharpFilter(c.Sharpness);
    }
    internal static void RenderPhoto(Clip c,Spot pixels,string output,int edge,CancellationToken ct,int blurKind=0,int pixelKind=2,List<Caption> titles=null,List<RegionCue> masks=null){
        double scale=edge==0?1:Math.Min(1,edge/(double)Math.Max(c.OutW,c.OutH));
        int w=Math.Max(1,(int)Math.Round(c.OutW*scale)),h=Math.Max(1,(int)Math.Round(c.OutH*scale));
        string filter=c.Transform+(scale<1?",scale="+w+":"+h+":flags=lanczos":"")+ColorFilter(c)+Spots(c,w,h,blurKind==4);
        if(masks!=null)filter+=Regions(masks,w,h,0,1);else if(pixels.Power>0)filter+=Regions(new List<RegionCue>{new RegionCue{Kind=pixelKind,Start=0,End=1,Area=pixels}},w,h,0,1);
        string ass=null,filterFile=null;
        try{
            if(titles!=null&&titles.Count>0){
                ass=Path.Combine(Path.GetTempPath(),"photo-text-"+Guid.NewGuid().ToString("N")+".ass");
                var p=new Project{Titles=titles};
                if(WriteCaptions(p,ass,w,h,0,1))filter+=",format=rgba,setpts=PTS-STARTPTS,"+AssPath(ass)+":alpha=1";
            }
            filterFile=Path.Combine(Path.GetTempPath(),"photo-filter-"+Guid.NewGuid().ToString("N")+".txt");File.WriteAllText(filterFile,filter+",setsar=1",new UTF8Encoding(false));
            Run("-filter_threads 2 "+Input(c.FileName)+"-filter_script:v "+Q(filterFile)+" -frames:v 1 -an -threads 2 -pix_fmt rgba -update 1 "+Q(output),ct);
        }finally{if(ass!=null)File.Delete(ass);if(filterFile!=null)File.Delete(filterFile);}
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
            int lines=t.DisplayText.Count(ch=>ch=='\n')+1;
            if(t.Vertical)font=Math.Min(font,h*.88/(1.2*lines));
            if(t.X==.5&&t.Y==.86){
                stack.RemoveAll(earlier=>earlier.End<=t.Start);
                foreach(var earlier in stack)cy-=Math.Min(w,h)*earlier.Scale*(1.18*(1+earlier.DisplayText.Count(ch=>ch=='\n'))+.24);
                stack.Add(t);
            }
            double padY=Math.Min(h*.5,font*(.59*lines+.15));
            cy=Math.Max(padY,Math.Min(h-padY,cy));
            double max=0,lineWidth=0;
            foreach(char ch in t.DisplayText){
                if(ch=='\n'){max=Math.Max(max,lineWidth);lineWidth=0;}
                else lineWidth+=ch<128?.55:1.0;
            }
            double padX=Math.Min(w*.47,font*(.15+Math.Max(max,lineWidth)*.5));
            cx=Math.Max(padX,Math.Min(w-padX,cx));
            string body=t.DisplayText.Replace("\\","＼").Replace("{","｛").Replace("}","｝").Replace("\r","").Replace("\n",@"\N");
            for(int pass=t.Box?1:0;pass>=0;pass--){
            if(pass==0&&t.Box&&!t.Outline)break;
            data.Append("Dialogue: "+(pass==1?0:1)+","+AssTime(a)+","+AssTime(Math.Max(a+.01,b))+",S"+pass+",,0,0,0,,{"+
                @"\an5\pos("+N(Math.Round(cx))+","+N(Math.Round(cy))+@")\fn"+Caption.Fonts[t.Face]+
                @"\fs"+N(Math.Max(1,Math.Round(font)))+@"\b"+(t.Bold?"1":"0")+@"\c&H"+bgr+@"&\3c&H"+(t.Color==5?"FFFFFF":"000000")+
                @"&\3a&H"+(pass==1?"55":"10")+@"&\bord"+N(pass==1?font*.16:t.Outline?Math.Max(.5,font*.045):0)+"}"+body+"\n");
            }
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
        string fx=Regions(p.Regions,w,h,start,duration);
        if(fx.Length!=0){g.Append(";[base]null"+fx+"[masked]");src="masked";}
        if(q!=null&&q.Start<start+duration&&q.End>start){
            double left,top,iw,ih;q.Bounds(w,h,out left,out top,out iw,out ih);
            double a=Math.Max(0,q.Start-start),b=Math.Min(duration,q.End-start),offset=q.Offset+Math.Max(0,start-q.Start);
            if(!q.Source.Photo)args.Append((q.Source.Gif?"-ignore_loop 1 ":"")+"-ss "+N(offset)+" -t "+N(Math.Max(.08,b-a))+" ");
            args.Append("-threads 2 "+Input(q.Source.FileName));
            g.Append(";["+inputs+":v:0]scale="+Math.Max(2,(int)Math.Round(iw))+":"+Math.Max(2,(int)Math.Round(ih))+":flags=bicubic,setsar=1,settb=AVTB,setpts=PTS-STARTPTS+"+N(a)+"/TB[inset]");
            g.Append(";["+src+"][inset]overlay=x="+(int)left+":y="+(int)top+":eof_action=repeat:enable='gte(t,"+N(a)+")*lt(t,"+N(b)+")'[composite]");
            inputs++;src="composite";
        }
        bool words=WriteCaptions(p,ass,w,h,start,duration);
        g.Append(";["+src+"]"+(words?AssPath(ass):"null")+"[cfr]");
        return inputs;
    }
    static string EdgeInput(Clip edge){
        double offset=edge.Reverse?edge.Start:Math.Max(edge.Start,edge.Start+edge.Length-1.1/edge.Fps);
        return (edge.Photo?"":(edge.Gif?"-ignore_loop 1 ":"")+"-ss "+N(offset)+" ")+"-threads 1 "+Input(edge.FileName);
    }
    static string Hold(Project p,Clip edge,int w,int h,int fps,double span){
        return edge.Transform+",scale="+w+":"+h+":force_original_aspect_ratio=decrease:flags=lanczos"+Spots(edge,w,h)+",pad="+w+":"+h+":(ow-iw)/2:(oh-ih)/2,setsar=1"+
            ColorFilter(edge)+",loop=loop="+(2+(int)Math.Ceiling(fps*span))+":size=1:start=0,settb=AVTB,setpts=N/("+fps+"*TB)"+
            ",format=yuv444p,fps="+fps;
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
            var args=new StringBuilder("-filter_complex_threads 1 ");
            int motion=0;double depth=0;var graph=new StringBuilder("[0:v:0]");
            if(album!=null){args.Append(Input(album));graph.Append("null");}
            else{
                var effect=clip.Clone();BoundaryEffect.Resolve(p.Clips,i,effect);
                int kind;double alpha=BoundaryEffect.Opacity(effect,local,out kind);
                if(!clip.Photo)args.Append((clip.Gif?"-ignore_loop 1 ":"")+"-ss "+N(Math.Max(0,Math.Min(clip.At(local),clip.Original-1/clip.Fps)))+" ");
                args.Append(Input(clip.FileName));graph.Append(clip.Transform+ColorFilter(clip)+Spots(clip,clip.OutW,clip.OutH));
                if(alpha>0&&kind>=6){motion=kind;depth=alpha;}
                else if(t>=p.VideoDuration)graph.Append(",drawbox=c=black:t=fill");
                else if(alpha>0&&kind>=4)graph.Append(BoundaryEffect.Mask(kind,N(alpha),local<effect.InSeconds));
                else if(alpha>0)graph.Append(",drawbox=c="+(kind==1?"black":"white")+"@"+N(alpha)+":t=fill");
            }
            graph.Append(",scale="+w+":"+h+":force_original_aspect_ratio=decrease,pad="+w+":"+h+":(ow-iw)/2:(oh-ih)/2,setsar=1,setpts=PTS-STARTPTS[base]");
            if(motion!=0){
                var before=p.Clips[i-1];args.Append(EdgeInput(before));graph.Replace("[base]","[shot]");
                graph.Append(";[1:v]"+Hold(p,before,w,h,30,.1)+","+
                    BoundaryEffect.Motion(motion,1,1-depth,"hold","shot",30,true)+"[base]");
            }
            if(album==null)Layers(p,args,graph,motion==0?1:2,w,h,t,.08,Path.Combine(root,"cover.ass"));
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
        int count=clips.Count;var heldInputs=new StringBuilder();
        string fmt=gif?"bgra":"yuv420p";
        for(int i=0;i<clips.Count;i++){
            var c=clips[i];args.Append(Source(c));
            string span=N(c.Duration);
            // Scale the photo once. tpad repeats references to the scaled frame.
            graph.Append("["+i+":v:0]"+c.Transform+",scale="+w+":"+h+":force_original_aspect_ratio=decrease:flags=lanczos"+Spots(c,w,h)+","+
               "format="+fmt+",pad="+w+":"+h+":(ow-iw)/2:(oh-ih)/2:color=black,setsar=1,"+
               (c.Reverse&&!c.Photo?"reverse,":"")+"settb=AVTB,setpts=(PTS-STARTPTS)/"+N(c.Rate)+
               (c.Photo?",loop=loop=-1:size=1:start=0,setpts=N/("+fps+"*TB)":"")+
               ",tpad=stop_mode=clone:stop_duration="+span+",fps="+fps+":round=near,trim=duration="+span+",setpts=PTS-STARTPTS"+ColorFilter(c)+BoundaryEffect.Filters(c));
            if(c.Incoming>=6&&c.EdgeFrame!=null&&c.InSeconds>c.FadeOffset){
                heldInputs.Append(EdgeInput(c.EdgeFrame));
                graph.Append(",format=yuv444p[next"+i+"];["+(count++)+":v:0]"+
                    Hold(p,c.EdgeFrame,w,h,fps,c.InSeconds)+","+
                    BoundaryEffect.Motion(c.Incoming,c.InSeconds,c.FadeOffset,"edge"+i,"next"+i,fps)+
                    ",trim=duration="+span+",settb=AVTB,setpts=PTS-STARTPTS");
            }
            graph.Append(",format="+fmt+(gif?",settb=1/"+fps+",setpts=N":"")+"[v"+i+"];");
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
        if(gif)graph.Append(";[vid]fps="+fps+",tpad=stop_mode=clone:stop="+GifFrames(duration,fps)+",trim=end_frame="+GifFrames(duration,fps)+",settb=1/"+fps+",setpts=N[base]");
        else graph.Append(";[vid]tpad=stop_mode=clone:stop_duration=0.25,fps="+fps+",trim=end_frame="+GifFrames(duration,fps)+",setpts=N[base]");
        args.Append(heldInputs);int inputs=Layers(p,args,graph,count,w,h,start,duration,ass);
        string map=" -map [cfr] ";
        if(gif&&!partial){
            // Per-frame palettes avoid buffering a whole film during palette generation.
            graph.Append(";[cfr]split[g0][g1];[g0]palettegen=stats_mode=single:reserve_transparent=1[pal];[g1][pal]paletteuse=new=1:dither=sierra2_4a"+GifClock(fps,duration)+"[out]");
            map=" -map [out] ";
        }
        if(audio){
            if(!string.IsNullOrEmpty(music)){
                args.Append(LoopMusic(p));
                graph.Append(";["+inputs+":a:0]"+MusicStart(p)+"aresample=48000,atrim=duration="+N(duration)+",asetpts=PTS-STARTPTS,volume="+N(gain)+"[bg];[aud][bg]amix=inputs=2:duration=first:normalize=0,alimiter=limit=0.97:latency=1[mix]");
                map+=" -map [mix] ";
            }else map+=" -map [aud] ";
        }
        string codec=partial?(gif?"-c:v ffv1 -level 3 -threads 4 ":encoder+" -pix_fmt yuv420p ")+(audio?"-c:a pcm_s16le":"-an"):
            gif?GifMux(duration,fps):encoder+" -pix_fmt yuv420p -movflags +faststart "+(audio?"-c:a aac -b:a "+(p.AudioRate>0?p.AudioRate:224000):"-an");
        string script=Path.GetTempFileName();
        try{
            File.WriteAllText(script,graph.ToString(),new UTF8Encoding(false));
            Run(args+"-filter_complex_script "+Q(script)+map+codec+(gif?" -fps_mode passthrough ":" -fps_mode cfr -r "+fps+" -t "+N(duration)+" ")+Q(output),ct,progress,duration);
        }finally{File.Delete(script);}
        }finally{File.Delete(ass);}
    }
    static void Render(Project p,string output,string work,bool gif,CancellationToken ct,Action<double> progress){
        var first=p.Clips[0];int w=first.OutW,h=first.OutH;
        int bound=p.Bound;
        if(bound>0){double k=(double)bound/Math.Min(w,h);w=(int)Math.Round(w*k);h=(int)Math.Round(h*k);}
        if(!gif){w=Math.Max(2,w&~1);h=Math.Max(2,h&~1);}
        if((long)w*h>40000000)throw new IOException("画布过大，请降低输出尺寸");
        int fps=gif?GifFrameRate(p):p.Frequency;
        bool sound=!gif&&(p.Clips.Any(c=>c.Audio&&c.Volume>0)||!string.IsNullOrEmpty(p.Music));
        string codec=gif?"":p.Quality==4?Hardware(ct):Encoder(p.Quality);
        if(!gif&&p.Bitrate>0){
            string rate=p.Bitrate.ToString(Inv);
            codec=(p.Quality==5?"-c:v libaom-av1 -cpu-used 7 -row-mt 1 -threads 6":p.Quality==3?"-c:v libx265 -preset fast -tag:v hvc1 -x265-params strict-cbr=1":"-c:v libx264 -preset veryfast -x264-params nal-hrd=cbr:force-cfr=1")+
                " -b:v "+rate+" -minrate "+rate+" -maxrate "+rate+" -bufsize "+(p.Bitrate*2);
        }
        var parts=new List<Clip>();
        for(int i=0;i<p.Clips.Count;i++){
            Clip c=p.Clips[i].Clone();BoundaryEffect.Resolve(p.Clips,i,c);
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
        var manifest=new StringBuilder();double done=0,total=gif?p.VideoDuration:p.Duration;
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
        if(gif)cmd+="-filter_complex \"[0:v]settb=AVTB,setpts=N/("+fps+"*TB),fps="+fps+",tpad=stop_mode=clone:stop="+GifFrames(total,fps)+",trim=end_frame="+GifFrames(total,fps)+",split[a][b];[a]palettegen=stats_mode=single[p];[b][p]paletteuse=new=1:dither=sierra2_4a"+GifClock(fps,total)+"\" -an "+GifMux(total,fps)+" ";
        else{
            if(!string.IsNullOrEmpty(p.Music))cmd+=LoopMusic(p)+"-filter_complex \"[1:a]"+MusicStart(p)+"volume="+N(p.Gain)+"[bg];[0:a][bg]amix=inputs=2:duration=first:normalize=0,alimiter=limit=0.97:latency=1[m]\" -map 0:v -map [m] ";
            cmd+="-c:v copy "+(p.Quality==3?"-tag:v hvc1 ":"")+(sound?"-c:a aac -b:a "+(p.AudioRate>0?p.AudioRate:224000)+" ":"-an ")+"-movflags +faststart ";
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
                a.Rate==c.Rate&&a.Detached==c.Detached&&a.Volume==c.Volume&&a.Rotation==c.Rotation&&a.Mirror==c.Mirror&&a.MirrorVertical==c.MirrorVertical&&
                a.Left==c.Left&&a.Top==c.Top&&a.Right==c.Right&&a.Bottom==c.Bottom&&a.SameColor(c)&&a.SameSpots(c)){
                a.Length=c.Start+c.Length-a.Start;
                if(a.Start==0&&Math.Abs(a.Length-a.Original)<.0000005)a.Length=a.Original;
                a.Transition=c.Transition;a.TransitionSeconds=c.TransitionSeconds;
            }else outClips.Add(c);
        }
        p.Clips=outClips;return p;
    }
    static string LoopMusic(Project p){
        return "-stream_loop -1 "+Input(p.Music);
    }
    static string MusicStart(Project p){
        return p.MusicOffset>0?"atrim=start="+N(p.MusicOffset)+",asetpts=PTS-STARTPTS,":"";
    }
    static void AudioOnly(Project p,Clip c,string tmp,CancellationToken ct,Action<double> progress){
        string cmd=Input(c.FileName),duration=N(c.Original);
        bool original=c.Audio&&c.Volume>0,bg=!string.IsNullOrEmpty(p.Music)&&p.Gain>0;
        if(bg)cmd+=LoopMusic(p);
        if(original||bg){
            string fmt="aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo,apad,atrim=duration="+duration+",asetpts=PTS-STARTPTS,volume=";
            string fx=(original?"[0:a:0]"+fmt+N(c.Volume)+"[main];":"")+(bg?"[1:a:0]"+MusicStart(p)+fmt+N(p.Gain)+"[bg];":"");
            fx+=(original&&bg?"[main][bg]amix=inputs=2:duration=first:normalize=0,":original?"[main]":"[bg]")+"alimiter=limit=0.97:latency=1[mix]";
            cmd+="-filter_complex "+Q(fx)+" -map 0:v:0 -map [mix] -c:a aac -b:a 224k ";
        }else cmd+="-map 0:v:0 -an ";
        Run(cmd+"-c:v copy -movflags +faststart -t "+duration+" "+Q(tmp),ct,progress,c.Original);
    }
    static void MixDetached(Project p,string path,CancellationToken ct,Action<double> progress){
        Atomic(path,tmp=>{
            string silent=tmp+".base.mp4",script=Path.GetTempFileName(),black=tmp+".tail.ppm";
            try{
                Project basic=p.Clone();basic.Tracks.Clear();
                // Put the silent tail through the existing graph, including
                // captions and overlays. The final audio mix can still copy video.
                double tail=p.Duration-p.VideoDuration;
                if(tail>.00001){
                    File.WriteAllBytes(black,Encoding.ASCII.GetBytes("P6\n2 2\n255\n").Concat(new byte[12]).ToArray());
                    basic.Clips.Add(new Clip{FileName=black,Photo=true,W=2,H=2,Length=tail,Original=tail});
                }
                Export(basic,silent,ct,x=>progress(.85*x));
                StringBuilder inputs=new StringBuilder(Input(silent)),filters=new StringBuilder();
                string length=N(p.Duration);
                bool sound=HasAudio(silent,ct);
                filters.Append(sound?"[0:a:0]aresample=48000,aformat=channel_layouts=stereo,apad,atrim=duration="+length+"[mix0]":
                    "anullsrc=r=48000:cl=stereo,atrim=duration="+length+"[mix0]");
                int n=0;
                foreach(var t in p.Tracks){
                    t.Validate();if(t.At>=p.Duration||t.Volume<=0)continue;
                    inputs.Append("-ss "+N(t.From)+" -t "+N(t.Length)+" "+Input(t.File));n++;
                    filters.Append(";["+n+":a:0]aresample=48000,aformat=channel_layouts=stereo,atrim=duration="+N(t.Length)+
                        (t.Reverse?",areverse":"")+",asetpts=PTS-STARTPTS"+Tempo(t.Rate)+",volume="+N(t.Volume)+
                        ",adelay="+Math.Round(t.At*48000)+"S:all=1[mix"+n+"]");
                }
                filters.Append(";");
                for(int i=0;i<=n;i++)filters.Append("[mix"+i+"]");
                filters.Append("amix=inputs="+(n+1)+":duration=first:normalize=0,alimiter=limit=0.97:latency=1[final]");
                File.WriteAllText(script,filters.ToString(),new UTF8Encoding(false));
                Run(inputs+"-filter_complex_script "+Q(script)+" -map 0:v:0 -map [final] -c:v copy -c:a aac -b:a "+p.AudioRate+
                    " -movflags +faststart -t "+length+" "+Q(tmp),ct,x=>progress(.85+.15*x),p.Duration);
            }finally{File.Delete(silent);File.Delete(script);File.Delete(black);}
        });
    }
    public static void ZipFiles(IEnumerable<string> files,string destination,CancellationToken ct,long limit=0){
        Atomic(destination,temp=>{
            using(var zip=new ZipArchive(File.Create(temp),ZipArchiveMode.Create)){
                var buffer=new byte[131072];
                foreach(var file in files){
                    ct.ThrowIfCancellationRequested();
                    using(var input=File.OpenRead(file))
                    using(var output=zip.CreateEntry(Path.GetFileName(file),CompressionLevel.Fastest).Open()){
                        int n;while((n=input.Read(buffer,0,buffer.Length))>0){ct.ThrowIfCancellationRequested();output.Write(buffer,0,n);}
                    }
                }
            }
            if(limit>0&&new FileInfo(temp).Length>limit)throw new IOException("ZIP 超出目标大小");
        });
    }
    public static void Deliver(Project source,string path,bool zip,CancellationToken ct,Action<double> progress){
        if(source.Clips.Any(c=>String.Equals(c.FileName,path,StringComparison.OrdinalIgnoreCase))||
            source.Tracks.Any(c=>String.Equals(c.File,path,StringComparison.OrdinalIgnoreCase))||
            String.Equals(source.Music,path,StringComparison.OrdinalIgnoreCase)||
            source.Pip!=null&&String.Equals(source.Pip.Source.FileName,path,StringComparison.OrdinalIgnoreCase))throw new IOException("不能覆盖源文件");
        // Export already replaces the destination atomically. Avoid a second
        // full-length disk copy when no archive or size calibration is needed.
        if(!zip&&source.Target==0){Export(source,path,ct,progress);return;}
        string root=Path.Combine(Path.GetTempPath(),"fc-size-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try{
            Project p=source.Clone();long limit=p.Target;
            if(p.OriginalTier&&limit>0&&!p.AsGif&&p.Clips.Count==1&&p.Repeat==1&&p.Quality==0){
                var clip=p.Clips[0];var reference=p.Clone();reference.Plan(limit,3);
                if(clip.H264&&clip.Intact&&clip.Audio==p.Sound&&p.Tracks.Count==0&&!p.Layers&&p.Poster==null&&
                   p.Sharpness==0&&string.IsNullOrEmpty(p.Music)&&p.Edge==reference.Edge&&Math.Abs(p.Bitrate-reference.Bitrate)<=501&&
                   Math.Abs(p.Frequency-clip.Fps)<.01&&Path.GetExtension(clip.FileName).Equals(".mp4",StringComparison.OrdinalIgnoreCase)&&
                   new FileInfo(clip.FileName).Length==limit){
                    p.Target=p.Bitrate=p.Edge=0;limit=0;
                }
            }
            string ext=p.AsGif?".gif":".mp4";
            string movie=Path.Combine(root,Path.GetFileNameWithoutExtension(path)+ext);
            string output=zip?Path.Combine(root,"archive.zip"):movie;
            string best=Path.Combine(root,"candidate.bin");
            double seconds=p.Duration*p.Repeat;
            if(limit>0&&!p.AsGif){
                if(p.Bitrate==0){
                    int edge=p.Edge,size=p.Size,fps=p.FrameRate;
                    p.Plan(limit);p.Edge=edge;p.Size=size;p.FrameRate=fps;
                }
                if(seconds*(100000+p.AudioRate)/8>limit*1.01)throw new IOException("目标过小，请提高文件大小");
            }
            for(int pass=0;pass<(limit>0?4:1);pass++){
                ct.ThrowIfCancellationRequested();
                Export(p,movie,ct,progress);
                if(zip)ZipFiles(new[]{movie},output,ct);
                long size=new FileInfo(output).Length;
                if(limit==0||size<=(p.AdaptiveTier==0?limit:limit+limit/100)){
                    if(!File.Exists(best)||new FileInfo(best).Length<size){File.Delete(best);File.Move(output,best);}
                    if(p.AdaptiveTier==0||size>=limit*.9)break;
                }
                if(p.AsGif){
                    int prev=p.Edge;
                    p.Edge=Math.Max(32,Math.Min(Math.Min(p.Clips[0].OutW,p.Clips[0].OutH),(int)(p.Bound*Math.Sqrt(limit*.94/size))));
                    if(prev==p.Edge)break;
                }else{
                    double fixedBytes=p.AudioRate*seconds/8+(p.Poster?.Length??0);
                    int prev=p.Bitrate;
                    p.Bitrate=(int)Math.Max(100000,Math.Min(120000000,prev*Math.Max(.1,Math.Min(2.2,(limit*.963-fixedBytes)/Math.Max(1,size-fixedBytes)))));
                    if(p.Bitrate==prev)break;
                }
            }
            if(!File.Exists(best))throw new IOException("目标太小，无法在限制内导出。请提高目标大小。");
            ct.ThrowIfCancellationRequested();
            Atomic(path,tmp=>File.Copy(best,tmp));
        }finally{try{Directory.Delete(root,true);}catch(IOException){}}
    }
    public static void Export(Project p,string path,CancellationToken ct,Action<double> progress){
        if(p.Clips.Count==0)throw new IOException("请先添加素材");
        if(p.Repeat<1||p.Repeat>100)throw new IOException("重复次数超出范围");
        foreach(var c in p.Clips){c.Validate();Local(c.FileName);}
        if(p.Clips.Any(c=>string.Equals(c.FileName,path,StringComparison.OrdinalIgnoreCase))||string.Equals(p.Music,path,StringComparison.OrdinalIgnoreCase))throw new IOException("请另存为新文件");
        p=JoinCuts(p);
        bool gif=Path.GetExtension(path).ToLowerInvariant()==".gif";var a=p.Clips[0];
        bool intact=!p.Layers&&p.Clips.Count==1&&a.VideoIntact&&p.Fps==0&&p.Size==0&&p.Edge==0&&p.Bitrate==0&&p.Sharpness==0&&
            (p.FrameRate==0||Math.Abs(p.FrameRate-a.Fps)<.01);
        if(p.Tracks.Any(t=>String.Equals(t.File,path,StringComparison.OrdinalIgnoreCase)))throw new IOException("不能覆盖原声音轨");
        if(!gif&&p.Tracks.Count>0&&p.Repeat==1&&p.Poster==null){MixDetached(p,path,ct,progress);return;}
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
            if(gif&&!p.Layers&&a.Gif&&p.FrameRate==0&&p.Edge==0&&p.Fps==0&&p.Size==0&&p.Sharpness==0&&p.Clips.All(c=>c.Intact&&string.Equals(c.FileName,a.FileName,StringComparison.OrdinalIgnoreCase))){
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
                if(gif){
                    int fps=GifFrameRate(p);
                    GifBlocks.ProcessFile(target,tmp,p.Repeat,p.Forever,ct,fps,GifFrames(p.VideoDuration,fps));
                }
                ct.ThrowIfCancellationRequested();
            }finally{try{Directory.Delete(work,true);}catch(IOException){}}
        });progress(1);
    }
    // Also exercised by --check on the Windows runner.
    static void RecordCheck(string root,string video,string photo,CancellationToken ct){
        string copy=Path.Combine(root,"原片.mp4"),still=Path.Combine(root,"图层.png");
        File.Copy(video,copy);File.Copy(photo,still);
        var c=Engine.Probe(copy,ct);
        var p=new Project{Playhead=.33,Clips={c},Music=copy,Pip=new Inset{Source=Engine.Probe(still,ct),Start=.1,End=1.2},
            Tracks={new Detached{File=copy,Original=c.Original,Length=1.2}},Poster=new byte[]{1,2,3}};
        var a=new EditArchive(Path.Combine(root,"records"));
        if(a.Days!=45)throw new IOException("默认保留期异常");
        a.Days=7;
        string path=a.Store(p,ct);File.Delete(copy);File.Delete(still);
        var restored=Project.Load(path);
        if(!restored.Poster.SequenceEqual(p.Poster)||restored.Playhead!=p.Playhead||restored.Tracks[0].File!=restored.Music||
           !File.ReadAllBytes(restored.Clips[0].FileName).SequenceEqual(File.ReadAllBytes(video))||restored.Pip==null)
            throw new IOException("素材恢复异常");
        // Exercise export after the original files have been removed.
        var movie=restored.Clone();movie.Poster=null;movie.Music="";movie.Tracks.Clear();
        string result=Path.Combine(root,"恢复后导出.mp4");Export(movie,result,ct,x=>{});
        if(Math.Abs(Probe(result,ct).Length-c.Length)>.1)throw new IOException("记录重新导出异常");
        for(int i=0;i<16;i++)a.Store(restored,ct);
        var records=a.List();
        if(records.Count!=15||Directory.GetFiles(a.Objects).Length!=2)throw new IOException("数量限制或重复素材异常");
        var remaining=a.Remove(records.Skip(1));
        if(remaining.Count!=1||Directory.GetFiles(a.Objects).Length!=2)throw new IOException("共享素材误删");
        File.Move(remaining[0].FileName,Path.Combine(a.Root,DateTime.UtcNow.AddDays(-8).Ticks+"-expired.fcproj"));
        if(a.List().Count!=0||Directory.GetFiles(a.Objects).Length>0)throw new IOException("保留天数异常");
        for(int i=0;i<9;i++)a.Habit(".jpg","png");
        if(a.Habit(".jpg")!=null)throw new IOException("格式过早推荐");
        a.Habit(".jpg","png");
        if(a.Habit(".jpg")!="png"||a.Habit(".pdf")!=null)throw new IOException("格式推荐异常");
        a.Habit(".jpg","webp");
        if(a.Habit(".jpg")!="png")throw new IOException("首次改选不应暂停推荐");
        if(EditArchive.PredictHabit(EditArchive.NextHabit(EditArchive.NextHabit(Enumerable.Repeat("png",10).ToArray(),"webp"),"png"))!="png")throw new IOException("恢复常用格式异常");
        if(EditArchive.PredictHabit(EditArchive.NextHabit(EditArchive.NextHabit(Enumerable.Repeat("png",10).ToArray(),"webp"),"jpg"))!=null)throw new IOException("连续改选不同格式未暂停");
        a.Habit(".jpg","webp");
        if(a.Habit(".jpg")!=null)throw new IOException("连续两次改选未暂停推荐");
        for(int i=0;i<21;i++)a.Habit(".jpg","webp");
        if(a.Habit(".jpg")!="webp")throw new IOException("偏好更新异常");
        var boundary=new[]{"png","png","png","png","png","png","webp","webp","png","png"};
        if(EditArchive.PredictHabit(boundary)!="png"||EditArchive.PredictHabit(EditArchive.NextHabit(boundary,"webp"))!="png"||EditArchive.PredictHabit(EditArchive.NextHabit(EditArchive.NextHabit(boundary,"webp"),"jpg"))!=null)throw new IOException("80%边界容错异常");
        var returned=EditArchive.NextHabit(EditArchive.NextHabit(boundary,"webp"),"png");
        if(EditArchive.PredictHabit(returned)!="png"||EditArchive.PredictHabit(EditArchive.NextHabit(returned,"jpg"))!=null)throw new IOException("低置信度下恢复及再次改选异常");
        string pdf=Path.Combine(root,"多页图.pdf");
        Routes.PdfImages(new[]{photo,photo},pdf,ct);
        int seen=0;
        PdfPages.Visit(pdf,ct,(page,i,total)=>{
            if(total!=2)throw new IOException("PDF 页数异常");
            string bmp=Path.Combine(root,"page-"+i+".bmp");
            PdfPages.Bitmap(page,144,bmp,ct);seen++;
            if(Probe(bmp,ct).W!=240)throw new IOException("PDF 渲染尺寸异常");
        });
        if(seen!=2)throw new IOException("PDF 转图漏页");
    }

    public static void Smoke(){
        TimelineInsert.Check();
        var testRegion=new RegionCue{Kind=4,Start=.5,End=1.5,Upper=2};
        if(!testRegion.IsBlur||!Regions(new List<RegionCue>{testRegion},160,120,0,2).Contains("hypot"))throw new IOException("圆形模糊测试失败");
        testRegion.Kind=5;
        if(!Regions(new List<RegionCue>{testRegion},160,120,0,2).Contains("max(abs")||Regions(new List<RegionCue>{testRegion},160,120,1.5,1).Length!=0)throw new IOException("方形模糊或时间测试失败");
        string root=Path.Combine(Path.GetTempPath(),"fc-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try{
            var ct=CancellationToken.None;string path=Path.Combine(root,"test video.mp4");
            Run("-f lavfi -i testsrc2=size=160x120:rate=30:duration=2 -f lavfi -i sine=duration=2 -c:v libx264 -c:a aac "+Q(path),ct);
            var a=Probe(path,ct);var movie=new Project();
            var user=new Project{Clips={a.Clone()},Target=180000,AdjustedCap=true,FrameRate=18,Edge=100,Bitrate=240000};
            var part=user.Part(0);
            if(part.Edge!=100||part.FrameRate!=18||part.Target!=180000||part.Bitrate!=240000)throw new IOException("自定义参数丢失");
            string png=Path.Combine(root,"check.png"),jpg=Path.Combine(root,"check.jpg"),webp=Path.Combine(root,"check.webp");
            ConvertOne(path,png,ct);
            RecordCheck(root,path,png,ct);
            new StillExport{Tier=2}.Save(png,jpg,ct);
            new StillExport{Tier=4,Limit=1800}.Save(jpg,webp,ct);
            if(new FileInfo(webp).Length>1800||Probe(jpg,ct).W<141)throw new IOException("静态图片自适应异常");
            var b=a.Slice(1,2);b.Rate=2;b.Reverse=true;b.Left=.25;
            movie.Clips.Add(a.Slice(0,1));movie.Clips.Add(b);
            string mp4=Path.Combine(root,"cut.mp4"),gif=Path.Combine(root,"cut.gif");
            Export(movie,mp4,ct,x=>{});var result=Probe(mp4,ct);
            if(!result.Audio||Math.Abs(result.Length-1.5)>.06)throw new IOException("混剪时长或音轨异常");
            Export(movie,gif,ct,x=>{});
            double cutGifLength=Probe(gif,ct).Length;
            if(Math.Abs(cutGifLength-1.5)>.06)throw new IOException("GIF 时长异常：预期 1.5 秒，实际 "+N(cutGifLength)+" 秒");
            foreach(int fps in new[]{20,24,50,60}){
                var gifTest=movie.Clone();gifTest.AsGif=true;gifTest.FrameRate=fps;gifTest.Repeat=2;
                string repeated=Path.Combine(root,"repeat-"+fps+".gif");
                Export(gifTest,repeated,ct,x=>{});
                double measured=Probe(repeated,ct).Length;
                if(Math.Abs(measured-3)>.06)throw new IOException("GIF 循环时长异常（"+fps+" fps）：预期 3 秒，实际 "+N(measured)+" 秒");
            }
            movie.Clips[0].Sharpness=60;movie.Clips[1].Brightness=12;movie.Clips[1].Contrast=110;movie.Clips[1].Saturation=80;movie.Clips[0].Transition=2;movie.Clips[0].TransitionSeconds=.6;
            string effect=Path.Combine(root,"effect.mp4"),effectGif=Path.Combine(root,"effect.gif");
            Export(movie,effect,ct,x=>{});var checkedEffect=Probe(effect,ct);
            if(!checkedEffect.Audio||Math.Abs(checkedEffect.Length-1.5)>.06)throw new IOException("转场音画时长异常");
            Export(movie,effectGif,ct,x=>{});
            double actualGif=Probe(effectGif,ct).Length;
            var focus=movie.Clone();var blur=new RegionCue{Kind=4,Start=.2,End=1.2,Lower=0,Upper=focus.VideoDuration,Area=new Spot(.3){Power=55}};
            focus.Regions.Add(blur);
            foreach(int kind in new[]{4,5}){
                blur.Kind=kind;string focusPath=Path.Combine(root,"focus-"+kind+".mp4");
                Export(focus,focusPath,ct,x=>{});if(Math.Abs(Probe(focusPath,ct).Length-1.5)>.06)throw new IOException("模糊导出时长异常");
            }
            string focusFile=Path.Combine(root,"focus-project.xml");focus.Save(focusFile);
            var focusRead=Project.Load(focusFile);var restoredBlur=focusRead.Regions.Single();
            if(restoredBlur.Kind!=5||restoredBlur.Start!=.2||restoredBlur.End!=1.2)throw new IOException("模糊项目保存失败");
            focusRead.Clips.Add(a.Slice(0,.5));focusRead.AlignRegions();
            if(restoredBlur.End!=1.2)throw new IOException("局部模糊时段被错误延长");
            restoredBlur.Whole=true;restoredBlur.Start=0;focusRead.AlignRegions();
            if(Math.Abs(restoredBlur.End-focusRead.VideoDuration)>.00001)throw new IOException("全片模糊时段未同步");
            var splitFocus=focus.Clone();var sourceBlur=splitFocus.Regions.Single();var rightBlur=splitFocus.SplitRegion(sourceBlur,.7);
            if(rightBlur==null||sourceBlur.End!=.7||rightBlur.Start!=.7||rightBlur.End!=1.2||rightBlur.Kind!=sourceBlur.Kind||!rightBlur.Area.Same(sourceBlur.Area)||splitFocus.Regions.Count!=2||!splitFocus.BlurConflict(rightBlur,.6,1.2)||splitFocus.BlurConflict(rightBlur,.7,1.2))throw new IOException("模糊分割失败");
            splitFocus.Save(focusFile);if(Project.Load(focusFile).Regions.Count!=2)throw new IOException("分割模糊项目读取失败");
            string splitFocusPath=Path.Combine(root,"focus-split.mp4");Export(splitFocus,splitFocusPath,ct,x=>{});if(Math.Abs(Probe(splitFocusPath,ct).Length-1.5)>.06)throw new IOException("分割模糊导出失败");
            // Exercise the packaged FFmpeg, including libass and Windows path escaping.
            var check=new Project{Music=path};
            check.Clips.Add(a.Slice(0,.8));check.Clips.Add(a.Slice(.8,2));
            if(JoinCuts(check).Clips.Count!=1||check.Clips.Count!=2)throw new IOException("连续片段合并失败");
            var separateColors=check.Clone();separateColors.Clips[1].Brightness=20;separateColors.Clips[1].Temperature=-25;
            if(JoinCuts(separateColors).Clips.Count!=2||separateColors.Clips[0].Colored)throw new IOException("不同调色片段错误合并");
            string savedProject=Path.Combine(root,"segment-project.xml");separateColors.Save(savedProject);
            var loaded=Project.Load(savedProject);
            if(!loaded.Clips[1].SameColor(separateColors.Clips[1])||loaded.Clips[0].Colored)throw new IOException("片段调色保存失败");
            var copied=loaded.Clips[1].Slice(0,.3);if(!copied.SameColor(loaded.Clips[1]))throw new IOException("分割丢失调色参数");
            copied.CopyGeometry(loaded.Clips[0]);if(!copied.SameColor(loaded.Clips[1]))throw new IOException("应用画面覆盖调色");
            string music=Path.Combine(root,"music.mp4");
            Export(check,music,ct,x=>{});
            if(!Probe(music,ct).Audio)throw new IOException("配乐未写入");
            check.Clips[0].Temperature=30;check.Pip=new Inset{Source=a.Clone(),Start=.25,End=1.6};
            check.Titles=Caption.Parse("1\n00:00:00,100 --> 00:00:01,300\nTest",2);
            check.Poster=Cover(check,.5,null,ct);
            string layers=Path.Combine(root,"layers.mp4");
            Export(check,layers,ct,x=>{});
            if(!Probe(layers,ct).Audio||!Run(Input(layers),ct,null,1,true).Contains("attached pic"))
                throw new IOException("画中画、字幕或封面导出不完整");
            var mix=movie.Clone();mix.Clips[0].Transition=4;
            mix.Tracks.Add(new Detached{File=path,At=.1,From=.1,Length=.8,Original=2,Rate=1.1});
            mix.Clips[0].Volume=0;mix.Clips[0].Detached=true;
            mix.Titles.Add(new Caption{Text="AB",Vertical=true,Outline=false,End=1});
            mix.FrameRate=24;mix.Plan(125000);string limited=Path.Combine(root,"limited.mp4");
            Deliver(mix,limited,false,ct,x=>{});
            if(!HasAudio(limited,ct)||new FileInfo(limited).Length>126250)throw new IOException("独立音频或大小限制失效");
            mix.Clips[0].Transition=5;mix.AsGif=true;mix.Target=0;
            Export(mix,Path.Combine(root,"circle.gif"),ct,x=>{});
            var tails=new Project{FrameRate=24,Clips={a.Slice(0,1),a.Slice(1,2)}};
            tails.Clips[0].Transition=11;tails.Clips[0].Volume=tails.Clips[1].Volume=0;
            tails.Tracks.Add(new Detached{File=path,At=0,Length=.6,Original=2});
            tails.Tracks.Add(new Detached{File=path,At=1.6,From=.6,Length=1.4,Original=2});
            string extended=Path.Combine(root,"extended.mp4");
            Export(tails,extended,ct,x=>{});
            if(!HasAudio(extended,ct)||Math.Abs(Probe(extended,ct).Length-3)>.1||
               Math.Abs(tails.Part(1).Duration-2)>.01)throw new IOException("音频留白或片尾时长异常");
            var profile=new Documents.PdfProfile{W=1504,H=2240,Scans=554,Photos=1,Bytes=26006978};
            if(profile.Preset(3)!=profile.Bytes||profile.Edge(15000000)!=1248)throw new IOException("扫描件预算异常");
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
            case ".avif":settings="-frames:v 1 -an -c:v libaom-av1 -cpu-used 6 -still-picture 1 -crf 23 -pix_fmt yuv444p -f avif";break;
            case ".jp2":settings="-frames:v 1 -an -c:v jpeg2000 -pred 1 -pix_fmt rgb24 -update 1";break;
            case ".png":case ".tiff":case ".bmp":case ".tga":case ".pbm":case ".pgm":case ".pam":case ".ppm":settings="-frames:v 1 -an -update 1";break;
            default:throw new IOException("不支持的格式");
        }
        Atomic(path,tmp=>Run(Input(file)+settings+" "+Q(tmp),ct));
    }
}
// Text routes preserve paragraphs, without executing Office macros or fetching external HTML.
/** ITU-T T.6, 2-D Group 4. Resample ink coverage between change points.
 * Only the current and reference rows are retained, even on very long scans.
 * Unsupported extensions and damaged data leave the original image intact. */
sealed class FaxScan {
    // T.4 terminating and makeup codes, stored as (bits << 4) | bitCount.
    private static readonly int[] WHITE={856,118,116,132,180,196,228,244,309,325,117,133,134,54,838,854,
        678,694,631,199,135,375,55,71,647,695,311,583,391,40,56,424,
        440,296,312,328,344,360,376,648,664,680,696,712,728,72,88,168,
        184,1320,1336,1352,1368,584,600,1416,1432,1448,1464,1192,1208,808,824,840,
        437,293,374,887,872,888,1608,1624,1672,1656,3273,3289,3369,3385,3401,3417,
        3433,3449,3465,3481,3497,3513,2441,2457,2473,390,2489,139,203,219,300,316,
        332,348,364,380,460,476,492,508};
    private static readonly int[] BLACK={890,35,50,34,51,52,36,53,86,70,71,87,119,72,120,393,
        378,394,138,1659,1675,1739,891,651,379,395,3244,3260,3276,3292,1676,1692,
        1708,1724,3372,3388,3404,3420,3436,3452,1740,1756,3500,3516,1356,1372,1388,1404,
        1612,1628,1324,1340,588,892,908,636,652,1420,1436,700,716,1452,1644,1660,
        250,3212,3228,1468,828,844,860,1741,1757,1197,1213,1229,1245,1837,1853,1869,
        1885,1901,1917,1325,1341,1357,1373,1453,1469,1613,1629,139,203,219,300,316,
        332,348,364,380,460,476,492,508};
    private static readonly int[] LIGHT=lookup(WHITE),DARK=lookup(BLACK);
    private static int[] lookup(int[] codes){
        int[] table=new int[8192];
        for(int i=0;i<codes.Length;i++){
            int n=codes[i]&15,codeBase=(codes[i]>>4)<<(13-n);
            int run=i<64?i:(i-63)*64;
            for(int j=0;j<(1<<(13-n));j++)table[codeBase+j]=(run<<4)|n;
        }
        return table;
    }
    private byte[] input,output;
    private int pos,consumed,available,buffer,used,pending,bits;
    private int peek(int n){
        while(available<n){
            buffer=(buffer<<8)|(pos<input.Length?input[pos++]&255:0);available+=8;
        }
        return (buffer>>(available-n))&((1<<n)-1);
    }
    private void skip(int n){
        consumed+=n;available-=n;
        if(n==0||consumed>input.Length*8)throw new ArgumentException();
    }
    private int run(int color,int bound){
        int sum=0;
        int[] codes=color==0?LIGHT:DARK;
        while(true){
            int code=codes[peek(13)];skip(code&15);
            int count=code>>4;sum+=count;
            if(sum>bound)throw new ArgumentException();
            if(count<64)return sum;
        }
    }
    private void emit(int value,int n){
        pending=(pending<<n)|value;bits+=n;
        while(bits>=8){
            if(used>=output.Length)throw new ArgumentException();
            bits-=8;output[used++]=(byte)(pending>>bits);
        }
    }
    private void span(int color,int count){
        int[] codes=color==0?WHITE:BLACK;
        while(count>=64){
            int m=Math.Min(40,count/64),code=codes[63+m];
            emit(code>>4,code&15);count-=m*64;
        }
        int c=codes[count];emit(c>>4,c&15);
    }
    // Changes are ordered, starting with white -> black. Three sentinels
    // at width make both b1 and b2 valid on the last run, even on blank rows.
    private int decode(int[] prev,int[] row,int width){
        int x=0,idx=0,n=0,after=-1;
        while(x<width){
            int mode=peek(7),color=n&1;
            while(prev[idx]<=after)idx++;
            int b=idx+((idx^color)&1);
            if(mode>=16&&mode<32){
                skip(3);
                int a=x+run(color,width-x);
                int z=a+run(1-color,width-a);
                if(z<=x||a==x&&after>=0||z==a&&z!=width)throw new ArgumentException();
                if(a<width)row[n++]=a;
                if(z<width)row[n++]=z;
                x=z;
            }else if(mode>=8&&mode<16){
                skip(4);x=prev[b+1];
            }else{
                int d;
                if(mode>=64){skip(1);d=0;}
                else if(mode>=32){skip(3);d=mode>=48?1:-1;}
                else if(mode>=4){skip(6);d=mode>=6?2:-2;}
                else if(mode>=2){skip(7);d=mode==3?3:-3;}
                else throw new ArgumentException();
                x=prev[b]+d;
                if(x<width)row[n++]=x;
            }
            if(x<=after||x>width)throw new ArgumentException();
            after=x;
        }
        row[n]=row[n+1]=row[n+2]=width;
        return n;
    }
    private void encode(int[] prev,int[] row,int width){
        int x=0,idx=0,n=0,after=-1;
        while(x<width){
            int color=n&1;
            while(prev[idx]<=after)idx++;
            int b=idx+((idx^color)&1);
            int delta=row[n]-prev[b];
            if(prev[b+1]<row[n]){
                emit(1,4);x=prev[b+1];
            }else if(delta>=-3&&delta<=3){
                if(delta==0)emit(1,1);
                else emit(delta>0?3:2,Math.Abs(delta)==1?3:Math.Abs(delta)==2?6:7);
                x=row[n++];
            }else{
                emit(1,3);span(color,row[n]-x);span(1-color,row[n+1]-row[n]);
                x=row[n+1];n+=2;
            }
            after=x;
        }
    }
    public static byte[] resize(byte[] data,int w,int h,int tw,int th){
        if(w<1||h<1||w>32768||h>32768||(long)w*h>45000000||tw>w||th>h||tw<1||th<1||
                data.Length<2||data.Length>16000000)return null;
        try{return new FaxScan().scale(data,w,h,tw,th);}
        catch(ArgumentException){return null;}
    }
    private byte[] scale(byte[] data,int w,int h,int tw,int th){
        input=data;output=new byte[data.Length+64];
        int[] refRow=new int[w+4],row=new int[w+4],last=new int[tw+4],next=new int[tw+4],ink=new int[tw];
        refRow[0]=refRow[1]=refRow[2]=w;last[0]=last[1]=last[2]=tw;
        int threshold=(int)((long)w*h*40/100);
        for(int y=0;y<h;y++){
            int n=decode(refRow,row,w);
            int top=y*th,end=top+th;
            while(top<end){
                int bottom=Math.Min(end,(top/h+1)*h),height=bottom-top;
                for(int i=0;i<n;i+=2){
                    int start=row[i]*tw,stop=row[i+1]*tw;
                    int k=start/w;
                    while(start<stop){
                        int right=Math.Min(stop,(k+1)*w);
                        ink[k++]+=(right-start)*height;start=right;
                    }
                }
                top=bottom;
                if(bottom%h==0){
                    int m=0;
                    for(int j=0;j<tw;j++){
                        if((ink[j]>threshold)!=((m&1)!=0))next[m++]=j;
                        ink[j]=0;
                    }
                    next[m]=next[m+1]=next[m+2]=tw;
                    encode(last,next,tw);
                    int[] swap=next;next=last;last=swap;
                }
            }
            int[] prior=row;row=refRow;refRow=prior;
        }
        emit(1,12);emit(1,12);if(bits!=0)emit(0,8-bits);
        Array.Resize(ref output,used);return output;
    }
}

static class Documents {
    public static bool Supports(string ext){return ext==".pdf"||Routes.In(Routes.Text,ext.TrimStart('.'));}
    static string Read(string file,CancellationToken ct){
        string ext=Path.GetExtension(file).ToLowerInvariant();
        if(ext==".pdf")return PdfPages.Text(file,ct);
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
    static void WriteBody(string path,string ext,string text,CancellationToken ct){
        if(ext==".docx"){WriteDocx(path,text,ct);return;}
        if(ext==".rtf"){
            using(var writer=new StreamWriter(path,false,Encoding.ASCII)){
                writer.Write(@"{\rtf1\ansi\uc1 ");
                foreach(char c in text){
                    if(c=='\r')continue;
                    if(c=='\n')writer.Write(@"\par ");
                    else if(c=='\t')writer.Write(@"\tab ");
                    else if(c>127)writer.Write(@"\u"+unchecked((short)c)+"?");
                    else{if(c=='{'||c=='}'||c=='\\')writer.Write('\\');writer.Write(c);}
                }
                writer.Write("}");
            }return;
        }
        if(ext==".html")text="<!DOCTYPE html><html lang='zh'><meta charset='utf-8'><title>文档</title><pre style='white-space:pre-wrap'>"+System.Net.WebUtility.HtmlEncode(text)+"</pre></html>";
        if(ext==".fb2"||ext==".odt"||ext==".epub"){
            bool odt=ext==".odt";
            string tag=odt?"text:p":"p";
            var paragraphs=new StringBuilder();
            using(var lines=new StringReader(text)){
                string line;
                while((line=lines.ReadLine())!=null){ct.ThrowIfCancellationRequested();paragraphs.Append("<"+tag+">").Append(System.Security.SecurityElement.Escape(line)).Append("</"+tag+">");}
            }
            string head="<?xml version='1.0' encoding='utf-8'?>";
            if(ext==".fb2"){
                text=head+"<FictionBook xmlns='http://www.gribuser.ru/xml/fictionbook/2.0'><description><title-info><genre>other</genre><author><nickname>匿名</nickname></author><book-title>文档</book-title><lang>zh</lang></title-info><document-info><author><nickname>格式转换器</nickname></author><date>"+DateTime.Now.ToString("yyyy-MM-dd")+"</date><id>"+Guid.NewGuid()+"</id><version>1.0</version></document-info></description><body><section>"+paragraphs+"</section></body></FictionBook>";
            }else{
                using(var zip=new ZipArchive(File.Create(path),ZipArchiveMode.Create)){
                    Action<string,string> add=(name,value)=>{using(var s=new StreamWriter(zip.CreateEntry(name,name=="mimetype"?CompressionLevel.NoCompression:CompressionLevel.Fastest).Open(),new UTF8Encoding(false)))s.Write(value);};
                    if(odt){
                        add("mimetype","application/vnd.oasis.opendocument.text");
                        add("META-INF/manifest.xml",head+"<manifest:manifest xmlns:manifest='urn:oasis:names:tc:opendocument:xmlns:manifest:1.0' manifest:version='1.2'><manifest:file-entry manifest:full-path='/' manifest:media-type='application/vnd.oasis.opendocument.text'/><manifest:file-entry manifest:full-path='content.xml' manifest:media-type='text/xml'/></manifest:manifest>");
                        add("content.xml",head+"<office:document-content xmlns:office='urn:oasis:names:tc:opendocument:xmlns:office:1.0' xmlns:text='urn:oasis:names:tc:opendocument:xmlns:text:1.0' office:version='1.2'><office:body><office:text>"+paragraphs+"</office:text></office:body></office:document-content>");
                    }else{
                        string id="urn:uuid:"+Guid.NewGuid();
                        add("mimetype","application/epub+zip");
                        add("META-INF/container.xml",head+"<container version='1.0' xmlns='urn:oasis:names:tc:opendocument:xmlns:container'><rootfiles><rootfile full-path='book.opf' media-type='application/oebps-package+xml'/></rootfiles></container>");
                        add("book.opf",head+"<package xmlns='http://www.idpf.org/2007/opf' version='3.0' unique-identifier='uid'><metadata xmlns:dc='http://purl.org/dc/elements/1.1/'><dc:identifier id='uid'>"+id+"</dc:identifier><dc:title>文档</dc:title><dc:language>zh</dc:language><meta property='dcterms:modified'>"+DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")+"</meta></metadata><manifest><item id='body' href='body.xhtml' media-type='application/xhtml+xml'/><item id='nav' href='nav.xhtml' properties='nav' media-type='application/xhtml+xml'/></manifest><spine><itemref idref='body'/></spine></package>");
                        string html=head+"<html xmlns='http://www.w3.org/1999/xhtml' xmlns:epub='http://www.idpf.org/2007/ops'><head><title>文档</title></head><body>";
                        add("nav.xhtml",html+"<nav epub:type='toc'><ol><li><a href='body.xhtml'>正文</a></li></ol></nav></body></html>");
                        add("body.xhtml",html+paragraphs+"</body></html>");
                    }
                }return;
            }
        }
        File.WriteAllText(path,text,new UTF8Encoding(false));
    }
    public sealed class PdfProfile {
        public long Bytes;public int W,H,Scans,Photos;
        public bool Scan {get{return Scans>Photos;}}
        public bool Vector {get{return Scans+Photos==0;}}
        public long Preset(int i){return Vector?Bytes:(long)Math.Round(Bytes*new[]{.42,.60,.78,1}[i]);}
        public double Scale(long n){return n>=Bytes||Vector?1:Math.Pow(.966*n/Bytes,Scan?1:.60);}
        public int Edge(long n){return Math.Max(16,Math.Min(8192,(int)Math.Round(Math.Max(W,H)*Scale(n))));}
    }
    public static PdfProfile PdfInfo(string file){
        var info=new PdfProfile{Bytes=new FileInfo(file).Length};
        using(var doc=PdfSharp.Pdf.IO.PdfReader.Open(file,PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import)){
            if(doc.PageCount<1)throw new IOException("PDF 没有页面");
            foreach(var obj in doc.Internals.GetAllObjects()){
                var image=obj as PdfSharp.Pdf.PdfDictionary;
                if(image==null||image.Stream==null||image.Elements.GetName("/Subtype")!="/Image")continue;
                var e=image.Elements;int w=e.GetInteger("/Width"),h=e.GetInteger("/Height");
                if(e["/Filter"]?.ToString()=="/CCITTFaxDecode")info.Scans++;else info.Photos++;
                if((long)w*h>(long)info.W*info.H){info.W=w;info.H=h;}
            }
            if(info.W==0){info.W=(int)doc.Pages[0].Width.Point;info.H=(int)doc.Pages[0].Height.Point;}
        }
        return info;
    }
    public static void CompressPdf(string file,string target,int edge,int quality,long budget,CancellationToken ct,bool scan=false){
        if(string.Equals(file,target,StringComparison.OrdinalIgnoreCase))throw new IOException("请另存为新文件");
        Engine.Atomic(target,tmp=>{
            ct.ThrowIfCancellationRequested();
            if(budget>=new FileInfo(file).Length){File.Copy(file,tmp,true);return;}
            string test=tmp+".trial.pdf",src=tmp+".pixels",jpg=tmp+".jpg";
            int low=0,high=0,lowQ=0,highQ=0;
            long below=0,above=0;
            try{
                for(int round=0;round<(budget>0?5:1);round++){
                    ct.ThrowIfCancellationRequested();
                    using(var doc=PdfSharp.Pdf.IO.PdfReader.Open(file,PdfSharp.Pdf.IO.PdfDocumentOpenMode.Modify)){
                        if(doc.SecuritySettings.DocumentSecurityLevel!=PdfSharp.Pdf.Security.PdfDocumentSecurityLevel.None)
                            throw new IOException("无法修改受保护的 PDF");
                        foreach(var obj in doc.Internals.GetAllObjects()){
                            ct.ThrowIfCancellationRequested();
                            var image=obj as PdfSharp.Pdf.PdfDictionary;
                            if(image==null||image.Stream==null||image.Stream.Length==0)continue;
                            var e=image.Elements;
                            if(e.GetName("/Subtype")=="/Image"&&(e.GetInteger("/BitsPerComponent")==1||e.GetBoolean("/ImageMask"))&&e["/Filter"]?.ToString()=="/CCITTFaxDecode"){
                                var parm=e.GetDictionary("/DecodeParms");
                                int iw=e.GetInteger("/Width"),ih=e.GetInteger("/Height");
                                if(parm==null||image.Stream.Length>16000000||parm.Elements.GetInteger("/K")>=0||parm.Elements.GetBoolean("/EncodedByteAlign")||
                                    parm.Elements.GetInteger("/Columns")!=iw||iw<=0||ih<=0||Math.Max(iw,ih)<=edge)continue;
                                double k=edge/(double)Math.Max(iw,ih);
                                int rw=Math.Max(1,(int)Math.Round(iw*k)),rh=Math.Max(1,(int)Math.Round(ih*k));
                                byte[] reduced=FaxScan.resize(image.Stream.Value,iw,ih,rw,rh);
                                if(reduced!=null&&reduced.Length<image.Stream.Length){
                                    var options=new PdfSharp.Pdf.PdfDictionary(doc);
                                    options.Elements.SetInteger("/K",-1);
                                    options.Elements.SetInteger("/Columns",rw);options.Elements.SetInteger("/Rows",rh);
                                    if(parm.Elements.GetBoolean("/BlackIs1"))options.Elements.SetBoolean("/BlackIs1",true);
                                    e["/DecodeParms"]=options;
                                    image.Stream.Value=reduced;e.SetInteger("/Length",reduced.Length);
                                    e.SetInteger("/Width",rw);e.SetInteger("/Height",rh);
                                }
                                continue;
                            }
                            if(image.Stream.Length<4096||e.GetName("/Subtype")!="/Image"||e.GetInteger("/BitsPerComponent")!=8||
                                e.ContainsKey("/Mask")||e.ContainsKey("/SMask")||e.ContainsKey("/Decode"))continue;
                            if(e.ContainsKey("/DecodeParms")){
                                var parms=e.GetObject("/DecodeParms") as PdfSharp.Pdf.PdfDictionary;
                                if(parms==null||parms.Elements.Count!=0)continue;
                            }
                            string color=e["/ColorSpace"]?.ToString(),filter=e["/Filter"]?.ToString();
                            var profile=e.GetObject("/ColorSpace") as PdfSharp.Pdf.PdfArray;
                            if(profile!=null&&profile.Elements.Count>1&&profile.Elements.GetName(0)=="/ICCBased"&&
                                profile.Elements.GetDictionary(1)?.Elements.GetInteger("/N")==3)color="/DeviceRGB";
                            int w=e.GetInteger("/Width"),h=e.GetInteger("/Height");
                            if(w<1||h<1||(long)w*h>42000000||(color!="/DeviceRGB"&&color!="/DeviceGray"))continue;
                            string raw="";
                            var chain=e.GetObject("/Filter") as PdfSharp.Pdf.PdfArray;
                            if(chain!=null&&chain.Elements.Count==1)filter=chain.Elements.GetName(0);
                            if(chain!=null&&chain.Elements.Count==2&&chain.Elements.GetName(0)=="/ASCII85Decode"&&chain.Elements.GetName(1)=="/DCTDecode")
                                File.WriteAllBytes(src,PdfSharp.Pdf.Filters.Filtering.ASCII85Decode.Decode(image.Stream.Value));
                            else if(filter=="/DCTDecode")File.WriteAllBytes(src,image.Stream.Value);
                            else if(filter=="/FlateDecode"||filter==null){
                                byte[] bytes=image.Stream.UnfilteredValue;
                                if(bytes==null||bytes.Length!=w*h*(color=="/DeviceGray"?1:3))continue;
                                File.WriteAllBytes(src,bytes);
                                raw="-f rawvideo -pix_fmt "+(color=="/DeviceGray"?"gray":"rgb24")+" -s "+w+"x"+h+" ";
                            }else continue;
                            double scale=Math.Min(1,edge/(double)Math.Max(w,h));
                            int tw=Math.Max(1,(int)Math.Round(w*scale)),th=Math.Max(1,(int)Math.Round(h*scale));
                            try{
                                Engine.Run(raw+Engine.Input(src)+"-vf scale="+tw+":"+th+":flags=bicubic -frames:v 1 -pix_fmt yuvj444p -q:v "+quality+" -update 1 "+Engine.Q(jpg),ct);
                            }catch(IOException){continue;}
                            if(new FileInfo(jpg).Length+64>=image.Stream.Length)continue;
                            image.Stream.Value=File.ReadAllBytes(jpg);
                            e.Remove("/DecodeParms");e.SetName("/Filter","/DCTDecode");e.SetName("/ColorSpace","/DeviceRGB");
                            e.SetInteger("/Width",tw);e.SetInteger("/Height",th);e.SetInteger("/Length",image.Stream.Length);
                        }
                        doc.Save(test);
                    }
                    long size=new FileInfo(test).Length;
                    if(size>=new FileInfo(file).Length){File.Copy(file,test,true);size=new FileInfo(test).Length;}
                    if(budget==0||size<=budget){
                        if(!File.Exists(tmp)||new FileInfo(tmp).Length<size)File.Copy(test,tmp,true);
                        if(size>=budget*.9)break;
                    }
                    if(size>budget){high=edge;highQ=quality;above=size;}
                    else{low=edge;lowQ=quality;below=size;}
                    if(low>0&&high>0){
                        double fraction=Math.Max(.2,Math.Min(.8,(budget*.962-below)/(above-below)));
                        edge=(int)Math.Round(low+(high-low)*fraction);
                        quality=(int)Math.Round(lowQ+(highQ-lowQ)*fraction);
                    }else{
                        double ratio=budget*.96/size;
                        edge=Math.Max(16,Math.Min(8192,(int)(edge*(scan?Math.Min(2,ratio):Math.Pow(Math.Min(4,ratio),.60)))));
                        if(!scan&&(ratio<.80||ratio>1.18))quality=Math.Max(2,Math.Min(28,quality+(ratio>1?-1:2)));
                    }
                }
                if(!File.Exists(tmp))throw new IOException("未能在保留页面内容的前提下达到目标大小，请提高上限");
            }finally{File.Delete(test);File.Delete(src);File.Delete(jpg);}
        });
    }
    public static void ConvertFile(string file,string path,CancellationToken ct){
        if(Path.GetExtension(path).ToLowerInvariant()==".pdf"&&Path.GetExtension(file).ToLowerInvariant()==".pdf"){
            CompressPdf(file,path,1920,6,0,ct);return;
        }
        Engine.Atomic(path,tmp=>{
            string ext=Path.GetExtension(path).ToLowerInvariant();
            if(ext==".pdf"){Routes.PdfImages(new[]{file},tmp,ct);return;}
            string text=Read(file,ct);ct.ThrowIfCancellationRequested();
            WriteBody(tmp,ext,text,ct);
        });
    }
}

// PDFium is single-threaded. Use random-access callbacks for Unicode paths.
// Keep one page in memory, never a bitmap array for the entire document.
static class PdfPages {
    const string Lib="pdfium.dll";
    [DllImport(Lib)]static extern void FPDF_InitLibrary();
    [DllImport(Lib)]static extern IntPtr FPDF_LoadCustomDocument(ref Access file,IntPtr password);
    [DllImport(Lib)]static extern void FPDF_CloseDocument(IntPtr doc);
    [DllImport(Lib)]static extern int FPDF_GetPageCount(IntPtr doc);
    [DllImport(Lib)]static extern IntPtr FPDF_LoadPage(IntPtr doc,int index);
    [DllImport(Lib)]static extern void FPDF_ClosePage(IntPtr page);
    [DllImport(Lib)]static extern double FPDF_GetPageWidth(IntPtr page);
    [DllImport(Lib)]static extern double FPDF_GetPageHeight(IntPtr page);
    [DllImport(Lib)]static extern IntPtr FPDFText_LoadPage(IntPtr page);
    [DllImport(Lib)]static extern void FPDFText_ClosePage(IntPtr text);
    [DllImport(Lib)]static extern int FPDFText_CountChars(IntPtr text);
    [DllImport(Lib)]static extern int FPDFText_GetText(IntPtr text,int start,int count,IntPtr output);
    [DllImport(Lib)]static extern IntPtr FPDFBitmap_Create(int w,int h,int alpha);
    [DllImport(Lib)]static extern void FPDFBitmap_Destroy(IntPtr bitmap);
    [DllImport(Lib)]static extern int FPDFBitmap_FillRect(IntPtr bitmap,int l,int t,int w,int h,uint color);
    [DllImport(Lib)]static extern void FPDF_RenderPageBitmap(IntPtr bitmap,IntPtr page,int x,int y,int w,int h,int rotation,int flags);
    [DllImport(Lib)]static extern IntPtr FPDFBitmap_GetBuffer(IntPtr bitmap);
    [DllImport(Lib)]static extern int FPDFBitmap_GetStride(IntPtr bitmap);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate int Reader(IntPtr arg,uint offset,IntPtr dest,uint count);
    [StructLayout(LayoutKind.Sequential)]
    struct Access {public long Length;public IntPtr Read,Context;}
    static readonly object gate=new object();
    static bool initialized;
    public static void Visit(string path,CancellationToken ct,Action<IntPtr,int,int> visit,int max=int.MaxValue){
        lock(gate){
            if(!initialized){FPDF_InitLibrary();initialized=true;}
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.RandomAccess)){
                if(file.Length>uint.MaxValue)throw new IOException("此 PDF 超过 4 GB");
                byte[] chunk=new byte[131072];
                Reader read=(arg,offset,dest,count)=>{
                    try{
                        if(file.Position!=offset)file.Position=offset;
                        while(count>0){
                            int n=file.Read(chunk,0,(int)Math.Min(chunk.Length,count));
                            if(n<=0)return 0;
                            Marshal.Copy(chunk,0,dest,n);dest=IntPtr.Add(dest,n);count-=(uint)n;
                        }
                        return 1;
                    }catch(Exception){return 0;}
                };
                var access=new Access{Length=file.Length,Read=Marshal.GetFunctionPointerForDelegate(read)};
                IntPtr doc=FPDF_LoadCustomDocument(ref access,IntPtr.Zero);
                if(doc==IntPtr.Zero)throw new IOException("PDF 无法打开，请检查密码或文件完整性。");
                try{
                    int total=FPDF_GetPageCount(doc);
                    if(total<=0)throw new IOException("PDF 没有页面");
                    for(int i=0;i<Math.Min(total,max);i++){
                        ct.ThrowIfCancellationRequested();
                        IntPtr page=FPDF_LoadPage(doc,i);
                        if(page==IntPtr.Zero)throw new IOException("无法读取第 "+(i+1)+" 页");
                        try{visit(page,i,total);}finally{FPDF_ClosePage(page);}
                    }
                }finally{FPDF_CloseDocument(doc);GC.KeepAlive(read);}
            }
        }
    }
    public static string Text(string path,CancellationToken ct){
        var result=new StringBuilder();
        Visit(path,ct,(page,index,total)=>{
            var t=FPDFText_LoadPage(page);
            if(t==IntPtr.Zero)throw new IOException("无法读取文字层");
            try{
                int length=FPDFText_CountChars(t);
                if(length<0||length>8000000||length+result.Length>32000000)throw new IOException("PDF 文字过多，请分卷处理。");
                if(index>0)result.AppendLine().AppendLine();
                if(length==0)return;
                IntPtr memory=Marshal.AllocHGlobal((length+1)*4);
                try{
                    int n=FPDFText_GetText(t,0,length,memory);
                    if(n>1)result.Append(Marshal.PtrToStringUni(memory,n-1).Replace("\0",""));
                }finally{Marshal.FreeHGlobal(memory);}
            }finally{FPDFText_ClosePage(t);}
        });
        string text=result.ToString().Trim();
        if(text.Length==0)throw new IOException("没有可提取的文字层。扫描件请转为图片，文字识别需要 OCR。");
        return Regex.Replace(text,@"[\x00-\x08\x0B\x0C\x0E-\x1F]","");
    }
    public static void Bitmap(IntPtr page,int dpi,string file,CancellationToken ct){
        double w=FPDF_GetPageWidth(page)*dpi/72,h=FPDF_GetPageHeight(page)*dpi/72;
        if(!(w>0&&h>0&&w<1e8&&h<1e8))throw new IOException("PDF 页面尺寸无效");
        double scale=Math.Min(1,Math.Min(16384/Math.Max(w,h),Math.Sqrt(32000000/(w*h))));
        int width=Math.Max(1,(int)Math.Round(w*scale)),height=Math.Max(1,(int)Math.Round(h*scale));
        var image=FPDFBitmap_Create(width,height,0);
        if(image==IntPtr.Zero)throw new IOException("内存不足，请降低导出分辨率");
        try{
            FPDFBitmap_FillRect(image,0,0,width,height,0xffffffff);
            FPDF_RenderPageBitmap(image,page,0,0,width,height,0,1);
            ct.ThrowIfCancellationRequested();
            IntPtr pixels=FPDFBitmap_GetBuffer(image);int stride=FPDFBitmap_GetStride(image);
            using(var bmp=new BinaryWriter(File.Create(file))){
                bmp.Write((ushort)0x4d42);bmp.Write(54+4*width*height);bmp.Write(0);bmp.Write(54);
                bmp.Write(40);bmp.Write(width);bmp.Write(-height);bmp.Write((ushort)1);bmp.Write((ushort)32);
                bmp.Write(0);bmp.Write(width*height*4);bmp.Write((int)(dpi*scale/.0254));bmp.Write((int)(dpi*scale/.0254));bmp.Write(0);bmp.Write(0);
                var row=new byte[width*4];
                for(int y=0;y<height;y++){
                    ct.ThrowIfCancellationRequested();Marshal.Copy(IntPtr.Add(pixels,y*stride),row,0,row.Length);
                    for(int i=3;i<row.Length;i+=4)row[i]=255;
                    bmp.Write(row);
                }
            }
        }finally{FPDFBitmap_Destroy(image);}
    }
}
// Shared originals live separately from small, atomically published edit manifests.
sealed class EditArchive {
    public readonly string Root,Objects;
    public EditArchive(string path=null){
        Root=path??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"QiFormatConverter","Edits");
        Objects=Path.Combine(Root,"objects");
    }
    T Locked<T>(Func<T> action){
        using(var mutex=new Mutex(false,@"Local\QiFormatConverter.Edits.v1")){
            try{if(!mutex.WaitOne(TimeSpan.FromMinutes(3)))throw new IOException("另一个窗口正在保存剪辑");}
            catch(AbandonedMutexException){}
            try{Directory.CreateDirectory(Objects);return action();}
            finally{mutex.ReleaseMutex();}
        }
    }
    public int ScanFilter {
        get{
            try{
                string file=Path.Combine(Root,"scan-filter.txt");int v;
                if(File.Exists(file)&&int.TryParse(File.ReadAllText(file),out v)&&v>=0&&v<4)return v;
            }catch(Exception){}
            return DocScanEngine.FilterEnhance;
        }
        set{Locked(()=>{Engine.Atomic(Path.Combine(Root,"scan-filter.txt"),tmp=>File.WriteAllText(tmp,value.ToString()));return 0;});}
    }
    public bool AutoEdit {
        get{return !File.Exists(Path.Combine(Root,"manual-video"));}
        set{Locked(()=>{string f=Path.Combine(Root,"manual-video");if(value)File.Delete(f);else File.WriteAllText(f,"1");return 0;});}
    }
    public int Days {
        get{int d;string f=Path.Combine(Root,"days.txt");return File.Exists(f)&&int.TryParse(File.ReadAllText(f),out d)&&d>0&&d<=36500?d:45;}
        set{if(value<1||value>999)throw new IOException("请输入 1 至 999 天");Locked(()=>{Engine.Atomic(Path.Combine(Root,"days.txt"),tmp=>File.WriteAllText(tmp,value.ToString()));return 0;});}
    }
    internal static IEnumerable<string> Sources(Project p){
        foreach(var c in p.Clips)yield return c.FileName;
        foreach(var a in p.Tracks)yield return a.File;
        if(!string.IsNullOrEmpty(p.Music))yield return p.Music;
        if(p.Pip!=null)yield return p.Pip.Source.FileName;
    }
    internal static string Display(string path){
        string s=Path.GetFileName(path);
        return Regex.IsMatch(s,@"^[a-f0-9]{64}\.[a-z0-9]+$")?"已存素材 "+s.Substring(0,6)+Path.GetExtension(s):s;
    }
    string Add(string source,byte[] buffer,CancellationToken ct){
        Engine.Local(source);
        if(string.Equals(Path.GetDirectoryName(source),Objects,StringComparison.OrdinalIgnoreCase))return source;
        string temp=Path.Combine(Root,Guid.NewGuid().ToString("N")+".part");
        try{
            using(var sha=System.Security.Cryptography.SHA256.Create())
            using(var input=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan)){
                using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.SequentialScan)){
                    int n;
                    while((n=input.Read(buffer,0,buffer.Length))>0){
                        ct.ThrowIfCancellationRequested();
                        sha.TransformBlock(buffer,0,n,buffer,0);output.Write(buffer,0,n);
                    }
                    output.Flush(true);
                }
                sha.TransformFinalBlock(buffer,0,0);
                if(input.Length==0)throw new IOException("素材为空");
                string ext=Path.GetExtension(source).ToLowerInvariant();
                if(!Regex.IsMatch(ext,@"^\.[a-z0-9]{1,12}$"))ext=".media";
                string target=Path.Combine(Objects,BitConverter.ToString(sha.Hash).Replace("-","").ToLowerInvariant()+ext);
                if(!File.Exists(target))File.Move(temp,target);
                else if(new FileInfo(target).Length!=input.Length)File.Replace(temp,target,null);
                return target;
            }
        }finally{File.Delete(temp);}
    }
    public long Bytes {get;private set;}
    public sealed class Record {
        public string FileName,Title;
        public DateTime Saved;
    }
    public string Store(Project p,CancellationToken ct){
        return Locked(()=>{
            string name=Path.Combine(Root,DateTime.UtcNow.Ticks+"-"+Guid.NewGuid().ToString("N")+".fcproj");
            var copy=p.Clone();
            var map=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            var buffer=new byte[262144];
            try{
                foreach(var src in Sources(p).Distinct(StringComparer.OrdinalIgnoreCase))map[src]=Add(src,buffer,ct);
                foreach(var c in copy.Clips){if(string.IsNullOrEmpty(c.OriginalName))c.OriginalName=Path.GetFileName(c.FileName);c.FileName=map[c.FileName];}
                foreach(var t in copy.Tracks)t.File=map[t.File];
                if(!string.IsNullOrEmpty(copy.Music))copy.Music=map[copy.Music];
                if(copy.Pip!=null)copy.Pip.Source.FileName=map[copy.Pip.Source.FileName];
                copy.RecordTitle=copy.Clips[0].OriginalName+"  ·  "+copy.Clips.Count+" 段";
                ct.ThrowIfCancellationRequested();
                copy.Save(name);
                try{Project.Load(name);}catch{File.Delete(name);throw;}
                return name;
            }finally{Sweep();}
        });
    }
    List<Record> Sweep(){
        var keep=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var records=new List<Record>();
        var cutoff=DateTime.UtcNow.AddDays(-Days);
        bool safe=true;
        foreach(string path in Directory.GetFiles(Root,"*.fcproj").OrderByDescending(x=>x,StringComparer.Ordinal)){
            long ticks;
            if(!long.TryParse(Path.GetFileName(path).Split('-')[0],out ticks)||ticks<0||ticks>DateTime.MaxValue.Ticks){safe=false;continue;}
            var when=new DateTime(ticks,DateTimeKind.Utc);
            if(when<cutoff||records.Count>=15){File.Delete(path);continue;}
            var record=new Record{FileName=path,Saved=when.ToLocalTime(),Title="剪辑记录"};
            try{
                using(var xml=XmlReader.Create(path,new XmlReaderSettings{XmlResolver=null,DtdProcessing=DtdProcessing.Prohibit,MaxCharactersInDocument=16777216})){
                    while(xml.Read()){
                        if(xml.NodeType!=XmlNodeType.Element||xml.IsEmptyElement)continue;
                        string k=xml.LocalName;
                        if(k=="RecordTitle")record.Title=xml.ReadString();
                        else if(k=="FileName"||k=="Music"||k=="File")keep.Add(xml.ReadString());
                    }
                }
            }catch(Exception){safe=false;}
            records.Add(record);
        }
        Bytes=0;
        if(safe)foreach(string path in Directory.GetFiles(Objects)){
            if(keep.Contains(path)){Bytes+=new FileInfo(path).Length;continue;}
            try{File.Delete(path);}catch(IOException){} // held open by an active editing session
        }
        foreach(string path in Directory.GetFiles(Root,"*.part"))try{File.Delete(path);}catch(IOException){}
        return records;
    }
    public List<Record> List(){return Locked(()=>Sweep());}
    public List<Record> Remove(IEnumerable<Record> records){
        return Locked(()=>{foreach(var r in records)if(Path.GetDirectoryName(r.FileName)==Root)File.Delete(r.FileName);return Sweep();});
    }
    public bool Owns(string path){return string.Equals(Path.GetDirectoryName(path),Objects,StringComparison.OrdinalIgnoreCase);}
    // Successful homogeneous export operations get one vote, regardless of batch size.
    public static string TypeOf(IEnumerable<string> names){
        var types=names.Select(x=>Path.GetExtension(x).ToLowerInvariant().Replace(".jpeg",".jpg")).Distinct().Take(2).ToArray();
        return types.Length==1&&Regex.IsMatch(types[0],@"^\.[a-z0-9]{1,10}$")?types[0]:null;
    }
    public string Habit(string key,string justSaved=null){
        if(key==null||!Regex.IsMatch(key,@"^\.[a-z0-9]{1,10}$"))return null;
        try{return Locked<string>(()=>{
            string file=Path.Combine(Root,"votes"+key+".txt");
            var record=File.Exists(file)?File.ReadAllLines(file).Take(25).ToList():new List<string>();
            if(justSaved!=null){
                var next=NextHabit(record,justSaved);
                Engine.Atomic(file,tmp=>File.WriteAllLines(tmp,next));
                return null;
            }
            return PredictHabit(record);
        });}catch(Exception){return null;}
    }
    static string QualifiedHabit(IList<string> votes){
        int n=Math.Min(24,votes.Count);
        if(n<10)return null;
        string last=votes[0];int agree=0;
        for(int i=0;i<n;i++)if(votes[i]==last)agree++;
        return agree*5>=n*4&&(votes[1]==last||votes[2]==last)?last:null;
    }
    static bool HasHabitState(IList<string> record){return record.Count>0&&record[0].StartsWith("#habit|",StringComparison.Ordinal);}
    internal static string PredictHabit(IList<string> record){
        if(!HasHabitState(record))return QualifiedHabit(record);
        var state=record[0].Split('|');
        return state.Length==3&&state[1]!="-"?state[1]:null;
    }
    internal static List<string> NextHabit(IList<string> record,string saved){
        string previous=PredictHabit(record);
        int misses=HasHabitState(record)&&record[0].EndsWith("|1",StringComparison.Ordinal)?1:0;
        var votes=record.Skip(HasHabitState(record)?1:0).Take(23).ToList();
        votes.Insert(0,saved);
        string current=QualifiedHabit(votes);
        if(current!=null){previous=current;misses=0;}
        else if(previous!=null&&saved!=previous&&++misses>=2){previous=null;misses=0;}
        votes.Insert(0,"#habit|"+(previous??"-")+"|"+misses);
        return votes;
    }
}
static class Routes {
    public const string Still="jpg png webpl webp bmp tiff tga ico ppm pgm pbm pam avif jp2";
    public const string Text="txt docx md html odt epub rtf fb2";
    public const string Audio="mp3 m4a wav flac opus";
    public static bool In(string list,string key){return (" "+list+" ").Contains(" "+key+" ");}
    public static string Kind(string file){
        string ext=Path.GetExtension(file).TrimStart('.').ToLowerInvariant();
        if(ext=="pdf")return "pdf";
        if(In("txt md log csv tsv srt vtt json xml yml yaml html htm ini docx odt",ext))return "text";
        if(In("mp3 m4a flac wav opus ogg aac wma aiff",ext))return "audio";
        return "media";
    }
    public static string Suffix(string key){return key=="webpl"?".webp":"."+key;}
    public static string Format(string file){
        string ext=Path.GetExtension(file).TrimStart('.').ToLowerInvariant();
        return ext=="jpeg"||ext=="jfif"?"jpg":ext=="tif"?"tiff":ext;
    }
    public static string Label(string key){
        switch(key){
            case "raw":return "原格式";
            case "mp4":return "MP4  视频";
            case "gif":return "GIF  动图";
            case "jp2":return "JPEG 2000  无损 RGB";
            case "jpg":return "JPEG  图片";
            case "png":return "PNG  无损";
            case "webpl":return "WebP  有损";
            case "webp":return "WebP  无损";
            case "pdf":return "PDF  文档";
            case "ico":return "ICO  多尺寸图标";
            case "md":return "Markdown  正文";
            case "txt":return "TXT  纯文本";
            case "m4a":return "M4A  AAC";
            case "mkv":return "MKV  原始流封装";
            default:return key.ToUpperInvariant();
        }
    }
    public static string[] Choices(string kind,IList<Clip> clips){
        string keys;
        switch(kind){
            case "pdf":keys="raw pdf "+Still+" "+Text;break;
            case "text":keys="raw "+Text;break;
            case "audio":keys="raw "+Audio;break;
            default:
                if(clips.Count==0)return new[]{"mp4","gif","raw"};
                keys="raw ";
                if(clips.All(c=>c.Photo||c.Gif))keys+=Still+" pdf ";
                keys+="mp4 gif";
                if(clips.All(c=>!c.Photo&&!c.Gif)){
                    if(clips.All(c=>c.Audio))keys+=" "+Audio;
                    keys+=" mkv";
                }
                break;
        }
        return keys.Split(' ');
    }
    public static void Icon(string file,string path,CancellationToken ct){
        Engine.Atomic(path,tmp=>{
            int[] sizes={16,32,48,64,128,256};
            string image=tmp+".png";
            try{
                using(var stream=File.Create(tmp))using(var output=new BinaryWriter(stream)){
                    output.Write((ushort)0);output.Write((ushort)1);output.Write((ushort)sizes.Length);
                    int offset=6+16*sizes.Length;
                    for(int i=0;i<sizes.Length;i++){
                        int n=sizes[i];ct.ThrowIfCancellationRequested();
                        Engine.Run(Engine.Input(file)+"-vf \"format=rgba,scale="+n+":"+n+":force_original_aspect_ratio=decrease:flags=lanczos,pad="+n+":"+n+":(ow-iw)/2:(oh-ih)/2:color=black@0\" -frames:v 1 -an -update 1 "+Engine.Q(image),ct);
                        byte[] bytes=File.ReadAllBytes(image);
                        stream.Position=6+16*i;output.Write((byte)(n%256));output.Write((byte)(n%256));output.Write((ushort)0);
                        output.Write((ushort)1);output.Write((ushort)32);output.Write(bytes.Length);output.Write(offset);
                        stream.Position=offset;output.Write(bytes);offset+=bytes.Length;
                    }
                }
            }finally{File.Delete(image);}
        });
    }
    public static void Picture(string file,string output,string key,int tier,long budget,CancellationToken ct,int edge=0,int quality=0){
        if(key=="ico"){Icon(file,output,ct);return;}
        if(StillExport.Supports(Suffix(key))){
            new StillExport{Tier=tier,Limit=budget,Lossy=key=="webpl",ManualEdge=edge,ManualQuality=quality}.Save(file,output,ct);return;
        }
        Engine.ConvertOne(file,output,ct);
    }
    public static void PdfImages(string[] files,string target,CancellationToken ct){
        Engine.Atomic(target,tmp=>{
            using(var dst=File.Create(tmp)){
                var offsets=new List<long>();
                Action<string> emit=s=>{var bytes=Encoding.ASCII.GetBytes(s);dst.Write(bytes,0,bytes.Length);};
                Action<string> obj=s=>{offsets.Add(dst.Position);emit(offsets.Count+" 0 obj\n"+s+"\n");};
                emit("%PDF-1.4\n");
                obj("<< /Type /Catalog /Pages 2 0 R >>\nendobj");
                obj("<< /Type /Pages /Kids ["+string.Join(" ",Enumerable.Range(0,files.Length).Select(i=>(3+3*i)+" 0 R"))+"] /Count "+files.Length+" >>\nendobj");
                int count=files.Length;
                var clips=new Clip[count];
                var jpegs=new string[count];
                for(int idx=0;idx<count;idx++)jpegs[idx]=tmp+"."+idx+".jpg";
                try{
                    if(count>1){
                        int workers=Math.Max(2,Math.Min(4,Environment.ProcessorCount));
                        Parallel.For(0,count,new ParallelOptions{CancellationToken=ct,MaxDegreeOfParallelism=workers},idx=>{
                            ct.ThrowIfCancellationRequested();
                            var c=Engine.Probe(files[idx],ct);
                            if(!c.Photo&&!c.Gif)throw new IOException("请使用图片生成 PDF");
                            new StillExport{Tier=5,ManualQuality=100}.Save(files[idx],jpegs[idx],ct);
                            clips[idx]=c;
                        });
                    }else if(count==1){
                        ct.ThrowIfCancellationRequested();
                        var c=Engine.Probe(files[0],ct);
                        if(!c.Photo&&!c.Gif)throw new IOException("请使用图片生成 PDF");
                        new StillExport{Tier=5,ManualQuality=100}.Save(files[0],jpegs[0],ct);
                        clips[0]=c;
                    }
                    for(int idx=0;idx<count;idx++){
                        ct.ThrowIfCancellationRequested();
                        var c=clips[idx];
                        double scale=Math.Min(.75,12000.0/Math.Max(c.W,c.H));
                        string w=Engine.N(c.W*scale),h=Engine.N(c.H*scale);int number=offsets.Count+2;
                        obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 "+w+" "+h+"] /Resources << /XObject << /Im "+number+" 0 R >> >> /Contents "+(number+1)+" 0 R >>\nendobj");
                        using(var src=File.OpenRead(jpegs[idx])){
                            obj("<< /Type /XObject /Subtype /Image /Width "+c.W+" /Height "+c.H+" /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length "+src.Length+" >>\nstream");
                            src.CopyTo(dst);emit("\nendstream\nendobj\n");
                        }
                        string ops="q "+w+" 0 0 "+h+" 0 0 cm /Im Do Q";
                        obj("<< /Length "+ops.Length+" >>\nstream\n"+ops+"\nendstream\nendobj");
                    }
                }finally{foreach(string j in jpegs)if(File.Exists(j))File.Delete(j);}
                long xref=dst.Position;
                emit("xref\n0 "+(offsets.Count+1)+"\n0000000000 65535 f \n");
                foreach(long pos in offsets)emit(pos.ToString("D10",Engine.Inv)+" 00000 n \n");
                emit("trailer\n<< /Size "+(offsets.Count+1)+" /Root 1 0 R >>\nstartxref\n"+xref+"\n%%EOF\n");
            }
        });
    }
}

// Same pixel algorithm on Android and Windows. Work on <=512px, warp the original once.
internal sealed class CardEdges {
    private const double RATIO=85.6/54;
    private const int ANGLES=180;
    private int[] rgb;
    private int w,h,left,right,top,bottom;
    private float[] gx,gy;
    private double cx,cy,markX,markY,markSize,bestScore;
    private double[] best;
    private CardEdges(int[] pixels,int width,int height){
        rgb=pixels; w=width; h=height; right=w; bottom=h;
        while(left<w-1 && dark(left,w,h)) left++;
        while(right>left+1 && dark(right-1,w,h)) right--;
        while(top<h-1 && dark(top*w+left,1,right-left)) top++;
        while(bottom>top+1 && dark((bottom-1)*w+left,1,right-left)) bottom--;
        if(left<3) left=0;
        if(right>w-3) right=w;
        if(top<3) top=0;
        if(bottom>h-3) bottom=h;
        if(right-left<w*.16||bottom-top<h*.16){left=top=0;right=w;bottom=h;}
        cx=(left+right)*.5;cy=(top+bottom)*.5;
        findMark();
    }
    private bool dark(int k,int step,int n){
        int allowed=n/18;
        for(int i=0;i<n;i++,k+=step){
            int c=rgb[k];
            if(((c>>16&255)>20||(c>>8&255)>20||(c&255)>20)&&--allowed<0)return false;
        }
        return true;
    }
    // A compact red patch can orient a card. It cannot establish an edge.
    private void findMark(){
        double sx=0,sy=0,ss=0;int count=0;
        for(int y=top;y<bottom;y++)for(int x=left;x<right;x++){
            int c=rgb[y*w+x],r=c>>16&255;
            if(r<105||r-(c>>8&255)<57||r-(c&255)<48)continue;
            sx+=x;sy+=y;ss+=x*x+y*y;count++;
        }
        if(count<Math.Max(20,(right-left)*(bottom-top)*.0015))return;
        double mx=sx/count,my=sy/count;
        if(ss/count-mx*mx-my*my>count*.36)return;
        markX=mx+.5;markY=my+.5;markSize=Math.Sqrt(count);
    }
    private int channel(int p,int step,int shift){
        return ((rgb[p-step]>>shift)&255)+2*((rgb[p]>>shift)&255)+((rgb[p+step]>>shift)&255);
    }
    // Directional Hough votes. Cap strength so text cannot drown out long pale edges.
    private double[][] lines(){
        int radius=(int)Math.Ceiling(Math.Sqrt(w*w+h*h)*.5)+4,bins=radius*2;
        double[] cs=new double[ANGLES],sn=new double[ANGLES];
        float[] votes=new float[ANGLES*bins];
        gx=new float[w*h];gy=new float[w*h];
        for(int a=0;a<ANGLES;a++){
            cs[a]=Math.Cos(a*Math.PI/ANGLES);sn[a]=Math.Sin(a*Math.PI/ANGLES);
        }
        for(int y=top+2;y<bottom-2;y++)for(int x=left+2;x<right-2;x++){
            int p=y*w+x,dx=0,dy=0,m=0;
            for(int shift=0;shift<=16;shift+=8){
                int u=channel(p+1,w,shift)-channel(p-1,w,shift);
                int v=channel(p+w,1,shift)-channel(p-w,1,shift);
                int strength=u*u+v*v;
                if(strength>m){m=strength;dx=u;dy=v;}
            }
            if(m<256)continue;
            double mag=Math.Sqrt(m),weight=Math.Min(1,mag/64);
            gx[p]=(float)(dx*weight/mag);gy[p]=(float)(dy*weight/mag);
            int angle=(int)Math.Floor(Math.Atan2(dy,dx)*ANGLES/Math.PI+.5)+ANGLES;
            for(int k=-15;k<=15;k++){
                int a=(angle+k+ANGLES)%ANGLES;
                double d=(x+.5-cx)*cs[a]+(y+.5-cy)*sn[a]+radius;
                int j=(int)d,b=a*bins+j;
                float v=(float)(weight*(1-.0028*k*k));
                votes[b]+=(float)((1-(d-j))*v);
                votes[b+1]+=(float)((d-j)*v);
            }
        }
        // Suppress near-duplicate angle and distance peaks, retaining a bounded set.
        int slots=84;
        double[][] lines=new double[slots][];
        double cutoff=Math.Max(7,Math.Min(right-left,bottom-top)*.046);
        for(int a=0;a<ANGLES;a++){
            double prev=0,cur=0;
            for(int j=2;j<bins-1;j++){
                int b=a*bins+j;
                double next=votes[b]+.60*(votes[b-1]+votes[b+1]),d=j-1-radius;
                if(cur>=cutoff&&cur>=prev&&cur>next&&Math.Abs(d)>Math.Min(right-left,bottom-top)*.055){
                    double delta=(next-prev)*.5/(2*cur-prev-next);
                    int replace=-1;
                    for(int k=0;k<slots;k++){
                        double[] l=lines[k];
                        if(l==null){replace=k;break;}
                        double dot=l[0]*cs[a]+l[1]*sn[a];
                        if(Math.Abs(dot)>.996&&Math.Abs(l[2]-(dot<0?-d:d))<4.5){replace=k;break;}
                        if(replace<0||lines[replace][3]>l[3])replace=k;
                    }
                    if(lines[replace]==null||lines[replace][3]<cur){
                        double sign=d<0?-1:1;
                        lines[replace]=new double[]{cs[a]*sign,sn[a]*sign,(d+delta)*sign,cur};
                    }
                }
                prev=cur;cur=next;
            }
        }
        return lines;
    }
    private static double dot(double[] a,double[] b){return a[0]*b[0]+a[1]*b[1];}
    private static double cross(double[] a,double[] b){return a[0]*b[1]-a[1]*b[0];}
    private static double length(double x,double y){return Math.Sqrt(x*x+y*y);}
    private static double side(double[] q,int i){return length(q[(i+2)%8]-q[i],q[(i+3)%8]-q[i+1]);}
    private bool corner(double[] a,double[] b,double[] q,int i){
        double z=cross(a,b);
        if(z<.91)return false;
        double x=cx+(a[2]*b[1]-b[2]*a[1])/z,y=cy+(b[2]*a[0]-a[2]*b[0])/z;
        if(x<left-.6||x>right+.6||y<top-.6||y>bottom+.6)return false;
        q[i]=x;q[i+1]=y;return true;
    }
    // Require consistent normals and polarity along the whole side and near both ends.
    private double support(double[] q,int i,double[] line){
        double nx=line[0],ny=line[1],x=q[i],y=q[i+1];
        double dx=q[(i+2)%8]-x,dy=q[(i+3)%8]-y;
        double sum=0,polarity=0,ends=0;
        for(int k=0;k<36;k++){
            double t=.05+(k+.5)*.025,v=0;
            for(int off=-1;off<=1;off++){
                int px=(int)(x+t*dx+nx*off),py=(int)(y+t*dy+ny*off);
                if(px<0||py<0||px>=w||py>=h)continue;
                int p=py*w+px;
                double a=gx[p]*nx+gy[p]*ny,b=gy[p]*nx-gx[p]*ny;
                double s=Math.Max(0,Math.Abs(a)-Math.Abs(b)*.9)*(off==0?1:.84);
                if(s>Math.Abs(v))v=a<0?-s:s;
            }
            sum+=Math.Abs(v);polarity+=v;
            if(k<7||k>=29)ends+=Math.Abs(v);
        }
        return .48*sum/36+.35*Math.Abs(polarity)/36+.17*ends/14;
    }
    // Long lines continuing past both corners are often table edges.
    private double extension(double[] q,int i,double[] line){
        double x=q[i],y=q[i+1],dx=q[(i+2)%8]-x,dy=q[(i+3)%8]-y,sum=0;
        for(int k=0;k<12;k++){
            double t=k<6?-.025-k*.012:1.025+(k-6)*.012;
            int px=(int)(x+t*dx),py=(int)(y+t*dy);
            if(px<0||py<0||px>=w||py>=h)continue;
            int p=py*w+px;
            sum+=Math.Max(0,Math.Abs(gx[p]*line[0]+gy[p]*line[1])-Math.Abs(gy[p]*line[0]-gx[p]*line[1]));
        }
        return sum/12;
    }
    // Chromatic differences help separate a pale card from a parallel shadow.
    private double colourStep(double[] q,int i,double[] line,double step){
        double x=q[i],y=q[i+1],dx=q[(i+2)%8]-x,dy=q[(i+3)%8]-y,red=0,blue=0;
        for(int j=0;j<24;j++){
            double t=.10+(j+.5)/30,px=x+dx*t,py=y+dy*t;
            int ax=(int)(px-line[0]*step),ay=(int)(py-line[1]*step);
            int bx=(int)(px+line[0]*step),by=(int)(py+line[1]*step);
            if(ax<left||ax>=right||ay<top||ay>=bottom||bx<left||bx>=right||by<top||by>=bottom)continue;
            int c=rgb[ay*w+ax],d=rgb[by*w+bx],green=((c>>8)&255)-((d>>8)&255);
            red+=Math.Min(18,Math.Max(-18,((c>>16)&255)-((d>>16)&255)-green));
            blue+=Math.Min(18,Math.Max(-18,(c&255)-(d&255)-green));
        }
        return Math.Min(1,(Math.Abs(red)+Math.Abs(blue))/270);
    }
    private void consider(double[] a,double[] b,double[] c,double[] d,double[] q){
        if(!corner(d,a,q,0)||!corner(a,b,q,2)||!corner(b,c,q,4)||!corner(c,d,q,6))return;
        double s0=side(q,0),s1=side(q,2),s2=side(q,4),s3=side(q,6);
        double width=(s0+s2)*.5,height=(s1+s3)*.5;
        double area=width*height/((right-left)*(bottom-top)),ratio=width/height;
        if(area<.12||area>1.02||ratio<1.38||ratio>1.84||
           Math.Abs(s0-s2)>.30*width||Math.Abs(s1-s3)>.30*height)return;
        double fit=Math.Abs(Math.Log(ratio/RATIO)),shape=dot(a,c)+dot(b,d)+2,mark=0;
        if(markSize>0&&markSize/width>.075&&markSize/width<.245){
            int i=length(markX-q[0],markY-q[1])<length(markX-q[4],markY-q[5])?0:4;
            double x=markX-q[i],y=markY-q[i+1],ux=q[i+2]-q[i],uy=q[i+3]-q[i+1];
            double vx=q[(i+6)%8]-q[i],vy=q[(i+7)%8]-q[i+1],den=ux*vy-uy*vx;
            double u=(x*vy-y*vx)/den,v=(y*ux-x*uy)/den;
            mark=Math.Max(-.3,.21-1.5*Math.Abs(u-.145)-.54*Math.Abs(v-.245));
        }
        double skew=Math.Abs((a[0]-c[0])*(b[0]-d[0])+(a[1]-c[1])*(b[1]-d[1]))*.25;
        double penalty=.53*fit+1.3*shape+.53*skew+.95*Math.Abs(cross(a,c));
        double bonus=.19*area-penalty+mark,gate=mark<.045?.285:.195;
        if(1.63+bonus<=bestScore)return;
        double e0=support(q,0,a);if(e0<gate)return;
        double e2=support(q,4,c);if(e2<gate)return;
        double e1=support(q,2,b);if(e1<gate)return;
        double e3=support(q,6,d);if(e3<gate)return;
        double low=Math.Min(Math.Min(e0,e1),Math.Min(e2,e3)),mean=(e0+e1+e2+e3)*.25;
        if(mean<.39||(mark<.045&&mean<.53))return;
        if(mark<.045&&Math.Max(Math.Max(e0,e1),Math.Max(e2,e3))<.655)return;
        double score=mean+.23*low+bonus;
        if(score<=.685||score+.4<=bestScore)return;
        double step=Math.Max(2.5,height*.025);
        score+=.10*(colourStep(q,0,a,step)+colourStep(q,2,b,step)+colourStep(q,4,c,step)+colourStep(q,6,d,step));
        score-=.080*(extension(q,0,a)+extension(q,2,b)+extension(q,4,c)+extension(q,6,d));
        if(score>bestScore){bestScore=score;best=(double[])q.Clone();}
    }
    private bool filledFrame(){
        int width=right-left,height=bottom-top;
        if(Math.Abs((double)Math.Max(width,height)/Math.Min(width,height)-RATIO)>.115)return false;
        int n=0,busy=0,step=Math.Max(2,Math.Min(width,height)/50);
        for(int y=top;y<bottom-step;y+=step)for(int x=left;x<right-step;x+=step){
            if(x>left+step&&y>top+step&&x<right-2*step&&y<bottom-2*step)continue;
            int i=y*w+x;
            for(int shift=0;shift<=16;shift+=8){
                int a=rgb[i]>>shift&255,b=rgb[i+step]>>shift&255,c=rgb[i+w*step]>>shift&255;
                busy+=Math.Min(80,Math.Abs(a-b)+Math.Abs(a-c));n++;
            }
        }
        return busy>32*n;
    }
    private double[] detect(){
        if(filledFrame())return null;
        double[][] l=lines();
        double[] q=new double[8];bestScore=.685;
        for(int i=0;i<l.Length&&l[i]!=null;i++)for(int j=i+1;j<l.Length&&l[j]!=null;j++){
            double[] a=l[i],c=l[j];if(dot(a,c)>-.958)continue;
            double small=a[2]+c[2];if(small<Math.Min(right-left,bottom-top)*.24)continue;
            for(int k=0;k<l.Length&&l[k]!=null;k++){
                double[] b=l[k];if(cross(a,b)<.91||cross(b,c)<.91)continue;
                for(int m=0;m<l.Length&&l[m]!=null;m++){
                    double[] d=l[m];if(dot(b,d)>-.958)continue;
                    double big=b[2]+d[2];if(big<1.23*small||big>2.03*small)continue;
                    consider(a,b,c,d,q);
                }
            }
        }
        return best;
    }
    public static double[] locate(int[] rgb,int w,int h){
        if(w<32||h<32||rgb==null||(long)w*h>rgb.Length)return null;
        CardEdges scene=new CardEdges(rgb,w,h);
        double[] q=scene.detect();
        if(q==null){
            // Only reorient an already filled frame with a convincing mark.
            int aw=scene.right-scene.left,ah=scene.bottom-scene.top;
            double aspect=(double)Math.Max(aw,ah)/Math.Min(aw,ah);
            if(Math.Abs(aspect-RATIO)>.09||scene.markSize<.09*Math.Max(aw,ah)||
                    scene.markSize>.22*Math.Max(aw,ah))return null;
            double x=(scene.markX-scene.left)/aw,y=(scene.markY-scene.top)/ah;
            double u=aw>=ah?x:y,v=aw>=ah?y:1-x;
            if(u>.5){u=1-u;v=1-v;}
            if(Math.Abs(u-.145)>.075||Math.Abs(v-.245)>.095)return null;
            q=new double[]{scene.left,scene.top,scene.right,scene.top,scene.right,scene.bottom,scene.left,scene.bottom};
            if(ah>aw)q=shift(q,2);
        }
        scene.orient(q);
        for(int i=0;i<8;i++)q[i]=Math.Max(0,Math.Min(1,q[i]/(i%2==0?w:h)));
        return convex(q)?q:null;
    }
    public static double[] shift(double[] q,int offset){
        double[] moved=new double[8];
        for(int i=0;i<8;i++)moved[i]=q[(i+offset)%8];
        return moved;
    }
    public static bool convex(double[] q){
        if(q==null||q.Length!=8)return false;
        for(int i=0;i<8;i+=2){
            int j=(i+2)%8,k=(i+4)%8;
            double area=(q[j]-q[i])*(q[k+1]-q[i+1])-(q[j+1]-q[i+1])*(q[k]-q[i]);
            if(!(area>.004&&q[i]>=0&&q[i]<=1&&q[i+1]>=0&&q[i+1]<=1))return false;
        }
        return true;
    }
    // Only compare contrast blocks, never read or store printed numbers.
    private int rowEvidence(double[] q,int start){
        int peak=0;
        for(int row=0;row<10;row++){
            double v=.78+row*.015;int blocks=0;
            for(int j=0;j<10;j++){
                int lo=255,hi=0;
                for(int k=0;k<12;k++){
                    double u=.10+(j*12+k)/150.0;
                    int x=(int)((1-v)*((1-u)*q[start]+u*q[start+2])+v*((1-u)*q[(start+6)%8]+u*q[(start+4)%8]));
                    int y=(int)((1-v)*((1-u)*q[start+1]+u*q[start+3])+v*((1-u)*q[(start+7)%8]+u*q[(start+5)%8]));
                    if(x<0||y<0||x>=w||y>=h)continue;
                    int val=(rgb[y*w+x]>>8)&255;
                    lo=Math.Min(lo,val);hi=Math.Max(hi,val);
                }
                if(hi-lo>65&&lo<132)blocks++;
            }
            peak=Math.Max(peak,blocks);
        }
        return peak;
    }
    private void orient(double[] q){
        double dx=q[2]-q[0],dy=q[3]-q[1],width=side(q,0);
        bool flip=Math.Abs(dx)>=Math.Abs(dy)?dx<0:dy<0;
        int lower=rowEvidence(q,0),upper=rowEvidence(q,4);
        if(Math.Max(lower,upper)>=9&&Math.Abs(lower-upper)>=2)flip=upper>lower;
        if(markSize>.07*width&&markSize<.245*width){
            double a=length(markX-q[0],markY-q[1]),b=length(markX-q[4],markY-q[5]);
            if(Math.Min(a,b)<width*.365)flip=b<a;
        }
        if(flip)for(int i=0;i<4;i++){double t=q[i];q[i]=q[i+4];q[i+4]=t;}
    }
}

// Inverse projective sampling from the output rectangle to the source quadrilateral.
internal static class CardRaster {
    internal const int Width=1011,Height=638;
    internal static int[] Warp(int[] input,int w,int h,double[] p,int width=Width,int height=Height){
        if(!CardEdges.convex(p))throw new ArgumentException("请重新调整四角");
        double ax=p[2]-p[4],bx=p[6]-p[4],ay=p[3]-p[5],by=p[7]-p[5];
        double cx=p[0]-p[2]+p[4]-p[6],cy=p[1]-p[3]+p[5]-p[7];
        double den=ax*by-bx*ay,g=(cx*by-bx*cy)/den,k=(ax*cy-cx*ay)/den;
        double a=p[2]*(1+g)-p[0],b=p[6]*(1+k)-p[0],d=p[3]*(1+g)-p[1],e=p[7]*(1+k)-p[1];
        var output=new int[width*height];
        for(int y=0;y<height;y++){
            double v=(y+.5)/height;
            for(int x=0;x<width;x++){
                double u=(x+.5)/width,z=1+g*u+k*v;
                double sx=Math.Max(0,Math.Min(w-1,(a*u+b*v+p[0])*w/z-.5));
                double sy=Math.Max(0,Math.Min(h-1,(d*u+e*v+p[1])*h/z-.5));
                int l=(int)sx,t=(int)sy,r=Math.Min(l+1,w-1),bot=Math.Min(t+1,h-1);
                double fx=sx-l,fy=sy-t;
                int color=unchecked((int)0xff000000);
                for(int n=0;n<24;n+=8){
                    double up=((input[t*w+l]>>n)&255)*(1-fx)+((input[t*w+r]>>n)&255)*fx;
                    double down=((input[bot*w+l]>>n)&255)*(1-fx)+((input[bot*w+r]>>n)&255)*fx;
                    color|=(int)(up*(1-fy)+down*fy+.5)<<n;
                }
                output[y*width+x]=color;
            }
        }
        return output;
    }
    internal sealed class RectifiedResult {
        internal int[] Pixels;internal int Width,Height;internal double Left,Top,Right,Bottom;
    }
    internal static RectifiedResult WarpWithMargins(int[] input,int w,int h,double[] p){
        if(!CardEdges.convex(p))return null;
        double ax=p[2]-p[4],bx=p[6]-p[4],ay=p[3]-p[5],by=p[7]-p[5];
        double cx=p[0]-p[2]+p[4]-p[6],cy=p[1]-p[3]+p[5]-p[7];
        double den=ax*by-bx*ay;if(Math.Abs(den)<1e-12)return null;
        double g=(cx*by-bx*cy)/den,k=(ax*cy-cx*ay)/den;
        double a=p[2]*(1+g)-p[0],b=p[6]*(1+k)-p[0],d=p[3]*(1+g)-p[1],e=p[7]*(1+k)-p[1];
        // Invert 3x3 homography H = [[a, b, p0], [d, e, p1], [g, k, 1]] to map source corners into (u,v)
        double m00=e-p[1]*k, m01=p[0]*k-b, m02=b*p[1]-p[0]*e;
        double m10=p[1]*g-d, m11=a-p[0]*g, m12=p[0]*d-a*p[1];
        double m20=d*k-e*g,  m21=b*g-a*k,  m22=a*e-b*d;
        double minU=0,minV=0,maxU=1,maxV=1;
        double[] cs={0,0, 1,0, 1,1, 0,1};
        for(int i=0;i<8;i+=2){
            double x=cs[i],y=cs[i+1],zz=m20*x+m21*y+m22;
            if(Math.Abs(zz)>1e-6){
                double u=(m00*x+m01*y+m02)/zz,v=(m10*x+m11*y+m12)/zz;
                if(!double.IsNaN(u)&&!double.IsInfinity(u)&&!double.IsNaN(v)&&!double.IsInfinity(v)){
                    minU=Math.Min(minU,u);maxU=Math.Max(maxU,u);
                    minV=Math.Min(minV,v);maxV=Math.Max(maxV,v);
                }
            }
        }
        minU=Math.Max(-0.85,minU);maxU=Math.Min(1.85,maxU);
        minV=Math.Max(-0.85,minV);maxV=Math.Min(1.85,maxV);
        double spanU=Math.Max(1,maxU-minU),spanV=Math.Max(1,maxV-minV);
        double rawW=Width*spanU,rawH=Height*spanV;
        double sc=Math.Min(1.0,1800.0/Math.Max(rawW,rawH));
        int outW=Math.Max(1,(int)Math.Round(rawW*sc)),outH=Math.Max(1,(int)Math.Round(rawH*sc));
        var output=new int[outW*outH];
        int bg=unchecked((int)0xff1a202e);
        for(int y=0;y<outH;y++){
            double v=minV+(y+.5)/outH*spanV;
            for(int x=0;x<outW;x++){
                double u=minU+(x+.5)/outW*spanU,z=1+g*u+k*v;
                if(Math.Abs(z)<1e-6){output[y*outW+x]=bg;continue;}
                double sx=(a*u+b*v+p[0])*w/z-.5,sy=(d*u+e*v+p[1])*h/z-.5;
                if(sx<0||sy<0||sx>w-1||sy>h-1){output[y*outW+x]=bg;continue;}
                int l=(int)sx,t=(int)sy,r=Math.Min(l+1,w-1),bot=Math.Min(t+1,h-1);
                double fx=sx-l,fy=sy-t;
                int color=unchecked((int)0xff000000);
                for(int n=0;n<24;n+=8){
                    double up=((input[t*w+l]>>n)&255)*(1-fx)+((input[t*w+r]>>n)&255)*fx;
                    double down=((input[bot*w+l]>>n)&255)*(1-fx)+((input[bot*w+r]>>n)&255)*fx;
                    color|=(int)(up*(1-fy)+down*fy+.5)<<n;
                }
                output[y*outW+x]=color;
            }
        }
        return new RectifiedResult{Pixels=output,Width=outW,Height=outH,Left=(-minU)/spanU,Top=(-minV)/spanV,Right=(1-minU)/spanU,Bottom=(1-minV)/spanV};
    }
    internal static void Check(){
        int[] pixels=new int[400*240];
        for(int y=0;y<240;y++)for(int x=105;x<295;x++){
            int u=y-20,v=262-x;
            pixels[y*400+x]=u>=0&&u<200&&v>=0&&v<126?
                ((u-29)*(u-29)+(v-31)*(v-31)<289?0xc42430:0xcedde2):0xaea49f;
        }
        var q=CardEdges.locate(pixels,400,240);
        if(q==null||Math.Abs(q[0]*400-263)>4||Math.Abs(q[1]*240-20)>4||
           (Warp(pixels,400,240,q,200,126)[31*200+29]&0xffffff)!=0xc42430||
           CardEdges.locate(new int[96*96],96,96)!=null)
            throw new IOException("身份证自动裁切、旋转或透视校正自检失败");
    }
}

internal static class DocScanEngine {
    // Page positions are evaluated against the current order, including after a drag.
    internal static readonly string[] SCOPE_NAMES = {"应用于全部页面","仅应用首页","仅应用末页",
            "仅应用奇数页","仅应用偶数页","跳过首页","跳过末页","跳过首尾页"};
    internal static bool IncludesPage(int scope,int index,int count) {
        if (index<0 || index>=count) return false;
        switch (scope) {
            case 0: return true;
            case 1: return index==0;
            case 2: return index==count-1;
            case 3: return (index&1)==0;
            case 4: return (index&1)!=0;
            case 5: return index>0;
            case 6: return index<count-1;
            case 7: return index>0 && index<count-1;
            default: return false;
        }
    }


    internal const int FilterOriginal=0,FilterEnhance=1,FilterBw=2,FilterGray=3;
    internal static readonly string[] FilterNames={"原图","扫描增强","黑白文档","灰度"};
    const int OPAQUE=unchecked((int)0xFF000000);
    static readonly int[] ENHANCE_LUT=new int[256],BW_LUT=new int[256],GRAY_LUT=new int[256];
    static DocScanEngine(){
        for(int i=0;i<256;i++){
            ENHANCE_LUT[i]=Math.Min(255,i<110 ? (i*7+5)/10 : 77+((i-110)*178+67)/135);
            GRAY_LUT[i]=Math.Min(255,(i*255+123)/247);
            BW_LUT[i]=i<=187 ? 0 : i>=239 ? 255 : (i-187)*255/52;
        }
    }
    // Document pages do not have the aspect ratio, markings or orientation cues of
    // an ID card. A missing edge is a reason to keep the photograph uncropped.
    internal static double[] LocateDocument(int[] pixels,int w,int h) {
        if (pixels==null || w<32 || h<32 || pixels.Length<(long)w*h) return null;
        int size=w*h;
        int[] lum=new int[size], hist=new int[256];
        long sum=0;
        for (int i=0;i<size;i++) {
            int v=Luma(pixels[i]);
            lum[i]=v; hist[v]++; sum+=v;
        }
        int count=0;
        long lowSum=0;
        double best=0, dark=0, light=0;
        for (int t=0;t<255;t++) {
            count+=hist[t]; lowSum+=(long)t*hist[t];
            if (count==0 || count==size) continue;
            double a=(double)lowSum/count, b=(double)(sum-lowSum)/(size-count);
            double score=(double)count*(size-count)*(b-a)*(b-a);
            if (score>best) { best=score; dark=a; light=b; }
        }
        // A lower second threshold can recover shaded paper. Reject incompatible
        // results instead of guessing which of two different edges is the page.
        double[] result=null;
        int[] work=new int[size], queue=new int[size];
        for (int pass=0;pass<3;pass++) {
            if(pass==2){
                int separation=paperContrast(pixels,w,h,lum);
                if(separation==0) break;
                dark=128;light=128+separation;
            } else if(light-dark<22 || light<90) continue;
            int threshold=(int)(dark+(light-dark)*(pass==1 ? .31 : .53));
            for (int i=0;i<size;i++) work[i]=0;
            for (int y=1;y<h-1;y++) for (int x=1;x<w-1;x++) {
                int i=y*w+x;
                if (lum[i]<threshold) continue;
                int n=(lum[i-1]>=threshold?1:0)+(lum[i+1]>=threshold?1:0)
                     +(lum[i-w]>=threshold?1:0)+(lum[i+w]>=threshold?1:0);
                if (n>=2) work[i]=1;
            }
            int largest=0, runnerUp=0;
            double[] q=null;
            // Only one dominant connected sheet may supply the four corners.
            for (int i=w+1;i<size-w-1;i++) {
                if (work[i]==0) continue;
                int head=0,tail=1;
                queue[0]=i; work[i]=0;
                int least=w+h,most=-1,left=w+h,right=-w-h,tl=0,tr=0,br=0,bl=0;
                while (head<tail) {
                    int p=queue[head++], x=p%w, y=p/w;
                    if (x+y<least) {least=x+y; tl=p;}
                    if (x+y>most) {most=x+y; br=p;}
                    if (x-y<left) {left=x-y; bl=p;}
                    if (x-y>right) {right=x-y; tr=p;}
                    for (int d=0;d<4;d++) {
                        int next=p+(d==0?-1:d==1?1:d==2?-w:w);
                        if (work[next]!=0) {work[next]=0;queue[tail++]=next;}
                    }
                }
                if (tail>largest) {
                    runnerUp=largest;largest=tail;
                    q=new double[]{tl%w,tl/w,tr%w,tr/w,br%w,br/w,bl%w,bl/w};
                } else runnerUp=Math.Max(runnerUp,tail);
            }
            if (q==null || largest<size*.16 || largest>size*.94 || runnerUp>size*.075) continue;
            if (!pageGeometry(q,w,h)) continue;
            double[] fitted=fitPaperEdges(lum,w,h,q,light-dark);
            if (fitted==null || !pageGeometry(fitted,w,h)) continue;
            if (result!=null) {
                for(int j=0;j<8;j++) if(Math.Abs(result[j]-fitted[j])>Math.Max(3,Math.Min(w,h)*.022)) return null;
            } else result=fitted;
        }
        if (result==null) return null;
        for(int i=0;i<size;i++)lum[i]=Luma(pixels[i]);
        if(contentBeyond(lum,w,h,result))return null;
        for (int i=0;i<8;i++) result[i]/=(i%2==0?w-1:h-1);
        return CardEdges.convex(result)?result:null;
    }

    private static int percentile(int[] histogram,int count) {
        for(int i=0;i<256;i++)if((count-=histogram[i])<=0)return i;
        return 255;
    }

    // Project RGB onto the difference between the typical centre and border.
    // Works for darker paper on light surfaces and equal-luminance colours.
    // A noisy rim or mixed centre must not be enough to propose a cut.
    private static int paperContrast(int[] pixels,int w,int h,int[] signal) {
        int rim=Math.Max(2,Math.Min(w,h)/35);
        int[] delta=new int[3], borderColor=new int[3];
        int a=0,b=0,norm=0;
        for(int c=0;c<3;c++){
            int[] outer=new int[256], core=new int[256];
            a=b=0;
            for(int y=0;y<h;y+=2)for(int x=0;x<w;x+=2){
                int v=(pixels[y*w+x]>>(c*8))&255;
                if(x<rim || y<rim || x>=w-rim || y>=h-rim){ outer[v]++; a++; }
                else if(x>w/3 && x<2*w/3 && y>h/3 && y<2*h/3){ core[v]++; b++; }
            }
            borderColor[c]=percentile(outer,(a+1)/2);
            int center=percentile(core,(b+1)/2);
            if(center<92 || percentile(core,b/4)<center-32) return 0;
            delta[c]=center-borderColor[c];
            norm+=delta[c]*delta[c];
        }
        int scale=(int)Math.Sqrt(norm);
        if(scale<32)return 0;
        int noise=0,agree=0;
        for(int y=0;y<h;y++)for(int x=0;x<w;x++){
            int i=y*w+x,p=pixels[i];
            int d=(((p&255)-borderColor[0])*delta[0]+(((p>>8)&255)-borderColor[1])*delta[1]
                  +(((p>>16)&255)-borderColor[2])*delta[2])/scale;
            signal[i]=Math.Max(0,128+d);
            if(((x|y)&1)!=0)continue;
            if(x<rim || y<rim || x>=w-rim || y>=h-rim){
                if(Math.Abs(d)*3>scale)noise++;
            }else if(x>w/3 && x<2*w/3 && y>h/3 && y<2*h/3){
                if(Math.Abs(d-scale)*3<scale)agree++;
            }
        }
        return noise*7<=a && agree*3>=b*2 ? scale : 0;
    }

    private static bool pageGeometry(double[] q,int w,int h) {
        double[] dx=new double[4],dy=new double[4],length=new double[4];
        double twiceArea=0;
        for (int i=0;i<4;i++) {
            int a=2*i,b=(a+2)%8;
            double x=q[a], y=q[a+1];
            if (x<2 || y<2 || x>w-3 || y>h-3) return false;
            dx[i]=q[b]-x;dy[i]=q[b+1]-y;
            length[i]=Math.Sqrt(dx[i]*dx[i]+dy[i]*dy[i]);
            if (length[i]<Math.Min(w,h)*.24) return false;
            twiceArea+=x*q[b+1]-y*q[b];
            if (dx[i]*(h*.5-y)-dy[i]*(w*.5-x)<=0) return false;
            dx[i]/=length[i];dy[i]/=length[i];
        }
        if (twiceArea<.42*w*h || twiceArea>1.91*w*h) return false;
        for (int i=0;i<4;i++) {
            int next=(i+1)%4,opp=(i+2)%4;
            if (dx[i]*dy[next]-dy[i]*dx[next]<.92) return false;
            if (dx[i]*dx[opp]+dy[i]*dy[opp]>-.967 || length[i]<.74*length[opp]) return false;
        }
        return true;
    }

    private static int paperSample(int[] lum,int w,int h,double x,double y) {
        int ix=(int)Math.Floor(x+.5), iy=(int)Math.Floor(y+.5);
        return ix>=0 && iy>=0 && ix<w && iy<h ? lum[iy*w+ix] : -1;
    }

    // Sample normal to the proposed sides. Require a sustained transition on
    // every quarter of every side. Fit lines from inliers, then intersect them.
    private static double[] fitPaperEdges(int[] lum,int w,int h,double[] q,double contrast) {
        double[] nx=new double[4],ny=new double[4],line=new double[4];
        double need=Math.Max(12,Math.Min(34,contrast*.28));
        for (int side=0; side<4; side++) {
            int a=2*side,b=(a+2)%8;
            double x=q[a],y=q[a+1],vx=q[b]-x,vy=q[b+1]-y;
            double length=Math.Sqrt(vx*vx+vy*vy);
            double u=-vy/length,v=vx/length;
            double st=0,sd=0,stt=0,std=0;
            int hits=0;
            for(int section=0;section<4;section++){
                int local=0;
                for(int j=0;j<10;j++){
                    double t=.045+.91*(section*10+j+.5)/40;
                    double px=x+t*vx,py=y+t*vy;
                    int peak=0,offset=0;
                    for(int delta=-3;delta<=3;delta++){
                        int outside=paperSample(lum,w,h,px+u*(delta-1),py+v*(delta-1));
                        int inside=paperSample(lum,w,h,px+u*(delta+1),py+v*(delta+1));
                        int gradient=inside-outside;
                        if(outside>=0 && (gradient>peak || (gradient==peak && Math.Abs(delta)<Math.Abs(offset)))){
                            peak=gradient;offset=delta;
                        }
                    }
                    if(peak<need) continue;
                    int outer=paperSample(lum,w,h,px+u*(offset-3),py+v*(offset-3));
                    int inner=paperSample(lum,w,h,px+u*(offset+3),py+v*(offset+3));
                    if(outer<0 || inner-outer<need || inner<76)continue;
                    local++;hits++;st+=t;sd+=offset;stt+=t*t;std+=t*offset;
                }
                if(local<5)return null;
            }
            if(hits<29)return null;
            double slope=(hits*std-st*sd)/(hits*stt-st*st);
            double offset0=(sd-slope*st)/hits;
            if(Math.Abs(offset0)>3.5 || Math.Abs(offset0+slope)>3.5)return null;
            nx[side]=u-vx*slope/(length*length);
            ny[side]=v-vy*slope/(length*length);
            line[side]=nx[side]*x+ny[side]*y+offset0-.65;
        }
        double[] result=new double[8];
        for(int i=0;i<4;i++){
            int prev=(i+3)%4;
            double det=nx[prev]*ny[i]-ny[prev]*nx[i];
            if(Math.Abs(det)<.7)return null;
            result[2*i]=(line[prev]*ny[i]-line[i]*ny[prev])/det;
            result[2*i+1]=(nx[prev]*line[i]-nx[i]*line[prev])/det;
        }
        return result;
    }

    // A straight shadow across the entire page can look rectangular. If the
    // adjacent sides continue beyond a corner, or repeated dark strokes lie
    // immediately outside the crop, the rectangle may cut through the page.
    private static bool contentBeyond(int[] lum,int w,int h,double[] q) {
        int extensions=0;
        for(int side=0;side<4;side++){
            int a=side*2,b=(a+2)%8;
            double x=q[a],y=q[a+1],dx=q[b]-x,dy=q[b+1]-y;
            double length=Math.Sqrt(dx*dx+dy*dy);
            dx/=length;dy/=length;
            for(int end=0;end<2;end++){
                int up=0,down=0,n=0;
                for(int j=0;j<16;j++){
                    double t=5+j*Math.Max(1,length/80);
                    t=end==0 ? -t : length+t;
                    double u=x+dx*t,v=y+dy*t;
                    int l=paperSample(lum,w,h,u-3*dy,v+3*dx);
                    int r=paperSample(lum,w,h,u+3*dy,v-3*dx);
                    // An actual edge persists on both sides. Narrow stripes or
                    // wood grain often reverse contrast farther from the seam.
                    int inner=paperSample(lum,w,h,u-10*dy,v+10*dx);
                    int outer=paperSample(lum,w,h,u+10*dy,v-10*dx);
                    if(l<0 || r<0 || inner<0 || outer<0)break;
                    if(l-r>=5 && inner-outer>=5) up++;
                    if(r-l>=5 && outer-inner>=5) down++;
                    n++;
                }
                if(n>=9 && Math.Max(up,down)*5>=n*4) extensions++;
            }
            int lines=0;
            for(int j=0;j<24;j++){
                double t=length*(j+.5)/24;
                double u=x+t*dx,v=y+t*dy;
                int strokes=0,last=-3;
                for(int d=6;d<=Math.Min(65,length*.26);d++){
                    double px=u+dy*d,py=v-dx*d;
                    int mid=paperSample(lum,w,h,px,py);
                    int lo=paperSample(lum,w,h,px-3*dy,py+3*dx);
                    int hi=paperSample(lum,w,h,px+3*dy,py-3*dx);
                    if(hi<0 || mid<0 || lo<0)break;
                    if(d-last>=4 && Math.Min(lo,hi)-mid>Math.Max(14,mid*3/5)){
                        last=d;
                        if(++strokes>=2){lines++;break;}
                    }
                }
            }
            if(lines>=5)return true;
        }
        return extensions>=2;
    }

    internal static Tuple<int,int> TargetSize(int rw,int rh,double[] q){
        double tw=Math.Sqrt(Math.Pow((q[2]-q[0])*rw,2)+Math.Pow((q[3]-q[1])*rh,2));
        double bw=Math.Sqrt(Math.Pow((q[4]-q[6])*rw,2)+Math.Pow((q[5]-q[7])*rh,2));
        double lh=Math.Sqrt(Math.Pow((q[6]-q[0])*rw,2)+Math.Pow((q[7]-q[1])*rh,2));
        double rh2=Math.Sqrt(Math.Pow((q[4]-q[2])*rw,2)+Math.Pow((q[5]-q[3])*rh,2));
        double w=Math.Max(64,Math.Max(tw,bw)),h=Math.Max(64,Math.Max(lh,rh2));
        double sc=Math.Min(1.0,2200.0/Math.Max(w,h));
        return Tuple.Create(Math.Max(1,(int)Math.Round(w*sc)),Math.Max(1,(int)Math.Round(h*sc)));
    }
    static int Mix(int orig,int value,int amount){
        if(amount<=100){
            int alpha=(amount*255+50)/100;
            return (orig*(255-alpha)+value*alpha+127)/255;
        }
        int adjusted=value*110+(value-64)*(amount-100);
        return Math.Max(0,Math.Min(255,(adjusted+55)/110));
    }
    internal static void BlendPixels(int[] original,int[] pixels,int amount){
        if(amount==100)return;
        for(int i=0;i<pixels.Length;i++){
            int a=original==null?0:original[i],b=pixels[i];
            int red=Mix((a>>16)&255,(b>>16)&255,amount);
            int green=Mix((a>>8)&255,(b>>8)&255,amount);
            int blue=Mix(a&255,b&255,amount);
            pixels[i]=OPAQUE|(red<<16)|(green<<8)|blue;
        }
    }

    private static int Luma(int c) {
        return (77*((c>>16)&255)+150*((c>>8)&255)+29*(c&255))>>8;
    }

    // Estimate the colour of the paper, not the average colour of ink + paper.
    // Sample the upper luminance band and reject saturated or single-channel ink.
    // Packed grid samples store local brightness and signed R-Y / B-Y offsets.
    private static int paperTone(int[] pixels,int w,int x0,int y0,int x1,int y1,int high) {
        if (high<36) return 0;
        int n=0,sy=0,sr=0,sb=0;
        for(int y=y0;y<y1;y+=2) for(int x=x0;x<x1;x+=2) {
            int c=pixels[y*w+x],v=Luma(c);
            if(v<high-Math.Max(4,high/16) || v>high+8)continue;
            int r=(c>>16)&255,g=(c>>8)&255,b=c&255;
            int range=Math.Max(r,Math.Max(g,b))-Math.Min(r,Math.Min(g,b));
            if(range>Math.Min(Math.Min(52,6+v*35/100),22+(255-v)/2) || Math.Abs(r-g)>Math.Min(30,4+v/5)
                    || Math.Abs(r+b-2*g)>Math.Max(12,v/7)) continue;
            n++;sy+=v;sr+=r-v;sb+=b-v;
        }
        if(n<4)return 0;
        return (((sy+n/2)/n)<<16)|((128+sr/n)<<8)|(128+sb/n);
    }

    // A tint must be supported by neighbouring patches of similar brightness.
    // Estimate illumination independently of paper brightness so a neutral grey
    // page and coloured illustrations do not acquire an opposite colour cast.
    private static int[] paperField(int[] samples,int w,int h) {
        int[] field=new int[w*h];
        for(int y=0;y<h;y++)for(int x=0;x<w;x++) {
            int k=y*w+x, center=samples[k]>>16;
            if(center==0)continue;
            int n=0,red=0,blue=0,level=0;
            for(int j=Math.Max(0,y-2);j<=Math.Min(h-1,y+2);j++)
                for(int i=Math.Max(0,x-2);i<=Math.Min(w-1,x+2);i++) {
                    int s=samples[j*w+i],v=s>>16;
                    if(v==0 || Math.Abs(v-center)>Math.Max(12,center/6))continue;
                    n++;red+=((s>>8)&255)-128;blue+=(s&255)-128;level+=v;
                }
            if(n<5)continue;
            int dr=red/n, db=blue/n;
            if(Math.Abs(dr)+Math.Abs(db)<3)continue;
            field[k]=(((level+n/2)/n)<<16)|((128+dr)<<8)|(128+db);
        }
        return field;
    }

    // Only remove a thin, continuous band connected to the outside. Isolated
    // marks, colourful ink and rules separated from the edge remain intact.
    private static void CleanEdge(int[] px, int length, int origin, int along, int step, int shortSide) {
        int limit = Math.Max(2, shortSide*3/100);
        int[] widths = new int[length];
        for (int i=0; i<length; i++) {
            int start = origin+i*along, paper = 0;
            for (int offset=limit+1; offset<=limit*2; offset++) paper = Math.Max(paper,Luma(px[start+offset*step]));
            if (paper<122 || Luma(px[start])>paper-42) continue;
            int j=0;
            while (j<limit && Luma(px[start+j*step])<paper-19) {
                int c=px[start+j*step], r=(c>>16)&255, g=(c>>8)&255, b=c&255;
                if (Math.Max(r,Math.Max(g,b))-Math.Min(r,Math.Min(g,b))>68) break;
                j++;
            }
            if (j>0 && Luma(px[start+j*step])>=paper-19 &&
                    Luma(px[start+(j+1)*step])>=paper-25) widths[i]=j;
        }
        int minimum=Math.Max(9,shortSide/24);
        for (int i=0; i<length;) {
            if (widths[i]==0) {i++; continue;}
            int end=i+1;
            while (end<length && widths[end]>0 && Math.Abs(widths[end]-widths[end-1])<=Math.Max(2,limit/5)) end++;
            // Short triangular remnants at the very corner can be much smaller
            // than a normal edge band. Require a taper towards the page interior.
            int span=end-i;
            bool corner=false;
            if ((i==0 || end==length) && span>=4 && span<minimum) {
                int outer=i==0?i:end-1, inner=i==0?end-1:i;
                corner=widths[outer]>=4 && widths[inner]<=widths[outer]/2;
                for (int t=1; t<span && corner; t++) {
                    int next=outer+(i==0?t:-t);
                    if (widths[next]>widths[next+(i==0?-1:1)]+1) corner=false;
                }
            }
            if (span>=minimum || corner) {
                for (int k=i; k<end; k++) {
                    int start=origin+k*along;
                    int sample=px[start+widths[k]*step];
                    for (int j=0; j<widths[k]; j++) px[start+j*step]=sample;
                }
            }
            i=end;
        }
    }

    // Use fine paper estimates near abrupt changes in illumination and a broader
    // estimate to retain strokes spanning a whole block. Work stays linear in pixels.
    internal static void ApplyFilterPixels(int[] pixels,int w,int h,int filterMode) {
        if (pixels==null || w<1 || h<1 || filterMode==FilterOriginal) return;
        int shortSide=Math.Min(w,h);
        if (shortSide>=64) {
            CleanEdge(pixels,h,0,w,1,shortSide);
            CleanEdge(pixels,h,w-1,w,-1,shortSide);
            CleanEdge(pixels,w,0,1,w,shortSide);
            CleanEdge(pixels,w,(h-1)*w,1,-w,shortSide);
        }
        int sw=(w+7)>>3, sh=(h+7)>>3;
        int[] fine=new int[sw*sh], tmp=new int[sw*sh], bg=new int[sw*sh];
        int[] tone=filterMode==FilterEnhance ? new int[sw*sh] : null;
        for (int sy=0; sy<sh; sy++) {
            int y0=sy*8, y1=Math.Min(h,y0+8);
            for (int sx=0; sx<sw; sx++) {
                int x0=sx*8, x1=Math.Min(w,x0+8), hi=0, second=0, count=0;
                for (int y=y0; y<y1; y+=2) {
                    for (int x=x0; x<x1; x+=2) {
                        int v=Luma(pixels[y*w+x]);
                        if (v>=hi) {second=hi; hi=v;}
                        else if (v>second) second=v;
                        count++;
                    }
                }
                fine[sy*sw+sx]=Math.Max(64,count>=8 ? second : hi);
                if(tone!=null)tone[sy*sw+sx]=paperTone(pixels,w,x0,y0,x1,y1,count>=8?second:hi);
            }
        }
        if(tone!=null)tone=paperField(tone,sw,sh);
        int rad=Math.Max(2,Math.Min(12,shortSide/105));
        BoxBlurH(fine,tmp,sw,sh,rad);
        BoxBlurV(tmp,bg,sw,sh,rad);
        BoxBlurH(bg,tmp,sw,sh,rad);
        BoxBlurV(tmp,bg,sw,sh,rad);
        for (int sy=0; sy<sh; sy++) {
            for (int sx=0; sx<sw; sx++) {
                int k=sy*sw+sx, mid=fine[k], sum=mid*2, n=2;
                for (int y=Math.Max(0,sy-1); y<=Math.Min(sh-1,sy+1); y++) {
                    for (int x=Math.Max(0,sx-1); x<=Math.Min(sw-1,sx+1); x++) {
                        int v=fine[y*sw+x];
                        if (Math.Abs(v-mid)<=19) {sum+=v; n++;}
                    }
                }
                int near=(sum+n/2)/n;
                int local=n>=6 && mid>=82 ? (near*7+bg[k]+4)/8 : Math.Max(near,bg[k]);
                bg[k]=Math.Max(85,Math.Max(local,(bg[k]*55)/100));
                // Lower envelope of neighbouring paper blocks for hard shadow transitions.
                // Only use this estimate where the centre itself looks like shaded paper.
                int low=mid;
                for (int v=Math.Max(0,sy-1);v<=Math.Min(sh-1,sy+1);v++)
                    for (int u=Math.Max(0,sx-1);u<=Math.Min(sw-1,sx+1);u++)
                        low=Math.Min(low,fine[v*sw+u]);
                tmp[k]=low;
            }
        }
        // Keep four unmodified luma rows; the output array is updated in place.
        int[] history=new int[4*w];
        for (int y=0; y<h; y++) {
            int rowBase=(y&3)*w;
            for (int x=0;x<w;x++) history[rowBase+x]=Luma(pixels[y*w+x]);
            int fy=Math.Max(0,y*2-7), y0=(fy>>4)*sw, y1=Math.Min(y0+sw,(sh-1)*sw), ay=fy&15;
            for (int x=0; x<w; x++) {
                int fx=Math.Max(0,x*2-7), x0=fx>>4, x1=Math.Min(x0+1,sw-1), ax=fx&15;
                int a=bg[y0+x0]*(16-ax)+bg[y0+x1]*ax, b=bg[y1+x0]*(16-ax)+bg[y1+x1]*ax;
                int paper=(a*(16-ay)+b*ay+128)>>8;
                int idx=y*w+x, c=pixels[idx], r=(c>>16)&255, g=(c>>8)&255, blue=c&255;
                int value=history[rowBase+x];
                // Avoid a dark halo where a real shadow crosses the interpolation grid.
                int k=(y>>3)*sw+(x>>3),block=bg[k];
                if (Math.Abs(block-paper)>7 && Math.Abs(value-block)<Math.Abs(value-paper)) paper=block;
                bool outer=x<8 || y<8 || x>=w-8 || y>=h-8;
                if (value>=82 && value<paper-8 && tmp[k]>=82 && paper-tmp[k]>=14
                        && value>=tmp[k]-(outer?30:9)) {
                    // Require a flat region in two independent directions. A thin
                    // stroke next to a shadow should not be mistaken for background.
                    int left=Math.Max(0,x-3),right=Math.Min(w-1,x+3);
                    int up=Math.Max(0,y-3),down=Math.Min(h-1,y+3);
                    int dx=Math.Min(x+3<w?Math.Abs(Luma(pixels[y*w+right])-value):255,
                            x>=3?Math.Abs(history[rowBase+left]-value):255);
                    int dy=Math.Min(y+3<h?Math.Abs(Luma(pixels[down*w+x])-value):255,
                            y>=3?Math.Abs(history[(up&3)*w+x]-value):255);
                    if (dx<14 && dy<14) paper=Math.Min(paper,outer?value+3:Math.Max(value+3,tmp[k]));
                }
                if (tone!=null && tone[k]!=0) {
                    int tint=tone[k], level=tint>>16;
                    int dr=((tint>>8)&255)-128, db=(tint&255)-128;
                    int dg=-(77*dr+29*db)/150;
                    int strength=Math.Min(256,(value*256)/level);
                    // Only neutralise the colour shared with neighbouring paper.
                    // A large residual indicates ink, a highlight or an illustration.
                    int rr=r-value-(dr*strength)/256, bb=blue-value-(db*strength)/256;
                    int error=Math.Max(Math.Abs(rr),Math.Abs(bb));
                    int limit=Math.Max(6,level/16);
                    if(error<2*limit) {
                        int amount=error<=limit ? strength : strength*(2*limit-error)/limit;
                        r=Math.Max(0,Math.Min(255,r-dr*amount/256));
                        g=Math.Max(0,Math.Min(255,g-dg*amount/256));
                        blue=Math.Max(0,Math.Min(255,blue-db*amount/256));
                        if (error<=limit && Math.Abs(dr-db)>=5 && level<108 && value>=level*7/10) {
                            paper=Math.Min(paper,Math.Max(43,level+1));
                        }
                    }
                }
                int gain=(255<<8)/paper;
                if (filterMode==FilterEnhance) {
                    int nr=ENHANCE_LUT[Math.Min(255,(r*gain+128)>>8)];
                    int ng=ENHANCE_LUT[Math.Min(255,(g*gain+128)>>8)];
                    int nb=ENHANCE_LUT[Math.Min(255,(blue*gain+128)>>8)];
                    pixels[idx]=OPAQUE|(nr<<16)|(ng<<8)|nb;
                } else {
                    int chroma=Math.Max(r,Math.Max(g,blue))-Math.Min(r,Math.Min(g,blue));
                    value=Math.Max(0,value-Math.Max(0,chroma-22)/4);
                    int norm=Math.Min(255,(value*gain+128)>>8);
                    int v=filterMode==FilterBw ? BW_LUT[norm] : GRAY_LUT[norm];
                    pixels[idx]=OPAQUE|(v<<16)|(v<<8)|v;
                }
            }
        }
    }

    static void BoxBlurH(int[] src,int[] dst,int w,int h,int r){
        int win=r*2+1;
        for(int y=0;y<h;y++){
            int row=y*w,sum=src[row]*(r+1);
            for(int x=1;x<=r;x++)sum+=src[row+Math.Min(w-1,x)];
            for(int x=0;x<w;x++){dst[row+x]=sum/win;sum+=src[row+Math.Min(w-1,x+r+1)]-src[row+Math.Max(0,x-r)];}
        }
    }
    static void BoxBlurV(int[] src,int[] dst,int w,int h,int r){
        int win=r*2+1;
        for(int x=0;x<w;x++){
            int sum=src[x]*(r+1);
            for(int y=1;y<=r;y++)sum+=src[Math.Min(h-1,y)*w+x];
            for(int y=0;y<h;y++){dst[y*w+x]=sum/win;sum+=src[Math.Min(h-1,y+r+1)*w+x]-src[Math.Max(0,y-r)*w+x];}
        }
    }
}

// UI start
#if !TEST
// Layout units are independent of output DPI. The same rectangles drive the preview and export.
sealed class CollagePlan {
    internal sealed class Item {
        internal string File;internal BitmapSource Thumb,Detail;internal int W,H,Rotation,Requested;internal bool? Fill=null;internal double X,Y,Scale=1,Trim=0,Left=0,Top=0,Right=0,Bottom=0;
        internal bool Cropped{get{return Left+Top+Right+Bottom>0;}}
        internal double SourceW{get{return W*(1-Left-Right);}}internal double SourceH{get{return H*(1-Top-Bottom);}}
        internal double Ratio{get{return Rotation%180==0?SourceW/SourceH:SourceH/SourceW;}}
    }
    internal readonly List<Rect> Boxes=new List<Rect>();internal double Width=1,Height=1;
    internal static double Limit(double v,double lo,double hi){return Math.Max(lo,Math.Min(hi,v));}
    internal static CollagePlan Build(List<Item> a,int mode,int cols,double g,double e,int comic){
        var p=new CollagePlan();int n=a.Count;if(n==0)return p;double b=1000,y=e;g=Limit(g,0,100);e=Limit(e,0,100);
        if(mode==1){foreach(var i in a){double w=b*i.Ratio;p.Boxes.Add(new Rect(y,e,w,b));y+=w+g;}p.Width=y-g+e;p.Height=b+2*e;}
        else if(mode==2){cols=Math.Max(1,Math.Min(Math.Min(6,n),cols));double c=(b-(cols-1)*g)/cols;for(int k=0;k<n;k++)p.Boxes.Add(new Rect(e+k%cols*(c+g),e+k/cols*(c+g),c,c));p.Width=b+2*e;p.Height=2*e+Math.Ceiling(n/(double)cols)*(c+g)-g;}
        else if(mode==3){foreach(var i in a){double w=Limit(i.Scale,.05,3)*Math.Min(600,600*i.Ratio),h=w/i.Ratio;p.Boxes.Add(new Rect(e+i.X*b-w/2,e+i.Y*b-h/2,w,h));}p.Width=p.Height=b+2*e;}
        else if(mode==4){for(int k=0,row=0;k<n;row++){int count=Math.Min(n-k,(comic==1?row%2==0:row%2==1)?1:2);double h=count==1?b*.59:b*.64;if(count==1)p.Boxes.Add(new Rect(e,y,b,h));else{double available=b-g,f=comic==2?.5:row%2==0?.62:.38;p.Boxes.Add(new Rect(e,y,available*f,h));p.Boxes.Add(new Rect(e+available*f+g,y,available*(1-f),h));}k+=count;y+=h+g;}p.Width=b+2*e;p.Height=y-g+e;}
        else{foreach(var i in a){double h=b/i.Ratio*(1-Limit(i.Trim,0,.8));p.Boxes.Add(new Rect(e,y,b,h));y+=h+g;}p.Width=b+2*e;p.Height=y-g+e;}
        return p;
    }
    internal int Hit(Point p){for(int i=Boxes.Count-1;i>=0;i--)if(Boxes[i].Contains(p))return i;return -1;}
    internal int[] Pixels(double preferred,long budget,int maxSide){double s=Math.Min(Math.Max(.001,preferred),Math.Min(maxSide/Math.Max(Width,Height),Math.Sqrt(budget/(Width*Height))));return new[]{Math.Max(1,(int)Math.Floor(Width*s)),Math.Max(1,(int)Math.Floor(Height*s))};}
    internal static int Diff(int a,int b){return Math.Abs((a>>16&255)-(b>>16&255))+Math.Abs((a>>8&255)-(b>>8&255))+Math.Abs((a&255)-(b&255));}
    internal static int Overlap(int[] a,int ah,int[] b,int bh,int w){
        if(w<16||ah<24||bh<24||a.Length!=w*ah||b.Length!=w*bh)return 0;
        int max=(int)(Math.Min(ah,bh)*.75),min=Math.Max(12,(int)(Math.Min(ah,bh)*.08)),chosen=0;double best=1e9,second=1e9;var scores=Enumerable.Repeat(1e9,max+1).ToArray();
        for(int n=min;n<=max;n++){long err=0,texture=0;int samples=0;for(int y=2;y<n-2;y+=2)for(int x=3;x<w-3;x+=3){int p=a[(ah-n+y)*w+x],q=b[y*w+x],r=b[y*w+x+2];err+=Diff(p,q);texture+=Diff(q,r);samples++;}if(samples==0||texture/(double)samples<12)continue;double score=err/(double)samples;scores[n]=score;if(score<best){best=score;chosen=n;}}
        if(chosen==0||best>13)return 0;for(int n=min;n<=max;n++)if(Math.Abs(n-chosen)>3)second=Math.Min(second,scores[n]);return second-best>=5?chosen:0;
    }
}
#if !TEST
static class DarkWindowHelper {
    const int WM_ERASEBKGND = 0x0014;
    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    const int DWMWA_USE_IMMERSIVE_DARK_MODE_OLD = 19;
    const int DWMWA_CAPTION_COLOR = 35;

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
    [DllImport("user32.dll")]
    static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")]
    static extern int FillRect(IntPtr hDC, ref RECT lprc, IntPtr hbr);
    [DllImport("gdi32.dll")]
    static extern IntPtr CreateSolidBrush(uint crColor);
    [DllImport("gdi32.dll")]
    static extern bool DeleteObject(IntPtr hObject);

    public static void Attach(Window w, bool darkTitleBar = true) {
        if (w == null) return;
        var solid = w.Background as SolidColorBrush;
        Color bg = solid != null ? solid.Color : Color.FromRgb(37, 46, 65);
        uint colorRef = (uint)(bg.R | (bg.G << 8) | (bg.B << 16));
        bool isDark = (bg.R * 299 + bg.G * 587 + bg.B * 114) / 1000 < 128;
        IntPtr brush = IntPtr.Zero;
        w.SourceInitialized += (s, e) => {
            try {
                var hwnd = new System.Windows.Interop.WindowInteropHelper(w).Handle;
                if (hwnd == IntPtr.Zero) return;
                var src = System.Windows.Interop.HwndSource.FromHwnd(hwnd);
                if (src != null) {
                    if (src.CompositionTarget != null) src.CompositionTarget.BackgroundColor = bg;
                    if (brush == IntPtr.Zero) brush = CreateSolidBrush(colorRef);
                    src.AddHook((IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled) => {
                        if (msg == WM_ERASEBKGND && wp != IntPtr.Zero && brush != IntPtr.Zero) {
                            RECT rc;
                            if (GetClientRect(h, out rc)) {
                                FillRect(wp, ref rc, brush);
                                handled = true;
                                return new IntPtr(1);
                            }
                        }
                        return IntPtr.Zero;
                    });
                }
                if (darkTitleBar && isDark) {
                    int on = 1;
                    if (DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int)) != 0)
                        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, ref on, sizeof(int));
                    int cap = (int)colorRef;
                    DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref cap, sizeof(int));
                }
            } catch (Exception) { }
        };
        w.Closed += (s, e) => {
            if (brush != IntPtr.Zero) {
                try { DeleteObject(brush); } catch (Exception) { }
                brush = IntPtr.Zero;
            }
        };
    }
}

sealed class WaveInRecorder : IDisposable {
    const uint WAVE_MAPPER = 0xFFFFFFFFu;
    const uint CALLBACK_EVENT = 0x00050000u;
    const uint WHDR_DONE = 0x00000001u;
    const int SampleRate = 48000;
    const short Channels = 1;
    const short BitsPerSample = 16;
    const int BytesPerSample = Channels * (BitsPerSample / 8);
    const int BufferCount = 6;
    const int BufferBytes = SampleRate * BytesPerSample * 30 / 1000; // 30ms low-latency slices
    const int FadeSamples = SampleRate * 5 / 1000; // 5ms anti-click fade

    [StructLayout(LayoutKind.Sequential)]
    struct WAVEFORMATEX {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WAVEHDR {
        public IntPtr lpData;
        public uint dwBufferLength;
        public uint dwBytesRecorded;
        public IntPtr dwUser;
        public uint dwFlags;
        public uint dwLoops;
        public IntPtr lpNext;
        public IntPtr reserved;
    }

    static readonly int HdrSize = Marshal.SizeOf(typeof(WAVEHDR));
    static readonly int OffBytesRecorded = Marshal.OffsetOf(typeof(WAVEHDR), "dwBytesRecorded").ToInt32();
    static readonly int OffFlags = Marshal.OffsetOf(typeof(WAVEHDR), "dwFlags").ToInt32();

    [DllImport("winmm.dll")] static extern uint waveInGetNumDevs();
    [DllImport("winmm.dll")] static extern uint waveInOpen(out IntPtr phwi, uint uDeviceID, ref WAVEFORMATEX pwfx, IntPtr dwCallback, IntPtr dwInstance, uint fdwOpen);
    [DllImport("winmm.dll")] static extern uint waveInPrepareHeader(IntPtr hwi, IntPtr pwh, uint cbwh);
    [DllImport("winmm.dll")] static extern uint waveInUnprepareHeader(IntPtr hwi, IntPtr pwh, uint cbwh);
    [DllImport("winmm.dll")] static extern uint waveInAddBuffer(IntPtr hwi, IntPtr pwh, uint cbwh);
    [DllImport("winmm.dll")] static extern uint waveInStart(IntPtr hwi);
    [DllImport("winmm.dll")] static extern uint waveInStop(IntPtr hwi);
    [DllImport("winmm.dll")] static extern uint waveInReset(IntPtr hwi);
    [DllImport("winmm.dll")] static extern uint waveInClose(IntPtr hwi);

    IntPtr handle = IntPtr.Zero;
    ManualResetEvent signal;
    FileStream file;
    BufferedStream buffered;
    Thread worker;
    readonly byte[][] buffers = new byte[BufferCount][];
    readonly GCHandle[] dataPins = new GCHandle[BufferCount];
    readonly IntPtr[] hdrPtrs = new IntPtr[BufferCount];
    volatile bool stopping;
    long totalBytes;
    int fadeInDone;
    volatile float peak;
    readonly Stopwatch clock = new Stopwatch();
    public string FilePath { get; private set; }
    public double ElapsedSeconds { get { return clock.Elapsed.TotalSeconds; } }
    public float PeakLevel { get { return peak; } }

    public void Start(string path) {
        if (waveInGetNumDevs() == 0) throw new IOException("未检测到可用的麦克风输入设备");
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        FilePath = path;
        file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read, 65536, FileOptions.SequentialScan);
        WriteWavHeader(file, 0);
        buffered = new BufferedStream(file, 65536);
        signal = new ManualResetEvent(false);

        var fmt = new WAVEFORMATEX {
            wFormatTag = 1,
            nChannels = (ushort)Channels,
            nSamplesPerSec = (uint)SampleRate,
            wBitsPerSample = (ushort)BitsPerSample,
            nBlockAlign = (ushort)BytesPerSample,
            nAvgBytesPerSec = (uint)(SampleRate * BytesPerSample),
            cbSize = 0
        };

        uint rc = waveInOpen(out handle, WAVE_MAPPER, ref fmt, signal.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CALLBACK_EVENT);
        if (rc != 0 || handle == IntPtr.Zero) {
            Cleanup(true);
            throw new IOException("无法打开麦克风（错误码 " + rc + "）");
        }

        try {
            for (int i = 0; i < BufferCount; i++) {
                buffers[i] = new byte[BufferBytes];
                dataPins[i] = GCHandle.Alloc(buffers[i], GCHandleType.Pinned);
                hdrPtrs[i] = Marshal.AllocHGlobal(HdrSize);
                var hdr = new WAVEHDR { lpData = dataPins[i].AddrOfPinnedObject(), dwBufferLength = (uint)BufferBytes };
                Marshal.StructureToPtr(hdr, hdrPtrs[i], false);
                if (waveInPrepareHeader(handle, hdrPtrs[i], (uint)HdrSize) != 0) throw new IOException("麦克风缓冲区准备失败");
                if (waveInAddBuffer(handle, hdrPtrs[i], (uint)HdrSize) != 0) throw new IOException("麦克风缓冲区入队失败");
            }
            if (waveInStart(handle) != 0) throw new IOException("无法启动麦克风录音");
        } catch {
            Cleanup(true);
            throw;
        }

        clock.Restart();
        worker = new Thread(Pump) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "VoiceRecorder" };
        worker.Start();
    }

    void Pump() {
        while (!stopping) {
            signal.WaitOne(25);
            signal.Reset();
            FlushDoneBuffers(true);
        }
        FlushDoneBuffers(false);
    }

    void FlushDoneBuffers(bool requeue) {
        for (int i = 0; i < BufferCount; i++) {
            IntPtr hp = hdrPtrs[i];
            if (hp == IntPtr.Zero) continue;
            uint flags = unchecked((uint)Marshal.ReadInt32(hp, OffFlags));
            if ((flags & WHDR_DONE) == 0) continue;
            int n = Marshal.ReadInt32(hp, OffBytesRecorded);
            if (n > 0 && buffered != null) {
                byte[] buf = buffers[i];
                int maxAbs = 0;
                for (int k = 0; k + 1 < n; k += 2) {
                    int sample = (short)(buf[k] | (buf[k + 1] << 8));
                    if (fadeInDone < FadeSamples) {
                        sample = sample * fadeInDone / FadeSamples;
                        buf[k] = (byte)(sample & 0xFF);
                        buf[k + 1] = (byte)((sample >> 8) & 0xFF);
                        fadeInDone++;
                    }
                    int abs = sample < 0 ? -sample : sample;
                    if (abs > maxAbs) maxAbs = abs;
                }
                peak = Math.Min(1f, maxAbs / 32768f);
                buffered.Write(buf, 0, n);
                Interlocked.Add(ref totalBytes, n);
            }
            if (requeue && !stopping && handle != IntPtr.Zero) {
                Marshal.WriteInt32(hp, OffBytesRecorded, 0);
                Marshal.WriteInt32(hp, OffFlags, unchecked((int)(flags & ~WHDR_DONE)));
                waveInAddBuffer(handle, hp, (uint)HdrSize);
            }
        }
    }

    public double Stop(bool keepFile) {
        stopping = true;
        clock.Stop();
        if (handle != IntPtr.Zero) {
            try { waveInStop(handle); } catch (Exception) { }
            try { waveInReset(handle); } catch (Exception) { }
        }
        if (signal != null) { try { signal.Set(); } catch (Exception) { } }
        if (worker != null) { try { worker.Join(1500); } catch (Exception) { } worker = null; }
        long bytes = Interlocked.Read(ref totalBytes);
        double duration = (double)bytes / (SampleRate * BytesPerSample);
        bool valid = keepFile && bytes >= SampleRate * BytesPerSample * 0.15;
        Cleanup(!valid);
        return valid ? duration : 0;
    }

    void Cleanup(bool deleteFile) {
        if (handle != IntPtr.Zero) {
            for (int i = 0; i < BufferCount; i++) {
                if (hdrPtrs[i] != IntPtr.Zero) {
                    try { waveInUnprepareHeader(handle, hdrPtrs[i], (uint)HdrSize); } catch (Exception) { }
                }
            }
            try { waveInClose(handle); } catch (Exception) { }
            handle = IntPtr.Zero;
        }
        for (int i = 0; i < BufferCount; i++) {
            if (hdrPtrs[i] != IntPtr.Zero) { Marshal.FreeHGlobal(hdrPtrs[i]); hdrPtrs[i] = IntPtr.Zero; }
            if (dataPins[i].IsAllocated) dataPins[i].Free();
        }
        if (buffered != null) {
            try { buffered.Flush(); } catch (Exception) { }
            try { buffered.Dispose(); } catch (Exception) { }
            buffered = null;
        }
        if (file != null) {
            try {
                if (!deleteFile) {
                    long dataLen = Math.Max(0, Interlocked.Read(ref totalBytes));
                    ApplyTailFadeOut(file, dataLen);
                    file.Seek(0, SeekOrigin.Begin);
                    WriteWavHeader(file, (uint)Math.Min(uint.MaxValue - 36, dataLen));
                    file.Flush();
                }
            } catch (Exception) { }
            try { file.Dispose(); } catch (Exception) { }
            file = null;
        }
        if (signal != null) { try { signal.Dispose(); } catch (Exception) { } signal = null; }
        if (deleteFile && !string.IsNullOrEmpty(FilePath)) {
            try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch (Exception) { }
        }
    }

    static void ApplyTailFadeOut(FileStream fs, long dataLen) {
        int fadeBytes = (int)Math.Min(dataLen & ~1L, FadeSamples * BytesPerSample);
        if (fadeBytes < 4) return;
        long offset = 44L + dataLen - fadeBytes;
        byte[] tail = new byte[fadeBytes];
        fs.Seek(offset, SeekOrigin.Begin);
        int read = fs.Read(tail, 0, fadeBytes);
        int samples = read / 2;
        for (int i = 0; i < samples; i++) {
            int s = (short)(tail[i * 2] | (tail[i * 2 + 1] << 8));
            s = s * (samples - 1 - i) / samples;
            tail[i * 2] = (byte)(s & 0xFF);
            tail[i * 2 + 1] = (byte)((s >> 8) & 0xFF);
        }
        fs.Seek(offset, SeekOrigin.Begin);
        fs.Write(tail, 0, read);
    }

    static void WriteWavHeader(Stream s, uint dataLen) {
        using (var bw = new BinaryWriter(s, Encoding.ASCII, true)) {
            bw.Write(Encoding.ASCII.GetBytes("RIFF"));
            bw.Write(dataLen + 36u);
            bw.Write(Encoding.ASCII.GetBytes("WAVE"));
            bw.Write(Encoding.ASCII.GetBytes("fmt "));
            bw.Write(16u);
            bw.Write((ushort)1);
            bw.Write((ushort)Channels);
            bw.Write((uint)SampleRate);
            bw.Write((uint)(SampleRate * BytesPerSample));
            bw.Write((ushort)BytesPerSample);
            bw.Write((ushort)BitsPerSample);
            bw.Write(Encoding.ASCII.GetBytes("data"));
            bw.Write(dataLen);
        }
    }

    public void Dispose() { Stop(false); }
}
#endif

sealed class CollageWindow {
    readonly Window win;readonly List<CollagePlan.Item> photos=new List<CollagePlan.Item>();readonly CancellationTokenSource stop=new CancellationTokenSource();
    readonly Canvas preview=new Canvas{Background=new SolidColorBrush(Color.FromRgb(35,37,44)),ClipToBounds=true};readonly ListBox thumbs=new ListBox{Height=100};
    readonly Button[] modes=new Button[5];readonly ComboBox columns=new ComboBox(),comic=new ComboBox(),background=new ComboBox(),format=new ComboBox();
    readonly Slider gap=new Slider{Minimum=0,Maximum=80,Width=120},edge=new Slider{Minimum=0,Maximum=80,Width=120};readonly TextBlock info=new TextBlock{Margin=new Thickness(8)};
    readonly Button save=new Button{Content="导出拼接图"};
    readonly List<Control> actions=new List<Control>();int selected=-1;bool busy,closed,updating,dragging,moved;int mode,thumbStart=-1;Point last,down,thumbDown;int started=-1;double scale=1,ox,oy;CollagePlan layout;
    int Mode{get{return mode;}}int Cols{get{return columns.SelectedIndex+1;}}int Comic{get{return Math.Max(0,comic.SelectedIndex);}}Brush Bg{get{return new[]{Brushes.White,Brushes.Black,Brushes.Transparent,Brushes.LightGray}[Math.Max(0,background.SelectedIndex)];}}
    static bool IsImage(string p){return Regex.IsMatch(Path.GetExtension(p),@"^\.(png|jpe?g|bmp|tiff?|webp|avif|heic|tga|ico|ppm|pgm|pam|pbm|jp2|jxl|jfif|gif)$",RegexOptions.IgnoreCase);}
    internal CollageWindow(Window owner,IEnumerable<string> initial){
        win=new Window{Owner=owner,Title="图片拼接",Width=1000,Height=740,MinWidth=680,MinHeight=560,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=new SolidColorBrush(Color.FromRgb(245,246,249)),FontFamily=new FontFamily("Microsoft YaHei UI")};
        DarkWindowHelper.Attach(win,false);var root=new DockPanel{Margin=new Thickness(12)};win.Content=root;
        var top=new WrapPanel();DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);ButtonAt(top,"＋ 添加图片",Pick);ButtonAt(top,"删除",()=>{if(Valid()){photos.RemoveAt(selected);selected=Math.Min(selected,photos.Count-1);Refresh(true);}});ButtonAt(top,"旋转",()=>{if(Valid()){photos[selected].Rotation=(photos[selected].Rotation+90)%360;Refresh(false);}});
        var bottom=new StackPanel();DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
        var row=new WrapPanel();bottom.Children.Add(row);string[] names={"纵向","横向","宫格","自由","漫画"};for(int k=0;k<5;k++){int at=k;var button=new Button{Content=ModeTile(k,names[k]),Width=68,Height=52,Margin=new Thickness(3),Padding=new Thickness(2)};modes[k]=button;row.Children.Add(button);actions.Add(button);button.Click+=(sender,args)=>{if(busy)return;mode=at;if(mode==4&&gap.Value==0)gap.Value=10;Refresh(false);};}Choice(row,"",columns,new[]{"1列","2列","3列","4列","5列","6列"},1);Choice(row,"",comic,new[]{"双格优先","大格优先","均分漫画"},1);Choice(row,"背景",background,new[]{"白色","黑色","透明","灰色"},0);Label(row,"间距");row.Children.Add(gap);Label(row,"外边框");row.Children.Add(edge);actions.Add(gap);actions.Add(edge);
        var footer=new WrapPanel();bottom.Children.Add(footer);Choice(footer,"输出格式",format,new[]{"PNG","JPEG","WebP","BMP","TIFF","GIF"},0);save.Margin=new Thickness(8,3,3,3);save.Padding=new Thickness(15,5,15,5);save.Background=new SolidColorBrush(Color.FromRgb(87,87,217));save.Foreground=Brushes.White;footer.Children.Add(save);save.Click+=(s,e)=>Save();footer.Children.Add(info);
        DockPanel.SetDock(thumbs,Dock.Bottom);root.Children.Add(thumbs);thumbs.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty,ScrollBarVisibility.Auto);thumbs.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty,ScrollBarVisibility.Disabled);
        var template=new ItemsPanelTemplate(new FrameworkElementFactory(typeof(StackPanel)));template.VisualTree.SetValue(StackPanel.OrientationProperty,Orientation.Horizontal);thumbs.ItemsPanel=template;thumbs.SelectionChanged+=(s,e)=>{if(!updating&&!busy){selected=thumbs.SelectedIndex;Refresh(false);}};
        thumbs.PreviewMouseLeftButtonDown+=(s,e)=>{thumbDown=e.GetPosition(thumbs);thumbStart=ThumbHit(e.OriginalSource as DependencyObject);};
        thumbs.PreviewMouseMove+=(s,e)=>{if(busy||thumbStart<0||e.LeftButton!=MouseButtonState.Pressed||(e.GetPosition(thumbs)-thumbDown).Length<5)return;int from=thumbStart;thumbStart=-1;var container=thumbs.ItemContainerGenerator.ContainerFromIndex(from) as ListBoxItem;if(container==null)return;container.Opacity=.45;container.RenderTransform=new TranslateTransform(0,-5);try{DragDrop.DoDragDrop(container,new DataObject("FormatConverter.CollageIndex",from),DragDropEffects.Move);}finally{container.Opacity=1;container.RenderTransform=Transform.Identity;}};
        thumbs.AllowDrop=true;thumbs.DragOver+=(s,e)=>{e.Effects=e.Data.GetDataPresent("FormatConverter.CollageIndex")&&ThumbHit(e.OriginalSource as DependencyObject)>=0?DragDropEffects.Move:DragDropEffects.None;e.Handled=true;};thumbs.Drop+=(s,e)=>{if(!busy&&e.Data.GetDataPresent("FormatConverter.CollageIndex")){int from=(int)e.Data.GetData("FormatConverter.CollageIndex"),to=ThumbHit(e.OriginalSource as DependencyObject);Reorder(from,to);e.Handled=true;}};
        RenderOptions.SetBitmapScalingMode(preview,BitmapScalingMode.HighQuality);
        detailTimer.Tick+=(s,e)=>{detailTimer.Stop();RefinePreview();};
        root.Children.Add(preview);preview.SizeChanged+=(s,e)=>Draw();preview.MouseLeftButtonDown+=Down;preview.MouseMove+=MovePointer;preview.MouseLeftButtonUp+=Up;preview.LostMouseCapture+=(s,e)=>{dragging=false;moved=false;Draw();};preview.MouseWheel+=(s,e)=>{if(Mode==3&&Valid()){Zoom(e.Delta>0?1.1:.9);e.Handled=true;}};
        foreach(var box in new[]{columns,comic,background})box.SelectionChanged+=(s,e)=>Refresh(false);gap.ValueChanged+=(s,e)=>Refresh(false);edge.ValueChanged+=(s,e)=>Refresh(false);
        win.Closed+=(s,e)=>{closed=true;detailTimer.Stop();stop.Cancel();};win.Loaded+=(s,e)=>{Refresh(true);var a=initial.Where(IsImage).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();if(a.Length>0)Load(a);else Pick();};
    }
    int ThumbHit(DependencyObject d){if(d==null)return -1;var item=ItemsControl.ContainerFromElement(thumbs,d) as ListBoxItem;return item==null?-1:thumbs.ItemContainerGenerator.IndexFromContainer(item);}
    static StackPanel ModeTile(int k,string title){var tile=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center};var c=new Canvas{Width=24,Height=24,HorizontalAlignment=HorizontalAlignment.Center};Action<double,double,double,double> rect=(x,y,w,h)=>{var shape=new Rectangle{Width=w,Height=h,RadiusX=1,RadiusY=1,Stroke=new SolidColorBrush(Color.FromRgb(87,87,217)),StrokeThickness=1.6};Canvas.SetLeft(shape,x);Canvas.SetTop(shape,y);c.Children.Add(shape);};if(k==0){rect(6,2,12,9);rect(6,13,12,9);}else if(k==1){rect(2,6,9,12);rect(13,6,9,12);}else if(k==2){for(int i=0;i<2;i++)for(int j=0;j<2;j++)rect(2+i*11,2+j*11,9,9);}else if(k==3){rect(2,3,13,12);rect(10,10,12,12);}else{rect(2,2,20,7);rect(2,11,7,11);rect(11,11,11,11);}tile.Children.Add(c);tile.Children.Add(new TextBlock{Text=title,FontSize=12,HorizontalAlignment=HorizontalAlignment.Center});return tile;}
    internal void Show(){win.ShowDialog();}
    static void Label(Panel p,string s){p.Children.Add(new TextBlock{Text=s,Margin=new Thickness(6,5,3,3),VerticalAlignment=VerticalAlignment.Center});}
    void Choice(Panel p,string title,ComboBox c,string[] items,int pos){if(!string.IsNullOrEmpty(title))Label(p,title);foreach(var x in items)c.Items.Add(x);c.SelectedIndex=pos;c.Margin=new Thickness(3);c.MinWidth=76;p.Children.Add(c);actions.Add(c);}
    void ButtonAt(Panel p,string title,Action f){var b=new Button{Content=title,Padding=new Thickness(8,5,8,5),Margin=new Thickness(3),Background=new SolidColorBrush(Color.FromRgb(239,237,252)),Foreground=new SolidColorBrush(Color.FromRgb(87,87,217)),BorderBrush=new SolidColorBrush(Color.FromRgb(87,87,217))};p.Children.Add(b);actions.Add(b);b.Click+=(s,e)=>{if(!busy)f();};}
    bool Valid(){return selected>=0&&selected<photos.Count;}
    void Pick(){if(busy)return;var d=new OpenFileDialog{Title="选择拼接图片",Multiselect=true,Filter="图片|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.heic;*.avif;*.tif;*.tiff;*.ico;*.jp2;*.tga;*.ppm;*.pgm;*.jxl;*.jfif|所有文件|*.*"};if(d.ShowDialog(win)==true)Load(d.FileNames);}
    internal static BitmapSource Read(string file,int cap,CancellationToken ct){
        ct.ThrowIfCancellationRequested();string tmp=null;
        try{
            // WPF handles common formats; FFmpeg handles unsupported codecs and normalizes orientation.
            // Use FFmpeg for all inputs to keep orientation and the first frame consistent.
            tmp=Path.Combine(Path.GetTempPath(),"fc-collage-"+Guid.NewGuid().ToString("N")+".png");
            Engine.Run(Engine.Input(file)+"-frames:v 1 -an -vf "+Engine.Q("scale=w='min(iw,"+cap+")':h='min(ih,"+cap+")':force_original_aspect_ratio=decrease:flags=lanczos")+" -update 1 "+Engine.Q(tmp),ct);
            using(var stream=File.OpenRead(tmp)){var b=new BitmapImage();b.BeginInit();b.CacheOption=BitmapCacheOption.OnLoad;b.StreamSource=stream;b.EndInit();b.Freeze();return b;}
        }finally{if(tmp!=null&&File.Exists(tmp))File.Delete(tmp);}
    }
    async void Load(IEnumerable<string> paths){if(busy||closed)return;var input=paths.Where(IsImage).Distinct(StringComparer.OrdinalIgnoreCase).Where(x=>!photos.Any(p=>string.Equals(x,p.File,StringComparison.OrdinalIgnoreCase))).Take(60-photos.Count).ToArray();if(input.Length==0)return;busy=true;Refresh(false);
        var got=new List<CollagePlan.Item>();var errors=new List<string>();try{await Task.Run(()=>{var itemsOut=new CollagePlan.Item[input.Length];var errsOut=new string[input.Length];int workers=input.Length>1?Math.Max(2,Math.Min(4,Environment.ProcessorCount)):1;Parallel.For(0,input.Length,new ParallelOptions{CancellationToken=stop.Token,MaxDegreeOfParallelism=workers},idx=>{string file=input[idx];stop.Token.ThrowIfCancellationRequested();try{var meta=Engine.Probe(file,stop.Token);var b=Read(file,256,stop.Token);itemsOut[idx]=new CollagePlan.Item{File=file,Thumb=b,W=meta.W,H=meta.H};}catch(Exception ex){stop.Token.ThrowIfCancellationRequested();errsOut[idx]=Path.GetFileName(file)+"："+ex.Message;}});foreach(var it in itemsOut)if(it!=null)got.Add(it);foreach(var er in errsOut)if(er!=null)errors.Add(er);},stop.Token);
        if(!closed){foreach(var p in got){int k=photos.Count;p.X=.2+k%3*.3;p.Y=.2+k/3%3*.3;photos.Add(p);}if(selected<0&&photos.Count>0)selected=0;if(errors.Count>0)MessageBox.Show(win,string.Join("\n",errors.Take(4)),"部分图片无法读取");}}
        catch(OperationCanceledException){}finally{busy=false;if(!closed)Refresh(true);}}
    void Reorder(int from,int to){if(busy||closed||from<0||to<0||from>=photos.Count||to>=photos.Count)return;var p=photos[from];photos.RemoveAt(from);photos.Insert(to,p);selected=to;Refresh(true);}
    void Zoom(double by){if(Mode!=3||!Valid()||busy)return;photos[selected].Scale=CollagePlan.Limit(photos[selected].Scale*by,.05,3);Refresh(false);}
    int[] Dimensions(){double p=.001;foreach(var i in photos){double w=i.Rotation%180==0?i.SourceW:i.SourceH,h=i.Rotation%180==0?i.SourceH:i.SourceW;p=Math.Max(p,(Mode==1?h:w)/1000.0);}if(Mode==2)p*=Math.Min(Cols,Math.Max(1,photos.Count));else if(Mode==4&&photos.Count>1)p*=1.8;else if(Mode==3)p*=1.6;return layout.Pixels(Math.Min(4.096,p),36_000_000,16384);}
    void Refresh(bool rebuild){if(closed)return;layout=CollagePlan.Build(photos,Mode,Cols,gap.Value,edge.Value,Comic);var d=Dimensions();info.Text=busy?"正在处理…":photos.Count+" 张 · "+d[0]+" × "+d[1];
        foreach(var c in actions)c.IsEnabled=!busy;columns.Visibility=Mode==2?Visibility.Visible:Visibility.Collapsed;comic.Visibility=Mode==4?Visibility.Visible:Visibility.Collapsed;for(int k=0;k<5;k++){modes[k].Background=new SolidColorBrush(k==Mode?Color.FromRgb(220,216,255):Color.FromRgb(245,245,249));modes[k].BorderBrush=new SolidColorBrush(k==Mode?Color.FromRgb(87,87,217):Color.FromRgb(214,214,222));}save.IsEnabled=!busy&&photos.Count>0;thumbs.IsEnabled=!busy;
        updating=true;if(rebuild){thumbs.Items.Clear();foreach(var p in photos){var t=new StackPanel{Width=82};t.Children.Add(new Image{Source=p.Thumb,Height=62,Stretch=Stretch.Uniform});t.Children.Add(new TextBlock{Text=Path.GetFileName(p.File),TextTrimming=TextTrimming.CharacterEllipsis,FontSize=10});thumbs.Items.Add(t);}}thumbs.SelectedIndex=selected;updating=false;Draw();}
    static void Paint(DrawingContext dc,BitmapSource src,CollagePlan.Item p,Rect box,int mode){
        dc.PushClip(new RectangleGeometry(box));double trim=mode==0?CollagePlan.Limit(p.Trim,0,.8):0;
        if(trim>0&&p.Rotation==0){int cut=Math.Min(src.PixelHeight-1,(int)Math.Round(src.PixelHeight*trim));var crop=new CroppedBitmap(src,new Int32Rect(0,cut,src.PixelWidth,src.PixelHeight-cut));dc.DrawImage(crop,box);}
        else{if(p.Cropped){int l=Math.Min(src.PixelWidth-1,(int)Math.Round(src.PixelWidth*p.Left)),t=Math.Min(src.PixelHeight-1,(int)Math.Round(src.PixelHeight*p.Top));int r=Math.Max(l+1,Math.Min(src.PixelWidth,(int)Math.Round(src.PixelWidth*(1-p.Right)))),b=Math.Max(t+1,Math.Min(src.PixelHeight,(int)Math.Round(src.PixelHeight*(1-p.Bottom))));src=new CroppedBitmap(src,new Int32Rect(l,t,r-l,b-t));}bool swapped=p.Rotation%180!=0;double sw=swapped?src.PixelHeight:src.PixelWidth,sh=swapped?src.PixelWidth:src.PixelHeight;double s=(p.Fill??(mode==4))?Math.Max(box.Width/sw,box.Height/sh):Math.Min(box.Width/sw,box.Height/sh);double w=src.PixelWidth*s,h=src.PixelHeight*s,cx=box.X+box.Width/2,cy=box.Y+box.Height/2;dc.PushTransform(new RotateTransform(p.Rotation,cx,cy));dc.DrawImage(src,new Rect(cx-w/2,cy-h/2,w,h));dc.Pop();}dc.Pop();
    }
    sealed class DrawingHost:FrameworkElement{readonly DrawingVisual visual;internal DrawingHost(DrawingVisual v){visual=v;AddVisualChild(v);}protected override int VisualChildrenCount{get{return 1;}}protected override Visual GetVisualChild(int i){return visual;}}
    readonly DispatcherTimer detailTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(110)};
    bool refining;
    static Brush Checker(double scale){
        var tile=new DrawingGroup();
        using(var dc=tile.Open()){
            dc.DrawRectangle(Brushes.White,null,new Rect(0,0,2,2));
            dc.DrawRectangle(Brushes.DarkGray,null,new Rect(0,0,1,1));
            dc.DrawRectangle(Brushes.DarkGray,null,new Rect(1,1,1,1));
        }
        var brush=new DrawingBrush(tile){TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,18/scale,18/scale)};
        brush.Freeze();return brush;
    }
    async void RefinePreview(){
        if(closed||busy||refining||dragging||photos.Count==0||layout==null)return;
        int cap=Math.Min(3072,(int)Math.Sqrt(15000000.0/photos.Count));
        double dpi=VisualTreeHelper.GetDpi(preview).DpiScaleX;
        var queue=new List<Tuple<CollagePlan.Item,int>>();
        for(int j=0;j<photos.Count;j++){
            var p=photos[j];var box=layout.Boxes[j];
            double w=p.Rotation%180==0?p.SourceW:p.SourceH,h=p.Rotation%180==0?p.SourceH:p.SourceW;
            double fit=Mode==4?Math.Max(box.Width/w,box.Height/h):Math.Min(box.Width/w,box.Height/h);
            int side=Math.Min(cap,(int)Math.Ceiling(Math.Max(w,h)*Math.Min(1,scale*fit*dpi*1.25)));
            if(p.Requested>cap||p.Requested>2*side){p.Detail=null;p.Requested=0;}
            if(side>256&&side>p.Requested*1.07)queue.Add(Tuple.Create(p,side));
        }
        if(queue.Count==0)return;
        refining=true;
        try{
            foreach(var request in queue.OrderByDescending(x=>photos.IndexOf(x.Item1)==selected)){
                var item=request.Item1;
                if(closed||busy||dragging||!photos.Contains(item))break;
                try{
                    var image=await Task.Run(()=>Read(item.File,request.Item2,stop.Token),stop.Token);
                    if(closed||busy||!photos.Contains(item))break;
                    item.Detail=image;item.Requested=request.Item2;Draw();
                }catch(OperationCanceledException){break;}
                catch(Exception){item.Requested=request.Item2;}
            }
        }finally{refining=false;if(!closed&&!busy)Draw();}
    }
    void Draw(){if(layout==null||preview.ActualWidth<16||preview.ActualHeight<16)return;preview.Children.Clear();if(photos.Count==0)return;if(!refining&&!closed&&!busy&&!dragging){detailTimer.Stop();detailTimer.Start();}scale=Math.Min((preview.ActualWidth-12)/layout.Width,(preview.ActualHeight-12)/layout.Height);ox=(preview.ActualWidth-layout.Width*scale)/2;oy=(preview.ActualHeight-layout.Height*scale)/2;var v=new DrawingVisual();using(var dc=v.RenderOpen()){dc.PushTransform(new TranslateTransform(ox,oy));dc.PushTransform(new ScaleTransform(scale,scale));var rect=new Rect(0,0,layout.Width,layout.Height);dc.PushClip(new RectangleGeometry(rect));dc.DrawRectangle(Bg==Brushes.Transparent?Checker(scale):Bg,null,rect);bool floating=dragging&&moved&&Mode!=3&&started>=0&&started<photos.Count;for(int k=0;k<photos.Count;k++){if(floating&&k==started)dc.DrawRectangle(Brushes.LightGray,null,layout.Boxes[k]);else Paint(dc,photos[k].Detail??photos[k].Thumb,photos[k],layout.Boxes[k],Mode);}if(Valid())dc.DrawRectangle(null,new Pen(Brushes.MediumPurple,2/scale),layout.Boxes[selected]);dc.Pop();dc.Pop();dc.Pop();if(floating){var b=layout.Boxes[started];double w=b.Width*scale*1.07,h=b.Height*scale*1.07,cx=ox+(b.X+b.Width/2)*scale+last.X-down.X,cy=oy+(b.Y+b.Height/2)*scale+last.Y-down.Y-6;var ghost=new Rect(cx-w/2,cy-h/2,w,h);dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(60,0,0,0)),null,new Rect(ghost.X+3,ghost.Y+4,w,h));Paint(dc,photos[started].Detail??photos[started].Thumb,photos[started],ghost,Mode);}}preview.Children.Add(new DrawingHost(v){IsHitTestVisible=false,Width=preview.ActualWidth,Height=preview.ActualHeight});}
    int Hit(Point p){return layout==null||scale<=0?-1:layout.Hit(new Point((p.X-ox)/scale,(p.Y-oy)/scale));}
    void Down(object sender,MouseButtonEventArgs e){if(busy)return;down=last=e.GetPosition(preview);started=Hit(down);moved=false;dragging=started>=0;if(dragging){selected=started;preview.CaptureMouse();Refresh(false);e.Handled=true;}}
    void MovePointer(object sender,MouseEventArgs e){if(!dragging||busy||e.LeftButton!=MouseButtonState.Pressed)return;var p=e.GetPosition(preview);if((p-down).Length>4)moved=true;if(moved&&Mode==3&&Valid()){var i=photos[selected];i.X=CollagePlan.Limit(i.X+(p.X-last.X)/scale/1000,0,1);i.Y=CollagePlan.Limit(i.Y+(p.Y-last.Y)/scale/1000,0,1);Refresh(false);}last=p;if(moved&&Mode!=3)Draw();}
    void Up(object sender,MouseButtonEventArgs e){if(!dragging)return;int from=started,to=Hit(e.GetPosition(preview));bool reorder=moved&&Mode!=3&&from>=0&&to>=0&&from!=to;dragging=false;moved=false;preview.ReleaseMouseCapture();if(reorder)Reorder(from,to);else Draw();}
    async void Save(){if(busy||photos.Count==0)return;int choice=Math.Max(0,format.SelectedIndex);
        if(Bg==Brushes.Transparent&&(choice==1||choice==3)&&MessageBox.Show(win,"当前格式会把透明区域填为白色。继续导出吗？","透明背景",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        string ext=new[]{".png",".jpg",".webp",".bmp",".tiff",".gif"}[choice];var d=new SaveFileDialog{Title="导出拼接图",Filter=ext.Substring(1).ToUpperInvariant()+"|*"+ext,FileName="拼接_"+DateTime.Now.ToString("yyyyMMdd_HHmmss"),DefaultExt=ext,AddExtension=true};if(d.ShowDialog(win)!=true)return;string target=Path.ChangeExtension(d.FileName,ext);if(photos.Any(p=>string.Equals(p.File,target,StringComparison.OrdinalIgnoreCase))){MessageBox.Show(win,"不能覆盖源图片");return;}if(!string.Equals(d.FileName,target,StringComparison.OrdinalIgnoreCase)&&File.Exists(target)&&MessageBox.Show(win,"替换已有文件？","导出",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        busy=true;Refresh(false);var plan=layout;int[] dims=Dimensions();int mode=Mode;Brush bg=Bg;var token=stop.Token;
        try{
            // WPF rendering objects are thread-affine. Use a dedicated STA worker; only frozen sources cross threads.
            await Sta(()=>{string tmp=Path.Combine(Path.GetTempPath(),"fc-collage-"+Guid.NewGuid().ToString("N")+".png");try{
                var color=((SolidColorBrush)bg).Color;
                using(var bitmap=new System.Drawing.Bitmap(dims[0],dims[1],System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                using(var g=System.Drawing.Graphics.FromImage(bitmap)){
                    g.Clear((choice==1||choice==3)&&color.A==0?System.Drawing.Color.White:System.Drawing.Color.FromArgb(color.A,color.R,color.G,color.B));
                    g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                    g.ScaleTransform((float)(dims[0]/plan.Width),(float)(dims[1]/plan.Height));
                    for(int k=0;k<photos.Count;k++){
                        token.ThrowIfCancellationRequested();var box=plan.Boxes[k];var p=photos[k];int cap=Math.Min(8192,Math.Max(1,(int)Math.Ceiling(Math.Max(box.Width,box.Height)*Math.Max(dims[0]/plan.Width,dims[1]/plan.Height)*1.3/Math.Min(1-p.Left-p.Right,1-p.Top-p.Bottom))));
                        var src=Read(p.File,cap,token);using(var memory=new MemoryStream()){
                            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(src));enc.Save(memory);memory.Position=0;
                            using(var im=new System.Drawing.Bitmap(memory)){
                                var state=g.Save();try{
                                    var r=new System.Drawing.RectangleF((float)box.X,(float)box.Y,(float)box.Width,(float)box.Height);g.SetClip(r,System.Drawing.Drawing2D.CombineMode.Intersect);
                                    double trim=mode==0?CollagePlan.Limit(p.Trim,0,.8):0;
                                    if(trim>0&&p.Rotation==0){int cut=Math.Min(im.Height-1,(int)Math.Round(im.Height*trim));g.DrawImage(im,r,new System.Drawing.RectangleF(0,cut,im.Width,im.Height-cut),System.Drawing.GraphicsUnit.Pixel);}
                                    else{int l=Math.Min(im.Width-1,(int)Math.Round(im.Width*p.Left)),t=Math.Min(im.Height-1,(int)Math.Round(im.Height*p.Top));int rgt=Math.Max(l+1,Math.Min(im.Width,(int)Math.Round(im.Width*(1-p.Right)))),btm=Math.Max(t+1,Math.Min(im.Height,(int)Math.Round(im.Height*(1-p.Bottom))));int cw=rgt-l,ch=btm-t;bool swapped=p.Rotation%180!=0;double sw=swapped?ch:cw,sh=swapped?cw:ch;double z=(p.Fill??(mode==4))?Math.Max(box.Width/sw,box.Height/sh):Math.Min(box.Width/sw,box.Height/sh);float w=(float)(cw*z),h=(float)(ch*z);g.TranslateTransform((float)(box.X+box.Width/2),(float)(box.Y+box.Height/2));g.RotateTransform(p.Rotation);g.DrawImage(im,new System.Drawing.RectangleF(-w/2,-h/2,w,h),new System.Drawing.RectangleF(l,t,cw,ch),System.Drawing.GraphicsUnit.Pixel);}
                                }finally{g.Restore(state);}
                            }
                        }
                    }
                    bitmap.Save(tmp,System.Drawing.Imaging.ImageFormat.Png);
                }
                token.ThrowIfCancellationRequested();if(choice==0)Engine.Atomic(target,path=>File.Copy(tmp,path));else if(choice==5)Engine.Atomic(target,path=>Engine.Run(Engine.Input(tmp)+"-frames:v 1 -an "+Engine.Q(path),token));else Engine.ConvertOne(tmp,target,token);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}},token);
            if(!closed)MessageBox.Show(win,"已保存：\n"+target,"拼接完成");
        }catch(OperationCanceledException){}catch(Exception ex){if(!closed)MessageBox.Show(win,ex.Message,"拼接失败");}finally{busy=false;if(!closed)Refresh(false);}
    }
    internal static Task Sta(Action action,CancellationToken token){var done=new TaskCompletionSource<bool>();var thread=new Thread(()=>{try{token.ThrowIfCancellationRequested();action();done.SetResult(true);}catch(OperationCanceledException){done.SetCanceled();}catch(Exception e){done.SetException(e);}});thread.IsBackground=true;thread.SetApartmentState(ApartmentState.STA);thread.Start();return done.Task;}
}

// Use the same local image store as the photo editor. Projects can reference
// these images after the tool window and the application have closed.
static class GeneratedImages {
    internal static string Folder(){
        string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "QiFormatConverter","PhotoEdits",Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);return dir;
    }
    internal static void Save(BitmapSource source,string path,CancellationToken token){
        Engine.Atomic(path,tmp=>{
            token.ThrowIfCancellationRequested();
            var enc=new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(source));
            using(var stream=File.Create(tmp))enc.Save(stream);
            token.ThrowIfCancellationRequested();
        });
    }
    internal static void Discard(IEnumerable<string> files){
        foreach(string file in files){
            if(string.IsNullOrEmpty(file))continue;
            try{File.Delete(file);}catch(Exception){}
            try{Directory.Delete(Path.GetDirectoryName(file));}catch(Exception){}
        }
    }
}

sealed class CardWindow {
    sealed class Side {
        public string File;
        public BitmapSource Original,Auto,Manual;
        public double[] Detected,Adjusted;
        public BitmapSource View(bool use){return Manual??(use?Auto:null)??Original;}
    }
    sealed class Paper {
        public readonly string Name,Label;
        public readonly double MmW,MmH;
        public readonly int W,H;
        public Paper(string name,double width,double height,int w,int h){
            Name=name;MmW=width;MmH=height;W=w;H=h;
            Label=name+"  ·  "+width+" × "+height+" mm";
        }
    }
    static readonly Paper[] Papers={
        new Paper("A4",210,297,2480,3508),new Paper("A5",148,210,1748,2480),
        new Paper("B5",176,250,2079,2953),new Paper("A3",297,420,3508,4961),
        new Paper("16K",185,260,2185,3071),new Paper("Letter",215.9,279.4,2550,3300),
        new Paper("6寸",102,152,1205,1795)
    };
    static readonly string[] Keys={"jpg","png","pdf","webpl","webp","bmp","tiff"};
    readonly Window win;
    readonly Grid root=new Grid{Margin=new Thickness(20)};
    readonly EditArchive archive;
    readonly CheckBox auto=new CheckBox{Content="自动裁切校正",IsChecked=true,Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center};
    readonly Image preview=new Image{Stretch=Stretch.Uniform,Margin=new Thickness(8)};
    readonly Side[] sides={new Side(),new Side()};
    readonly Image[] slots=new Image[2];
    readonly TextBlock[] hints=new TextBlock[2];
    readonly WrapPanel[] edits=new WrapPanel[2];
    readonly TextBlock status=Label("",13);
    readonly ComboBox paper=new ComboBox(),format=new ComboBox();
    readonly TextBox mark=new TextBox{MaxLength=36,Padding=new Thickness(7),Margin=new Thickness(0,5,0,6)};
    readonly CancellationTokenSource stop=new CancellationTokenSource();
    readonly Button save,home;
    readonly Style buttonStyle;
    bool busy,closed;
    static Brush Ink(byte r,byte g,byte b){return new SolidColorBrush(Color.FromRgb(r,g,b));}
    static TextBlock Label(string text,double size){
        return new TextBlock{Text=text,FontSize=size,Foreground=Brushes.White,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
    }
    Button ButtonFor(string label,Action onClick){
        var b=new Button{Style=buttonStyle,Content=label,Padding=new Thickness(10,7,10,7)};
        b.Click+=(s,e)=>onClick();return b;
    }
    public CardWindow(Window owner,EditArchive history){
        archive=history;buttonStyle=(Style)owner.FindResource(typeof(Button));
        win=new Window{Title="身份证复印件制作",Width=940,Height=770,MinWidth=764,MinHeight=570,
            Background=Ink(34,41,57),FontFamily=owner.FontFamily,FontSize=14,Content=root,
            WindowStartupLocation=WindowStartupLocation.CenterOwner};
        DarkWindowHelper.Attach(win);win.Closed+=(s,e)=>{closed=true;stop.Cancel();};
        root.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(390)});
        root.ColumnDefinitions.Add(new ColumnDefinition());
        var left=new DockPanel{Margin=new Thickness(0,0,18,0)};root.Children.Add(left);
        var head=Label("身份证复印件制作",21);head.FontWeight=FontWeights.Bold;
        DockPanel.SetDock(head,Dock.Top);left.Children.Add(head);
        var row=new DockPanel{Margin=new Thickness(0,8,0,8)};
        var swap=ButtonFor("上下换序",()=>{var tmp=sides[0];sides[0]=sides[1];sides[1]=tmp;Refresh();});
        DockPanel.SetDock(swap,Dock.Right);row.Children.Add(swap);row.Children.Add(auto);
        DockPanel.SetDock(row,Dock.Bottom);left.Children.Add(row);
        var panels=new System.Windows.Controls.Primitives.UniformGrid{Rows=2};
        left.Children.Add(panels);
        for(int i=0;i<2;i++)panels.Children.Add(Slot(i));
        var right=new DockPanel();Grid.SetColumn(right,1);root.Children.Add(right);
        var line=new DockPanel{Margin=new Thickness(0,0,0,8)};
        DockPanel.SetDock(line,Dock.Top);right.Children.Add(line);
        var title=Label("打印预览",18);title.FontWeight=FontWeights.SemiBold;title.Margin=new Thickness(0,0,18,0);
        line.Children.Add(title);
        paper.ItemsSource=Papers.Select(p=>p.Label).ToArray();paper.SelectedIndex=0;paper.Padding=new Thickness(6);
        line.Children.Add(paper);
        var foot=new StackPanel{Margin=new Thickness(0,8,0,0)};
        DockPanel.SetDock(foot,Dock.Bottom);right.Children.Add(foot);
        status.MinHeight=40;status.Foreground=Ink(195,205,225);foot.Children.Add(status);
        foot.Children.Add(Label("用途水印（选填）",13));foot.Children.Add(mark);
        var output=new DockPanel();
        save=ButtonFor("导出复印件",Save);save.Background=Ink(100,89,206);
        home=ButtonFor("保存到主界面",SaveToHome);home.Background=Ink(225,224,255);home.Foreground=Ink(66,57,166);
        DockPanel.SetDock(save,Dock.Right);output.Children.Add(save);
        DockPanel.SetDock(home,Dock.Right);output.Children.Add(home);
        format.ItemsSource=new[]{"JPG","PNG","PDF（打印文档）","WebP（有损）","WebP（无损）","BMP","TIFF（无损）"};
        format.SelectedIndex=Math.Max(0,Array.IndexOf(Keys,archive.Habit(".idcard")));
        format.Margin=new Thickness(0,3,7,3);format.VerticalContentAlignment=VerticalAlignment.Center;
        output.Children.Add(format);foot.Children.Add(output);
        var previewFrame=new Border{CornerRadius=new CornerRadius(10),Background=Ink(45,54,73),Child=preview};
        previewFrame.SizeChanged+=(s,e)=>previewFrame.Clip=new RectangleGeometry(new Rect(e.NewSize),10,10);
        right.Children.Add(previewFrame);
        auto.Checked+=(s,e)=>Refresh();auto.Unchecked+=(s,e)=>Refresh();
        paper.SelectionChanged+=(s,e)=>Refresh();mark.TextChanged+=(s,e)=>Refresh();Refresh();
    }
    public void Show(Window owner){win.Owner=owner;win.ShowDialog();}
    public void CheckLayout(){
        var test=BitmapSource.Create(160,100,96,96,PixelFormats.Bgra32,null,new int[16000],640);
        test.Freeze();sides[0].Original=test;Refresh();
        root.Measure(new Size(748,552));root.Arrange(new Rect(0,0,748,552));
        if(preview.ActualWidth<130||preview.ActualHeight<175||slots[0].ActualHeight<65||!save.IsEnabled||!home.IsEnabled)
            throw new IOException("身份证复印件布局自检失败");
    }
    Border Slot(int i){
        var panel=new DockPanel{Margin=new Thickness(9)};
        var box=new Border{CornerRadius=new CornerRadius(10),Background=Ink(48,57,76),Child=panel,AllowDrop=true,Margin=new Thickness(0,10,0,0)};
        box.Drop+=(s,e)=>{var paths=e.Data.GetData(DataFormats.FileDrop) as string[];
            if(paths!=null&&paths.Length>0&&!busy)Load(i,paths.Take(2).ToArray());e.Handled=true;};
        var header=new DockPanel();DockPanel.SetDock(header,Dock.Top);panel.Children.Add(header);
        var pick=ButtonFor("选择照片",()=>Pick(i));DockPanel.SetDock(pick,Dock.Right);header.Children.Add(pick);
        var paste=ButtonFor("粘贴",()=>Paste(i));DockPanel.SetDock(paste,Dock.Right);header.Children.Add(paste);
        header.Children.Add(Label(i==0?"上方照片":"下方照片",15));
        var tools=edits[i]=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Center};
        DockPanel.SetDock(tools,Dock.Bottom);panel.Children.Add(tools);
        tools.Children.Add(ButtonFor("裁剪/校正",()=>Edit(i)));
        tools.Children.Add(ButtonFor("还原",()=>{sides[i].Manual=null;sides[i].Adjusted=null;Refresh();}));
        tools.Children.Add(ButtonFor("清除",()=>{sides[i]=new Side();Refresh();}));
        var grid=new Grid{Background=Brushes.Transparent,Cursor=Cursors.Hand,Margin=new Thickness(0,5,0,5)};
        slots[i]=new Image{Stretch=Stretch.Uniform};
        hints[i]=Label("＋  点击选择或拖入照片",15);hints[i].HorizontalAlignment=HorizontalAlignment.Center;
        grid.Children.Add(slots[i]);grid.Children.Add(hints[i]);
        grid.MouseLeftButtonUp+=(s,e)=>{if(sides[i].Original==null)Pick(i);else Edit(i);};
        panel.Children.Add(grid);return box;
    }
    void Pick(int i){
        var d=new OpenFileDialog{Title="选择一张或两张照片",Multiselect=true,Filter="图片|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.tif;*.tiff;*.heic;*.avif;*.gif;*.jfif|所有文件|*.*"};
        if(d.ShowDialog(win)==true){
            if(d.FileNames.Length>2){MessageBox.Show(win,"最多选择两张照片");return;}
            Load(i,d.FileNames);
        }
    }
    void Paste(int i){
        try{
            BitmapSource b=Clipboard.GetImage();
            if(b==null){MessageBox.Show(win,"剪贴板中没有图片");return;}
            b=BitmapFrame.Create(b);b.Freeze();Load(i,new string[]{null},b);
        }catch(Exception e){MessageBox.Show(win,e.Message,"无法粘贴图片");}
    }
    static BitmapSource Scaled(BitmapSource src,int limit){
        double scale=Math.Min(1,(double)limit/Math.Max(src.PixelWidth,src.PixelHeight));
        if(scale<1)src=new TransformedBitmap(src,new ScaleTransform(scale,scale));
        if(src.Format!=PixelFormats.Bgra32)src=new FormatConvertedBitmap(src,PixelFormats.Bgra32,null,0);
        src.Freeze();return src;
    }
    static int[] Pixels(BitmapSource src){
        var pixels=new int[src.PixelWidth*src.PixelHeight];src.CopyPixels(pixels,src.PixelWidth*4,0);
        for(int i=0;i<pixels.Length;i++)if((uint)pixels[i]>>24==0)pixels[i]=-1;
        return pixels;
    }
    static BitmapSource Warp(BitmapSource src,double[] q){
        var output=CardRaster.Warp(Pixels(src),src.PixelWidth,src.PixelHeight,q);
        var result=BitmapSource.Create(CardRaster.Width,CardRaster.Height,96,96,PixelFormats.Bgra32,null,output,CardRaster.Width*4);
        result.Freeze();return result;
    }
    static Tuple<BitmapSource,Rect> WarpWithMargins(BitmapSource src,double[] q){
        var res=CardRaster.WarpWithMargins(Pixels(src),src.PixelWidth,src.PixelHeight,q);
        if(res==null)return null;
        var bmp=BitmapSource.Create(res.Width,res.Height,96,96,PixelFormats.Bgra32,null,res.Pixels,res.Width*4);
        bmp.Freeze();
        return Tuple.Create((BitmapSource)bmp,new Rect(res.Left,res.Top,Math.Max(.01,res.Right-res.Left),Math.Max(.01,res.Bottom-res.Top)));
    }
    static Side Analyze(string file,BitmapSource pasted,CancellationToken token){
        var raw=Scaled(pasted??CollageWindow.Read(file,2200,token),2200);
        var thumb=Scaled(raw,512);
        double[] q=CardEdges.locate(Pixels(thumb),thumb.PixelWidth,thumb.PixelHeight);
        return new Side{File=file,Original=raw,Detected=q,Auto=q==null?null:Warp(raw,q)};
    }
    async void Load(int i,string[] files,BitmapSource pasted=null){
        if(busy||closed)return;
        busy=true;root.IsEnabled=false;status.Text="正在读取照片…";
        try{
            var batch=await Task.Run(()=>{var res=new Side[files.Length];int workers=files.Length>1?Math.Max(2,Math.Min(4,Environment.ProcessorCount)):1;Parallel.For(0,files.Length,new ParallelOptions{CancellationToken=stop.Token,MaxDegreeOfParallelism=workers},idx=>{res[idx]=Analyze(files[idx],pasted,stop.Token);});return res;});
            if(closed)return;
            for(int k=0;k<batch.Length;k++)sides[(i+k)%2]=batch[k];
        }catch(Exception e){if(!closed)MessageBox.Show(win,e.Message,"无法读取照片");}
        finally{busy=false;if(!closed){root.IsEnabled=true;Refresh();}}
    }
    void Refresh(){
        if(closed||busy||paper.SelectedIndex<0)return;
        bool use=auto.IsChecked==true,miss=false;
        var p=Papers[paper.SelectedIndex];int loaded=0;
        for(int i=0;i<2;i++){
            Side side=sides[i];var b=side.View(use);slots[i].Source=b;
            hints[i].Visibility=b==null?Visibility.Visible:Visibility.Collapsed;edits[i].IsEnabled=b!=null;
            if(b==null)continue;
            loaded++;miss|=use&&side.Manual==null&&side.Auto==null;
        }
        status.Text=miss?"边缘不明确的图片已保留全图，可点击图片继续编辑。":
            loaded==2?"标准 "+p.Name+" 白底复印件（300 DPI 高清打印）":loaded==1?"已添加一面，可继续添加另一面。":"添加照片后自动排版，打印 PDF 时选择实际大小。";
        home.IsEnabled=save.IsEnabled=loaded>0;
        preview.Source=Compose(slots[0].Source as BitmapSource,slots[1].Source as BitmapSource,p,true,mark.Text.Trim());
    }
    void Edit(int i){
        var side=sides[i];if(busy||side.Original==null)return;
        var src=side.Original;
        var editor=new Window{Owner=win,Title="裁剪/校正",Width=820,Height=650,MinWidth=520,MinHeight=420,Background=Ink(26,32,46),WindowStartupLocation=WindowStartupLocation.CenterOwner};
        DarkWindowHelper.Attach(editor);
        var body=new DockPanel{Margin=new Thickness(14)};editor.Content=body;
        var info=Label("拖动边角裁剪 · 滚轮缩放 · 支持自由旋转",15);info.HorizontalAlignment=HorizontalAlignment.Center;
        DockPanel.SetDock(info,Dock.Top);body.Children.Add(info);
        var bottomBox=new StackPanel{Margin=new Thickness(0,8,0,0)};DockPanel.SetDock(bottomBox,Dock.Bottom);body.Children.Add(bottomBox);
        var angleRow=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,0,0,4)};
        var modeGrid=new Grid{Margin=new Thickness(0,0,0,6)};
        modeGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        modeGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        modeGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        var controls=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Center};
        bottomBox.Children.Add(angleRow);bottomBox.Children.Add(modeGrid);bottomBox.Children.Add(controls);

        var stage=new Canvas{Background=Brushes.Transparent,ClipToBounds=true};body.Children.Add(stage);
        double[] activeQuad=side.Adjusted??(auto.IsChecked==true?side.Detected:null);
        var rectified=activeQuad!=null?WarpWithMargins(src,activeQuad):null;
        BitmapSource initCropBmp=rectified!=null?rectified.Item1:src;
        Rect initCropNorm=rectified!=null?rectified.Item2:Rect.Empty;
        BitmapSource work=initCropBmp,cornerWork=src;
        int rotSteps=0;bool cornerMode=false,lockAspect=false,interacting=false;
        double freeAngle=0,zoom=1,panX=0,panY=0;
        Rect cropBox=Rect.Empty;

        var image=new Image{Source=work,Stretch=Stretch.Fill};stage.Children.Add(image);
        var outsideMask=new System.Windows.Shapes.Path{IsHitTestVisible=false,Fill=Ink(26,32,46)};stage.Children.Add(outsideMask);
        var ring=new Polygon{Stroke=Brushes.Turquoise,StrokeThickness=2,Fill=new SolidColorBrush(Color.FromArgb(45,90,155,210)),Visibility=Visibility.Collapsed};stage.Children.Add(ring);
        var dots=new Ellipse[4];
        for(int k=0;k<4;k++){dots[k]=new Ellipse{Width=17,Height=17,Stroke=Brushes.White,StrokeThickness=2,Fill=Brushes.Turquoise,Cursor=Cursors.Hand,Visibility=Visibility.Collapsed};stage.Children.Add(dots[k]);}
        var cropRect=new Rectangle{Stroke=Brushes.White,StrokeThickness=2,Fill=Brushes.Transparent};stage.Children.Add(cropRect);

        double[] start=side.Adjusted??side.Detected??new[]{.04,.04,.96,.04,.96,.96,.04,.96};
        double[] q=(double[])start.Clone();
        double left=0,top=0,w=1,h=1,baseFit=1;

        var origBtn=ButtonFor("原始图片",()=>{});origBtn.HorizontalAlignment=HorizontalAlignment.Left;origBtn.VerticalAlignment=VerticalAlignment.Center;
        var cropBtn=ButtonFor("裁剪",()=>{});cropBtn.VerticalAlignment=VerticalAlignment.Center;
        var cornerBtn=ButtonFor("四角校正",()=>{});cornerBtn.VerticalAlignment=VerticalAlignment.Center;
        var centerTabs=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        centerTabs.Children.Add(cropBtn);centerTabs.Children.Add(cornerBtn);
        var ratioBtn=ButtonFor("自由比例",()=>{});ratioBtn.HorizontalAlignment=HorizontalAlignment.Right;ratioBtn.VerticalAlignment=VerticalAlignment.Center;
        Grid.SetColumn(origBtn,0);Grid.SetColumn(centerTabs,1);Grid.SetColumn(ratioBtn,2);
        modeGrid.Children.Add(origBtn);modeGrid.Children.Add(centerTabs);modeGrid.Children.Add(ratioBtn);

        var angleText=Label("自由旋转 0°",13);angleText.Margin=new Thickness(0,0,6,0);
        var angleSlider=new Slider{Minimum=-45,Maximum=45,Value=0,Width=150,VerticalAlignment=VerticalAlignment.Center};
        angleRow.Children.Add(angleText);angleRow.Children.Add(angleSlider);

        Action paint=()=>{
            double sw=stage.ActualWidth,sh=stage.ActualHeight;if(sw<10||sh<10)return;
            BitmapSource activeBmp=cornerMode?cornerWork:work;
            baseFit=Math.Max(.0001,Math.Min((sw-44)/activeBmp.PixelWidth,(sh-44)/activeBmp.PixelHeight));
            w=baseFit*activeBmp.PixelWidth;h=baseFit*activeBmp.PixelHeight;
            left=(sw-w)/2;top=(sh-h)/2;
            image.Source=activeBmp;image.Width=w;image.Height=h;
            Canvas.SetLeft(image,left);Canvas.SetTop(image,top);
            if(cornerMode){
                image.RenderTransform=Transform.Identity;
                outsideMask.Visibility=Visibility.Collapsed;
                var points=new PointCollection();
                for(int k=0;k<4;k++){
                    var p=new Point(left+w*q[k*2],top+h*q[k*2+1]);
                    points.Add(p);Canvas.SetLeft(dots[k],p.X-8.5);Canvas.SetTop(dots[k],p.Y-8.5);
                }
                ring.Points=points;
            }else{
                if(cropBox.IsEmpty){
                    if(!initCropNorm.IsEmpty){
                        double cw=Math.Max(1,initCropNorm.Width*w),ch=Math.Max(1,initCropNorm.Height*h);
                        double sFit=Math.Min((sw-44)/cw,(sh-44)/ch);
                        zoom=Math.Max(.6,Math.Min(5,sFit));
                        double normCx=(initCropNorm.Left+initCropNorm.Width/2-.5)*w;
                        double normCy=(initCropNorm.Top+initCropNorm.Height/2-.5)*h;
                        panX=-normCx*zoom;panY=-normCy*zoom;
                        double dispW=cw*zoom,dispH=ch*zoom;
                        cropBox=new Rect((sw-dispW)/2,(sh-dispH)/2,dispW,dispH);
                    }else{
                        cropBox=new Rect(left,top,w,h);
                    }
                }
                var tg=new TransformGroup();
                tg.Children.Add(new ScaleTransform(zoom,zoom,w/2,h/2));
                tg.Children.Add(new RotateTransform(freeAngle,w/2,h/2));
                tg.Children.Add(new TranslateTransform(panX,panY));
                image.RenderTransform=tg;
                Canvas.SetLeft(cropRect,cropBox.Left);Canvas.SetTop(cropRect,cropBox.Top);
                cropRect.Width=Math.Max(1,cropBox.Width);cropRect.Height=Math.Max(1,cropBox.Height);
                outsideMask.Visibility=Visibility.Visible;
                outsideMask.Fill=interacting?new SolidColorBrush(Color.FromArgb(166,0,0,0)):Ink(26,32,46);
                outsideMask.Data=new CombinedGeometry(GeometryCombineMode.Exclude,new RectangleGeometry(new Rect(0,0,sw,sh)),new RectangleGeometry(cropBox));
            }
        };
        Action syncMode=()=>{
            info.Text=cornerMode?"拖动四角贴合边缘位置":"拖动边角裁剪 · 滚轮缩放 · 支持自由旋转";
            cropBtn.Background=cornerMode?Ink(70,81,105):Ink(98,89,174);
            cornerBtn.Background=cornerMode?Ink(98,89,174):Ink(70,81,105);
            origBtn.Visibility=ratioBtn.Visibility=angleRow.Visibility=cornerMode?Visibility.Hidden:Visibility.Visible;
            cropRect.Visibility=cornerMode?Visibility.Collapsed:Visibility.Visible;
            ring.Visibility=cornerMode?Visibility.Visible:Visibility.Collapsed;
            foreach(var d in dots)d.Visibility=cornerMode?Visibility.Visible:Visibility.Collapsed;
            paint();
        };
        cropBtn.Click+=(s,e)=>{if(cornerMode){cornerMode=false;syncMode();}};
        cornerBtn.Click+=(s,e)=>{if(!cornerMode){cornerMode=true;syncMode();}};
        origBtn.Click+=(s,e)=>{
            work=src;initCropNorm=Rect.Empty;freeAngle=0;angleSlider.Value=0;zoom=1;panX=panY=0;
            lockAspect=false;ratioBtn.Content="自由比例";cropBox=Rect.Empty;interacting=false;paint();
        };
        ratioBtn.Click+=(s,e)=>{
            lockAspect=!lockAspect;ratioBtn.Content=lockAspect?"身份证比例":"自由比例";
            if(lockAspect&&!cropBox.IsEmpty){
                double target=85.6/54.0,cx=cropBox.X+cropBox.Width/2,cy=cropBox.Y+cropBox.Height/2,cw=cropBox.Width,ch=cropBox.Height;
                if(cw/Math.Max(1,ch)>target)cw=ch*target;else ch=cw/target;
                cropBox=new Rect(cx-cw/2,cy-ch/2,cw,ch);paint();
            }
        };
        angleSlider.ValueChanged+=(s,e)=>{freeAngle=Math.Round(angleSlider.Value,1);angleText.Text="自由旋转 "+freeAngle.ToString("0.#")+"°";paint();};
        Func<Rect> currentNormCrop=()=>{
            if(cropBox.IsEmpty||w<=0||h<=0||zoom<=0)return initCropNorm;
            double imgL=left+panX+w/2-w*zoom/2, imgT=top+panY+h/2-h*zoom/2;
            double imgW=w*zoom, imgH=h*zoom;
            double nl=Math.Max(0,Math.Min(1,(cropBox.Left-imgL)/imgW));
            double nt=Math.Max(0,Math.Min(1,(cropBox.Top-imgT)/imgH));
            double nr=Math.Max(nl+.02,Math.Min(1,(cropBox.Right-imgL)/imgW));
            double nb=Math.Max(nt+.02,Math.Min(1,(cropBox.Bottom-imgT)/imgH));
            return new Rect(nl,nt,Math.Min(1-nl,nr-nl),Math.Min(1-nt,nb-nt));
        };
        stage.SizeChanged+=(s,e)=>{if(!cornerMode&&!cropBox.IsEmpty)initCropNorm=currentNormCrop();cropBox=Rect.Empty;paint();};
        stage.PreviewMouseWheel+=(s,e)=>{
            if(cornerMode)return;
            interacting=true;
            zoom=Math.Max(.4,Math.Min(6,zoom*(e.Delta>0?1.12:1/1.12)));paint();e.Handled=true;
        };

        int handle=-1,dragMode=0;Point downPt=new Point();Rect startCrop=Rect.Empty;double startPanX=0,startPanY=0;
        stage.MouseLeftButtonDown+=(s,e)=>{
            Point pt=e.GetPosition(stage);downPt=pt;
            if(cornerMode){
                double best=29;handle=-1;
                for(int k=0;k<ring.Points.Count;k++){double delta=(pt-ring.Points[k]).Length;if(delta<best){best=delta;handle=2*k;}}
                if(handle>=0)stage.CaptureMouse();
            }else if(!cropBox.IsEmpty){
                interacting=true;
                double hit=18;startCrop=cropBox;startPanX=panX;startPanY=panY;
                bool nL=Math.Abs(pt.X-cropBox.Left)<=hit&&pt.Y>=cropBox.Top-hit&&pt.Y<=cropBox.Bottom+hit;
                bool nR=Math.Abs(pt.X-cropBox.Right)<=hit&&pt.Y>=cropBox.Top-hit&&pt.Y<=cropBox.Bottom+hit;
                bool nT=Math.Abs(pt.Y-cropBox.Top)<=hit&&pt.X>=cropBox.Left-hit&&pt.X<=cropBox.Right+hit;
                bool nB=Math.Abs(pt.Y-cropBox.Bottom)<=hit&&pt.X>=cropBox.Left-hit&&pt.X<=cropBox.Right+hit;
                dragMode=(nL?1:0)|(nT?2:0)|(nR?4:0)|(nB?8:0);if(dragMode==0)dragMode=16;
                stage.CaptureMouse();paint();
            }
        };
        stage.MouseMove+=(s,e)=>{
            if(!stage.IsMouseCaptured)return;
            var pt=e.GetPosition(stage);
            if(cornerMode){
                if(handle<0)return;
                var next=(double[])q.Clone();
                next[handle]=Math.Max(0,Math.Min(1,(pt.X-left)/w));next[handle+1]=Math.Max(0,Math.Min(1,(pt.Y-top)/h));
                if(CardEdges.convex(next)){q=next;paint();}
            }else if(dragMode>0){
                double dx=pt.X-downPt.X,dy=pt.Y-downPt.Y;
                if(dragMode==16){
                    if(zoom>1.02||Math.Abs(freeAngle)>=.1){panX=startPanX+dx;panY=startPanY+dy;}
                    else{
                        double nl=Math.Max(8,Math.Min(stage.ActualWidth-8-startCrop.Width,startCrop.Left+dx));
                        double nt=Math.Max(8,Math.Min(stage.ActualHeight-8-startCrop.Height,startCrop.Top+dy));
                        cropBox=new Rect(nl,nt,startCrop.Width,startCrop.Height);
                    }
                }else{
                    double minS=40,nl=startCrop.Left,nt=startCrop.Top,nr=startCrop.Right,nb=startCrop.Bottom;
                    if((dragMode&1)!=0)nl=Math.Max(8,Math.Min(nr-minS,startCrop.Left+dx));
                    if((dragMode&4)!=0)nr=Math.Min(stage.ActualWidth-8,Math.Max(nl+minS,startCrop.Right+dx));
                    if((dragMode&2)!=0)nt=Math.Max(8,Math.Min(nb-minS,startCrop.Top+dy));
                    if((dragMode&8)!=0)nb=Math.Min(stage.ActualHeight-8,Math.Max(nt+minS,startCrop.Bottom+dy));
                    cropBox=new Rect(nl,nt,nr-nl,nb-nt);
                    if(lockAspect){
                        double target=85.6/54.0,cx=cropBox.X+cropBox.Width/2,cy=cropBox.Y+cropBox.Height/2,cw=cropBox.Width,ch=cropBox.Height;
                        if(cw/Math.Max(1,ch)>target)cw=ch*target;else ch=cw/target;
                        cropBox=new Rect(cx-cw/2,cy-ch/2,cw,ch);
                    }
                }
                paint();
            }
        };
        stage.MouseLeftButtonUp+=(s,e)=>{handle=-1;dragMode=0;interacting=false;stage.ReleaseMouseCapture();paint();};
        stage.LostMouseCapture+=(s,e)=>{handle=-1;dragMode=0;interacting=false;paint();};

        controls.Children.Add(ButtonFor("取消",editor.Close));
        controls.Children.Add(ButtonFor("重置",()=>{
            work=initCropBmp;cornerWork=src;initCropNorm=rectified!=null?rectified.Item2:Rect.Empty;rotSteps=0;q=(double[])start.Clone();
            freeAngle=0;angleSlider.Value=0;zoom=1;panX=panY=0;lockAspect=false;ratioBtn.Content="自由比例";cropBox=Rect.Empty;interacting=false;paint();
        }));
        controls.Children.Add(ButtonFor("旋转",()=>{
            if(cornerMode){
                var rotated=new TransformedBitmap(cornerWork,new RotateTransform(90));rotated.Freeze();cornerWork=rotated;rotSteps=(rotSteps+1)&3;
                var mapped=new double[8];for(int k=0;k<8;k+=2){mapped[k]=1.0-q[k+1];mapped[k+1]=q[k];}
                q=CardEdges.shift(mapped,6);
            }else{
                var cur=currentNormCrop();
                var rotated=new TransformedBitmap(work,new RotateTransform(90));rotated.Freeze();work=rotated;
                if(!cur.IsEmpty){
                    double nl=Math.Max(0,Math.Min(1,1.0-cur.Bottom)), nt=Math.Max(0,Math.Min(1,cur.Left));
                    double nr=Math.Max(nl+.02,Math.Min(1,1.0-cur.Top)), nb=Math.Max(nt+.02,Math.Min(1,cur.Right));
                    initCropNorm=new Rect(nl,nt,Math.Min(1-nl,nr-nl),Math.Min(1-nt,nb-nt));
                }
                freeAngle=0;angleSlider.Value=0;zoom=1;panX=panY=0;cropBox=Rect.Empty;
            }
            paint();
        }));
        controls.Children.Add(ButtonFor("完成",()=>{
            try{
                if(cornerMode){
                    side.Manual=Warp(cornerWork,q);side.Adjusted=(rotSteps&3)==0?q:null;
                }else{
                    double totalScale=Math.Max(.0001,baseFit*zoom);
                    int outW=Math.Max(1,Math.Min(4096,(int)Math.Round(cropBox.Width/totalScale)));
                    int outH=Math.Max(1,Math.Min(4096,(int)Math.Round(cropBox.Height/totalScale)));
                    var visual=new DrawingVisual();RenderOptions.SetBitmapScalingMode(visual,BitmapScalingMode.HighQuality);
                    using(var dc=visual.RenderOpen()){
                        dc.DrawRectangle(Brushes.White,null,new Rect(0,0,outW,outH));
                        dc.PushTransform(new ScaleTransform(outW/cropBox.Width,outH/cropBox.Height));
                        dc.PushTransform(new TranslateTransform(-cropBox.Left,-cropBox.Top));
                        dc.PushTransform(new TranslateTransform(left+panX,top+panY));
                        dc.PushTransform(new RotateTransform(freeAngle,w/2,h/2));
                        dc.PushTransform(new ScaleTransform(zoom,zoom,w/2,h/2));
                        dc.DrawImage(work,new Rect(0,0,w,h));
                        dc.Pop();dc.Pop();dc.Pop();dc.Pop();dc.Pop();
                    }
                    var bmp=new RenderTargetBitmap(outW,outH,96,96,PixelFormats.Pbgra32);bmp.Render(visual);bmp.Freeze();
                    side.Manual=bmp;side.Adjusted=null;
                }
                editor.Close();Refresh();
            }catch(Exception ex){MessageBox.Show(editor,ex.Message,"裁剪/校正失败");}
        }));
        syncMode();
        editor.ShowDialog();
    }
    // Both preview and export use the same physical layout. Uniform fit avoids a second crop.
    static BitmapSource Compose(BitmapSource first,BitmapSource second,Paper paper,bool small,string marking){
        int height=small?840:paper.H,width=small?(int)Math.Round(height*paper.MmW/paper.MmH):paper.W;
        double dpi=small?96:300;
        double cw=small?Math.Round(width*85.6/paper.MmW):CardRaster.Width;
        double ch=small?Math.Round(height*54/paper.MmH):CardRaster.Height;
        double gap=Math.Max(Math.Round(ch*.42),Math.Round((height-2*ch)*.24));
        double x=Math.Floor((width-cw)/2),y=Math.Floor((height-2*ch-gap)/2);
        var visual=new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual,BitmapScalingMode.HighQuality);
        using(var dc=visual.RenderOpen()){
            dc.PushTransform(new ScaleTransform(96/dpi,96/dpi));
            dc.DrawRectangle(Brushes.White,null,new Rect(0,0,width,height));
            foreach(var source in new[]{first,second}){
                if(source!=null){
                    double scale=Math.Min(cw/source.PixelWidth,ch/source.PixelHeight);
                    double w=scale*source.PixelWidth,h=scale*source.PixelHeight,mx=x+cw/2,my=y+ch/2;
                    var dest=new Rect(mx-w/2,my-h/2,w,h);
                    dc.DrawImage(source,dest);
                    if(marking.Length>0){
                        var text=new FormattedText(marking,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
                            new Typeface("Microsoft YaHei UI"),Math.Min(w*.075,h*.135),new SolidColorBrush(Color.FromArgb(97,82,93,117)),dpi/96);
                        if(text.Width>w*.84)text.SetFontSize(Math.Max(.1,Math.Min(w*.075,h*.135)*w*.84/text.Width));
                        dc.PushClip(new RectangleGeometry(dest));dc.PushTransform(new RotateTransform(-18,mx,my));
                        dc.DrawText(text,new Point(mx-text.Width/2,my-text.Height/2));dc.Pop();dc.Pop();
                    }
                }
                y+=ch+gap;
            }
            dc.Pop();
        }
        var bmp=new RenderTargetBitmap(width,height,dpi,dpi,PixelFormats.Pbgra32);
        bmp.Render(visual);bmp.Freeze();return bmp;
    }
    static void Encode(BitmapSource bitmap,BitmapEncoder encoder,Stream dst){
        encoder.Frames.Add(BitmapFrame.Create(bitmap));encoder.Save(dst);
    }
    static void Write(BitmapSource page,Paper sheet,string key,string path,CancellationToken token){
        if(key=="pdf"){
            using(var stream=new MemoryStream())
            using(var pdf=new PdfSharp.Pdf.PdfDocument()){
                Encode(page,new JpegBitmapEncoder{QualityLevel=94},stream);stream.Position=0;
                var p=pdf.AddPage();
                p.Width=PdfSharp.Drawing.XUnit.FromMillimeter(sheet.MmW);
                p.Height=PdfSharp.Drawing.XUnit.FromMillimeter(sheet.MmH);
                using(var im=PdfSharp.Drawing.XImage.FromStream(stream)){
                    using(var g=PdfSharp.Drawing.XGraphics.FromPdfPage(p))g.DrawImage(im,0,0,p.Width.Point,p.Height.Point);
                    pdf.Save(path);
                }
            }
        }else if(key=="webp"||key=="webpl"){
            string tmp=Path.Combine(Path.GetTempPath(),"fc-page-"+Guid.NewGuid().ToString("N")+".png");
            try{
                using(var f=File.Create(tmp))Encode(page,new PngBitmapEncoder(),f);
                Engine.Run(Engine.Input(tmp)+"-frames:v 1 -an -c:v libwebp "+(key=="webp"?"-lossless 1 ":"-lossless 0 -quality 94 ")+Engine.Q(path),token);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }else{
            BitmapEncoder enc;
            switch(key){
                case "jpg":enc=new JpegBitmapEncoder{QualityLevel=94};break;
                case "png":enc=new PngBitmapEncoder();break;
                case "bmp":enc=new BmpBitmapEncoder();break;
                case "tiff":enc=new TiffBitmapEncoder{Compression=TiffCompressOption.Lzw};break;
                default:throw new IOException("不支持的导出格式");
            }
            using(var f=File.Create(path))Encode(page,enc,f);
        }
        token.ThrowIfCancellationRequested();
    }
    internal string[] Generated {get;private set;}
    async void SaveToHome(){
        if(busy||closed||!home.IsEnabled)return;
        var sheet=Papers[paper.SelectedIndex];
        var first=sides[0].View(auto.IsChecked==true);var second=sides[1].View(auto.IsChecked==true);
        string watermark=mark.Text.Trim(),target=null;
        var token=stop.Token;
        busy=true;root.IsEnabled=false;status.Text="正在生成复印件…";
        try{
            await CollageWindow.Sta(()=>{
                target=Path.Combine(GeneratedImages.Folder(),"身份证复印件_"+sheet.Name+".png");
                GeneratedImages.Save(Compose(first,second,sheet,false,watermark),target,token);
            },token);
            if(closed)return;
            Generated=new[]{target};win.Close();
        }catch(OperationCanceledException){}
        catch(Exception ex){if(!closed)MessageBox.Show(win,ex.Message,"保存失败");}
        finally{
            if(Generated==null)GeneratedImages.Discard(new[]{target});
            busy=false;if(!closed){root.IsEnabled=true;Refresh();}
        }
    }
    async void Save(){
        if(busy||closed||format.SelectedIndex<0)return;
        var sheet=Papers[paper.SelectedIndex];string key=Keys[format.SelectedIndex],ext=Routes.Suffix(key);
        var picker=new SaveFileDialog{Title="导出身份证复印件",Filter=ext.Substring(1).ToUpperInvariant()+"|*"+ext,
            FileName="身份证复印件_"+sheet.Name,DefaultExt=ext,AddExtension=true,OverwritePrompt=true};
        if(picker.ShowDialog(win)!=true)return;
        string target=Path.ChangeExtension(picker.FileName,ext);
        if(sides.Any(s=>string.Equals(s.File,target,StringComparison.OrdinalIgnoreCase))){MessageBox.Show(win,"不能覆盖源照片");return;}
        if(!string.Equals(picker.FileName,target,StringComparison.OrdinalIgnoreCase)&&File.Exists(target)&&
            MessageBox.Show(win,"替换已有文件？","导出",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        var first=sides[0].View(auto.IsChecked==true);var second=sides[1].View(auto.IsChecked==true);
        string watermark=mark.Text.Trim();var token=stop.Token;
        busy=true;root.IsEnabled=false;status.Text="正在生成复印件…";
        try{
            await CollageWindow.Sta(()=>{
                var page=Compose(first,second,sheet,false,watermark);token.ThrowIfCancellationRequested();
                Engine.Atomic(target,path=>Write(page,sheet,key,path,token));
            },token);
            archive.Habit(".idcard",key);
            if(!closed)MessageBox.Show(win,"已保存到\n"+target,"导出完成");
        }catch(OperationCanceledException){}
        catch(Exception ex){if(!closed)MessageBox.Show(win,ex.Message,"导出失败");}
        finally{busy=false;if(!closed){root.IsEnabled=true;Refresh();}}
    }
}

sealed class LiquifyWarp {
    public readonly double Radius,Strength;
    public readonly double[] Points;
    public LiquifyWarp(double radius,double strength,double[] points){
        Radius=Math.Max(.008,Math.Min(.45,radius));
        Strength=Math.Max(.05,Math.Min(1,strength));
        Points=points??new double[0];
    }
    public bool HasMotion{get{return Points.Length>=4;}}
    public sealed class Builder {
        public readonly double Radius,Strength;
        readonly List<double> data=new List<double>(32);
        public Builder(double radius,double strength){
            Radius=Math.Max(.008,Math.Min(.45,radius));
            Strength=Math.Max(.05,Math.Min(1,strength));
        }
        public bool HasMotion{get{return data.Count>=4;}}
        public void Append(double px,double py,double viewW,double viewH){
            double nx=Math.Max(0,Math.Min(1,px)),ny=Math.Max(0,Math.Min(1,py));
            if(data.Count>=2){
                double minDist=Math.Max(1.5,Radius*Math.Min(viewW,viewH)*.08);
                double dx=(nx-data[data.Count-2])*viewW,dy=(ny-data[data.Count-1])*viewH;
                if(Math.Sqrt(dx*dx+dy*dy)<minDist)return;
            }
            data.Add(nx);data.Add(ny);
        }
        public LiquifyWarp Snapshot(){return new LiquifyWarp(Radius,Strength,data.ToArray());}
    }
    sealed class Compiled {
        public float R2,InvR2,MinX,MinY,MaxX,MaxY;
        public float[] Steps;public int StepCount;
    }
    public static bool ApplyPixels(int[] pixels,int w,int h,List<LiquifyWarp> warps){
        if(pixels==null||w<2||h<2||warps==null||warps.Count==0)return false;
        int minSide=Math.Min(w,h);
        var compiled=new List<Compiled>(warps.Count);
        float dirtyMinX=w,dirtyMinY=h,dirtyMaxX=-1,dirtyMaxY=-1;
        foreach(var warp in warps){
            if(warp==null||!warp.HasMotion)continue;
            float rPx=(float)Math.Max(2.0,warp.Radius*minSide),r2=rPx*rPx,invR2=1f/r2;
            float eff=(float)(warp.Strength*.72),maxPush=rPx*.45f,stepLimit=Math.Max(1f,rPx*.25f);
            var buf=new List<float>(64);
            float sMinX=w,sMinY=h,sMaxX=-1,sMaxY=-1;
            var pts=warp.Points;
            for(int p=0;p+3<pts.Length;p+=2){
                float ax=(float)(pts[p]*(w-1)),ay=(float)(pts[p+1]*(h-1));
                float bx=(float)(pts[p+2]*(w-1)),by=(float)(pts[p+3]*(h-1));
                float sdx=bx-ax,sdy=by-ay,slen=(float)Math.Sqrt(sdx*sdx+sdy*sdy);
                if(slen<.25f)continue;
                int sub=Math.Max(1,Math.Min(64,(int)Math.Ceiling(slen/stepLimit)));
                float dx=sdx/sub,dy=sdy/sub,vx=dx*eff,vy=dy*eff;
                float vlen=(float)Math.Sqrt(vx*vx+vy*vy);
                if(vlen>maxPush&&vlen>0){float sc=maxPush/vlen;vx*=sc;vy*=sc;}
                for(int s=1;s<=sub;s++){
                    float cx=ax+dx*s,cy=ay+dy*s;
                    buf.Add(cx);buf.Add(cy);buf.Add(vx);buf.Add(vy);
                    if(cx-rPx<sMinX)sMinX=cx-rPx;if(cy-rPx<sMinY)sMinY=cy-rPx;
                    if(cx+rPx>sMaxX)sMaxX=cx+rPx;if(cy+rPx>sMaxY)sMaxY=cy+rPx;
                }
            }
            if(buf.Count==0)continue;
            compiled.Add(new Compiled{R2=r2,InvR2=invR2,MinX=sMinX,MinY=sMinY,MaxX=sMaxX,MaxY=sMaxY,Steps=buf.ToArray(),StepCount=buf.Count/4});
            if(sMinX<dirtyMinX)dirtyMinX=sMinX;if(sMinY<dirtyMinY)dirtyMinY=sMinY;
            if(sMaxX>dirtyMaxX)dirtyMaxX=sMaxX;if(sMaxY>dirtyMaxY)dirtyMaxY=sMaxY;
        }
        if(compiled.Count==0)return false;
        int x0=Math.Max(0,(int)Math.Floor(dirtyMinX)),y0=Math.Max(0,(int)Math.Floor(dirtyMinY));
        int x1=Math.Min(w-1,(int)Math.Ceiling(dirtyMaxX)),y1=Math.Min(h-1,(int)Math.Ceiling(dirtyMaxY));
        if(x0>x1||y0>y1)return false;
        int[] src=(int[])pixels.Clone();int maxX=w-1,maxY=h-1;
        for(int y=y0;y<=y1;y++){
            int row=y*w;
            for(int x=x0;x<=x1;x++){
                float sx=x,sy=y;bool moved=false;
                for(int k=compiled.Count-1;k>=0;k--){
                    var st=compiled[k];
                    if(sx<st.MinX||sx>st.MaxX||sy<st.MinY||sy>st.MaxY)continue;
                    float r2=st.R2,invR2=st.InvR2;var steps=st.Steps;
                    for(int s=(st.StepCount-1)*4;s>=0;s-=4){
                        float dx=sx-steps[s],dy=sy-steps[s+1],d2=dx*dx+dy*dy;
                        if(d2<r2){float u=1f-d2*invR2,f=u*u;sx-=f*steps[s+2];sy-=f*steps[s+3];moved=true;}
                    }
                }
                if(moved)pixels[row+x]=SampleBilinear(src,w,maxX,maxY,sx,sy);
            }
        }
        return true;
    }
    static int SampleBilinear(int[] src,int w,int maxX,int maxY,float sx,float sy){
        if(sx<0)sx=0;else if(sx>maxX)sx=maxX;
        if(sy<0)sy=0;else if(sy>maxY)sy=maxY;
        int ix=(int)sx,iy=(int)sy,ix1=ix<maxX?ix+1:maxX,iy1=iy<maxY?iy+1:maxY;
        float fx=sx-ix,fy=sy-iy,omx=1-fx,omy=1-fy;
        float w00=omx*omy,w10=fx*omy,w01=omx*fy,w11=fx*fy;
        int r0=iy*w,r1=iy1*w,c00=src[r0+ix],c10=src[r0+ix1],c01=src[r1+ix],c11=src[r1+ix1];
        int a=(int)Math.Round(((c00>>24)&255)*w00+((c10>>24)&255)*w10+((c01>>24)&255)*w01+((c11>>24)&255)*w11);
        int r=(int)Math.Round(((c00>>16)&255)*w00+((c10>>16)&255)*w10+((c01>>16)&255)*w01+((c11>>16)&255)*w11);
        int g=(int)Math.Round(((c00>>8)&255)*w00+((c10>>8)&255)*w10+((c01>>8)&255)*w01+((c11>>8)&255)*w11);
        int b=(int)Math.Round((c00&255)*w00+(c10&255)*w10+(c01&255)*w01+(c11&255)*w11);
        return (a<<24)|(r<<16)|(g<<8)|b;
    }
    public static BitmapSource Apply(BitmapSource bmp,List<LiquifyWarp> warps){
        if(bmp==null||warps==null||warps.Count==0)return bmp;
        BitmapSource src=bmp.Format==PixelFormats.Bgra32?bmp:new FormatConvertedBitmap(bmp,PixelFormats.Bgra32,null,0);
        int w=src.PixelWidth,h=src.PixelHeight;if(w<2||h<2)return bmp;
        int[] pixels=new int[w*h];src.CopyPixels(pixels,w*4,0);
        if(!ApplyPixels(pixels,w,h,warps))return bmp;
        var outBmp=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,pixels,w*4);outBmp.Freeze();return outBmp;
    }
    public static void Bake(string path,List<LiquifyWarp> warps){
        if(warps==null||warps.Count==0)return;
        BitmapSource bmp=ReadPhoto(File.ReadAllBytes(path));
        BitmapSource warped=Apply(bmp,warps);if(warped==bmp)return;
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(warped));
        using(var file=File.Create(path))enc.Save(file);
    }
    static BitmapSource ReadPhoto(byte[] bytes){
        using(var m=new MemoryStream(bytes)){var b=new BitmapImage();b.BeginInit();b.CacheOption=BitmapCacheOption.OnLoad;b.StreamSource=m;b.EndInit();b.Freeze();return b;}
    }
    public static void Check(){
        int w=60,h=60;int[] px=new int[w*h];
        for(int y=0;y<h;y++)for(int x=0;x<w;x++)px[y*w+x]=x>=24&&x<=26?-1:unchecked((int)0xFF000000);
        var list=new List<LiquifyWarp>{new LiquifyWarp(.16,.8,new[]{.42,.5,.52,.5})};
        if(!ApplyPixels(px,w,h,list)||((px[30*w+28]>>16)&255)<80||px[2*w+2]!=unchecked((int)0xFF000000))
            throw new IOException("P图液化自检失败");
    }
}

sealed class DocScanWindow {
    sealed class Page {
        internal BitmapSource Raw,Plain,Rendered;
        internal double[] Detected,Adjusted;
    }
    readonly Window win;readonly Grid root;readonly ListBox list;readonly Image preview;
    readonly TextBlock status;readonly Button[] filterBtns=new Button[4];
    readonly Button btnEdit,btnUp,btnDel,btnPdf,btnImg;
    readonly EditArchive archive;
    readonly List<Clip> mainImages;
    readonly List<Page> pages=new List<Page>();
    readonly CancellationTokenSource stop=new CancellationTokenSource();
    int filterMode=DocScanEngine.FilterEnhance;bool busy,closed;

    static SolidColorBrush Ink(byte r,byte g,byte b){return new SolidColorBrush(Color.FromRgb(r,g,b));}
    static Button Btn(string text,Action click,bool accent=false){
        var b=new Button{Content=text,Padding=new Thickness(12,6,12,6),Margin=new Thickness(3,2,3,2),Foreground=Brushes.White,
            Background=accent?Ink(98,89,174):Ink(70,81,105),BorderThickness=new Thickness(0),Cursor=Cursors.Hand};
        b.Click+=(s,e)=>click();return b;
    }
    static BitmapSource Scaled(BitmapSource src,int limit){
        double sc=Math.Min(1,(double)limit/Math.Max(src.PixelWidth,src.PixelHeight));
        if(sc<1)src=new TransformedBitmap(src,new ScaleTransform(sc,sc));
        if(src.Format!=PixelFormats.Bgra32)src=new FormatConvertedBitmap(src,PixelFormats.Bgra32,null,0);
        src.Freeze();return src;
    }
    static int[] Pixels(BitmapSource src){
        var px=new int[src.PixelWidth*src.PixelHeight];src.CopyPixels(px,src.PixelWidth*4,0);
        for(int i=0;i<px.Length;i++)if((uint)px[i]>>24==0)px[i]=-1;
        return px;
    }
    static BitmapSource WarpDoc(BitmapSource src,double[] q){
        var sz=DocScanEngine.TargetSize(src.PixelWidth,src.PixelHeight,q);
        var outPx=CardRaster.Warp(Pixels(src),src.PixelWidth,src.PixelHeight,q,sz.Item1,sz.Item2);
        var res=BitmapSource.Create(sz.Item1,sz.Item2,96,96,PixelFormats.Bgra32,null,outPx,sz.Item1*4);
        res.Freeze();return res;
    }
    static BitmapSource RenderFilter(BitmapSource src,int mode){
        if(src==null||mode==DocScanEngine.FilterOriginal)return src;
        var px=Pixels(src);
        DocScanEngine.ApplyFilterPixels(px,src.PixelWidth,src.PixelHeight,mode);
        var res=BitmapSource.Create(src.PixelWidth,src.PixelHeight,96,96,PixelFormats.Bgra32,null,px,src.PixelWidth*4);
        res.Freeze();return res;
    }

    readonly DispatcherTimer thumbTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};
    void UpdateThumb(Image image,Page page){
        if(closed||!image.IsVisible)return;
        var plain=Scaled(page.Plain,148);
        var filtered=Scaled(page.Rendered,148);
        image.Source=Mark(Blend(plain,filtered,strengths[filterMode]),MarkFor(pages.IndexOf(page)),markStyle);
    }
    void UpdateVisibleThumbs(){
        thumbTimer.Stop();
        if(busy||closed)return;
        for(int i=0;i<pages.Count&&i<list.Items.Count;i++){
            var row=list.Items[i] as StackPanel;
            if(row!=null&&row.IsVisible)UpdateThumb((Image)row.Children[0],pages[i]);
        }
    }
    readonly int[] strengths={0,100,100,100};
    readonly DockPanel strengthRow=new DockPanel{Margin=new Thickness(4,0,4,9)};
    readonly Slider strengthBar=new Slider{Minimum=0,Maximum=150,TickFrequency=1,IsSnapToTickEnabled=true,
        IsMoveToPointEnabled=true,Height=28,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(12,0,12,0)};
    Button strengthValue;
    bool syncing,refreshPending;
    void SetupStrength(DockPanel host){
        thumbTimer.Tick+=(s,e)=>UpdateVisibleThumbs();
        win.Closed+=(s,e)=>thumbTimer.Stop();
        DockPanel.SetDock(strengthRow,Dock.Top);host.Children.Add(strengthRow);
        strengthRow.Children.Add(new TextBlock{Text="强度",Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center});
        strengthValue=Btn("100%",()=>strengthBar.Value=100);
        strengthValue.Width=60;strengthValue.Padding=new Thickness(4);
        strengthValue.ToolTip="点击恢复 100%";
        DockPanel.SetDock(strengthValue,Dock.Right);strengthRow.Children.Add(strengthValue);
        strengthBar.Template=(ControlTemplate)XamlReader.Parse(@"
<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
 xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='{x:Type Slider}'>
 <ControlTemplate.Resources>
  <ControlTemplate x:Key='rail' TargetType='{x:Type RepeatButton}'>
   <Grid Background='Transparent'><Border Height='5' CornerRadius='2.5' Background='{TemplateBinding Background}'/></Grid>
  </ControlTemplate>
 </ControlTemplate.Resources>
 <Grid Background='Transparent'>
  <Track x:Name='PART_Track' Orientation='Horizontal'>
   <Track.DecreaseRepeatButton><RepeatButton Background='#988BFF' Template='{StaticResource rail}' Command='Slider.DecreaseLarge'/></Track.DecreaseRepeatButton>
   <Track.Thumb><Thumb Width='17' Height='17'><Thumb.Template><ControlTemplate TargetType='{x:Type Thumb}'>
    <Ellipse Fill='#AC9FFF' Stroke='#E4E0FF' StrokeThickness='1'/>
   </ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
   <Track.IncreaseRepeatButton><RepeatButton Background='#505877' Template='{StaticResource rail}' Command='Slider.IncreaseLarge'/></Track.IncreaseRepeatButton>
  </Track>
 </Grid>
</ControlTemplate>");
        strengthRow.Children.Add(strengthBar);
        strengthBar.ValueChanged+=(s,e)=>{
            if(syncing||closed||filterMode==DocScanEngine.FilterOriginal)return;
            int v=(int)Math.Round(strengthBar.Value);strengths[filterMode]=v;
            strengthValue.Content=v+"%";
            thumbTimer.Stop();thumbTimer.Start();
            if(refreshPending)return;
            refreshPending=true;
            win.Dispatcher.BeginInvoke(DispatcherPriority.Render,new Action(()=>{
                refreshPending=false;if(!closed&&!busy)RefreshPreview();
            }));
        };
    }
    static BitmapSource Blend(BitmapSource plain,BitmapSource filtered,int strength){
        if(strength<=0)return plain;
        if(strength==100||plain==filtered)return filtered;
        int w=filtered.PixelWidth,h=filtered.PixelHeight;
        var pixels=Pixels(filtered);
        var original=strength<100?Pixels(plain):null;
        DocScanEngine.BlendPixels(original,pixels,strength);
        var result=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,pixels,w*4);
        result.Freeze();return result;
    }
    static BitmapSource RenderPage(Page page,int mode,int strength=100){
        var q=page.Adjusted??page.Detected;
        var plain=q==null?page.Raw:WarpDoc(page.Raw,q);
        return strength==0 ? plain : Blend(plain,RenderFilter(plain,mode),strength);
    }
    static BitmapSource PagePreview(BitmapSource src){
        var small=Scaled(src,880);
        var copy=new WriteableBitmap(small);copy.Freeze();return copy;
    }

    internal DocScanWindow(Window owner,EditArchive history,List<Clip> mainPhotos=null){
        archive=history;mainImages=mainPhotos??new List<Clip>();filterMode=history.ScanFilter;
        win=new Window{Owner=owner,Title="文档扫描",Width=1040,Height=740,MinWidth=780,MinHeight=560,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Ink(28,35,50),Foreground=Brushes.White,
            FontFamily=new FontFamily("Microsoft YaHei UI")};
        DarkWindowHelper.Attach(win);win.Resources[typeof(Button)]=owner.FindResource(typeof(Button));
        win.Resources[typeof(ListBoxItem)]=owner.FindResource(typeof(ListBoxItem));
        root=new Grid{Margin=new Thickness(14),AllowDrop=true};
        root.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(250)});
        root.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        root.Drop+=(s,e)=>{var paths=e.Data.GetData(DataFormats.FileDrop) as string[];if(paths!=null&&paths.Length>0&&!busy)LoadFiles(paths);e.Handled=true;};

        // Left: page list & actions
        var leftDock=new DockPanel{Margin=new Thickness(0,0,12,0)};
        var addBar=new WrapPanel{Margin=new Thickness(0,0,0,8)};DockPanel.SetDock(addBar,Dock.Top);
        addBar.Children.Add(Btn("+ 添加照片",PickFiles,true));
        addBar.Children.Add(Btn("从主界面选择",PickFromMain));
        addBar.Children.Add(Btn("粘贴",PasteImage));
        addBar.Children.Add(Btn("水印",Watermark));
        foreach(Button button in addBar.Children)button.Padding=new Thickness(8,6,8,6);
        leftDock.Children.Add(addBar);
        var orderBar=new WrapPanel{Margin=new Thickness(0,8,0,0)};DockPanel.SetDock(orderBar,Dock.Bottom);
        btnUp=Btn("上移",()=>MovePage(-1));btnDel=Btn("删除",DeletePage);
        orderBar.Children.Add(btnUp);orderBar.Children.Add(btnDel);
        leftDock.Children.Add(orderBar);
        list=new ListBox{Background=Ink(38,46,64),Foreground=Brushes.White,BorderThickness=new Thickness(0)};
        list.SelectionChanged+=(s,e)=>RefreshPreview();
        var listHost=new Grid();listHost.Children.Add(list);listHost.Children.Add(indicator);
        leftDock.Children.Add(listHost);SetupDrag();
        Grid.SetColumn(leftDock,0);root.Children.Add(leftDock);

        // Right: filter bar, preview, export bar
        var rightDock=new DockPanel();
        var topBar=new DockPanel{Margin=new Thickness(0,0,0,8)};DockPanel.SetDock(topBar,Dock.Top);
        var filterPanel=new StackPanel{Orientation=Orientation.Horizontal};
        for(int k=0;k<4;k++){int m=k;filterBtns[k]=Btn(DocScanEngine.FilterNames[k],()=>SetFilter(m));BindDefault(filterBtns[k],m);filterPanel.Children.Add(filterBtns[k]);}
        btnEdit=Btn("裁剪/校正",EditSelected);DockPanel.SetDock(btnEdit,Dock.Right);
        topBar.Children.Add(btnEdit);topBar.Children.Add(filterPanel);
        rightDock.Children.Add(topBar);SetupStrength(rightDock);

        var bottomBar=new DockPanel{Margin=new Thickness(0,10,0,0)};DockPanel.SetDock(bottomBar,Dock.Bottom);
        status=new TextBlock{Foreground=Ink(185,195,215),VerticalAlignment=VerticalAlignment.Center,FontSize=12.5};
        var expPanel=new StackPanel{Orientation=Orientation.Horizontal};DockPanel.SetDock(expPanel,Dock.Right);
        btnImg=Btn("保存到主界面",()=>Export(false));
        btnImg.Background=Ink(225,224,255);btnImg.Foreground=Ink(66,57,166);
        btnPdf=Btn("导出 PDF",()=>Export(true),true);
        expPanel.Children.Add(btnImg);expPanel.Children.Add(btnPdf);
        bottomBar.Children.Add(expPanel);bottomBar.Children.Add(status);
        rightDock.Children.Add(bottomBar);

        var stageBorder=new Border{Background=Ink(20,25,36),CornerRadius=new CornerRadius(10),Padding=new Thickness(10)};
        preview=new Image{Stretch=Stretch.Uniform};
        preview.Cursor=Cursors.Hand;
        preview.MouseLeftButtonUp+=(s,e)=>EditSelected();
        stageBorder.Child=preview;
        rightDock.Children.Add(stageBorder);
        Grid.SetColumn(rightDock,1);root.Children.Add(rightDock);

        win.Content=root;
        win.Closed+=(s,e)=>{closed=true;StopScroll();stop.Cancel();};
        UpdateFilterBtns();RefreshPreview();
    }
    internal void Show(Window owner){win.Owner=owner;win.ShowDialog();}
    void UpdateFilterBtns(){
        syncing=true;
        strengthRow.Visibility=filterMode==DocScanEngine.FilterOriginal?Visibility.Collapsed:Visibility.Visible;
        strengthBar.Value=strengths[filterMode];strengthValue.Content=strengths[filterMode]+"%";
        syncing=false;
        for(int k=0;k<4;k++)filterBtns[k].Background=k==filterMode?Ink(98,89,174):Ink(70,81,105);
    }
    // A drop is a gap between rows. Keep the original indices until the drop commits.
    readonly DispatcherTimer scrollTick=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(48)};
    readonly Canvas indicator=new Canvas{IsHitTestVisible=false,ClipToBounds=true};
    const string DragFormat="FormatConverter.ScanPage";
    int dragFrom=-1;
    Point dragStart;
    double lastY;
    ScrollViewer scroll;
    static ScrollViewer FindScroll(DependencyObject node){
        if(node is ScrollViewer)return (ScrollViewer)node;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++){
            var child=FindScroll(VisualTreeHelper.GetChild(node,i));
            if(child!=null)return child;
        }
        return null;
    }
    int InsertionGap(double y){
        int gap=-1;
        double line=0;
        for(int i=0;i<pages.Count;i++){
            var row=list.ItemContainerGenerator.ContainerFromIndex(i) as ListBoxItem;
            if(row==null||!row.IsVisible)continue;
            double top=row.TranslatePoint(new Point(0,0),list).Y;
            if(y<top+row.ActualHeight*.5){gap=i;line=top;break;}
            gap=i+1;line=top+row.ActualHeight;
        }
        indicator.Children.Clear();
        if(gap<0)return -1;
        double mid=Math.Max(5,Math.Min(list.ActualHeight-5,line)),right=Math.Max(16,list.ActualWidth-24);
        var ink=Ink(156,148,255);
        indicator.Children.Add(new Line{X1=9,X2=right,Y1=mid,Y2=mid,Stroke=ink,StrokeThickness=3});
        foreach(double x in new[]{9.0,right}){
            var dot=new Ellipse{Width=8,Height=8,Fill=ink};
            Canvas.SetLeft(dot,x-4);Canvas.SetTop(dot,mid-4);indicator.Children.Add(dot);
        }
        return gap;
    }
    void StopScroll(){
        scrollTick.Stop();
        indicator.Children.Clear();
    }
    void SetupDrag(){
        list.AllowDrop=true;
        list.PreviewMouseLeftButtonDown+=(s,e)=>{
            dragStart=e.GetPosition(list);
            var row=ItemsControl.ContainerFromElement(list,e.OriginalSource as DependencyObject) as ListBoxItem;
            dragFrom=row==null?-1:list.ItemContainerGenerator.IndexFromContainer(row);
        };
        list.PreviewMouseMove+=(s,e)=>{
            if(busy||dragFrom<0||e.LeftButton!=MouseButtonState.Pressed||(e.GetPosition(list)-dragStart).Length<6)return;
            var row=list.ItemContainerGenerator.ContainerFromIndex(dragFrom) as ListBoxItem;
            if(row==null)return;
            row.Opacity=.45;
            try{DragDrop.DoDragDrop(row,new DataObject(DragFormat,dragFrom),DragDropEffects.Move);}
            finally{row.Opacity=1;dragFrom=-1;StopScroll();}
        };
        list.PreviewDragOver+=(s,e)=>{
            if(dragFrom<0||!e.Data.GetDataPresent(DragFormat))return;
            e.Handled=true;e.Effects=DragDropEffects.Move;
            lastY=e.GetPosition(list).Y;
            InsertionGap(lastY);
            if(lastY<42||lastY>list.ActualHeight-42)scrollTick.Start();else scrollTick.Stop();
        };
        scrollTick.Tick+=(s,e)=>{
            if(busy||closed||dragFrom<0){StopScroll();return;}
            if(scroll==null)scroll=FindScroll(list);
            if(scroll==null)return;
            if(lastY<42)scroll.LineUp();else if(lastY>list.ActualHeight-42)scroll.LineDown();
            list.UpdateLayout();InsertionGap(lastY);
        };
        list.PreviewDragLeave+=(s,e)=>{if(!list.IsMouseOver)StopScroll();};
        list.PreviewDrop+=(s,e)=>{
            if(dragFrom<0||!e.Data.GetDataPresent(DragFormat))return;
            e.Handled=true;
            int gap=InsertionGap(e.GetPosition(list).Y);
            StopScroll();
            if(gap<0||busy||dragFrom>=pages.Count)return;
            int to=gap>dragFrom?gap-1:gap;
            if(to==dragFrom)return;
            var page=pages[dragFrom];pages.RemoveAt(dragFrom);pages.Insert(to,page);
            RebuildList(to);
            e.Effects=DragDropEffects.Move;
        };
    }
    void BindDefault(Button b,int mode){
        var hold=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
        b.ToolTip="长按设为默认滤镜";
        b.PreviewMouseLeftButtonDown+=(s,e)=>hold.Start();
        b.PreviewMouseLeftButtonUp+=(s,e)=>hold.Stop();
        b.LostMouseCapture+=(s,e)=>hold.Stop();
        b.MouseLeave+=(s,e)=>hold.Stop();
        win.Closed+=(s,e)=>hold.Stop();
        hold.Tick+=(s,e)=>{
            hold.Stop();
            if(!busy&&!closed&&b.IsMouseOver&&Mouse.LeftButton==MouseButtonState.Pressed)SetFilter(mode,true);
        };
    }
    void CommitFilter(int mode,bool remember){
        filterMode=mode;UpdateFilterBtns();
        if(!remember)return;
        try{
            archive.ScanFilter=mode;
            status.Text="已设为默认 · "+DocScanEngine.FilterNames[mode];
        }catch(Exception ex){MessageBox.Show(win,ex.Message,"无法记住滤镜");}
    }
    string markText="";
    int markStyle,markScope;
    string MarkFor(int index){
        return DocScanEngine.IncludesPage(markScope,index,pages.Count)?markText:"";
    }
    static BitmapSource Mark(BitmapSource src,string value,int style,bool sample=false){
        if(!sample&&(src==null||string.IsNullOrEmpty(value)))return src;
        int w=sample?360:src.PixelWidth,h=sample?214:src.PixelHeight;
        double unit=Math.Min(w,h);
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen()){
            var rect=new Rect(0,0,w,h);
            dc.PushClip(new RectangleGeometry(rect));
            if(sample){
                dc.DrawRectangle(Brushes.White,null,rect);
                for(int i=0;i<6;i++)dc.DrawRectangle(Ink(235,237,244),null,new Rect(.1*w,(.14+.14*i)*h,(i%3==2?.53:.80)*w,h*.035));
            }else dc.DrawImage(src,rect);
            var brush=new SolidColorBrush(Color.FromArgb((byte)(sample?160:style==3?145:100),64,75,100));
            double maxWidth=w*(style<2?.42:style==2?.83:.65);
            if(style==0)maxWidth=Math.Min(maxWidth,h*.46);
            if(style==2)maxWidth=Math.Min(maxWidth,h*1.65);
            double size=unit*(sample?(style==2?.21:.114):(style<2?.058:style==2?.115:.054));
            var text=new FormattedText(value,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
                new Typeface("Microsoft YaHei UI"),size,brush,1);
            if(text.Width>maxWidth)text.SetFontSize(Math.Max(.01,size*maxWidth/text.Width));
            Action<double,double> draw=(x,y)=>{
                dc.PushTransform(new RotateTransform(style==0||style==2?-28:0,x,y));
                dc.DrawText(text,new Point(x-text.Width/2,y-text.Height/2));
                dc.Pop();
            };
            if(style<2){
                int rows=Math.Max(2,Math.Min(30,(int)Math.Round(3.4*h/unit,MidpointRounding.AwayFromZero)));
                for(int i=0;i<rows;i++)for(int j=0;j<2;j++)draw(w*(.25+.50*j+(i%2==0?-.025:.025)),(i+.5)*h/rows);
            }else if(style==2)draw(w*.5,h*.5);
            else draw(w-unit*.05-text.Width*.5,h-unit*.055-text.Height*.5);
            dc.Pop();
        }
        var result=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
        result.Render(visual);result.Freeze();return result;
    }
    void Watermark(){
        if(busy||closed)return;
        var box=new Window{Title="水印",Owner=win,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Background=Ink(28,35,50),Width=492,Height=540,ResizeMode=ResizeMode.NoResize,FontFamily=win.FontFamily};
        DarkWindowHelper.Attach(box);var wrap=new DockPanel{Margin=new Thickness(18)};box.Content=wrap;
        var entry=new TextBox{Text=markText,MaxLength=36,Padding=new Thickness(8),FontSize=16};
        var help=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,8,0,6)};
        help.Children.Add(new TextBlock{Text="样式 · ",Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center});
        var scope=new ComboBox{ItemsSource=DocScanEngine.SCOPE_NAMES,SelectedIndex=markScope,MinWidth=162,
            VerticalContentAlignment=VerticalAlignment.Center,Padding=new Thickness(6,4,6,4)};
        help.Children.Add(scope);
        var label=new TextBlock{Text="水印内容",Foreground=Brushes.White,Margin=new Thickness(0,0,0,7)};
        foreach(UIElement el in new UIElement[]{label,entry,help}){DockPanel.SetDock(el,Dock.Top);wrap.Children.Add(el);}
        int selected=markStyle;
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};
        DockPanel.SetDock(actions,Dock.Bottom);wrap.Children.Add(actions);
        if(markText.Length>0)actions.Children.Add(Btn("移除水印",()=>{markText="";markScope=0;box.Close();RefreshPreview();UpdateVisibleThumbs();}));
        actions.Children.Add(Btn("取消",box.Close));
        var ok=Btn("确认",()=>{markText=entry.Text.Trim();markStyle=selected;markScope=scope.SelectedIndex;box.Close();RefreshPreview();UpdateVisibleThumbs();},true);
        ok.IsDefault=true;actions.Children.Add(ok);
        var grid=new System.Windows.Controls.Primitives.UniformGrid{Columns=2,Rows=2};wrap.Children.Add(grid);
        var names=new[]{"斜向平铺","横向平铺","居中斜排","右下角"};
        var tiles=new Button[4];var samples=new Image[4];
        Action update=()=>{
            string v=entry.Text.Trim();ok.IsEnabled=v.Length>0;
            for(int i=0;i<4;i++){
                tiles[i].Background=i==selected?Ink(98,89,174):Ink(54,65,89);
                samples[i].Source=Mark(null,v.Length==0?"仅供参考":v,i,true);
            }
        };
        for(int i=0;i<4;i++){
            int idx=i;var b=tiles[i]=Btn("",()=>{selected=idx;update();});
            var content=new StackPanel();
            samples[i]=new Image{Width=176,Height=106,Stretch=Stretch.Uniform};
            content.Children.Add(samples[i]);
            content.Children.Add(new TextBlock{Text=names[i],HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,5,0,0)});
            b.Content=content;b.Padding=new Thickness(4);b.Margin=new Thickness(4);
            grid.Children.Add(b);
        }
        entry.TextChanged+=(s,e)=>update();
        update();box.Loaded+=(s,e)=>{entry.Focus();entry.CaretIndex=entry.Text.Length;};
        box.ShowDialog();
    }
    void PickFiles(){
        var d=new OpenFileDialog{Title="选择文档照片",Multiselect=true,Filter="图片|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.tif;*.tiff;*.heic;*.avif|所有文件|*.*"};
        if(d.ShowDialog(win)==true)LoadFiles(d.FileNames);
    }
    void PasteImage(){
        try{
            var b=Clipboard.GetImage();if(b==null){MessageBox.Show(win,"剪贴板中没有图片");return;}
            b=BitmapFrame.Create(b);b.Freeze();LoadFiles(new string[]{null},b);
        }catch(Exception e){MessageBox.Show(win,e.Message,"无法粘贴");}
    }
    static bool IsEditedClip(Clip c){
        if(c==null)return false;
        if(!c.VideoIntact)return true;
        return !string.IsNullOrEmpty(c.FileName)&&c.FileName.IndexOf("PhotoEdits",StringComparison.OrdinalIgnoreCase)>=0;
    }
    static Border MakeGreenCheckBox(bool isChecked){
        var border=new Border{Width=22,Height=22,CornerRadius=new CornerRadius(4),
            BorderThickness=new Thickness(1.8),Margin=new Thickness(0,0,10,0),VerticalAlignment=VerticalAlignment.Center,
            Background=isChecked?Ink(236,253,245):Brushes.White,
            BorderBrush=isChecked?Ink(22,163,74):Ink(176,181,196),Cursor=Cursors.Hand};
        if(isChecked){
            var path=new System.Windows.Shapes.Path{
                Data=Geometry.Parse("M 4,11 L 9,16 L 18,5"),
                Stroke=Ink(22,163,74),StrokeThickness=2.4,
                StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round
            };
            border.Child=path;
        }
        return border;
    }
    void PickFromMain(){
        if(busy||closed)return;
        if(mainImages==null||mainImages.Count==0){
            MessageBox.Show(win,"主界面暂无可用于扫描的图片。","从主界面选择",MessageBoxButton.OK,MessageBoxImage.Information);
            return;
        }
        int total=mainImages.Count;
        var chosen=new bool[total];
        var rows=new Border[total];
        var checks=new ContentControl[total];

        var dlg=new Window{Owner=win,Title="从主界面选择",Width=520,Height=540,MinWidth=420,MinHeight=380,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Ink(28,35,50),Foreground=Brushes.White,
            FontFamily=new FontFamily("Microsoft YaHei UI")};
        DarkWindowHelper.Attach(dlg);var body=new DockPanel{Margin=new Thickness(14)};dlg.Content=body;

        var top=new DockPanel{Margin=new Thickness(0,0,0,10)};DockPanel.SetDock(top,Dock.Top);
        var summary=new TextBlock{Text="已选 0 / "+total+" 张",Foreground=Ink(195,205,222),VerticalAlignment=VerticalAlignment.Center,FontSize=13};
        var btnAll=Btn("全选",()=>{});DockPanel.SetDock(btnAll,Dock.Right);
        top.Children.Add(btnAll);top.Children.Add(summary);body.Children.Add(top);

        var bottom=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,10,0,0)};
        DockPanel.SetDock(bottom,Dock.Bottom);
        var btnCancel=Btn("取消",()=>{dlg.DialogResult=false;dlg.Close();});
        var btnOk=Btn("确认",()=>{dlg.DialogResult=true;dlg.Close();},true);
        btnOk.IsEnabled=false;
        bottom.Children.Add(btnCancel);bottom.Children.Add(btnOk);body.Children.Add(bottom);

        var scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        var stack=new StackPanel();scroll.Content=stack;body.Children.Add(scroll);

        Action sync=()=>{
            int count=0;
            for(int i=0;i<total;i++){
                bool on=chosen[i];if(on)count++;
                checks[i].Content=MakeGreenCheckBox(on);
                rows[i].Background=on?Ink(36,68,52):Ink(40,48,66);
                rows[i].BorderBrush=on?Ink(34,197,94):Ink(64,74,96);
            }
            summary.Text="已选 "+count+" / "+total+" 张";
            btnAll.Content=count==total?"取消全选":"全选";
            btnOk.IsEnabled=count>0;
            btnOk.Content=count>0?"确认（"+count+"）":"确认";
        };
        btnAll.Click+=(s,e)=>{
            bool all=chosen.All(x=>x);
            for(int i=0;i<total;i++)chosen[i]=!all;
            sync();
        };

        var cts=new CancellationTokenSource();
        dlg.Closed+=(s,e)=>{cts.Cancel();cts.Dispose();};

        for(int i=0;i<total;i++){
            int idx=i;var clip=mainImages[i];
            var row=new Border{CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1.5),
                Padding=new Thickness(10,8,10,8),Margin=new Thickness(0,0,0,8),Cursor=Cursors.Hand};
            var grid=new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});

            var chkHost=new ContentControl{VerticalAlignment=VerticalAlignment.Center};
            Grid.SetColumn(chkHost,0);grid.Children.Add(chkHost);

            var thumbBox=new Border{Width=46,Height=46,CornerRadius=new CornerRadius(6),Background=Ink(24,30,44),
                Margin=new Thickness(0,0,10,0),ClipToBounds=true};
            var thumbImg=new Image{Stretch=Stretch.UniformToFill};thumbBox.Child=thumbImg;
            Grid.SetColumn(thumbBox,1);grid.Children.Add(thumbBox);

            var meta=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            string name=clip.OriginalName??Path.GetFileName(clip.FileName);
            meta.Children.Add(new TextBlock{Text=name,Foreground=Brushes.White,FontSize=13.5,TextTrimming=TextTrimming.CharacterEllipsis});
            string sub=(clip.W>0&&clip.H>0?(clip.W+" × "+clip.H):"图片")+(IsEditedClip(clip)?"  ·  已编辑":"");
            meta.Children.Add(new TextBlock{Text=sub,Foreground=IsEditedClip(clip)?Ink(74,222,128):Ink(165,176,196),FontSize=11.5,Margin=new Thickness(0,2,0,0)});
            Grid.SetColumn(meta,2);grid.Children.Add(meta);

            row.Child=grid;
            MouseButtonEventHandler toggle=(s,e)=>{chosen[idx]=!chosen[idx];sync();e.Handled=true;};
            row.MouseLeftButtonUp+=toggle;
            chkHost.MouseLeftButtonUp+=toggle;

            rows[i]=row;checks[i]=chkHost;stack.Children.Add(row);

            var token=cts.Token;
            Task.Run(()=>{
                try{
                    var bmp=!clip.VideoIntact?Studio.Gallery.PreviewSource(clip,140,token):CollageWindow.Read(clip.FileName,140,token);
                    if(!token.IsCancellationRequested)dlg.Dispatcher.BeginInvoke(new Action(()=>{if(!token.IsCancellationRequested)thumbImg.Source=bmp;}));
                }catch(Exception){}
            },token);
        }
        sync();
        if(dlg.ShowDialog()==true){
            var picked=new List<Clip>();
            for(int i=0;i<total;i++)if(chosen[i])picked.Add(mainImages[i]);
            if(picked.Count>0)LoadClips(picked);
        }
    }
    async void LoadClips(List<Clip> clips){
        if(busy||closed||clips==null||clips.Count==0)return;
        busy=true;root.IsEnabled=false;status.Text="正在扫描处理…";
        int mode=filterMode;
        try{
            var added=await Task.Run(()=>{
                var res=new Page[clips.Count];
                int workers=clips.Count>1?Math.Max(2,Math.Min(4,Environment.ProcessorCount)):1;
                Parallel.For(0,clips.Count,new ParallelOptions{CancellationToken=stop.Token,MaxDegreeOfParallelism=workers},idx=>{
                    stop.Token.ThrowIfCancellationRequested();
                    var c=clips[idx];
                    var src=!c.VideoIntact?Studio.Gallery.PreviewSource(c,2200,stop.Token):CollageWindow.Read(c.FileName,2200,stop.Token);
                    var raw=Scaled(src,2200);
                    var thumb=Scaled(raw,384);
                    var q=DocScanEngine.LocateDocument(Pixels(thumb),thumb.PixelWidth,thumb.PixelHeight);
                    var warped=q!=null?WarpDoc(raw,q):raw;
                    var plain=PagePreview(warped);
                    res[idx]=new Page{Raw=raw,Detected=q,Plain=plain,
                        Rendered=mode==DocScanEngine.FilterOriginal?plain:PagePreview(RenderFilter(warped,mode))};
                });
                return res.ToList();
            });
            if(closed)return;
            int first=pages.Count;pages.AddRange(added);
            RebuildList(first);
        }catch(Exception e){if(!closed)MessageBox.Show(win,e.Message,"读取失败");}
        finally{busy=false;if(!closed){root.IsEnabled=true;RefreshPreview();}}
    }
    async void LoadFiles(string[] files,BitmapSource pasted=null){
        if(busy||closed)return;
        busy=true;root.IsEnabled=false;status.Text="正在扫描处理…";
        int mode=filterMode;
        try{
            var added=await Task.Run(()=>{
                var res=new Page[files.Length];
                int workers=files.Length>1?Math.Max(2,Math.Min(4,Environment.ProcessorCount)):1;
                Parallel.For(0,files.Length,new ParallelOptions{CancellationToken=stop.Token,MaxDegreeOfParallelism=workers},idx=>{
                    stop.Token.ThrowIfCancellationRequested();
                    var raw=Scaled(pasted??CollageWindow.Read(files[idx],2200,stop.Token),2200);
                    var thumb=Scaled(raw,384);
                    var q=DocScanEngine.LocateDocument(Pixels(thumb),thumb.PixelWidth,thumb.PixelHeight);
                    var warped=q!=null?WarpDoc(raw,q):raw;
                    var plain=PagePreview(warped);
                    res[idx]=new Page{Raw=raw,Detected=q,Plain=plain,
                        Rendered=mode==DocScanEngine.FilterOriginal?plain:PagePreview(RenderFilter(warped,mode))};
                });
                return res.ToList();
            });
            if(closed)return;
            int first=pages.Count;pages.AddRange(added);
            RebuildList(first);
        }catch(Exception e){if(!closed)MessageBox.Show(win,e.Message,"读取失败");}
        finally{busy=false;if(!closed){root.IsEnabled=true;RefreshPreview();}}
    }
    async void SetFilter(int mode,bool remember=false){
        if(busy||closed)return;
        if(filterMode==mode||pages.Count==0){CommitFilter(mode,remember);return;}
        busy=true;root.IsEnabled=false;status.Text="正在应用滤镜…";
        var snap=pages.ToArray();
        bool success=false;
        try{
            var rendered=await Task.Run(()=>{
                var res=new BitmapSource[snap.Length];
                int workers=mode!=DocScanEngine.FilterOriginal&&snap.Length>1?Math.Max(2,Math.Min(4,Environment.ProcessorCount)):1;
                Parallel.For(0,snap.Length,new ParallelOptions{CancellationToken=stop.Token,MaxDegreeOfParallelism=workers},idx=>{
                    stop.Token.ThrowIfCancellationRequested();
                    res[idx]=mode==DocScanEngine.FilterOriginal?snap[idx].Plain:PagePreview(RenderPage(snap[idx],mode));
                });
                return res;
            });
            if(closed)return;
            for(int i=0;i<snap.Length;i++)snap[i].Rendered=rendered[i];
            success=true;
        }catch(Exception e){if(!closed)MessageBox.Show(win,e.Message,"滤镜处理失败");}
        finally{busy=false;if(!closed){root.IsEnabled=true;if(success){filterMode=mode;RebuildList(list.SelectedIndex);CommitFilter(mode,remember);}else RefreshPreview();}}
    }
    void RebuildList(int selectIdx){
        list.Items.Clear();
        for(int i=0;i<pages.Count;i++){
            var row=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(4,5,4,5)};
            var page=pages[i];
            var image=new Image{Width=62,Height=74,Stretch=Stretch.Uniform};
            image.IsVisibleChanged+=(s,e)=>{if(image.IsVisible)UpdateThumb(image,page);};
            row.Children.Add(image);
            row.Children.Add(new TextBlock{Text="第 "+(i+1)+" 页",Margin=new Thickness(14,0,0,0),VerticalAlignment=VerticalAlignment.Center});
            list.Items.Add(row);
        }
        if(pages.Count>0)list.SelectedIndex=Math.Max(0,Math.Min(pages.Count-1,selectIdx));
        if(list.SelectedItem!=null)list.ScrollIntoView(list.SelectedItem);
        RefreshPreview();
    }
    void MovePage(int dir){
        int i=list.SelectedIndex,j=i+dir;
        if(i<0||j<0||j>=pages.Count)return;
        var tmp=pages[i];pages[i]=pages[j];pages[j]=tmp;
        RebuildList(j);
    }
    void DeletePage(){
        int i=list.SelectedIndex;if(i<0||i>=pages.Count)return;
        pages.RemoveAt(i);RebuildList(Math.Min(i,pages.Count-1));
    }
    void RefreshPreview(){
        int i=list.SelectedIndex;bool has=i>=0&&i<pages.Count;
        preview.Source=has?Mark(Blend(pages[i].Plain,pages[i].Rendered,strengths[filterMode]),MarkFor(i),markStyle):null;
        btnEdit.IsEnabled=has&&!busy;btnDel.IsEnabled=has&&!busy;
        btnUp.IsEnabled=has&&i>0&&!busy;
        btnPdf.IsEnabled=btnImg.IsEnabled=pages.Count>0&&!busy;
        status.Text=pages.Count==0?"拖入或点击“+ 添加照片”开始扫描":"共 "+pages.Count+" 页 · 点击图像可编辑";
    }
    void EditSelected(){
        int i=list.SelectedIndex;if(busy||i<0||i>=pages.Count)return;
        var page=pages[i];var src=page.Raw;
        var editor=new Window{Owner=win,Title="裁剪/校正",Width=820,Height=650,MinWidth=520,MinHeight=420,Background=Ink(26,32,46),WindowStartupLocation=WindowStartupLocation.CenterOwner};
        DarkWindowHelper.Attach(editor);
        var body=new DockPanel{Margin=new Thickness(14)};editor.Content=body;
        var info=new TextBlock{Text="拖动四角贴合边缘位置",Foreground=Brushes.White,FontSize=14,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,0,0,6)};
        DockPanel.SetDock(info,Dock.Top);body.Children.Add(info);
        var controls=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,8,0,0)};
        DockPanel.SetDock(controls,Dock.Bottom);body.Children.Add(controls);

        var stage=new Canvas{Background=Brushes.Transparent,ClipToBounds=true};body.Children.Add(stage);
        BitmapSource work=src;int rotSteps=0;
        double[] start=page.Adjusted??page.Detected??new[]{0.0,0.0,1.0,0.0,1.0,1.0,0.0,1.0};
        double[] q=(double[])start.Clone();
        var image=new Image{Source=work,Stretch=Stretch.Fill};stage.Children.Add(image);
        var ring=new Polygon{Stroke=Brushes.Turquoise,StrokeThickness=2,Fill=new SolidColorBrush(Color.FromArgb(45,90,155,210))};stage.Children.Add(ring);
        var dots=new Ellipse[4];
        for(int k=0;k<4;k++){dots[k]=new Ellipse{Width=17,Height=17,Stroke=Brushes.White,StrokeThickness=2,Fill=Brushes.Turquoise,Cursor=Cursors.Hand};stage.Children.Add(dots[k]);}
        double left=0,top=0,w=1,h=1;
        Action paint=()=>{
            double sw=stage.ActualWidth,sh=stage.ActualHeight;if(sw<10||sh<10)return;
            double fit=Math.Max(.0001,Math.Min((sw-44)/work.PixelWidth,(sh-44)/work.PixelHeight));
            w=fit*work.PixelWidth;h=fit*work.PixelHeight;left=(sw-w)/2;top=(sh-h)/2;
            image.Source=work;image.Width=w;image.Height=h;Canvas.SetLeft(image,left);Canvas.SetTop(image,top);
            var pts=new PointCollection();
            for(int k=0;k<4;k++){var pt=new Point(left+w*q[k*2],top+h*q[k*2+1]);pts.Add(pt);Canvas.SetLeft(dots[k],pt.X-8.5);Canvas.SetTop(dots[k],pt.Y-8.5);}
            ring.Points=pts;
        };
        stage.SizeChanged+=(s,e)=>paint();
        int handle=-1;
        stage.MouseLeftButtonDown+=(s,e)=>{
            var pt=e.GetPosition(stage);double best=29;handle=-1;
            for(int k=0;k<ring.Points.Count;k++){double d=(pt-ring.Points[k]).Length;if(d<best){best=d;handle=2*k;}}
            if(handle>=0)stage.CaptureMouse();
        };
        stage.MouseMove+=(s,e)=>{
            if(!stage.IsMouseCaptured||handle<0)return;
            var pt=e.GetPosition(stage);var next=(double[])q.Clone();
            next[handle]=Math.Max(0,Math.Min(1,(pt.X-left)/w));next[handle+1]=Math.Max(0,Math.Min(1,(pt.Y-top)/h));
            if(CardEdges.convex(next)){q=next;paint();}
        };
        stage.MouseLeftButtonUp+=(s,e)=>{handle=-1;stage.ReleaseMouseCapture();};
        controls.Children.Add(Btn("取消",editor.Close));
        controls.Children.Add(Btn("重置",()=>{work=src;rotSteps=0;q=(double[])start.Clone();paint();}));
        controls.Children.Add(Btn("原始图片",()=>{work=src;rotSteps=0;q=new[]{0.0,0.0,1.0,0.0,1.0,1.0,0.0,1.0};paint();}));
        controls.Children.Add(Btn("旋转",()=>{
            var r=new TransformedBitmap(work,new RotateTransform(90));r.Freeze();work=r;rotSteps=(rotSteps+1)&3;
            var mapped=new double[8];for(int k=0;k<8;k+=2){mapped[k]=1.0-q[k+1];mapped[k+1]=q[k];}
            q=CardEdges.shift(mapped,6);paint();
        }));
        controls.Children.Add(Btn("完成",()=>{
            try{
                var nextWarped=WarpDoc(work,q);
                var plain=PagePreview(nextWarped);
                var nextPreview=filterMode==DocScanEngine.FilterOriginal?plain:PagePreview(RenderFilter(nextWarped,filterMode));
                if((rotSteps&3)!=0){page.Raw=work;page.Detected=null;}
                page.Adjusted=q;page.Plain=plain;page.Rendered=nextPreview;
                editor.Close();RebuildList(i);
            }catch(Exception ex){MessageBox.Show(editor,ex.Message,"校正失败");}
        },true));
        editor.ShowDialog();
    }
    internal string[] Generated {get;private set;}
    async void Export(bool asPdf){
        if(busy||closed||pages.Count==0)return;
        string path=null;
        if(asPdf){
            var dlg=new SaveFileDialog{Title="导出扫描 PDF",FileName="扫描文档.pdf",Filter="PDF 文档|*.pdf"};
            if(dlg.ShowDialog(win)!=true)return;
            path=dlg.FileName;
        }
        busy=true;root.IsEnabled=false;status.Text=asPdf?"正在导出…":"正在生成…";
        var snap=pages.ToArray();
        var token=stop.Token;
        var files=new List<string>();
        int mode=filterMode,style=markStyle,amount=strengths[filterMode];
        string text=markText;
        int scope=markScope;
        Func<int,string> pageText=i=>DocScanEngine.IncludesPage(scope,i,snap.Length)?text:"";
        try{
            var renderedPages=await Task.Run(()=>{
                var res=new BitmapSource[snap.Length];
                int workers=snap.Length>1?Math.Max(2,Math.Min(4,Environment.ProcessorCount)):1;
                Parallel.For(0,snap.Length,new ParallelOptions{CancellationToken=token,MaxDegreeOfParallelism=workers},i=>{
                    token.ThrowIfCancellationRequested();
                    res[i]=RenderPage(snap[i],mode,amount);
                });
                return res;
            },token);
            await CollageWindow.Sta(()=>{
                if(asPdf){
                    Engine.Atomic(path,dest=>{
                        var streams=new List<MemoryStream>();
                        try{
                            using(var pdf=new PdfSharp.Pdf.PdfDocument()){
                                for(int i=0;i<snap.Length;i++){
                                    token.ThrowIfCancellationRequested();
                                    var bmp=Mark(renderedPages[i],pageText(i),style);
                                    var ms=new MemoryStream();streams.Add(ms);
                                    var enc=new JpegBitmapEncoder{QualityLevel=92};
                                    enc.Frames.Add(BitmapFrame.Create(bmp));enc.Save(ms);ms.Position=0;
                                    var p=pdf.AddPage();
                                    p.Width=PdfSharp.Drawing.XUnit.FromPoint(595);
                                    p.Height=PdfSharp.Drawing.XUnit.FromPoint(Math.Max(1,595.0*bmp.PixelHeight/Math.Max(1,bmp.PixelWidth)));
                                    using(var im=PdfSharp.Drawing.XImage.FromStream(ms))
                                    using(var g=PdfSharp.Drawing.XGraphics.FromPdfPage(p))g.DrawImage(im,0,0,p.Width.Point,p.Height.Point);
                                }
                                token.ThrowIfCancellationRequested();
                                pdf.Save(dest);
                            }
                        }finally{foreach(var ms in streams)ms.Dispose();}
                    });
                }else{
                    string dir=GeneratedImages.Folder();
                    for(int i=0;i<snap.Length;i++){
                        token.ThrowIfCancellationRequested();
                        var bmp=Mark(renderedPages[i],pageText(i),style);
                        string output=Path.Combine(dir,"扫描文档"+(snap.Length==1?"":"_"+(i+1).ToString("D2"))+".png");
                        files.Add(output);
                        GeneratedImages.Save(bmp,output,token);
                    }
                }
            },token);
            if(closed)return;
            busy=false;root.IsEnabled=true;
            if(asPdf){RefreshPreview();status.Text="已保存到 "+Path.GetFileName(path);}
            else{Generated=files.ToArray();win.Close();}
        }catch(OperationCanceledException){}
        catch(Exception e){if(!closed)MessageBox.Show(win,e.Message,asPdf?"导出失败":"保存失败");}
        finally{
            if(Generated==null)GeneratedImages.Discard(files);
            if(!closed&&busy){busy=false;root.IsEnabled=true;RefreshPreview();}
        }
    }
}

sealed class Studio {
    // The image editor owns its drafts. A save writes an independent PNG and returns it to the converter.
    static StackPanel ToolContent(Button button,int index,string label,bool stacked){
        string[] paths={
            "M8,3 L3,8 8,13 M3,8 H14 C23,8 23,20 14,20 H8",
            "M16,3 L21,8 16,13 M21,8 H10 C1,8 1,20 10,20 H16",
            "M7,4 H3 V8 M17,4 H21 V8 M7,20 H3 V16 M17,20 H21 V16 M6,8 H18 V16 H6 Z",
            "M3,5 H5.5 M10.5,5 H21 M3,12 H13.5 M18.5,12 H21 M3,19 H5.5 M10.5,19 H21 M5.5,5 A2.5,2.5 0 1 1 10.5,5 A2.5,2.5 0 1 1 5.5,5 M13.5,12 A2.5,2.5 0 1 1 18.5,12 A2.5,2.5 0 1 1 13.5,12 M5.5,19 A2.5,2.5 0 1 1 10.5,19 A2.5,2.5 0 1 1 5.5,19",
            "M8,12 A4,4 0 1 1 16,12 A4,4 0 1 1 8,12 M12,2 A10,10 0 0 1 17,3.34 M20.66,7 A10,10 0 0 1 22,12 M20.66,17 A10,10 0 0 1 17,20.66 M12,22 A10,10 0 0 1 7,20.66 M3.34,17 A10,10 0 0 1 2,12 M3.34,7 A10,10 0 0 1 7,3.34",
            "M3,3 H9 V9 H3 Z M15,3 H21 V9 H15 Z M9,9 H15 V15 H9 Z M3,15 H9 V21 H3 Z M15,15 H21 V21 H15 Z",
            "M4,12 H20 M12,4 V20",
            "M5,4 H19 M12,4 V20",
            "M4,17 L16,5 Q18,3 20,5 Q22,7 20,9 L8,21 L3,22 Z M14,7 L18,11 M11,21 H21",
            "M10,13.5 L10,6.5 Q10,4.8 11.6,4.8 Q13.2,4.8 13.2,6.5 L13.2,11.5 Q15.2,10.8 15.8,12.2 Q17.6,11.8 18,13.4 L18,16.5 C18,19.8 15.5,21.5 12.2,21.5 C9.2,21.5 7.5,19.4 6.5,16.8 L5.6,14.5 Q5.2,13.2 6.5,12.8 Q7.6,12.5 8.4,13.6 L10,15.4 M4.2,5.6 A3.6,3.6 0 0 1 7.6,1.9 M16.4,1.9 A3.6,3.6 0 0 1 19.8,5.6",
            "M4,5 H15 V16 H4 Z M9,9 H20 V20 H9 Z",
            "M7,4 V19 M4,7 L7,4 L10,7 M17,20 V5 M14,17 L17,20 L20,17"
        };
        var group=new StackPanel{Orientation=stacked?Orientation.Vertical:Orientation.Horizontal};
        var glyph=new System.Windows.Shapes.Path{Data=Geometry.Parse(paths[index]),StrokeThickness=index==6?2.1:1.7,
            StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
            Width=24,Height=24,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        glyph.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,new System.Windows.Data.Binding("Foreground"){Source=button});
        group.Children.Add(glyph);
        if(label.Length>0)group.Children.Add(new TextBlock{Text=label,HorizontalAlignment=HorizontalAlignment.Center,
            VerticalAlignment=VerticalAlignment.Center,FontSize=13,Margin=stacked?new Thickness(0,3,0,0):new Thickness(4,0,0,0)});
        return group;
    }
    static void WireRail(ScrollViewer rail){
        rail.PanningMode=PanningMode.HorizontalOnly;
        rail.PreviewMouseWheel+=(s,e)=>{
            if(rail.ScrollableWidth<=0)return;
            rail.ScrollToHorizontalOffset(rail.HorizontalOffset-e.Delta);e.Handled=true;
        };
        Point down=new Point();double offset=0;bool tracking=false;
        rail.PreviewMouseLeftButtonDown+=(s,e)=>{
            tracking=e.StylusDevice==null&&rail.ScrollableWidth>0&&e.GetPosition(rail).Y<rail.ViewportHeight;
            down=e.GetPosition(rail);offset=rail.HorizontalOffset;
        };
        rail.PreviewMouseMove+=(s,e)=>{
            if(!tracking||e.LeftButton!=MouseButtonState.Pressed)return;
            double dx=e.GetPosition(rail).X-down.X;
            if(!rail.IsMouseCaptured&&(Math.Abs(dx)<SystemParameters.MinimumHorizontalDragDistance||!rail.CaptureMouse()))return;
            rail.ScrollToHorizontalOffset(offset-dx);e.Handled=true;
        };
        rail.PreviewMouseLeftButtonUp+=(s,e)=>{
            tracking=false;
            if(rail.IsMouseCaptured){rail.ReleaseMouseCapture();e.Handled=true;}
        };
    }
    static double PanLimit(double value,double zoom,double viewport){
        double edge=Math.Max(0,zoom-1)*viewport/2;
        return Limit(value,-edge,edge);
    }
    static double ViewScale(double n){return double.IsNaN(n)||Math.Abs(n-1)<.025?1:Limit(n,.5,8);}
    internal sealed class PhotoOverlayItem {
        public bool IsBase;
        public string FilePath;
        public string Name;
        public BitmapSource Preview;
        public double Aspect = 1.0;
        public double Cx = 0.5, Cy = 0.5;
        public double WidthFrac = 1.0, HeightFrac = 1.0;
        public double Scale = 1.0;

        public PhotoOverlayItem Clone() {
            return (PhotoOverlayItem)MemberwiseClone();
        }

        public static PhotoOverlayItem CreateBase(double canvasAspect) {
            return new PhotoOverlayItem {
                IsBase = true, Name = "底图", Aspect = Math.Max(0.05, canvasAspect),
                Cx = 0.5, Cy = 0.5, WidthFrac = 1.0, HeightFrac = 1.0, Scale = 1.0
            };
        }

        public static PhotoOverlayItem CreateOverlay(string path, string name, BitmapSource preview, double canvasAspect) {
            double imgAspect = preview != null && preview.PixelHeight > 0
                ? (double)preview.PixelWidth / preview.PixelHeight : 1.0;
            double wf, hf;
            if (imgAspect < 0.78) {
                // Tall / long image: fit full canvas height (顶格完整显示)
                hf = 1.0;
                wf = imgAspect / Math.Max(0.05, canvasAspect);
                if (wf > 1.0) { wf = 1.0; hf = Math.Max(0.05, canvasAspect) / Math.Max(0.05, imgAspect); }
            } else {
                // Normal / landscape / square image: balanced centered fit
                wf = 0.62;
                hf = wf * Math.Max(0.05, canvasAspect) / Math.Max(0.05, imgAspect);
                if (hf > 0.62) { hf = 0.62; wf = hf * imgAspect / Math.Max(0.05, canvasAspect); }
            }
            return new PhotoOverlayItem {
                IsBase = false, FilePath = path, Name = name, Preview = preview,
                Aspect = imgAspect, Cx = 0.5, Cy = 0.5, WidthFrac = wf, HeightFrac = hf, Scale = 1.0
            };
        }

        public Rect BoundsIn(Rect canvasBounds) {
            double w = canvasBounds.Width * WidthFrac * Scale;
            double h = canvasBounds.Height * HeightFrac * Scale;
            double x = canvasBounds.Left + Cx * canvasBounds.Width - w / 2.0;
            double y = canvasBounds.Top + Cy * canvasBounds.Height - h / 2.0;
            return new Rect(x, y, Math.Max(2, w), Math.Max(2, h));
        }

        public static BitmapSource LoadPreview(string path, int maxEdge) {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.UriSource = new Uri(path);
            if (maxEdge > 0) bi.DecodePixelWidth = maxEdge;
            bi.EndInit();
            bi.Freeze();
            return bi;
        }

        public static BitmapSource LoadFull(string path) {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.UriSource = new Uri(path);
            bi.EndInit();
            bi.Freeze();
            return bi;
        }

        public static bool HasActive(List<PhotoOverlayItem> layers) {
            return layers != null && (layers.Count > 1 || (layers.Count == 1 && !layers[0].IsBase));
        }
        public static void Bake(string basePngPath, List<PhotoOverlayItem> layers) {
            if (!HasActive(layers)) return;
            BitmapSource baseBmp = LoadFull(basePngPath);
            int w = baseBmp.PixelWidth, h = baseBmp.PixelHeight;
            if (w <= 0 || h <= 0) return;
            var canvasRect = new Rect(0, 0, w, h);
            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (var dc = visual.RenderOpen()) {
                dc.DrawRectangle(Brushes.Black, null, canvasRect);
                foreach (var layer in layers) {
                    BitmapSource src = layer.IsBase ? baseBmp : (!string.IsNullOrEmpty(layer.FilePath) && File.Exists(layer.FilePath) ? LoadFull(layer.FilePath) : layer.Preview);
                    if (src == null) continue;
                    dc.DrawImage(src, layer.BoundsIn(canvasRect));
                }
            }
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(visual);
            rtb.Freeze();
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = File.Create(basePngPath)) enc.Save(fs);
        }
    }
    internal sealed class Gallery {
        readonly Window dialog;
        readonly Studio host;
        readonly List<Clip> files;
        readonly List<string> outputs=new List<string>();
        readonly Dictionary<string,string> outputNames=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        readonly Grid deck=new Grid{ClipToBounds=true,Background=ColorOf("#151B29")};
        readonly Image front=new Image(),behind=new Image();
        readonly Canvas overlay=new Canvas{IsHitTestVisible=false};
        readonly Canvas photoWords=new Canvas{IsHitTestVisible=false,ClipToBounds=true};
        readonly Rectangle rectangle=new Rectangle{Stroke=Brushes.White,StrokeThickness=2,Fill=ColorOf("#265999FF")};
        readonly TranslateTransform shift=new TranslateTransform(),other=new TranslateTransform();
        readonly ScaleTransform scale=new ScaleTransform();
        readonly StackPanel rail=new StackPanel{Orientation=Orientation.Horizontal};
        readonly ScrollViewer strip=new ScrollViewer{HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
        readonly TextBlock count=new TextBlock{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
        readonly Button reset;
        readonly Dictionary<string,BitmapSource> cache=new Dictionary<string,BitmapSource>(StringComparer.OrdinalIgnoreCase);
        readonly CancellationTokenSource lifetime=new CancellationTokenSource();
        readonly SemaphoreSlim readers=new SemaphoreSlim(2);
        CancellationTokenSource pending;
        Clip edit;
        Spot mosaic=new Spot(.14);
        readonly List<RegionCue> storedPixels=new List<RegionCue>();int pixelSlot=-1,pixelHit=-2;
        bool photoBrush,brushGesture,brushStarted;int brushRadius=5,photoRangePref=14,photoPower=50,photoModeKind=2;Button photoDone,photoClear;DateTime photoFlashAt=DateTime.MinValue;System.Windows.Threading.DispatcherTimer photoFlashTimer;
        void FlashPhotoRange(){photoFlashAt=DateTime.UtcNow;if(photoFlashTimer==null){photoFlashTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(80)};photoFlashTimer.Tick+=(o,e)=>{if((DateTime.UtcNow-photoFlashAt).TotalMilliseconds>=960)photoFlashTimer.Stop();Guide();};}photoFlashTimer.Start();Guide();}
        bool PhotoFlashVisible(){double ms=(DateTime.UtcNow-photoFlashAt).TotalMilliseconds;return ms>=0&&ms<960&&((int)(ms/320))%2==0;}
        List<RegionCue> AllPixels(){var list=storedPixels.Select(z=>z.Clone()).ToList();if(mosaic.Power>0&&(pixelKind!=6||mosaic.Drawn)){var z=new RegionCue{Start=0,End=1,Kind=pixelKind,Area=mosaic};list.Insert(pixelSlot<0?list.Count:Math.Min(pixelSlot,list.Count),z);}return list;}
        void ParkPixel(){var list=AllPixels();storedPixels.Clear();storedPixels.AddRange(list);mosaic=new Spot(photoRangePref/100d);pixelSlot=-1;}
        void NewPixel(bool free){ParkPixel();mosaic.R=photoRangePref/100d;photoBrush=free;pixelKind=free?6:pixelKind==6?2:pixelKind;Select(7);RefreshPhoto();}
        void RemovePhotoSpot(){if(tool!=7){ResetTool();return;}if(mosaic.Power==0)return;Remember();mosaic=new Spot(.14);pixelSlot=-1;photoBrush=photoModeKind==6;pixelKind=photoModeKind;Select(7);RefreshPhoto();}
        void ChoosePixel(int i){if(i<0||i>=storedPixels.Count)return;var z=storedPixels[i];int old=pixelSlot;bool had=mosaic.Power>0&&(pixelKind!=6||mosaic.Drawn);ParkPixel();if(had&&old>=0&&old<=i)i++;storedPixels.RemoveAt(i);pixelSlot=i;mosaic=z.Area;pixelKind=z.Kind;photoModeKind=pixelKind;photoBrush=pixelKind==6;photoPower=mosaic.Power;}
        int HitPixel(Point p){var b=PhotoBounds();int slot=pixelSlot<0?storedPixels.Count:Math.Min(pixelSlot,storedPixels.Count);double extra=5/scale.ScaleX;for(int i=storedPixels.Count;i>=0;i--){if(i==slot&&mosaic.Hit(p,b,pixelKind,extra))return -1;if(i>0&&storedPixels[i-1].Area.Hit(p,b,storedPixels[i-1].Kind,extra))return i-1;}return -2;}
        void PaintBrush(Point p){if(!brushGesture)return;var b=PhotoBounds();if(b.IsEmpty)return;
            if(!brushStarted){MarkGesture();ParkPixel();pixelKind=6;mosaic=new Spot(Math.Max(.005,brushRadius/100d/scale.ScaleX)){Power=photoPower,Brush=new double[0]};mosaic=mosaic.Append(origin,b);brushStarted=true;}
            mosaic=mosaic.Append(p,b);spotSelected=false;if(photoDone!=null)photoDone.IsEnabled=true;if(photoClear!=null)photoClear.IsEnabled=true;if(pending==null)RefreshPhoto();
        }
        readonly List<LiquifyWarp> liquifies=new List<LiquifyWarp>();
        readonly List<List<LiquifyWarp>> liquifyPast=new List<List<LiquifyWarp>>(),liquifyFuture=new List<List<LiquifyWarp>>();
        LiquifyWarp.Builder activeLiquify;bool liquifyGesture,liquifyStarted;int liquifyRadius=12,liquifyPower=55;Button liquifyTool;
        BitmapSource liquifyBase;
        List<LiquifyWarp> AllLiquifies(){var list=new List<LiquifyWarp>(liquifies);if(activeLiquify!=null&&activeLiquify.HasMotion)list.Add(activeLiquify.Snapshot());return list;}
        void SyncLiquifyPreview(){
            if(liquifyBase==null)return;
            var warps=AllLiquifies();
            front.Source=warps.Count>0?LiquifyWarp.Apply(liquifyBase,warps):liquifyBase;
        }
        void LiquifyStep(bool forward){
            var src=forward?liquifyFuture:liquifyPast;var dst=forward?liquifyPast:liquifyFuture;if(src.Count==0)return;
            if(past.Count==50)past.RemoveAt(0);past.Add(Current());future.Clear();
            dst.Add(new List<LiquifyWarp>(liquifies));var snap=src.Last();src.RemoveAt(src.Count-1);
            liquifies.Clear();liquifies.AddRange(snap);activeLiquify=null;liquifyGesture=liquifyStarted=false;
            History();Select(10);if(liquifyBase!=null)SyncLiquifyPreview();else RefreshPhoto();
        }
        void PaintLiquify(Point p,bool finish){
            if(!liquifyGesture)return;var b=PhotoBounds();if(b.IsEmpty)return;
            double rNorm=Math.Max(.008,liquifyRadius/100d/scale.ScaleX);
            if(!liquifyStarted){
                if(liquifyBase==null)liquifyBase=front.Source as BitmapSource;
                activeLiquify=new LiquifyWarp.Builder(rNorm,liquifyPower/100d);
                activeLiquify.Append((origin.X-b.Left)/b.Width,(origin.Y-b.Top)/b.Height,b.Width,b.Height);
                liquifyStarted=true;
            }
            activeLiquify.Append((p.X-b.Left)/b.Width,(p.Y-b.Top)/b.Height,b.Width,b.Height);
            if(finish){
                PhotoSizeHint(0,false);
                if(activeLiquify!=null&&activeLiquify.HasMotion){Remember();liquifies.Add(activeLiquify.Snapshot());}
                activeLiquify=null;liquifyGesture=liquifyStarted=false;
                if(liquifyBase!=null)SyncLiquifyPreview();else RefreshPhoto();
                Select(10);
            }else{
                ShowLiquifyCursor(p);
                if(liquifyBase!=null)SyncLiquifyPreview();
            }
        }
        void ShowLiquifyCursor(Point p){
            if(photoSizeCircle!=null){overlay.Children.Remove(photoSizeCircle);photoSizeCircle=null;}
            var b=PhotoBounds();if(b.IsEmpty)return;
            double d=2*Math.Min(b.Width,b.Height)*Math.Max(.008,liquifyRadius/100d);
            var sp=PreviewRect(new Rect(p.X,p.Y,0,0));
            photoSizeCircle=new Ellipse{Width=d,Height=d,Stroke=Brushes.White,StrokeThickness=1.5,StrokeDashArray=new DoubleCollection{4,3},IsHitTestVisible=false};
            Canvas.SetLeft(photoSizeCircle,sp.X-d/2);Canvas.SetTop(photoSizeCircle,sp.Y-d/2);overlay.Children.Add(photoSizeCircle);
        }
        List<Caption> titles=new List<Caption>();Caption selectedTitle;
        readonly Canvas photoOverlays=new Canvas{ClipToBounds=true,IsHitTestVisible=false};
        Button overlayTool;
        List<PhotoOverlayItem> overlayLayers=new List<PhotoOverlayItem>();
        int selectedOverlay=-1;
        PhotoOverlayItem dragOverlayBase;
        bool overlayDragging;
        Caption titleBase;
        Rect titleBounds;bool gestureRecorded,spotSelected,spotDragAllowed,tapMoved;
        Caption tapTitle;int tapSpot=-1;
        void MarkGesture(){if(!gestureRecorded){Remember();gestureRecorded=true;}}
        int at,tool=-1;
        bool locked,discard,drag;
        double stride=76;
        Point origin;
        Button Btn(string title,Action act){
            var b=new Button{Content=title,Style=(Style)host.win.FindResource(typeof(Button)),Padding=new Thickness(12,7,12,7)};
            b.Click+=(s,e)=>{if(!locked&&edit!=null)act();};return b;
        }
        public Gallery(Studio host,List<Clip> files){
            this.host=host;this.files=files;
            var root=new DockPanel{Margin=new Thickness(14)};
            // Construct without an owner: --check builds the layout before the main window is shown.
            dialog=new Window{Title="图像编辑",Background=ColorOf("#293348"),Foreground=Brushes.White,Content=root,
                FontFamily=host.win.FontFamily,FontSize=14,MinWidth=620,MinHeight=480,Width=900,Height=620,
                WindowStartupLocation=WindowStartupLocation.CenterOwner};
            DarkWindowHelper.Attach(dialog);
            var top=new DockPanel{Margin=new Thickness(0,0,0,9)};
            var add=Btn("",Pick);add.Padding=new Thickness(0);add.Width=52;add.Height=44;add.Background=ColorOf("#38435B");
            add.Content=ToolContent(add,6,"",false);add.ToolTip="添加图片";DockPanel.SetDock(add,Dock.Right);top.Children.Add(add);
            var back=Btn("返回",()=>dialog.Close());back.Background=ColorOf("#38435B");top.Children.Add(back);
            top.Children.Add(count);DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
            var bottom=new StackPanel();DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
            reset=Btn("还原视图",()=>Zoom(1));reset.HorizontalAlignment=HorizontalAlignment.Center;bottom.Children.Add(reset);
            strip.Content=rail;strip.Margin=new Thickness(0,8,0,4);bottom.Children.Add(strip);
            strip.PreviewMouseWheel+=(s,e)=>{e.Handled=true;if(Keyboard.Modifiers==ModifierKeys.Control)Spread(e.Delta>0?1.2:.83);else strip.ScrollToHorizontalOffset(strip.HorizontalOffset-e.Delta);};
            int tap=-1;Point tapAt=new Point();
            strip.PreviewTouchDown+=(s,e)=>{
                tapAt=e.GetTouchPoint(strip).Position;
                double pos=strip.HorizontalOffset+tapAt.X;
                tap=strip.TouchesOver.Count()>1||pos>(files.Count-1)*stride+70?-1:Math.Min(files.Count-1,(int)(pos/stride));
                if(tap>=0&&pos-tap*stride>70)tap=-1;
            };
            strip.PreviewTouchMove+=(s,e)=>{if((tapAt-e.GetTouchPoint(strip).Position).Length>6)tap=-1;};
            strip.PreviewTouchUp+=(s,e)=>{int k=tap;tap=-1;if(k>=0&&k<files.Count)Switch(k);};
            strip.IsManipulationEnabled=true;
            strip.ManipulationStarting+=(s,e)=>{e.ManipulationContainer=strip;e.Mode=ManipulationModes.Scale|ManipulationModes.TranslateX;};
            strip.ManipulationDelta+=(s,e)=>{if(e.Manipulators.Count()>1)tap=-1;Spread(e.DeltaManipulation.Scale.X);strip.ScrollToHorizontalOffset(strip.HorizontalOffset-e.DeltaManipulation.Translation.X);e.Handled=true;};
            BuildControls(bottom);root.Children.Add(deck);
            var group=new TransformGroup();group.Children.Add(scale);group.Children.Add(shift);
            front.RenderTransformOrigin=new Point(.5,.5);front.RenderTransform=group;behind.RenderTransform=other;
            photoOverlays.RenderTransformOrigin=new Point(.5,.5);photoOverlays.RenderTransform=group;
            photoWords.RenderTransformOrigin=new Point(.5,.5);photoWords.RenderTransform=group;
            deck.Children.Add(behind);deck.Children.Add(front);deck.Children.Add(photoOverlays);deck.Children.Add(photoWords);deck.Children.Add(overlay);overlay.Children.Add(rectangle);rectangle.Visibility=Visibility.Collapsed;
            removeSpot=new Button{Style=null,Content="×",Width=24,Height=24,MinWidth=0,MinHeight=0,Padding=new Thickness(0),Margin=new Thickness(0),FontSize=16,
                Foreground=Brushes.White,Background=ColorOf("#282638"),BorderBrush=Brushes.White,BorderThickness=new Thickness(1),Cursor=Cursors.Hand,Focusable=false,
                ToolTip="删除（可撤销）",Visibility=Visibility.Collapsed};
            removeSpot.Click+=(s,e)=>{e.Handled=true;if(locked||edit==null)return;if(tool==8)DeleteTitle();else if(tool==11)DeleteSelectedOverlay();else if(spotSelected&&(tool==6||tool==7))RemovePhotoSpot();};
            actions.Children.Add(removeSpot);deck.Children.Add(actions);
            overlay.Children.Add(guide);deck.SizeChanged+=(s,e)=>{Guide();RenderOverlays();};
            deck.PreviewMouseWheel+=(s,e)=>{
                if(locked||edit==null||brushGesture)return;
                double factor=e.Delta>0?1.2:1/1.2;
                if(tool==-1)Zoom(scale.ScaleX*factor);
                else if(tool==7&&photoBrush||tool==10)BrushZoom(scale.ScaleX*factor,e.GetPosition(deck),e.GetPosition(deck));
                else if(tool==-2){var p=Unrotate(Normal(e.GetPosition(deck)));Remember();CropAt(edit.Clone(),p,p,factor);Select(-2);}
                else if(tool==6||tool==7){if(photoBrush)return;if(!spotSelected||(tool==6?edit.Blur:mosaic).Power==0)return;Remember();SizeSpot((tool==6?edit.Blur:mosaic).R*factor);Select(tool);}
                else if(tool==8&&selectedTitle!=null){Remember();selectedTitle.Scale=Limit(selectedTitle.Scale*factor,.0231,.264);Guide();RefreshPhoto(true);}
                else if(tool==11&&selectedOverlay>=0&&selectedOverlay<overlayLayers.Count){Remember();overlayLayers[selectedOverlay].Scale=Limit(overlayLayers[selectedOverlay].Scale*factor,.1,8.0);RenderOverlays();}
                else return;
                e.Handled=true;
            };
            deck.MouseLeftButtonDown+=(s,e)=>{
                Point p=e.GetPosition(deck);if(e.StylusDevice!=null||OnRemove(p))return;
                if(e.ClickCount>=2&&!locked&&edit!=null&&tool!=-2){var word=HitTitle(BrushPoint(p));if(word!=null){selectedTitle=word;Select(8);EditTitle(word);e.Handled=true;return;}}
                Down(BrushPoint(p));if(drag)deck.CaptureMouse();
            };
            deck.MouseMove+=(s,e)=>{if(drag&&deck.IsMouseCaptured){var p=e.GetPosition(deck);Move(BrushPoint(p));}};
            deck.MouseLeftButtonUp+=(s,e)=>{if(deck.IsMouseCaptured){deck.ReleaseMouseCapture();var p=e.GetPosition(deck);Up(BrushPoint(p));}};
            Touch();
            dialog.PreviewKeyDown+=(s,e)=>{
                if(locked||edit==null)return;
                if(e.Key==Key.Delete&&!(Keyboard.FocusedElement is TextBox)){
                    if(tool==8&&selectedTitle!=null){DeleteTitle();e.Handled=true;return;}
                    if(tool==11&&overlayLayers.Count>1&&selectedOverlay>=0&&selectedOverlay<overlayLayers.Count){DeleteSelectedOverlay();e.Handled=true;return;}
                    if((tool==6||tool==7)&&spotSelected){RemovePhotoSpot();e.Handled=true;return;}
                }
                if(Keyboard.Modifiers==ModifierKeys.Control&&(e.Key==Key.Z||e.Key==Key.Y)){Step(e.Key==Key.Y);e.Handled=true;return;}
                if(e.Key==Key.Escape){if(tool==-1)dialog.Close();else Select(-1);e.Handled=true;}
                if(tool==-1&&(e.Key==Key.Left||e.Key==Key.Right)){Switch(at+(e.Key==Key.Left?-1:1));e.Handled=true;}
            };
            dialog.Closing+=(s,e)=>{
                if(locked){e.Cancel=true;return;}
                if(!discard&&Changed){
                    var answer=Ask();e.Cancel=answer!=MessageBoxResult.No;
                    if(answer==MessageBoxResult.Yes)dialog.Dispatcher.BeginInvoke(new Action(()=>Save(()=>{discard=true;dialog.Close();})));
                }
            };
            dialog.Closed+=(s,e)=>{lifetime.Cancel();if(pending!=null)pending.Cancel();};
        }
        public void CheckLayout(){
            if(dialog.Owner!=null)throw new IOException("图像编辑自检不应依赖已显示的主窗口");
            var root=(FrameworkElement)dialog.Content;
            root.Measure(new Size(900,620));root.Arrange(new Rect(0,0,900,620));
            Select(-1);Zoom(2);
            if(reset.Visibility!=Visibility.Visible||deck.ActualWidth<350)throw new IOException("图像编辑布局异常");
            Zoom(1);if(reset.Visibility!=Visibility.Collapsed)throw new IOException("预览还原异常");
            edit=new Clip{W=640,H=480,Photo=true,Original=3,Length=3};
            if(host.Get<ScrollViewer>("videoTools").PanningMode!=PanningMode.HorizontalOnly)throw new IOException("视频工具栏滚动异常");
            foreach(int id in new[]{-2,0,6,7}){
                Select(id);root.Measure(new Size(620,480));root.Arrange(new Rect(0,0,620,480));
                if(panel.Visibility!=Visibility.Visible||deck.ActualHeight<100)throw new IOException("图像工具栏布局异常");
            }
            edit.Blur.Power=55;Select(6);
            if(guide.Visibility!=Visibility.Visible||removeSpot.Visibility!=Visibility.Visible)throw new IOException("缺少局部调整标记");
            var sample=new Caption{Text="选择测试",Start=0,End=2,X=.5,Y=.5};titles.Add(sample);
            Select(-1);root.Measure(new Size(900,620));root.Arrange(new Rect(0,0,900,620));
            var t=TextBounds(sample);if(t.IsEmpty||HitTitle(new Point(t.X+t.Width/2,t.Y+t.Height/2))!=sample)throw new IOException("图片文字命中失败");
            PickPhoto(sample,-1);if(selectedTitle!=sample||removeSpot.Visibility!=Visibility.Visible)throw new IOException("图片文字选中失败");
            PickPhoto(null,-1);if(selectedTitle!=null||removeSpot.Visibility!=Visibility.Collapsed)throw new IOException("图片文字取消选中失败");
            PickPhoto(null,6);if(!spotSelected||removeSpot.Visibility!=Visibility.Visible)throw new IOException("图片模糊选中失败");
            PickPhoto(null,-1);if(spotSelected||removeSpot.Visibility!=Visibility.Collapsed)throw new IOException("图片模糊取消选中失败");
            titles.Clear();Select(-1);edit=null;
        }
        public void Show(){
            if(files.Count==0&&!AppendFiles(host.win))return;
            // The real editor is opened from the visible main window, so ownership is safe here.
            dialog.Owner=host.win;
            dialog.Width=Math.Max(dialog.MinWidth,host.win.ActualWidth);
            dialog.Height=Math.Max(dialog.MinHeight,host.win.ActualHeight);
            int initial=host.items.SelectedIndex;
            int first=initial>=0&&initial<host.library.Count?Math.Max(0,files.IndexOf(host.library[initial])):0;
            dialog.Loaded+=(s,e)=>Load(first);dialog.Closed+=(s,e)=>{if(photoFlashTimer!=null)photoFlashTimer.Stop();};dialog.ShowDialog();
            if(outputs.Count>0)host.Accept(outputs.Distinct().ToArray(),outputNames);
        }
        bool AppendFiles(Window owner){
            var picker=new OpenFileDialog{Filter="静态图片|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.tif;*.tiff;*.avif;*.jxl;*.tga;*.ico;*.ppm;*.pgm;*.jfif;*.jp2;*.pam;*.pbm;*.heic",Multiselect=true};
            if(picker.ShowDialog(owner)!=true)return false;
            int before=files.Count;
            foreach(string f in picker.FileNames)if(!files.Any(c=>Same(f,c.FileName))&&!originals.Values.Any(c=>Same(f,c.FileName)))files.Add(new Clip{FileName=f,Photo=true});
            return files.Count>before;
        }
        void Pick(){int n=files.Count;if(AppendFiles(dialog)){Tiles();Switch(n);}}
        void Touch(){
            var points=new Dictionary<int,Point>();double span=0,start=1;bool pinch=false,pinchLocked=false,brushPinch=false;
            Clip basis=null;Point pivot=new Point();int mode=-1;
            deck.PreviewTouchDown+=(s,e)=>{
                Point p=e.GetTouchPoint(deck).Position;if(locked||OnRemove(p))return;e.Handled=true;
                points[e.TouchDevice.Id]=p;e.TouchDevice.Capture(deck);
                if(points.Count==1){pinch=pinchLocked=brushPinch=false;Down(BrushPoint(p));}
                if(points.Count>2||pinch){pinchLocked=true;return;}
                if(points.Count==2){tapMoved=true;drag=false;if(brushGesture&&brushStarted)RefreshPhoto();brushGesture=false;if(liquifyGesture&&liquifyStarted){activeLiquify=null;liquifyStarted=false;PhotoSizeHint(0,false);RefreshPhoto();}liquifyGesture=false;}
                if(points.Count==2&&edit!=null&&front.Source!=null){
                    mode=tool;rectangle.Visibility=Visibility.Collapsed;
                    var pair=points.Values.ToArray();pinch=true;drag=false;brushPinch=tool!=-2&&(tool<6||tool==7&&photoBrush||tool==10||(tool==6||tool==7)&&!spotSelected||tool==8&&selectedTitle==null);if(!brushPinch&&scale.ScaleX==1)Slide(0);span=Math.Max(1,(pair[0]-pair[1]).Length);start=scale.ScaleX;
                    if(brushPinch){pivot=pair[0]+(pair[1]-pair[0])*.5;return;}
                    if(mode==-2){
                        basis=edit.Clone();pivot=Unrotate(Normal(pair[0]+(pair[1]-pair[0])*.5));Remember();
                    }else if(mode==8){start=selectedTitle.Scale;}
                    else if(mode>=6){start=(mode==6?edit.Blur:mosaic).R;}
                }
            };
            deck.PreviewTouchMove+=(s,e)=>{
                if(!points.ContainsKey(e.TouchDevice.Id))return;e.Handled=true;
                Point p=points[e.TouchDevice.Id]=e.GetTouchPoint(deck).Position;
                if(pinch&&!pinchLocked&&points.Count==2&&tool==mode&&!locked){
                    var pair=points.Values.ToArray();double k=(pair[0]-pair[1]).Length/span;
                    if(brushPinch){var mid=pair[0]+(pair[1]-pair[0])*.5;BrushZoom(scale.ScaleX*k,pivot,mid);span=Math.Max(1,(pair[0]-pair[1]).Length);pivot=mid;}
                    else if(mode==-1)Zoom(start*k);
                    else if(mode==-2)CropAt(basis,pivot,SourcePoint(basis,pair[0]+(pair[1]-pair[0])*.5),k);
                    else if(mode==8&&selectedTitle!=null){double next=Limit(start*k,.0231,.264);if(next!=selectedTitle.Scale){MarkGesture();selectedTitle.Scale=next;Guide();RefreshPhoto(true);}}
                    else if((mode==6||mode==7)&&(mode==6?edit.Blur:mosaic).Power>0){double next=Limit(start*k,mode==7&&pixelKind==6?.01:.04,1);if(next!=(mode==6?edit.Blur:mosaic).R){MarkGesture();SizeSpot(next);}}
                }
                else if(!pinch&&points.Count==1&&drag)Move(BrushPoint(p));
            };
            deck.PreviewTouchUp+=(s,e)=>{
                if(!points.Remove(e.TouchDevice.Id))return;e.Handled=true;
                if(pinch)pinchLocked=true;
                if(!pinch&&points.Count==0){var p=e.GetTouchPoint(deck).Position;Up(BrushPoint(p));}
                else if(pinch&&!brushPinch&&points.Count==0&&tool==mode&&mode!=-1&&!locked){if(mode==6||mode==7)Select(mode);RefreshPhoto();}
                e.TouchDevice.Capture(null);
            };
            deck.LostTouchCapture+=(s,e)=>{if(points.Remove(e.TouchDevice.Id)){drag=false;brushGesture=false;if(liquifyGesture){liquifyGesture=false;liquifyStarted=false;activeLiquify=null;PhotoSizeHint(0,false);}pinchLocked=true;if(!brushPinch&&scale.ScaleX==1)Slide(0);}};
        }
        Point BrushPoint(Point p){return new Point(deck.ActualWidth/2+(p.X-deck.ActualWidth/2-shift.X)/scale.ScaleX,deck.ActualHeight/2+(p.Y-deck.ActualHeight/2-shift.Y)/scale.ScaleY);}
        void BrushZoom(double n,Point before,Point after){
            double old=scale.ScaleX;double next=Limit(n,1,8);if(double.IsNaN(next))return;
            double cx=deck.ActualWidth/2,cy=deck.ActualHeight/2,k=next/old;
            shift.X=PanLimit(after.X-cx-(before.X-cx-shift.X)*k,next,deck.ActualWidth);
            shift.Y=PanLimit(after.Y-cy-(before.Y-cy-shift.Y)*k,next,deck.ActualHeight);
            scale.ScaleX=scale.ScaleY=next;reset.Visibility=next==1?Visibility.Collapsed:Visibility.Visible;Guide();
        }
        void Zoom(double n){
            if(double.IsNaN(n))return;
            scale.ScaleX=scale.ScaleY=ViewScale(n);
            reset.Visibility=scale.ScaleX==1?Visibility.Collapsed:Visibility.Visible;shift.X=shift.Y=0;Guide();
        }
        void Spread(double factor){
            if(double.IsNaN(factor)||factor<=0||factor==1)return;
            double old=stride;stride=Limit(stride*factor,14,90);
            foreach(Border b in rail.Children)b.Margin=new Thickness(0,0,b==rail.Children[rail.Children.Count-1]?0:stride-70,0);
            strip.ScrollToHorizontalOffset((strip.HorizontalOffset+strip.ViewportWidth/2)*stride/old-strip.ViewportWidth/2);
        }
        void Tiles(){
            count.Text="图像编辑    "+(at+1)+" / "+files.Count;
            strip.Visibility=files.Count<2?Visibility.Collapsed:Visibility.Visible;
            if(files.Count<2)return;
            while(rail.Children.Count<files.Count){
                int index=rail.Children.Count;var img=new Image{Stretch=Stretch.UniformToFill,Width=64,Height=60};
                var tile=new Border{Width=70,Height=66,Child=img,BorderThickness=new Thickness(3),Cursor=Cursors.Hand,Background=ColorOf("#3D485F"),ClipToBounds=true};
                tile.MouseLeftButtonUp+=(s,e)=>{if(e.StylusDevice==null)Switch(index);};
                rail.Children.Add(tile);
            }
            for(int i=0;i<files.Count;i++){
                var tile=(Border)rail.Children[i];tile.Margin=new Thickness(0,0,i+1==files.Count?0:stride-70,0);
                tile.BorderBrush=i==at?ColorOf("#C4B9FF"):Brushes.Transparent;
                if(i==at)strip.ScrollToHorizontalOffset(Math.Max(at*stride+70-Math.Max(70,strip.ViewportWidth),Math.Min(at*stride,strip.HorizontalOffset)));
            }
            if(!watching){watching=true;strip.ScrollChanged+=(s,e)=>LoadVisible();}
            LoadVisible();
        }
        readonly HashSet<int> visibleTiles=new HashSet<int>();
        bool watching;
        void LoadVisible(){
            if(files.Count<2||rail.Children.Count!=files.Count)return;
            int first=Math.Max(0,(int)(strip.HorizontalOffset/stride)-1),end=Math.Min(files.Count,first+4+(int)(Math.Max(640,strip.ViewportWidth)/stride));
            foreach(int stale in visibleTiles.Where(n=>n<first||n>=end).ToArray()){
                var old=(Image)((Border)rail.Children[stale]).Child;old.Source=null;old.Tag=null;visibleTiles.Remove(stale);
            }
            for(int i=first;i<end;i++){
                visibleTiles.Add(i);
                var img=(Image)((Border)rail.Children[i]).Child;
                if(!Equals(img.Tag,files[i].FileName)){img.Tag=files[i].FileName;TilePhoto(files[i],img);}
            }
        }
        async void TilePhoto(Clip c,Image img){
            string path=c.FileName;var token=lifetime.Token;
            try{
                await readers.WaitAsync(token);
                try{
                    if(!Equals(img.Tag,path))return;var b=await Task.Run(()=>PreviewSource(c,138,token));
                    if(Equals(img.Tag,path))img.Source=b;
                }finally{readers.Release();}
            }catch(Exception){if(Equals(img.Tag,path))img.ToolTip="缩略图不可用";}
        }
        internal static BitmapSource PreviewSource(Clip c,int limit,CancellationToken ct,Spot mask=default(Spot),int blurKind=0,int pixelKind=2,List<Caption> titles=null,List<RegionCue> masks=null){
            var copy=c.W==0?Engine.Probe(c.FileName,ct):c;
            string p=Path.Combine(Path.GetTempPath(),"fc-photo-"+Guid.NewGuid().ToString("N")+".png");
            try{Engine.RenderPhoto(copy,mask,p,limit,ct,blurKind,pixelKind,titles,masks);return ReadPhoto(File.ReadAllBytes(p));}finally{File.Delete(p);}
        }
        readonly Grid panel=new Grid{Margin=new Thickness(2,3,2,3),Background=ColorOf("#323D54")};
        readonly StackPanel pages=new StackPanel();
        readonly Button[] tools=new Button[7];
        readonly Dictionary<int,Clip> originals=new Dictionary<int,Clip>();
        int blurKind,pixelKind=2,cropChoice;
        bool customAngle;
        readonly Canvas actions=new Canvas();
        readonly Button removeSpot;
        readonly Rectangle guide=new Rectangle{Stroke=Brushes.White,StrokeThickness=1.6,StrokeDashArray=new DoubleCollection{4,3}};
        Ellipse photoSizeCircle;
        void PhotoSizeHint(double n,bool free){if(photoSizeCircle!=null){overlay.Children.Remove(photoSizeCircle);photoSizeCircle=null;}if(n<=0||edit==null)return;Rect b=PhotoBounds();if(b.IsEmpty)return;double d=2*Math.Min(b.Width,b.Height)*(free?Math.Max(.005,n/100/scale.ScaleX)*scale.ScaleX:n/100*scale.ScaleX);photoSizeCircle=new Ellipse{Width=d,Height=d,Stroke=Brushes.White,StrokeThickness=1.5,StrokeDashArray=new DoubleCollection{4,3},IsHitTestVisible=false};Canvas.SetLeft(photoSizeCircle,deck.ActualWidth/2-d/2);Canvas.SetTop(photoSizeCircle,deck.ActualHeight/2-d/2);overlay.Children.Add(photoSizeCircle);}
        void SizeSlider(Panel group,int lo,int hi,int value,Action<int> apply,bool free){var row=new DockPanel{Margin=new Thickness(8,1,8,1),MinHeight=34};foreach(int d in new[]{7,17}){var dot=new Ellipse{Width=d,Height=d,Fill=Brushes.White,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(5)};if(d==17)DockPanel.SetDock(dot,Dock.Right);row.Children.Add(dot);}var slider=new Slider{Minimum=lo,Maximum=hi,Value=value,TickFrequency=1,IsSnapToTickEnabled=true,VerticalAlignment=VerticalAlignment.Center,ToolTip="范围大小"};slider.ValueChanged+=(o,e)=>{apply((int)slider.Value);PhotoSizeHint(slider.Value,free);};slider.PreviewMouseDown+=(o,e)=>PhotoSizeHint(slider.Value,free);slider.PreviewMouseUp+=(o,e)=>PhotoSizeHint(0,free);slider.LostMouseCapture+=(o,e)=>PhotoSizeHint(0,free);slider.PreviewTouchDown+=(o,e)=>PhotoSizeHint(slider.Value,free);slider.PreviewTouchUp+=(o,e)=>PhotoSizeHint(0,free);slider.LostTouchCapture+=(o,e)=>PhotoSizeHint(0,free);slider.LostKeyboardFocus+=(o,e)=>PhotoSizeHint(0,free);row.Children.Add(slider);group.Children.Add(row);}
        Rect PreviewRect(Rect r){
            if(r.IsEmpty)return r;double cx=deck.ActualWidth/2,cy=deck.ActualHeight/2;
            return new Rect(cx+(r.X-cx)*scale.ScaleX+shift.X,cy+(r.Y-cy)*scale.ScaleY+shift.Y,r.Width*scale.ScaleX,r.Height*scale.ScaleY);
        }
        void ShowPhotoGuide(Rect logical,bool circle,bool deletable){
            if(logical.IsEmpty)return;var r=PreviewRect(logical);var image=PreviewRect(PhotoBounds());
            if(image.IsEmpty)return;Rect visible=Rect.Intersect(r,new Rect(0,0,deck.ActualWidth,deck.ActualHeight));visible.Intersect(image);if(visible.IsEmpty)return;
            guide.Width=r.Width;guide.Height=r.Height;guide.RadiusX=circle?r.Width/2:0;guide.RadiusY=circle?r.Height/2:0;
            Canvas.SetLeft(guide,r.X);Canvas.SetTop(guide,r.Y);
            guide.Clip=new RectangleGeometry(new Rect(image.X-r.X,image.Y-r.Y,image.Width,image.Height));
            Canvas.SetLeft(removeSpot,Limit(visible.Right-12,0,Math.Max(0,deck.ActualWidth-24)));
            Canvas.SetTop(removeSpot,Limit(visible.Top-12,0,Math.Max(0,deck.ActualHeight-24)));
            guide.Visibility=Visibility.Visible;removeSpot.Visibility=deletable?Visibility.Visible:Visibility.Collapsed;
        }
        void Guide(){
            if(removeSpot==null)return;guide.Visibility=removeSpot.Visibility=Visibility.Collapsed;
            DrawPhotoWords();if(edit==null)return;
            if(tool==8){
                if(selectedTitle==null||!titles.Contains(selectedTitle))return;
                titleBounds=TextBounds(selectedTitle);ShowPhotoGuide(titleBounds,false,true);return;
            }
            bool waiting=tool==7&&mosaic.Power==0;if((tool!=6&&tool!=7)||!spotSelected&&!waiting||waiting&&!PhotoFlashVisible())return;
            Spot spot=waiting?new Spot(photoBrush?Math.Max(.005,brushRadius/100d/scale.ScaleX):photoRangePref/100d){Power=photoPower}:tool==6?edit.Blur:mosaic;if(spot.Power<=0)return;
            int kind=tool==6?blurKind:waiting&&photoBrush?1:pixelKind;
            if(kind==6){ShowPhotoGuide(spot.BrushBounds(PhotoBounds()),false,true);return;}
            var b=PhotoBounds();if(b.IsEmpty)return;double r=Math.Min(b.Width,b.Height)*spot.R,ry=kind==3?r*.4:r;
            ShowPhotoGuide(new Rect(b.Left+spot.X*b.Width-r,b.Top+spot.Y*b.Height-ry,2*r,2*ry),kind<=1,!waiting);
        }
        // Keep editable strokes until save, with a frozen drawing shared by preview and export.
        sealed class InkLayer {
            public System.Windows.Ink.StrokeCollection Strokes;
            public DrawingGroup Drawing;
            public double W,H;
            public void Paint(DrawingContext dc,Rect target){
                dc.PushClip(new RectangleGeometry(target));
                dc.PushTransform(new MatrixTransform(target.Width/W,0,0,target.Height/H,target.X,target.Y));
                dc.DrawDrawing(Drawing);dc.Pop();dc.Pop();
            }
            public void Bake(string path){
                BitmapSource bitmap=ReadPhoto(File.ReadAllBytes(path));
                int w=bitmap.PixelWidth,h=bitmap.PixelHeight;
                var visual=new DrawingVisual();
                using(var dc=visual.RenderOpen()){
                    Rect box=new Rect(0,0,w,h);
                    dc.DrawImage(bitmap,box);Paint(dc,box);
                }
                var output=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
                output.Render(visual);
                var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(output));
                using(var file=File.Create(path))enc.Save(file);
            }
        }
        InkLayer ink;
        void Doodle(){
            if(front.Source==null||pending!=null){count.Text="请等预览加载完成";return;}
            Select(-1);
            var pane=new Window{Title="图片涂鸦",Width=890,Height=650,MinWidth=560,MinHeight=400,
                Background=ColorOf("#20293C"),Foreground=Brushes.White,Owner=dialog,FontFamily=dialog.FontFamily,
                WindowStartupLocation=WindowStartupLocation.CenterOwner};
            DarkWindowHelper.Attach(pane);var shell=new DockPanel{Margin=new Thickness(12)};pane.Content=shell;
            var toolbar=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,0,0,8)};
            DockPanel.SetDock(toolbar,Dock.Top);shell.Children.Add(toolbar);
            var footer=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,8,0,0)};
            DockPanel.SetDock(footer,Dock.Bottom);shell.Children.Add(footer);
            double unit=1200.0/Math.Max(edit.OutW,edit.OutH);
            double width=edit.OutW*unit,height=edit.OutH*unit;
            var baseBrush=new ImageBrush(front.Source){Stretch=Stretch.Fill};
            var canvas=new InkCanvas{Width=width,Height=height,Background=baseBrush,ClipToBounds=true};
            if(ink!=null){
                canvas.Strokes=ink.Strokes.Clone();
                canvas.Strokes.Transform(new Matrix(width/ink.W,0,0,height/ink.H,0,0),false);
            }
            if(titles.Count>0){
                var backing=new Grid{Width=width,Height=height,Background=baseBrush};
                var words=new Canvas{Width=width,Height=height};Rect bounds=PhotoBounds();
                if(!bounds.IsEmpty){
                    foreach(var t in titles){
                        Rect textBox;var item=PhotoWord(t,out textBox);if(item==null)continue;
                        Canvas.SetLeft(item,textBox.Left-bounds.Left);Canvas.SetTop(item,textBox.Top-bounds.Top);
                        words.Children.Add(item);
                    }
                    words.RenderTransform=new ScaleTransform(width/bounds.Width,height/bounds.Height);
                    backing.Children.Add(words);backing.Measure(new Size(width,height));backing.Arrange(new Rect(0,0,width,height));
                    canvas.Background=new VisualBrush(backing){Stretch=Stretch.Fill};
                }
            }
            shell.Children.Add(new Viewbox{Child=canvas,Stretch=Stretch.Uniform});
            var pen=canvas.DefaultDrawingAttributes;
            pen.Color=Colors.OrangeRed;pen.Width=pen.Height=7;pen.IgnorePressure=true;
            foreach(var color in new[]{Colors.OrangeRed,Colors.Gold,Colors.LimeGreen,Colors.DeepSkyBlue,Colors.MediumPurple,Colors.White,Colors.Black}){
                var swatch=Btn("",()=>{pen.Color=color;canvas.EditingMode=InkCanvasEditingMode.Ink;});
                swatch.Content=new Ellipse{Width=15,Height=15,Fill=new SolidColorBrush(color),Stroke=Brushes.Gray};
                swatch.Padding=new Thickness(5);toolbar.Children.Add(swatch);
            }
            toolbar.Children.Add(new TextBlock{Text="粗细",Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(12,0,5,0)});
            var size=new Slider{Minimum=1,Maximum=64,Value=7,Width=123,VerticalAlignment=VerticalAlignment.Center};
            size.ValueChanged+=(s,e)=>{pen.Width=pen.Height=size.Value;canvas.EditingMode=InkCanvasEditingMode.Ink;};
            toolbar.Children.Add(size);toolbar.Children.Add(Btn("橡皮",()=>canvas.EditingMode=InkCanvasEditingMode.EraseByStroke));
            var history=new List<System.Windows.Ink.StrokeCollection>{new System.Windows.Ink.StrokeCollection(canvas.Strokes)};
            int pos=0;bool restoring=false;
            Action<int> move=step=>{
                if(pos+step<0||pos+step>=history.Count)return;
                restoring=true;pos+=step;canvas.Strokes.Clear();
                if(history[pos].Count!=0)canvas.Strokes.Add(history[pos]);
                restoring=false;
            };
            canvas.Strokes.StrokesChanged+=(s,e)=>{
                if(restoring)return;
                history.RemoveRange(pos+1,history.Count-1-pos);
                history.Add(new System.Windows.Ink.StrokeCollection(canvas.Strokes));
                if(history.Count>51)history.RemoveAt(0);
                pos=history.Count-1;
            };
            footer.Children.Add(Btn("撤销",()=>move(-1)));footer.Children.Add(Btn("重做",()=>move(1)));
            footer.Children.Add(Btn("清空",()=>canvas.Strokes.Clear()));footer.Children.Add(Btn("取消",pane.Close));
            footer.Children.Add(Btn("完成",()=>{
                if(history.Count>1){
                    Remember();
                    if(canvas.Strokes.Count==0)ink=null;
                    else{
                        var group=new DrawingGroup();
                        using(var dc=group.Open())canvas.Strokes.Draw(dc);
                        group.Freeze();
                        ink=new InkLayer{Drawing=group,Strokes=canvas.Strokes.Clone(),W=width,H=height};
                    }
                    Guide();
                }
                pane.Close();
            }));
            pane.ShowDialog();
        }
        sealed class Snapshot {
            public InkLayer ink;
            public List<LiquifyWarp> warps;
            public List<PhotoOverlayItem> overlays;public int selectedOverlay;
            public Clip clip;
            public Spot mask;public List<RegionCue> masks;public int pixelSlot;public List<Caption> titles;public int selected;
            public int blurKind,pixelKind,cropChoice;public bool customAngle;
        }
        readonly List<Snapshot> past=new List<Snapshot>(),future=new List<Snapshot>(),pixelPast=new List<Snapshot>(),pixelFuture=new List<Snapshot>();
        Snapshot Current(){return new Snapshot{ink=ink,warps=new List<LiquifyWarp>(liquifies),overlays=overlayLayers.Select(o=>o.Clone()).ToList(),selectedOverlay=selectedOverlay,clip=edit.Clone(),mask=mosaic,masks=storedPixels.Select(z=>z.Clone()).ToList(),pixelSlot=pixelSlot,titles=titles.Select(t=>t.Clone()).ToList(),selected=titles.IndexOf(selectedTitle),blurKind=blurKind,pixelKind=pixelKind,cropChoice=cropChoice,customAngle=customAngle};}
        void History(){
            tools[0].IsEnabled=past.Count!=0;tools[1].IsEnabled=future.Count!=0;
        }
        void Remember(){
            if(tool==7){if(pixelPast.Count==50)pixelPast.RemoveAt(0);pixelPast.Add(Current());pixelFuture.Clear();}
            if(tool==10){if(liquifyPast.Count==50)liquifyPast.RemoveAt(0);liquifyPast.Add(new List<LiquifyWarp>(liquifies));liquifyFuture.Clear();}
            if(past.Count==50)past.RemoveAt(0);
            past.Add(Current());future.Clear();History();
        }
        void PixelStep(bool forward){var src=forward?pixelFuture:pixelPast;var dst=forward?pixelPast:pixelFuture;if(src.Count==0)return;if(past.Count==50)past.RemoveAt(0);past.Add(Current());future.Clear();dst.Add(Current());var snap=src.Last();src.RemoveAt(src.Count-1);mosaic=snap.mask;storedPixels.Clear();storedPixels.AddRange(snap.masks);pixelSlot=snap.pixelSlot;pixelKind=snap.pixelKind;ParkPixel();pixelKind=photoModeKind;photoBrush=pixelKind==6;mosaic.R=photoRangePref/100d;brushGesture=brushStarted=false;History();Select(7);RefreshPhoto();}
        void Step(bool forward){
            if(tool==7){PixelStep(forward);return;}if(tool==10){LiquifyStep(forward);return;}pixelPast.Clear();pixelFuture.Clear();liquifyPast.Clear();liquifyFuture.Clear();var src=forward?future:past;var dst=forward?past:future;
            if(src.Count==0)return;
            dst.Add(Current());var snap=src.Last();src.RemoveAt(src.Count-1);
            edit=snap.clip;mosaic=snap.mask;storedPixels.Clear();storedPixels.AddRange(snap.masks);pixelSlot=snap.pixelSlot;photoBrush=false;blurKind=snap.blurKind;pixelKind=snap.pixelKind;cropChoice=snap.cropChoice;customAngle=snap.customAngle;
            ink=snap.ink;liquifies.Clear();if(snap.warps!=null)liquifies.AddRange(snap.warps);activeLiquify=null;overlayLayers=snap.overlays!=null?snap.overlays.Select(o=>o.Clone()).ToList():new List<PhotoOverlayItem>();selectedOverlay=snap.selectedOverlay>=0&&snap.selectedOverlay<overlayLayers.Count?snap.selectedOverlay:overlayLayers.Count-1;titles=snap.titles;selectedTitle=snap.selected>=0&&snap.selected<titles.Count?titles[snap.selected]:null;
            History();Select(tool);RefreshPhoto();
        }
        void ResetTool(){
            if(tool==-1&&!Changed){Zoom(1);return;}
            Remember();
            if(tool==-2||tool==-1){edit.CopyGeometry(new Clip());cropChoice=0;customAngle=false;}
            if(tool==0||tool==-1)edit.CopyColor(new Clip());
            if(tool==6||tool==-1){edit.Blur=new Spot(.17);blurKind=0;}
            if(tool==7||tool==-1){mosaic=new Spot(.14);pixelKind=2;storedPixels.Clear();pixelSlot=-1;photoBrush=false;}
            if(tool==-1)ink=null;
            if(tool==10||tool==-1){liquifies.Clear();activeLiquify=null;}
            if(tool==8||tool==-1){titles.Clear();selectedTitle=null;}
            if(tool==11||tool==-1){overlayLayers.Clear();selectedOverlay=-1;}
            Select(tool);RefreshPhoto();
        }
        void RestoreOriginal(){
            if(MessageBox.Show(dialog,"确认还原吗？","图像编辑",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            var original=originals[at];
            if(!File.Exists(original.FileName)){MessageBox.Show(dialog,"原图已移除，已保留当前编辑。");return;}
            files[at]=original;Load(at);
        }
        void EnsureBaseOverlayLayer(){
            if(overlayLayers.Count==0&&edit!=null){
                double ca=edit.OutH>0?(double)edit.OutW/edit.OutH:1.0;
                overlayLayers.Add(PhotoOverlayItem.CreateBase(ca));
                selectedOverlay=0;
            }
        }
        void PickOverlayFromDisk(){
            var d=new OpenFileDialog{Title="选择重叠图片",Multiselect=true,Filter="图片|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.heic;*.avif;*.tif;*.tiff"};
            if(d.ShowDialog(dialog)==true)AddOverlayFiles(d.FileNames);
        }
        void PickOverlayFromExisting(List<Clip> candidates){
            if(candidates.Count==0)return;
            var picker=new Window{Title="选择已添加的图片",Owner=dialog,WindowStartupLocation=WindowStartupLocation.CenterOwner,Width=460,Height=380,ResizeMode=ResizeMode.CanResize,Background=ColorOf("#1E1F27"),Foreground=Brushes.White};
            DarkWindowHelper.Attach(picker);
            var wrap=new WrapPanel{Margin=new Thickness(10)};
            foreach(var c in candidates){
                var clip=c;
                var tile=new StackPanel{Width=82,Margin=new Thickness(4)};
                var thumb=new System.Windows.Controls.Image{Width=78,Height=78,Stretch=Stretch.Uniform};
                RenderOptions.SetBitmapScalingMode(thumb,BitmapScalingMode.HighQuality);
                try{thumb.Source=PhotoOverlayItem.LoadPreview(clip.FileName,360);}catch{}
                var frameBox=new Border{Width=78,Height=78,CornerRadius=new CornerRadius(7),ClipToBounds=true,Background=ColorOf("#2A2B36"),Child=thumb};
                var lbl=new TextBlock{Text=clip.OriginalName??Path.GetFileName(clip.FileName),Foreground=Brushes.White,FontSize=11,TextTrimming=TextTrimming.CharacterEllipsis,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,4,0,0),MaxWidth=78};
                tile.Children.Add(frameBox);tile.Children.Add(lbl);
                var btn=new Button{Content=tile,Background=ColorOf("#2A2B36"),BorderThickness=new Thickness(0),Padding=new Thickness(4),Margin=new Thickness(4),Cursor=Cursors.Hand,ToolTip=clip.FileName};
                btn.Click+=(s,e)=>{picker.Close();AddOverlayFiles(new[]{clip.FileName});};
                wrap.Children.Add(btn);
            }
            picker.Content=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=wrap};
            picker.ShowDialog();
        }
        void OpenOverlayPicker(){
            if(locked||edit==null)return;
            var candidates=new List<Clip>();
            foreach(var c in files)if(c!=null&&!string.IsNullOrEmpty(c.FileName)&&!candidates.Any(x=>Same(x.FileName,c.FileName)))candidates.Add(c);
            foreach(var c in host.library)if(c!=null&&c.Photo&&!string.IsNullOrEmpty(c.FileName)&&!candidates.Any(x=>Same(x.FileName,c.FileName)))candidates.Add(c);
            if(candidates.Count<=1){PickOverlayFromDisk();return;}
            var menu=new ContextMenu{PlacementTarget=overlayTool??(UIElement)dialog,Placement=System.Windows.Controls.Primitives.PlacementMode.Top};
            var fromDisk=new MenuItem{Header="从电脑选择图片…"};
            fromDisk.Click+=(s,e)=>PickOverlayFromDisk();
            menu.Items.Add(fromDisk);
            var fromApp=new MenuItem{Header="从已导入图片选择…"};
            fromApp.Click+=(s,e)=>PickOverlayFromExisting(candidates);
            menu.Items.Add(fromApp);
            menu.IsOpen=true;
        }
        async void AddOverlayFiles(string[] paths){
            if(paths==null||paths.Length==0||edit==null)return;
            double ca=edit.OutH>0?(double)edit.OutW/edit.OutH:1.0;
            var loaded=new List<PhotoOverlayItem>();
            try{
                await Task.Run(()=>{
                    foreach(string p in paths){
                        if(!File.Exists(p))continue;
                        var bmp=PhotoOverlayItem.LoadPreview(p,1600);
                        loaded.Add(PhotoOverlayItem.CreateOverlay(p,Path.GetFileNameWithoutExtension(p),bmp,ca));
                    }
                });
            }catch(Exception ex){MessageBox.Show(dialog,ex.Message,"重叠图片加载失败");return;}
            if(loaded.Count==0)return;
            Remember();
            EnsureBaseOverlayLayer();
            foreach(var item in loaded){overlayLayers.Add(item);selectedOverlay=overlayLayers.Count-1;}
            Select(11);
        }
        void SwapOverlayLayer(){
            if(overlayLayers.Count<=1)return;
            if(selectedOverlay<0||selectedOverlay>=overlayLayers.Count)selectedOverlay=overlayLayers.Count-1;
            int target=selectedOverlay==overlayLayers.Count-1?selectedOverlay-1:selectedOverlay+1;
            if(target<0||target>=overlayLayers.Count)return;
            Remember();
            var tmp=overlayLayers[selectedOverlay];
            overlayLayers[selectedOverlay]=overlayLayers[target];
            overlayLayers[target]=tmp;
            selectedOverlay=target;
            Select(11);
        }
        void DeleteSelectedOverlay(){
            if(overlayLayers.Count<=1||selectedOverlay<0||selectedOverlay>=overlayLayers.Count)return;
            Remember();
            overlayLayers.RemoveAt(selectedOverlay);
            if(overlayLayers.Count==1&&overlayLayers[0].IsBase){overlayLayers.Clear();selectedOverlay=-1;}
            else selectedOverlay=Math.Min(selectedOverlay,overlayLayers.Count-1);
            Select(11);
        }
        int HitOverlay(Point p){
            var b=PhotoBounds();if(b.IsEmpty)return -1;
            for(int i=overlayLayers.Count-1;i>=0;i--){
                if(overlayLayers[i].BoundsIn(b).Contains(p))return i;
            }
            return -1;
        }
        void OverlayDown(Point p){
            overlayDragging=false;dragOverlayBase=null;
            if(!PhotoOverlayItem.HasActive(overlayLayers))return;
            int hit=HitOverlay(p);
            if(hit>=0){
                if(hit!=selectedOverlay){selectedOverlay=hit;Select(11);}
                dragOverlayBase=overlayLayers[selectedOverlay].Clone();
                overlayDragging=true;
            }
        }
        void OverlayMove(Point p){
            if(!overlayDragging||dragOverlayBase==null||selectedOverlay<0||selectedOverlay>=overlayLayers.Count)return;
            var b=PhotoBounds();if(b.IsEmpty||b.Width<1||b.Height<1)return;
            if((p-origin).Length>=SystemParameters.MinimumHorizontalDragDistance)tapMoved=true;
            if(!tapMoved&&!gestureRecorded)return;
            MarkGesture();
            var cur=overlayLayers[selectedOverlay];
            cur.Cx=Limit(dragOverlayBase.Cx+(p.X-origin.X)/b.Width,-0.5,1.5);
            cur.Cy=Limit(dragOverlayBase.Cy+(p.Y-origin.Y)/b.Height,-0.5,1.5);
            RenderOverlays();
        }
        void OverlayUp(){
            overlayDragging=false;dragOverlayBase=null;
        }
        void RenderOverlays(){
            photoOverlays.Children.Clear();
            bool active=PhotoOverlayItem.HasActive(overlayLayers)&&front.Source!=null&&tool!=-2;
            front.Visibility=active?Visibility.Hidden:Visibility.Visible;
            if(!active){
                if(tool==11)removeSpot.Visibility=Visibility.Collapsed;
                return;
            }
            var b=PhotoBounds();if(b.IsEmpty)return;
            photoOverlays.Width=deck.ActualWidth;photoOverlays.Height=deck.ActualHeight;
            var clip=new RectangleGeometry(b);photoOverlays.Clip=clip;
            for(int i=0;i<overlayLayers.Count;i++){
                var layer=overlayLayers[i];
                BitmapSource src=layer.IsBase?front.Source as BitmapSource:layer.Preview;
                if(src==null)continue;
                var r=layer.BoundsIn(b);
                var img=new Image{Source=src,Width=r.Width,Height=r.Height,Stretch=Stretch.Fill,IsHitTestVisible=false};
                RenderOptions.SetBitmapScalingMode(img,BitmapScalingMode.HighQuality);
                Canvas.SetLeft(img,r.Left);Canvas.SetTop(img,r.Top);
                photoOverlays.Children.Add(img);
                if(tool==11&&i==selectedOverlay){
                    var frame=new Border{Width=r.Width,Height=r.Height,BorderBrush=ColorOf("#C0B8FF"),BorderThickness=new Thickness(2),IsHitTestVisible=false};
                    Canvas.SetLeft(frame,r.Left);Canvas.SetTop(frame,r.Top);
                    photoOverlays.Children.Add(frame);
                }
            }
            if(tool==11&&overlayLayers.Count>1&&selectedOverlay>=0&&selectedOverlay<overlayLayers.Count){
                var sr=PreviewRect(overlayLayers[selectedOverlay].BoundsIn(b));
                Canvas.SetLeft(removeSpot,Limit(sr.Right-12,4,Math.Max(4,deck.ActualWidth-28)));
                Canvas.SetTop(removeSpot,Limit(sr.Top-12,4,Math.Max(4,deck.ActualHeight-28)));
                removeSpot.Visibility=Visibility.Visible;
            }else if(tool==11){
                removeSpot.Visibility=Visibility.Collapsed;
            }
        }
        void BuildControls(StackPanel bottom){
            var confirm=photoDone=Btn("✓",()=>{if(tool==7){ParkPixel();Select(7);RefreshPhoto();}else Select(-1);});confirm.ToolTip="完成调整";confirm.FontSize=19;
            confirm.VerticalAlignment=VerticalAlignment.Bottom;confirm.HorizontalAlignment=HorizontalAlignment.Right;
            var body=new ScrollViewer{MaxHeight=150,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                Content=pages,Margin=new Thickness(8,5,62,5)};
            panel.Children.Add(body);panel.Children.Add(confirm);bottom.Children.Add(panel);
            var bar=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
            string[] labels={"撤销","重做","画面","调整","文字","马赛克","模糊"};int[] ids={-1,-1,-2,0,8,7,6};
            for(int i=0;i<7;i++){
                int k=i;
                var b=tools[i]=Btn(labels[i],()=>{if(k<2)Step(k==1);else{int id=tool==ids[k]?-1:ids[k];if(id==8)selectedTitle=titles.LastOrDefault();Select(id);if(tool==8&&titles.Count==0)EditTitle(null);}});
                b.Padding=new Thickness(13,5,13,5);b.Content=ToolContent(b,i==4?7:i==6?4:i,labels[i],true);
                b.Background=Brushes.Transparent;b.MinWidth=78;bar.Children.Add(b);
            }
            var draw=Btn("涂鸦",Doodle);
            draw.Padding=new Thickness(13,5,13,5);draw.Content=ToolContent(draw,8,"涂鸦",true);
            draw.Background=Brushes.Transparent;draw.MinWidth=78;bar.Children.Add(draw);
            liquifyTool=Btn("P图",()=>Select(tool==10?-1:10));
            liquifyTool.Padding=new Thickness(13,5,13,5);liquifyTool.Content=ToolContent(liquifyTool,9,"P图",true);
            liquifyTool.Background=Brushes.Transparent;liquifyTool.MinWidth=78;bar.Children.Add(liquifyTool);
            overlayTool=Btn("重叠",()=>{bool open=tool!=11;Select(open?11:-1);if(open&&!PhotoOverlayItem.HasActive(overlayLayers))OpenOverlayPicker();});
            overlayTool.Padding=new Thickness(13,5,13,5);overlayTool.Content=ToolContent(overlayTool,10,"重叠",true);
            overlayTool.Background=Brushes.Transparent;overlayTool.MinWidth=78;bar.Children.Add(overlayTool);
            var railView=new ScrollViewer{Content=bar,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,HorizontalContentAlignment=HorizontalAlignment.Center,
                PanningMode=PanningMode.HorizontalOnly};
            WireRail(railView);
            bottom.Children.Add(railView);History();
            var footer=new DockPanel{Margin=new Thickness(2,6,2,0),LastChildFill=false};
            var primary=Btn("保存编辑",()=>{if(Changed)Save(()=>Load(at));else count.Text="尚无更改";});
            primary.Background=ColorOf("#C0BAFF");primary.Foreground=ColorOf("#201C44");primary.FontWeight=FontWeights.Bold;
            primary.Width=114;primary.Height=44;footer.Children.Add(primary);
            var restore=Btn("还原",RestoreOriginal);restore.ToolTip="回到本次打开的原图，保留已保存的副本";
            var resetEdit=Btn("重置",ResetTool);resetEdit.ToolTip="重置当前工具或本次未保存的修改";
            foreach(var b in new[]{restore,resetEdit}){b.Background=Brushes.Transparent;b.Width=66;DockPanel.SetDock(b,Dock.Right);footer.Children.Add(b);}
            bottom.Children.Add(new Border{BorderThickness=new Thickness(0,1,0,0),BorderBrush=ColorOf("#49536B"),Child=footer});
        }
        void Parameter(Panel group,string label,int lo,int hi,int current,Action<int> apply){
            var row=new DockPanel{Margin=new Thickness(4,label=="强度"?5:3,8,label=="强度"?0:3),MinHeight=26};
            var name=new TextBlock{Width=90,Text=label+"  "+current,VerticalAlignment=VerticalAlignment.Center};
            var bar=new Slider{Minimum=lo,Maximum=hi,Value=current,IsSnapToTickEnabled=true,TickFrequency=1,VerticalAlignment=VerticalAlignment.Center};
            bool marked=false;
            bar.PreviewMouseLeftButtonDown+=(s,e)=>marked=false;
            bar.PreviewTouchDown+=(s,e)=>marked=false;
            bar.ValueChanged+=(s,e)=>{
                if(locked||edit==null)return;
                if((tool!=7||mosaic.Power>0)&&(!marked||!bar.IsMouseCaptureWithin&&!bar.AreAnyTouchesCapturedWithin)){Remember();marked=true;}
                int n=(int)bar.Value;name.Text=label+"  "+n;apply(n);if(tool==6||tool==7)spotSelected=(tool==6?edit.Blur:mosaic).Power>0;RefreshPhoto(true);
            };
            row.Children.Add(name);row.Children.Add(bar);group.Children.Add(row);
        }
        void Transform(Action<Clip> action){Remember();action(edit);Select(-2);RefreshPhoto();}
        ComboBox Choice(string name,string[] labels,int initial,Action<int> change){
            var b=new ComboBox{ItemsSource=labels,SelectedIndex=initial,Margin=new Thickness(4),Width=110,ToolTip=name,VerticalContentAlignment=VerticalAlignment.Center};
            b.SelectionChanged+=(s,e)=>{if(!locked&&edit!=null&&tool==-2&&b.SelectedIndex>=0)change(b.SelectedIndex);};
            return b;
        }
        void Select(int id){
            bool same=tool==id;bool resetView=!same&&(tool==-2||id==-2);if(!same&&tool==7)ParkPixel();tool=id;if(id==7){if(mosaic.Power==0)pixelKind=photoModeKind;photoBrush=pixelKind==6;}if(photoDone!=null)photoDone.IsEnabled=id!=7||mosaic.Power>0;if(id!=8)selectedTitle=null;spotSelected=edit!=null&&(id==6||id==7)&&(id==6?edit.Blur:mosaic).Power>0;
            PhotoSizeHint(0,false);if(resetView)Zoom(1);if(!same&&id==7)FlashPhotoRange();Guide();rectangle.Visibility=Visibility.Collapsed;drag=false;
            panel.Visibility=id==-1?Visibility.Collapsed:Visibility.Visible;
            pages.Children.Clear();
            int active=id==-2?2:id==0?3:id==6?6:id==7?5:id==8?4:-1;
            for(int i=2;i<7;i++){
                tools[i].Foreground=i==active?ColorOf("#D3CEFF"):Brushes.White;
                tools[i].Background=i==active?ColorOf("#464F70"):Brushes.Transparent;
            }
            if(liquifyTool!=null){
                liquifyTool.Foreground=id==10?ColorOf("#D3CEFF"):Brushes.White;
                liquifyTool.Background=id==10?ColorOf("#464F70"):Brushes.Transparent;
            }
            if(overlayTool!=null){
                overlayTool.Foreground=id==11?ColorOf("#D3CEFF"):Brushes.White;
                overlayTool.Background=id==11?ColorOf("#464F70"):Brushes.Transparent;
            }
            RenderOverlays();
            if(edit==null||id==-1)return;
            if(id==-2){
                var row=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Center};
                row.Children.Add(Choice("裁切",Clip.CropLabels,cropChoice,i=>Transform(c=>{cropChoice=i;if(i!=6)c.Aspect(i);})));
                row.Children.Add(Choice("旋转",new[]{"不旋转","90°","180°","270°","自定义"},customAngle?4:edit.Rotation/90,
                    i=>Transform(c=>{customAngle=i==4;if(!customAngle)c.Rotation=90*i;})));
                var x=Btn("水平镜像",()=>Transform(c=>c.Mirror=!c.Mirror));
                var y=Btn("垂直镜像",()=>Transform(c=>c.MirrorVertical=!c.MirrorVertical));
                if(edit.Mirror)x.Background=ColorOf("#6259AE");if(edit.MirrorVertical)y.Background=ColorOf("#6259AE");
                row.Children.Add(x);row.Children.Add(y);pages.Children.Add(row);
                if(customAngle)Parameter(pages,"旋转 °",-180,180,edit.Rotation>180?edit.Rotation-360:edit.Rotation,n=>edit.Rotation=(n+360)%360);
                pages.Children.Add(new TextBlock{Text="拖动框选，双指或滚轮缩放裁切范围",Foreground=ColorOf("#D1D8E9"),HorizontalAlignment=HorizontalAlignment.Center});
            }else if(id==0){
                var sliders=new System.Windows.Controls.Primitives.UniformGrid{Columns=2,Rows=3};
                Parameter(sliders,"亮度",-50,50,edit.Brightness,n=>edit.Brightness=n);
                Parameter(sliders,"曝光",-50,50,edit.Exposure,n=>edit.Exposure=n);
                Parameter(sliders,"对比度",50,150,edit.Contrast,n=>edit.Contrast=n);
                Parameter(sliders,"饱和度",0,200,edit.Saturation,n=>edit.Saturation=n);
                Parameter(sliders,"色温",-100,100,edit.Temperature,n=>edit.Temperature=n);
                Parameter(sliders,"锐化",0,100,edit.Sharpness,n=>edit.Sharpness=n);pages.Children.Add(sliders);
                var resetColor=Btn("还原",ResetTool);resetColor.HorizontalAlignment=HorizontalAlignment.Left;pages.Children.Add(resetColor);
            }else if(id==8){
                var row=new WrapPanel();row.Children.Add(Btn("添加文字",()=>EditTitle(null)));
                var change=Btn("编辑文字",()=>{if(selectedTitle!=null)EditTitle(selectedTitle);});change.IsEnabled=selectedTitle!=null;row.Children.Add(change);
                foreach(var t in titles){var item=t;var b=Btn(t.Text.Length>12?t.Text.Substring(0,12)+"…":t.Text,()=>{selectedTitle=item;Select(8);});if(t==selectedTitle)b.Background=ColorOf("#6259AE");row.Children.Add(b);}
                pages.Children.Add(row);Guide();
            }else if(id==11){
                var row=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Center};
                row.Children.Add(Btn("＋ 添加叠图",OpenOverlayPicker));
                var swapBtn=Btn("",SwapOverlayLayer);
                swapBtn.Content=ToolContent(swapBtn,11,"切换层级",false);
                swapBtn.ToolTip="将当前选中的图片与上一层/下一层互换上下覆盖顺序";
                swapBtn.IsEnabled=overlayLayers.Count>1;
                row.Children.Add(swapBtn);
                var delBtn=Btn("删除当前",DeleteSelectedOverlay);
                delBtn.IsEnabled=overlayLayers.Count>1&&selectedOverlay>=0&&selectedOverlay<overlayLayers.Count;
                row.Children.Add(delBtn);
                pages.Children.Add(row);
                if(PhotoOverlayItem.HasActive(overlayLayers)){
                    var chips=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,4,0,0)};
                    for(int k=0;k<overlayLayers.Count;k++){
                        int idx=k;var item=overlayLayers[k];
                        string label=item.IsBase?"底图":(item.Name.Length>10?item.Name.Substring(0,10)+"…":item.Name);
                        var chip=Btn((k+1)+". "+label,()=>{selectedOverlay=idx;Select(11);});
                        chip.Padding=new Thickness(9,4,9,4);
                        if(k==selectedOverlay)chip.Background=ColorOf("#6259AE");
                        chips.Children.Add(chip);
                    }
                    pages.Children.Add(chips);
                    pages.Children.Add(new TextBlock{Text="点选任意图片：拖动移位，滚轮/双指缩放；点「切换层级」上下互换覆盖",Foreground=ColorOf("#D1D8E9"),HorizontalAlignment=HorizontalAlignment.Center,FontSize=12,Margin=new Thickness(0,4,0,0)});
                }else{
                    pages.Children.Add(new TextBlock{Text="支持叠加多张图片，长图默认顶格完整显示",Foreground=ColorOf("#D1D8E9"),HorizontalAlignment=HorizontalAlignment.Center,FontSize=12,Margin=new Thickness(0,6,0,0)});
                }
            }else if(id==10){
                SizeSlider(pages,3,30,liquifyRadius,n=>liquifyRadius=n,true);
                var pRow=new DockPanel{Margin=new Thickness(4,3,8,3),MinHeight=26};
                var pName=new TextBlock{Width=90,Text="力度  "+liquifyPower,VerticalAlignment=VerticalAlignment.Center};
                var pBar=new Slider{Minimum=10,Maximum=100,Value=liquifyPower,IsSnapToTickEnabled=true,TickFrequency=1,VerticalAlignment=VerticalAlignment.Center};
                pBar.ValueChanged+=(s,e)=>{liquifyPower=(int)pBar.Value;pName.Text="力度  "+liquifyPower;};
                pRow.Children.Add(pName);pRow.Children.Add(pBar);pages.Children.Add(pRow);
                var actionsRow=new WrapPanel();
                var u=Btn("↶",()=>LiquifyStep(false));u.ToolTip="撤销P图";
                var v=Btn("↷",()=>LiquifyStep(true));v.ToolTip="重做P图";
                var cl=Btn("还原",ResetTool);cl.IsEnabled=liquifies.Count>0;
                actionsRow.Children.Add(u);actionsRow.Children.Add(v);actionsRow.Children.Add(cl);
                pages.Children.Add(actionsRow);
            }else{
                bool blur=id==6;var spot=blur?edit.Blur:mosaic;
                var row=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Center};
                foreach(string label in blur?new[]{"圆形","方形"}:new[]{"圆形","方形","长条","自由"}){
                    int shape=label=="圆形"?1:label=="方形"?2:label=="长条"?3:6;
                    var b=Btn(label,()=>{if(!blur){if(pixelKind==shape&&photoModeKind==shape)return;ParkPixel();photoModeKind=pixelKind=shape;photoBrush=shape==6;mosaic.R=photoRangePref/100d;FlashPhotoRange();}else{Remember();blurKind=shape==1?0:4;}Select(id);RefreshPhoto();});b.Padding=new Thickness(6,3,6,3);
                    if((blur?(blurKind==0?1:2):pixelKind)==shape)b.Background=ColorOf("#6259AE");
                    row.Children.Add(b);
                }
                pages.Children.Add(row);
                Parameter(pages,blur?"模糊":"强度",blur?0:1,100,blur?spot.Power:photoPower,n=>{if(blur)edit.Blur.Power=n;else{photoPower=n;if(mosaic.Power>0)mosaic.Power=n;}});
                if(!blur&&photoBrush)SizeSlider(pages,1,25,brushRadius,n=>brushRadius=n,true);
                else SizeSlider(pages,4,100,(int)Math.Round(spot.R*100),n=>{if(blur)edit.Blur.R=n/100d;else{photoRangePref=n;mosaic.R=n/100d;}RefreshPhoto(true);},false);
                var actionsRow=new WrapPanel();var clear=photoClear=Btn("移除",RemovePhotoSpot);clear.IsEnabled=blur||mosaic.Power>0;clear.Padding=new Thickness(8,3,8,3);if(blur)actionsRow.Children.Add(clear);if(!blur){var u=Btn("↶",()=>PixelStep(false));u.ToolTip="撤销马赛克";var v=Btn("↷",()=>PixelStep(true));v.ToolTip="重做马赛克";actionsRow.Children.Add(u);actionsRow.Children.Add(v);}pages.Children.Add(actionsRow);
            }
        }
        async void Load(int i){
            if(pending!=null)pending.Cancel();
            ink=null;at=i;Zoom(1);Slide(0);mosaic=new Spot(.14);storedPixels.Clear();pixelSlot=-1;photoBrush=false;photoModeKind=2;photoPower=50;titles.Clear();selectedTitle=null;Select(-1);Tiles();front.Source=null;edit=null;
            liquifyBase=null;liquifies.Clear();activeLiquify=null;liquifyPast.Clear();liquifyFuture.Clear();overlayLayers.Clear();selectedOverlay=-1;photoOverlays.Children.Clear();front.Visibility=Visibility.Visible;past.Clear();future.Clear();pixelPast.Clear();pixelFuture.Clear();History();blurKind=0;pixelKind=2;cropChoice=0;customAngle=false;
            var c=files[i];
            if(c.W==0){
                locked=true;
                try{files[i]=c=await Task.Run(()=>Engine.Probe(c.FileName,lifetime.Token));}
                catch(Exception ex){MessageBox.Show(dialog,ex.Message);locked=false;dialog.Close();return;}
                finally{locked=false;}
            }
            if(!originals.ContainsKey(i))originals[i]=c;
            edit=new Clip{FileName=c.FileName,W=c.W,H=c.H,Photo=true,Original=3,Length=3,Blur=new Spot(.17)};
            BitmapSource cached;if(cache.TryGetValue(c.FileName,out cached)){liquifyBase=cached;front.Source=cached;RenderOverlays();}else RefreshPhoto();
            foreach(int k in new[]{i-1,i+1})if(k>=0&&k<files.Count)Preload(files[k]);
        }
        async void Preload(Clip c){
            if(cache.ContainsKey(c.FileName))return;
            try{
                await readers.WaitAsync(lifetime.Token);
                try{
                    if(!files.Skip(Math.Max(0,at-1)).Take(at==0?2:3).Contains(c))return;
                    var b=await Task.Run(()=>PreviewSource(c,1440,lifetime.Token));RememberPhoto(c.FileName,b);
                    if(!locked&&shift.X!=0&&scale.ScaleX==1)Slide(shift.X);
                }finally{readers.Release();}
            }catch(Exception){}
        }
        void RememberPhoto(string name,BitmapSource b){
            if(!files.Skip(Math.Max(0,at-1)).Take(at==0?2:3).Any(c=>c.FileName==name))return;
            cache[name]=b;
            foreach(var key in cache.Keys.Where(f=>!files.Skip(Math.Max(0,at-1)).Take(at==0?2:3).Any(c=>c.FileName==f)).ToArray())cache.Remove(key);
        }
        async void RefreshPhoto(bool debounce=false){
            Guide();if(pending!=null)pending.Cancel();
            var ticket=pending=new CancellationTokenSource();var ct=ticket.Token;Clip c=edit.Clone();Spot mask=mosaic;int bk=blurKind,pk=pixelKind;var masks=AllPixels();var warps=tool==-2?null:AllLiquifies();bool clean=!Changed&&(warps==null||warps.Count==0);
            try{
                if(debounce)await Task.Delay(95,ct);
                var baseBmp=await Task.Run(()=>PreviewSource(c,1440,ct,mask,bk,pk,null,masks));
                var image=warps!=null&&warps.Count>0?await Task.Run(()=>LiquifyWarp.Apply(baseBmp,warps),ct):baseBmp;
                if(!ct.IsCancellationRequested){liquifyBase=baseBmp;front.Source=image;if(clean)RememberPhoto(c.FileName,baseBmp);}
            }catch(Exception ex){if(!ct.IsCancellationRequested)count.Text="预览失败  "+ex.Message;}
            finally{if(pending==ticket)pending=null;ticket.Dispose();}
        }
        bool Changed{get{return edit!=null&&(!edit.VideoIntact||mosaic.Power>0||storedPixels.Count>0||titles.Count>0||ink!=null||liquifies.Count>0||PhotoOverlayItem.HasActive(overlayLayers));}}
        MessageBoxResult Ask(){return MessageBox.Show(dialog,"要保存更改吗？","图像编辑",MessageBoxButton.YesNoCancel,MessageBoxImage.Question);}
        async void Save(Action done){
            string output;
            try{string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"QiFormatConverter","PhotoEdits");Directory.CreateDirectory(dir);output=Path.Combine(dir,Guid.NewGuid().ToString("N")+".png");}
            catch(Exception ex){MessageBox.Show(dialog,ex.Message);return;}
            locked=true;((FrameworkElement)dialog.Content).IsEnabled=false;
            try{
                Clip c=edit.Clone();Spot mask=mosaic;int bk=blurKind,pk=pixelKind;var masks=AllPixels();var text=titles.Select(t=>t.Clone()).ToList();
                InkLayer drawing=ink;var warps=new List<LiquifyWarp>(liquifies);var overlaysSnap=overlayLayers.Select(o=>o.Clone()).ToList();
                await CollageWindow.Sta(()=>Engine.Atomic(output,tmp=>{
                    Engine.RenderPhoto(c,mask,tmp,0,lifetime.Token,bk,pk,text,masks);
                    if(warps.Count>0)LiquifyWarp.Bake(tmp,warps);
                    if(PhotoOverlayItem.HasActive(overlaysSnap))PhotoOverlayItem.Bake(tmp,overlaysSnap);
                    if(drawing!=null)drawing.Bake(tmp);
                }),lifetime.Token);
                var saved=await Task.Run(()=>Engine.Probe(output,lifetime.Token));
                saved.OriginalName=Path.GetFileNameWithoutExtension(edit.OriginalName??edit.FileName)+"_编辑.png";outputNames[output]=saved.OriginalName;outputs.Remove(files[at].FileName);files[at]=saved;outputs.Add(output);
            }catch(Exception ex){MessageBox.Show(dialog,ex.Message);Slide(0);return;}
            finally{locked=false;((FrameworkElement)dialog.Content).IsEnabled=true;}
            done();
        }
        void Switch(int i){
            if(locked||edit==null||i==at||i<0||i>=files.Count)return;
            var answer=Changed?Ask():MessageBoxResult.No;
            if(answer==MessageBoxResult.Yes)Save(()=>Animate(i));
            else Animate(answer==MessageBoxResult.No?i:at);
        }
        void Slide(double dx){
            shift.X=dx;int i=at+(dx<0?1:-1);behind.Source=null;
            if(dx==0||i<0||i>=files.Count)return;
            BitmapSource b;behind.Source=cache.TryGetValue(files[i].FileName,out b)?b:((Image)((Border)rail.Children[i]).Child).Source;
            other.X=dx+(dx<0?deck.ActualWidth:-deck.ActualWidth);
        }
        void Animate(int i){
            locked=true;double start=shift.X,end=Math.Sign(at-i)*deck.ActualWidth;var watch=Stopwatch.StartNew();
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(15)};
            timer.Tick+=(s,e)=>{
                double t=Math.Min(1,watch.Elapsed.TotalMilliseconds/180);Slide(end+(start-end)*Math.Pow(1-t,3));
                if(t>=1){timer.Stop();locked=false;if(i!=at)Load(i);else Slide(0);}
            };timer.Start();
        }
        Point Normal(Point p){
            double r=Math.Min(deck.ActualWidth/edit.OutW,deck.ActualHeight/edit.OutH);
            return new Point(Limit(.5+(p.X-deck.ActualWidth/2)/(edit.OutW*r),0,1),Limit(.5+(p.Y-deck.ActualHeight/2)/(edit.OutH*r),0,1));
        }
        bool placing;
        Point SourcePoint(Clip basis,Point p){
            double r=Math.Min(deck.ActualWidth/basis.OutW,deck.ActualHeight/basis.OutH);
            return Unrotate(new Point(.5+(p.X-deck.ActualWidth/2)/(basis.OutW*r),.5+(p.Y-deck.ActualHeight/2)/(basis.OutH*r)),basis);
        }
        void CropAt(Clip basis,Point from,Point to,double factor){
            edit.ScaleCrop(basis,from.X,from.Y,to.X,to.Y,factor);cropChoice=6;RefreshPhoto(true);
        }
        void SizeSpot(double radius){
            if(tool==6)edit.Blur.R=Limit(radius,.04,1);else mosaic.R=Limit(radius,pixelKind==6?.01:.04,1);
            RefreshPhoto(true);
        }
        Border PhotoWord(Caption t,out Rect bounds){
            bounds=Rect.Empty;Rect image=PhotoBounds();if(image.IsEmpty)return null;
            double w=image.Width,h=image.Height,sz=Math.Max(1,Math.Min(w,h)*t.Scale);
            if(t.Vertical)sz=Math.Min(sz,h*.88/(1.2*(1+t.DisplayText.Count(ch=>ch=='\n'))));
            var label=new TextBlock{Text=t.DisplayText,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center,FontSize=sz,
                FontFamily=new FontFamily(Caption.Fonts[t.Face]),FontWeight=t.Bold?FontWeights.Bold:FontWeights.Normal,Foreground=ColorOf("#"+Caption.Colors[t.Color])};
            if(t.Outline)label.Effect=new System.Windows.Media.Effects.DropShadowEffect{ShadowDepth=0,BlurRadius=3,Color=t.Color==5?Colors.White:Colors.Black};
            var box=new Border{Child=label,Padding=new Thickness(sz*.12),MaxWidth=w*.94,MaxHeight=h,
                Background=t.Box?ColorOf(t.Color==5?"#CEFFFFFF":"#AE000000"):Brushes.Transparent};
            box.Measure(new Size(w*.94,h));double bw=box.DesiredSize.Width,bh=box.DesiredSize.Height;
            bounds=new Rect(image.Left+Limit(t.X*w-bw/2,0,Math.Max(0,w-bw)),image.Top+Limit(t.Y*h-bh/2,0,Math.Max(0,h-bh)),bw,bh);
            return box;
        }
        Rect TextBounds(Caption t){Rect bounds;PhotoWord(t,out bounds);return bounds;}
        void DrawPhotoWords(){
            photoWords.Children.Clear();var image=PhotoBounds();if(image.IsEmpty)return;
            photoWords.Clip=new RectangleGeometry(image);
            foreach(var title in titles){Rect bounds;var word=PhotoWord(title,out bounds);if(word==null)continue;
                Canvas.SetLeft(word,bounds.Left);Canvas.SetTop(word,bounds.Top);photoWords.Children.Add(word);
            }
            if(ink!=null){
                var layer=new DrawingGroup();
                using(var dc=layer.Open()){
                    var box=new Rect(0,0,image.Width,image.Height);
                    dc.DrawRectangle(Brushes.Transparent,null,box);
                    ink.Paint(dc,box);
                }
                var overlayInk=new Image{Source=new DrawingImage(layer),Width=image.Width,Height=image.Height,Stretch=Stretch.Fill};
                Canvas.SetLeft(overlayInk,image.X);Canvas.SetTop(overlayInk,image.Y);photoWords.Children.Add(overlayInk);
            }
        }
        void DeleteTitle(){if(selectedTitle==null||!titles.Contains(selectedTitle))return;Remember();titles.Remove(selectedTitle);selectedTitle=null;Select(8);RefreshPhoto();}
        void EditTitle(Caption old){
            var c=old?.Clone()??new Caption{Start=0,End=2,Y=.5};var pane=Form();
            var words=Field(pane,"文字内容",c.Text,true);
            var face=Studio.Choice(pane,"系统字体",new[]{"微软雅黑","宋体","Consolas"},c.Face);
            var color=Studio.Choice(pane,"文字颜色",new[]{"白色","黄色","天蓝","浅绿","粉色","黑色"},c.Color);
            var size=Range(pane,"字号",c.Scale/.00066,35,400);
            var checks=new WrapPanel{Margin=new Thickness(0,10,0,0)};pane.Children.Add(checks);
            var bold=new CheckBox{Content="加粗   ",IsChecked=c.Bold};var box=new CheckBox{Content="底色   ",IsChecked=c.Box};
            var outline=new CheckBox{Content="勾边   ",IsChecked=c.Outline};var vertical=new CheckBox{Content="竖向排列",IsChecked=c.Vertical};
            foreach(var check in new[]{bold,box,outline,vertical})checks.Children.Add(check);
            var w=host.Dialog("文字",pane,()=>{
                c.Text=words.Text.Trim();c.Face=face.SelectedIndex;c.Color=color.SelectedIndex;c.Scale=Math.Min(.264,size.Value*.00066);
                c.Bold=bold.IsChecked==true;c.Box=box.IsChecked==true;c.Outline=outline.IsChecked==true;c.Vertical=vertical.IsChecked==true;c.Validate();
                Remember();int index=old==null?-1:titles.IndexOf(old);if(index>=0)titles[index]=c;else titles.Add(c);selectedTitle=c;Select(8);RefreshPhoto();
            },old==null?null:(Action)(()=>{selectedTitle=old;DeleteTitle();}),"保存");w.Owner=dialog;w.ShowDialog();
        }
        Point spotOffset;
        bool OnRemove(Point p){return removeSpot.Visibility==Visibility.Visible&&new Rect(Canvas.GetLeft(removeSpot),Canvas.GetTop(removeSpot),removeSpot.Width,removeSpot.Height).Contains(p);}
        Rect PhotoBounds(){
            if(edit==null||edit.OutW<=0||edit.OutH<=0||deck.ActualWidth<=0||deck.ActualHeight<=0)return Rect.Empty;
            double fit=Math.Min(deck.ActualWidth/edit.OutW,deck.ActualHeight/edit.OutH),w=edit.OutW*fit,h=edit.OutH*fit;
            return new Rect((deck.ActualWidth-w)/2,(deck.ActualHeight-h)/2,w,h);
        }
        bool HitSpot(int id,Point p){
            var b=PhotoBounds();if(id==7){pixelHit=HitPixel(p);return pixelHit!=-2;}var spot=edit.Blur;if(spot.Power<=0||b.IsEmpty||!b.Contains(p))return false;
            double dx=Math.Abs(p.X-b.Left-b.Width*spot.X),dy=Math.Abs(p.Y-b.Top-b.Height*spot.Y),r=spot.R*Math.Min(b.Width,b.Height);
            int kind=id==6?blurKind:pixelKind;return kind<=1?dx*dx+dy*dy<=(r+5)*(r+5):dx<=r+5&&dy<=r*(kind==3?.4:1)+5;
        }
        Caption HitTitle(Point p){
            if(!PhotoBounds().Contains(p))return null;
            return titles.LastOrDefault(t=>{var r=TextBounds(t);if(r.IsEmpty)return false;r.Inflate(5,5);return r.Contains(p);});
        }
        void PickPhoto(Caption title,int effect){
            if(title!=null&&titles.Contains(title)){selectedTitle=title;Select(8);return;}
            if(effect==6||effect==7){if(effect==7&&pixelHit>=0)ChoosePixel(pixelHit);Select(effect);return;}
            if(tool==8){selectedTitle=null;Select(8);}
            else if(tool==6||tool==7){spotSelected=false;Guide();}
        }
        void Place(Point p){
            Point q=Normal(p);q.X=Limit(q.X+spotOffset.X,0,1);q.Y=Limit(q.Y+spotOffset.Y,0,1);
            if(tool==6){edit.Blur.X=q.X;edit.Blur.Y=q.Y;if(edit.Blur.Power==0)edit.Blur.Power=55;}
            else{mosaic.X=q.X;mosaic.Y=q.Y;if(mosaic.Power==0)mosaic.Power=photoPower;}
            spotSelected=true;if(tool==7&&photoDone!=null){photoDone.IsEnabled=true;if(photoClear!=null)photoClear.IsEnabled=true;}RefreshPhoto(true);
        }
        void Down(Point p){
            placing=spotDragAllowed=tapMoved=gestureRecorded=false;tapTitle=null;tapSpot=-1;titleBase=null;
            if(locked||edit==null||front.Source==null)return;
            origin=p;drag=true;brushGesture=brushStarted=false;
            if(tool==7&&photoBrush){brushGesture=PhotoBounds().Contains(p);return;}
            if(tool==10){liquifyGesture=PhotoBounds().Contains(p);liquifyStarted=false;activeLiquify=null;if(liquifyGesture)ShowLiquifyCursor(p);return;}
            if(tool==11){OverlayDown(p);return;}
            if(tool!=-2){if((tool==6||tool==7)&&HitSpot(tool,p))tapSpot=tool;else{tapTitle=HitTitle(p);if(tapTitle==null)tapSpot=HitSpot(7,p)?7:HitSpot(6,p)?6:-1;}}
            if(tool==8){
                if(tapTitle!=null){selectedTitle=tapTitle;titleBase=selectedTitle.Clone();Guide();}
                return;
            }
            if(tool==6||tool==7){
                if(tool==7&&tapSpot==7&&pixelHit>=0){ChoosePixel(pixelHit);Select(7);drag=true;pixelHit=-1;}
                var spot=tool==6?edit.Blur:mosaic;var q=Normal(p);
                bool creating=spot.Power==0&&tapTitle==null&&tapSpot==-1&&PhotoBounds().Contains(p);
                spotDragAllowed=creating||tapTitle==null&&tapSpot==tool;
                if(tapSpot==tool&&tapTitle==null){spotSelected=true;Guide();}
                placing=spotDragAllowed||spotSelected&&spot.Power>0;
                spotOffset=spot.Power>0?new Point(spot.X-q.X,spot.Y-q.Y):new Point();
            }
        }
        void Move(Point p){
            if(!drag||locked)return;
            if(tool==7&&photoBrush){if(brushStarted||(p-origin).Length*scale.ScaleX>=SystemParameters.MinimumHorizontalDragDistance)PaintBrush(p);return;}
            if(tool==10){if(liquifyStarted||(p-origin).Length*scale.ScaleX>=SystemParameters.MinimumHorizontalDragDistance)PaintLiquify(p,false);else if(liquifyGesture)ShowLiquifyCursor(p);return;}
            if(tool==11){OverlayMove(p);return;}
            if((p-origin).Length>=SystemParameters.MinimumHorizontalDragDistance)tapMoved=true;
            if(tool==-2){
                var box=new Rect(origin,p);rectangle.Visibility=Visibility.Visible;
                Canvas.SetLeft(rectangle,box.Left);Canvas.SetTop(rectangle,box.Top);rectangle.Width=box.Width;rectangle.Height=box.Height;
            }else if(tool==6||tool==7){
                if(!spotDragAllowed||!tapMoved&&!gestureRecorded||tool==7&&mosaic.Power==0)return;
                MarkGesture();Place(p);
            }else if(tool==8&&titleBase!=null&&selectedTitle!=null){
                if(!tapMoved&&!gestureRecorded)return;
                MarkGesture();var a=Normal(origin);var b=Normal(p);selectedTitle.X=Limit(titleBase.X+b.X-a.X,0,1);selectedTitle.Y=Limit(titleBase.Y+b.Y-a.Y,0,1);Guide();RefreshPhoto(true);
            }else if(tool==-1&&scale.ScaleX!=1){
                shift.X=PanLimit(shift.X+(p.X-origin.X)*scale.ScaleX,scale.ScaleX,deck.ActualWidth);
                shift.Y=PanLimit(shift.Y+(p.Y-origin.Y)*scale.ScaleY,scale.ScaleY,deck.ActualHeight);Guide();
            }else if(tool==-1&&files.Count>1){
                double dx=p.X-origin.X;Slide((at==0&&dx>0||at==files.Count-1&&dx<0)?dx*.13:dx);
            }
        }
        Point Unrotate(Point p,Clip basis=null){
            Clip c=basis??edit;
            double x=(p.X-.5)*c.OutW*(c.Mirror?-1:1),y=(p.Y-.5)*c.OutH*(c.MirrorVertical?-1:1);
            double angle=c.Rotation*Math.PI/180,cs=Math.Cos(angle),sn=Math.Sin(angle);
            return new Point(Limit(.5+(x*cs+y*sn)/c.Width,0,1),Limit(.5+(y*cs-x*sn)/c.Height,0,1));
        }
        void Up(Point p){
            if(!drag||locked)return;drag=false;
            if(tool==7&&photoBrush){PaintBrush(p);brushGesture=false;RefreshPhoto();return;}
            if(tool==10){if(liquifyStarted)PaintLiquify(p,true);else{PhotoSizeHint(0,false);liquifyGesture=false;}return;}
            if(tool==11){OverlayUp();return;}
            if((p-origin).Length>=SystemParameters.MinimumHorizontalDragDistance)tapMoved=true;
            if(tool!=-2&&!tapMoved&&!gestureRecorded&&(tapTitle!=null||tapSpot!=-1)){
                if(scale.ScaleX==1)Slide(0);PickPhoto(tapTitle,tapSpot);return;
            }
            if(tool==-2){
                rectangle.Visibility=Visibility.Collapsed;var r=new Rect(Unrotate(Normal(origin)),Unrotate(Normal(p)));
                r.Union(Unrotate(Normal(new Point(origin.X,p.Y))));r.Union(Unrotate(Normal(new Point(p.X,origin.Y))));
                if(r.Width*edit.Width<2||r.Height*edit.Height<2)return;
                Remember();cropChoice=6;
                double w=edit.Right-edit.Left,h=edit.Bottom-edit.Top;
                edit.Right=edit.Left+w*r.Right;edit.Bottom=edit.Top+h*r.Bottom;edit.Left+=w*r.Left;edit.Top+=h*r.Top;
                Select(-2);RefreshPhoto();
            }else if(tool==6||tool==7){
                if(spotDragAllowed&&(gestureRecorded||(tool==6?edit.Blur:mosaic).Power==0&&(!tapMoved||tool==6))){MarkGesture();Place(p);placing=false;Select(tool);RefreshPhoto();}
                else{placing=false;if(!tapMoved)PickPhoto(null,-1);else Guide();}
            }else if(tool==8){if(!tapMoved&&!gestureRecorded)PickPhoto(null,-1);else{Guide();if(gestureRecorded)RefreshPhoto();}
            }else if(tool==-1&&scale.ScaleX==1&&files.Count>1){
                double dx=p.X-origin.X;int i=at-Math.Sign(dx);
                if(Math.Abs(dx)>deck.ActualWidth*.22&&i>=0&&i<files.Count)Switch(i);else Animate(at);
            }
        }
    }

    const string Layout=@"
<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
 xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
 Title='格式转换器' Width='1300' Height='832' MinWidth='980' MinHeight='640'
 Background='#222939' Foreground='#F0F1F7' FontFamily='Microsoft YaHei UI' FontSize='13'
 WindowStartupLocation='CenterScreen' AllowDrop='True' UseLayoutRounding='True' TextOptions.TextFormattingMode='Display'>
 <Window.Resources>
  <Style TargetType='Button'>
   <Setter Property='Background' Value='#465169'/><Setter Property='Foreground' Value='#F2F2F6'/>
   <Setter Property='Padding' Value='11,6'/><Setter Property='Margin' Value='3'/><Setter Property='Cursor' Value='Hand'/>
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
  <Style TargetType='ComboBox'><Setter Property='Height' Value='27'/><Setter Property='Margin' Value='3'/>
   <Setter Property='VerticalContentAlignment' Value='Center'/><Setter Property='Padding' Value='6,2'/></Style>
  <Style TargetType='TextBox'><Setter Property='Background' Value='#222C40'/><Setter Property='Foreground' Value='White'/>
   <Setter Property='BorderBrush' Value='#5B6986'/><Setter Property='Padding' Value='6,4'/><Setter Property='Margin' Value='3'/></Style>
  <Style TargetType='CheckBox'><Setter Property='Foreground' Value='#D3D5DE'/><Setter Property='Margin' Value='6,6'/><Setter Property='VerticalContentAlignment' Value='Center'/></Style>
  <Style x:Key='head' TargetType='TextBlock'><Setter Property='FontSize' Value='14'/><Setter Property='FontWeight' Value='Bold'/><Setter Property='Margin' Value='5,10,4,8'/></Style>
  <Style x:Key='hint' TargetType='TextBlock'><Setter Property='Foreground' Value='#C3CBDE'/><Setter Property='Margin' Value='5,6,4,4'/><Setter Property='TextTrimming' Value='CharacterEllipsis'/></Style>
  <Style TargetType='ListBoxItem'><Setter Property='Padding' Value='4,6'/><Setter Property='Margin' Value='0,2'/><Setter Property='Foreground' Value='#E3E6F1'/>
   <Setter Property='HorizontalContentAlignment' Value='Stretch'/><Setter Property='Template'><Setter.Value>
    <ControlTemplate TargetType='ListBoxItem'><Border x:Name='item' CornerRadius='5' Background='#3D465D' Padding='{TemplateBinding Padding}'><ContentPresenter/></Border>
    <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='item' Property='Background' Value='#505E77'/></Trigger>
    <Trigger Property='IsSelected' Value='True'><Setter TargetName='item' Property='Background' Value='#565787'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
 </Window.Resources>
 <Grid x:Name='shell' Margin='12,0,12,6'>
  <Grid.RowDefinitions><RowDefinition Height='72'/><RowDefinition/><RowDefinition Height='188'/><RowDefinition Height='30'/></Grid.RowDefinitions>
  <DockPanel>
   <Button x:Name='help' FontSize='17' FontWeight='Bold' Background='Transparent' Padding='3' Margin='0,5,9,5'>格式转换器</Button>
   <StackPanel DockPanel.Dock='Right' MinWidth='142'>
    <Button x:Name='export' Foreground='#14182B' Background='#88E1CC' FontWeight='Bold' Padding='33,7' Margin='8,6,0,1'>导出</Button>
    <StackPanel Orientation='Horizontal' Margin='8,1,0,0' VerticalAlignment='Center'>
     <CheckBox x:Name='zip' VerticalAlignment='Center' FontSize='12'>ZIP 压缩</CheckBox>
     <CheckBox x:Name='separate' Margin='10,0,10,0' VerticalAlignment='Center' FontSize='12'>批量导出</CheckBox>
     <TextBlock x:Name='estimate' MaxWidth='130' TextTrimming='CharacterEllipsis' Foreground='#C6D0E6' VerticalAlignment='Center' FontSize='12'/>
    </StackPanel>
   </StackPanel>
   <Button x:Name='save' ToolTip='保存剪辑及原始素材。Ctrl + Shift + S 另存项目文件' DockPanel.Dock='Right' FontWeight='Bold' Background='#6961CE' Padding='14,8' Margin='3,10'>保存剪辑</Button>
   <WrapPanel Orientation='Horizontal' VerticalAlignment='Center'>
    <Button x:Name='open' ToolTip='打开项目文件，右键另存项目文件'>打开项目</Button><Button x:Name='fresh'>新建</Button>
    <Button x:Name='batch' Margin='6,3,3,3'>批量转换</Button><Button x:Name='photoEdit'>图像编辑</Button><Button x:Name='collage'>图片拼接</Button><Button x:Name='idCard' ToolTip='身份证复印件制作 · 自动裁切、四角校正与打印排版'>身份证复印</Button><Button x:Name='docScan' ToolTip='文档扫描 · 一键导出黑白文档'>文档扫描</Button>
    <Button x:Name='records' ToolTip='剪辑记录（近15条）' Background='#4A5274'>☰  剪辑记录</Button>
   </WrapPanel>
  </DockPanel>
  <Grid Grid.Row='1'>
   <Grid.ColumnDefinitions><ColumnDefinition Width='216'/><ColumnDefinition/><ColumnDefinition Width='290'/></Grid.ColumnDefinitions>
   <Border x:Name='leftPanel' CornerRadius='10' Background='#31394C' Padding='10'>
    <DockPanel>
     <TextBlock DockPanel.Dock='Top' x:Name='libTitle' Style='{StaticResource head}'>素材</TextBlock>
     <Button x:Name='import' DockPanel.Dock='Top' Background='#514F88' Foreground='#DAD4FF' Padding='8,10'>＋  导入素材</Button>
     <Button x:Name='removeFile' DockPanel.Dock='Bottom' Margin='3,9,3,3' ToolTip='仅移出转换列表'>移除选中</Button>
     <Button x:Name='append' DockPanel.Dock='Bottom' Margin='3,9,3,3'>添加到时间轴</Button>
     <ListBox x:Name='library' SelectionMode='Extended' Margin='2,8,1,0' Background='Transparent' BorderThickness='0'
       ScrollViewer.HorizontalScrollBarVisibility='Disabled' VirtualizingStackPanel.IsVirtualizing='True' VirtualizingStackPanel.VirtualizationMode='Recycling'/>
    </DockPanel>
   </Border>
   <Border Grid.Column='1' CornerRadius='10' Background='#2D3547' Margin='8,0' Padding='7'>
    <Grid>
     <Grid.RowDefinitions><RowDefinition/><RowDefinition Height='Auto'/></Grid.RowDefinitions>
     <Grid Background='#1B2231' ClipToBounds='True'>
      <Canvas x:Name='stage' Background='Transparent' ClipToBounds='True'>
       <Canvas x:Name='media' IsHitTestVisible='False'>
        <MediaElement x:Name='player' Stretch='Fill' ScrubbingEnabled='True' LoadedBehavior='Manual' UnloadedBehavior='Close'/>
        <Image x:Name='still' Stretch='Uniform'/>
       </Canvas>
       <Rectangle x:Name='transitionOverlay' IsHitTestVisible='False' Opacity='0'/>
       <Canvas x:Name='composite' ClipToBounds='True'/>
       <Canvas x:Name='guides' IsHitTestVisible='False'/>
      </Canvas>
      <Grid x:Name='filePane' Visibility='Collapsed' Margin='12'>
       <Grid.RowDefinitions><RowDefinition/><RowDefinition Height='Auto'/></Grid.RowDefinitions>
       <Image x:Name='filePage' Stretch='Uniform'/>
       <TextBlock x:Name='fileKind' FontSize='35' HorizontalAlignment='Center' VerticalAlignment='Center' Foreground='#B7C1FC'/>
       <TextBlock x:Name='fileInfo' Grid.Row='1' Margin='4,12,4,2' HorizontalAlignment='Center' TextWrapping='Wrap' TextAlignment='Center'/>
      </Grid>
      <StackPanel x:Name='empty' VerticalAlignment='Center' HorizontalAlignment='Center' Background='Transparent' Cursor='Hand' ToolTip='点击添加文件'>
       <TextBlock Text='＋' FontSize='48' HorizontalAlignment='Center' Foreground='#B3ACFF'/>
       <TextBlock FontSize='16' Margin='0,10' HorizontalAlignment='Center'>点击导入或拖入文件</TextBlock>
       <TextBlock Foreground='#ADBBD4' HorizontalAlignment='Center'>图片、视频、音频、PDF 与文档   ·   Ctrl + I</TextBlock>
      </StackPanel>
     </Grid>
     <DockPanel x:Name='playbar' Grid.Row='1' LastChildFill='True' Margin='4,6,4,0'>
      <Button x:Name='zoomReset' Visibility='Collapsed' DockPanel.Dock='Right'>还原视图</Button>
      <Button x:Name='expand' DockPanel.Dock='Right' ToolTip='切换大预览  F11'>大预览</Button>
      <Button x:Name='prev' ToolTip='上一帧  ←'>Ⅰ◀</Button>
      <Button x:Name='play' Background='#BDB6FF' Foreground='#1B1931' FontWeight='Bold' Width='56' ToolTip='播放 / 暂停  空格'>播放</Button>
      <Button x:Name='next' ToolTip='下一帧  →'>▶Ⅰ</Button>
      <TextBlock x:Name='clock' FontSize='13' FontFamily='Consolas' VerticalAlignment='Center' HorizontalAlignment='Center'>00:00.00 / 00:00.00</TextBlock>
     </DockPanel>
    </Grid>
   </Border>
   <Border Grid.Column='2' x:Name='rightPanel' CornerRadius='10' Background='#31394C' Padding='9,3'>
    <DockPanel>
     <StackPanel DockPanel.Dock='Top' Margin='2,3,2,3'>
      <TextBlock Style='{StaticResource head}'>输出格式</TextBlock>
      <ComboBox x:Name='format' Height='35' FontWeight='DemiBold' MaxDropDownHeight='450'/>
      <Separator Margin='3,9,3,0' Background='#505A70'/>
     </StackPanel>
     <ScrollViewer x:Name='inspectorScroll' VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled'>
      <StackPanel>
       <StackPanel x:Name='filesOptions' Visibility='Collapsed'>
        <TextBlock x:Name='filesNote' TextWrapping='Wrap' Foreground='#D7DFF1' Margin='6,12,6,6' LineHeight='20'/>
        <StackPanel x:Name='dpiRow'>
         <TextBlock Style='{StaticResource head}'>页面分辨率</TextBlock>
         <ComboBox x:Name='dpi'/>
        </StackPanel>
        <StackPanel x:Name='stillRow'>
         <TextBlock Style='{StaticResource head}'>按文件大小自适应</TextBlock>
         <ComboBox x:Name='stillTier' Height='33'/>
         <StackPanel x:Name='limitRow' Visibility='Collapsed'>
          <TextBlock x:Name='limitTitle' Style='{StaticResource hint}'>每个文件大小上限（M）</TextBlock>
          <TextBox x:Name='targetMb' ToolTip='例如 0.5 或 2，单位为 MB'/>
         </StackPanel>
         <TextBlock x:Name='stillHint' Margin='6,8,6,5' TextWrapping='Wrap' Foreground='#98EBD9'/>
        </StackPanel>
        <StackPanel x:Name='manualPicture' Visibility='Collapsed'>
         <TextBlock Style='{StaticResource head}'>分辨率</TextBlock>
         <ComboBox x:Name='imageEdge'/>
         <TextBox x:Name='customEdge' Visibility='Collapsed' ToolTip='最长边像素，保持宽高比，不放大'/>
         <StackPanel x:Name='stillQuality'>
          <TextBlock x:Name='imageQText' Style='{StaticResource hint}'>图片质量</TextBlock>
          <Slider x:Name='imageQuality' Minimum='10' Maximum='100' Value='95' TickFrequency='1' IsSnapToTickEnabled='True' Margin='6,5,6,5'/>
         </StackPanel>
        </StackPanel>
        <TextBlock x:Name='fileDetails' TextWrapping='Wrap' Margin='6,12,6,4' Foreground='#BFCBE0' LineHeight='20'/>
       </StackPanel>
       <StackPanel x:Name='editing'>
      <TextBlock x:Name='clipTitle' Style='{StaticResource head}' TextTrimming='CharacterEllipsis'>当前片段</TextBlock>
      <TextBlock x:Name='meta' Foreground='#ACADC0' Margin='5,0,2,6' TextTrimming='CharacterEllipsis'/>
      <DockPanel><TextBlock Style='{StaticResource hint}'>变速</TextBlock><CheckBox x:Name='all' DockPanel.Dock='Right'>全片</CheckBox><ComboBox x:Name='rate'/></DockPanel>
      <DockPanel x:Name='audioRow'><TextBlock x:Name='volText' Style='{StaticResource hint}' Width='94'>音量 100%</TextBlock>
       <Slider x:Name='volume' Minimum='0' Maximum='200' TickFrequency='5' IsSnapToTickEnabled='True' VerticalAlignment='Center'/></DockPanel>
      <UniformGrid Columns='2'><Button x:Name='reverse'>倒放</Button><Button x:Name='uncrop'>画面还原</Button></UniformGrid>
      <DockPanel LastChildFill='True'><Button x:Name='confirmGeometry' DockPanel.Dock='Right' ToolTip='完成画面调整' Width='34' Padding='2,4'>✓</Button><UniformGrid Columns='2'><Button x:Name='crop'>裁切</Button><Button x:Name='rotate'>旋转</Button></UniformGrid></DockPanel>
      <WrapPanel Margin='2,2,0,4'><CheckBox x:Name='mirror' Margin='2,2,5,2' FontSize='12'>水平镜像</CheckBox><CheckBox x:Name='mirrorVertical' Margin='2,2,5,2' FontSize='12'>垂直镜像</CheckBox><CheckBox x:Name='allGeometry' Margin='2,2,0,2' FontSize='12'>应用到全片</CheckBox></WrapPanel>
      <DockPanel x:Name='photoDurationRow' Visibility='Collapsed'><Button DockPanel.Dock='Right' x:Name='photoDuration' Padding='10,6'>时长</Button><TextBox x:Name='photoLength' ToolTip='图片时长（秒）'/></DockPanel>
      <Separator Margin='5,8,5,0' Background='#505A70'/>
      <UniformGrid Columns='2'><Button x:Name='focusBlur' Padding='2,5'>模糊</Button><Button x:Name='focusPixel' Padding='2,5'>马赛克</Button></UniformGrid>
      <StackPanel x:Name='spotPanel' Visibility='Collapsed'>
       <Button x:Name='clearSpot' Padding='2,5'>移除当前</Button>
       <StackPanel x:Name='pixelOptions'>
        <UniformGrid Columns='4'><Button x:Name='shape1' Padding='0,3'>○ 圆形</Button><Button x:Name='shape2' Padding='0,3'>□ 方形</Button><Button x:Name='shape3' Padding='0,3'>▭ 长条</Button><Button x:Name='shape6' Padding='0,3'>自由</Button></UniformGrid>
       <DockPanel><TextBlock x:Name='spotText' Width='70' Style='{StaticResource hint}'>强度</TextBlock><Slider x:Name='power' Minimum='1' Maximum='100' TickFrequency='1' IsSnapToTickEnabled='True'/></DockPanel>
        <DockPanel x:Name='brushRow' Visibility='Collapsed'><Ellipse Width='7' Height='7' Fill='White' Margin='5' VerticalAlignment='Center'/><Ellipse DockPanel.Dock='Right' Width='17' Height='17' Fill='White' Margin='5' VerticalAlignment='Center'/><Slider x:Name='brushSize' Minimum='1' Maximum='25' Value='5' TickFrequency='1' IsSnapToTickEnabled='True' ToolTip='画笔大小'/></DockPanel>
        <DockPanel x:Name='rangeRow' Visibility='Collapsed'><Ellipse Width='7' Height='7' Fill='White' Margin='5' VerticalAlignment='Center'/><Ellipse DockPanel.Dock='Right' Width='17' Height='17' Fill='White' Margin='5' VerticalAlignment='Center'/><Slider x:Name='maskRange' Minimum='4' Maximum='100' Value='14' TickFrequency='1' IsSnapToTickEnabled='True' ToolTip='范围大小'/></DockPanel>
        <UniformGrid x:Name='maskHistoryRow' Columns='2'><Button x:Name='maskUndo' ToolTip='撤销马赛克'>↶</Button><Button x:Name='maskRedo' ToolTip='重做马赛克'>↷</Button></UniformGrid>
        <Button x:Name='regionTime' Padding='3,4'>设置时间</Button>
       </StackPanel>
       <DockPanel><Button x:Name='spotDone' DockPanel.Dock='Right' Padding='6,3'>完成 ✓</Button><Button x:Name='spotCancel' DockPanel.Dock='Right' Padding='6,3'>×</Button><CheckBox x:Name='allSpots' FontSize='12'>特效应用到全片</CheckBox></DockPanel>
      </StackPanel>
      <TextBlock Style='{StaticResource head}'>调色（当前片段）</TextBlock>
      <DockPanel><TextBlock x:Name='exposureText' Style='{StaticResource hint}' Width='94' Margin='5,5,4,3'>曝光 0</TextBlock><Slider x:Name='exposure' Minimum='-50' Maximum='50' TickFrequency='1' IsSnapToTickEnabled='True' VerticalAlignment='Center'/></DockPanel>
      <DockPanel><TextBlock x:Name='brightText' Style='{StaticResource hint}' Width='94' Margin='5,5,4,3'>亮度 0</TextBlock><Slider x:Name='bright' Minimum='-50' Maximum='50' TickFrequency='1' IsSnapToTickEnabled='True' VerticalAlignment='Center'/></DockPanel>
      <DockPanel><TextBlock x:Name='contrastText' Style='{StaticResource hint}' Width='94' Margin='5,5,4,3'>对比度 100</TextBlock><Slider x:Name='contrast' Minimum='50' Maximum='150' TickFrequency='1' IsSnapToTickEnabled='True' VerticalAlignment='Center'/></DockPanel>
      <DockPanel><TextBlock x:Name='satText' Style='{StaticResource hint}' Width='94' Margin='5,5,4,3'>饱和度 100</TextBlock><Slider x:Name='sat' Minimum='0' Maximum='200' TickFrequency='1' IsSnapToTickEnabled='True' VerticalAlignment='Center'/></DockPanel>
      <DockPanel><TextBlock x:Name='tempText' Style='{StaticResource hint}' Width='94' Margin='5,5,4,3'>色温 0</TextBlock><Slider x:Name='temp' Minimum='-100' Maximum='100' TickFrequency='1' IsSnapToTickEnabled='True' VerticalAlignment='Center'/></DockPanel>
      <DockPanel><TextBlock x:Name='sharpText' Style='{StaticResource hint}' Width='94' Margin='5,5,4,3'>锐化 0</TextBlock><Slider x:Name='sharp' Minimum='0' Maximum='100' TickFrequency='1' IsSnapToTickEnabled='True' VerticalAlignment='Center'/></DockPanel>
      <DockPanel LastChildFill='True'><Button x:Name='confirmColor' DockPanel.Dock='Right' ToolTip='完成调色' Width='34' Padding='2,4'>✓</Button><Button x:Name='resetColor' DockPanel.Dock='Left' Padding='6,4'>还原</Button><CheckBox x:Name='allColor' VerticalAlignment='Center' FontSize='12'>应用到全片</CheckBox></DockPanel>
      <UniformGrid x:Name='layersRow' Columns='3'><Button x:Name='captions' Padding='3,6'>字幕</Button><Button x:Name='pip' Padding='3,6'>重叠</Button><Button x:Name='poster' Padding='3,6'>封面</Button></UniformGrid>
      <Separator Margin='5,8,5,0' Background='#505A70'/>
      <StackPanel x:Name='musicRows'><TextBlock Style='{StaticResource head}'>背景音乐</TextBlock>
      <DockPanel><Button x:Name='noMusic' DockPanel.Dock='Right' Padding='10,5'>移除</Button><Button x:Name='music' Padding='6,5'><TextBlock x:Name='musicTitle' MaxWidth='125' TextTrimming='CharacterEllipsis'>选择/导入音乐</TextBlock></Button></DockPanel>
      <DockPanel><TextBlock x:Name='gainText' Width='90' Style='{StaticResource hint}'>音量 35%</TextBlock>
       <Slider x:Name='gain' Maximum='100' VerticalAlignment='Center' TickFrequency='1' IsSnapToTickEnabled='True'/></DockPanel>
      </StackPanel></StackPanel>
      <StackPanel x:Name='parameters'>
      <Button x:Name='plan' Padding='6,6' Margin='3,5,3,10' FontWeight='Bold'>按文件大小自适应</Button>
      <UniformGrid Columns='2'><ComboBox x:Name='size' ToolTip='分辨率（按首段比例设置短边）'/><ComboBox x:Name='fps'/></UniformGrid>
      <TextBox x:Name='customSize' Visibility='Collapsed' ToolTip='短边像素 16–8192'/><TextBox x:Name='customFps' Visibility='Collapsed' ToolTip='1–120 FPS'/>
      <ComboBox x:Name='quality'/>
      <StackPanel x:Name='ratePanel'><DockPanel><TextBlock Style='{StaticResource hint}'>码率</TextBlock><ComboBox x:Name='rateMode' ToolTip='视频码率'/></DockPanel><TextBox x:Name='mbps' ToolTip='Mbps' Visibility='Collapsed'/></StackPanel>
      <StackPanel x:Name='loops'><DockPanel><TextBlock Style='{StaticResource hint}'>内容重复</TextBlock><ComboBox x:Name='times' IsEditable='True'/></DockPanel>
       <CheckBox x:Name='forever' IsChecked='True' Visibility='Collapsed'>循环播放</CheckBox></StackPanel></StackPanel>
     </StackPanel>
    </ScrollViewer></DockPanel>
   </Border>
  </Grid>
  <Border x:Name='timelineArea' Grid.Row='2' Margin='0,8,0,0' Background='#31394C' CornerRadius='10' Padding='9,5'>
   <Grid>
    <Grid.RowDefinitions><RowDefinition Height='42'/><RowDefinition/></Grid.RowDefinitions>
    <DockPanel>
     <Slider x:Name='zoom' DockPanel.Dock='Right' Minimum='1' Maximum='128' Width='105' Margin='10,0' VerticalAlignment='Center' ToolTip='时间轴缩放'/>
     <TextBlock DockPanel.Dock='Right' Style='{StaticResource hint}'>缩放</TextBlock>
     <Button x:Name='add' DockPanel.Dock='Right' ToolTip='添加素材' Padding='13,3' FontSize='19' Background='#443E76'>＋</Button>
     <ScrollViewer x:Name='videoTools' HorizontalScrollBarVisibility='Hidden' VerticalScrollBarVisibility='Disabled'><StackPanel Orientation='Horizontal'>
      <Button x:Name='split' Foreground='#DDD9FF' Background='#45406B' FontWeight='Bold' ToolTip='在光标处切分  S'>分割</Button>
      <Button x:Name='undo' ToolTip='Ctrl + Z'>撤销</Button><Button x:Name='redo' ToolTip='Ctrl + Y'>重做</Button><Button x:Name='delete' ToolTip='Delete'>删除</Button>
      <Button x:Name='detach'>音视频分离</Button>
      <Button x:Name='recordVoice' ToolTip='录音配音：点击开始/停止，长按录音松手停止'>
       <StackPanel Orientation='Horizontal' VerticalAlignment='Center'>
        <Canvas Width='14' Height='14' Margin='0,0,5,0' VerticalAlignment='Center'>
         <Path x:Name='recordIconPath' Stroke='#ECECF6' StrokeThickness='1.5' StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round' Data='M7,1.2 A2.3,2.3 0 0 1 9.3,3.5 L9.3,6.8 A2.3,2.3 0 0 1 4.7,6.8 L4.7,3.5 A2.3,2.3 0 0 1 7,1.2 Z M3.2,6.6 A3.8,3.8 0 0 0 10.8,6.6 M7,10.4 L7,12.8 M4.8,12.8 L9.2,12.8'/>
        </Canvas>
        <TextBlock x:Name='recordLabel' Text='录音' VerticalAlignment='Center'/>
       </StackPanel>
      </Button>
      <Button x:Name='copy' ToolTip='Ctrl + D'>复制</Button>
      <Button x:Name='frame' ToolTip='保存原分辨率 PNG'>存帧</Button>
     </StackPanel></ScrollViewer>
    </DockPanel>
    <ScrollViewer x:Name='scroll' Grid.Row='1' HorizontalScrollBarVisibility='Auto' VerticalScrollBarVisibility='Auto' Margin='4,1,4,0'>
     <Canvas x:Name='track' Height='78' Background='#222B3D' ClipToBounds='True' Cursor='Hand'/>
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
    double VideoTotal {get{return starts[starts.Length-1];}}
    double Total {get{return project.Tracks.Count==0?VideoTotal:Math.Max(VideoTotal,project.Tracks.Max(t=>t.At+t.Length/t.Rate));}}
    bool InTail {get{return Active!=null&&current==project.Clips.Count-1&&position>=Active.Duration&&Total>VideoTotal;}}
    double Global {get{return current<0?0:starts[current]+position;}}
    bool Native {get{return Active!=null&&!Active.Photo&&!Active.Gif&&!Active.Reverse&&!failed.Contains(Active.FileName);}}
    // Render only our own view tree. The demo never reads the screen or a user project.
    void DemoPhotos(string output){
        string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Demo");
        Directory.CreateDirectory(output);
        win.WindowState=WindowState.Normal;win.Width=1360;win.Height=920;
        var ui=(FrameworkElement)win.Content;var size=new Size(1340,880);
        Action measure=()=>{ui.Measure(size);ui.Arrange(new Rect(size));ui.UpdateLayout();};
        measure();
        for(int i=0;i<3;i++){
            var data=new Project();
            foreach(string file in new[]{"china.jpg","flower.jpg"}){
                string path=Path.Combine(root,file);
                var photo=ReadPhoto(File.ReadAllBytes(path));
                data.Clips.Add(new Clip{FileName=path,W=photo.PixelWidth,H=photo.PixelHeight,Photo=true,Length=6,Original=6});
            }
            var clip=data.Clips[0];
            if(i==1){data.Regions.Add(new RegionCue{Kind=4,Start=0,End=6,Lower=0,Upper=12,Area=new Spot(.31){X=.29,Y=.48,Power=78}});}
            if(i==2){
                data.Regions.Add(new RegionCue{Owner=clip.ClipId,Lower=0,Upper=6,Start=1,End=3,Kind=2,Area=new Spot(.15){X=.30,Y=.46,Power=65}});
                data.Titles.Add(new Caption{Start=.25,End=5.25,Text="午后的光影",Outline=true});
            }
            Reset(data,null);StopFrames();seekTimer.Stop();position=1.5;
            if(i==0){cropping=true;clip.Left=clip.Top=.08;clip.Right=clip.Bottom=.92;}
            if(i==1){zone=data.Regions[0];spotMode=1;}
            if(i==2){zone=data.Regions[0];spotMode=2;}
            var scene=data.Clone();scene.Titles.Clear();
            still.Source=ReadPhoto(i==0?File.ReadAllBytes(clip.FileName):Engine.Cover(scene,position,null,CancellationToken.None));
            still.Visibility=Visibility.Visible;media.Visibility=Visibility.Visible;
            T("status").Text=new[]{"裁切","焦点模糊","定时马赛克与字幕"}[i];
            Inspector();measure();Draw();LayoutImage();measure();scroll.ScrollToTop();measure();
            var bitmap=new RenderTargetBitmap(1340,880,96,96,PixelFormats.Pbgra32);
            bitmap.Render(ui);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
            using(var file=new FileStream(Path.Combine(output,"Windows-"+(i+1)+".png"),FileMode.CreateNew,FileAccess.Write))png.Save(file);
        }
        dirty=false;StopFrames();player.Close();bg.Close();
    }
    [STAThread] public static int Main(string[] args){
        try{
            var app=new Application();var ui=new Studio();
            if(args.Length==1&&args[0]=="--demo-shots"){
                ui.DemoPhotos(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Demo","Screens"));return 0;
            }
            if(args.Contains("--check")){
                ui.win.ApplyTemplate();ui.win.Measure(new Size(1280,800));ui.win.Arrange(new Rect(0,0,1280,800));
                ui.C("format").SelectedIndex=1;ui.C("format").SelectedIndex=0;
                new Gallery(ui,new List<Clip>()).CheckLayout();
                if(!ui.Get<StackPanel>("empty").IsHitTestVisible||ui.Get<Border>("timelineArea").Visibility!=Visibility.Collapsed)throw new IOException("空白页异常");
                ui.kind="pdf";ui.documents=new[]{"sample.pdf"};ui.ChooseOutput("png");ui.Options();
                if(!ui.keys.Contains("txt")||!ui.keys.Contains("docx")||ui.Get<StackPanel>("dpiRow").Visibility!=Visibility.Visible)throw new IOException("PDF 格式面板异常");
                ui.Reset(new Project(),null);
                if(HitPadding(2,100)!=12||HitPadding(2,4)!=2||HitPadding(32,100)!=0||BandSide(1,4)!=0||BandSide(1,40)!=-1||BandSide(39,40)!=1)throw new IOException("时间条触摸测试失败");
                var imgs=new List<CollagePlan.Item>{new CollagePlan.Item{W=100,H=200},new CollagePlan.Item{W=200,H=100},new CollagePlan.Item{W=100,H=100}};
                for(int m=0;m<5;m++){var layout=CollagePlan.Build(imgs,m,2,5,5,1);if(layout.Boxes.Count!=3||layout.Width<=0||layout.Height<=0||layout.Pixels(2,1000000,16384).Aggregate(1L,(a,b)=>a*b)>1000000)throw new IOException("图片拼接布局自检失败");}
                CardRaster.Check();LiquifyWarp.Check();new CardWindow(ui.win,ui.archive).CheckLayout();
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
        Choices("format","MP4  视频|GIF  动图|原格式");
        Choices("imageEdge","原始尺寸|长边不超过 640 px|长边不超过 1280 px|长边不超过 1920 px|长边不超过 2560 px|长边不超过 3840 px|自定义长边");
        C("imageEdge").SelectionChanged+=(s,e)=>Options();
        C("size").DropDownOpened+=(s,e)=>{int n=ModeId(true);SizeMenu(true,n,n==7);};
        S("imageQuality").ValueChanged+=(s,e)=>Options();
        Get<TextBox>("customEdge").TextChanged+=(s,e)=>Options();
        Bind("removeFile",RemoveFiles);
        Choices("stillTier","精简|一般|清晰|极致|自定义|保留原始尺寸",5);
        Choices("dpi","96 DPI  ·  轻量|144 DPI  ·  标准|200 DPI  ·  清晰|300 DPI  ·  精细",1);
        C("stillTier").SelectionChanged+=(s,e)=>Options();
        Get<TextBox>("targetMb").TextChanged+=(s,e)=>Options();
        Get<StackPanel>("empty").MouseLeftButtonUp+=(s,e)=>{e.Handled=true;Guard(Import);};
        Bind("records",Records);
        var projectMenu=new ContextMenu();var saveAs=new MenuItem{Header="项目另存为…   Ctrl + Shift + S"};
        saveAs.Click+=(s,e)=>Guard(()=>SaveAs());projectMenu.Items.Add(saveAs);B("open").ContextMenu=projectMenu;
        items.SelectionChanged+=(s,e)=>{
            if(kind!="media")ShowDocument();
            else if(!updating&&!Editing&&job==null&&items.SelectedIndex>=0&&items.SelectedIndex<library.Count){
                int i=project.Clips.FindIndex(c=>Same(c.FileName,library[items.SelectedIndex].FileName));
                if(i>=0&&current!=i)Refresh(i,0);
            }
        };
        DarkWindowHelper.Attach(win);
        win.Loaded+=(s,e)=>Task.Run(()=>{try{archive.List();}catch(Exception){}});
        win.Closed+=(s,e)=>{estimating?.Cancel();showing?.Cancel();DropLeases();};
        Choices("quality","H.264  ·  高画质|H.264  ·  精细|H.264  ·  快速|H.265  ·  高压缩|H.264  ·  硬件优先|AV1  ·  高压缩，编码较慢");
        Choices("size",SizeChoices+"|自定义");
        Choices("fps","12 FPS|24 FPS|30 FPS|60 FPS|90 FPS|120 FPS|自定义",2);
        Choices("rateMode","自动|自定义");
        Choices("times","1|2");C("times").Text="1";C("times").ToolTip="输入自定义次数 1–100";
        C("rate").ItemsSource=Rates.Select(x=>Short(x)+" ×").ToArray();
        C("format").SelectionChanged+=(s,e)=>{
            if(switching)return;
            if(!updating){
                if(Active!=null){if(Editing)mediaEdited=true;else{Pause();EndSpot();cropping=false;selectedTitleCue=null;}}

                formatTouched=true;Get<ScrollViewer>("inspectorScroll").ScrollToTop();
                switching=true;
                C("stillTier").SelectedIndex=kind=="pdf"&&Output=="pdf"?1:5;
                Get<TextBox>("targetMb").Clear();Get<TextBox>("customEdge").Clear();SizeMenu(false,0);S("imageQuality").Value=95;switching=false;
            }
            ChangeMode();Options();
            bool gif=Output=="gif";
            C("quality").Visibility=gif?Visibility.Collapsed:Visibility.Visible;Check("forever").Visibility=gif?Visibility.Visible:Visibility.Collapsed;
            if(!updating&&project.Target>0&&Active!=null&&Editing&&gif!=project.AsGif){
                updating=true;try{project.AsGif=gif;int tier=project.AdaptiveTier>0?project.AdaptiveTier-1:4;project.Plan(tier<4?project.Suggest(tier):project.Target,tier);SetAdaptiveOptions();}finally{updating=false;}
            }};
        C("quality").SelectionChanged+=(s,e)=>{
            if(updating||Active==null||project.AdaptiveTier<=0||project.Target<=0||Output!="mp4"||C("quality").SelectedIndex<0)return;
            updating=true;
            try{int tier=project.AdaptiveTier-1;project.Quality=C("quality").SelectedIndex;project.Plan(project.Suggest(tier),tier);SetAdaptiveOptions();}
            finally{updating=false;}
        };
        C("rate").SelectionChanged+=(s,e)=>{if(!updating&&Active!=null&&C("rate").SelectedIndex>=0){
            double next=Rates[C("rate").SelectedIndex],at=position*Active.Rate/next;Remember();
            if(Check("all").IsChecked==true)foreach(var c in project.Clips)c.Rate=next;else Active.Rate=next;
            Refresh(current,at);
        }};
        foreach(var parameter in new[]{new[]{"size","分辨率"},new[]{"fps","帧率"},new[]{"rateMode","码率"}}){
            string name=parameter[0],label=parameter[1];var box=C(name);
            Func<bool> active=()=>!updating&&project.Target>0&&Equals(box.SelectedItem,"自适应");
            Action<string> propose=selected=>{
                if(!active()||selected=="自适应")return;
                var form=Form();form.Children.Add(new TextBlock{Text="调整"+label+"将改变自适应参数，是否继续？",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,6)});
                if(Dialog("调整"+label,form,()=>{},null,"应用").ShowDialog()!=true)return;
                updating=true;
                try{
                    if(project.AdaptiveTier!=0)project.Target=0;
                    project.AdjustedCap=project.Target>0;
                    project.OriginalTier=false;project.AdaptiveTier=0;
                    SetManualOptions();box.SelectedItem=selected;
                    if(name=="size"&&selected=="自定义")Get<TextBox>("customSize").Text="";
                    if(name=="fps"&&selected=="自定义")Get<TextBox>("customFps").Text="";
                    if(name=="rateMode"&&selected=="自定义")Get<TextBox>("mbps").Text="";
                }finally{updating=false;}
                dirty=true;UpdateEstimate();
            };
            Action open=()=>{
                var menu=new ContextMenu{PlacementTarget=box,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom,MinWidth=box.ActualWidth};
                foreach(var option in box.Items.Cast<object>()){
                    string value=option.ToString();
                    var item=new MenuItem{Header=value,IsCheckable=true,IsChecked=value=="自适应"};
                    item.Click+=(sender,args)=>{menu.IsOpen=false;if(value!="自适应")box.Dispatcher.BeginInvoke(new Action(()=>propose(value)));};
                    menu.Items.Add(item);
                }
                menu.IsOpen=true;
            };
            box.PreviewMouseLeftButtonDown+=(sender,args)=>{if(active()){args.Handled=true;open();}};
            box.PreviewKeyDown+=(sender,args)=>{
                if(active()&&(args.Key==Key.Up||args.Key==Key.Down||args.Key==Key.Left||args.Key==Key.Right||args.Key==Key.Enter||args.Key==Key.Space||args.Key==Key.F4||args.Key==Key.System||args.Key==Key.Home||args.Key==Key.End||args.Key==Key.PageUp||args.Key==Key.PageDown)){
                    args.Handled=true;open();
                }
            };
            box.PreviewMouseWheel+=(sender,args)=>{if(active())args.Handled=true;};
            box.PreviewTextInput+=(sender,args)=>{if(active())args.Handled=true;};
            // Also intercept automation or touch that opens the standard ComboBox popup.
            box.DropDownOpened+=(sender,args)=>{if(active()){box.IsDropDownOpen=false;box.Dispatcher.BeginInvoke(open);}};
        }
        foreach(string n in new[]{"size","fps","quality","format","times","rateMode"})C(n).SelectionChanged+=(s,e)=>{if(!updating&&Editing)dirty=true;};
        Bind("plan",PickPlan);
        foreach(string n in new[]{"size","fps","quality","format","times","rateMode"})C(n).SelectionChanged+=(s,e)=>UpdateEstimate();
        foreach(string n in new[]{"mbps","customFps","customSize"})Get<TextBox>(n).TextChanged+=(s,e)=>{if(!updating){dirty=true;UpdateEstimate();}};
        Check("separate").Click+=(s,e)=>UpdateEstimate();
        C("times").AddHandler(TextBox.TextChangedEvent,new TextChangedEventHandler((s,e)=>UpdateEstimate()));
        Check("forever").Click+=(s,e)=>dirty=true;
        Bind("help",()=>MessageBox.Show(win,"拖入素材或按 Ctrl + I 导入。图像编辑中，重置清除当前工具或本次修改，还原回到本次打开的原图，已保存副本保留。滚轮或双指可以放大查看，按住 Ctrl 滚动缩略条可调整间隔。拖动画面或按方向键切图，保存为独立 PNG。剪辑记录的功能设置可调整保留天数及自动跳转。双击素材可再次添加。选中时间轴后拖动定位，长按拖动或按住 Shift 拖动排序。\n\n空格播放，方向键逐帧，S 分割，Delete 删除，Ctrl + D 复制，Ctrl + Z / Y 撤销和重做。F11 切换大预览。\n\n时间轴可用双指或 Ctrl + 滚轮缩放。点 ＋ 添加封面、字幕或画中画。字幕和重叠按成片时间定位，可用鼠标拖动、滚轮调大小。音量为 0 时关闭该片段原声。\n\n裁切时拖四边或四角，拖中央移动，滚轮缩放。视频片段通过分割与删除调整范围；图片可单独设置时长。\n\n保存剪辑会保留原始素材。按 Ctrl + Shift + S 另存的项目文件只保存参数和本地路径。混剪按第一段确定画布。GIF 仅改循环时保留原始尺寸和自动帧率。\n\n批量转换可单独选择要转换的文件。","使用说明"));
        Bind("fresh",()=>{if(Confirm()){Reset(new Project(),null);}});
        Bind("open",Open);Bind("save",()=>Save());Bind("import",Import);Bind("add",AddMenu);
        Bind("append",AppendSelected);Bind("batch",Batch);
        Bind("photoEdit",()=>{
            if(job!=null)return;
            Pause();new Gallery(this,library.Where(c=>c.Photo).ToList()).Show();
        });
        Bind("idCard",()=>{if(job!=null)return;Pause();var tool=new CardWindow(win,archive);tool.Show(win);if(tool.Generated!=null)Accept(tool.Generated);});
        Bind("docScan",()=>{
            if(job!=null)return;Pause();
            var mainPhotos=new List<Clip>();
            var editedMap=project.Clips.Where(c=>c.Photo&&!c.VideoIntact).GroupBy(c=>c.FileName,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.Last(),StringComparer.OrdinalIgnoreCase);
            foreach(var c in library){if(!c.Photo)continue;Clip ed;mainPhotos.Add(editedMap.TryGetValue(c.FileName,out ed)?ed.Clone():c.Clone());}
            var tool=new DocScanWindow(win,archive,mainPhotos);tool.Show(win);if(tool.Generated!=null)Accept(tool.Generated);
        });
        Bind("collage",()=>{if(job!=null)return;Pause();new CollageWindow(win,(items.SelectedItems.Count>1?items.SelectedItems.Cast<object>().Select(x=>library[items.Items.IndexOf(x)]):library).Where(c=>c.Photo||c.Gif).Select(c=>c.FileName)).Show();});Bind("cancel",()=>job?.Cancel());
        Bind("play",Toggle);Bind("prev",()=>Step(-1));Bind("next",()=>Step(1));
        WireRail(Get<ScrollViewer>("videoTools"));
        B("undo").Content=ToolContent(B("undo"),0,"撤销",false);
        B("redo").Content=ToolContent(B("redo"),1,"重做",false);
        Bind("undo",()=>Restore(undo,redo));Bind("redo",()=>Restore(redo,undo));
        Bind("split",Split);Bind("detach",Detach);WireVoiceRecord();
        Bind("copy",Copy);Bind("delete",Delete);Bind("photoDuration",PhotoDuration);Bind("frame",Snapshot);Bind("export",Export);
        Bind("reverse",()=>Edit(c=>c.Reverse=!c.Reverse));
        Bind("rotate",RotateMenu);
        Check("mirror").Click+=(s,e)=>{if(!updating)Edit(c=>c.Mirror=Check("mirror").IsChecked==true);};
        Check("mirrorVertical").Click+=(s,e)=>{if(!updating)Edit(c=>c.MirrorVertical=Check("mirrorVertical").IsChecked==true);};
        Bind("uncrop",()=>Edit(c=>{c.Left=c.Top=0;c.Right=c.Bottom=1;c.Rotation=0;c.Mirror=c.MirrorVertical=false;}));
        Bind("crop",()=>{
            if(Active==null)return;Pause();EndSpot();fixedCrop=null;
            if(cropping){cropping=false;Preview(true);return;}
            var menu=new ContextMenu{PlacementTarget=B("crop"),Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
            for(int i=0;i<Clip.CropLabels.Length;i++){
                int mode=i;
                MenuAction(menu,Clip.CropLabels[i],()=>{
                    if(Active==null)return;
                    if(mode==6){cropping=true;Preview(true);}else Edit(c=>c.Aspect(mode));
                });
            }
            menu.IsOpen=true;
        });
        Bind("focusBlur",()=>BeginSpot(1));Bind("focusPixel",()=>BeginSpot(2));
        Bind("clearSpot",()=>{if(spotMode==0||Active==null)return;if(spotMode==1){RemoveAllBlur();return;}if(zone!=null)RemoveRegion(zone);});
        Bind("spotCancel",CancelSpot);Bind("maskUndo",()=>MaskStep(false));Bind("maskRedo",()=>MaskStep(true));
        foreach(string key in new[]{"brushSize","maskRange"}){bool free=key=="brushSize";var slider=S(key);slider.ValueChanged+=(o,e)=>{if(updating||spotMode!=2)return;if(!free)videoRangePref=slider.Value;if(!free&&zone!=null&&zone.Kind!=6){var a=zone.Area;a.R=slider.Value/100d;zone.Area=a;QueueSpot();}VideoSizeHint(slider.Value,free);};slider.PreviewMouseDown+=(o,e)=>VideoSizeHint(slider.Value,free);slider.PreviewMouseUp+=(o,e)=>VideoSizeHint(0,free);slider.LostMouseCapture+=(o,e)=>VideoSizeHint(0,free);slider.PreviewTouchDown+=(o,e)=>VideoSizeHint(slider.Value,free);slider.PreviewTouchUp+=(o,e)=>VideoSizeHint(0,free);slider.LostTouchCapture+=(o,e)=>VideoSizeHint(0,free);slider.LostKeyboardFocus+=(o,e)=>VideoSizeHint(0,free);}
        Bind("regionTime",()=>{if(zone!=null)EditRegion(zone);});
        for(int i=1;i<=3;i++){int kind=i;Bind("shape"+i,()=>{if(spotMode==0)return;CommitSpotEdit();if(spotMode==2){videoKind=kind;videoBrush=false;zone=null;FlashVideoRange();SpotControls();Draw();SpotGuide();return;}videoBrush=false;StartSpotEdit();RememberSpot();if(zone!=null){zone.Kind=zone.IsBlur?(kind==1?4:5):kind;var a=zone.Area;a.Brush=null;zone.Area=a;}CommitSpotEdit();SpotControls();Draw();QueueSpot();});}
        Bind("shape6",()=>{if(spotMode!=2)return;CommitSpotEdit();zone=null;videoKind=6;videoBrush=true;FlashVideoRange();SpotControls();Draw();SpotGuide();});
        Bind("spotDone",()=>{
            if(Active==null)return;
            if(Check("allSpots").IsChecked==true&&zone!=null){RememberSpot();if(zone.IsBlur)project.Regions.RemoveAll(z=>z.IsBlur&&z!=zone);zone.Whole=true;zone.Owner=null;zone.Start=zone.Lower=0;zone.End=zone.Upper=VideoTotal;}
            if(spotMode==2){CommitSpotEdit();zone=null;Check("allSpots").IsChecked=false;SpotControls();Draw();Preview(true);return;}EndSpot();Inspector();Draw();Preview(true);
        });
        S("power").ValueChanged+=(s,e)=>{
            if(updating||spotMode==0||Active==null)return;
            if(spotMode==2){videoPower=(int)S("power").Value;T("spotText").Text="强度 "+videoPower;}if(zone==null)return;
            RememberSpot();Spot a=CurrentSpot;a.Power=(int)S("power").Value;CurrentSpot=a;T("spotText").Text="强度 "+a.Power;QueueSpot();
        };
        Bind("confirmGeometry",()=>ConfirmVisualScope(false));
        Bind("confirmColor",()=>ConfirmVisualScope(true));
        Bind("resetColor",()=>Edit(c=>c.CopyColor(new Clip())));
        Bind("expand",Expand);
        Bind("music",ChooseMusic);
        Bind("captions",Subtitles);Bind("pip",PipMenu);Bind("poster",Poster);InitLayers();
        Bind("noMusic",()=>{if(!string.IsNullOrEmpty(project.Music)){Remember();project.Music="";bg.Close();bgm=null;Inspector();}});
        foreach(string name in new[]{"volume","gain","sharp","temp","exposure","bright","contrast","sat"}){
            var v=S(name);
            v.PreviewMouseLeftButtonDown+=(s,e)=>{if(Active!=null)Remember();};
            v.ValueChanged+=(s,e)=>{
                if(updating)return;
                if(name=="volume"&&Active!=null){
                    Active.Volume=v.Value/100;player.Volume=Math.Min(1,Active.Volume);T("volText").Text="音量 "+v.Value+"%";
                }else if(name=="gain"){project.Gain=v.Value/100;bg.Volume=project.Gain;T("gainText").Text="音量 "+v.Value+"%";}
                else if(Active!=null){
                    int amount=(int)v.Value;
                    if(name=="temp"){Active.Temperature=amount;T("tempText").Text="色温 "+amount;}
                    else if(name=="sharp"){Active.Sharpness=amount;T("sharpText").Text="锐化 "+amount;}
                    else if(name=="exposure"){Active.Exposure=amount;T("exposureText").Text="曝光 "+amount;}
                    else if(name=="bright"){Active.Brightness=amount;T("brightText").Text="亮度 "+amount;}
                    else if(name=="contrast"){Active.Contrast=amount;T("contrastText").Text="对比度 "+amount;}
                    else if(name=="sat"){Active.Saturation=amount;T("satText").Text="饱和度 "+amount;}
                    heldClip=null;seekTimer.Stop();seekTimer.Start();
                }
                dirty=true;
            };
            v.PreviewMouseLeftButtonUp+=(s,e)=>{Inspector();Draw();};
        }
        items.MouseDoubleClick+=(s,e)=>{if(Editing)AppendSelected();};
        win.PreviewKeyDown+=KeyDown;
        win.DragOver+=(s,e)=>{e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;};
        win.Drop+=(s,e)=>{var paths=e.Data.GetData(DataFormats.FileDrop) as string[];if(paths!=null)Accept(paths);};
        win.Closing+=(s,e)=>{
            if(allowClose)return;
            if(!Confirm()){e.Cancel=true;return;}closing=true;CancelVoiceRecord();Pause();job?.Cancel();StopFrames();ClearPip();player.Close();bg.Close();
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
        ticker.Tick+=(s,e)=>Tick();seekTimer.Tick+=(s,e)=>{if(videoBrush&&videoBrushGesture&&frameJob!=null)return;seekTimer.Stop();Preview(true);};
        stage.SizeChanged+=(s,e)=>{fixedCrop=null;LayoutImage();};
        scroll.SizeChanged+=(s,e)=>Draw();S("zoom").ValueChanged+=(s,e)=>Draw();
        bool wasMinimized=false;
        win.StateChanged+=(s,e)=>{
            if(win.WindowState==WindowState.Minimized){wasMinimized=true;Pause();seekTimer.Stop();}
            else if(wasMinimized){
                wasMinimized=false;
                if(Active==null||playing||closing)return;
                if(Native){
                    StopFrames();LayoutImage();var c=Active.Clone();
                    Pump(c,position,false);
                }else Preview(true);
            }
        };
        TrackEvents();CropEvents();TouchEvents();Refresh(-1,0);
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
    Window Dialog(string title,StackPanel form,Action save,Action remove=null,string applyLabel=null){
        var w=new Window{Title=title,Owner=win,Width=430,MaxHeight=Math.Max(340,SystemParameters.WorkArea.Height-60),
            SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Brushes.WhiteSmoke,
            Content=new ScrollViewer{Content=form,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};
        DarkWindowHelper.Attach(w,false);var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};
        Action<string,Action> button=(name,action)=>{
            var b=new Button{Content=name,MinWidth=78,Padding=new Thickness(12,6,12,6),Margin=new Thickness(4,0,0,0)};
            b.Click+=(s,e)=>{try{if(action!=null)action();w.DialogResult=action!=null;}catch(Exception err){MessageBox.Show(w,err.GetBaseException().Message);}};
            row.Children.Add(b);
        };
        if(remove!=null)button("删除",remove);
        button("取消",null);button(applyLabel??(title=="字幕"?"保存":"确认"),save);form.Children.Add(row);return w;
    }
    static double Number(TextBox field){
        double d;if(!double.TryParse(field.Text,NumberStyles.Float,Engine.Inv,out d)||double.IsNaN(d)||double.IsInfinity(d))throw new IOException("请填写有效秒数");
        return d;
    }
    void RotateMenu(){
        if(Active==null)return;Pause();var menu=new ContextMenu{PlacementTarget=B("rotate"),Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
        foreach(int a in new[]{0,90,180,270}){int angle=a;MenuAction(menu,angle==0?"不旋转":angle+"°",()=>{cropping=false;Edit(c=>c.Rotation=angle);});}
        MenuAction(menu,"自定义",()=>{
            if(Active==null)return;var pane=new StackPanel{Margin=new Thickness(18)};
            pane.Children.Add(new TextBlock{Text="旋转角度（°，顺时针为正）",Margin=new Thickness(0,0,0,6)});
            var box=new TextBox{Text=Active.Rotation.ToString(Engine.Inv)};pane.Children.Add(box);
            Dialog("自定义旋转",pane,()=>{int a;if(!int.TryParse(box.Text,NumberStyles.Integer,Engine.Inv,out a))throw new IOException("请输入整数角度");cropping=false;Edit(c=>c.Rotation=(a%360+360)%360);},null,"应用").ShowDialog();
        });menu.IsOpen=true;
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
    readonly Dictionary<Detached,MediaPlayer> voices=new Dictionary<Detached,MediaPlayer>();
    void CloseTracks(){foreach(var player in voices.Values)player.Close();voices.Clear();}
    readonly List<Detached> expiredVoices=new List<Detached>();
    void TrackSound(){
        if(voiceRecorder!=null){CloseTracks();return;}
        expiredVoices.Clear();
        foreach(var t in voices.Keys)
            if(!playing||Global<t.At||Global>=t.At+t.Length/t.Rate||!project.Tracks.Contains(t))expiredVoices.Add(t);
        foreach(var t in expiredVoices){voices[t].Close();voices.Remove(t);}
        if(!playing)return;
        foreach(var t in project.Tracks){
            if(t.Reverse||t.Volume<=0||Global<t.At||Global>=t.At+t.Length/t.Rate)continue;
            MediaPlayer v;
            if(!voices.TryGetValue(t,out v)){
                v=new MediaPlayer();voices.Add(t,v);
                v.MediaOpened+=(s,e)=>{
                    if(!playing||!voices.TryGetValue(t,out var currentVoice)||currentVoice!=v)return;
                    v.Position=TimeSpan.FromSeconds(t.From+Math.Max(0,Global-t.At)*t.Rate);
                    v.Volume=Math.Min(1,t.Volume);v.SpeedRatio=t.Rate;v.Play();
                };
                v.Open(new Uri(t.File));
            }else if(v.NaturalDuration.HasTimeSpan&&Math.Abs(v.Position.TotalSeconds-(t.From+(Global-t.At)*t.Rate))>.35)
                v.Position=TimeSpan.FromSeconds(t.From+(Global-t.At)*t.Rate);
        }
    }

    WaveInRecorder voiceRecorder;
    DispatcherTimer voiceTimer;
    DateTime voiceDownAt;
    double voiceStartAt;
    bool voiceTapMode;
    bool voiceStopOnUp;
    static readonly Geometry MicIconGeometry = Geometry.Parse("M7,1.2 A2.3,2.3 0 0 1 9.3,3.5 L9.3,6.8 A2.3,2.3 0 0 1 4.7,6.8 L4.7,3.5 A2.3,2.3 0 0 1 7,1.2 Z M3.2,6.6 A3.8,3.8 0 0 0 10.8,6.6 M7,10.4 L7,12.8 M4.8,12.8 L9.2,12.8");
    static readonly Geometry StopRecIconGeometry = Geometry.Parse("M7,1.5 A5.5,5.5 0 1 1 6.99,1.5 Z M4.8,4.8 L9.2,4.8 L9.2,9.2 L4.8,9.2 Z");

    void WireVoiceRecord(){
        var btn=B("recordVoice");
        voiceTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(90)};
        voiceTimer.Tick+=(s,e)=>UpdateVoiceUi();
        btn.PreviewMouseLeftButtonDown+=(s,e)=>{
            if(Active==null||job!=null)return;
            e.Handled=true;
            if(voiceRecorder!=null){
                voiceStopOnUp=true;
                btn.CaptureMouse();
                return;
            }
            voiceStopOnUp=false;
            voiceTapMode=false;
            voiceDownAt=DateTime.UtcNow;
            btn.CaptureMouse();
            StartVoiceRecord();
        };
        btn.PreviewMouseLeftButtonUp+=(s,e)=>{
            e.Handled=true;
            if(btn.IsMouseCaptured)btn.ReleaseMouseCapture();
            if(voiceRecorder==null)return;
            if(voiceStopOnUp){
                voiceStopOnUp=false;
                StopVoiceRecord(true);
                return;
            }
            double heldMs=(DateTime.UtcNow-voiceDownAt).TotalMilliseconds;
            if(heldMs<350){
                voiceTapMode=true;
                UpdateVoiceUi();
            }else{
                StopVoiceRecord(true);
            }
        };
        btn.LostMouseCapture+=(s,e)=>{
            if(voiceRecorder!=null&&!voiceTapMode&&!voiceStopOnUp&&Mouse.LeftButton!=MouseButtonState.Pressed){
                double heldMs=(DateTime.UtcNow-voiceDownAt).TotalMilliseconds;
                if(heldMs>=350)StopVoiceRecord(true);
                else{voiceTapMode=true;UpdateVoiceUi();}
            }
        };
    }

    void StartVoiceRecord(){
        try{
            Pause();
            voiceStartAt=Math.Max(0,Global);
            string dir=Path.Combine(archive.Root,"voice");
            string wav=Path.Combine(dir,"voice_"+DateTime.Now.ToString("yyyyMMdd_HHmmss_fff")+".wav");
            var rec=new WaveInRecorder();
            rec.Start(wav);
            voiceRecorder=rec;
            player.IsMuted=true;
            bg.IsMuted=true;
            CloseTracks();
            if(Active!=null&&Global<Total-.001){
                selectedTitleCue=null;EndSpot();Draw();seekTimer.Stop();cropping=false;
                playing=true;playStart=position;watch.Restart();
                Preview(true);ticker.Start();B("play").Content="暂停";
            }
            voiceTimer.Start();
            UpdateVoiceUi();
        }catch(Exception ex){
            CancelVoiceRecord();
            Error(ex);
        }
    }

    void UpdateVoiceUi(){
        var btn=B("recordVoice");
        var icon=Get<System.Windows.Shapes.Path>("recordIconPath");
        var label=Get<TextBlock>("recordLabel");
        if(voiceRecorder==null){
            btn.ClearValue(Button.BackgroundProperty);
            icon.Data=MicIconGeometry;
            icon.Stroke=ColorOf("#ECECF6");
            label.Text="录音";
            return;
        }
        double sec=voiceRecorder.ElapsedSeconds;
        int total=(int)sec;
        string mmss=(total/60).ToString("00")+":"+(total%60).ToString("00");
        btn.Background=ColorOf("#C7394F");
        icon.Data=StopRecIconGeometry;
        icon.Stroke=Brushes.White;
        label.Text=mmss;
        bool held=!voiceTapMode&&(DateTime.UtcNow-voiceDownAt).TotalMilliseconds>=350;
        T("status").Text="正在录音  "+mmss+(held?"（松手停止 · 画面同步静音播放中）":"（松手继续，再点停止 · 画面同步静音播放中）");
    }

    void StopVoiceRecord(bool commit){
        voiceTimer.Stop();
        var rec=voiceRecorder;
        voiceRecorder=null;
        voiceTapMode=false;
        voiceStopOnUp=false;
        Pause();
        player.IsMuted=false;
        bg.IsMuted=false;
        UpdateVoiceUi();
        if(rec==null)return;
        double dur=0;
        try{dur=rec.Stop(commit);}catch(Exception ex){Error(ex);return;}
        if(!commit)return;
        if(dur<.15){
            Seek(voiceStartAt);
            T("status").Text="录音时间太短，已取消";
            return;
        }
        Remember();
        project.Tracks.Add(new Detached{
            File=rec.FilePath,
            At=voiceStartAt,
            From=0,
            Length=dur,
            Rate=1,
            Volume=1,
            Original=dur,
            Reverse=false
        });
        Refresh(current,position);
        Seek(Math.Min(Total,voiceStartAt+dur));
        T("status").Text="已录入语音 "+Short(dur)+"s（已添加到独立音轨）";
    }

    void CancelVoiceRecord(){
        if(voiceRecorder!=null)StopVoiceRecord(false);
    }

    void Detach(){
        if(Active==null||!Active.Audio||Active.Detached||job!=null)return;
        Remember();
        var c=Active;
        project.Tracks.Add(new Detached{File=c.FileName,At=starts[current],From=c.Start,Length=c.Length,Rate=c.Rate,Volume=c.Volume,Original=c.Original,Reverse=c.Reverse});
        c.Volume=0;c.Detached=true;Refresh(current,position);
    }
    void EditTrack(Detached trackItem){
        Pause();var pane=Form();var t=trackItem.Clone();
        var at=Field(pane,"放置位置（秒）",Short(t.At));
        var from=Field(pane,"音源起点（秒）",Short(t.From));
        var len=Field(pane,"截取时长（秒）",Short(t.Length));
        var rate=Field(pane,"速度（倍）",Short(t.Rate));var vol=Range(pane,"音量",t.Volume*100,0,200);
        var split=new CheckBox{Content="在光标处分割",IsEnabled=Global>t.At+.01&&Global<t.At+t.Length/t.Rate-.01};
        pane.Children.Add(split);
        Dialog("独立音轨",pane,()=>{
            t.At=Number(at);t.From=Number(from);t.Length=Number(len);t.Rate=Number(rate);t.Volume=vol.Value/100;t.Validate();
            double cut=(Global-t.At)*t.Rate;
            if(split.IsChecked==true&&(cut<=.001||cut>=t.Length-.001))throw new IOException("光标不在音频内部");
            Remember();project.Tracks[project.Tracks.IndexOf(trackItem)]=t;
            if(split.IsChecked==true){
                var next=t.Clone();next.At=Global;next.Length=t.Length-cut;
                if(t.Reverse)t.From+=next.Length;else next.From+=cut;
                t.Length=cut;project.Tracks.Add(next);
            }
            Inspector();Draw();UpdateEstimate();
        },()=>{Remember();project.Tracks.Remove(trackItem);Inspector();Draw();UpdateEstimate();}).ShowDialog();
    }
    double AtPixel(double x){
        if(x>=pixels.Last())return VideoTotal*x/Math.Max(1,pixels.Last());
        int i=Array.BinarySearch(pixels,x);if(i<0)i=~i-1;i=Math.Min(project.Clips.Count-1,Math.Max(0,i));
        return Limit(starts[i]+(x-pixels[i])/(pixels[i+1]-pixels[i])*project.Clips[i].Duration,0,Total);
    }
    double TimePixel(double at){
        if(at>=VideoTotal)return pixels.Last()*at/Math.Max(.000001,VideoTotal);
        int i=Array.BinarySearch(starts,Math.Max(0,at));if(i<0)i=~i-1;
        return pixels[i]+(at-starts[i])*(pixels[i+1]-pixels[i])/project.Clips[i].Duration;
    }
    void SelectBand(Caption cue,RegionCue z,double at){
        EndSpot();cropping=false;Pause();Seek(at);selectedTitleCue=cue;zone=z;spotMode=z==null?0:z.IsBlur?1:2;
        if(z!=null){if(!z.IsBlur){videoKind=z.Kind;videoPower=z.Area.Power;videoBrush=z.Kind==6;}StartSpotEdit();}SpotControls();Draw();LayoutImage();scroll.ScrollToVerticalOffset(0);
    }
    Button Cross(Action remove){
        var b=new Button{Style=null,Width=20,Height=20,MinWidth=0,MinHeight=0,Margin=new Thickness(0),Padding=new Thickness(0),
            Content="×",FontSize=15,Background=ColorOf("#282638"),Foreground=Brushes.White,BorderThickness=new Thickness(1),
            Cursor=Cursors.Hand,ToolTip="删除（可撤销）",Focusable=false};
        b.Click+=(o,e)=>{e.Handled=true;if(job==null){Pause();remove();}};
        return b;
    }
    void BandCross(Border band,Action remove){
        if(band.Width<33)return;
        var label=(TextBlock)band.Child;band.Child=null;var g=new Grid();
        label.Margin=new Thickness(0,0,21,0);g.Children.Add(label);
        var x=Cross(remove);x.HorizontalAlignment=HorizontalAlignment.Right;x.VerticalAlignment=VerticalAlignment.Top;
        g.Children.Add(x);band.Child=g;
    }
    Button titleX,maskX;
    Rectangle titleFrame;
    void PositionCross(ref Button x,double right,double top,Action remove){
        if(x==null){x=Cross(remove);stage.Children.Add(x);Panel.SetZIndex(x,100);}
        Canvas.SetLeft(x,Limit(right-10,0,Math.Max(0,stage.ActualWidth-20)));
        Canvas.SetTop(x,Limit(top-10,0,Math.Max(0,stage.ActualHeight-20)));x.Visibility=Visibility.Visible;
    }
    void DropText(Caption c){
        if(c==null||!project.Titles.Contains(c))return;
        Remember();project.Titles.Remove(c);if(selectedTitleCue==c)selectedTitleCue=null;Draw();UpdateEstimate();
    }
    sealed class BandSurface{
        public Border Hit,Box;
        public double Left,Width;
        public void Place(double x,double w,double before=0,double after=0){
            Left=x;Width=w;Canvas.SetLeft(Hit,x-before);Hit.Width=w+before+after;
            Box.Width=w;Canvas.SetLeft(Box,before);
        }
    }
    readonly List<BandSurface> bandHits=new List<BandSurface>();
    BandSurface PlaceBand(Border box,double x,double y){
        var hit=new Border{Background=Brushes.Transparent,Height=box.Height,Tag=box.Tag};
        Stylus.SetIsPressAndHoldEnabled(hit,false);Stylus.SetIsFlicksEnabled(hit,false);
        var inside=new Canvas{ClipToBounds=false};inside.Children.Add(box);hit.Child=inside;
        var surface=new BandSurface{Hit=hit,Box=box};surface.Place(x,box.Width);Canvas.SetTop(hit,y);
        track.Children.Add(hit);bandHits.Add(surface);return surface;
    }
    static double HitPadding(double w,double gap){return Math.Max(0,Math.Min(Math.Min(12,(28-w)/2),gap/2));}
    void FinishBandHits(){
        foreach(var row in bandHits.GroupBy(v=>Canvas.GetTop(v.Hit))){
            var sorted=row.OrderBy(v=>v.Left).ToArray();
            for(int i=0;i<sorted.Length;i++){
                var v=sorted[i];double l=i==0?v.Left:v.Left-sorted[i-1].Left-sorted[i-1].Width;
                double r=i+1==sorted.Length?track.Width-v.Left-v.Width:sorted[i+1].Left-v.Left-v.Width;
                v.Place(v.Left,v.Width,HitPadding(v.Width,l),HitPadding(v.Width,r));
            }
        }
    }
    static Action<bool> FloatBand(BandSurface surface){
        var box=surface.Box;var hit=surface.Hit;var scale=new ScaleTransform(1,1);box.RenderTransformOrigin=new Point(.5,.5);box.RenderTransform=scale;
        var hold=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(360)};
        Action<bool> lift=on=>{
            hold.Stop();Panel.SetZIndex(hit,on?30:0);double k=on?1.08:1;
            var anim=new System.Windows.Media.Animation.DoubleAnimation(k,TimeSpan.FromMilliseconds(100));
            scale.BeginAnimation(ScaleTransform.ScaleXProperty,anim);scale.BeginAnimation(ScaleTransform.ScaleYProperty,anim);
            box.Opacity=on?.90:1;
        };
        hold.Tick+=(s,e)=>{if(hit.IsMouseCaptured)lift(true);else hold.Stop();};
        hit.LostMouseCapture+=(s,e)=>lift(false);
        hit.PreviewMouseLeftButtonDown+=(s,e)=>{hold.Start();};
        return lift;
    }
    static int BandSide(double x,double w){if(w<26||x<0||x>w)return 0;double edge=Math.Min(12,w*.25);return x<edge?-1:x>w-edge?1:0;}
    void ScrollBand(MouseEventArgs e){double screen=e.GetPosition(scroll).X;
        if(screen>scroll.ViewportWidth-18)scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset+12);
        else if(screen<18)scroll.ScrollToHorizontalOffset(Math.Max(0,scroll.HorizontalOffset-12));
    }
    void DrawBands(){
        if(Active==null)return;
        double y=78;
        Action<Caption,RegionCue,double> draw=(cue,z,top)=>{
            bool mask=z!=null,selected=mask?zone==z:selectedTitleCue==cue;
            double a=mask?z.Start:cue.Start,b=Math.Min(VideoTotal,mask?z.End:cue.End);if(a>=b)return;
            bool expanded=mask?zone!=null&&zone.IsBlur==z.IsBlur:selectedTitleCue!=null;
            double w=Math.Max(2,TimePixel(b)-TimePixel(a)-1);
            var label=new TextBlock{Text=expanded?"  "+(mask?z.Label:cue.Text)+"  "+Short(b-a)+"s":"",Foreground=Brushes.Black,FontSize=12,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
            var box=new Border{CornerRadius=new CornerRadius(3),Width=w,Height=expanded?29:13,
                Background=ColorOf(mask?(z.IsBlur?(selected?"#B0E5F5":"#65B9D2"):(selected?"#C4B9FF":"#8176CB")):(selected?"#FFDF84":"#CA9F46")),
                BorderBrush=Brushes.White,BorderThickness=new Thickness(selected?Math.Min(5,w*.25):0,0,selected?Math.Min(5,w*.25):0,0),
                ClipToBounds=true,ToolTip="单击选中，长按浮起，拖两端调时长，拖中间移位，双击编辑",Child=label};
            if(selected)BandCross(box,()=>{if(mask)RemoveRegion(z);else DropText(cue);});
            var surface=PlaceBand(box,TimePixel(a),top);var hit=surface.Hit;
            double origin=0,left=a,right=b,px=0;int side=0;bool moving=false;Action<bool> lift=null;
            hit.MouseLeftButtonDown+=(s,e)=>{
                e.Handled=true;Pause();if(e.ClickCount>=2){if(mask)EditRegion(z);else EditText(cue);return;}
                px=e.GetPosition(track).X;origin=AtPixel(px);left=a;right=b;moving=false;
                side=BandSide(px-TimePixel(a),w);hit.CaptureMouse();
            };
            hit.MouseMove+=(s,e)=>{
                double p=e.GetPosition(track).X;hit.Cursor=BandSide(p-surface.Left,surface.Width)!=0?Cursors.SizeWE:Cursors.Hand;
                if(!hit.IsMouseCaptured)return;if(!moving&&Math.Abs(p-px)<3)return;
                if(!moving&&side==0)lift(true);moving=true;double dt=AtPixel(p)-origin,min=Math.Min(.05,b-a);
                if(side<0)left=Limit(a+dt,0,b-min);
                else if(side>0)right=Limit(b+dt,a+min,VideoTotal);
                else{double shift=Limit(dt,-a,VideoTotal-b);left=a+shift;right=b+shift;}
                surface.Place(TimePixel(left),Math.Max(2,TimePixel(right)-TimePixel(left)-1));label.Text="  "+Short(right-left)+"s";
                ScrollBand(e);e.Handled=true;
            };
            hit.MouseLeftButtonUp+=(s,e)=>{
                if(!hit.IsMouseCaptured)return;hit.ReleaseMouseCapture();e.Handled=true;
                if(moving&&mask&&project.BlurConflict(z,left,right)){
                    T("status").Text="同一时间只能有一个模糊区域";Draw();return;
                }
                if(moving){
                    if(mask&&zone==z)RememberSpot();else Remember();
                    if(mask){z.Whole=false;z.Owner=null;z.Lower=0;z.Upper=VideoTotal;z.Start=left;z.End=right;}
                    else{cue.Start=left;cue.End=right;project.Titles.Sort((l,r)=>l.Start.CompareTo(r.Start));}
                }
                double at=Limit(moving?left+(origin-a):origin,left,Math.Max(left,right-.001));
                if(mask&&zone==z){spotSeeking=true;try{Seek(at);}finally{spotSeeking=false;}SpotControls();Draw();LayoutImage();}
                else SelectBand(cue,z,at);
            };
            lift=FloatBand(surface);
        };
        for(int group=0;group<3;group++){
            var ends=new List<double>();double step=(group==0?selectedTitleCue!=null:zone!=null&&zone.IsBlur==(group==2))?32:16;
            Func<double,double,double> row=(a,b)=>{int i=ends.FindIndex(x=>x<=a);if(i<0){i=ends.Count;ends.Add(b);}else ends[i]=b;return y+i*step;};
            if(group==0){foreach(var item in project.Titles.OrderBy(q=>q.Start))draw(item,null,row(item.Start,item.End));}
            else{foreach(var z in project.Regions.Where(q=>q.IsBlur==(group==2)).OrderBy(q=>q.Start))draw(null,z,row(z.Start,z.End));}
            y+=ends.Count*step;
        }
        foreach(var band in bandHits.Where(v=>v.Hit.Tag is AudioTag))Canvas.SetTop(band.Hit,Canvas.GetTop(band.Hit)+y-78);
        track.Height+=y-78;FinishBandHits();
    }
    static bool IsVoiceTrack(Detached t){if(t==null||string.IsNullOrEmpty(t.File))return false;string name=Path.GetFileName(t.File);string dir=Path.GetFileName(Path.GetDirectoryName(t.File)??"");return name.StartsWith("voice_",StringComparison.OrdinalIgnoreCase)&&dir.Equals("voice",StringComparison.OrdinalIgnoreCase);}
    sealed class AudioTag{}
    void DrawAudio(){
        var ends=new List<double>();track.Height=78;if(project.Clips.Count==0)return;
        foreach(var t in project.Tracks.OrderBy(x=>x.At)){
            double end=t.At+t.Length/t.Rate;int row=ends.FindIndex(x=>x<=t.At);
            if(row<0){row=ends.Count;ends.Add(end);}else ends[row]=end;
            bool isVoice=IsVoiceTrack(t);
            var band=new Border{Tag=new AudioTag(),CornerRadius=new CornerRadius(4),Background=ColorOf(isVoice?"#9B4659":"#24695D"),Height=24,
                Width=Math.Max(2,TimePixel(end)-TimePixel(t.At)-2),Cursor=Cursors.Hand,ToolTip="长按浮起，拖中间移位，拖两端裁剪，双击编辑",
                Child=new TextBlock{Text=(isVoice?"  录音  ·  ":"  原声  ·  ")+Path.GetFileName(t.File)+"  "+Short(t.Length/t.Rate)+"s",Foreground=Brushes.White,FontSize=12,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis}};
            BandCross(band,()=>{Remember();project.Tracks.Remove(t);Inspector();Draw();UpdateEstimate();});
            var surface=PlaceBand(band,TimePixel(t.At),79+row*26);var hit=surface.Hit;
            double down=0,pos=t.At,finish=end,px=0;int side=0;bool moving=false;Action<bool> lift=null;
            hit.MouseLeftButtonDown+=(s,e)=>{
                e.Handled=true;Pause();if(e.ClickCount>=2){EditTrack(t);return;}
                px=e.GetPosition(track).X;down=AtPixel(px);pos=t.At;finish=end;moving=false;
                side=BandSide(px-surface.Left,surface.Width);hit.CaptureMouse();
            };
            hit.MouseMove+=(s,e)=>{
                if(!hit.IsMouseCaptured)return;double p=e.GetPosition(track).X;if(!moving&&Math.Abs(p-px)<3)return;
                if(!moving&&side==0)lift(true);moving=true;double dt=AtPixel(p)-down,min=Math.Min(.05,end-t.At);
                if(side<0)pos=Limit(t.At+dt,Math.Max(0,t.At-(t.Reverse?t.Original-t.From-t.Length:t.From)/t.Rate),end-min);
                else if(side>0)finish=Limit(end+dt,t.At+min,end+(t.Reverse?t.From:t.Original-t.From-t.Length)/t.Rate);
                else{pos=Limit(t.At+dt,0,863999);finish=pos+end-t.At;}
                track.Width=Math.Max(track.Width,TimePixel(finish)+24);surface.Place(TimePixel(pos),Math.Max(2,TimePixel(finish)-TimePixel(pos)-2));ScrollBand(e);e.Handled=true;
            };
            hit.MouseLeftButtonUp+=(s,e)=>{
                if(!hit.IsMouseCaptured)return;hit.ReleaseMouseCapture();e.Handled=true;
                if(moving){Remember();if(side!=0){t.From=Math.Max(0,t.From+(t.Reverse?end-finish:pos-t.At)*t.Rate);t.Length=Math.Min(t.Original-t.From,(finish-pos)*t.Rate);}t.At=pos;Inspector();UpdateEstimate();}Draw();
            };
            lift=FloatBand(surface);
        }
        track.Height=78+ends.Count*26;
    }
    bool styleAll=true;
    void SyncTitleStyle(Caption c){
        if(styleAll){
            foreach(var t in project.Titles)if(t!=c)t.Style(c);
            foreach(var b in wordsOnScreen)b.Tag=null;
        }
    }
    void EditText(Caption old){
        Pause();var pane=Form();double at=Math.Max(0,Math.Min(Total-.001,Global));
        var c=old?.Clone()??new Caption{Start=at,End=Math.Min(Total,at+2)};
        c.Start=Math.Min(c.Start,Math.Max(0,Total-.001));
        if(old==null&&project.Titles.Count>0)c.Style(project.Titles.LastOrDefault(t=>t.Start<=at)??project.Titles[0]);
        var words=Field(pane,"字幕内容",c.Text,true);
        var label=new TextBlock{Margin=new Thickness(0,6,0,0)};
        double available=Total-c.Start,initial=Math.Min(available,c.End-c.Start);
        // Give short titles the same precision on both a 4-second and a 2-hour movie.
        double value=initial;
        var length=new Slider{Minimum=Math.Min(.1,available),Maximum=available<=10?available:20,
            Value=initial<=10?initial:10+10*Math.Log(initial/10)/Math.Log(available/10),TickFrequency=.1,IsSnapToTickEnabled=true,SmallChange=.1,LargeChange=1};
        Action update=()=>{
            double step=length.Value;
            value=Math.Min(available,step<=10?step:Math.Round(100*Math.Pow(available/10,(step-10)/10))*.1);
            label.Text="显示时长   "+Short(value)+" 秒";
        };
        length.ValueChanged+=(s,e)=>update();label.Text="显示时长   "+Short(initial)+" 秒";pane.Children.Add(label);pane.Children.Add(length);
        var face=Choice(pane,"系统字体",new[]{"微软雅黑","宋体","Consolas"},c.Face);
        var color=Choice(pane,"文字颜色",new[]{"白色","黄色","天蓝","浅绿","粉色","黑色"},c.Color);
        var size=Range(pane,"字号",c.Scale/.00066,35,400);

        var checks=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,10,0,0)};pane.Children.Add(checks);
        var bold=new CheckBox{Content="加粗   ",IsChecked=c.Bold};var box=new CheckBox{Content="底色   ",IsChecked=c.Box};
        var outline=new CheckBox{Content="勾边   ",IsChecked=c.Outline};var vertical=new CheckBox{Content="竖向排列",IsChecked=c.Vertical};
        var all=new CheckBox{Content="应用到全部字幕",IsChecked=styleAll,Margin=new Thickness(0,6,0,0)};
        checks.Children.Add(bold);checks.Children.Add(box);checks.Children.Add(outline);checks.Children.Add(vertical);pane.Children.Add(all);
        Dialog("字幕",pane,()=>{
            c.Text=words.Text.Trim();c.End=Math.Min(Total,c.Start+value);c.Face=face.SelectedIndex;c.Color=color.SelectedIndex;
            c.Scale=Math.Min(.264,size.Value*.00066);c.Bold=bold.IsChecked==true;c.Box=box.IsChecked==true;
            c.Vertical=vertical.IsChecked==true;c.Outline=outline.IsChecked==true;
            c.Validate();if(c.End>Total+.0006)throw new IOException("字幕结束时间超出成片时长");
            Remember();if(old!=null)project.Titles.Remove(old);
            styleAll=all.IsChecked==true;SyncTitleStyle(c);
            selectedTitleCue=c;project.Titles.Add(c);project.Titles.Sort((a,b)=>a.Start.CompareTo(b.Start));Draw();Seek(c.Start);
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
            var scope=Choice(pane,"识别范围",new[]{"全片原声","当前片段原声","独立音轨 / 录音"},0);
            pane.Children.Add(new TextBlock{Text="跳过倒放、图片、配乐和画中画；选择“独立音轨 / 录音”可识别分离原声及录制的配音。结果按成片时间定位，可逐条校对。",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,4)});
            if(Dialog("自动字幕",pane,()=>{}).ShowDialog()!=true)return;
            var info=installed[lang.SelectedIndex];int mode=scope.SelectedIndex;int active=current;
            var snap=project.Clone();var clips=snap.Clips;var tracks=snap.Tracks;var offsets=(double[])starts.Clone();var found=new List<Caption>();
            if(mode==2&&tracks.Count==0)throw new IOException("当前没有独立音轨或录音");
            await Work(mode==2?"正在识别独立音轨":"正在识别原声",(ct,pr)=>{
                string temp=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".wav");
                try{
                    Action<string,double,double,double,double,int,int> scan=(filePath,srcStart,len,timelineAt,rate,idx,total)=>{
                        for(double t=0;t<len;t+=90){
                            ct.ThrowIfCancellationRequested();double span=Math.Min(90,len-t);
                            Engine.Run("-ss "+Engine.N(srcStart+t)+" "+Engine.Input(filePath)+"-t "+Engine.N(span)+" -map 0:a:0 -ac 1 -ar 16000 -c:a pcm_s16le "+Engine.Q(temp),ct);
                            using(var r=new System.Speech.Recognition.SpeechRecognitionEngine(info))
                            using(var done=new ManualResetEventSlim()){
                                Exception failure=null;
                                r.LoadGrammar(new System.Speech.Recognition.DictationGrammar());
                                r.SetInputToWaveFile(temp);
                                r.SpeechRecognized+=(s,e)=>{
                                    var audio=e.Result.Audio;if(audio==null||string.IsNullOrWhiteSpace(e.Result.Text))return;
                                    double a=t+audio.AudioPosition.TotalSeconds,b=Math.Min(len,a+audio.Duration.TotalSeconds);
                                    if(a<b)found.Add(new Caption{Text=e.Result.Text,Start=timelineAt+a/rate,End=timelineAt+b/rate});
                                };
                                r.RecognizeCompleted+=(s,e)=>{failure=e.Error;try{done.Set();}catch(ObjectDisposedException){}};
                                r.RecognizeAsync(System.Speech.Recognition.RecognizeMode.Multiple);
                                try{if(!done.Wait(TimeSpan.FromSeconds(210),ct))throw new IOException("语音识别超时");}
                                finally{if(!done.IsSet){r.RecognizeAsyncCancel();done.Wait(2000);}}
                                if(failure!=null)throw failure;
                            }
                            pr((idx+(t+span)/Math.Max(.001,len))/Math.Max(1,total));
                        }
                    };
                    if(mode==2){
                        for(int i=0;i<tracks.Count;i++){
                            var tr=tracks[i];if(tr.Reverse)continue;
                            scan(tr.File,tr.From,tr.Length,tr.At,tr.Rate,i,tracks.Count);
                        }
                    }else{
                        bool one=mode==1;
                        for(int i=0;i<clips.Count;i++){
                            var c=clips[i];if((one&&i!=active)||c.Reverse||!c.Audio)continue;
                            scan(c.FileName,c.Start,c.Length,offsets[i],c.Rate,one?0:i,one?1:clips.Count);
                        }
                    }
                }finally{if(File.Exists(temp))File.Delete(temp);}
            },()=>OfferTitles(found));
        }catch(Exception err){Error(err);}
    }
    void PipMenu(){
        if(job!=null||Active==null)return;Pause();var m=new ContextMenu();
        var sources=new MenuItem{Header="从已导入素材选择"};
        foreach(var c in library){var source=c;var entry=new MenuItem{Header=c.OriginalName??EditArchive.Display(c.FileName),ToolTip=c.FileName};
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
        var longPress=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(480)};
        longPress.Tick+=(s,e)=>{
            longPress.Stop();var caption=element.Tag as Caption;
            if(element.IsMouseCaptured&&caption!=null){element.ReleaseMouseCapture();EditText(caption);}
        };
        element.LostMouseCapture+=(s,e)=>longPress.Stop();
        element.Cursor=Cursors.SizeAll;
        element.IsManipulationEnabled=true;
        element.ManipulationStarting+=(s,e)=>{
            if(cropping||job!=null||spotMode!=0){e.Cancel();return;}
            e.ManipulationContainer=stage;e.Mode=ManipulationModes.Scale|ManipulationModes.Translate;
        };
        bool movingTouch=false;
        element.ManipulationStarted+=(s,e)=>{movingTouch=false;};
        element.ManipulationDelta+=(s,e)=>{
            if(canvas.Width<=0||canvas.Height<=0)return;
            var t=element.Tag as Caption;var q=project.Pip;if(t==null&&q==null)return;
            if(!movingTouch){Remember();movingTouch=true;selectedTitleCue=t;Draw();}
            var delta=e.DeltaManipulation;double k=(delta.Scale.X+delta.Scale.Y)/2;
            double dx=delta.Translation.X/canvas.Width,dy=delta.Translation.Y/canvas.Height;
            if(t!=null){t.X=Limit(t.X+dx,0,1);t.Y=Limit(t.Y+dy,0,1);t.Scale=Limit(t.Scale*k,.0231,.264);SyncTitleStyle(t);}
            else{q.X=Limit(q.X+dx,0,1);q.Y=Limit(q.Y+dy,0,1);q.Size=Limit(q.Size*k,.08,1);}
            Display();e.Handled=true;
        };
        element.ManipulationCompleted+=(s,e)=>{if(!movingTouch){var t=element.Tag as Caption;if(t!=null){selectedTitleCue=t;Draw();}e.Cancel();}};
        element.MouseLeftButtonDown+=(s,e)=>{
            if(cropping||spotMode!=0||job!=null||canvas.Width<=0||canvas.Height<=0)return;
            var t=element.Tag as Caption;var q=project.Pip;if(t==null&&q==null)return;
            if(t!=null&&e.ClickCount>=2){e.Handled=true;longPress.Stop();EditText(t);return;}
            if(t!=null){selectedTitleCue=t;Draw();scroll.ScrollToVerticalOffset(0);longPress.Start();}
            Remember();down=e.GetPosition(stage);ox=t!=null?t.X:q.X;oy=t!=null?t.Y:q.Y;
            element.CaptureMouse();e.Handled=true;
        };
        element.MouseMove+=(s,e)=>{
            if(!element.IsMouseCaptured||canvas.Width<=0||canvas.Height<=0)return;
            var v=e.GetPosition(stage)-down;if(v.Length<4)return;longPress.Stop();
            double x=Limit(ox+v.X/canvas.Width,0,1),y=Limit(oy+v.Y/canvas.Height,0,1);
            var t=element.Tag as Caption;
            if(t!=null){t.X=x;t.Y=y;SyncTitleStyle(t);}else if(project.Pip!=null){project.Pip.X=x;project.Pip.Y=y;}
            Display();e.Handled=true;
        };
        element.MouseLeftButtonUp+=(s,e)=>{element.ReleaseMouseCapture();e.Handled=true;};
        element.MouseWheel+=(s,e)=>{
            if(cropping||spotMode!=0||job!=null)return;Remember();double k=e.Delta>0?1.1:1/1.1;
            var t=element.Tag as Caption;
            if(t!=null){t.Scale=Limit(t.Scale*k,.0231,.264);SyncTitleStyle(t);}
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
        if(titleX!=null)titleX.Visibility=Visibility.Collapsed;
        if(titleFrame!=null)titleFrame.Visibility=Visibility.Collapsed;
        if(maskX!=null&&(zone==null||spotMode==0||InTail||Global<zone.Start||Global>=zone.End))maskX.Visibility=Visibility.Collapsed;
        if(compositing==null)return;
        bool active=Active!=null&&!cropping&&stage.ActualWidth>18&&stage.ActualHeight>18;
        compositing.Visibility=active?Visibility.Visible:Visibility.Hidden;
        compositing.IsHitTestVisible=spotMode==0;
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
            if(cue.Vertical)sz=Math.Min(sz,h*.88/(1.2*(1+cue.DisplayText.Count(ch=>ch=='\n'))));
            if(b.Tag!=cue||Math.Abs(sz-text.FontSize)>.01||Math.Abs(b.MaxWidth-w*.94)>.01){
                b.Tag=cue;b.MaxWidth=w*.94;b.MaxHeight=h;b.Padding=new Thickness(sz*.12);
                b.Background=cue.Box?ColorOf(cue.Color==5?"#CEFFFFFF":"#AE000000"):Brushes.Transparent;
                text.Text=cue.DisplayText;text.FontSize=sz;text.FontWeight=cue.Bold?FontWeights.Bold:FontWeights.Normal;
                text.Foreground=ColorOf("#"+Caption.Colors[cue.Color]);text.FontFamily=new FontFamily(Caption.Fonts[cue.Face]);
                text.Effect=!cue.Outline?null:new System.Windows.Media.Effects.DropShadowEffect{ShadowDepth=0,BlurRadius=3,Color=cue.Color==5?Colors.White:Colors.Black};
                b.Measure(new Size(w*.94,h));
            }
            b.BorderBrush=Brushes.Transparent;b.BorderThickness=new Thickness(1);
            double bw=b.DesiredSize.Width,bh=b.DesiredSize.Height;bool common=cue.X==.5&&cue.Y==.86;
            Canvas.SetLeft(b,Limit(cue.X*w-bw/2,0,Math.Max(0,w-bw)));
            Canvas.SetTop(b,Limit(cue.Y*h-bh/2-(common?stack:0),0,Math.Max(0,h-bh)));
            if(cue==selectedTitleCue&&spotMode==0&&!playing){
                if(titleFrame==null){
                    titleFrame=new Rectangle{IsHitTestVisible=false,Stroke=Brushes.Gold,StrokeThickness=1.5,StrokeDashArray=new DoubleCollection{4,3}};
                    stage.Children.Add(titleFrame);
                }
                double x=canvas.X+Canvas.GetLeft(b),y=canvas.Y+Canvas.GetTop(b);
                titleFrame.Width=bw;titleFrame.Height=bh;titleFrame.Visibility=Visibility.Visible;
                Canvas.SetLeft(titleFrame,x);Canvas.SetTop(titleFrame,y);
                PositionCross(ref titleX,x+bw,y,()=>DropText(selectedTitleCue));
            }
            if(common)stack+=bh;
        }
        for(;n<wordsOnScreen.Count;n++)wordsOnScreen[n].Visibility=Visibility.Collapsed;
    }
    void KeyDown(object s,KeyEventArgs e){
        if(e.Key==Key.S&&Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift)){e.Handled=true;if(job==null&&Active!=null)SaveAs();return;}
        bool ctrl=Keyboard.Modifiers==ModifierKeys.Control;
        if(e.Key==Key.Escape){if(spotMode!=0){CancelSpot();}else if(cropping){cropping=false;Preview(true);}else if(expanded)Expand();else if(selectedTitleCue!=null){selectedTitleCue=null;Draw();LayoutImage();}else Keyboard.ClearFocus();return;}
        if(e.OriginalSource is TextBox||e.OriginalSource is ComboBoxItem||((e.OriginalSource as ComboBox)?.IsDropDownOpen??false))return;
        if(!Editing&&(!ctrl||e.Key!=Key.I&&e.Key!=Key.O&&e.Key!=Key.E))return;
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
            def.Width=new GridLength(expanded?0:n=="leftPanel"?216:290);
            panel.Visibility=expanded?Visibility.Collapsed:Visibility.Visible;
        }
        B("expand").Content=expanded?"还原":"大预览";
    }
    void ReadOptions(){
        project.AsGif=Output=="gif";
        int size=ModeId(true);
        if(size<0)return;
        if(Equals(C("size").SelectedItem,"自适应")){}
        else if(size<6){project.Edge=0;project.Size=size==1?5:Math.Max(0,size-1);}
        else{
            int custom;
            if(!int.TryParse(Get<TextBox>("customSize").Text,out custom)||custom<16||custom>8192)
                throw new IOException("分辨率无效");
            project.Edge=custom;project.Size=0;
            if(project.Clips.Any(c=>custom>Math.Min(c.OutW,c.OutH)))T("status").Text="自定义短边超过素材尺寸，超出部分按原尺寸处理。";
        }
        int f=C("fps").SelectedIndex;int frames;
        if(f<0)return;
        if(Equals(C("fps").SelectedItem,"自适应"))frames=project.Frequency;
        else if(f<Frames.Length)frames=Frames[f];
        else if(!int.TryParse(Get<TextBox>("customFps").Text,out frames)||frames<1||frames>120)throw new IOException("帧率为 1–120");
        project.Fps=0;project.FrameRate=frames;
        var bitrate=Get<TextBox>("mbps");
        double rate=project.AsGif?0:Equals(C("rateMode").SelectedItem,"自适应")?project.Bitrate/1e6:
            C("rateMode").SelectedIndex==0?0:Number(bitrate);
        if(rate!=0&&(rate<.1||rate>120))throw new IOException("码率为 0.1–120 Mbps");
        project.Bitrate=(int)Math.Round(rate*1e6);project.Quality=C("quality").SelectedIndex;
        project.Forever=Check("forever").IsChecked==true;
        int times;if(!int.TryParse(C("times").Text,out times)||times<1||times>100){
            throw new IOException("内容重复次数为 1 至 100");}
        project.Repeat=times;
    }
    void DropLeases(){
        foreach(var s in leases)s.Dispose();
        leases.Clear();
    }
    void Protect(Project p){
        var next=new List<FileStream>();
        try{
            foreach(var f in EditArchive.Sources(p).Where(archive.Owns).Distinct(StringComparer.OrdinalIgnoreCase))
                next.Add(new FileStream(f,FileMode.Open,FileAccess.Read,FileShare.Read));
        }catch{foreach(var s in next)s.Dispose();throw;}
        DropLeases();leases.AddRange(next);
    }
    bool Save(){
        if(Active==null)return true;
        if(job!=null)return false;
        try{
            Pause();CommitSpotEdit();
            if(Editing)ReadOptions();
            var data=project.Clone();data.SelectedClip=current;data.Playhead=position;
            var pane=Form();
            pane.Children.Add(new TextBlock{Text="正在保存剪辑和原始素材…",Margin=new Thickness(0,4,0,15)});
            pane.Children.Add(new ProgressBar{IsIndeterminate=true,Height=5});
            var stop=new Button{Content="取消",HorizontalAlignment=HorizontalAlignment.Right,Padding=new Thickness(18,5,18,5),Margin=new Thickness(0,14,0,0)};
            pane.Children.Add(stop);
            var box=new Window{Owner=win,Width=370,ResizeMode=ResizeMode.NoResize,Title="保存剪辑",SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=pane};DarkWindowHelper.Attach(box,false);
            using(var cancel=new CancellationTokenSource()){
                bool complete=false;Exception error=null;Project copy=null;
                stop.Click+=(s,e)=>{stop.IsEnabled=false;cancel.Cancel();};
                box.Closing+=(s,e)=>{if(!complete){cancel.Cancel();e.Cancel=true;}};
                box.ContentRendered+=async (s,e)=>{
                    try{copy=await Task.Run(()=>Project.Load(archive.Store(data,cancel.Token)));}
                    catch(Exception ex){error=ex;}
                    finally{complete=true;box.Close();}
                };
                box.ShowDialog();
                if(error is OperationCanceledException)return false;
                if(error!=null)throw error;
                // Switch live inputs to the archived copies without discarding undo.
                var map=EditArchive.Sources(data).Zip(EditArchive.Sources(copy),(src,dst)=>new{src,dst})
                    .GroupBy(x=>x.src,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.First().dst,StringComparer.OrdinalIgnoreCase);
                var previous=leases.Select(f=>f.Name).ToArray();
                Protect(copy);
                foreach(var path in previous)if(!leases.Any(f=>Same(f.Name,path))&&File.Exists(path))leases.Add(File.OpenRead(path));
                Action<Clip> remap=c=>{string f;if(map.TryGetValue(c.FileName,out f)){if(string.IsNullOrEmpty(c.OriginalName))c.OriginalName=Path.GetFileName(c.FileName);c.FileName=f;}};
                foreach(var p in new[]{project}.Concat(undo.Concat(redo).Select(x=>x.data))){
                    foreach(var c in p.Clips)remap(c);if(p.Pip!=null)remap(p.Pip.Source);
                    foreach(var t in p.Tracks)if(map.ContainsKey(t.File))t.File=map[t.File];
                    if(!string.IsNullOrEmpty(p.Music)&&map.ContainsKey(p.Music))p.Music=map[p.Music];
                }
                foreach(var c in library)remap(c);
                StopFrames();player.Close();bg.Close();ClearPip();source=bgm=null;heldClip=null;
                dirty=false;Refresh(current,position);T("status").Text="已保存到剪辑记录  ·  "+copy.RecordTitle;return true;
            }
        }catch(Exception e){Error(e);return false;}
    }
    readonly SemaphoreSlim thumbWorkers=new SemaphoreSlim(2);
    async void RecordPreview(Image image,string file,CancellationToken token){
        try{
            await thumbWorkers.WaitAsync(token);
            try{
                var picture=await Task.Run(()=>{
                    token.ThrowIfCancellationRequested();var p=Project.Load(file);
                    if(p.Poster!=null&&p.Poster.Length>0){
                        using(var stream=new MemoryStream(p.Poster)){
                            var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.StreamSource=stream;
                            bitmap.DecodePixelWidth=180;bitmap.EndInit();bitmap.Freeze();return (BitmapSource)bitmap;
                        }
                    }
                    var c=p.Clips.First();string f=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".png");
                    try{
                        Engine.Run("-filter_threads 1 "+Engine.Input(c.FileName)+"-ss "+Engine.N(c.At(0))+" -vf "+Engine.Q(c.Transform+",scale=200:140:force_original_aspect_ratio=decrease"+Engine.ColorFilter(c))+" -frames:v 1 -update 1 "+Engine.Q(f),token);
                        return ReadPhoto(File.ReadAllBytes(f));
                    }finally{File.Delete(f);}
                },token);
                if(!token.IsCancellationRequested)image.Source=picture;
            }finally{thumbWorkers.Release();}
        }catch(Exception){image.ToolTip="暂无预览";}
    }
    void Records(){
        if(job!=null)return;
        Pause();
        var panel=new DockPanel{Margin=new Thickness(23,16,23,22),Opacity=0};
        var slide=new TranslateTransform();panel.RenderTransform=slide;
        var hostGrid=new Grid{Background=ColorOf("#252E41"),ClipToBounds=true};hostGrid.Children.Add(panel);
        var dialog=new Window{Owner=win,Title="剪辑记录",Content=hostGrid,Background=ColorOf("#252E41"),Foreground=Brushes.White,
            FontFamily=win.FontFamily,FontSize=14,Width=Math.Max(430,win.ActualWidth*.8),Height=Math.Max(380,win.ActualHeight*.8),
            WindowStartupLocation=WindowStartupLocation.CenterOwner};
        DarkWindowHelper.Attach(dialog);
        var head=new TextBlock{Text="剪辑记录（近15条）",FontSize=21,FontWeight=FontWeights.Bold,Margin=new Thickness(0,4,0,16)};
        DockPanel.SetDock(head,Dock.Top);panel.Children.Add(head);
        var tools=new Grid{Margin=new Thickness(0,0,0,14)};DockPanel.SetDock(tools,Dock.Top);panel.Children.Add(tools);
        var custom=new Button{Padding=new Thickness(13,6,13,6),HorizontalAlignment=HorizontalAlignment.Left,Style=(Style)win.FindResource(typeof(Button))};
        var clear=new Button{Content="清空",Background=ColorOf("#C7394F"),Foreground=Brushes.White,Padding=new Thickness(15,6,15,6),HorizontalAlignment=HorizontalAlignment.Right,Style=custom.Style};
        tools.Children.Add(custom);tools.Children.Add(clear);
        var space=new TextBlock{Foreground=ColorOf("#BEC9DC"),Margin=new Thickness(4,12,0,0)};
        DockPanel.SetDock(space,Dock.Bottom);panel.Children.Add(space);
        var rows=new StackPanel();
        panel.Children.Add(new ScrollViewer{Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var selected=new HashSet<EditArchive.Record>();
        var previews=new CancellationTokenSource();dialog.Closed+=(s,e)=>previews.Cancel();
        bool exiting=false,exited=false;
        dialog.Loaded+=(s,e)=>{
            double dist=Math.Min(260,Math.Max(80,dialog.ActualWidth*.32));
            slide.BeginAnimation(TranslateTransform.XProperty,new System.Windows.Media.Animation.DoubleAnimation(dist,0,TimeSpan.FromMilliseconds(180)){DecelerationRatio=.9});
            panel.BeginAnimation(UIElement.OpacityProperty,new System.Windows.Media.Animation.DoubleAnimation(0,1,TimeSpan.FromMilliseconds(150)));
        };
        dialog.Closing+=(s,e)=>{
            if(exited||Application.Current.Dispatcher.HasShutdownStarted)return;
            e.Cancel=true;if(exiting)return;exiting=true;panel.IsEnabled=false;
            double dist=Math.Min(260,Math.Max(80,dialog.ActualWidth*.32));
            var exit=new System.Windows.Media.Animation.DoubleAnimation(0,dist,TimeSpan.FromMilliseconds(135)){AccelerationRatio=.85};
            exit.Completed+=(sender,args)=>{exited=true;dialog.Close();};
            slide.BeginAnimation(TranslateTransform.XProperty,exit);
            panel.BeginAnimation(UIElement.OpacityProperty,new System.Windows.Media.Animation.DoubleAnimation(1,0,TimeSpan.FromMilliseconds(120)));
        };
        var data=archive.List();
        EditArchive.Record reopen=null;
        Action render=null;
        Action<IEnumerable<EditArchive.Record>,bool> remove=(entries,all)=>{
            var drop=entries.ToArray();
            string msg=all?"确认清空所有素材吗？":drop.Length==1?"确认删除这条素材吗？":"确认删除这些（"+drop.Length+"条）素材吗？";
            if(MessageBox.Show(dialog,msg,"剪辑记录",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            try{data=archive.Remove(drop);render();}catch(Exception e){MessageBox.Show(dialog,e.Message);}
        };
        clear.Click+=(s,e)=>remove(data,true);
        custom.Click+=(s,e)=>{
            var line=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(18,18,18,8)};
            line.Children.Add(new TextBlock{Text="最长保存天数：",VerticalAlignment=VerticalAlignment.Center});
            var value=new TextBox{Text=Math.Min(999,archive.Days).ToString(),Width=85,MaxLength=3,Padding=new Thickness(6,4,6,4)};
            line.Children.Add(value);line.Children.Add(new TextBlock{Text="  天",VerticalAlignment=VerticalAlignment.Center});
            var content=new StackPanel();content.Children.Add(line);
            var autoEdit=new CheckBox{Content="视频自动跳转编辑",IsChecked=archive.AutoEdit,VerticalContentAlignment=VerticalAlignment.Center,Margin=new Thickness(18,4,0,10)};
            content.Children.Add(autoEdit);
            content.Children.Add(new TextBlock{Text="从保存时算起，超期记录会自动清理。",Margin=new Thickness(18,0,18,12)});
            var ok=new Button{IsDefault=true,Content="确定",Width=80,Padding=new Thickness(8,5,8,5),Margin=new Thickness(0,0,18,16),HorizontalAlignment=HorizontalAlignment.Right};content.Children.Add(ok);
            var settings=new Window{Owner=dialog,Title="功能设置",Width=365,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=content};DarkWindowHelper.Attach(settings,false);
            ok.Click+=(sender,args)=>{
                try{
                    int days;if(!int.TryParse(value.Text,out days))throw new IOException("请输入保存天数");
                    archive.Days=days;archive.AutoEdit=autoEdit.IsChecked==true;data=archive.List();render();settings.DialogResult=true;
                }catch(Exception ex){MessageBox.Show(settings,ex.Message);}
            };
            value.SelectAll();settings.Loaded+=(sender,args)=>value.Focus();settings.ShowDialog();
        };
        render=()=>{
            space.Visibility=Visibility.Collapsed;
            previews.Cancel();previews=new CancellationTokenSource();rows.Children.Clear();selected.Clear();custom.Content="功能设置";clear.IsEnabled=data.Count>0;
            if(data.Count==0)rows.Children.Add(new TextBlock{Text="暂无记录，点“保存剪辑”后可在这里继续编辑。",Foreground=ColorOf("#C3CBDE"),Margin=new Thickness(4,28,0,0)});
            foreach(var record in data){
                var line=new DockPanel();
                var frame=new Border{Background=ColorOf("#35405A"),CornerRadius=new CornerRadius(9),Padding=new Thickness(14,12,14,12),Margin=new Thickness(0,0,6,8),Child=line};
                var check=new CheckBox{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,12,0)};
                var x=new Border{Child=new System.Windows.Shapes.Path{Data=Geometry.Parse("M1,1 L11,11 M1,11 L11,1"),Stroke=Brushes.White,StrokeThickness=1.6,Width=12,Height=12},Background=ColorOf("#BD4860"),CornerRadius=new CornerRadius(12),Height=24,Width=24,Cursor=Cursors.Hand,ToolTip="删除",Margin=new Thickness(0,0,14,0)};
                line.Children.Add(check);line.Children.Add(x);
                var thumb=new Image{Width=86,Height=57,Margin=new Thickness(0,0,12,0),Stretch=Stretch.Uniform,Cursor=Cursors.Hand};
                line.Children.Add(thumb);RecordPreview(thumb,record.FileName,previews.Token);
                thumb.MouseLeftButtonUp+=(s,e)=>{if(selected.Count>0)check.IsChecked=check.IsChecked!=true;else{reopen=record;dialog.Close();}};
                var desc=new StackPanel{Background=Brushes.Transparent,Cursor=Cursors.Hand};
                desc.Children.Add(new TextBlock{Text=record.Title,TextTrimming=TextTrimming.CharacterEllipsis,FontWeight=FontWeights.DemiBold});
                desc.Children.Add(new TextBlock{Text=record.Saved.ToString("yyyy-MM-dd  HH:mm:ss"),Foreground=ColorOf("#C4CBE1"),FontSize=12,Margin=new Thickness(0,5,0,0)});
                line.Children.Add(desc);rows.Children.Add(frame);
                check.Checked+=(s,e)=>{selected.Add(record);frame.Background=ColorOf("#565787");};
                check.Unchecked+=(s,e)=>{selected.Remove(record);frame.Background=ColorOf("#35405A");};
                x.MouseLeftButtonUp+=(s,e)=>{e.Handled=true;remove(selected.Count>1||selected.Contains(record)?selected.ToArray():new[]{record},false);};
                var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(470)};
                bool held=false;
                timer.Tick+=(s,e)=>{timer.Stop();if(desc.IsMouseOver&&Mouse.LeftButton==MouseButtonState.Pressed){held=true;check.IsChecked=check.IsChecked!=true;}};
                desc.MouseLeftButtonDown+=(s,e)=>{held=false;timer.Start();desc.CaptureMouse();e.Handled=true;};
                desc.LostMouseCapture+=(s,e)=>timer.Stop();
                desc.MouseLeftButtonUp+=(s,e)=>{
                    timer.Stop();bool hit=desc.IsMouseOver;desc.ReleaseMouseCapture();e.Handled=true;
                    if(held||!hit)return;
                    if(selected.Count>0)check.IsChecked=check.IsChecked!=true;
                    else{reopen=record;dialog.Close();}
                };
            }
        };
        render();
        dialog.ShowDialog();if(reopen==null)return;
        var saved=Project.Load(reopen.FileName);
        var temporary=new List<FileStream>();
        try{
            foreach(var f in EditArchive.Sources(saved).Where(archive.Owns).Distinct(StringComparer.OrdinalIgnoreCase))temporary.Add(File.OpenRead(f));
            if(!Confirm())return;
            Reset(saved,null);
        }finally{foreach(var f in temporary)f.Dispose();}
        T("status").Text="已恢复剪辑  ·  "+reopen.Title;
    }
    readonly EditArchive archive=new EditArchive();
    readonly List<FileStream> leases=new List<FileStream>();
    string[] keys={"mp4","gif","raw"},documents=new string[0];
    string kind="media";
    bool switching,formatTouched,mediaEdited;
    CancellationTokenSource estimating,showing;
    string Output {get{int i=C("format").SelectedIndex;return i<0||i>=keys.Length?"raw":keys[i];}}
    bool Editing {get{return Output=="mp4"||Output=="gif";}}
    string[] InputFiles(){return kind=="media"?project.Clips.Select(c=>c.FileName).ToArray():documents;}
    void Visible(string name,bool value){
        var item=Get<UIElement>(name);var state=value?Visibility.Visible:Visibility.Collapsed;
        if(item.Visibility!=state)item.Visibility=state;
    }
    void ChooseOutput(string key,bool learn=false){
        var files=InputFiles();
        string[] choices=Routes.Choices(kind,project.Clips);
        if(learn){
            string guess=archive.Habit(EditArchive.TypeOf(files));
            if(guess!=null&&choices.Contains(guess)&&(archive.AutoEdit||guess!="mp4"&&guess!="gif"||project.Clips.All(c=>c.Photo)))key=guess;
        }
        if(!choices.Contains(key))key=kind=="media"&&project.Clips.Any(c=>!c.Photo)?"mp4":"raw";
        bool old=updating;updating=switching=true;
        try{
            keys=choices;
            var labels=keys.Select(k=>k=="raw"&&files.Length>0?"原格式"+(files.Select(Routes.Format).Distinct().Take(2).Count()==1?"  ·  "+Routes.Format(files[0]).ToUpperInvariant():"（逐个导出）"):Routes.Label(k)).ToArray();
            C("format").ItemsSource=labels;C("format").SelectedIndex=Array.IndexOf(keys,key);
            C("stillTier").SelectedIndex=kind=="pdf"&&key=="pdf"?1:5;
            Get<TextBox>("targetMb").Text="";Get<TextBox>("customEdge").Clear();
            if(kind=="media")SizeMenu(true,project.Edge>0?6:project.Size==5?1:project.Size>0?project.Size+1:0,project.Target>0&&!project.AdjustedCap);SizeMenu(false,0);S("imageQuality").Value=95;
        }finally{updating=old;switching=false;}
        ChangeMode();
    }
    void RemoveFiles(){
        if(job!=null||items.SelectedItems.Count==0||Editing)return;
        var indices=items.SelectedItems.Cast<object>().Select(item=>items.Items.IndexOf(item)).OrderByDescending(i=>i).ToArray();
        if(kind!="media"){
            var paths=documents.Where((f,i)=>!indices.Contains(i)).ToArray();
            if(paths.Length==0){Reset(new Project(),null);return;}
            documents=new string[0];DocumentsIn(paths,kind);return;
        }
        var removed=new HashSet<string>(indices.Select(i=>library[i].FileName),StringComparer.OrdinalIgnoreCase);
        if(mediaEdited&&MessageBox.Show(win,"移除这些素材及其时间轴片段？","移出列表",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        bool reset=project.Clips.All(c=>removed.Contains(c.FileName));
        if(reset){Reset(new Project(),null);return;}
        string selected=Output;
        if(mediaEdited)Remember();else{undo.Clear();redo.Clear();}
        project.Clips.RemoveAll(c=>removed.Contains(c.FileName));
        foreach(int i in indices){library.RemoveAt(i);items.Items.RemoveAt(i);}
        if(items.Items.Count>0)items.SelectedIndex=0;
        Refresh(0,0);ChooseOutput(selected);Inspector();Options();
    }
    readonly List<int> pictureIds=new List<int>(),movieIds=new List<int>();
    int ModeId(bool video){
        var list=video?movieIds:pictureIds;
        int i=C(video?"size":"imageEdge").SelectedIndex;
        return i>=0&&i<list.Count?list[i]:0;
    }
    void SizeMenu(bool video,int selected,bool automatic=false){
        bool old=updating;updating=true;
        try{
            var ids=video?movieIds:pictureIds;ids.Clear();
            var labels=new List<string>();var dims=project.Clips.Select(c=>new[]{video?c.OutW:c.W,video?c.OutH:c.H}).ToList();
            bool even=video&&Output=="mp4";
            for(int id=0;id<=5;id++){
                if(id>0&&dims.Any(d=>!Resolution.Offer(d[0],d[1],id)))continue;
                var sizes=dims.Select(d=>Resolution.Label(d[0],d[1],id,video,even)).Distinct().Take(2).ToArray();
                if(id==0)labels.Add(sizes.Length==1?sizes[0]+"（最大）":"原始尺寸");
                else if(sizes.Length==1)labels.Add(sizes[0]);
                else{
                    bool vertical=dims.Count>0&&dims.All(d=>d[0]<d[1]);
                    int w=Resolution.Long[id],h=Resolution.Short[id];
                    labels.Add((vertical?h:w)+"×"+(vertical?w:h)+" 以内"+(dims.Any(d=>d[0]<d[1])&&!vertical?"（随素材方向）":""));
                }
                ids.Add(id);
            }
            labels.Add(video?"自定义":"自定义长边");ids.Add(6);
            if(automatic){labels.Add("自适应");ids.Add(7);selected=7;}
            var combo=C(video?"size":"imageEdge");combo.ItemsSource=labels;combo.SelectedIndex=Math.Max(0,ids.IndexOf(selected));
        }finally{updating=old;}
    }
    int ManualEdge(){
        int n=ModeId(false);if(n<6)return -n;
        int edge;if(!int.TryParse(Get<TextBox>("customEdge").Text,out edge)||edge<1||edge>16384)throw new IOException("自定义长边请输入 1 至 16384 像素");
        return edge;
    }
    void ChangeMode(){
        if(switching)return;
        bool editing=Editing&&Active!=null,video=Output=="mp4";
        bool files=kind!="media"||Active!=null;
        stage.IsHitTestVisible=editing;if(!editing&&viewZoom!=1)ZoomPreview(1);
        if(!editing&&playing)Pause();
        if(!editing&&expanded)Expand();
        Visible("playbar",editing);Visible("editing",editing);Visible("timelineArea",editing);Visible("parameters",editing);
        Visible("removeFile",!editing&&files);Visible("append",editing);Visible("save",editing);Visible("filePane",kind!="media");
        Visible("empty",!files);Visible("filesOptions",!editing);
        Visible("audioRow",video&&Active!=null&&Active.Audio&&!Active.Detached);
        Visible("musicRows",video);Visible("poster",video);Visible("detach",video);Visible("recordVoice",video);
        Get<System.Windows.Controls.Primitives.UniformGrid>("layersRow").Columns=video?3:2;
        bool sameCategory=Output=="raw"||(video&&project.Clips.Count>0&&project.Clips.All(c=>!c.Photo&&!c.Gif))||(Output=="gif"&&project.Clips.Count>0&&project.Clips.All(c=>Routes.Format(c.FileName)=="gif"))||(Output=="pdf"&&kind=="pdf");
        Check("separate").Content=sameCategory?"批量导出":"批量转换";
        Visible("separate",editing||Output=="pdf"&&kind=="media"&&project.Clips.Count>1);
        Visible("quality",video);Visible("forever",!video);
        Get<Grid>("shell").RowDefinitions[2].Height=new GridLength(editing?188:0);
        B("export").IsEnabled=files&&job==null;B("save").IsEnabled=editing&&job==null;
        C("format").IsEnabled=files&&job==null;
        B("collage").IsEnabled=job==null&&kind=="media";
        if(!files){
            T("filesNote").Text="添加文件后，在这里选择输出格式。";
            T("fileDetails").Text="";T("estimate").Text="";Visible("stillRow",false);Visible("dpiRow",false);Visible("manualPicture",false);
        }
        if(kind!="media")T("libTitle").Text="素材  ·  "+documents.Length;
    }
    string Effective(string key,string path){
        if(key!="raw")return key;
        string x=Routes.Format(path);
        return kind=="pdf"?"pdf":kind=="media"&&StillExport.Supports("."+x)?x:"raw";
    }
    void Options(){
        if(updating||switching)return;
        estimating?.Cancel();estimating=null;
        if(Editing||kind=="media"&&Active==null)return;
        var files=InputFiles();if(files.Length==0)return;
        string option=Output,first=files[0],key=Effective(option,first);
        bool pdf=kind=="pdf",pages=pdf&&Routes.In(Routes.Still,key);
        bool plan=pdf&&key=="pdf"||StillExport.Supports(Routes.Suffix(key))&&files.All(f=>Effective(option,f)==key);
        int tier=C("stillTier").SelectedIndex;
        bool manual=kind=="media"&&plan&&tier==5;
        Visible("manualPicture",manual);Visible("customEdge",manual&&ModeId(false)==6);
        Visible("stillQuality",manual&&option!="raw"&&(key=="jpg"||key=="webpl"));
        T("imageQText").Text="图片质量  "+(int)S("imageQuality").Value+"%";
        Visible("stillRow",plan);Visible("limitRow",plan&&tier==4);Visible("dpiRow",pages);
        T("limitTitle").Text=pages?"每页图片大小上限（M）":"每个文件大小上限（M）";
        T("filesNote").Text=pages?"每页生成一张图片，按页码顺序保存。":
            pdf&&key=="pdf"?"保留 PDF 格式。可压缩内嵌图像，保留可选文字。":
            pdf?"从 PDF 提取正文。扫描件没有文字层时，请改选图片格式。":
            kind=="media"&&option=="pdf"?"按导入顺序生成多页 PDF。勾选批量转换可每张单独保存。":
            option=="raw"?"按原格式逐个保存。未调整大小时直接复制原文件。":
            kind=="media"&&Routes.In(Routes.Still,key)?"每个素材输出一张图片。GIF 取首帧。":
            kind=="text"?"按正文转换，复杂版式可能改变。":"逐个转换源文件。";
        if(kind=="media"&&project.Clips.Any(c=>!c.Intact||project.Layers||project.Tracks.Count>0||!string.IsNullOrEmpty(project.Music)))
            T("filesNote").Text+="\n此格式使用源素材。切回 MP4 或 GIF 可继续导出剪辑。";
        T("fileDetails").Text=(files.Length>1?"共 "+files.Length+" 个文件，参数逐个应用。\n":"")+
            (key=="jpg"?"透明区域将填为白色。":key=="webp"||key=="png"?"无损编码。缩小尺寸仍会减少细节。":key=="avif"||key=="jp2"?"此格式按不透明 RGB 画面输出。":key=="ico"?"同一图标包含 16、32、48、64、128、256 像素。":"")+
            (pages?"\n超大页自动限制为约 3200 万像素。":"");
        T("estimate").Text="";
        if(!plan)return;
        var hint=T("stillHint");hint.Foreground=ColorOf("#98EBD9");
        if(tier==4){
            try{long bytes=ParseMb(Get<TextBox>("targetMb"));hint.Text="上限 "+Mb(bytes)+"，导出时按实际大小校验。";}
            catch{hint.Text="请输入大小，例如 0.5 或 2。";}
            return;
        }
        if(tier<0)return;
        if(pages){hint.Text="按选定分辨率逐页处理。";return;}
        int edge=0,quality=0;
        if(manual){
            try{edge=ManualEdge();}catch{hint.Text="输入最长边像素数，保持比例，不放大。";return;}
            if(edge>0&&project.Clips.Any(c=>edge>Math.Max(c.W,c.H)))T("status").Text="自定义长边超过素材尺寸，超出部分按原尺寸处理。";
            if(option!="raw"&&(key=="jpg"||key=="webpl"))quality=(int)S("imageQuality").Value;
        }
        if(tier==5&&option=="raw"&&edge==0){hint.Text="保留原始文件";return;}
        hint.Text="正在估算…";
        EstimateFile(first,key,tier,pdf,files.Length,edge,quality);
    }
    async void EstimateFile(string file,string key,int tier,bool pdf,int count,int edge,int quality){
        var handle=estimating=new CancellationTokenSource();var ct=handle.Token;
        try{
            await Task.Delay(180,ct);
            string value=await Task.Run(()=>{
                if(!pdf)return StillExport.Preview(file,Routes.Suffix(key),tier,ct,key=="webpl",edge,quality);
                if(tier==5)return "原文件 "+Mb(new FileInfo(file).Length);
                var profile=Documents.PdfInfo(file);
                return "预计 "+Mb(profile.Preset(tier))+"  ·  "+(profile.Vector?"以文字或矢量为主":"按内嵌图片调整");
            },ct);
            if(!closing&&!ct.IsCancellationRequested)T("stillHint").Text=(count>1?"首个文件参考\n":"")+value;
        }catch(OperationCanceledException){}catch{if(!ct.IsCancellationRequested&&!closing)T("stillHint").Text="暂时无法估算";}
        finally{if(estimating==handle)estimating=null;handle.Dispose();}
    }
    async void ShowDocument(){
        showing?.Cancel();showing=null;
        if(kind=="media"||items.SelectedIndex<0||items.SelectedIndex>=documents.Length)return;
        string path=documents[items.SelectedIndex];
        Get<Image>("filePage").Source=null;T("fileKind").Text=Routes.Format(path).ToUpperInvariant();
        T("fileInfo").Text=Path.GetFileName(path);
        if(kind!="pdf")return;
        var handle=showing=new CancellationTokenSource();var ct=handle.Token;
        try{
            int pages=0;
            byte[] bytes=await Task.Run(()=>{
                string f=Path.Combine(Path.GetTempPath(),"fc-"+Guid.NewGuid().ToString("N")+".bmp");
                try{
                    PdfPages.Visit(path,ct,(page,i,n)=>{pages=n;PdfPages.Bitmap(page,84,f,ct);},1);
                    return File.ReadAllBytes(f);
                }finally{File.Delete(f);}
            },ct);
            if(!closing&&!ct.IsCancellationRequested){
                Get<Image>("filePage").Source=ReadPhoto(bytes);T("fileKind").Text="";
                T("fileInfo").Text=Path.GetFileName(path)+"   ·   共 "+pages+" 页";
            }
        }catch(Exception){if(!ct.IsCancellationRequested&&!closing)T("fileInfo").Text+="  ·  无法预览";}
        finally{if(showing==handle)showing=null;handle.Dispose();}
    }
    readonly Dictionary<string,string> metaCache=new Dictionary<string,string>();
    async void Metadata(string path,string type,TextBlock label){
        try{
            string key=path+"|"+File.GetLastWriteTimeUtc(path).Ticks;string info;
            if(!metaCache.TryGetValue(key,out info)){
                await thumbWorkers.WaitAsync();
                try{
                    info=await Task.Run(()=>{
                        string text=Mb(new FileInfo(path).Length);
                        if(type=="pdf")using(var doc=PdfSharp.Pdf.IO.PdfReader.Open(path,PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import))text+="   "+doc.PageCount+" 页";
                        if(type=="audio"){
                            string log=Engine.Run(Engine.Input(path),CancellationToken.None,null,1,true);
                            text+="   "+Regex.Match(log,@"[0-9]+ Hz").Value+"   "+Regex.Match(log,@"Duration: ([0-9:.]+)").Groups[1].Value;
                        }
                        return text;
                    });if(metaCache.Count>512)metaCache.Clear();metaCache[key]=info;
                }finally{thumbWorkers.Release();}
            }
            label.Text=info;
        }catch(Exception){label.Text="信息暂不可用";}
    }
    void DocumentsIn(string[] paths,string type){
        bool append=kind==type;
        var next=(append?documents.Concat(paths):paths).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if(!append&&(!Confirm()))return;
        string choice=append?Output:"raw";
        if(!append)Reset(new Project(),null);
        kind=type;documents=next;items.Items.Clear();
        foreach(string path in next){
            var card=new StackPanel{ToolTip=path};card.Children.Add(new TextBlock{Text=Path.GetFileName(path),TextTrimming=TextTrimming.CharacterEllipsis,Padding=new Thickness(4)});
            var label=new TextBlock{FontSize=12,Foreground=ColorOf("#C4CBE1"),Margin=new Thickness(4,1,4,4),TextWrapping=TextWrapping.Wrap};
            card.Children.Add(label);items.Items.Add(card);Metadata(path,type,label);
        }
        items.SelectedIndex=0;ChooseOutput(choice,!append);Inspector();Options();
        T("status").Text="已导入 "+next.Length+" 个文件";
    }
    async void FileExport(){
        if(job!=null)return;
        try{
            var inputs=InputFiles();if(inputs.Length==0)return;
            string option=Output,mode=kind;
            bool zip=Flag("zip"),pages=mode=="pdf"&&Routes.In(Routes.Still,option);
            bool merged=mode=="media"&&option=="pdf"&&!Flag("separate");
            int tier=Get<StackPanel>("stillRow").Visibility==Visibility.Visible?C("stillTier").SelectedIndex:5;
            int edge=Get<StackPanel>("manualPicture").Visibility==Visibility.Visible?ManualEdge():0;
            int quality=tier==5&&mode=="media"&&(option=="jpg"||option=="webpl")?(int)S("imageQuality").Value:0;
            long cap=tier==4?ParseMb(Get<TextBox>("targetMb")):0;
            int dpi=new[]{96,144,200,300}[Math.Max(0,C("dpi").SelectedIndex)];
            bool multi=pages||inputs.Length>1&&!merged;
            string ext=option=="raw"?Path.GetExtension(inputs[0]):Routes.Suffix(option);
            string suffix=zip?".zip":ext;
            string[] labels=mode=="media"?project.Clips.Select(c=>Path.GetFileNameWithoutExtension(c.OriginalName??c.FileName)).ToArray():inputs.Select(Path.GetFileNameWithoutExtension).ToArray();
            var d=new SaveFileDialog{Title=multi&&!zip?"选择保存目录，按原文件名逐个导出":"导出",Filter=suffix.TrimStart('.').ToUpperInvariant()+"|*"+suffix,
                FileName=labels[0]+"_转换",OverwritePrompt=!multi||zip};
            if(d.ShowDialog(win)!=true)return;
            string dest=SelectedPath(d.FileName,suffix);if(dest==null)return;
            if(inputs.Contains(dest,StringComparer.OrdinalIgnoreCase)||archive.Owns(dest))throw new IOException("为保护素材，请换一个保存位置");
            string folder=Path.GetDirectoryName(dest),stem=Path.GetFileNameWithoutExtension(dest);
            string temp=Path.Combine(Path.GetTempPath(),"fc-files-"+Guid.NewGuid().ToString("N"));
            var outputs=new List<string>();long bytes=0;
            estimating?.Cancel();
            await Work("正在转换",(ct,pr)=>{
                Directory.CreateDirectory(temp);
                string where=zip?temp:folder;
                try{
                    if(merged){
                        string pdf=zip?Path.Combine(where,stem+".pdf"):dest;
                        Routes.PdfImages(inputs,pdf,ct);outputs.Add(pdf);
                    }else if(!pages&&inputs.Length>1){
                        var targets=new string[inputs.Length];
                        var reserved=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        for(int index=0;index<inputs.Length;index++){
                            string prefix=labels[index];
                            string extension=option=="raw"?Path.GetExtension(inputs[index]):ext;
                            string path=Unused(where,prefix,extension);
                            int seq=1;
                            while(!reserved.Add(path)){
                                path=Unused(where,prefix+"_"+(seq++),extension);
                            }
                            targets[index]=path;
                        }
                        int workers=mode=="pdf"?Math.Max(1,Math.Min(2,Environment.ProcessorCount)):Math.Max(2,Math.Min(4,Environment.ProcessorCount));
                        int doneCount=0;
                        Parallel.For(0,inputs.Length,new ParallelOptions{CancellationToken=ct,MaxDegreeOfParallelism=workers},index=>{
                            ct.ThrowIfCancellationRequested();
                            string src=inputs[index];
                            string path=targets[index];
                            string key=Effective(option,src);
                            if(option=="raw"&&tier==5&&edge==0||mode=="pdf"&&key=="pdf"&&tier==5)Original(src,path,ct);
                            else if(mode=="pdf"&&key=="pdf"){
                                var info=Documents.PdfInfo(src);
                                long limit=tier==4?cap:info.Preset(tier);
                                Documents.CompressPdf(src,path,info.Edge(limit),new[]{13,8,5,3,6}[tier],limit,ct,info.Scan);
                            }else if(Routes.In(Routes.Still,key))Routes.Picture(src,path,key,tier,cap,ct,edge,quality);
                            else Engine.ConvertOne(src,path,ct);
                            pr((double)Interlocked.Increment(ref doneCount)/inputs.Length);
                        });
                        outputs.AddRange(targets);
                    }else for(int index=0;index<inputs.Length;index++){
                        ct.ThrowIfCancellationRequested();
                        string src=inputs[index];
                        string prefix=inputs.Length==1?stem:labels[index];
                        string extension=option=="raw"?Path.GetExtension(src):ext;
                        if(pages){
                            string scratch=Path.Combine(temp,Guid.NewGuid().ToString("N")+".bmp");
                            PdfPages.Visit(src,ct,(page,i,n)=>{
                                PdfPages.Bitmap(page,dpi,scratch,ct);
                                string output=Unused(where,prefix+"_"+(i+1).ToString("D4"),extension);
                                Routes.Picture(scratch,output,option,tier,cap,ct);
                                outputs.Add(output);pr((index+(i+1d)/n)/inputs.Length);
                            });
                            File.Delete(scratch);continue;
                        }
                        string path=zip||multi?Unused(where,prefix,extension):dest;
                        string key=Effective(option,src);
                        if(option=="raw"&&tier==5&&edge==0||mode=="pdf"&&key=="pdf"&&tier==5)Original(src,path,ct);
                        else if(mode=="pdf"&&key=="pdf"){
                            var info=Documents.PdfInfo(src);
                            long limit=tier==4?cap:info.Preset(tier);
                            Documents.CompressPdf(src,path,info.Edge(limit),new[]{13,8,5,3,6}[tier],limit,ct,info.Scan);
                        }else if(Routes.In(Routes.Still,key))Routes.Picture(src,path,key,tier,cap,ct,edge,quality);
                        else Engine.ConvertOne(src,path,ct);
                        outputs.Add(path);pr((index+1d)/inputs.Length);
                    }
                    if(zip){Engine.ZipFiles(outputs,dest,ct);bytes=new FileInfo(dest).Length;}
                    else bytes=outputs.Sum(x=>new FileInfo(x).Length);
                }finally{Directory.Delete(temp,true);}
            },()=>{
                archive.Habit(EditArchive.TypeOf(inputs),option);
                T("status").Text="已导出 "+outputs.Count+" 个文件  ·  "+Mb(bytes)+"  ·  "+(multi&&!zip?folder:dest);
            });
        }catch(Exception ex){Error(ex);}
    }

    bool Confirm(){
        if(job!=null&&MessageBox.Show(win,"停止当前任务？","格式转换器",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return false;
        if(!dirty||project.Clips.Count==0||!Editing&&!mediaEdited)return true;
        var r=MessageBox.Show(win,"保存本次剪辑？","格式转换器",MessageBoxButton.YesNoCancel);
        return r==MessageBoxResult.No||(r==MessageBoxResult.Yes&&Save());
    }
    bool SaveAs(){
        if(Active==null)return true;
        try{
            CommitSpotEdit();ReadOptions();var d=new SaveFileDialog{Filter="剪辑项目|*.fcproj",FileName=projectPath??"剪辑.fcproj"};
            if(d.ShowDialog(win)!=true)return false;
            string path=SelectedPath(d.FileName,".fcproj");if(path==null)return false;project.Save(path);projectPath=path;dirty=false;T("status").Text="项目已保存  ·  "+path;return true;
        }catch(Exception e){Error(e);return false;}
    }
    void Reset(Project p,string path){
        if(viewZoom!=1)ZoomPreview(1);Protect(p);estimating?.Cancel();showing?.Cancel();
        documents=new string[0];kind="media";formatTouched=false;mediaEdited=false;
        Get<Image>("filePage").Source=null;
        Pause();StopFrames();ClearPip();photos.Clear();pipFallback.Clear();failed.Clear();
        player.Close();source=bgm=null;bg.Close();current=-1;ClearVisualScope();
        spotBefore=null;spotChanged=false;project=p;projectPath=path;undo.Clear();redo.Clear();library.Clear();items.Items.Clear();
        updating=true;
        foreach(var c in p.Clips.GroupBy(x=>x.FileName).Select(x=>x.First())){
            var original=new Clip{W=c.W,H=c.H,Fps=c.Fps,Original=c.Original,Length=c.Original,Photo=c.Photo,Gif=c.Gif,H264=c.H264,Audio=c.Audio,FileName=c.FileName,OriginalName=c.OriginalName};
            LibraryAdd(original);
        }
        if(p.Pip!=null)LibraryAdd(p.Pip.Source.Clone());
        updating=true;
        ChooseOutput(p.AsGif?"gif":"mp4");
        if(p.Target>0&&!p.AdjustedCap)SetAdaptiveOptions();else SetManualOptions();
        C("quality").SelectedIndex=p.Quality;
        C("times").Text=p.Repeat.ToString();Check("forever").IsChecked=p.Forever;
        updating=false;dirty=false;Refresh(p.Clips.Count>0?Math.Min(Math.Max(0,p.SelectedClip),p.Clips.Count-1):-1,double.IsNaN(p.Playhead)?0:p.Playhead);T("status").Text=path??"就绪";
    }
    void Open(){var d=new OpenFileDialog{Filter="剪辑项目|*.fcproj"};if(d.ShowDialog(win)==true)Accept(d.FileNames);}
    void AddMenu(){
        if(job!=null)return;Pause();
        var m=new ContextMenu();var a=new MenuItem{Header="从已添加的素材导入",IsEnabled=items.SelectedItems.Count>0};
        a.Click+=(s,e)=>AppendSelected();m.Items.Add(a);var b=new MenuItem{Header="从电脑导入"};b.Click+=(s,e)=>Import();m.Items.Add(b);
        if(Active!=null){if(Output=="mp4")MenuAction(m,"封面",Poster);MenuAction(m,"重叠（画中画）",PipMenu);MenuAction(m,"字幕",Subtitles);}
        m.IsOpen=true;
    }
    void Import(){
        if(job!=null)return;Pause();
        var d=new OpenFileDialog{Multiselect=true,Filter="可导入的文件|*.pdf;*.mp3;*.wav;*.m4a;*.flac;*.opus;*.aac;*.ogg;*.wma;*.txt;*.docx;*.odt;*.md;*.csv;*.html;*.ico;*.tga;*.ppm;*.pgm;*.pbm;*.pam;*.mp4;*.mov;*.avi;*.mkv;*.webm;*.m4v;*.ts;*.wmv;*.flv;*.gif;*.jpeg;*.jpg;*.png;*.webp;*.bmp;*.tif;*.tiff;*.avif;*.heic|所有文件|*.*"};
        if(d.ShowDialog(win)==true)Accept(d.FileNames);
    }
    void LibraryAdd(Clip c){
        if(library.Any(x=>Same(x.FileName,c.FileName)))return;
        library.Add(c);var panel=new StackPanel{ToolTip=c.FileName};
        panel.Children.Add(new TextBlock{Text=c.OriginalName??EditArchive.Display(c.FileName),TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(5,1,4,3)});
        panel.Children.Add(new TextBlock{Text=(c.Photo?"图片":c.Gif?"GIF":"视频")+"    "+c.W+" × "+c.H+(c.Photo?"":"   "+c.Fps.ToString("0.##",Engine.Inv)+" FPS   "+Time(c.Original))+"   "+(File.Exists(c.FileName)?Mb(new FileInfo(c.FileName).Length):""),TextWrapping=TextWrapping.Wrap,
            Foreground=ColorOf("#ACADC3"),FontSize=11,Margin=new Thickness(5,1,4,1)});
        items.Items.Add(panel);items.SelectedIndex=items.Items.Count-1;
    }
    void AppendSelected(){
        if(job!=null||kind!="media"||!Editing)return;Pause();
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
        foreach(string n in new[]{"records","save","open","fresh","batch","photoEdit","collage","idCard","docScan","export","import","add","frame"})B(n).IsEnabled=false;
        C("format").IsEnabled=false;Get<StackPanel>("filesOptions").IsEnabled=false;
        var updates=new Progress<double>(x=>{if(!closing&&job!=null&&job.Token==token&&!token.IsCancellationRequested)bar.Value=x;});
        try{
            await Task.Run(()=>f(token,((IProgress<double>)updates).Report),token);
            if(!closing){token.ThrowIfCancellationRequested();end();}
        }catch(OperationCanceledException){if(!closing)T("status").Text="已取消";}
        catch(Exception e){if(!closing){T("status").Text="未完成";Error(e);}}
        finally{
            job.Dispose();job=null;if(closing){allowClose=true;_ = win.Dispatcher.BeginInvoke(new Action(win.Close));}bar.Visibility=B("cancel").Visibility=Visibility.Collapsed;
            foreach(string n in new[]{"records","open","fresh","batch","photoEdit","collage","idCard","docScan","import","add"})B(n).IsEnabled=true;
            Get<StackPanel>("filesOptions").IsEnabled=true;Inspector();
        }
    }
    async void Accept(string[] paths,Dictionary<string,string> names=null){
        if(job!=null||paths.Length==0)return;
        if(paths.Length==1&&Same(Path.GetExtension(paths[0]),".fcproj")){
            if(!Confirm())return;Project p=null;
            await Work("读取项目",(ct,pr)=>p=Project.Load(paths[0]),()=>Reset(p,paths[0]));return;
        }
        string[] kinds=paths.Select(Routes.Kind).Distinct().ToArray();
        if(kinds.Length!=1){MessageBox.Show(win,"请分别导入图片与视频、PDF、文档或音频。不同种类的文件可使用批量转换。");return;}
        if(kinds[0]!="media"){Guard(()=>DocumentsIn(paths,kinds[0]));return;}
        if(kind!="media")Reset(new Project(),null);
        bool fresh=project.Clips.Count==0;
        string previous=Output;
        Pause();double insertAt=Editing?Global:project.VideoDuration;
        var results=new Clip[paths.Length];var errors=new string[paths.Length];int done=0;
        var cache=library.GroupBy(c=>c.FileName,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.First(),StringComparer.OrdinalIgnoreCase);
        await Work("读取素材",(ct,pr)=>{
            Parallel.For(0,paths.Length,new ParallelOptions{MaxDegreeOfParallelism=Math.Max(2,Math.Min(6,Environment.ProcessorCount)),CancellationToken=ct},i=>{
                try{
                    Clip value;results[i]=cache.TryGetValue(paths[i],out value)?value:Engine.Probe(Path.GetFullPath(paths[i]),ct);string dn;if(names!=null&&results[i]!=null&&names.TryGetValue(paths[i],out dn))results[i].OriginalName=dn;
                }catch(Exception ex){ct.ThrowIfCancellationRequested();errors[i]=Path.GetFileName(paths[i])+"  "+ex.Message;}
                pr((double)Interlocked.Increment(ref done)/paths.Length);
            });
        },()=>{
            var ok=results.Where(x=>x!=null).ToList();
            if(ok.Count>0){
                InsertSources(ok,insertAt);
                bool photos=project.Clips.All(x=>x.Photo);
                string fallback=photos||!archive.AutoEdit?"raw":project.Clips.All(x=>x.Gif)?"gif":"mp4";
                ChooseOutput(fresh||!formatTouched&&!Editing&&!photos?fallback:previous,fresh);
                if(fresh&&!Editing)dirty=false;
                if(fresh&&Editing)mediaEdited=true;
                Inspector();Options();
            }
            T("status").Text="已导入 "+ok.Count+" 个素材";
            if(ok.Count!=paths.Length)MessageBox.Show(win,string.Join("\n",errors.Where(x=>x!=null).Take(8)),"未导入的文件");
        });
    }
    string SelectedPath(string proposed,string extension){
        string target=Path.ChangeExtension(proposed,extension);
        if(!Same(proposed,target)&&File.Exists(target)&&MessageBox.Show(win,"替换已有文件？\n"+target,"格式转换器",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return null;
        if(archive.Owns(target)||Same(Path.GetDirectoryName(target),archive.Root)||project.Tracks.Any(t=>Same(t.File,target))||library.Any(c=>Same(c.FileName,target))||Same(target,project.Music)||(project.Pip!=null&&Same(target,project.Pip.Source.FileName))){
            MessageBox.Show(win,"为保护源文件，请选择其他名称。","格式转换器");return null;
        }
        return target;
    }
    StillExport ChooseStill(string[] files,string ext){
        var form=Form();
        var choice=PlanChoice(form,"按文件大小自适应  ·  "+ext.Substring(1).ToUpperInvariant()+"  ·  "+files.Length+" 张",
            new[]{"精简","一般","清晰","极致","自定义","原始尺寸（不使用自适应）"},5);
        var label=new TextBlock{Text="每张图片的大小上限（M）",Margin=new Thickness(0,10,0,4)};
        var input=new TextBox{Padding=new Thickness(6)};
        form.Children.Add(label);form.Children.Add(input);
        var hint=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,10,0,6),Foreground=Brushes.DimGray};
        form.Children.Add(hint);
        var note=ext==".jpg"?"JPEG 会将透明区域填为白色。":"无损编码；分辨率缩小仍会损失细节。";
        form.Children.Add(new TextBlock{TextWrapping=TextWrapping.Wrap,Text=note,Foreground=Brushes.DimGray,Margin=new Thickness(0,0,0,8)});
        CancellationTokenSource previous=null;
        Action show=async ()=>{
            previous?.Cancel();
            int tier=choice.SelectedIndex;
            input.Visibility=label.Visibility=tier==4?Visibility.Visible:Visibility.Collapsed;
            if(tier<0||tier==4){hint.Text="从原图多次试编码，以实际文件大小为准。";return;}
            var current=previous=new CancellationTokenSource();
            hint.Text="正在按输出格式估算…";
            try{
                await Task.Delay(150,current.Token);
                string info=await Task.Run(()=>StillExport.Preview(files[0],ext,tier,current.Token),current.Token);
                if(!current.IsCancellationRequested)hint.Text=(files.Length==1?"":"首张参考，导出时逐张计算\n")+info;
            }catch(OperationCanceledException){}
            catch(Exception){if(!current.IsCancellationRequested)hint.Text="暂时无法估算，仍可尝试导出。";}
            finally{if(previous==current)previous=null;current.Dispose();}
        };
        var values=new StillExport();
        var dlg=Dialog("图片转换",form,()=>{
            values.Tier=choice.SelectedIndex;values.Limit=values.Tier==4?ParseMb(input):0;
        },null,"开始转换");
        choice.SelectionChanged+=(s,e)=>show();dlg.Closed+=(s,e)=>previous?.Cancel();show();
        return dlg.ShowDialog()==true?values:null;
    }
    async void Batch(){
        var d=new OpenFileDialog{Title="选择批量转换的源文件",Multiselect=true,Filter="所有文件|*.*"};
        if(d.ShowDialog(win)!=true)return;
        if(d.FileNames.All(x=>Same(Path.GetExtension(x),".pdf"))){
            Accept(d.FileNames);return;
        }
        if(d.FileNames.Select(Routes.Kind).Distinct().Count()==1&&
            (d.FileNames.All(StillExport.Image)||Routes.Kind(d.FileNames[0])=="audio"||Routes.Kind(d.FileNames[0])=="text"&&!d.FileNames.Any(f=>Routes.In("vtt srt",Routes.Format(f))))){
            if(kind=="media"&&Active!=null){if(!Confirm())return;Reset(new Project(),null);}
            Accept(d.FileNames);return;
        }
        string[] exts="原格式 png jpg webp bmp tiff tga ppm mp3 m4a flac wav opus mp4 gif mkv srt vtt txt html docx pdf".Split(' ');
        var o=new SaveFileDialog{Title="选择输出格式和位置，多个文件会保留原名",FileName=Path.GetFileNameWithoutExtension(d.FileName)+"_转换",
            FilterIndex=Math.Max(1,Array.IndexOf(exts,Output=="raw"?"原格式":Output)+1),Filter=string.Join("|",exts.Select(x=>(x=="pdf"?"PDF":x.ToUpperInvariant())+"|*."+(x=="原格式"?"*":x)))};
        if(o.ShowDialog(win)!=true)return;
        string ext="."+exts[o.FilterIndex-1];
        bool pack=Flag("zip"),raw=o.FilterIndex==1;
        string archive=null;
        if(pack){
            archive=SelectedPath(o.FileName,".zip");
            if(archive==null)return;
            if(d.FileNames.Any(f=>Same(f,archive))){Error(new IOException("不能覆盖源文件"));return;}
        }
        StillExport picture=null;
        if(!raw&&StillExport.Supports(ext)&&d.FileNames.All(StillExport.Image)){
            picture=ChooseStill(d.FileNames,ext);if(picture==null)return;
        }
        Project options=null;
        if(!raw&&(ext==".mp4"||ext==".gif")){
            try{ReadOptions();}catch(Exception ex){Error(ex);return;}
            options=new Project{AsGif=ext==".gif",Edge=project.Edge,FrameRate=project.FrameRate,Bitrate=project.Bitrate,
                Quality=project.Quality,Repeat=project.Repeat,Size=project.Size,Forever=project.Forever,Target=project.Target,AdaptiveTier=project.AdaptiveTier,OriginalTier=project.OriginalTier,AdjustedCap=project.AdjustedCap};
        }
        string work=pack?Path.Combine(Path.GetTempPath(),"fc-files-"+Guid.NewGuid().ToString("N")):Path.GetDirectoryName(o.FileName);
        var outputs=new List<string>();var paths=new HashSet<string>(d.FileNames,StringComparer.OrdinalIgnoreCase);
        foreach(string f in d.FileNames){
            if(o.FilterIndex==1)ext=Path.GetExtension(f);
            string stem=Path.Combine(work,Path.GetFileNameWithoutExtension(f)),name=stem+ext;int n=1;
            while(paths.Contains(name)||File.Exists(name))name=stem+"_"+(n++)+ext;
            if(!pack&&d.FileNames.Length==1){name=SelectedPath(o.FileName,ext);if(name==null)return;if(paths.Contains(name)){Error(new IOException("请选择不同的文件名"));return;}}
            outputs.Add(name);paths.Add(name);
        }
        int completed=0;var errors=new List<string>();var inputs=d.FileNames;
        await Work("批量转换",(ct,pr)=>{
            if(pack)Directory.CreateDirectory(work);
            try{
                Parallel.For(0,inputs.Length,new ParallelOptions{CancellationToken=ct,MaxDegreeOfParallelism=options!=null?1:Math.Max(2,Math.Min(4,Environment.ProcessorCount))},i=>{
                    try{
                        if(raw)Original(inputs[i],outputs[i],ct);
                        else if(options!=null){
                            var data=options.Clone();
                            data.Clips.Add(Engine.Probe(inputs[i],ct));
                            if(data.Target>0&&!data.AdjustedCap){int t=data.AdaptiveTier>0?data.AdaptiveTier-1:4;data.Plan(t<4?data.Suggest(t):data.Target,t);}
                            Engine.Deliver(data,outputs[i],false,ct,x=>pr((i+x)/inputs.Length*(pack?.92:1)));
                        }else if(picture!=null)picture.Save(inputs[i],outputs[i],ct);
                        else Engine.ConvertOne(inputs[i],outputs[i],ct);
                    }catch(Exception ex){ct.ThrowIfCancellationRequested();lock(errors)errors.Add(Path.GetFileName(inputs[i])+"  "+ex.Message);}
                    pr((double)Interlocked.Increment(ref completed)/inputs.Length*(pack?.92:1));
                });
                if(pack&&completed>errors.Count){
                    Engine.ZipFiles(outputs.Where(File.Exists),archive,ct,outputs.Count==1&&options!=null&&options.AdaptiveTier==0?options.Target:0);
                    pr(1);
                }
            }finally{if(pack)Directory.Delete(work,true);}
        },()=>{
            if(errors.Count==0)this.archive.Habit(EditArchive.TypeOf(inputs),raw?"raw":ext.TrimStart('.'));
            T("status").Text=errors.Count==0?"转换完成":("已转换 "+(completed-errors.Count)+" 个文件");
            if(errors.Count>0)MessageBox.Show(win,string.Join("\n",errors.Take(5)),"转换失败");
        });
    }
    static readonly int[] Frames={12,24,30,60,90,120};
    static string Mb(long bytes){return bytes<1000000?(bytes/1000d).ToString("0.00",Engine.Inv)+" KB":(bytes/1e6).ToString("0.00",Engine.Inv)+"M";}
    bool Flag(string name){return Check(name).IsChecked==true;}
    void SetFrame(int fps){
        int index=Array.IndexOf(Frames,fps);
        Get<TextBox>("customFps").Text=index<0?fps.ToString():"";
        C("fps").SelectedIndex=index<0?6:index;
    }
    const string SizeChoices="原始尺寸|720p|1080p|1440p|2160p";
    const string FrameChoices="12 FPS|24 FPS|30 FPS|60 FPS|90 FPS|120 FPS|自定义";
    void SetManualOptions(){
        SizeMenu(true,project.Edge>0?6:project.Size==5?1:project.Size>0?project.Size+1:0);
        Get<TextBox>("customSize").Text=project.Edge>0?project.Edge.ToString():"";
        Choices("fps",FrameChoices,2);SetFrame(project.FrameRate==0&&project.Fps==0?30:project.Frequency);
        Choices("rateMode","自动|自定义",project.Bitrate>0?1:0);
        Get<TextBox>("mbps").Text=project.Bitrate>0?Short(project.Bitrate/1e6):"";
    }
    void SetAdaptiveOptions(){
        SizeMenu(true,7,true);
        Get<TextBox>("customSize").Text="";
        Choices("fps",FrameChoices+"|自适应",7);
        Choices("rateMode","自动|自定义|自适应",2);
        Get<TextBox>("customFps").Text="";Get<TextBox>("mbps").Text="";
    }
    static ComboBox PlanChoice(Panel panel,string label,string[] entries,int selected){
        panel.Children.Add(new TextBlock{Text=label,Margin=new Thickness(0,6,0,2)});
        var c=new ComboBox{SelectedIndex=-1,Padding=new Thickness(6),HorizontalContentAlignment=HorizontalAlignment.Stretch};
        foreach(string entry in entries){
            var stack=new StackPanel{Margin=new Thickness(0,3,0,3)};
            var parts=entry.Split(new[]{'\n'},2);
            stack.Children.Add(new TextBlock{Text=parts[0]});
            if(parts.Length>1)stack.Children.Add(new TextBlock{Text=parts[1],Foreground=Brushes.Gray,FontSize=11,Margin=new Thickness(0,2,0,0)});
            c.Items.Add(new ComboBoxItem{Content=stack});
        }
        c.SelectedIndex=selected;panel.Children.Add(c);return c;
    }
    static string RatioRange(IEnumerable<double> percentages){
        var vals=percentages.Where(x=>!double.IsNaN(x)&&!double.IsInfinity(x)&&x>=0).ToArray();
        if(vals.Length==0)return "预计 —";
        Func<double,string> fmt=x=>x>0&&x<1?x.ToString("0.00",Engine.Inv):x.ToString("0",Engine.Inv);
        return "约原体积的 "+fmt(vals.Min())+"%～"+fmt(vals.Max())+"%";
    }
    static long SourceBytes(Clip clip){return new FileInfo(clip.FileName).Length;}
    void UpdateEstimate(){
        if(updating)return;
        if(!Editing||Active==null){if(Active==null&&kind=="media")T("estimate").Text="";return;}
        bool movie=Output=="mp4",original=false;
        Get<TextBox>("customSize").Visibility=Equals(C("size").SelectedItem,"自定义")&&!original?Visibility.Visible:Visibility.Collapsed;
        Get<TextBox>("customFps").Visibility=C("fps").SelectedIndex==6&&!original?Visibility.Visible:Visibility.Collapsed;
        Get<StackPanel>("parameters").Visibility=original?Visibility.Collapsed:Visibility.Visible;
        Get<StackPanel>("ratePanel").Visibility=movie?Visibility.Visible:Visibility.Collapsed;
        Get<TextBox>("mbps").Visibility=movie&&C("rateMode").SelectedIndex==1?Visibility.Visible:Visibility.Collapsed;
        B("plan").IsEnabled=Active!=null;
        string planTitle="按文件大小自适应";
        if(project.Target>0){
            string tier=project.AdaptiveTier>0&&project.AdaptiveTier<=4?new[]{"精简","一般","清晰","极致"}[project.AdaptiveTier-1]:"自定义";
            planTitle+="："+tier+(Flag("separate")&&project.Clips.Count>1&&project.AdaptiveTier>0?"（逐个）":" · "+Mb(project.Target)+(Flag("separate")?" / 个":""));
        }
        B("plan").Content=new TextBlock{Text=planTitle,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center};
        var hint=T("estimate");hint.Text="";hint.Foreground=ColorOf("#C6D0E6");
        if(Active==null)return;
        try{
            if(!original)ReadOptions();
            bool separate=Flag("separate")||original;
            int count=separate?project.Clips.Count:1;
            var parts=original?new Project[0]:separate?Enumerable.Range(0,count).Select(i=>project.Part(i)).ToArray():new[]{project};
            var sizes=original?project.Clips.Select(SourceBytes).ToArray():parts.Select(x=>x.Estimate).ToArray();
            bool adaptiveBatch=!original&&project.Target>0&&separate&&count>1;
            hint.Text=adaptiveBatch?RatioRange(sizes.Select((n,i)=>100.0*n/Math.Max(1,SourceBytes(project.Clips[i])))):
                "预计 "+string.Join("、",sizes.Take(3).Select(Mb))+(count>3?"……":"");
            if(!original&&project.Target>0&&project.AdaptiveTier==0&&parts.Any(x=>x.Estimate>x.Target)){
                hint.Inlines.Add(new System.Windows.Documents.Run(count>1?"（部分超过目标）":"（已超过 "+Mb(project.Target)+"）"){Foreground=ColorOf("#FF7886")});
            }
        }catch(Exception){hint.Text="请检查导出参数";}
    }
    static long ParseMb(TextBox box){
        double value;
        if(!double.TryParse(box.Text.Trim().TrimEnd('m','M','b','B'),NumberStyles.Float,Engine.Inv,out value)||!(value>=.001&&value<=1000000))throw new IOException("请输入有效大小（M）");
        return (long)Math.Round(value*1e6);
    }
    void PickPlan(){
        if(Active==null)return;ReadOptions();
        var p=Flag("separate")?project.Part(0):project.Clone();
        string[] names=project.Target>0?new[]{"精简","一般","清晰","极致","自定义","不使用自适应"}:new[]{"精简","一般","清晰","极致","自定义"};
        for(int i=0;i<4;i++){
            if(Flag("separate")&&project.Clips.Count>1){
                var ratios=new List<double>();
                for(int j=0;j<project.Clips.Count;j++){var part=project.Part(j);long cap=part.Suggest(i);part.Plan(cap,i);ratios.Add(100.0*part.Estimate/Math.Max(1,SourceBytes(project.Clips[j])));}
                names[i]+="   "+RatioRange(ratios);continue;
            }
            long bytes=p.Suggest(i);var model=p.Clone();model.Plan(bytes,i);
            var clip=model.Clips[0];double k=model.Bound/(double)Math.Min(clip.OutW,clip.OutH);
            int w=(int)Math.Round(clip.OutW*k),h=(int)Math.Round(clip.OutH*k);
            if(!model.AsGif){w&=~1;h&=~1;}
            names[i]+="   预计 "+Mb((long)(bytes*.9))+"～"+Mb(bytes)+"\n（"+w+"×"+h+"）";
        }
        var form=Form();var type=PlanChoice(form,Flag("separate")?"每个文件":"成片大小",names,project.Target==0?1:project.AdaptiveTier==0?4:project.AdaptiveTier-1);
        var value=new TextBox{Text=project.Target>0&&project.AdaptiveTier==0?Engine.N(project.Target/1e6):"",Margin=new Thickness(0,8,0,0),Padding=new Thickness(6),ToolTip="目标大小（M）"};
        var unit=new TextBlock{Text="大小上限（M）",Foreground=Brushes.Gray,Margin=new Thickness(0,7,0,0)};
        Action toggle=()=>unit.Visibility=value.Visibility=type.SelectedIndex==4?Visibility.Visible:Visibility.Collapsed;
        type.SelectionChanged+=(s,e)=>toggle();toggle();form.Children.Add(unit);form.Children.Add(value);
        Dialog("按文件大小自适应",form,()=>{
            int i=type.SelectedIndex;
            if(i==5){updating=true;try{project.AdjustedCap=false;project.Target=0;project.OriginalTier=false;project.AdaptiveTier=0;project.Edge=0;project.Size=0;project.Bitrate=0;project.FrameRate=30;SetManualOptions();}finally{updating=false;}dirty=true;UpdateEstimate();return;}
            p.Plan(i==4?ParseMb(value):p.Suggest(i),i);
            updating=true;
            try{
                project.AdjustedCap=false;project.Target=p.Target;project.Edge=p.Edge;project.OriginalTier=p.OriginalTier;project.AdaptiveTier=p.AdaptiveTier;project.Size=p.Size;
                project.FrameRate=p.FrameRate;project.Fps=p.Fps;project.Bitrate=p.Bitrate;
                SetAdaptiveOptions();
            }finally{updating=false;}
            dirty=true;UpdateEstimate();
        },null,"应用").ShowDialog();
    }
    static string Unused(string folder,string stem,string extension){
        string file=Path.Combine(folder,stem+extension);int n=1;
        while(File.Exists(file)||Directory.Exists(file))file=Path.Combine(folder,stem+"_"+(n++)+extension);
        return file;
    }
    static void Original(string file,string name,CancellationToken ct){
        Engine.Atomic(name,tmp=>{
            using(var src=File.OpenRead(file))using(var dest=File.Create(tmp)){
                var buffer=new byte[131072];int n;
                while((n=src.Read(buffer,0,buffer.Length))>0){ct.ThrowIfCancellationRequested();dest.Write(buffer,0,n);}
            }
        });
    }
    async void Export(){
        if(!Editing){FileExport();return;}
        if(Active==null||job!=null)return;
        try{
            bool original=false,zip=Flag("zip"),split=Flag("separate")||original;
            if(!original)ReadOptions();
            var data=project.Clone();string ext=original?Path.GetExtension(data.Clips[0].FileName):data.AsGif?".gif":".mp4";
            string suffix=zip?".zip":ext;
            var d=new SaveFileDialog{FileName="导出_"+DateTime.Now.ToString("yyyyMMdd_HHmmss"),
                Title=split&&!zip?"选择保存位置，逐个保留文件名":"导出",Filter=suffix.TrimStart('.').ToUpperInvariant()+"|*"+suffix};
            if(d.ShowDialog(win)!=true)return;
            string path=SelectedPath(d.FileName,suffix);if(path==null||project.Tracks.Any(x=>Same(x.File,path)))return;
            int count=split?data.Clips.Count:1;long actual=0;bool smaller=false;var outputSizes=new List<long>();
            await Work("正在导出",(ct,pr)=>{
                if(count==1&&!original){
                    Engine.Deliver(data,path,zip,ct,pr);actual=new FileInfo(path).Length;smaller=data.Target>0&&data.AdaptiveTier==0&&actual<data.Target*.9;return;
                }
                var outputs=new List<string>();
                string work=Path.Combine(Path.GetTempPath(),"fc-batch-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(work);
                try{
                    for(int i=0;i<count;i++){
                        ct.ThrowIfCancellationRequested();
                        string file=data.Clips[i].FileName;
                        string dest=!zip&&count==1?path:Unused(zip?work:Path.GetDirectoryName(path),Path.GetFileNameWithoutExtension(data.Clips[i].OriginalName??file),original?Path.GetExtension(file):ext);
                        if(original)Original(file,dest,ct);
                        else Engine.Deliver(data.Part(i),dest,false,ct,x=>pr((i+x)/count));
                        outputs.Add(dest);long bytes=new FileInfo(dest).Length;actual+=bytes;if(outputSizes.Count<3)outputSizes.Add(bytes);
                        if(!original&&data.AdaptiveTier==0&&bytes<data.Target*.9)smaller=true;
                        pr((i+1d)/count);
                    }
                    if(zip){Engine.ZipFiles(outputs,path,ct,!original&&count==1?data.Target:0);actual=new FileInfo(path).Length;}
                }finally{Directory.Delete(work,true);}
            },()=>{
                archive.Habit(EditArchive.TypeOf(data.Clips.Select(c=>c.FileName)),data.AsGif?"gif":"mp4");
                T("estimate").Text="实际 "+(split&&!zip&&outputSizes.Count>0?string.Join("、",outputSizes.Select(Mb))+(count>outputSizes.Count?"……":""):Mb(actual));
                T("status").Text=split&&!zip?"":("已导出 · "+Mb(actual)+(smaller?" · 低于目标的 90%":"")+"  ·  "+path);
            });
        }catch(Exception e){Error(e);}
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
    void PushUndo(State state){
        dirty=true;undo.Add(state);redo.Clear();if(undo.Count>60)undo.RemoveAt(0);
        if(Editing&&Active!=null)mediaEdited=true;
        B("undo").IsEnabled=true;B("redo").IsEnabled=false;
    }
    void Remember(){Pause();CommitSpotEdit();maskPast.Clear();maskFuture.Clear();PushUndo(Capture());}
    void Restore(List<State> from,List<State> to){
        if(spotMode==2){MaskStep(from==redo);return;}CommitSpotEdit();maskPast.Clear();maskFuture.Clear();if(from.Count==0)return;Pause();to.Add(Capture());var state=from.Last();from.RemoveAt(from.Count-1);
        project=state.data;dirty=true;ClearVisualScope();Refresh(state.index,state.at);
    }
    void ClearVisualScope(){Check("allGeometry").IsChecked=false;Check("allColor").IsChecked=false;}
    void ConfirmVisualScope(bool colors){
        if(Active==null)return;
        var scope=Check(colors?"allColor":"allGeometry");
        bool whole=scope.IsChecked==true;scope.IsChecked=false;
        if(whole){Remember();var selected=Active.Clone();foreach(var c in project.Clips){if(colors)c.CopyColor(selected);else c.CopyGeometry(selected);}heldClip=null;Refresh(current,position);}
        else if(!colors&&cropping){cropping=false;Preview(true);}
        T("status").Text=whole?(colors?"已应用调色到全片":"已应用画面设置到全片"):(colors?"已完成调色":"已完成画面调整");
    }
    void Edit(Action<Clip> act){if(Active==null)return;Remember();act(Active);heldClip=null;Refresh(current,position);}
    void Copy(){if(Active==null)return;Remember();var copy=Active.Clone();copy.ClipId=Guid.NewGuid().ToString("N");
        foreach(var z in project.Regions.Where(v=>!v.IsBlur&&v.Owner==Active.ClipId).ToArray()){
            var duplicate=z.Clone();duplicate.Owner=copy.ClipId;project.Regions.Add(duplicate);
        }
        Active.Transition=0;project.Clips.Insert(current+1,copy);Refresh(current+1,0);}
    void Delete(){if(Active==null)return;
        if(zone!=null){RemoveRegion(zone);return;}
        if(selectedTitleCue!=null&&project.Titles.Contains(selectedTitleCue)){Remember();project.Titles.Remove(selectedTitleCue);selectedTitleCue=null;Draw();return;}
        Remember();if(current>0)project.Clips[current-1].Transition=0;project.Clips.RemoveAt(current);Refresh(Math.Min(current,project.Clips.Count-1),0);}
    void Split(){
        if(Active==null)return;Pause();
        double at=Global;
        if(zone!=null&&project.Regions.Contains(zone)){
            var chosen=zone;if(at-chosen.Start<.01||chosen.End-at<.01){T("status").Text="请将光标移到选中效果条内部";return;}
            Remember();var tail=project.SplitRegion(chosen,at);if(tail!=null)SelectBand(null,tail,at);Preview(true);return;
        }
        if(selectedTitleCue!=null&&project.Titles.Contains(selectedTitleCue)){
            var chosen=selectedTitleCue;if(at-chosen.Start<.01||chosen.End-at<.01){T("status").Text="请将光标移到选中字幕内部";return;}
            Remember();var tail=project.SplitCaption(chosen,at);if(tail!=null)SelectBand(tail,null,at);Preview(true);return;
        }
        var c=Active;
        if(position<.01||c.Duration-position<.01){T("status").Text="请将光标移到片段内部";return;}
        Remember();var left=c.Slice(0,position);var right=c.Slice(position,c.Duration);
        right.ClipId=Guid.NewGuid().ToString("N");
        foreach(var z in project.Regions.Where(v=>!v.IsBlur&&v.Owner==c.ClipId).ToArray()){
            if(z.End>Global){
                var tail=z.Clone();tail.Owner=right.ClipId;tail.Lower=Global;tail.Start=Math.Max(Global,z.Start);
                project.Regions.Add(tail);
            }
            if(z.Start>=Global)project.Regions.Remove(z);
            else{z.Upper=Global;z.End=Math.Min(z.End,Global);}
        }
        left.Transition=0;project.Clips[current]=left;
        project.Clips.Insert(current+1,right);
        Refresh(current+1,0);
    }
    void PhotoDuration(){
        if(Active==null||!Active.Photo)return;
        double seconds;
        if(!double.TryParse(Get<TextBox>("photoLength").Text,NumberStyles.Float,Engine.Inv,out seconds)||!(seconds>=.01&&seconds<86400))throw new IOException("请输入有效图片时长（秒）");
        Remember();Active.Start=0;Active.Length=seconds*Active.Rate;Refresh(current,0);
    }
    void Refresh(int index,double offset){
        if(index!=current){Check("all").IsChecked=false;ClearVisualScope();}
        selectedTitleCue=null;EndSpot();fixedCrop=null;
        current=index;position=Active==null?0:Limit(offset,0,Active.Duration);cropping=false;
        project.AlignRegions();
        starts=new double[project.Clips.Count+1];
        for(int i=0;i<project.Clips.Count;i++)starts[i+1]=starts[i]+project.Clips[i].Duration;
        Inspector();Draw();Preview(true);Display();
    }
    void Inspector(){
        updating=true;var c=Active;bool has=c!=null;
        SpotControls();
        T("libTitle").Text="素材  ·  "+library.Count;
        T("clipTitle").Text=has?(c.OriginalName??EditArchive.Display(c.FileName)):"当前片段";
        T("meta").Text=has?c.OutW+" × "+c.OutH+"    "+Short(c.Duration)+" 秒"+(c.Reverse?"    倒放":""):"";
        T("musicTitle").Text=string.IsNullOrEmpty(project.Music)?"选择/导入音乐":EditArchive.Display(project.Music);
        S("sharp").Value=has?c.Sharpness:0;S("sharp").IsEnabled=has;T("sharpText").Text="锐化 "+S("sharp").Value;
        S("exposure").Value=has?c.Exposure:0;S("exposure").IsEnabled=has;T("exposureText").Text="曝光 "+S("exposure").Value;
        S("bright").Value=has?c.Brightness:0;S("bright").IsEnabled=has;T("brightText").Text="亮度 "+S("bright").Value;
        S("contrast").Value=has?c.Contrast:100;S("contrast").IsEnabled=has;T("contrastText").Text="对比度 "+S("contrast").Value;
        S("sat").Value=has?c.Saturation:100;S("sat").IsEnabled=has;T("satText").Text="饱和度 "+S("sat").Value;
        Check("allGeometry").IsEnabled=Check("allColor").IsEnabled=B("confirmGeometry").IsEnabled=B("confirmColor").IsEnabled=B("resetColor").IsEnabled=has;
        S("gain").Value=project.Gain*100;T("gainText").Text="音量 "+S("gain").Value+"%";
        Get<StackPanel>("empty").Visibility=has?Visibility.Collapsed:Visibility.Visible;
        B("undo").IsEnabled=undo.Count>0;B("redo").IsEnabled=redo.Count>0;
        foreach(string n in "copy delete split play prev next rotate uncrop crop save".Split(' '))B(n).IsEnabled=has;
        Check("mirror").IsEnabled=Check("mirrorVertical").IsEnabled=has;
        Check("mirror").IsChecked=has&&c.Mirror;Check("mirrorVertical").IsChecked=has&&c.MirrorVertical;
        B("rotate").Content=has&&c.Rotation!=0?"旋转 "+c.Rotation+"°":"旋转";
        B("export").IsEnabled=B("frame").IsEnabled=has&&job==null;
        B("reverse").IsEnabled=has&&!c.Photo;S("volume").IsEnabled=has&&c.Audio&&!c.Detached;
        B("detach").IsEnabled=has&&c.Audio&&!c.Detached&&job==null;
        B("recordVoice").IsEnabled=(has&&job==null)||voiceRecorder!=null;
        B("captions").IsEnabled=B("pip").IsEnabled=B("poster").IsEnabled=has&&job==null;
        S("temp").Value=has?c.Temperature:0;S("temp").IsEnabled=has;T("tempText").Text="色温 "+S("temp").Value;
        B("reverse").Content=has&&c.Reverse?"正放":"倒放";
        S("volume").Value=has?c.Volume*100:100;T("volText").Text="音量 "+S("volume").Value+"%";
        C("rate").IsEnabled=has;C("rate").SelectedIndex=has?Array.IndexOf(Rates,c.Rate):4;
        Get<DockPanel>("photoDurationRow").Visibility=has&&c.Photo?Visibility.Visible:Visibility.Collapsed;
        Get<TextBox>("photoLength").Text=has&&c.Photo?Short(c.Duration):"";
        updating=false;ChangeMode();UpdateEstimate();
    }
    Rectangle cursor,dropLine;
    readonly TranslateTransform markerShift=new TranslateTransform();
    readonly List<Border> cells=new List<Border>();
    static readonly Brush accent=ColorOf("#CABFFF"),plain=ColorOf("#464956");
    void EditTransition(int index){
        if(index<0||index+1>=project.Clips.Count)return;Pause();var c=project.Clips[index];
        var pane=new StackPanel{Margin=new Thickness(18)};
        var kinds=new[]{0,1,3,4,5,6,7,8,9,10,11};
        string[] labels={"无","淡黑","闪白","横向擦除","圆形开合","左滑","右滑","推进","拉远","叠加","旋动卡片"};
        int chosen=c.Transition==2?3:c.Transition;
        var types=new StackPanel{Margin=new Thickness(0,0,0,10)};
        var keys=new List<Button>();
        Action highlight=()=>{for(int i=0;i<keys.Count;i++)keys[i].Background=ColorOf(kinds[i]==chosen?"#6961CE":"#465169");};
        for(int row=0;row<3;row++){
            var line=new System.Windows.Controls.Primitives.UniformGrid{Rows=1,Columns=row==0?3:4};
            for(int i=row==0?0:row==1?3:7;i<(row==0?3:row==1?7:11);i++){
                int kind=kinds[i];var key=new Button{Content=labels[i],Padding=new Thickness(3,7,3,7),Margin=new Thickness(2)};
                key.Click+=(s,e)=>{chosen=kind;highlight();};keys.Add(key);line.Children.Add(key);
            }
            types.Children.Add(line);
        }
        highlight();
        var seconds=new TextBox{Text=Short(c.TransitionSeconds),Margin=new Thickness(0,5,0,10)};
        pane.Children.Add(types);pane.Children.Add(new TextBlock{Text="转场时长（秒，0.10–3.00）"});pane.Children.Add(seconds);

        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};
        var ok=new Button{Content="确定",Width=80,IsDefault=true};var cancel=new Button{Content="取消",Width=80,IsCancel=true,Margin=new Thickness(8,0,0,0)};
        buttons.Children.Add(ok);buttons.Children.Add(cancel);pane.Children.Add(buttons);
        var dialog=new Window{Title="片段转场",Owner=win,Width=360,SizeToContent=SizeToContent.Height,Content=pane,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner};DarkWindowHelper.Attach(dialog,false);
        ok.Click+=(o,e)=>{double value;if(chosen==0)value=.5;else if(!double.TryParse(seconds.Text,NumberStyles.Float,Engine.Inv,out value)||!(value>=.1&&value<=3)){MessageBox.Show(dialog,"请输入 0.10–3.00 秒");return;}Remember();c.Transition=chosen;c.TransitionSeconds=value;dialog.DialogResult=true;};
        if(dialog.ShowDialog()==true){Draw();Display();}
    }
    void Draw(){
        if(track==null)return;
        track.Children.Clear();bandHits.Clear();cells.Clear();IndexTitles();
        int count=project.Clips.Count;pixels=new double[count+1];
        double width=Math.Max(250,scroll.ActualWidth-2)*S("zoom").Value;
        double remaining=Math.Max(0,width-count*68);
        for(int i=0;i<count;i++)pixels[i+1]=pixels[i]+68+remaining*project.Clips[i].Duration/VideoTotal;
        track.Width=Math.Max(width,count==0?0:TimePixel(Total)+1);
        for(int i=0;i<count;i++){
            Clip c=project.Clips[i];double x=pixels[i],w=pixels[i+1]-x;
            var label=new TextBlock{Text=Time(starts[i]),FontSize=10,FontFamily=new FontFamily("Consolas"),Foreground=ColorOf("#B2B5C4")};
            Canvas.SetLeft(label,x+4);Canvas.SetTop(label,3);track.Children.Add(label);
            var panel=new StackPanel();
            panel.Children.Add(new TextBlock{Text=c.OriginalName??EditArchive.Display(c.FileName),FontSize=12,Foreground=Brushes.White,TextTrimming=TextTrimming.CharacterEllipsis});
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
        if(count>0&&project.Pip!=null){
            Func<double,double> px=time=>TimePixel(Limit(time,0,Total));

            if(project.Pip!=null)track.Children.Add(new Line{X1=px(project.Pip.Start),X2=px(project.Pip.End),Y1=76,Y2=76,Stroke=ColorOf("#85E1CC"),StrokeThickness=2,IsHitTestVisible=false});
        }
        DrawAudio();DrawBands();
        cursor=new Rectangle{Fill=Brushes.White,Width=2,Height=track.Height,IsHitTestVisible=false,RenderTransform=markerShift};
        dropLine=new Rectangle{Fill=ColorOf("#88E1CC"),Width=4,Height=77,IsHitTestVisible=false,Visibility=Visibility.Hidden};
        track.Children.Add(cursor);track.Children.Add(dropLine);Display();
    }
    Clip heldClip;
    BitmapSource heldFrame;
    Clip heldSettings;
    int heldTicket;
    async void PrepareEdge(Clip before){
        if(before==heldClip&&heldSettings!=null&&before.SameColor(heldSettings)&&before.SameSpots(heldSettings)&&before.Transform==heldSettings.Transform)return;
        heldClip=before;heldFrame=null;heldSettings=before.Clone();int ticket=++heldTicket;
        var preview=new Project{Clips={before.Clone()}};
        preview.Clips[0].Transition=0;
        try{
            var edge=await Task.Run(()=>Engine.Cover(preview,Math.Max(0,before.Duration-1.1/(before.Fps*before.Rate)),null,CancellationToken.None));
            if(!closing&&heldClip==before&&ticket==heldTicket){heldFrame=ReadPhoto(edge);Display();}
        }catch(Exception){/* Preview may be interrupted by a source change. */}
    }
    void Display(){
        if(playing&&project.Tracks.Count>0)TrackSound();
        DisplayLayers();
        T("clock").Text=Time(Global)+" / "+Time(Total);
        var overlay=Get<Rectangle>("transitionOverlay");
        if(Active==null||cropping||InTail)overlay.Opacity=0;
        else{var c=Active;BoundaryEffect.Resolve(project.Clips,current,c);int kind;
            overlay.Opacity=BoundaryEffect.Opacity(c,position,out kind);
            if(kind>=6)PrepareEdge(project.Clips[current-1]);
            else if(c.Outgoing>=6&&position>=c.Duration-1)PrepareEdge(c);
            if(overlay.Opacity>0){overlay.Fill=kind==1||kind>=4?Brushes.Black:Brushes.White;
            bool incoming=position<c.InSeconds;overlay.Clip=null;
            c=project.Clips[0];
            double scale=Math.Max(.00001,Math.Min((stage.ActualWidth-18)/c.OutW,(stage.ActualHeight-18)/c.OutH));
            overlay.Width=c.OutW*scale;overlay.Height=c.OutH*scale;
            if(kind>=6){
                double u=1-overlay.Opacity,t=u*u*(3-2*u),k=kind==8?1+.65*t:kind==9?1-.58*t:kind==11?1-.68*t:1;
                if(heldFrame==null)overlay.Opacity=0;
                else{
                    var transform=new TransformGroup();
                    transform.Children.Add(new ScaleTransform(k,k,overlay.Width/2,overlay.Height/2));
                    if(kind==11)transform.Children.Add(new RotateTransform(72*t,overlay.Width/2,overlay.Height/2));
                    if(kind==6||kind==7)transform.Children.Add(new TranslateTransform((kind==6?-1:1)*overlay.Width*t,0));
                    overlay.Fill=new ImageBrush(heldFrame){Stretch=Stretch.Uniform,Transform=transform};
                    overlay.Opacity=kind==6||kind==7?1:1-t;
                }
            }else if(kind>=4){
                double a=overlay.Opacity;a=a*a*(3-2*a);overlay.Opacity=1;
                double w=overlay.Width,h=overlay.Height,r=.5*Math.Sqrt(w*w+h*h)*(1-a);
                if(kind==4)overlay.Clip=new RectangleGeometry(new Rect(incoming?w*(1-a):0,0,w*a,h));
                else overlay.Clip=new CombinedGeometry(GeometryCombineMode.Exclude,new RectangleGeometry(new Rect(0,0,w,h)),new EllipseGeometry(new Point(w/2,h/2),r,r));
            }
            Canvas.SetLeft(overlay,(stage.ActualWidth-overlay.Width)/2);Canvas.SetTop(overlay,(stage.ActualHeight-overlay.Height)/2);}
        }
        if(Active==null||current+1>=pixels.Length||cursor==null)return;
        double x=TimePixel(Global);
        markerShift.X=Math.Min(track.Width-2,x);
        if(!track.IsMouseCaptured&&(x<scroll.HorizontalOffset||x>=scroll.HorizontalOffset+scroll.ViewportWidth-2))
            scroll.ScrollToHorizontalOffset(Math.Max(0,x-scroll.ViewportWidth*.2));
    }
    void Locate(int index,double at,bool drag){
        if(index<0||index>=project.Clips.Count)return;
        bool changed=index!=current;
        if(changed){
            if(current>=0&&current<cells.Count)cells[current].BorderBrush=plain;
            if(!spotSeeking&&zone==null)EndSpot();fixedCrop=null;current=index;cells[index].BorderBrush=accent;cropping=false;Check("all").IsChecked=false;ClearVisualScope();Inspector();
        }
        position=Limit(at,0,current==project.Clips.Count-1?Total-starts[current]:Active.Duration);Display();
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
            int i=index(x);if(i>=0)Locate(i,AtPixel(x)-starts[i],moving);
        };

        Action reorder=()=>{hold.Stop();if(from<0||from>=cells.Count)return;if(selectedTitleCue!=null||zone!=null){selectedTitleCue=null;EndSpot();Draw();LayoutImage();}sort=true;cells[from].Opacity=.45;track.Cursor=Cursors.SizeWE;};
        hold.Tick+=(s,e)=>reorder();
        track.MouseLeftButtonDown+=(s,e)=>{
            if(Active==null||e.Handled)return;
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
            if(!move&&Active!=null){
                var pt=e.GetPosition(track);double at=AtPixel(pt.X);
                if((pt-down).Length<=5&&((zone!=null&&(at<zone.Start||at>=zone.End))||(selectedTitleCue!=null&&(at<selectedTitleCue.Start||at>=selectedTitleCue.End)))){selectedTitleCue=null;EndSpot();Draw();LayoutImage();}
                scrub(pt.X,false);
            }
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
                Pause();hold.Stop();if(Mouse.Captured!=null&&bandHits.Any(v=>v.Hit.IsMouseCaptured))Mouse.Capture(null);track.ReleaseMouseCapture();seekTimer.Stop();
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
        if(viewZoom!=1&&(cropping||spotMode!=0&&!videoBrush))ZoomPreview(1);
        B("crop").Content=cropping?"完成裁切":"裁切";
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
            if(fixedCrop.HasValue){
                var r=fixedCrop.Value;
                scale=r.Width/(w*(c.Right-c.Left));
                midX=r.Left+(.5-c.Left)*w*scale;midY=r.Top+(.5-c.Top)*h*scale;
            }
            imageBounds=new Rect(midX-w*scale/2,midY-h*scale/2,w*scale,h*scale);
        }else if(HasZones){
            w=project.Clips[0].OutW;h=project.Clips[0].OutH;scale=Math.Min(roomW/w,roomH/h);
            media.Width=still.Width=w;media.Height=still.Height=h;media.Clip=new RectangleGeometry(new Rect(0,0,w,h));
            m.Translate(-w*.5,-h*.5);
        }else if(c.Masked){
            media.Width=still.Width=w;media.Height=still.Height=h;media.Clip=new RectangleGeometry(new Rect(0,0,w,h));
            m.Translate(-w*.5,-h*.5);
        }else{
            media.Clip=new RectangleGeometry(new Rect(c.X,c.Y,c.Width,c.Height));
            m.Translate(-c.X-c.Width*.5,-c.Y-c.Height*.5);m.Rotate(c.Rotation);
            m.Scale(c.Mirror?-1:1,c.MirrorVertical?-1:1);
        }
        m.Scale(scale,scale);m.Translate(midX,midY);media.RenderTransform=new MatrixTransform(m);
        projectBounds=new Rect(midX-roomW/2,midY-roomH/2,roomW,roomH);
        double fitClip=Math.Min(roomW/c.OutW,roomH/c.OutH);
        contentBounds=new Rect(midX-c.OutW*fitClip/2,midY-c.OutH*fitClip/2,c.OutW*fitClip,c.OutH*fitClip);
        guides.Children.Clear();if(cropping)Guides();else if(spotMode!=0)SpotGuide();Display();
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
    Rect contentBounds,projectBounds;
    Rect? fixedCrop;
    Point mouseStart;
    Spot mouseSpot;
    int spotMode;
    DateTime videoFlashAt=DateTime.MinValue;System.Windows.Threading.DispatcherTimer videoFlashTimer;
    void FlashVideoRange(){videoFlashAt=DateTime.UtcNow;if(videoFlashTimer==null){videoFlashTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(80)};videoFlashTimer.Tick+=(o,e)=>{if((DateTime.UtcNow-videoFlashAt).TotalMilliseconds>=960)videoFlashTimer.Stop();SpotGuide();};}videoFlashTimer.Start();SpotGuide();}
    bool VideoFlashVisible(){double ms=(DateTime.UtcNow-videoFlashAt).TotalMilliseconds;return ms>=0&&ms<960&&((int)(ms/320))%2==0;}
    int videoKind,videoPower=50;bool videoBrush,videoBrushGesture,videoBrushStarted;Point videoBrushOrigin;
    RegionCue NewVideoRegion(int kind){double low=starts[current],high=starts[current+1],start=Math.Max(low,Math.Min(Global,high-.001));return new RegionCue{Kind=kind,Owner=Active.ClipId,Lower=low,Upper=high,Start=start,End=Math.Min(high,start+2),Area=new Spot(videoRangePref/100d){Power=videoPower}};}
    bool BeginVideoBrush(Point p){if(!videoBrush||spotMode!=2)return false;videoBrushGesture=projectBounds.Contains(p);videoBrushStarted=false;videoBrushOrigin=p;if(videoBrushGesture){Pause();if(zone!=null&&(Global<zone.Start||Global>=zone.End)){spotSeeking=true;try{Seek(zone.Start);}finally{spotSeeking=false;}}}return true;}
    void PaintVideoBrush(Point p){if(!videoBrushGesture)return;
        if(!videoBrushStarted){if(zone==null||zone.Kind!=6||zone.Area.Drawn){CommitSpotEdit();StartSpotEdit();RememberSpot();zone=zone==null?NewVideoRegion(6):zone.Clone();zone.Kind=6;project.Regions.Add(zone);}else RememberSpot();
            var a=new Spot(Math.Max(.005,S("brushSize").Value/100d/viewZoom)){Power=videoPower,Brush=new double[0]};zone.Area=a.Append(videoBrushOrigin,projectBounds);videoBrushStarted=true;Draw();}
        zone.Area=zone.Area.Append(p,projectBounds);QueueSpot();
    }
    Caption selectedTitleCue;
    RegionCue zone;
    bool HasZones {get{return project.Regions.Count>0;}}
    State spotBefore;bool spotChanged,spotWasDirty,spotSeeking,maskStepping;
    readonly List<List<RegionCue>> maskPast=new List<List<RegionCue>>(),maskFuture=new List<List<RegionCue>>();
    List<RegionCue> MaskSnapshot(){return project.Regions.Where(z=>!z.IsBlur).Select(z=>z.Clone()).ToList();}
    void MaskStep(bool forward){CommitSpotEdit();var src=forward?maskFuture:maskPast;var dst=forward?maskPast:maskFuture;if(src.Count==0)return;Pause();maskStepping=true;try{PushUndo(Capture());}finally{maskStepping=false;}dst.Add(MaskSnapshot());var old=src.Last();src.RemoveAt(src.Count-1);project.Regions.RemoveAll(z=>!z.IsBlur);project.Regions.AddRange(old.Select(z=>z.Clone()));zone=null;videoBrushGesture=false;SpotControls();Draw();QueueSpot();}
    double videoSizeHint,videoRangePref=17;bool videoHintFree;
    void VideoSizeHint(double n,bool free){videoSizeHint=n;videoHintFree=free;SpotGuide();}
    void StartSpotEdit(){if(viewZoom!=1&&!videoBrush)ZoomPreview(1);spotBefore=Capture();spotChanged=false;spotWasDirty=dirty;}
    void RememberSpot(){if(spotBefore==null)StartSpotEdit();spotChanged=true;dirty=true;}
    void CommitSpotEdit(){if(spotBefore!=null&&spotChanged){if(spotMode==2&&!maskStepping){maskPast.Add(spotBefore.data.Regions.Where(z=>!z.IsBlur).Select(z=>z.Clone()).ToList());if(maskPast.Count>60)maskPast.RemoveAt(0);maskFuture.Clear();}PushUndo(spotBefore);}spotBefore=null;spotChanged=false;}
    void CancelSpot(){
        var before=spotBefore;bool wasDirty=spotWasDirty;spotBefore=null;spotChanged=false;
        if(before!=null){project=before.data;dirty=wasDirty;EndSpot();Refresh(before.index,before.at);}
        else{EndSpot();Draw();Preview(true);}
    }
    Spot CurrentSpot {
        get{return zone!=null?zone.Area:Active.Blur;}
        set{if(zone!=null)zone.Area=value;else Active.Blur=value;}
    }
    void EndSpot(){
        videoSizeHint=0;if(zone!=null&&zone.Kind==6&&!zone.Area.Drawn)project.Regions.Remove(zone);CommitSpotEdit();videoBrush=videoBrushGesture=false;if(viewZoom!=1)ZoomPreview(1);
        if(maskX!=null)maskX.Visibility=Visibility.Collapsed;
        spotMode=0;zone=null;Check("allSpots").IsChecked=false;SpotControls();
    }
    void SpotControls(){
        bool has=Active!=null;
        B("focusBlur").IsEnabled=B("focusPixel").IsEnabled=has;B("clearSpot").IsEnabled=has&&(spotMode==1||spotMode==2&&zone!=null);Check("allSpots").IsEnabled=zone!=null;
        Get<StackPanel>("spotPanel").Visibility=has&&spotMode!=0?Visibility.Visible:Visibility.Collapsed;
        Get<StackPanel>("pixelOptions").Visibility=zone!=null||spotMode==2?Visibility.Visible:Visibility.Collapsed;B("regionTime").IsEnabled=zone!=null;S("power").IsEnabled=zone!=null||spotMode==2;B("spotDone").IsEnabled=spotMode!=2||zone!=null;
        B("shape3").Visibility=spotMode==1?Visibility.Collapsed:Visibility.Visible;
        B("shape6").Visibility=spotMode==1?Visibility.Collapsed:Visibility.Visible;
        Get<DockPanel>("brushRow").Visibility=spotMode==2&&videoBrush?Visibility.Visible:Visibility.Collapsed;Get<DockPanel>("rangeRow").Visibility=spotMode==2&&!videoBrush&&videoKind!=0?Visibility.Visible:Visibility.Collapsed;Get<System.Windows.Controls.Primitives.UniformGrid>("maskHistoryRow").Visibility=spotMode==2?Visibility.Visible:Visibility.Collapsed;B("maskUndo").IsEnabled=maskPast.Count>0||spotChanged;B("maskRedo").IsEnabled=maskFuture.Count>0;
        ((System.Windows.Controls.Primitives.UniformGrid)B("shape3").Parent).Columns=spotMode==1?2:4;
        B("clearSpot").Content="移除全部模糊效果";B("clearSpot").Visibility=spotMode==1?Visibility.Visible:Visibility.Collapsed;
        B("focusBlur").Content=has&&(project.Regions.Any(z=>z.IsBlur)||project.Clips.Any(c=>c.Masked))?"模糊 · 开":"模糊";
        if(!has||spotMode==0)return;
        bool old=updating;updating=true;
        S("power").Value=zone==null?videoPower:CurrentSpot.Power;T("spotText").Text="强度 "+S("power").Value;
        for(int i=1;i<=3;i++)B("shape"+i).Foreground=spotMode==2&&i==videoKind?Brushes.Gold:Brushes.White;B("shape6").Foreground=videoBrush?Brushes.Gold:Brushes.White;
        if(zone!=null){
            if(zone.Kind!=6)S("maskRange").Value=zone.Area.R*100;for(int i=1;i<=3;i++)B("shape"+i).Foreground=!videoBrush&&i==(zone.IsBlur?zone.Kind-3:zone.Kind)?Brushes.Gold:Brushes.White;
            B("shape6").Foreground=videoBrush||zone.Kind==6?Brushes.Gold:Brushes.White;
            B("regionTime").Content=Short(zone.Start)+" 秒起 · 持续 "+Short(zone.End-zone.Start)+" 秒";
        }
        updating=old;
    }
    void BeginSpot(int mode){
        if(Active==null||InTail)return;
        if(mode==1&&spotMode==1&&zone!=null){SpotControls();return;}
        Pause();cropping=false;fixedCrop=null;selectedTitleCue=null;EndSpot();
        var existing=mode==1?project.Regions.Where(z=>z.IsBlur).OrderBy(z=>Global<z.Start?z.Start-Global:Global>=z.End?Global-z.End+.000001:0).FirstOrDefault():null;
        if(existing!=null){SelectBand(null,existing,Limit(Global,existing.Start,Math.Max(existing.Start,existing.End-.001)));return;}
        spotMode=mode;if(mode==2){videoBrush=videoKind==6;FlashVideoRange();SpotControls();Draw();Preview(true);return;}StartSpotEdit();RememberSpot();
        double low=starts[current],high=starts[current+1],start=Math.Max(low,Math.Min(Global,high-.001));
        if(mode==1){
            var area=Active.Masked?Active.Blur:new Spot(.30){Power=55};
            foreach(var c in project.Clips)c.Blur=new Spot(.30);
            zone=new RegionCue{Kind=4,Owner=null,Lower=0,Upper=VideoTotal,Start=low,End=high,Area=area};
        }else zone=new RegionCue{Owner=Active.ClipId,Lower=low,Upper=high,Start=start,End=Math.Min(high,start+2)};
        project.Regions.Add(zone);Draw();SpotControls();Preview(true);
        T("status").Text="当前片段 · 拖动定位，滚轮或双指缩放，双击时间条设置时间";
    }
    void EditRegion(RegionCue z){
        Pause();var form=Form();var a=Field(form,"开始时间（秒）",Engine.N(z.Start));var b=Field(form,"显示时长（秒）",Engine.N(z.End-z.Start));
        Dialog(z.IsBlur?"模糊":"马赛克",form,()=>{
            double start=Number(a),len=Number(b);
            if(!(start>=0&&start<VideoTotal&&len>0&&start+len>start))throw new IOException("开始时间应位于成片内，时长须大于零");
            if(project.BlurConflict(z,start,Math.Min(VideoTotal,start+len)))throw new IOException("同一时间只能有一个模糊区域");
            if(zone!=z){SelectBand(null,z,z.Start);}
            RememberSpot();z.Whole=false;z.Owner=null;z.Lower=0;z.Upper=VideoTotal;z.Start=start;z.End=Math.Min(VideoTotal,start+len);
            Check("allSpots").IsChecked=false;spotSeeking=true;try{Seek(start);}finally{spotSeeking=false;}Draw();SpotControls();QueueSpot();
        },()=>RemoveRegion(z)).ShowDialog();
    }
    void RemoveAllBlur(){
        Remember();project.Regions.RemoveAll(z=>z.IsBlur);foreach(var c in project.Clips)c.Blur=new Spot(.30);
        EndSpot();Inspector();Draw();Preview(true);
    }
    void RemoveRegion(RegionCue z){if(!z.IsBlur){CommitSpotEdit();maskPast.Add(MaskSnapshot());maskFuture.Clear();PushUndo(Capture());project.Regions.Remove(z);zone=null;SpotControls();Draw();Preview(true);return;}Remember();project.Regions.Remove(z);EndSpot();Draw();Preview(true);}
    RegionCue HitRegion(Point p){
        var box=projectBounds;if(InTail||box.Width<=0||box.Height<=0)return null;
        foreach(var z in project.Regions.Where(z=>z.Start<=Global&&Global<z.End).OrderBy(z=>z.Start).Reverse()){
            if(z.Area.Hit(p,box,z.Kind,6))return z;
        }return null;
    }
    bool pendingVideoTap;Point pendingVideoPoint;
    bool PendingVideoShape{get{return spotMode==2&&zone==null&&!videoBrush&&videoKind>0&&videoKind<4;}}
    void PlacePendingVideo(Point p){if(!PendingVideoShape||!projectBounds.Contains(p))return;StartSpotEdit();RememberSpot();zone=NewVideoRegion(videoKind);var a=zone.Area;a.X=Limit((p.X-projectBounds.Left)/projectBounds.Width,0,1);a.Y=Limit((p.Y-projectBounds.Top)/projectBounds.Height,0,1);zone.Area=a;project.Regions.Add(zone);CommitSpotEdit();SpotControls();Draw();QueueSpot();}
    bool PickRegion(Point p){
        var hit=HitRegion(p);if(hit==null)return spotMode!=0;
        if(zone!=hit){EndSpot();selectedTitleCue=null;zone=hit;spotMode=hit.IsBlur?1:2;if(!hit.IsBlur){videoKind=hit.Kind;videoPower=hit.Area.Power;videoBrush=hit.Kind==6;}StartSpotEdit();SpotControls();Draw();LayoutImage();}
        return true;
    }
    void SpotGuide(){
        if(maskX!=null)maskX.Visibility=Visibility.Collapsed;
        guides.Children.Clear();
        if(videoSizeHint>0&&spotMode==2&&!projectBounds.IsEmpty){var b=projectBounds;double d=2*Math.Min(b.Width,b.Height)*(videoHintFree?Math.Max(.005,videoSizeHint/100/viewZoom):videoSizeHint/100);var ring=new Ellipse{Width=d,Height=d,Stroke=Brushes.White,StrokeThickness=1.5/Math.Max(1,viewZoom),StrokeDashArray=new DoubleCollection{4,3},IsHitTestVisible=false};Canvas.SetLeft(ring,b.Left+b.Width/2-d/2);Canvas.SetTop(ring,b.Top+b.Height/2-d/2);guides.Children.Add(ring);}
        if(spotMode==2&&zone==null&&VideoFlashVisible()&&!projectBounds.IsEmpty){var b=projectBounds;double pendingRadius=(videoBrush?Math.Max(.005,S("brushSize").Value/100/viewZoom):videoRangePref/100)*Math.Min(b.Width,b.Height),pendingRadiusY=videoKind==3?pendingRadius*.4:pendingRadius;Shape pending=videoKind==1||videoBrush?(Shape)new Ellipse():new Rectangle();pending.Width=2*pendingRadius;pending.Height=2*pendingRadiusY;pending.Stroke=Brushes.White;pending.StrokeDashArray=new DoubleCollection{4,4};pending.IsHitTestVisible=false;Canvas.SetLeft(pending,b.Left+b.Width/2-pendingRadius);Canvas.SetTop(pending,b.Top+b.Height/2-pendingRadiusY);guides.Children.Add(pending);return;}
        if(spotMode==0||Active==null||InTail||zone==null)return;
        if(zone!=null&&(Global<zone.Start||Global>=zone.End)||videoBrushGesture)return;
        var a=CurrentSpot;var box=zone==null?contentBounds:projectBounds;
        if(zone!=null&&zone.Kind==6){var b=a.BrushBounds(box);if(b.IsEmpty)return;var outline=new Rectangle{Width=b.Width,Height=b.Height,Stroke=Brushes.White,StrokeThickness=1.4,StrokeDashArray=new DoubleCollection{4,4}};Canvas.SetLeft(outline,b.Left);Canvas.SetTop(outline,b.Top);guides.Children.Add(outline);PositionCross(ref maskX,b.Right,b.Top,()=>{if(zone!=null)RemoveRegion(zone);});return;}
        double r=a.R*Math.Min(box.Width,box.Height),ry=zone!=null&&zone.Kind==3?.4*r:r;
        double x=box.Left+box.Width*a.X,y=box.Top+box.Height*a.Y;
        for(int pass=0;pass<2;pass++){
            Shape ring=zone==null||zone.Kind==1||zone.Kind==4?(Shape)new Ellipse():new Rectangle();
            ring.Width=2*r;ring.Height=2*ry;ring.Stroke=pass==0?Brushes.Black:Brushes.White;
            ring.StrokeThickness=pass==0?2.8:1.4;ring.StrokeDashArray=new DoubleCollection(pass==0?new double[]{2,2}:new double[]{4,4});
            Canvas.SetLeft(ring,x-r);Canvas.SetTop(ring,y-ry);guides.Children.Add(ring);
        }
        if(zone!=null)PositionCross(ref maskX,x+r,y-ry,()=>{if(zone!=null)RemoveRegion(zone);});
    }
    void QueueSpot(){heldClip=null;SpotGuide();dirty=true;if(videoBrush){if(!seekTimer.IsEnabled)seekTimer.Start();}else{seekTimer.Stop();seekTimer.Start();}}
    void MoveSpot(Spot start,Vector delta,double k){
        Rect box=zone==null?contentBounds:projectBounds;if(box.Width<=0||box.Height<=0)return;
        var v=start;v.X=Limit(v.X+delta.X/box.Width,0,1);v.Y=Limit(v.Y+delta.Y/box.Height,0,1);v.R=Limit(v.R*k,zone!=null&&zone.Kind==6?.005:.035,1.25);
        if(spotMode==2&&zone==null)return;if(!CurrentSpot.Same(v)){RememberSpot();CurrentSpot=v;QueueSpot();}
    }
    void PanCrop(Clip c,double dx,double dy){
        var a=Active;double w=c.Right-c.Left,h=c.Bottom-c.Top;
        a.Left=Limit(c.Left+dx,0,1-w);a.Top=Limit(c.Top+dy,0,1-h);
        a.Right=Math.Min(1,a.Left+w);a.Bottom=Math.Min(1,a.Top+h);LayoutImage();
    }
    void ZoomCrop(Clip c,Rect rect,Point before,Point after,double k){
        if(rect.Width<=0||rect.Height<=0)return;
        fixedCrop=rect;
        Active.ScaleCrop(c,(before.X-rect.X)/rect.Width,(before.Y-rect.Y)/rect.Height,
            (after.X-rect.X)/rect.Width,(after.Y-rect.Y)/rect.Height,k);
        LayoutImage();
    }
    readonly TranslateTransform viewOffset=new TranslateTransform();
    readonly ScaleTransform viewScale=new ScaleTransform();
    void PanPreview(Vector delta){
        viewOffset.X=PanLimit(viewOffset.X+delta.X,viewZoom,stage.ActualWidth);
        viewOffset.Y=PanLimit(viewOffset.Y+delta.Y,viewZoom,stage.ActualHeight);
    }
    double viewZoom=1;
    void BrushVideoZoom(double n,Point before,Point after){
        double old=viewZoom,next=ViewScale(Limit(n,1,8));if(double.IsNaN(next))return;
        double k=next/old;ZoomPreview(next); // preserve anchor using stable parent coordinates
        viewOffset.X=PanLimit(brushOffset.X+(after.X-before.X)+(1-k)*(before.X-brushCenter.X-brushOffset.X),next,stage.ActualWidth);
        viewOffset.Y=PanLimit(brushOffset.Y+(after.Y-before.Y)+(1-k)*(before.Y-brushCenter.Y-brushOffset.Y),next,stage.ActualHeight);
    }
    Point brushCenter;Vector brushOffset;
    void SetBrushPivot(){brushCenter=stage.TranslatePoint(new Point(stage.ActualWidth/2,stage.ActualHeight/2),(UIElement)stage.Parent)-new Vector(viewOffset.X,viewOffset.Y);brushOffset=new Vector(viewOffset.X,viewOffset.Y);}
    void ZoomPreview(double n){
        viewZoom=ViewScale(n);
        stage.RenderTransformOrigin=new Point(.5,.5);
        viewScale.ScaleX=viewScale.ScaleY=viewZoom;
        PanPreview(new Vector());
        Visible("zoomReset",viewZoom!=1);
    }
    void TouchEvents(){
        var previewTransform=new TransformGroup();
        previewTransform.Children.Add(viewScale);previewTransform.Children.Add(viewOffset);stage.RenderTransform=previewTransform;
        Bind("zoomReset",()=>ZoomPreview(1));
        stage.PreviewMouseWheel+=(s,e)=>{if(job==null&&Active!=null&&videoBrush&&spotMode==2){if(videoBrushGesture){e.Handled=true;return;}var p=e.GetPosition((IInputElement)stage.Parent);SetBrushPivot();BrushVideoZoom(viewZoom*(e.Delta>0?1.2:.83333333),p,p);e.Handled=true;return;}if(job==null&&Active!=null&&!cropping&&spotMode==0&&selectedTitleCue==null){ZoomPreview(viewZoom*(e.Delta>0?1.2:.83333333));e.Handled=true;}};
        var points=new Dictionary<int,Point>();Point origin=new Point();Rect frame=new Rect();
        bool turning=false;double bearing=0;
        Clip saved=null,target=null;Spot initial=new Spot();double span=0;bool multi=false;
        stage.PreviewTouchDown+=(s,e)=>{
            if((maskX!=null&&maskX.AreAnyTouchesOver)||(titleX!=null&&titleX.AreAnyTouchesOver))return;
            if(Active==null||job!=null)return;
            if(PendingVideoShape){var p=e.GetTouchPoint(stage).Position;if(points.Count==0){pendingVideoPoint=p;pendingVideoTap=projectBounds.Contains(p);}else pendingVideoTap=false;points[e.TouchDevice.Id]=p;e.TouchDevice.Capture(stage);e.Handled=true;return;}
            if(videoBrush&&spotMode==2){Point bp=e.GetTouchPoint((IInputElement)stage.Parent).Position;
                if(points.Count==0){multi=false;BeginVideoBrush(e.GetTouchPoint(stage).Position);}else{if(videoBrushGesture&&videoBrushStarted){CommitSpotEdit();SpotControls();QueueSpot();}videoBrushGesture=false;}
                points[e.TouchDevice.Id]=bp;e.TouchDevice.Capture(stage);e.Handled=true;
                if(points.Count==2&&!multi){multi=true;var pair=points.Values.ToArray();span=Math.Max(1,(pair[0]-pair[1]).Length);origin=pair[0]+(pair[1]-pair[0])*.5;}
                else if(points.Count>2)span=0;return;}
            if(!cropping&&points.Count==0&&spotMode==0&&e.OriginalSource!=stage&&HitRegion(e.GetTouchPoint(stage).Position)==null)return;
            if(!cropping&&points.Count==0)PickRegion(e.GetTouchPoint(stage).Position);
            e.Handled=true;Point pt=e.GetTouchPoint(stage).Position;
            if(points.Count==0){turning=!cropping&&spotMode==0&&selectedTitleCue==null;if(cropping&&spotMode==0)Remember();multi=false;origin=pt;target=Active;}
            points[e.TouchDevice.Id]=turning?e.GetTouchPoint((IInputElement)stage.Parent).Position:pt;e.TouchDevice.Capture(stage);
            if(points.Count>2)return;
            if(turning&&points.Count==1)origin=points[e.TouchDevice.Id];
            saved=Active.Clone();frame=cropRect;if(spotMode!=0)initial=CurrentSpot;
            if(points.Count==2){
                multi=true;var pair=points.Values.ToArray();span=Math.Max(5,(pair[0]-pair[1]).Length);
                origin=pair[0]+(pair[1]-pair[0])*.5;
                if(turning)bearing=viewZoom;
            }
        };
        stage.PreviewTouchMove+=(s,e)=>{
            int id=e.TouchDevice.Id;if(!points.ContainsKey(id))return;e.Handled=true;if(PendingVideoShape){if((e.GetTouchPoint(stage).Position-pendingVideoPoint).Length>SystemParameters.MinimumHorizontalDragDistance)pendingVideoTap=false;return;}
            if(videoBrush&&spotMode==2){points[id]=e.GetTouchPoint((IInputElement)stage.Parent).Position;
                if(multi&&points.Count==2&&span>0){var pair=points.Values.ToArray();double d=Math.Max(1,(pair[0]-pair[1]).Length);var mid=pair[0]+(pair[1]-pair[0])*.5;SetBrushPivot();BrushVideoZoom(viewZoom*d/span,origin,mid);span=d;origin=mid;}
                else if(!multi&&points.Count==1){var bp=e.GetTouchPoint(stage).Position;if(videoBrushStarted||(bp-videoBrushOrigin).Length*viewZoom>=SystemParameters.MinimumHorizontalDragDistance)PaintVideoBrush(bp);}return;}
            if(target!=Active||saved==null||(!turning&&!cropping&&spotMode==0))return;
            Point p=points[id]=e.GetTouchPoint(turning?(IInputElement)stage.Parent:stage).Position;double k=1;
            if(multi){
                if(points.Count!=2)return;var pair=points.Values.ToArray();
                if(turning){
                    ZoomPreview(bearing*(pair[0]-pair[1]).Length/span);return;
                }
                k=(pair[0]-pair[1]).Length/span;p=pair[0]+(pair[1]-pair[0])*.5;
            }
            if(turning){if(viewZoom>1)PanPreview(p-origin);origin=p;return;}
            if(spotMode!=0)MoveSpot(initial,multi?new Vector():p-origin,k);
            else if(multi)ZoomCrop(saved,frame,origin,p,k);
            else if(imageBounds.Width>0&&imageBounds.Height>0){
                fixedCrop=frame;PanCrop(saved,(origin.X-p.X)/imageBounds.Width,(origin.Y-p.Y)/imageBounds.Height);
            }
        };
        stage.PreviewTouchUp+=(s,e)=>{if(points.Remove(e.TouchDevice.Id)){e.Handled=true;if(PendingVideoShape){var p=e.GetTouchPoint(stage).Position;if(points.Count==0&&pendingVideoTap&&(p-pendingVideoPoint).Length<SystemParameters.MinimumHorizontalDragDistance)PlacePendingVideo(p);pendingVideoTap=false;e.TouchDevice.Capture(null);return;}if(videoBrush&&points.Count>0&&multi)span=0;if(videoBrush&&points.Count==0&&!multi){PaintVideoBrush(e.GetTouchPoint(stage).Position);videoBrushGesture=false;CommitSpotEdit();SpotControls();QueueSpot();}e.TouchDevice.Capture(null);if(points.Count==0){multi=false;if(spotMode==2&&!videoBrush){CommitSpotEdit();SpotControls();}}}};
        stage.LostTouchCapture+=(s,e)=>{if(e.OriginalSource==stage&&points.Remove(e.TouchDevice.Id)){pendingVideoTap=false;videoBrushGesture=false;if(multi)span=0;}};
        win.Deactivated+=(s,e)=>{points.Clear();pendingVideoTap=false;saved=null;videoBrushGesture=false;videoSizeHint=0;CommitSpotEdit();SpotControls();};
    }

    void CropEvents(){
        int edge=0;Point down=new Point();Clip saved=null;bool panning=false;
        Func<Point,int> hit=pt=>{
            var r=cropRect;double x=Math.Min(12,r.Width*.31),y=Math.Min(12,r.Height*.31);
            return (pt.X<=r.Left+x?1:pt.X>=r.Right-x?4:0)|(pt.Y<=r.Top+y?2:pt.Y>=r.Bottom-y?8:0);
        };
        stage.MouseLeftButtonDown+=(s,e)=>{
            if(Active==null||job!=null||e.StylusDevice!=null)return;
            if(PendingVideoShape){pendingVideoPoint=e.GetPosition(stage);pendingVideoTap=projectBounds.Contains(pendingVideoPoint);stage.CaptureMouse();e.Handled=true;return;}
            if(BeginVideoBrush(e.GetPosition(stage))){stage.CaptureMouse();e.Handled=true;return;}
            if(!cropping&&PickRegion(e.GetPosition(stage))){mouseStart=e.GetPosition(stage);mouseSpot=CurrentSpot;stage.CaptureMouse();e.Handled=true;return;}
            if(viewZoom>1&&!cropping&&spotMode==0&&selectedTitleCue==null&&e.OriginalSource==stage){
                down=e.GetPosition((IInputElement)stage.Parent);panning=stage.CaptureMouse();e.Handled=true;return;
            }
            if(!cropping)return;Remember();saved=Active.Clone();down=e.GetPosition(stage);edge=hit(down);stage.CaptureMouse();
        };
        stage.MouseLeftButtonUp+=(s,e)=>{if(pendingVideoTap){pendingVideoTap=false;var p=e.GetPosition(stage);if((p-pendingVideoPoint).Length<SystemParameters.MinimumHorizontalDragDistance)PlacePendingVideo(p);stage.ReleaseMouseCapture();return;}if(videoBrushGesture&&stage.IsMouseCaptured){PaintVideoBrush(e.GetPosition(stage));videoBrushGesture=false;CommitSpotEdit();SpotControls();QueueSpot();}if(spotMode==2&&!videoBrush){CommitSpotEdit();SpotControls();}stage.ReleaseMouseCapture();};
        stage.LostMouseCapture+=(s,e)=>{pendingVideoTap=false;saved=null;panning=false;videoBrushGesture=false;};
        stage.MouseMove+=(s,e)=>{
            if(panning&&stage.IsMouseCaptured){
                var now=e.GetPosition((IInputElement)stage.Parent);PanPreview(now-down);down=now;e.Handled=true;return;
            }
            var c=Active;
            if(videoBrush&&spotMode==2){stage.Cursor=Cursors.Cross;var bp=e.GetPosition(stage);if(stage.IsMouseCaptured&&(videoBrushStarted||(bp-videoBrushOrigin).Length*viewZoom>=SystemParameters.MinimumHorizontalDragDistance))PaintVideoBrush(bp);return;}
            if(spotMode!=0&&c!=null){stage.Cursor=Cursors.SizeAll;if(stage.IsMouseCaptured)MoveSpot(mouseSpot,e.GetPosition(stage)-mouseStart,1);return;}
            if(!cropping||c==null){stage.Cursor=Cursors.Arrow;return;}
            var pt=e.GetPosition(stage);int v=saved==null?hit(pt):edge;
            stage.Cursor=v==0?Cursors.SizeAll:v==1||v==4?Cursors.SizeWE:v==2||v==8?Cursors.SizeNS:v==3||v==12?Cursors.SizeNWSE:Cursors.SizeNESW;
            if(saved==null||!stage.IsMouseCaptured)return;
            double dx=(pt.X-down.X)/imageBounds.Width,dy=(pt.Y-down.Y)/imageBounds.Height;
            double mx=Math.Min(1,Math.Max(.02,2.0/c.W)),my=Math.Min(1,Math.Max(.02,2.0/c.H));
            if(v==0&&fixedCrop.HasValue){
                PanCrop(saved,-dx,-dy);return;
            }
            if(v==0){
                dx=Limit(dx,-saved.Left,1-saved.Right);dy=Limit(dy,-saved.Top,1-saved.Bottom);
                c.Left=saved.Left+dx;c.Right=saved.Right+dx;c.Top=saved.Top+dy;c.Bottom=saved.Bottom+dy;
            }else{
                if((v&1)!=0)c.Left=Limit(saved.Left+dx,0,c.Right-mx);
                if((v&4)!=0)c.Right=Limit(saved.Right+dx,c.Left+mx,1);
                if((v&2)!=0)c.Top=Limit(saved.Top+dy,0,c.Bottom-my);
                if((v&8)!=0)c.Bottom=Limit(saved.Bottom+dy,c.Top+my,1);
            }
            Guides();if(fixedCrop.HasValue)fixedCrop=cropRect;
        };
        stage.MouseWheel+=(s,e)=>{
            var c=Active;if(c==null||stage.IsMouseCaptured||job!=null)return;
            double k=e.Delta>0?1.12:1/1.12;
            if(videoBrush){e.Handled=true;return;}
            if(spotMode!=0){RememberSpot();MoveSpot(CurrentSpot,new Vector(),k);e.Handled=true;return;}
            if(!cropping)return;Remember();e.Handled=true;
            var point=e.GetPosition(stage);ZoomCrop(c.Clone(),cropRect,point,point,k);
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
        if(c==null){guides.Children.Clear();player.Pause();still.Source=null;return;}
        if(InTail){guides.Children.Clear();player.Pause();media.Visibility=still.Visibility=Visibility.Hidden;return;}
        LayoutImage();
        player.Opacity=!cropping&&(HasZones||c.Masked)?0:1;
        if(Native&&!c.Colored&&!c.Masked&&!HasZones){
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
            if(c.Photo&&!c.Colored&&!c.Masked&&!HasZones&&photos.TryGetValue(c.FileName,out saved)){still.Source=saved;return;}
            var snapshot=c.Clone();Pump(snapshot,position,playing&&!c.Photo);
        }
    }
    // One bounded raw-video stream, a reusable BGRA buffer and one outstanding
    // UI dispatch. Reverse playback only buffers short chunks, never a whole movie.
    async void Pump(Clip c,double offset,bool animate){
        if(animate&&!Native)watch.Reset();
        var owner=new CancellationTokenSource();frameJob=owner;var ct=owner.Token;
        bool zones=HasZones&&!cropping,baked=(c.Masked||zones)&&!cropping;
        if(c.Photo&&zones&&playing)animate=true;
        int fps=animate?Math.Max(1,(int)Math.Min(30,Math.Ceiling(c.Fps*c.Rate))):1;
        var regions=project.Regions.Select(z=>z.Clone()).ToList();double global=Global;
        int sw=baked?c.OutW:c.W,sh=baked?c.OutH:c.H;
        if(zones){sw=project.Clips[0].OutW;sh=project.Clips[0].OutH;}
        double scale=Math.Min(1.0,(animate?960.0:1440.0)/Math.Max(sw,sh));
        int w=Math.Max(1,(int)Math.Round(sw*scale)),h=Math.Max(1,(int)Math.Round(sh*scale));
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
                    string filter=(baked?c.Transform+",":"")+"scale="+w+":"+h+":flags=fast_bilinear"+(zones?":force_original_aspect_ratio=decrease":"")+Engine.ColorFilter(c)+(baked?Engine.Spots(c,w,h):"");
                    if(animate)filter="settb=AVTB,setpts=(PTS-STARTPTS)/"+Engine.N(c.Rate)+",fps="+fps+","+filter+(c.Reverse?",reverse":"");
                    if(zones)filter+=",pad="+w+":"+h+":(ow-iw)/2:(oh-ih)/2,setsar=1,setpts=PTS-STARTPTS"+Engine.Regions(regions,w,h,global+frame/(double)fps,animate?span:.001);
                    string filterFile=Path.Combine(Path.GetTempPath(),"preview-filter-"+Guid.NewGuid().ToString("N")+".txt");File.WriteAllText(filterFile,filter,new UTF8Encoding(false));
                    string args="-loglevel error -filter_threads 2 -threads 2 "+(animate&&c.Photo?"-loop 1 ":"")+(c.Gif?"-ignore_loop 1 ":"")+(begin>0?"-ss "+Engine.N(begin)+" ":"")+
                        (animate?"-t "+Engine.N(Math.Max(.001,span*c.Rate))+" ":"")+Engine.Input(c.FileName)+
                        "-an -filter_script:v "+Engine.Q(filterFile)+" -frames:v "+count+" -threads 1 -pix_fmt bgra -f rawvideo pipe:1";
                    int until=frame+count;
                    try{using(var proc=Engine.Start(args,true))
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
                                        if(c.Photo&&!c.Colored&&!c.Masked&&!HasZones){if(photos.Count>=6)photos.Remove(photos.Keys.First());photos[c.FileName]=bitmap;}
                                        if(animate&&playing){playStart=offset;watch.Restart();}
                                    }
                                },DispatcherPriority.Render);
                            }
                        }finally{Engine.Stop(proc);}
                    }}finally{File.Delete(filterFile);}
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
        if(voiceRecorder!=null||!playing||string.IsNullOrEmpty(project.Music)){if(bgm!=null)bg.Pause();return;}
        if(!Same(bgm,project.Music)){bgm=project.Music;bg.Open(new Uri(bgm));}
        bg.Volume=project.Gain;
        if(bg.NaturalDuration.HasTimeSpan&&bg.NaturalDuration.TimeSpan.TotalSeconds>0)
            bg.Position=TimeSpan.FromSeconds(Global%bg.NaturalDuration.TimeSpan.TotalSeconds);
        bg.Play();
    }
    void Pause(){
        CloseTracks();if(!playing)return;playing=false;ticker.Stop();watch.Stop();player.Pause();bg.Pause();pipPlayer.Pause();StopFrames();B("play").Content="播放";
    }
    void Toggle(){
        if(Active==null)return;
        if(playing){Pause();if(Active.Colored||Active.Masked||HasZones)Preview(true);return;}
        if(Global>=Total-.001)Seek(0);
        selectedTitleCue=null;EndSpot();Draw();seekTimer.Stop();cropping=false;playing=true;playStart=position;watch.Restart();
        Preview(true);SyncMusic();ticker.Start();B("play").Content="暂停";
    }
    void Tick(){
        if(!playing||Active==null)return;
        if(InTail){
            position=Math.Min(Total-starts[current],playStart+watch.Elapsed.TotalSeconds);
            if(Global>=Total-.0005)Pause();Display();return;
        }
        if(!Native&&!Active.Photo&&!watch.IsRunning)return;
        double now=Native?(player.Position.TotalSeconds-Active.Start)/Active.Rate:playStart+watch.Elapsed.TotalSeconds;
        position=Limit(now,0,Active.Duration);
        if(now>=Active.Duration-.0005)Advance();else Display();
    }
    void Advance(){
        if(!playing||Active==null)return;
        if(current+1>=project.Clips.Count){
            if(Total>VideoTotal){
                playStart=position=Active.Duration;watch.Restart();Preview(true);Display();return;
            }
            position=Active.Duration;Pause();Display();return;
        }
        var c=Active;bool native=Native;
        cells[current].BorderBrush=plain;current++;cells[current].BorderBrush=accent;
        bool seamless=native&&Native&&Same(c.FileName,Active.FileName)&&Math.Abs(c.Start+c.Length-Active.Start)<.0001;
        playStart=position=0;watch.Restart();Check("all").IsChecked=false;Inspector();Preview(!seamless);Display();
    }
}
#endif
}
// UI done

/* GPLV3_PAYLOAD_BEGIN
H4sIAAAAAAAC/8V9W3PbSJLue/0KBF8sRdDqdvdMz854oiNomW7zjCxpJbk9fjsgURSxBgEuLpK5v/7kl5l1A0l1x76cjt0YSwKq
srLyfkOWHf732/Xn7Lf59fxudpXdfn53tbjM6P/n1/dzkx3/73fbdmVTZz9Ps5/+nv2fobbZTz/++Ddjsstmt2/Lx02fnV2e8y+z
D6212X2z7p/z1mYfmqEu8p7enmaLenWR/XPT97vuHz/8sO7WF037+MOvJps/2Xbf0Kpll+1suy373hZZ32QrWj7L6yIryq5vy+XQ
24yeXdKCW/yxtJ3JmnXWb+jNqlzZurNZ0ayGra37aUbPZ6tNXj+W9WNW9li+bvosr6rm2RYX5tR5+b/b1ubbZWXx1MPGCtpsbdu8
ym6HJe2WXemOtG6erencU4a4suveQ7NuWtM5bOAoTb+xbfatrIsOoD837bfuwm2ib3V4Lds2XZ8deXfX5qu+XBEc/HKGvxa2Kx9r
WxjCWp9/o8ef8322b4aWASuaLfDZbdxKjBZLiLMKQZa92xP0dd/mXT81/R+euKx7WxdyT49D3ub0sx3vaA52JOTjCkFPfP6cjtM8
tvn29WtaaAvQu4Feoetq7TYv6SksF3AIzGCRsu+yoaOVCPQvhHlAfJr26Ek8YV44k0c5QYVTuB3fApZ8t6uI2mjnrsG58nqvtwH0
EaiVzTsgA5QI1C/3DGE+9JuGYfzaDNkqr3kl/A2rMLb0/B0doWmYEr5sbJ09EyJ2Nv8GcIABD88Uf8L5Wru2bQvaJswpzqegcLNr
6Uy05w0tf/y0KdVkCer7Td7jIs0mfxISiUgo4kRhwAP4sjO97vZRyJ9W2GblGktmz2W3OZ/6LegMK1s+4eWhXWHJwmZ0D0DUo+2Z
aflF80z0RT9Gr+KZiIz99vQ6bptgWwl0WKTOavtsGM6Ab8Dpl/tWN89+3aLBmkwzhF/lzwav9nbVC5Wz3Ov4NmorONy19okkj1AG
CJdwVth6jzvCIWRNeRFw5t03/RNz59C2YKmWzyNPXbBcoJtucPF4EJdiVrbtiTcIfd2OGKlcllXZ4zIUzUdvKcbSFNuXa1AgEX1R
rkGS/zhcj8DC73DomBDAInxGxswHWst+z7e7itZ9CYJuWG0CxxPqNharGPqpLxkjzN3Z2uphtwPx4y7v6G81YGHE2FVJC9aEQj5R
vrVG4eoOCKtQzuOFRiROb++Z6abuaRORnmDLUyWtMyNy8UB1GyIXpmwlFNJbXdYxiHvDxET/Kh2ZMJ7eE3VUzQ6kwQCoUBJBe3t1
jLyIYfpN1j8TdfSW9KY5e3NOZENyr2ddI8oXyEkuF5R99tM54ZxEhNAXBJMyv3ksnxzdVfaRhANr3Y6VvKrdaXyDtNwPLB2VUPyt
Y9fCn+oV76si75U7DstfPiYdcUVysiX5Z7/vKgh3426itaKeSXi20CV7JgWGOpEuF7LxkshPxD9vavymHd1x2K61/z2UrVV8M/wl
sapXQEtLRNF+o1/lnRFhUkzlFgWskuUzmQFbXAWpHRgQ9FbeK26KjGQw2S7N0NGxoBkEEpA7xEFJf/D7Md7umy0jrVwdkcKQFnKu
LF/RA8yBhKceKo/O3Q61OTzGiLnxQlkwbRGT5RUBNDxu+JFtXg9rMh+ICVqjkq5rWMpApxOyoTNhPtGGdNX1qtnuiDkJA0qKtEhe
QgIYd79ESXoTkZ44IplFlmXdnkh5S2uuDK1MfFMH0bAESzSr1dDCwJDNyA4TZDbFsOrFNCLriUi4GEgdA+f0FoRJSUvAhISE6CyB
/yx0xZYfq/ahBlZ3fU7nSUXrsxV1Fy4DCFEMOwSDpFjMNxsSkSIj1BqzSq8NsZcDlXZY6Mk8EeUtgUa/W9KV1n2pWFZbgnAHpmBo
8PeCCDgvQFbEMDC3BCpa7Kl0zMpbujex1HrA7XriMAF2ooWOdZXTViJuRoJdjCrm8LIGfNPMwkB3YhvI7DcEGAFEC5HNyEep2Obx
JLjDnyH37nv6Vwd5OVRFsL/dA6phiJsIEhUlID8WJUwN62D7NRDNbM683g3tDgcHfRIbtp2Y+0w0TacSvmhYPcPoYNZ8aspCSJI0
GuE+K0CkrTzsABJTjzEkVr0/+ApHMKxF6PItyVa6+ScQGj1BNpft83Z/oZaCWAK4ryCOSHAPThoZtx9xoQqVoZNtIyvAbV039WvA
4j0FJXLVO2xxNcQUPcsDkCKEOLFmJMdBMJCVIj9WbBnTo7iN077Qw/zu0302u36fXd5cv188LG6u7/HwjxekztZlLTvy+5OHSMdM
xDzl+3Vc9LPno5NWuCzk3cqJGNxbm9OpvL57XZV0BVX+rHJdTGraKPWtDHs2UxUtRIJ2WwJJxJpQZmR8ebgtuXuM6Bhs2Ph+z5wl
IGx99dGIOvWWys446LNsntNm+oh4hkVBV96xiskmpHIn9NREX7DdhK9kEoyaCUG2BzXEMo7gJV85r8v/yQO+icwmopJpEYFNEOU8
Z7Y/YVAV+Y7ZDj/s8rZ394B3DLEM0XnebXBFojAh0oN1EYyDqWKYsF6rOmEDFn5cbcgEXIlVopKezj1UrB8YuBK0XlXAhAIeKbGJ
wmRgH5TOr2JrkP81WbJ/hQexcfwUI2OWTVYNrUXP4HcTRYUtFWDirtrvqZcdLc+rG7Wj9M8eyeDu/JHY9RDPBZMJewmiH1kr5OSn
4KdmIDaPsPfMMpAFiNjIdO0QnARHZ0GapB3ox6pkaoPvVNZr3IZlkSgEx/JpxU+EOyJmIDH9HbqN/seuhl5jHuB544Rk5o04/BWG
ePmUi4WOO7vVc4IQSPNXAylDL0dMIkfO+LC0nB4zi4UKOXhKGPlTXlYMqhjvZsfcLgYqEV4HW4jEak0rw0Xgy4I+fRL3g1jm2VaV
vwnC0ZMdkzv4FDyvVoI/AssGW2N7XdqA+NWt4VuARaUeqHgphIVPbDPUhK6cjVe515z1IhQfbCmTe8VDCrUHMHLjsGB7sl872N0c
3hBjWkNPAj9hRmi2Dvs8WdmAf0EWmoXcJht5T0JjthP9gqu6Ynv9uoHJ0U2M+kRsHQjliburl5fLjnXpNCottC1ry+oaNgQCXGtS
5d4pgn/hd5Zwhd87kFvN+3s/w/R0SeKOKZZeNupVkp4pwSptxIfQF0o1kdniIbPFhQ6cgO1YWApWeQ1eNwhmp1YEUnbZSB2V9lkv
xgcPgwBfrDn4Fe6BNG0nhgFtK+EhPiQRAFnThQjnHYvloGtyQxw7TMXZFYzTxSAOIiKGV9pay04sBGNLf21pDSaMNxfkJbDreQnX
0+n8SeSPTtRVjsWRmAUICpGMoz9vEznP8S1hy5hZxcPooZRulv9lWYJj+cBbsD1kZ+MWzRPBew9TNW+LbOGQFl6PECn8KAK55L+R
e1rCDhNjFysUsCkIejIlc7Bm80g6j352D5DL1hR7RC+mDpWrXKxEv1En5h1LekESs/1qqHIfbdsCDRVZf0P+iGBILeAZRO+I0Kq9
GGP5tqHngofLx2bJquLFLRHu6J7dGyKoZZtDqE1EO6pUDmaE8qhXH6pbjdet/BRIidyYprJK+Wf5uURf+e3CIaGmiyG5oPdDcm71
LX8UIf8p/y9CwiWJq6b2YXHvLEEqBZOANuDHTfQ48/jynDRU+wRBWoutJYJVTfQAsDqJhMqDfcH6RGoIE4mFnx0SDl+YAEcWhX9W
dVJ3oFAyUSiiS0IIEXhAxMZMRlBMlGzAcg1t+p3gUlIl5sCjsNXYMWMJzy+Zs2/kpdoKIr4uSIiICyuoIfOUNJ53wYXyVhnIJWcl
LA+bsxJksD+HRpYDiuBOqYL8+24qdgm2LyvbOrdA3coQtJfniIsC2wq3kRDow3tY08VsmEIvm1bifAXAE0GTiJMyXZOJSpFUVWYU
GIscSvHNegQBJWKhxLMWOMNZWUyfM2BYLd6MY7KNCzWFowrBMz5JVu7YcTScr2gqdfmC3UBX/7F5htc6hTosGiuE7njOLfuqM2N2
ZaSOncy+acQI1z8QBwRC5PSECyo72m3Vm4uMTsIq0QSQySH7EcjgShNeTtlSoL0YRVqP3aPxqj8yJLyflq3Liq2qrllBoxfCrnqb
8keN2CvaJURux8wlmaSC1JiiTbJ0+zrfIjFV7U1V1girdcPSo8ZZBd4bcMzCCI2jYBq2mxqnTpFNIabcwgop8p6ZYzvUzolld1dI
YY3YwpJMMms1FGBiGKIsGmG3S9DrGOQYXiXEH9OQN/tdKLftOKDWWscGiIQ2HOjiA4o3drh3sp2R7V6GJWXVsdyT+AwJYETGw8l+
usje5R1JplvvkIgbOSO/UIPNj5zFK44YUEyU7s/OiEPsAdrmIBB96wL8HA+GFUineGrEaXG2nNAVokOFiWIXeHxrexeSdPsjYEy2
AuzWnKwGBD04TD7UVbktsUYaw3ay5dDrU+eUnBay3+VW6OGalaWJfUh2WPXn5T5FB2vBUi5QVppmj2TEQ9J2LJdY5XFwrOyHXm3x
sPj4fKSw6+aZnONHKyczLk20Jue8lJwWLE0mIPDHU16Jfu4CSpf71CfkC+b8B5nJWw6NAzHqCYhTm4AVZVDItUUuUYxr78/GYSZS
fRXso1zvwuW8GcZnRKc0hYsYAxEN5yQdNGq0jzZvfO5MaaxrQDIihxHK3ORPwnQktNmFS21Z8iiqoZOgHJYguFiiK4YklQiZR5LR
5bjWElevg1jWwFFEqS7nSDoZcWVawTgO6MZOBJjSO3ocdoHcakuxz1RDCIaNOoUsuvzNMW1IEHPofIwlBnJ0aUaPKqkpDuknmCCW
4Ata2k1erafK3/wriUEQ7ozGEAHKlBmZzyah0SjgvRWWcQ6+xMgkvyf5bH8MW4SDE+W4lARyYraS+9qUO1FB9CbT6qXHmwY7fJ59
VbarYQs/ABZ+UikCGoHFjjeMICfQKAsYOjminFl2z+Yi3RIb8Uk9yFvEYFidvPmRg7wdbAdCOfLIHSK7APDnC8gRl/f4LHkPccrv
hGE/AD0z0lavLxlkxIGx6pWy43WTXB5UKZHIEnqabN3Cq31YTC7ETJex2tRN1TxCmZBvmXMaM+AoCgoR22froSJtXjHd0IEflTv0
eThDZIS9eeNU0JfF7U0kOHoE92nNgtxajrllP/2YvSc0bJf0+pu///0X8JTpSPDCpeJArCMRR6oa0udIYoIGzfW4M3Sh4kEYjKVC
KislF/ycAxE4rOYs6dLYoyDiX5akQ8bbJDjL3H5ZGjJhCyN5FT6gIF4EKpmt7apkglGRfEQ9MhH7THljxiwqqlAT46sKGTSchIto
elVZrMic48BWTRqqj90s9gvFJqdf2xrSlZ1IEukwvmMTl22TqbC75FRboTLi2leKTD2Zx+bBpZnj2OTb+8tFxLe/u/qsSwmoxRpI
b3dUwuUOpvr5VZeYNKJcjAvToQQEEWtCHjFLOWyPi+m625HDL0lZzg+HMBbSNZAC3QaUbRGv1zqzF4Ndb803a3e4MUS5c0kFcw4X
IsYbgqnRBPOn3htEUJx58uRzNoX67/lq1bTOFFcR9LeQ1BBSKl4AQPGXL8lzXVmRHXsfc3vLYDwy85D7FpVPHI+B0VONi2aPo+H+
IqW6B9twrRHoqm7031BGAa3xpcCQMI4RsI7UJ3TDbtdA6LUhUBiKB0JNCIPw15jYPjnbTi3j3+NE+4jq4kj/gaGq1sY4MOZ97lIt
xeQljb24oFhMtU5EWONNBHe1fzlGsZrmspqmWWtVSVBk/5AMXX7OxqtE/aDsV4SwfRRkPEqUvsqHUMXLlBrX0UKQnAvYnlBiRd6V
1Wzg8n+1F2fb+X1fFHfMnRDOiDW18IM8q7jiZf7mTGX1Cjl2pKfptCIo/AEOkUM0LhArTE4wzkQPujoPNULOhmUVQcKv9Z5wFImL
Mn943x1KcoaIJdJzsBXFDSe+aLrOdq6SIA85stECXGHSu6IEEQHTmB9Hqt5LC6GNQlBJ4pmJbuqkB0Mdqw91zLSKkr3RqV7ZY94W
FepOYGtLEdNeQvAcUuSCqsRxgWCBHcXvpz5YjEvnrUaFk/lec/YhQiPEWZNrU4IQtXYiLKrFZVyp0VkCXOS5K/ZyYa4sK85ReuE3
3uTdC6kWwhTLK7GeJfnBq5xMvLwFbjS+lCiv8U56IB+Z1rIEtjt1p9O7iM7mJfgUPgbBjg/b4lK+I3F4CRh6WyG1oYR+BPMOc5qF
K+wOBQd17xLmaRiKXV9Y7bWkidhwSuqOEkOH5Xu6AgG25Ki+y5C6sI6YG1tkVqBPfHR+CocRzi5S009NNWxFq5GkaVoiQvwtSUc6
UyBKMddmkj8+gqCRty0dpAFFfPi+i7LUQeUr5MaFUMU0YyUrVVkEQGI4NQfrv9LyZLO0JBKAEo1+hby+Or3iyCD1VLPLduz6OEtP
/+dOFGKaq1zKCCOWhByKrYeQ+wy2gluIaeeXWKdek7Gi6vQDXc4JXZoGSo4EjL0GFGFkggbsSDID+X89qQijhN6WGJNo5zUKoVjm
HY2IjTYbmzRCT7UNipWET6RSL/1+o2A6Gwbk9pC2YVuNE3qbfcc2sJZ58SJnIT4dPXGERs+nbO9td3lduriSSInjob7yu1greVYM
rcTP3OqyoGgwklzNVqoHmGY5RhvKAQkrUpAXVPv/1zPnItRa+O+1WIHTjKW+WHukh8l06LnOzGZ7m7cSuo0eEc0ZxZ+cMbkTbdVK
ibVgJjIyJbAkQQ1/FDInkN5BDkOdTKfFVXWrpRFjSjOZXJArl+CN6ZfitqLh48vxFKAQqR11Mvg4PU4PchBG+J+nh6nLkLLlrlp8
20g1gEaNiPW6ptaCE0mAuz3hS8U5DbVnQvTLm8VMVShJDmWt6h68RP0wuXNXYSEZSKaOulEXJFhwSs+RdE29y/jqtKIjurBDetQK
ySeNWh0FMLbh8gqlrDmbF2XngkoSKG5Wq7xjy0zcUaTUkcFAYEEqLOGjYhUXV45L2I+DLzrUM4/3I+Uk8sTSGYi/LINddILxl+qN
MTvLHSn6JTPDcXqm0gpJpbNxzb7cx7mYloLBEKWObv3FC1ePSjIX+d6V24RfyuZMAbzKemglOijUIIrK20nqGCQtA3+G7kYecIQm
KenlxDNDoh6GWzIVpd0B7U5PkpIwnlT+CXuXwCGHqITszyQyJPKA5R3QHqI5+3Neg4WHCrsuvgIt5Ioi35H+FYccLlIpXhcX6ofo
MOqGv/feoIhO2eW8qpRaw6ArJWV4EruEwrvEzWDLSA+5IQHTvfj6VHkD0LrgphhpJBt9GVPwQqNELasNrzJC3roDJUu2uUu8yU65
xp7kmoHjgjtr29d98xr/K+VfvuTPYZjXAeRlLfECSQRaLioR3B3JhKe5QSyhFJrEAunlpRVpu2aFodek2WpXIxG4RsM36mtHYqJQ
V0I8BNYuREZR8DECEH4CkhRx2KPUDAwO7OMlx1kMzJEk30kKesZd+kR2kWZTDkRhVIaEYDz8MOjQCYMSaWiuHeyGrTgZ/IhzdHyl
k+nRK8qnpmthRxqemSXeigtmUGkT61X3MOnSfEsad4o2ok1Dfye/u3DJqy5oQJc59ilvVs5Voa0NJMUJ67nEomsuQy9QBYmyQTgJ
9B6s3LJWvpOiSW89lFr2lxx2aopmWPbroeJ6qS5kHehqmupJ8LzOnxouW2TLI3903TZxBZXrbgjqiWu1ohIruD3TbJIgKqmrNv1+
x7ZiI1V0RF6+jIiIdFXlXRe1fExHYQmXNx58b8No80wOwQySc3tFKLgZPWrQC+OglCuy3xHEZ83G5LyTTAABzm0mWpUPwFBh5M3I
o2gfQe4uK1qDAwZRO4gJdgGUejHAmhZUIYrsNxBwh5qXZlsAv6H9tFyRMxBsTYDGOKgpYTOrBYwOQ+4sXAm/kLodcZAXLKn43648
KGaxqEJwS8dqim4K2ljZAomBqfaBacV69s3uBb0i+MqwthO4RdTqxEEEqRey2dF+p0MPlGknARASyOQH70tPaHfaorMJeIgKmW5A
qaIdqxlNNvZlPUAYDDXLUTV8Q0AZLM5CyzgpiYbURkoXtVVExICEiuRcUprDqc2lZTc/zQeBcpYoc9nmWiS6WCdJtPpAVMahWCf0
1ePDdpLWi6ty1tpNK25gjN1QGxRZ+9K5Rb6ZT2KKOszdVhEnasXIOo6OhqYftgGS20RZi1ZWRzrOm3ZaX7Wz/VD2e2+XGvGguVTl
7Gh4M4WwY+VIP5El/D9acGzNURUm507j2w6pHEpc2tjvNeLrZ6d4DC34gyaQ4oi2j/RwTMeQc1CrYsNd140kgCM7kN7uuRlMkkIw
9vYxb41oUpuuxfJOMM6Fe77cLA6mGqY7XVB0x93Np3NfthTDH/lRp45+WKGXm9ESjsvi5ZxLD9uRy9Fd9ogJetghhCy1EZr7YZ4N
bOPx0EZH0VvydDVVUjIH6PHUXP7RolAU3gHKjfMJ1NwvLIdFnje2PkhCQVDZau0LKVw6s4Ass1IMxdqKxX1IHYv0cRsRLE9lU3Ej
Hh9uqKRkj3s4mxWqG9eqjENVXb5qm66LF9ISjRd4QaTCyXt21jAH5OK851Hmkc4kftnHRMSWJT5wYz4IczxwQPMj2ahm+HTBsBkX
zqnvyrs7z5GEtOsVRBv6MwAmRJE2Y5oYaqRFOPGOAKUWP6inxdj620U2C3mZB+sCqpPotyHBgXaw1salN6BxrZc+CG+6tjPQrNbj
SEeFNAFyvWFtpemntU7thZTbhTkOhHbVaQZKc02ubEJyYi7dwWYkSQOpGZEmt9BuTGazNNPExepxICupxfC94JJwkljfQc8TqtpY
0+VHYTcS+XZV6nENrc/bartn2zsOZFM+5JOME+hwb6K1JV11BAtuUskjTBJpXzAH5SEonhMF5I59/AQnC2IkWHWsNAbHyHVugLSi
kPjcNlouc3wbl8/Oe21RgpjjgA+S+oI2w2mJsxNUoshzUbNQt6v5ouZZwaD34MTpzArxP57dAUeV3hfnIdnAIRZzAnzICRWKU80d
a1yEPaY0J5XW3XH60I164Hjv0bqPsJvWbfW4Ru5EcaVvbiCP68ce5x1kqIwrgkMdC0F6BEB/i9wloIZzUEYBJniUlqcLCLe4tc9f
FBRpmRL/KSQ/3mtBEnuTrvwC+S3kvLhNpnRGhI9JuXJmF6gZFzl02Zu/sjB988sYhrewMV0S4s63m7Lb0j559RVaeKLws6TcfNmL
pEYFXX4iA+/u3IFQf9i62OJBtpUX0Yyry8kK6iU9B8sjF2e77AP0q3Owv695I0rxvleig+kmH8vaO7eBZhX80HF7YkaFG47gzxKG
VmisLsLQM7ftdVH00IdhBJDcj18KRynO6XL0srWHTwIbrCpx8S6GAWDqfCv/kPQ+z7qIb8L76A7gsJE9RxlhJchEsgXENqqqa8mZ
wfGkjlHdD04jbJXW8IRAMQ2Pi3OpliDjpwv7rmNKQ8J7WydldeEk0QATd2UamXXI36c1HpDOXXLc7Mx12Y6uUStvzoULZdYWRx94
LsBW1TaDE1ntI2N07XBd7+PnVHNKydDRdX2zMRlIDVewa7gYPxxFgO8OECk3KmIbV5uwzkZ4guw7yLWJhuaNLwVl8wZnV05E/MDl
iHzlbQiwO+WaFgAWXLukTo/T7qWU2ovXk6uAOFaWFCnokzVvuTiLzuDMsyMHCQJb9axcgOWuM9gmB9PoPHzGL5hFC7JlIYUA8P5C
jbK0tiQ10bHpF+n/Y4olEGV68igpH/fTRrPz0sw8l7kdgRp+G9ewdwMx3pMW7JyCP45RMLhi5jZHgjmnfAM+r5GxULAOfBGeL2CL
m5mmXDJCKOAb0KDCAeGmMySEIfR1dh2VnJBZXDFFmYNkR2Ioext/dlCQFfFPM+aoqTOotGRdE8Oh5TYqeHI2V+Uzwq17Le8iJ+Ct
kRgASDTOa+hxNY5ASoPh/Y8LdlDKWuIRcd0H96P5jpEwC2p0c9rQzTBAGXZkTHtKOiwD5KFaMF3phnZ91DciTr7fzfjJU+BITHER
V43r5dIuq14PYJMpWq41IOL4uHqBRQmXg/sBjONWKCsRFgS2cvrbbpOIrTcS+vgYFYWx8Y76Rxl5yO73UROxV0u4NX5mpORdo1D1
2ADMOEbE8QVxgM+NN0IloayRYQ6okbNSHbUjk66qujBrGfgTkJg29oReYFBtLmMEpqG2Shc3uviaPG9mbzDQWnOW8mxAB88M2trY
huG4MmYYSsPwLz9mBVs1615vgvsxPIl+It+2YawnTUh/CokmQmJ0poMjuTf4JKXtorOYPz7LVG68FDthXbaobCm3Nszz88pNZQ0t
fZJiXD+t2KfnwY8zY3BD08Fq0ARjWNXj9+cYv0YrPgicnXecBSgJ7gX5gL8e8FgayPFhvcCVwJhnMgR/dSIHrCn2yzwqXPmG34AP
itMccvOF0yv+YV6LI3J+70JLL/r4qiMKmEZtb9l/k/3EfmnjJ4TU9jkd0OrHD3otm1Qvw5oBzv5+wdG/HbcuwdNQY1TThx+lo23U
LuFqJ+PkiMwuO+g1I0Up5SoOUBKY3OWXVCSF7sdZvSK5mUspt5+WclhyyNF8Npk1C5G7FBfB5DoN/iABbiKwFB4Mb2Ih76nDhQ1y
j6WogRvmBWdLk9FDcQEyJLVwZFp+fEyDSM35qA3Taie2eI4ycCfifTfRUrr1jlxCOkkOwTg/Y0daDwXJBw2mUy0IYLtCFVbAwQHf
y7ghLfeFpTxzmk8fUWP6ffNMFI3xxURorvCFX+LhVF7ynOi1SrMqiXZ1cqqLDNxD/9I7E1NtxJ16a0EiznorMuiF9+wGSUWw/ZUg
NuUFnU5asVkU2p6kL7NkrC33aYdTZEPGM8ZmdTZBFA/OU8j/TMTijzNCPuck+0irpgy8ikdyiQmWjPWD3seoTqm6JZfRPcMVamJ4
HK6xte2jUE4874vl2yl2NTqDGHXMrmqrzg5Pp2XukiTqZcilic8KIRxdcSw+pNIExbn+AdTtgEWDPHf9BpJrkWT7/hVPZCy4i1LC
MJzkJC+ChHQhDgLm6nEkbogm3+nwTG9xkflcDYBLuxTHfRUnE3XxETy5noAJ5owZ/52L+vvRYGJt+fOq3q7XKLk6MJvV34bkOeJC
dS7zpm2GPvc5asmHyue+91OGdDIaQp1CE+8fOBbTddtmn1eaKWuiEjrp3gqwmD8cDRCsDH9iTJsAh6PMTOjVJMXCnFh6LW2Qcv9c
kco/c9IHLaUDQiVInz06J95Ehro+HAR2EbIgU9FKJFakamYaKht5HHte6fzjLVc3adQrHgqHfULhk3aVvHlzkd26sZZu5FwtUcem
nbjCm5HJCJ7yEV3uCTjixo+UdDSYLpkWcxsmcHIbmygeo/w2dGE2YWiEcCUKCiZxYwy1H7/ne0iSJ8MwnBjtmqWCfEt+bUjx2CKa
xlHFIWy/8DQULVUy3zRfqZFDtwNFKqa+++3UaQoMz+O0YHTjbHCTMVfD3PUt4eawZHo9Jg4OF0qPtKbFxkiZGkRl1CB0mWk56kmQ
OPHEA8BGhpLj/WMtvUf2Fo42ceCVDxSGuUz1IptqEga+hcIKF17VOaPQO15OM48J0iRk1/EjvuA1CRVwqmGkPefS3hmgjoywnOMa
fvwAph62VYGpWl7qvJaZOYnLHYn+lAhP0CCMCyMjLbguC3epjC7V7szlwuJh7ItMpXjBJJHd9eCnCEMCWa77E5XeIkR4WKxTVxx9
mqSHFCFR7114xNCjVqNTkn4ve4m/aX8ZigMadV+m4ko1avdY9m45cXrmx87VbuUDW1inFLt3ZL8nW+fSyMkfaxg07i9PxLMnz2Ws
7YTveeIHuac3yMUNYl34AZk6c11q1U+c9uBcjjTiZnZe91iV08h8xRgVgpq7AiuxwesDUKVL7WRxamwwuCERaRkxpwCMn5XOY4JR
N+n6oos/bEnyte25cTUN0SajlgevpLnKAE9yOUkZQgym9wlVBEej0lfXIHbirHQGxBwxHVk3D4WqSAY+iuNhMStUfBQuSFEULW1N
AsnHVkcE4Ue4R1EYP7ns7Ge/wzSWSOZPSKTDMgI/H9uNnjZV7DZ5jyi0AmDi4b/GxOIGF/rIjGZS/HAene4KxeBCACPSynQKSlSy
bA7C2zr0VOwvF3MRwKRx8FhvpUnfFO3jHda41KNEOyepGSnh1kHTmhQ1ukDoudO4CyxZIYeqtE82FGEo102RBuyGXAqyxGymY9Y2
GZMK5VqlRXWkx/SiRbZF0wBiB5l9N1SQDs7XoifUE54euM7cvs75w2NyiM2CuDrYduq8Hhug4w00P1rIVft62JzCMD6hgbO6aX+x
p3TgTddHqIQ/vCHgl90ohC2krCEfDOcK3SvpFmL4cSCcM9V+tIEarLMxYmirCeaPtCWrlKbdc2fssRF5kqeTYX90uqh6SCrDp37i
Szd2X8S27sJQrzBvQSyD4OiMypPCd098CVJajnraC7lIna6xchBUaSSHjdfgBkMxBfL0ScCooFJzgUZzTUtYkFpEGtodOU7mPsAh
AIaSE1aDu3y/5TqnJiQUdIdkKoWOpnHxVR0SuJfCfBUroxl98X7jtcU2m7qR5l5Uh8CrSBIXpzvgDhd4nXJbUkw+Y4HP00kPpULa
iZeINF9Eq8U7Z1I/V/Jo38KHl2TUP359LsoDSQiCg1scpcSzLo5t7VnUfz9CTA/Xpt05mcjZ2SMMrIkUwGY5RlDITAcl0CDWTJN8
SMDj5Dn33vM0RN1/+o/sU97SbeGjaa6+aONHy0ZhP9+pwcPk2sHn+NSdjkp12EFGAWTJsxnVtXS2A7kOPkyTzBXXwhSSbd5ERuly
XDnpw+5xptMdVAdbvfnpAsOt7v1njOi+b3ia2yv+MlfRbJ39Npr3JyGKQueUZWfOP+RxdgNPhpF0RmQ/BmDPXRUbCh+KcuXL8t0W
x1JuezffjhAJdYt9fWzo9LsXwfyUzzY4QZOq+K7R8Qautawrt0PV5+47MVKpdzCZKwkJuBEprlMMkQo+enhN1ctBXD4O/yiA+IYZ
Dz+5OP69JkYtB/BCTtx118m3q2DrkkePESrOj2MTyLdgeosn4ll6iwTMNlL5ZlSKqV0q+rk6iQV6tPFnfnQl/6GLBEveBedEw7oF
E0t1pqtRS5vH4mlGb36+QEV3sDLxXYoZPMjmpc9T/K8KAb1BOR6RUn9TiYQRGQf5CaeNki9PaH3q0c9qvAh+pu1kYqOZMJcjzHqN
hy+MPuCgvTHHS5A5FR8X6ScTKLhQx7fQHc4McXW1rtb60Nz/E6ebGp94+5nrgVa2lbK9aJi/97q8iyVFBBG0ihetH5fuKqGXv1xk
d5ZumOD+Pfn20ig88vDCtwilslUHkLW6mn5gCxnGuGDsD77CKHyGdA4Ap//lAYeE42QdnA8V2m5cHyYk7cq29N28WrXoo17s3ABK
KSLECwU6Sir+ho58zoS38B81EpsY6I7yTI48CTcyGZWNB1DTQEfHvbgn6gGDBX3ll/HF5VoD6qxBX0IsL6QdXSNcmRGuJhrWRRNE
iHr67zryDPzApQyGVFJz7C6K8Zz45I463K6gykFoPIStm8uWQOAoIQRKE7oxgW4OC+O8zS54grWbYtSZeqdJKJSPrTaNy1K4RTj+
5OEzx+CL6Nqp9hjCgwskivm+ly8s0l/gZrBMkE9WmfH3zF4gfSyhhftTP87j+/5Vp8GUtOwrTaoGNMUlH1GM3qk7QQmv7t5wPn+s
Rq74Qp255Q8BrD5qzCSuluTZRVqda+K6/6h+qG6SNyJDYWQuoWtZC6CbIxUubBmIFPfuBB/LfTWUCZusl4QoRdj99cKXhgspfdHi
cBFxH+d382xxn13fZF9md3ez64ev2YebO/whu727+e1u9mmaPdzwz/N/P8yvH7Lb+d2nxcPD/H327quZ3d5eLS5n767m2dXsC76c
9O/L+e1D9uXj/Dq7wfJfFvfz7P5hhhcW19mXu8XD4vo3XvDy5vbr3eK3jw/m483V+/kdf6HqB9qdX8xuZ3cPi/k94Ph98X4ew5RN
ZvcE9iT7snj4ePP5wQNvbj7QIl+zfy2u30+z+YIXmv/79m5+f08A0NqLTwTxnP64uL68+vyeYJlm72iF65uH7GpBJ6PHHm6mBrvp
s251AEPrf5rfXX6kH2fvFlcLwhc+q/Vh8XBNWzDuZgL55eer2Z25/Xx3e3M/v8gEhbQIIfxucf+vjE6giP3PzzO/EGGX1vg0u76c
Y6/ozIauCcfNvt58hoqgc1+9T5ACRM2z9/MP88uHxe/zKZ6kbe4/f5orvu8faFEzu7rKrueXBO/s7mt2P7/7fXHJeLib384Wd8DS
5c3dHVa5uRYy+uVCist9wuPKVS2LxLgGBc1/B318vr4CJu7m//mZzgoqyVIqwfqz3+7mjOiIJsyXBQGG2/OEkQlhTPkV+kMgjK9E
YjfZp5v3iw+4FiWcy5vr3+df702MFcJzINnZuxsg5h0BsmB4CAJgCff2fvZp9tv8PqIM7Gn0K9vT7P52frnAP+jvRI9EAFeCqut7
Oiuuln6hi2QzumOsAOKUezSfiRFAgNeOcGhv/C4G9izsfUiU2dXNPSjQvJ89zDKGmP733RxP382vCVHMY7PLy893xG94Am8QNPef
iQMX13IbOC+z+OLuvXFMxnT7Yba4+nw3JjzsfEMoxJJMgNFNyBP351ODy88WH2iry496bVnCyl+zj3QV7+b02Oz97wtmR92HgFwo
Tuh0vILiUajvbxfybRF8EsNT4P1Bk0qsvIpE6PmOGDxYJYQcyu/9kA+ptA1f9BPDp2ow7ECaV2SysNY3qxSWdikpETYwCe2zBEAH
jHAR/18MVF0pf3bNIpjKWTXSCYrGlu/8jYTOIKa17JoK/fM8OFnMD9jo5VNZRbAfiZlENlgoJE16g0JjQYqI0O4sGdCD8rOMP1pM
2n481vXIf0SXfM8nvkAY/vso33WaMYqknOvBlZZ/hcq7JmNVAeiiDJJ+14d9gefwVWJXzqCfnNYMiZ7jkfscO9LcjeZfhm7UWzrV
zEjXywwjFO5tOKLuy0A1L1b2Jv10tphD/LlNhEblexLph3jdl1V9fqmLS84ftEZsiqLqXIOBwXx1rVPe8nc1gQuOQ3f5GkcDxP7t
rXuYLCrptuAioqjMXr7X0iVfxDRsf2k0M5pqmA4l5pV4Cf08KNvebvobuz+TVfgWZCUeMr4fuGvYqZP4gpuesx78bFf+lC1sUyWu
fwKd/L6b8Rad/1XH7US69LIt7RoZlNwPJ9IA+cWvOpXIWVlnl+fZPzGd7lfagZdoXPver7Lvg36v1ZVtJNf9D/+98eSSyz794LL2
DR3PKL5oJedd4l9ow89pG37q3JiD0EKoo5D2o7O03fT80LO5OI6AcE7/7aoN0guuSYe9cbHs6TplKi38UWeuQYM4k+2t76vFBA0Z
rqnBzyCspO1qbHkRck8ZXlkwvO6t9S2OL/nhLoUhbrKbGoV8REzXvrI5raw7vbDOlYtmkQVcijtIxI7KB5v9c9P3u+4fP/zw/Px8
8VgPF037+IOr9/jhV4Johto9dN3Es00wRUSEJwfA5dvjPPQegb62qTE2Ch8LyXcoXaHDxZpyFzuiWmZdxdGWqRNz7msrORDS9kaZ
lL/jyqfidmBMhu15cKNMO40n9mJyjfas/lP3/fVPs+IBIcpsZkbq7N39zdXnh/nV19iVecuXqveZ9Xui0P/Ln3x/fnURlhszdNAd
LMxthX0kMpnwN68g7Oy7on0o4W283epVDAghH6GlzX6HeCPnC8NnCB18DIN/WwnQfa4+bnVOJ8KeCHhm2c2aLRGf2Q5C021ttnwF
GGXhHNu3qt5/+7wI44/1Ow4M0MDBhmxCFhPRxbL5PvGFkwoyF5ui1pJ3tcTYzR4lDRqwDp9BcJ/0s+05F3XBwSXJId9b47QXRiDJ
CDBHLsHIm4Q8vp/rjhEr/qMfH3xSPWUc+bRz9F1JMdHwC3WrPXfj09vEpeaPuVRihy/IGh/0kVq3eFwYiYn4gmR2WPRlaveHLuqW
iCRzjhKxtkEm0+qHvfbabieDf7mzE0zK2BABzbVFAglC2dLJHXbUZFGvgUj9ao4u7iJawkjPrhrhWQsM8PFuV7kChFyhEKw9Fd9D
nZDNiyP5GgzV4Z4b1A9zQxaKaP7gLp43+9eE5dfV46662PTbii7n/wEAPWeXTYkAAA==
GPLV3_PAYLOAD_END */
