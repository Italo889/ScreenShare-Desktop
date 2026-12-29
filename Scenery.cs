using System.Windows;
using System.Windows.Media;

namespace ScreenShare;

// One immutable vector drawing, shared at every display scale. No render loop.
internal static class Scenery
{
    static Color ColorOf(string value)=>(Color)ColorConverter.ConvertFromString(value);
    static SolidColorBrush Solid(string hex)=>new(ColorOf(hex));
    static LinearGradientBrush Sky(params (double offset,string color)[] colors){
        var brush=new LinearGradientBrush{StartPoint=new(.5,0),EndPoint=new(.5,1)};
        foreach(var (offset,color) in colors)brush.GradientStops.Add(new(ColorOf(color),offset));
        return brush;
    }
    public static Brush Create(){
        var art=new DrawingGroup{ClipGeometry=new RectangleGeometry(new Rect(0,0,1200,675))};
        var rng=new Random(911);
        double Pick(double max)=>rng.NextDouble()*max;
        using(var dc=art.Open()){
            void Fill(string ink,string path)=>dc.DrawGeometry(Solid(ink),null,Geometry.Parse(path));
            void Line(Pen pen,double x,double y,double u,double v)=>dc.DrawLine(pen,new(x,y),new(u,v));
            void Dot(Brush ink,double x,double y,double r)=>dc.DrawEllipse(ink,null,new(x,y),r,r);
            dc.DrawRectangle(Sky((0,"#201452"),(.26,"#7149BA"),(.47,"#E77CB5"),(.63,"#FFB487"),(1,"#6D3D99")),null,new(0,0,1200,675));
            var stars=Solid("#AFFAEBFF");
            for(int i=0;i<270;i++)Dot(stars,Pick(1200),Pick(254),.4+Pick(1.35));
            var trail=new LinearGradientBrush(ColorOf("#FFFFF4F4"),ColorOf("#00FFD7FF"),0);
            foreach(var (x,y,w) in new[]{(265,168,100),(632,148,155),(764,193,38)}){
                Line(new Pen(trail,2),x,y,x+w,y-w*.48);Dot(stars,x,y,2.1);
            }
            var aura=new RadialGradientBrush(ColorOf("#FFFFC780"),ColorOf("#00FF886D"));
            Dot(aura,480,313,265);
            Dot(Sky((0,"#FFFFDF"),(1,"#FFAA73")),480,307,95);
            Fill("#53F5AFE0","M0 175 Q95 174 144 190 T310 209 Q160 207 0 197Z M681 229 Q780 219 870 189 T1200 150 L1200 180 Q1040 171 879 207 Q781 229 681 229Z");
            Fill("#C566A7","M0 230 L144 300 251 252 271 269 289 265 425 361 477 347 527 382 644 315 684 325 814 229 845 258 895 240 1010 302 1200 224 V448 H0Z");
            Fill("#EF88AE","M251 252L271 269 289 265 425 361 355 326 311 313 313 307 282 291Z M814 229L786 267 758 273 760 286 688 323Z");
            Fill("#8D50AC","M0 297 L103 236 212 307 245 297 375 376 447 389 491 409 627 350 666 366 762 321 929 290 1050 302 1200 250 V460 H0Z");
            Fill("#603F96","M0 230 Q115 260 239 344 T386 403 L480 427 591 413 716 383 785 339 890 299 981 312 1200 222 V459 H0Z");
            var lake=new Pen(Solid("#80FFDBA4"),1.8);
            void Hill(string hex,Point[] pts,double height,double margin){
                var ink=Solid(hex);
                var geo=new StreamGeometry{FillRule=FillRule.Nonzero};
                using(var g=geo.Open()){
                    g.BeginFigure(pts[0],true,true);
                    foreach(var pt in pts)g.LineTo(pt,false,false);
                    g.LineTo(new(1200,675),false,false);g.LineTo(new(0,675),false,false);
                    for(int i=1;i<pts.Length;i++){
                        Point a=pts[i-1],b=pts[i];
                        for(double x=a.X;x<b.X;x+=margin+Pick(margin)){
                            var y=a.Y+(b.Y-a.Y)*(x-a.X)/(b.X-a.X);
                            double h=(.2+Pick(1))*height;
                            g.BeginFigure(new(x,y-h),true,true);
                            for(int j=1;j<=6;j++){
                                g.LineTo(new(x+h*j*.031,y-h*(1-j*.18)),false,false);
                                g.LineTo(new(x+h*j*.013,y-h*(1-j*.15)),false,false);
                            }
                            for(int j=6;j>=1;j--){
                                g.LineTo(new(x-h*j*.013,y-h*(1-j*.15)),false,false);
                                g.LineTo(new(x-h*j*.031,y-h*(1-j*.18)),false,false);
                            }
                        }
                    }
                }
                dc.DrawGeometry(ink,null,geo);
            }
            Hill("#402B7B",[new(0,278),new(195,358),new(399,428),new(468,449),new(680,407),new(1200,240)],28,3);
            Hill("#251D55",[new(0,292),new(172,391),new(312,428),new(429,496),new(501,520),new(804,385),new(1200,300)],58,5);
            dc.DrawGeometry(Sky((0,"#FFB1A6"),(.4,"#D97DA9"),(1,"#5E489F")),null,Geometry.Parse("M370 427 H684 L627 446 710 459 617 486 588 507 515 533 383 551 299 514 402 488 305 467 430 444Z"));
            for(int i=0;i<106;i++){
                double y=428+Pick(100),x=478+(Pick(1)-.5)*(y-325);
                Line(lake,x,y,x+Pick(48),y);
            }
            const string dark="#141130";
            Hill(dark,[new(0,370),new(214,483),new(405,582),new(479,604),new(653,510),new(819,422),new(881,401),new(957,409),new(1200,290)],66,8);
            Hill("#0F0D25",[new(0,352),new(173,477),new(395,641),new(472,681),new(851,552),new(1045,418),new(1200,292)],170,16);
            var steel=new Pen(Solid(dark),7);
            for(int d=-1;d<=1;d+=2){
                Line(steel,905+d*32,304,905+d*48,416);
                Line(new Pen(Solid(dark),4),905+d*31,310,905-d*38,354);
                Line(new Pen(Solid(dark),4),905+d*38,354,905-d*43,401);
            }
            Line(steel,867,354,943,354);
            Fill(dark,"M841 295 H970 V306 H841Z M860 247 H950 V298 H860Z M848 249 L905 220 962 249Z");
            var lantern=Sky((0,"#FFE792"),(1,"#FF885F"));
            for(int i=0;i<6;i++)dc.DrawRectangle(lantern,null,new(865+i*14,252,11,27));
            var rail=new Pen(Solid(dark),2.8);
            Line(rail,842,280,969,280);
            for(int i=0;i<=10;i++)Line(rail,842+i*12.65,281,842+i*12.65,297);
            Line(rail,898,230,898,164);Line(rail,887,186,909,186);Line(rail,892,177,904,177);
            Dot(aura,898,164,22);Dot(Solid("#FFE0B6"),898,164,4);
            dc.DrawGeometry(null,new Pen(Solid(dark),2),Geometry.Parse("M968 282 Q1082 322 1201 204 M968 290 Q1080 338 1201 219"));
        }
        var result=new DrawingBrush(art){Stretch=Stretch.UniformToFill};
        result.Freeze();
        return result;
    }
}
