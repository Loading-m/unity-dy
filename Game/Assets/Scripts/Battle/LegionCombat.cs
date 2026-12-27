using UnityEngine;
using Settings = Fenghuo.Game.Core.BattleSettings;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Battle
{
    public sealed partial class LegionFormationSystem
    {
        struct Missile {
            public Vector3 tail,velocity;
            public float life;
            public int faction,kind,post,wave;
            public bool harmless;
        }
        struct Swing {
            public float time,pose,brace,guardUntil,stagger,immuneUntil,pull,elevation,delay;
            public bool active,spent;
            public float flinch,interruptedPose,guardKick;
            public int recoilClip,form,exchange;
            public int volley,wave,hitByWave,pending;
            public uint orders;
            public float counterUntil,chainUntil,tempo;
            public int chain;
            public Vector3 basePrev,tipPrev;
        }
        // Only ordinary blades and pikes are staged. Move every weapon
        // first, sweep against the same defensive poses, then pay out hits.
        // A late array slot can still complete a simultaneous lethal blow.
        struct BladeArc {
            public int fighter;
            public float begin,end;
            public Vector3 h0,t0,h1,t1;
        }
        struct BladeHit {
            public int source;
            public Vector2 direction;
            public Vector3 point,motion;
            public float damage,fraction;
            public bool decisive,graze;
        }
        readonly BladeArc[] strokes=new BladeArc[Capacity];
        readonly BladeHit[] contacts=new BladeHit[Capacity];
        readonly int[] touched=new int[Capacity];
        int strokeCount,touchedCount;
        readonly Missile[] arrows=new Missile[320];
        readonly Vector4[] combatPose=new Vector4[Capacity];
        int shots,hits,blocks,falls,arrowHits,mountedHits,swings,criticalHits;
        int bladeOnBow,bladeBowKills,pikeBowKills,bowDeaths;
        int duelHits,duelParries,footLanceHits;
        const float Gravity=15.2f, Shaft=.87f;
        static float Scale(in Fighter s)=>Settings.Current.soldierScale*(1+.03f*Sin(s.seed));
        static Vector3 At(in Fighter s,Vector3 local)=>World(s.pos,.625f+Lift(s))+Quaternion.Euler(0,s.angle,0)*(local*Scale(s));
        Vector3 Edge(in Fighter s,bool tip){
            var unit=Infantry(s.nation,s.role);
            return unit==null?At(s,Vector3.up):At(s,unit.Contact(s.swing.active?s.swing.time:0,tip,s.swing.active?s.swing.form:0));
        }
        static float Ramp(float t,float a,float b)=>SmoothStep(0,1,InverseLerp(a,b,t));
        static float Bearing(Vector2 direction)=>Atan2(direction.x,direction.y)*Rad2Deg;
        static Vector2 Ground(Vector3 p)=>new(p.x,p.z);

        readonly float[] armyMorale=new float[4];
        int encouragedSwings;
        void ResetFight(){
            strokeCount=touchedCount=0;
            System.Array.Clear(contacts,0,contacts.Length);
            System.Array.Clear(confirmedHits,0,4);
            System.Array.Clear(nextRally,0,4);
            System.Array.Clear(armyMorale,0,4);
            System.Array.Clear(armyGuard,0,4);
            encouragedSwings=0;
            duelHits=duelParries=footLanceHits=0;
            closestRelease=closestThreat=1000;releaseSum=0;bowEvades=drawAborts=0;
            System.Array.Clear(arrows,0,arrows.Length);
            System.Array.Clear(sections,0,sections.Length);
            waveNumber=0;
            peakLoad=singleSamples=doubleSamples=spacingSamples=footAvoids=horseAvoids=0;totalSpacing=0;
            Disband();seekRing=0;ringPeak=ringWaves=ringHits=ringBest=0;
            peakMarshal=tripleSamples=sweepKills=0;sweepFrame=-1;struckThisFrame.Clear();
            ClearField();downedMounts=horseContacts=0;
            bladeOnBow=bladeBowKills=pikeBowKills=bowDeaths=0;
            shots=hits=blocks=falls=arrowHits=mountedHits=swings=criticalHits=0;
        }
        void Report(){
            Debug.Log($"[Rally] inspiredActions={encouragedSwings}");
            Debug.Log($"[Archery] released={shots} average={releaseSum/Max(1,shots):F2} minTarget={(shots>0?closestRelease:0):F2} minHostile={(shots>0?closestThreat:0):F2} safety={SafeShot:F2} retreatSteps={bowEvades} drawAborts={drawAborts}");
            Debug.Log($"[Pursuit] bladeHitsOnBow={bladeOnBow} bladeKillsOnBow={bladeBowKills} pikeKillsOnBow={pikeBowKills} archerDeaths={bowDeaths}");
            Debug.Log($"[MountedDuel] hits={duelHits} parries={duelParries} infantryHits={footLanceHits}");
            Debug.Log($"[Engagements] peak={peakLoad} singleSamples={singleSamples} doubleSamples={doubleSamples} nearestUnrelatedCapped={totalSpacing/Max(1,spacingSamples):F2}m spacingCap={Settings.Current.duelSpacing:F2}m footAvoids={footAvoids} horseAvoids={horseAvoids} peakMarshal={peakMarshal} triple={tripleSamples} sweepKills={sweepKills} surroundPeak={ringPeak} waves={ringWaves} groupedHits={ringHits} bestWave={ringBest}");
            Debug.Log($"[Combat] swings={swings} contacts={hits} parries={blocks} shots={shots} arrowHits={arrowHits} lanceHits={mountedHits} falls={falls} mountedContacts={horseContacts} mountedFalls={downedMounts} retained={fallen.Count} retiredField={departed} cleanHits={criticalHits}");
        }

        bool Deflect(ref Fighter t,Vector3 h0,Vector3 t0,Vector3 h1,Vector3 t1,Vector2 incoming,bool arrow,int kind,bool fiery,bool liveContact,bool infantry)
        {
            if(Vector2.Dot(Dir(t.angle*Deg2Rad),incoming)>-.12f)return false;
            bool shield=t.role==0&&t.swing.brace>.41f;
            bool parry=t.role!=2&&t.swing.active&&!arrow&&(infantry?
                t.swing.time>=.26f&&t.swing.time<.725f:t.swing.pose>.21f);
            if(!shield&&!parry)return false;
            Vector3 a,b;
            if(shield){
                float g=t.swing.brace;
                a=At(t,CombatMotion.GuardAxisBase(g));
                b=a+Vector3.up*(2*CombatMotion.GuardHalfHeight);
            }else{a=Edge(t,false);b=Edge(t,true);}
            if(!CombatMotion.Swept(h0,t0,h1,t1,a,b,shield?.403f*Scale(t):.094f,out var spark))return false;
            t.velocity+=incoming*.79f;
            if(liveContact){
                if(infantry){
                    // Let the guard absorb the collision before countering.
                    // A counter still has to turn, wind up and make contact.
                    t.swing.guardUntil=Min(t.swing.guardUntil,clock+.055f);
                    t.swing.counterUntil=clock+(shield?.51f:.86f);
                    t.wind=Min(t.wind,.13f);
                }
                if(shield){
                    t.swing.guardKick=1;
                    // The tolerant collision capsule catches the swept edge
                    // slightly before it reaches the visible convex shield.
                    float g=t.swing.brace;
                    var hub=At(t,CombatMotion.GuardCentre(g));
                    var normal=Quaternion.Euler(0,t.angle,0)*Quaternion.Euler(-3,Lerp(-14,0,g),0)*Vector3.forward;
                    var radial=Vector3.ClampMagnitude(Vector3.ProjectOnPlane(spark-hub,normal),.355f*Scale(t));
                    float boss=Lerp(.12f,.04f,Clamp01(radial.magnitude/(.355f*Scale(t))));
                    spark=hub+radial+normal*(boss*Scale(t));
                }
                show.Contact(spark,t1-t0,World(incoming,0),.625f+Lift(t),true,kind,fiery);
            }
            blocks++;return true;
        }

        // Alternate by the actual measure. A long step favours the extended
        // point; in close company the elbow folds and the blade cuts across.
        // A fighter remembers the last choice even when a blow is interrupted.
        int NextForm(in Fighter s,float gap){
            int available=Infantry(s.nation,s.role)?.FormCount??0;
            int n=Min(CombatMotion.ExtraForms(s.role),available);
            if(n<=0)return 0;
            float r=Hash((int)(s.seed*1471f)+761*s.swing.exchange);
            float range=gap/Max(.52f,Scale(s));
            int next;
            if(s.role==0){
                next=range>1.445f?(r<.61f?1:r<.86f?0:3):
                    range<1.22f?(r<.48f?2:r<.75f?3:0):
                    r<.29f?0:r<.56f?1:r<.79f?2:3;
            }else next=range<1.704f?(r<.68f?0:1):range>1.974f?(r<.32f?2:r<.63f?1:0):
                r<.43f?0:r<.66f?1:2;
            if(next>n)next=0;
            if(s.swing.exchange>0&&s.swing.form==next)
                next=next!=0?0:s.role==0&&range<1.34f&&n>=2?2:
                    s.role==1&&range>1.80f&&r<.215f&&n>=2?2:1;
            return next;
        }

        // Plan shields before anyone starts their wind-up. When both sides
        // could pre-empt, only the slower fighter reads the incoming stroke.
        // Never roll repeatedly every frame or tie initiative to array order.
        static float Initiative(in Fighter s)=>Hash((int)(s.seed*677f)+s.swing.exchange*317);
        void PlanGuards(){
            if(!combat)return;
            var cfg=Settings.Current;
            for(int i=0;i<count;i++){
                ref var s=ref troops[i];
                if(s.role!=0||s.recover>0||s.target<0||s.target>=count||s.horse!=null)continue;
                ref var a=ref s.swing;
                if(a.active||a.stagger>.31f||a.guardUntil>clock||a.counterUntil>clock)continue;
                ref var foe=ref troops[s.target];
                if(foe.role==2||foe.target!=i||foe.recover>0||!foe.ready||foe.horse!=null)continue;
                ref var b=ref foe.swing;
                if(b.active ? b.time>.245f : b.stagger>.29f||foe.wind>.064f||b.brace>.24f)continue;
                if(foe.role==0&&!b.active&&s.ready&&s.wind<=.064f&&Initiative(in s)>=Initiative(in foe))continue;
                if(Vector2.Dot(Dir(s.angle*Deg2Rad),foe.pos-s.pos)<=0)continue;
                if(Hash((int)(s.seed*439f)+a.exchange*191+b.exchange*773)>=cfg.guardChance)continue;
                a.guardUntil=clock+cfg.swingSeconds*(b.active?.43f:.575f);
            }
        }

        void ResolveStrokes(){
            for(int n=0;n<strokeCount;n++){
                ref var arc=ref strokes[n];
                ref var s=ref troops[arc.fighter];
                s.swing.spent=Strike(s.nation,arc.h0,arc.t0,arc.h1,arc.t1,Dir(s.angle*Deg2Rad),
                    s.role==1?.84f:.74f,0,false,s.target,s.horse,s.role,form:s.swing.form,arcIndex:n);
            }
            for(int n=0;n<touchedCount;n++){
                int victim=touched[n];
                ref var blow=ref contacts[victim];
                ref var from=ref troops[blow.source];
                ApplyContact(victim,from.nation,blow.direction,blow.damage,0,from.role,false,
                    blow.point,blow.motion,blow.decisive,true,blow.graze);
                blow=default;
            }
            strokeCount=touchedCount=0;
        }

        // Resolve one target at most per swing. A recovered guard and a missed strike cost no HP.
        bool Strike(int faction,Vector3 h0,Vector3 t0,Vector3 h1,Vector3 t1,Vector2 direction,
                    float damage,int kind,bool harmless=false,int mark=-1,Presentation.SiegeDirector.Rider mountedMark=null,int weapon=-1,bool fiery=false,int wave=0,int form=0,int arcIndex=-1)
        {
            int source=arcIndex<0?-1:strokes[arcIndex].fighter;
            bool arrow=kind==1;
            Vector2 centre=Ground((h0+t0+h1+t1)*.25f);
            int closest=-1;float first=float.PositiveInfinity;Vector3 point=default;
            bool decisive=false;
            float fraction=0;
            bool checkHeight=kind==0&&(weapon==0&&form==3||weapon==1&&form==2);
            for(int j=0;j<count;j++){
                ref Fighter t=ref troops[j];
                if(t.recover>0||allies[faction,t.nation]||(centre-t.pos).sqrMagnitude>4.84f)continue;
                if(t.onWall&&(!arrow||mark!=j))continue;
                if(stage>=3&&!paths.Clear(centre,t.pos))continue;
                float scale=Scale(t);
                Vector3 feet=World(t.pos,.62f+Lift(t));
                bool body,clean=false;float at;
                Vector3 contact;
                if(checkHeight){
                    var rig=Infantry(t.nation,t.role);
                    Vector3 head=rig!=null?rig.Head(t.swing.time,t.swing.active?t.swing.form:-1):default;
                    if(head.y<1f)head=Vector3.up*1.42f;
                    body=CombatMotion.HighContact(h0,t0,h1,t1,feet,At(t,head),scale,
                        Settings.Current.weakPointRadius,out contact,out clean,out at);
                }else body=CombatMotion.Swept(h0,t0,h1,t1,feet+Vector3.up*(.44f*scale),
                    feet+Vector3.up*(1.43f*scale),scale*.302f+(arrow?.028f:.064f),out contact,out at);
                if(!body&&t.swing.brace<.41f&&!t.swing.active)continue;
                float depth=Vector2.Dot(t.pos-Ground(h0),direction);
                if(depth>=first)continue;
                if(Deflect(ref t,h0,t0,h1,t1,direction,arrow,kind,fiery,!harmless&&combat,source>=0))return true;
                if(body){closest=j;first=depth;point=contact;decisive=clean;fraction=at;}
            }
            // The heavier infantry shaft value must not multiply horse damage.
            if(StrikeRider(faction,h0,t0,h1,t1,direction,arrow?.71f:damage,kind,harmless,first,mountedMark,fiery,source))return true;
            if(closest<0)return false;
            ref Fighter victim=ref troops[closest];
            // Separate shafts from the same line may both strike. Once the
            // pair lands, recoil immunity holds; no change to cavalry or walls.
            if(arrow&&wave>0&&victim.swing.hitByWave==-wave)return true;
            bool secondArrow=arrow&&!victim.onWall&&wave>0&&victim.swing.hitByWave==wave;
            if(harmless||!combat||victim.swing.immuneUntil>clock&&!secondArrow||kind==0&&closest!=mark&&meleeLoad[closest]>=2)return true;
            if(arrow&&!victim.onWall&&wave>0)victim.swing.hitByWave=secondArrow?-wave:wave;
            if(kind==0&&victim.role==2&&!victim.onWall)
                damage*=Settings.Current.bowMeleeExposure;
            if(source>=0){
                // The active interval may begin or end part-way through
                // this frame. Compare impacts in the original time base.
                fraction=Lerp(strokes[arcIndex].begin,strokes[arcIndex].end,fraction);
                ref var blow=ref contacts[closest];
                if(blow.damage==0)touched[touchedCount++]=closest;
                else if(fraction>blow.fraction || (fraction==blow.fraction&&
                        troops[source].seed<=troops[blow.source].seed))return true;
                // A sliding edge catches the armour obliquely. This never
                // changes a vital hit, a shot, cavalry or an exposed archer.
                Vector2 across=Ground((t1-t0)+(h1-h0));
                bool graze=!decisive&&victim.role!=2&&across.sqrMagnitude>1e-7f&&
                    Vector2.Dot(across.normalized,(victim.pos-Ground(point)).normalized)<.50f;
                blow=new BladeHit{source=source,direction=direction,point=point,motion=t1-t0,
                    damage=damage,fraction=fraction,decisive=decisive,graze=graze};
                return true;
            }
            ApplyContact(closest,faction,direction,damage,kind,weapon,fiery,point,t1-t0,decisive,false,false);
            return true;
        }

        void ApplyContact(int closest,int faction,Vector2 direction,float damage,int kind,int weapon,bool fiery,
                          Vector3 point,Vector3 motion,bool decisive,bool infantry,bool graze,bool marshal=false){
            ref Fighter victim=ref troops[closest];
            bool arrow=kind==1;
            // A blocked edge, a real armour strike and an immune overlap must
            // look different. Keep visual randomness out of the simulation.
            show.Contact(point,motion,World(direction,0),.625f+Lift(victim),false,kind,fiery);
            hits++;confirmedHits[faction]++;
            if(arrow)arrowHits++;else if(kind==2){mountedHits++;if(!marshal)footLanceHits++;}
            if(victim.role==2&&weapon==0)bladeOnBow++;
            victim.lastThreat=clock;
            // Never apply a decisive infantry hit to a general, mount or
            // battlement. Shields, crossed blades and immunity already won.
            float lifeBefore=victim.stamina;
            if(decisive){victim.stamina=0;if(marshal)sweepKills++;else criticalHits++;}
            else{
                if(graze)damage*=.65f;
                if(kind!=3)damage=BoostedStrike(faction,damage,point,kind);
                victim.stamina-=ArmyDamage(faction,victim.nation,damage);
            }
            MarkHit(faction,point,lifeBefore-Max(0,victim.stamina),kind,decisive);
            // Momentum carries a committed counter through a light hit.
            // A clean blow can still stop a wind-up or punish recovery.
            ref var reply=ref victim.swing;
            bool duel=infantry&&victim.role!=2;
            bool follow=duel&&victim.stamina>0&&reply.active&&
                (graze||!reply.spent&&reply.time>=.242f&&reply.time<.645f);
            victim.velocity+=direction*(follow?.78f:graze?1.12f:kind==2?4.25f:arrow?1.19f:2.11f);
            var push=Quaternion.Euler(0,-victim.angle,0)*World(direction,0);
            victim.swing.recoilClip=Abs(push.z)>=Abs(push.x)?(push.z<=0?0:1):(push.x<0?2:3);
            victim.swing.interruptedPose=victim.swing.active?Clamp01(victim.swing.time)+2*victim.swing.form:-1;
            victim.swing.flinch=kind>=2?1:arrow?.69f:.91f;
            reply.immuneUntil=clock+(victim.onWall?.105f:.53f);
            reply.guardUntil=0;
            if(follow){
                reply.stagger=.16f;
            }else{
                reply.active=false;
                reply.stagger=graze?.49f:1;
                victim.wind=duel?(graze?.085f:.18f):.29f;
                reply.chain=0;reply.counterUntil=0;
            }
            if(victim.stamina<=0){
                if(victim.role==2){
                    bowDeaths++;
                    if(weapon==0)bladeBowKills++;
                    else if(weapon==1)pikeBowKills++;
                }
                RecordFall(victim,Bearing(-direction));
                victim.recover=Settings.Current.downTime;
                victim.angle=Bearing(-direction);victim.target=-1;
                victim.swing=default;
                falls++;
            }
        }

        // The mounted rig supplies the moving lance segment in world space.
        internal bool Lance(int faction,Vector3 h0,Vector3 t0,Vector3 h1,Vector3 t1,bool preview,int mark=-1,bool fiery=false,Presentation.SiegeDirector.Rider unhorsed=null)
        {
            if(count==0&&unhorsed==null)return false;
            if(!preview)foreach(var other in show.Riders)if(EnemyMount(faction,other))return false;
            return Strike(faction,h0,t0,h1,t1,Ground(t1-h1).normalized,1.04f,2,preview,mark,unhorsed,fiery:fiery);
        }
        public Vector2 HorseReturn(Vector2 from,Vector2 home){
            if(stage<3)return home;
            if(siege&&from.y<19.24f)return GateWaypoint(from,Clamp(home.x*.28f,-2.3f,2.3f));
            return paths.Next(paths.Project(from),paths.Project(home));
        }
        public Vector2 HorsePosition(Vector2 p,float route){
            if(siege&&stage>=3&&p.y<19.1f)return GateBound(p,.48f);
            if(stage>=3)return paths.Project(p);
            return new Vector2(Clamp(p.x,-14.35f,14.35f),Clamp(p.y,BridgeSouth+.47f,10.34f));
        }

        public int Volley(int nation,bool fire){
            bool full=false;
            int fired=0,limit=RoundToInt((fire?24:16)*Settings.Current.arrows);
            for(int i=nation;i<regularCount&&fired<limit;i+=4){
                ref Fighter s=ref troops[i];
                if(s.role!=2||s.recover>0||s.onWall||s.counterShots>0)continue;
                int order=fire?2:1;
                if(s.swing.volley==0)s.swing.volley=order;
                else if(s.swing.pending<8){
                    s.swing.orders|=(uint)order<<(s.swing.pending*2);
                    s.swing.pending++;
                }else{full=true;continue;}
                s.swing.delay=0;
                if(!s.swing.active)s.wind=0;
                fired++;
            }
            return fired==0&&full?-1:fired;
        }

        void Prepare(ref Fighter s,int i,bool ready,float dt){
            ref Swing act=ref s.swing;
            // Morale shortens pauses, while battle buffs apply separately
            // to measured melee tempo. Bow release stays on its rank clock.
            s.wind-=dt*(1+armyMorale[s.nation]*.01f*Settings.Current.moraleRecovery);
            act.delay-=dt;
            act.stagger=MoveTowards(act.stagger,0,dt*2.87f);
            act.guardKick=MoveTowards(act.guardKick,0,dt*5.3f);
            bool counter=clock<act.counterUntil;
            act.brace=MoveTowards(act.brace,clock<act.guardUntil?1:0,dt*(counter?8:6));
            bool special=act.volley>0&&act.delay<=0&&s.counterShots<=0;
            if(s.role==2&&!s.onWall&&s.counterShots<=0){
                ref var line=ref sections[Section(s.nation)];
                if(!act.active&&!(ready&&inLine[i]&&line.draw&&s.wind<=0)){
                    ready=false;
                    special=false;
                }
            }
            if(ringSeat[i]!=0&&!ringStrike)ready=false;
            bool danger=s.role==2&&!s.onWall&&(act.active||ready||special)&&NearestThreat(in s,out _)<SafeShot;
            // Match the VAT and native breach cutaway. Hold queued gift volleys
            // until their archer is visible and can draw the bow again.
            if(s.role==2&&show.Breaching&&show.Crossing<2.5f&&s.pos.y<23.8f){
                act.active=false;
            }else if(danger){
                if(act.active&&!act.spent)drawAborts++;
                act.active=false;
                s.wind=Max(s.wind,.22f);
            }else if(s.target<0&&s.horse==null||!combat&&!special&&act.volley==0){
                act.active=false;
            }else if(!act.active && s.wind<=0 && (ready||special) && act.stagger<.29f && act.brace<.24f&&
                     (s.role!=0||clock>=act.guardUntil)){
                ref Fighter enemy=ref troops[s.target>=0?s.target:i];
                var aim=s.horse!=null?s.horse.pos:enemy.pos;
                if(s.role==2 || Abs(DeltaAngle(s.angle,Bearing(aim-s.pos)))<29){
                    if(s.role==2)act.wave=s.counterShots>0?0:sections[Section(s.nation)].wave;
                    s.lastAction=clock;
                    act.active=true;act.time=0;act.spent=false;
                    if(armyMorale[s.nation]>0)encouragedSwings++;
                    if(s.role!=2){
                        act.wave=ringSeat[i]!=0?ringWave:0;
                        act.form=NextForm(in s,(aim-s.pos).magnitude);
                        act.exchange++;swings++;
                        bool duel=s.horse==null&&enemy.role!=2;
                        if(clock>=act.chainUntil||!duel)act.chain=0;
                        float variation=Hash((int)(s.seed*739f)+act.exchange*613);
                        act.tempo=duel?Lerp(.824f,1.162f,variation)*(counter?.83f:act.chain>0?.9f:1):1;
                        act.counterUntil=0;
                    }
                }
            }
            if(!act.active){
                act.pose=MoveTowards(act.pose,0,dt*4);
                act.pull=MoveTowards(act.pull,0,dt*7);
                act.elevation=MoveTowards(act.elevation,-.26f,dt*2.42f);
                act.basePrev=Edge(s,false);act.tipPrev=Edge(s,true);
                return;
            }
            float duration=s.role==2?Settings.Current.drawSeconds/.67f:Settings.Current.swingSeconds;
            if(s.role==0)duration*=act.form switch{1=>.968f,2=>.849f,3=>1.079f,_=>1f};
            else if(s.role==1&&act.form>0)duration*=act.form==2?1.062f:.955f;
            float last=act.time;
            if(s.role!=2){
                // Preserve the baked blade path and its contact window. Vary
                // the lift and return more than the actual cutting stroke.
                float drive=Ramp(last,.21f,.31f)*(1-Ramp(last,.58f,.69f));
                duration*=Lerp(act.tempo,1,drive*.54f)/BattleSpeed(s.nation);
            }
            act.time+=dt/Max(.1f,duration);
            float u=act.time;
            if(s.role==2){
                Shoot(ref s,u);
            }else{
                // Raise, commit, follow through, recover. Only the forward stroke is live.
                // For melee, the second motion channel carries the returning wrist.
                act.pose=CombatMotion.StrikePose(s.role,u,out act.pull);
                var h=Edge(s,false);var tip=Edge(s,true);
                if(!act.spent&&u>=.305f&&last<.645f){
                    float begin=InverseLerp(last,u,.305f),end=InverseLerp(last,u,.645f);
                    strokes[strokeCount++]=new BladeArc{fighter=i,begin=begin,end=end,
                        h0=Vector3.Lerp(act.basePrev,h,begin),t0=Vector3.Lerp(act.tipPrev,tip,begin),
                        h1=Vector3.Lerp(act.basePrev,h,end),t1=Vector3.Lerp(act.tipPrev,tip,end)};
                }
                act.basePrev=h;act.tipPrev=tip;
            }
            if(u>=1){
                act.active=false;act.pose=0;
                if(s.role==2)s.wind=Max(s.wind,.19f);
                else if(s.horse!=null||s.target<0||troops[s.target].role==2)
                    s.wind=Max(s.wind,.16f+.37f*Hash(i*29+tick));
                else{
                    float pressure=Hash((int)(s.seed*721f)+act.exchange*353);
                    bool press=ready&&act.chain<2&&(counter||act.spent&&pressure<.65f-.19f*act.chain);
                    act.chain=press?act.chain+1:0;
                    act.chainUntil=clock+.22f;
                    float pause=press?.012f+pressure*.059f:.105f+pressure*.212f;
                    s.wind=Max(s.wind,pause/BattleSpeed(s.nation));
                }
            }
        }

        void Shoot(ref Fighter s,float u){
            ref var act=ref s.swing;
            var targetPos=s.horse!=null?s.horse.pos:troops[s.target].pos;
            var targetVelocity=s.horse!=null?s.horse.velocity:troops[s.target].velocity;
            bool high=s.horse==null&&troops[s.target].onWall;
            // Loose at a point on the actual actor. Travel and deflection, not
            // the chosen aim point, determine which body the shaft encounters.
            float aimHeight=s.horse==null?0:s.horse.OnFoot?1.11f:Hash((int)(s.seed*711)+s.horse.serial*31)>.43f?2.11f:1.23f;
            var dest=World(targetPos,s.horse!=null?.63f+aimHeight*s.horse.MountScale:1.63f+(high?WallRise:0));
            float distance=(targetPos-s.pos).magnitude;
            float flight=Clamp(distance/Settings.Current.arrowSpeed,.27f,1.73f);
            // Lead a committed charge, while a last-moment change of
            // direction can still evade the actual in-flight shaft.
            float lead=s.horse!=null?.73f:high?.66f:.88f;
            var drift=World(Vector2.ClampMagnitude(targetVelocity,s.horse!=null?5.45f:3.95f),0)*lead;
            flight=Clamp(Ground(dest+drift*flight-World(s.pos,0)).magnitude/Settings.Current.arrowSpeed,.27f,1.73f);
            dest+=drift*flight;
            var hand=NockAt(s,.67f);
            Vector3 velocity=(dest-hand)/flight+Vector3.up*(Gravity*flight*.5f);
            float elevation=Atan2(velocity.y,Ground(velocity).magnitude);
            act.elevation=Lerp(-.26f,elevation,Ramp(u,0,.4f)*(1-Ramp(u,.78f,1)));
            float yaw=s.angle;
            if(u<.67f){
                yaw=MoveTowardsAngle(yaw,Bearing(Ground(velocity)),8);
                s.angle=yaw;
            }
            act.pull=Ramp(u,.075f,.57f)*(1-Ramp(u,.67f,.725f));
            var nockNow=NockAt(s,u);
            var axis=Quaternion.Euler(-act.elevation*Rad2Deg,yaw,0)*Vector3.forward;
            if(u<.67f){
                if(u>.065f)ArrowVisual(nockNow,(NockAt(s,u,true)-nockNow).normalized,0,false);
                return;
            }
            if(act.spent)return;
            act.spent=true;
            int kind=act.volley;
            if(s.horse==null&&(s.target<0||troops[s.target].recover>0)||Abs(DeltaAngle(yaw,Bearing(Ground(velocity))))>22)return;
            float hostile=s.onWall?distance:NearestThreat(in s,out _);
            if((!s.onWall&&(distance<SafeShot||hostile<SafeShot))||stage>=3&&!paths.Clear(s.pos,targetPos))return;
            int post=0;
            if(high){
                if(s.counterShots<=0||s.counterPost!=s.target+1||!combat||!AtStation(s.target))return;
                post=s.counterPost;
                kind=s.counterFire?2:1;
                if(--s.counterShots<=0)s.counterPost=0;
                show.CounterReleased(s.target);
            }else if(kind!=0){
                act.volley=(int)(act.orders&3);
                act.orders>>=2;
                if(act.pending>0)act.pending--;
            }
            closestRelease=Min(closestRelease,distance);closestThreat=Min(closestThreat,hostile);
            releaseSum+=distance;
            // Hold one frame at full draw even if a long frame skipped the exact release time.
            act.pull=1;
            var release=hand;
            arrows[shots++%arrows.Length]=new Missile{tail=release,velocity=axis*velocity.magnitude,
                faction=s.nation,life=2.2f,kind=kind,post=post,wave=act.wave,harmless=!combat};
            ArrowVisual(release,axis,kind,true,(shots-1)%arrows.Length);
            show.ReleaseArrow(kind>0);
        }

        static bool ArrowAtGate(Vector3 tip){
            // Front faces of the closed leaves, gateposts and flanking stone walls in pass.py.
            if(tip.y>=7.86f)return false;
            float x=Abs(tip.x);
            return tip.z>=(x<4.5f?12.62f:x<5.5f?11.5f:13.5f);
        }

        void MoveArrows(float dt){
            for(int j=0;j<arrows.Length;j++){
                ref Missile a=ref arrows[j];
                if(a.life<=0)continue;
                Vector3 start=a.tail+a.velocity.normalized*Shaft;
                a.tail+=a.velocity*dt+Vector3.down*(Gravity*.5f*dt*dt);
                a.velocity.y-=Gravity*dt;
                Vector3 axis=a.velocity.normalized,end=a.tail+axis*Shaft;
                a.life-=dt;
                if(end.y<=.65f||(stage<3?ArrowAtGate(end):!paths.Clear(Ground(start),Ground(end)))){
                    if(a.kind==2&&!a.harmless&&combat){
                        var spot=end;
                        if(end.y<=.65f)spot=Vector3.Lerp(start,end,InverseLerp(start.y,end.y,.65f));
                        else{
                            // An arrow can travel over a metre in one update. Put
                            // the flame on the near face, not inside the timber.
                            var lo=start;var hi=end;
                            for(int k=0;k<6;k++){
                                var mid=(lo+hi)*.5f;
                                if(stage<3?ArrowAtGate(mid):!paths.Clear(Ground(start),Ground(mid)))hi=mid;
                                else lo=mid;
                            }
                            spot=lo;
                        }
                        show.FireImpact(spot,axis,.86f);
                    }
                    a.life=0;continue;
                }
                if(Strike(a.faction,start,start,end,end,Ground(axis).normalized,a.post>0?(a.kind==2?1.39f:1.11f):Settings.Current.bowDamage,1,a.harmless,a.post-1,fiery:a.kind==2,wave:a.wave)){
                    a.life=0;continue;
                }
                ArrowVisual(a.tail,axis,a.kind,true,j);
            }
        }
    }
}
