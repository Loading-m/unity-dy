using UnityEngine;
using static UnityEngine.Mathf;
using Settings=Fenghuo.Game.Core.BattleSettings;
using Rider=Fenghuo.Game.Presentation.SiegeDirector.Rider;

namespace Fenghuo.Game.Battle
{
    public sealed partial class LegionFormationSystem
    {
        // Rebuild once per simulation tick, then release and acquire immediately during
        // staggered retargeting. The isolated commander has a separate set of physical seats.
        readonly int[] meleeLoad=new int[Capacity],bowLoad=new int[Capacity];
        readonly System.Collections.Generic.Dictionary<Rider,int> rangedThreats=new(48);
        int peakLoad,singleSamples,doubleSamples,spacingSamples,footAvoids,horseAvoids;
        int peakMarshal,tripleSamples;
        float totalSpacing;
        bool lastOutside;

        void CountEngagements(){
            lastOutside=stage==2&&show.Clearing&&OuterGuardCount==1;
            AssignRing();
            rangedThreats.Clear();
            System.Array.Clear(meleeLoad,0,count);
            System.Array.Clear(bowLoad,0,count);
            foreach(var r in show.Riders){
                // Live horsemen get first choice. The remaining space may be
                // claimed by infantry. A second horse still needs a full lane.
                r.footThreats=r.preview?0:Clamp(r.mountedThreats,0,2);
                if(MountedMark(r,out _)&&!r.preview)meleeLoad[r.mark]++;
            }
            for(int i=0;i<count;i++){
                ref var s=ref troops[i];
                if(s.recover>0)continue;
                if(s.target>=count||s.target>=0&&(troops[s.target].recover>0||allies[s.nation,troops[s.target].nation]))s.target=-1;
                if(ringSeat[i]!=0){s.target=-1;s.horse=encircled;}
                else if(!RiderValid(s.nation,s.horse)||s.role!=2&&
                    (s.horse==encircled||s.horse.footThreats>=ContactLimit(s.horse)))s.horse=null;
                if(s.target>=0&&s.role!=2)troops[s.target].lastThreat=clock;
                Register(in s,1);
            }
        }
        void Register(in Fighter s,int delta){
            if(s.target>=0){
                if(s.role==2)bowLoad[s.target]+=delta;
                else meleeLoad[s.target]+=delta;
            }
            if(s.horse==null)return;
            if(s.role!=2)s.horse.footThreats+=delta;
            else{
                rangedThreats.TryGetValue(s.horse,out int arrows);
                rangedThreats[s.horse]=arrows+delta;
            }
        }
        Rider MountedOpponent(in Fighter s,float reach){
            bool bow=s.role==2;
            // Do not send the entire archer line after the one surviving commander.
            // Two or three supporting archers can keep firing while melee fighters
            // circle a moving horse. Gift volleys remain separate.
            var nearest=FindRider(s.nation,s.pos,reach,bow);
            if(nearest==null||!bow&&nearest.footThreats==0)return nearest;
            Rider best=null;
            float score=float.PositiveInfinity;
            foreach(var r in show.Riders){
                if(!RiderValid(s.nation,r)||!bow&&r==encircled)continue;
                float d=(r.pos-s.pos).sqrMagnitude;
                if(d>reach*reach)continue;
                rangedThreats.TryGetValue(r,out int arrows);
                if(bow?arrows>=(r.commander?3:2):r.footThreats>=ContactLimit(r)||r.footThreats>0&&d>(r.commander?46:23))continue;
                if(stage>=3&&!paths.Clear(s.pos,r.pos))continue;
                float value=d+(bow?arrows*21:r.footThreats*39)-(r==s.horse?8:0);
                if(value>=score)continue;
                best=r;score=value;
            }
            return best;
        }
        void FindOpponent(int i,ref Fighter s,Vector2 objective){
            if(ringSeat[i]!=0)return;
            Register(in s,-1);
            bool bow=s.role==2;
            float preferred=StandOff;
            float idle=clock-s.lastAction;
            bool going=Travelling(in s);
            bool flank=s.role==0&&Hash(i*61+17)<.34f;
            float scan=Clamp01((idle-4f)/6f);
            float radius=show.Clearing?65f:bow?preferred+9+scan*12f:Lerp(stage<3?10:13,36,scan);
            bool locked=s.target>=0&&troops[s.target].recover<=0&&(s.pos-troops[s.target].pos).sqrMagnitude<6.25f;
            float best=float.PositiveInfinity;
            int target=-1;
            for(int j=0;j<count;j++){
                ref var t=ref troops[j];
                if(t.recover>0||allies[s.nation,t.nation]||!bow&&meleeLoad[j]>=2)continue;
                float d2=(s.pos-t.pos).sqrMagnitude;
                if(t.sortie||s.sortie)continue;
                if(t.onWall)continue; // Operators are targeted only by a corresponding attack order.
                if(siege&&stage>=3&&(s.pos.y<19.1f||t.pos.y<19.1f)&&!paths.Clear(s.pos,t.pos))continue;
                if(going&&d2>(bow&&!InPassage(in s)?92:7.84f))continue;
                if(Retreating(in s)&&d2>2.18f*2.18f)continue;
                if(siege&&show.Marching&&defending[s.nation]&&stage>=3){
                    // Hold the next court. A rearguard can be caught in melee,
                    // but troops sent to the seals do not chase back to the ram.
                    float line=stage==3?26.5f:78f;
                    if(t.pos.y<line && d2>(bow?12*12:2.92f*2.92f))continue;
                }
                bool bowHunt=!bow&&t.role==2;
                float reach=bowHunt?Max(radius,s.role==0?25:18):radius;
                if(d2>reach*reach||bow&&bowLoad[j]>=6)continue;
                // A second combatant may assist locally, but cannot chase down
                // another duel from across the battlefield.
                if(!bow&&meleeLoad[j]>0&&d2>12.25f&&t.target!=i){
                    // The last outside guard can run through the bow line
                    // faster than the first pursuit. A nearby escort can
                    // use the vacant second contact, never a third.
                    if(!lastOutside||!defending[t.nation]||t.role==2||d2>64||t.target<0||
                       t.target>=count||troops[t.target].role!=2||troops[t.target].recover>0)continue;
                }
                // Prefer a reciprocal duel. Only take a second place if no open
                // opponent is nearby. A small bias prevents mid-fight target cycling.
                float score=bow?d2+(d2<SafeShot*SafeShot?480:0)+bowLoad[j]*12+(bowLoad[j]>=2?275:0):
                    d2+meleeLoad[j]*34-(t.target==i&&t.role!=2?10:0);
                // A -> B -> C -> D -> A can otherwise rotate just outside
                // weapon reach forever. Let a stalled fighter turn to the local
                // pursuer, keeping the same two physical contact slots.
                if(!bow&&t.role!=2&&t.target==i&&s.pursuitWait>2.2f&&d2<8f&&meleeLoad[j]==1&&
                    (stage<3||paths.Clear(s.pos,t.pos)))score-=34f;
                // Flankers break for exposed archers, others protect nearby duels.
                // An ignored rear rank steadily becomes more attractive to idle infantry.
                if(bowHunt){
                    float exposed=Clamp01((clock-t.lastThreat-3f)/7f);
                    if(!locked&&meleeLoad[j]==0){
                        score*=flank?.18f:Lerp(.95f,.38f,exposed);
                        score-=flank?18f:exposed*12f;
                    }
                    if(j==s.target)score=score*.42f-14f;
                    if(t.target==i)score-=10f;
                }
                if(j==s.target)score-=bow?7:4;
                score+=.035f*(objective-t.pos).sqrMagnitude;
                if(!bow&&d2>10f&&j!=s.target){
                    var meeting=(s.pos+t.pos)*.5f;
                    score+=Min(56f,density[Cell(meeting)]*6.5f);
                }
                if(score>=best)continue;
                if(stage>=3&&!paths.Clear(s.pos,t.pos))score+=23;
                if(score>=best)continue;
                best=score;target=j;
            }
            float search=going?3.35f:show.Clearing&&target<0?87:bow?preferred+3:4.6f;
            var rider=s.sortie?null:MountedOpponent(in s,search);
            if(rider==null&&!bow&&!going&&target<0&&!s.sortie&&scan>.05f){
                // A straggler should join the last stand, but not strip other
                // duels, pursue a retreat through walls or crowd an ordinary mount.
                var next=MountedOpponent(in s,Lerp(4.6f,12,scan));
                if(next!=null&&next.commander)rider=next;
            }
            if(rider!=null&&(target<0||bow&&i%3!=0||!bow&&
                (rider.footThreats<meleeLoad[target]||rider.footThreats==meleeLoad[target]&&
                (s.pos-rider.pos).magnitude-1.02f<(s.pos-troops[target].pos).magnitude))){
                target=-1;
            }else rider=null;
            if(s.target!=target||s.horse!=rider)s.replan=0;
            s.target=target;s.horse=rider;
            Register(in s,1);
        }

        internal bool EnemyMount(int nation,Rider other)=>RiderValid(nation,other)&&other.InSaddle&&other.horseHp>0;
        internal Rider NearMarshal(Rider self,float range,bool includeMounted){
            Rider best=null;
            float nearest=range*range;
            foreach(var other in show.Riders){
                if(!RiderValid(self.faction,other)||other==self||(!includeMounted&&!other.OnFoot))continue;
                float cost=(self.pos-other.pos).sqrMagnitude;
                if(cost>=nearest || stage>=3&&!paths.Clear(self.pos,other.pos))continue;
                nearest=cost;best=other;
            }
            return best;
        }

        internal void ReleaseMark(Rider rider){
            int previous=rider.mark;
            if(!rider.preview&&previous>=0&&previous<count&&meleeLoad[previous]>0)meleeLoad[previous]--;
            rider.mark=-1;
        }
        internal bool MountedMark(Rider r,out Vector2 enemy){
            int j=r.mark;
            if(r.hp>0&&!r.retired&&!r.inside&&j>=0&&j<count&&troops[j].recover<=0&&!allies[r.faction,troops[j].nation]){
                enemy=troops[j].pos;
                return true;
            }
            r.mark=-1;enemy=r.pos;
            return false;
        }
        internal bool MountedTarget(int nation,Vector2 point,float reach,out Vector2 goal,Rider rider){
            int old=rider.mark;
            ReleaseMark(rider);
            goal=point;
            float best=float.PositiveInfinity;
            for(int j=0;j<count;j++){
                ref var t=ref troops[j];
                if(t.recover>0||t.onWall||allies[nation,t.nation]||meleeLoad[j]>=2)continue;
                float d=(t.pos-point).sqrMagnitude;
                if(d>=reach*reach||meleeLoad[j]>0&&d>18&&t.horse!=rider)continue;
                float score=d+meleeLoad[j]*34-(old==j?7:0)-(t.horse==rider?10:0);
                if(score>=best||stage>=3&&!paths.Clear(point,t.pos))continue;
                best=score;goal=t.pos;rider.mark=j;
            }
            if(rider.mark<0)return false;
            if(!rider.preview)meleeLoad[rider.mark]++;
            return true;
        }

        static int ContactLimit(Rider r)=>r.commander?3:2;

        // Keep the closest challenger in front. The others step toward
        // opposite shoulders, using the shorter turn from their current
        // positions. Retargeting is separate: this only adds tangent velocity.
        float FlankOrbit(int i,Rider r,Vector2 inward,float distance){
            if(!r.commander||r.footThreats<2||distance>4.9f||distance<.2f)return 0;
            int lead=i,wing=-1;
            float nearest=distance*distance;
            for(int j=0;j<count;j++){
                ref readonly var peer=ref troops[j];
                if(j==i||peer.role==2||peer.horse!=r||!Standing(in peer))continue;
                float d=(peer.pos-r.pos).sqrMagnitude;
                if(d<nearest||(d==nearest&&j<lead)){
                    if(lead!=i)wing=lead;
                    lead=j;nearest=d;
                }else wing=j;
            }
            if(lead==i)return 0;
            Vector2 front=(troops[lead].pos-r.pos).normalized;
            Vector2 side=new(front.y,-front.x);
            float offset=Vector2.Dot(-inward,side);
            float split=wing<0?0:Vector2.Dot((troops[wing].pos-r.pos).normalized,side);
            float sign=Abs(offset-split)<.03f?(i<wing?-1:1):Sign(offset-split);
            Vector2 desired=side*(.93f*sign)-front*.37f;
            Vector2 tangent=new(inward.y,-inward.x);
            float turn=Vector2.Dot(desired,tangent);
            if(Vector2.Dot(-inward,desired)<0)turn=-sign;
            return turn*1.64f*InverseLerp(4.9f,2.15f,distance);
        }

        Vector2 PersonalSpace(int i,ref Fighter s,int c){
            float spacing=Settings.Current.duelSpacing,nearest=spacing;
            bool sample=combat&&tick%15==0&&s.role!=2&&s.target>=0;
            Vector2 repel=default;
            bool cover=s.target<0&&s.horse==null&&meleeLoad[i]==0;
            int extent=spacing>2?2:1;
            for(int y=-extent;y<=extent;y++)for(int x=-extent;x<=extent;x++)
                for(int j=heads[c+y*GridW+x];j>=0;j=next[j]){
                    ref var other=ref troops[j];
                    if(i==j||other.recover>0||other.onWall)continue;
                    var dif=s.pos-other.pos;
                    float d2=dif.sqrMagnitude;
                    if(d2>=spacing*spacing)continue;
                    float d=Sqrt(d2+.000001f);
                    bool opposing=s.target==j||other.target==i;
                    bool otherBusy=other.target>=0||other.horse!=null||meleeLoad[j]>0;
                    float force=Max(0,.98f-d)*Settings.Current.separation;
                    if(!opposing&&!(s.role==2&&other.role==2&&inLine[i]&&inLine[j]&&
                           Section(s.nation)==Section(other.nation))){
                        // Soft pressure between unrelated fights. Leave enough freedom
                        // for the assigned opponents to actually connect their weapons.
                        bool partners=s.role!=2&&other.role!=2&&
                            (s.target>=0&&s.target==other.target||s.horse!=null&&s.horse==other.horse);
                        float pressure=cover?(otherBusy?3.25f:2.38f):otherBusy?1.64f:.48f;
                        float clearance=partners?Min(ringSeat[i]!=0&&ringSeat[j]!=0?1.03f:1.72f,spacing):spacing;
                        force+=Max(0,clearance-d)*pressure;
                        nearest=Min(d,nearest);
                    }
                    repel+=dif*(force/d);
                }
            if(cover&&encircled!=null&&s.role!=2&&!allies[s.nation,encircled.faction]){
                var away=s.pos-encircled.pos;
                if(away.sqrMagnitude<18)repel+=away.normalized*Max(0,4.2f-away.magnitude)*2.34f;
            }
            if(cover&&s.role!=2&&combat&&stage==2&&show.Clearing&&!defending[s.nation]){
                // Hold the flanks and keep a clear approach to the last defender,
                // even when the whole attacking side has issued a central order.
                float side=Abs(s.pos.x)<.45f?Sign(Sin(s.seed)):Sign(s.pos.x);
                repel.x+=side*Clamp01((8.6f-Abs(s.pos.x))/4.6f)*3.45f;
                repel.y-=Clamp01((s.pos.y-front+2.1f)/3.1f)*2.85f;
                foreach(var r in show.Riders){
                    if(!RiderValid(s.nation,r))continue;
                    var delta=s.pos-r.pos;
                    if(delta.sqrMagnitude<25)repel+=delta.normalized*(5-delta.magnitude)*1.85f;
                }
            }
            if(sample){spacingSamples++;totalSpacing+=nearest;}
            return repel;
        }
        void SampleEngagements(){
            for(int i=0;i<count;i++){
                if(troops[i].recover>0)continue;
                RecordLoad(meleeLoad[i]);
            }
            foreach(var r in show.Riders)if(OnStrength(r)){
                if(!r.commander){RecordLoad(r.footThreats);continue;}
                if(r==encircled)continue;
                peakMarshal=Max(peakMarshal,r.footThreats);
                if(r.footThreats==3)tripleSamples++;
            }
        }
        void RecordLoad(int n){
            peakLoad=Max(peakLoad,n);
            if(n==1)singleSamples++;
            if(n==2)doubleSamples++;
        }
    }
}
