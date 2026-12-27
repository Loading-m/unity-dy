using UnityEngine;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Presentation
{
    public sealed partial class SiegeDirector
    {
        // Numbers are a small sample of confirmed hits. Never queue a reading
        // for a future camera angle or put a numeral on a blocked strike.
        struct HitTag {
            public Vector3 point;
            public float time;
            public bool vital;
            public string value;
        }
        readonly HitTag[] tagPool=new HitTag[2];
        float nextWound;
        void ClearWounds(){
            nextWound=0;
            System.Array.Clear(tagPool,0,tagPool.Length);
        }
        const float TagLife=.735f;
        internal void WoundNumber(Vector3 point,float amount,bool vital){
            if(paused||Finished||!fighting||!float.IsFinite(amount)||amount<=0)return;
            float now=Time.unscaledTime;
            if(now<nextWound-(vital?.19f:0))return;
            if(!liveRig)liveRig=GetComponent<CameraRig.PortraitCameraRig>();
            if(!liveRig||!liveRig.Portrait)return;
            var pin=liveRig.Portrait.WorldToViewportPoint(point);
            if(pin.z<=0||pin.x<.084f||pin.x>.794f||pin.y<.269f||pin.y>.73f)return;
            int slot=-1,replace=-1;
            for(int i=0;i<tagPool.Length;i++){
                ref HitTag old=ref tagPool[i];
                if(old.value==null||now-old.time>=TagLife){if(slot<0)slot=i;continue;}
                var other=liveRig.Portrait.WorldToViewportPoint(old.point);
                if(Abs(other.x-pin.x)<.15f&&Abs(other.y-pin.y)<.089f){
                    if(!vital||old.vital||now-old.time<.25f)return;
                    slot=i;break;
                }
                if(!old.vital&&now-old.time>.3f)replace=i;
            }
            if(slot<0&&vital)slot=replace;
            if(slot<0)return;
            string shown=amount<.05f?"<0.1":amount.ToString("0.#",System.Globalization.CultureInfo.InvariantCulture);
            tagPool[slot]=new HitTag{time=now,point=point,vital=vital,value=(vital?"要害 −":"强击 −")+shown};
            nextWound=now+(quality==1?.76f:.435f);
        }

        void DrawWounds(float w,float h,bool banner){
            if(Event.current.type!=EventType.Repaint||Finished||paused||!liveRig||!liveRig.Portrait)return;
            float top=LabelFloor(banner)+4;
            float bottom=WallMessage==null?562:522;
            for(int i=0;i<tagPool.Length;i++){
                ref HitTag tag=ref tagPool[i];
                if(tag.value==null)continue;
                float u=(Time.unscaledTime-tag.time)/TagLife;
                if(u>=1){tag=default;continue;}
                var v=liveRig.Portrait.WorldToViewportPoint(tag.point);
                if(v.z<=0)continue;
                var r=new Rect(v.x*w-43,(1-v.y)*h-24-28*(1-(1-u)*(1-u)),86,26);
                if(r.y<top||r.yMax>bottom||r.xMin<12||r.xMax>w*.856f)continue;
                bool clear=true;
                foreach(var label in labels)if(label.Overlaps(r)){clear=false;break;}
                if(!clear)continue;
                if(banner&&WallCommand(Headline()?.Type)&&r.yMax>386&&r.y<487)continue;
                labels.Add(r);
                var old=GUI.color;
                GUI.color=Alpha(old,Ease(u/.092f)*Ease((1-u)/.39f));
                Color goldText=tag.vital?new Color(1,.735f,.285f):new Color(1,.934f,.67f);
                int size=(tag.vital?17:16)+RoundToInt(2*Sin(PI*Clamp01(u*3.7f)));
                Text(r.x-1,r.y-1,r.width,r.height,tag.value,size,new Color(.121f,.055f,.017f));
                Text(r.x,r.y,r.width,r.height,tag.value,size,goldText);
                GUI.color=old;
            }
        }
    }
}
