using UnityEngine;
using static UnityEngine.Mathf;
using Settings=Fenghuo.Game.Core.BattleSettings;

namespace Fenghuo.Game.Presentation
{
    public sealed partial class SiegeDirector
    {
        // Emit from the posed blade. The tip trail and a single short-lived
        // front travel in world space; nothing follows the screen or the camera.
        void DrawTechnique(Cast cast,Vector3 grip,Vector3 tip){
            float q=Settings.Current.artIntensity;
            if(q<=0)return;
            var style=cast.Style;
            float t=cast.time,h=cast.hit,d=t-h;
            float f=Ease(t/.29f)*Ease((cast.end-t)/.43f)*q;
            Color fire=style.ink;
            var axis=(tip-grip).normalized;
            var p=HorseWorld(cast.actor.pos)+V(0,1.05f,0);
            // Lift only the leading edge against a rider. The trail remains
            // connected to the posed weapon, then fans out at the actual hit.
            if(cast.opponent!=null){
                float target=cast.contactPoint!=default?cast.contactPoint.y:
                    .63f+(cast.opponent.InSaddle?2.14f:1.11f)*cast.opponent.MountScale;
                p.y=Lerp(p.y,target,Ease((d+.21f)/.21f)*Ease((.56f-d)/.38f));
                if(cast.contactPoint!=default&&d>=0&&d<.21f){
                    float fadeHit=Ease(1-d/.21f)*q;
                    light.Line(tip,cast.contactPoint,.159f,Alpha(fire,.82f*fadeHit),.15f);
                    light.Line(tip,cast.contactPoint,.041f,Alpha(white,.88f*fadeHit),.025f);
                }
            }
            var ahead=Quaternion.Euler(0,cast.heading,0)*Vector3.forward;
            var right=Vector3.Cross(Vector3.up,ahead);
            light.Line(grip,tip,.177f,Alpha(fire,.72f*f),.53f);
            light.Line(grip,tip+axis*.32f,.058f,Alpha(white,.95f*f),.03f);
            light.Glow(tip,.48f+.12f*Sin(21*t),Alpha(fire,.7f*f));
            if(d<0){
                int n=quality*7;
                for(int i=0;i<n;i++){
                    float u=Repeat(t*2.17f+Rand(i+322),1);
                    float a=i*2.39996f+t*4.71f;
                    var v=V(Cos(a),.6f*Sin(a),Sin(a))*(1-u);
                    var b=tip+v*(1.17f+Rand(i)*.94f)-axis*((1-u)*1.13f);
                    light.Line(b,b-.29f*v,.055f,Alpha(i%3==0?white:fire,Sin(PI*u)*f),.13f);
                }
            }
            if(d<-.182f||d>.62f)return;
            float arcTime=Clamp01((d+.18f)/.728f);
            float fade=Ease(arcTime/.17f)*Ease((1-arcTime)/.62f)*q;
            if(cast.form==Form.Thrust){
                float u=Ease((d+.153f)/.237f);
                var end=p+ahead*(style.reach*u);
                var start=Vector3.Lerp(grip,end,Clamp01(d*2));
                if(u>.01f){
                    light.Line(start,end,.57f,Alpha(fire,fade*.51f),.36f);
                    light.Line(start,end,.104f,Alpha(white,fade*.98f),.26f);
                    light.Glow(end,.81f,Alpha(fire,fade*.85f));
                    for(int b=0;b<2;b++){
                        Vector3 last=start;
                        for(int j=1;j<=21;j++){
                            float v=j/21f;
                            float phase=b*PI+v*8.53f-arcTime*12.5f;
                            var s=Vector3.Lerp(start,end,v)+(right*Cos(phase)+Vector3.up*Sin(phase))*
                                (.075f+.388f*Sin(PI*v));
                            light.Line(last,s,.092f,Alpha(b==0?fire:white,fade*.67f),.86f);
                            last=s;
                        }
                    }
                }
            }else{
                bool back=cast.form==Form.Reverse;
                float travel=Ease((d+.17f)/.43f);
                float radius=Lerp(2.53f,style.reach,1-Pow(1-Clamp01((d+.175f)/.435f),3));
                float angle=style.cone;
                Vector3 last=Vector3.zero,inner=Vector3.zero;
                const int slices=37;
                for(int i=0;i<=slices;i++){
                    float u=(float)i/slices;
                    float theta=(angle*(1-2*u)+(back?0:25)*(travel-.5f))*Deg2Rad;
                    float bow=Sin(PI*u);
                    Vector3 dir=right*Sin(theta)+ahead*Cos(theta);
                    Vector3 ring=p+dir*radius+Vector3.up*((back?-.64f:.39f)*(u-.5f)+.164f*bow);
                    Vector3 low=ring-dir*(.06f+bow*.87f)-Vector3.up*.19f*bow;
                    float opacity=Clamp01((travel*1.74f-u+.12f)*5)*fade*bow;
                    if(i>0&&opacity>.01f){
                        light.Facet(last,inner,ring,Alpha(fire,.27f*opacity));
                        light.Facet(inner,low,ring,Alpha(fire,.14f*opacity));
                        light.Line(last,ring,.223f*bow,Alpha(fire,.82f*opacity));
                        light.Line(last+Vector3.up*.035f,ring+Vector3.up*.035f,.065f,
                            Alpha(white,.98f*opacity));
                        if(back&&u<.8f)
                            light.Line(inner-Vector3.up*.19f,low-Vector3.up*.19f,.075f,Alpha(fire,opacity));
                    }
                    last=ring;inner=low;
                }
                if(back){
                    light.Line(tip,p+ahead*radius,.225f,Alpha(fire,fade*.8f),.1f);
                    light.Glow(p+ahead*radius,.57f,Alpha(white,fade*.73f));
                }
            }
            if(d<0)return;
            for(int i=0;i<quality*8;i++){
                float a=style.cone*(Rand(i+19)*2-1)*Deg2Rad;
                var v=right*Sin(a)+ahead*Cos(a);
                float distance=style.reach*Clamp01(.17f+d*(1.08f+Rand(i)*3.4f));
                var chip=p+v*distance+Vector3.up*(d*(1.2f+Rand(i+81)*3.74f)-5.9f*d*d);
                light.Line(chip,chip-v*.35f,.047f,Alpha(i%2==0?fire:gold,fade*.84f),.04f);
            }
        }
    }
}
