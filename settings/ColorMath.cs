using System;

// Colour spaces for the picker. HSV is the usual hue/saturation/value model. HCT is hue and chroma from CAM16 in its
// default viewing conditions, with tone = CIELAB L*.
//
// The HCT part of this class (from the "HCT" comment below down to FromHct) is ported from Material Color Utilities,
// https://github.com/material-foundation/material-color-utilities (hct, cam16, viewing_conditions, hct_solver and
// color_utils), and stays under the Apache License 2.0. The rest of FileTint is under the MIT License (LICENSE).
//
//   Copyright 2021 Google LLC
//
//   Licensed under the Apache License, Version 2.0 (the "License");
//   you may not use this file except in compliance with the License.
//   You may obtain a copy of the License at
//
//       http://www.apache.org/licenses/LICENSE-2.0
//
//   Unless required by applicable law or agreed to in writing, software
//   distributed under the License is distributed on an "AS IS" BASIS,
//   WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
//   See the License for the specific language governing permissions and
//   limitations under the License.
//
// Changes made for FileTint: rewritten in C# and reduced to what the colour picker uses (sRGB to HCT, and HCT to sRGB
// in the default viewing conditions only). HctExact follows the solver's search on J; FromHct, which keeps hue and tone
// and lowers chroma until sRGB can show the colour, replaces the solver's own fallback.
internal static class ColorMath {
    public static int Rgb(int r,int g,int b){ return (r<<16)|(g<<8)|b; }
    public static int R(int c){ return (c>>16)&255; }
    public static int G(int c){ return (c>>8)&255; }
    public static int B(int c){ return c&255; }
    // A painted row as File Explorer shows it under the mouse (step 1) or selected (step 2): the same colour 5 or 10 lower
    // in CIELAB lightness with a* and b* kept, each channel then held in 0..255; a colour darker than 25 is made lighter
    // instead, where darker would not show. The Explorer helper (command.cpp, shaded) works it out the same way.
    public static int Shade(int c,int step){
        if(step<=0)return c;
        Func<int,double> lin=v=>{double x=v/255.0;return x<=0.04045?x/12.92:Math.Pow((x+0.055)/1.055,2.4);};
        double r=lin(R(c)),g=lin(G(c)),b=lin(B(c)),e=216.0/24389,k=24389.0/27;
        Func<double,double> f=t=>t>e?Math.Pow(t,1.0/3):(k*t+16)/116;
        double fx=f((0.4124*r+0.3576*g+0.1805*b)/0.95047),fy=f(0.2126*r+0.7152*g+0.0722*b),fz=f((0.0193*r+0.1192*g+0.9505*b)/1.08883);
        double L=116*fy-16,A=500*(fx-fy),Bb=200*(fy-fz);
        L=L<25?L+5*step:L-5*step;
        fy=(L+16)/116;fx=fy+A/500;fz=fy-Bb/200;
        Func<double,double> inv=t=>t*t*t>e?t*t*t:(116*t-16)/k;
        double x=inv(fx)*0.95047,y=inv(fy),z=inv(fz)*1.08883;
        Func<double,int> gam=v=>{v=Math.Max(0,Math.Min(1,v));return (int)Math.Floor((v<=0.0031308?12.92*v:1.055*Math.Pow(v,1/2.4)-0.055)*255+0.5);};
        return Rgb(gam(3.2406*x-1.5372*y-0.4986*z),gam(-0.9689*x+1.8758*y+0.0415*z),gam(0.0557*x-0.2040*y+1.0570*z));
    }
    public static int FromHsv(double h,double s,double v){
        double[] o=new double[3];int[] ns={5,3,1};
        for(int i=0;i<3;i++){double k=(ns[i]+h/60)%6;o[i]=v-v*s*Math.Max(0,Math.Min(k,Math.Min(4-k,1)));}
        return Rgb(Byte(o[0]),Byte(o[1]),Byte(o[2]));
    }
    static double Sgn(double x){ return x>0?1:x<0?-1:0; } // Math.Sign throws on NaN
    static int Byte(double x){ return Math.Max(0,Math.Min(255,(int)Math.Round(x*255))); }
    public static void ToHsv(int c,out double h,out double s,out double v){
        double r=R(c)/255.0,g=G(c)/255.0,b=B(c)/255.0,mx=Math.Max(r,Math.Max(g,b)),mn=Math.Min(r,Math.Min(g,b)),d=mx-mn;
        h=0;
        if(d>0){if(mx==r)h=((g-b)/d)%6;else if(mx==g)h=(b-r)/d+2;else h=(r-g)/d+4;h*=60;if(h<0)h+=360;}
        s=mx>0?d/mx:0;v=mx;
    }

    // HCT
    static double LabF(double t){ return t>216.0/24389?Math.Pow(t,1.0/3):(24389.0/27*t+16)/116; }
    static double LabInvF(double ft){ double c=ft*ft*ft;return c>216.0/24389?c:(116*ft-16)/(24389.0/27); }
    static double YFromLstar(double l){ return 100*LabInvF((l+16)/116); }
    static double LstarFromY(double y){ return 116*LabF(y/100)-16; }
    static double Linearize(int c){ double n=c/255.0;return (n<=0.040449936?n/12.92:Math.Pow((n+0.055)/1.055,2.4))*100; }
    static int Delinearize(double l){ double n=l/100;double v=n<=0.0031308?n*12.92:1.055*Math.Pow(n,1/2.4)-0.055;return Math.Max(0,Math.Min(255,(int)Math.Round(v*255))); }
    static readonly double Fl,N,Z,Nbb,Ncb,Aw,Cc,Nc,TInner;
    static readonly double[] RgbD=new double[3];
    static ColorMath(){
        double[] wp={95.047,100.0,108.883};
        double la=(200/Math.PI)*YFromLstar(50)/100;
        double rW=0.401288*wp[0]+0.650173*wp[1]-0.051461*wp[2],gW=-0.250268*wp[0]+1.204414*wp[1]+0.045854*wp[2],bW=-0.002079*wp[0]+0.048952*wp[1]+0.953127*wp[2];
        double f=0.8+2.0/10;Cc=f>=0.9?0.59+(0.69-0.59)*(f-0.9)*10:0.525+(0.59-0.525)*(f-0.8)*10;Nc=f;
        double d=f*(1-(1/3.6)*Math.Exp((-la-42)/92));d=Math.Max(0,Math.Min(1,d));
        double[] w={rW,gW,bW};for(int i=0;i<3;i++)RgbD[i]=d*(100/w[i])+1-d;
        double k=1/(5*la+1),k4=k*k*k*k,k4F=1-k4;Fl=k4*la+0.1*k4F*k4F*Math.Pow(5*la,1.0/3);
        N=YFromLstar(50)/wp[1];Z=1.48+Math.Sqrt(N);Nbb=0.725/Math.Pow(N,0.2);Ncb=Nbb;
        double[] a=new double[3];for(int i=0;i<3;i++){double x=Math.Pow(Fl*RgbD[i]*w[i]/100,0.42);a[i]=400*x/(x+27.13);}
        Aw=(2*a[0]+a[1]+0.05*a[2])*Nbb;TInner=1/Math.Pow(1.64-Math.Pow(0.29,N),0.73);
    }
    public static void ToHct(int c,out double hue,out double chroma,out double tone){
        double lr=Linearize(R(c)),lg=Linearize(G(c)),lb=Linearize(B(c));
        double x=0.41233895*lr+0.35762064*lg+0.18051042*lb,y=0.2126*lr+0.7152*lg+0.0722*lb,z=0.01932141*lr+0.11916382*lg+0.95034478*lb;
        double[] cone={0.401288*x+0.650173*y-0.051461*z,-0.250268*x+1.204414*y+0.045854*z,-0.002079*x+0.048952*y+0.953127*z};
        double[] a3=new double[3];
        for(int i=0;i<3;i++){double dd=RgbD[i]*cone[i],af=Math.Pow(Fl*Math.Abs(dd)/100,0.42);a3[i]=Sgn(dd)*400*af/(af+27.13);}
        double a=(11*a3[0]-12*a3[1]+a3[2])/11,b=(a3[0]+a3[1]-2*a3[2])/9,u=(20*a3[0]+20*a3[1]+21*a3[2])/20,p2=(40*a3[0]+20*a3[1]+a3[2])/20;
        hue=Math.Atan2(b,a)*180/Math.PI;if(hue<0)hue+=360;
        double j=100*Math.Pow(p2*Nbb/Aw,Cc*Z);
        double hp=hue<20.14?hue+360:hue,eHue=0.25*(Math.Cos(hp*Math.PI/180+2)+3.8);
        double t=50000.0/13*eHue*Nc*Ncb*Math.Sqrt(a*a+b*b)/(u+0.305);
        chroma=Math.Pow(t,0.9)*Math.Pow(1.64-Math.Pow(0.29,N),0.73)*Math.Sqrt(j/100);
        tone=LstarFromY(y);
    }
    static double[] LinearFromJch(double j,double c,double h){
        double hr=h*Math.PI/180,hs=Math.Sin(hr),hc=Math.Cos(hr);
        double alpha=(c==0||j==0)?0:c/Math.Sqrt(j/100),t=Math.Pow(alpha*TInner,1/0.9),eHue=0.25*(Math.Cos(hr+2)+3.8);
        double ac=Aw*Math.Pow(j/100,1/Cc/Z),p1=eHue*(50000.0/13)*Nc*Ncb,p2=ac/Nbb;
        double g=23*(p2+0.305)*t/(23*p1+11*t*hc+108*t*hs),a=g*hc,b=g*hs;
        double rA=(460*p2+451*a+288*b)/1403,gA=(460*p2-891*a-261*b)/1403,bA=(460*p2-220*a-6300*b)/1403;
        double rF=Inverse(rA)/RgbD[0],gF=Inverse(gA)/RgbD[1],bF=Inverse(bA)/RgbD[2];
        double x=1.86206786*rF-1.01125463*gF+0.14918677*bF,y=0.38752654*rF+0.62144744*gF-0.00897398*bF,z=-0.01584150*rF-0.03412294*gF+1.04996444*bF;
        return new double[]{3.2413774792388685*x-1.5376652402851851*y-0.49885366846268053*z,-0.9691452513005321*x+1.8758853451067872*y+0.04156585616912061*z,0.05562093689691305*x-0.20395524564742123*y+1.0571799111220335*z};
    }
    static double Inverse(double x){ double ax=Math.Abs(x);return Sgn(x)*(100/Fl)*Math.Pow(Math.Max(0,27.13*ax/(400-ax)),1/0.42); }
    // the sRGB colour with exactly this hue, chroma and tone, or -1 when sRGB cannot show it
    public static int HctExact(double h,double c,double t){
        if(t<=0.0001)return 0;
        if(t>=99.9999)return 0xFFFFFF;
        double y=YFromLstar(t);
        if(c<0.0001){int v=Delinearize(y);return Rgb(v,v,v);}
        double j=Math.Sqrt(y)*11;
        for(int i=0;i<8;i++){
            double[] l=LinearFromJch(j,c,h);
            if(l[0]<-0.01||l[1]<-0.01||l[2]<-0.01)return -1;
            double fy=0.2126*l[0]+0.7152*l[1]+0.0722*l[2];
            if(fy<=0)return -1;
            if(Math.Abs(fy-y)<0.002){
                if(l[0]>100.01||l[1]>100.01||l[2]>100.01)return -1;
                return Rgb(Delinearize(l[0]),Delinearize(l[1]),Delinearize(l[2]));
            }
            j=j-(fy-y)*j/(2*fy);
            if(!(j>0))return -1;
        }
        return -1;
    }
    // keep hue and tone, lower chroma until sRGB can show the colour
    public static int FromHct(double h,double c,double t){
        int e=HctExact(h,c,t);if(e>=0)return e;
        double lo=0,hi=c;
        for(int i=0;i<16;i++){double m=(lo+hi)/2;if(HctExact(h,m,t)>=0)lo=m;else hi=m;}
        e=HctExact(h,lo,t);return e>=0?e:HctExact(h,0,t);
    }
}
