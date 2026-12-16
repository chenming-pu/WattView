using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Collections.Generic;
namespace Bedtime {
internal static class Face {
    internal const int W=532,H=632;
    internal static readonly Color Bg=C("101521"),Text=C("F3F6FD"),Sub=C("AAB7D0"),Tint=C("A9CEFF"),Panel=C("192231"),Line=C("303D52");
    static Color C(string s){return Color.FromArgb(unchecked((int)0xFF000000)|Convert.ToInt32(s,16));}
    static void Box(Graphics g,Rectangle r,int round,Color color,Color edge){
        using(var path=new GraphicsPath()){
            int d=round*2;
            path.AddArc(r.X,r.Y,d,d,180,90);path.AddArc(r.Right-d,r.Y,d,d,270,90);
            path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.X,r.Bottom-d,d,d,90,90);path.CloseFigure();
            using(var b=new SolidBrush(color))g.FillPath(b,path);
            if(edge.A>0)using(var p=new Pen(edge,1))g.DrawPath(p,path);
        }
    }
    static void T(Graphics g,string text,int x,int y,int w,int h,float size,Color c,bool bold=false,bool center=false){
        using(var f=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
        using(var b=new SolidBrush(c))
        using(var s=new StringFormat{Alignment=center?StringAlignment.Center:StringAlignment.Near,LineAlignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap}){
           g.DrawString(text,f,b,new RectangleF(x,y,w,h),s);
        }
    }
    internal static void Moon(Graphics g,float x,float y,float scale){
        var save=g.Save();g.TranslateTransform(x,y);g.ScaleTransform(scale,scale);
        using(var back=new SolidBrush(C("253857")))using(var moon=new SolidBrush(C("D2E4FF")))using(var star=new SolidBrush(C("9EEAD7"))){
            g.FillEllipse(back,0,0,48,48);
            g.FillEllipse(moon,9,9,29,29);g.FillEllipse(back,17,4,27,27);
            g.FillPolygon(star,new Point[]{new Point(33,8),new Point(35,14),new Point(40,16),new Point(35,18),new Point(33,24),new Point(31,18),new Point(26,16),new Point(31,14)});
            g.FillEllipse(star,21,10,3,3);
        }
        g.Restore(save);
    }
    internal static Rectangle Rect(int key){
        if(key<=2)return new Rectangle(24+key*165,158,154,78);
        if(key>=3&&key<=6)return new Rectangle(25,257+(key-3)*55,482,53);
        if(key==7||key==8)return new Rectangle(key==7?322:403,432,29,30);
        if(key==9)return new Rectangle(24,545,126,56);
        if(key==11)return new Rectangle(160,545,128,56);
        return new Rectangle(298,545,210,56);
    }
    internal static bool Allow(int i,Options o,bool live){
        if(live)return i==10;
        if(i==4||i==5)return o.Mode!=2;
        if(i==7||i==8)return o.AutoEnd;
        return i>=0&&i<=11;
    }
    internal static int Hit(Point p,Options opts,bool live){
        int[] order={7,8,0,1,2,3,4,5,6,9,11,10};
        foreach(int i in order)if(Allow(i,opts,live)&&Rect(i).Contains(p))return i;
        return -1;
    }
    internal static void Draw(Graphics g,Options o,Reading r,int hover,int focus,bool live,string status,string button,string keyName,bool fanTest=false){
        g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
        g.Clear(Bg);Moon(g,24,22,1f);
        T(g,"假睡眠",84,19,180,34,24,Text,true);
        T(g,fanTest?"风扇灯测试中，不改变风扇转速":live?"保持清醒，后台任务继续运行":"关闭灯光，保留后台任务",85,51,265,22,13,Sub);
        bool fc=r!=null&&r.FC; Color light=fc?C("96E5C9"):C("F7C781");
        Box(g,new Rectangle(358,30,150,31),15,fc?C("16352F"):C("3B3022"),Color.Transparent);
        using(var b=new SolidBrush(light))g.FillEllipse(b,369,42,7,7);
        T(g,r==null?"正在检查风扇":fc?"FanControl 运行中":"未检测到 FanControl",380,30,125,31,12,light,true,true);
        Box(g,new Rectangle(24,89,484,49),11,Panel,Color.Transparent);
        T(g,r==null?"正在读取传感器":r.GpuText,37,89,239,49,13,Text,true);
        using(var p=new Pen(Line))g.DrawLine(p,274,101,274,126);
        T(g,r==null?"":r.FC||r.Cpu>=0?r.CpuText:"CPU 温度暂不可用",281,89,219,49,13,Sub,false,true);
        string[] modes={"安静运行","后台计算","只关灯"};
        string[] desc={"CPU 上限 55%","CPU 上限 85%","保留性能和声音"};
        for(int i=0;i<3;i++){
            Rectangle a=Rect(i);bool sel=o.Mode==i;
            Box(g,a,13,sel?C("223958"):hover==i?C("212D42"):Panel,sel?Tint:Line);
            T(g,modes[i],a.X+13,a.Y+10,118,28,16,sel?Tint:Text,true);
            T(g,desc[i],a.X+13,a.Y+39,137,28,13,sel?C("CBDDF7"):Sub);
            if(sel)using(var b=new SolidBrush(Tint))g.FillEllipse(b,a.Right-22,a.Y+20,8,8);
        }
        Box(g,new Rectangle(24,255,484,223),13,Panel,Line);
        string[] labels={"关闭两台显示器","系统静音","降低显卡功耗上限","定时恢复"};
        string[] hints={"意外亮屏后，空闲 12 秒再次关屏","仅静音当前默认播放设备，退出时还原",
            o.Mode==2?"此模式保留显卡性能":(o.Mode==0?"250 W":"300 W")+"  ·  需管理员确认，预览时跳过",
            o.AutoEnd?"下次到达所选时间时退出，不设唤醒闹钟":"关闭后由你手动退出"};
        bool[] toggles={o.DarkScreen,o.Mute && o.Mode!=2,o.UseLimit,o.AutoEnd};
        for(int i=0;i<4;i++){
            int k=i+3,y=Rect(k).Y;
            if(i>0)using(var p=new Pen(Line))g.DrawLine(p,40,y-1,491,y-1);
            bool dim=(i==1||i==2)&&o.Mode==2;
            T(g,labels[i],40,y+5,248,23,14,dim?Sub:hover==k?Tint:Text,true);
            T(g,hints[i],40,y+26,365,22,12,dim?C("8290A8"):Sub);
            bool on=toggles[i];
            Box(g,new Rectangle(450,y+15,41,23),11,on?Tint:dim?C("293345"):C("45536A"),Color.Transparent);
            using(var b=new SolidBrush(on?C("142A47"):Sub))g.FillEllipse(b,on?470:454,y+19,16,15);
        }
        if(o.AutoEnd){
            foreach(int k in new[]{7,8}){
                var a=Rect(k);Box(g,a,7,hover==k?C("384A65"):C("28374D"),Color.Transparent);
                T(g,k==7?"−":"+",a.X,a.Y-1,a.Width,a.Height,18,Tint,true,true);
            }
            T(g,o.TimeText,349,432,56,30,14,Tint,true,true);
        }
        T(g,"按 "+keyName+" 恢复，或再次打开「假睡眠」",25,486,484,24,13,Text,true,true);
        T(g,status,15,508,502,24,12,Sub,false,true);
        Box(g,Rect(9),13,hover==9?C("29394F"):Panel,Line);
        T(g,"预览 20 秒",24,545,126,56,15,live?Sub:Text,true,true);
        Box(g,Rect(11),13,hover==11?C("29394F"):Panel,Line);
        T(g,"测试风扇灯",160,545,128,56,15,live?Sub:Text,true,true);
        Box(g,Rect(10),13,hover==10?C("C5DDFF"):Tint,Color.Transparent);
        T(g,button,298,545,210,56,16,C("12243F"),true,true);
        if(focus>=0 && Allow(focus,o,live)){
            var fr=Rect(focus);fr.Inflate(-3,-3);
            Box(g,fr,6,Color.Transparent,focus==10?Bg:Tint);
        }
    }
}
}
