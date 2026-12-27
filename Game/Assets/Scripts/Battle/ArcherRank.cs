using UnityEngine;
using Settings=Fenghuo.Game.Core.BattleSettings;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Battle
{
    public sealed partial class LegionFormationSystem
    {
        // For the siege, allies share a firing line across the same approach.
        // The free-for-all has one line on each home edge. Convoy guards
        // dress on their own wagon. Only actual living archers use slots.
        struct BowPost {
            public int unit;
            public float lateral;
        }
        struct BowSection {
            public int count, ready, available, wave;
            public float nextDraw, waitingSince;
            public bool draw, gift;
        }
        readonly BowPost[] bowPosts=new BowPost[Capacity];
        readonly BowSection[] sections=new BowSection[4];
        readonly Vector2[] firingPost=new Vector2[Capacity];
        readonly bool[] inLine=new bool[Capacity];
        readonly int[] lineSize=new int[4];
        int waveNumber;
        int Section(int nation)=>siege?(defending[nation]?1:0):nation;
        Vector2 RankFront(int n)=>siege?Vector2.up*Direction(n):escort?Vector2.up:-Dir(n*PI*.5f);
        static Vector2 RankRight(Vector2 front)=>new Vector2(front.y,-front.x);
        float BowReach=>Min(24,StandOff+Settings.Current.bowReachExtra);
        static float ClipHalfWidth(float fieldWidth,int men,float space)=>
            men<2?0:Min(fieldWidth,(men-1)*space*.5f);
        static float FileOffset(int number,int n,float half)=>n<2?0:Lerp(-half,half,number/(n-1f));

        Vector2 RankOrigin(int n,float half){
            if(escort){
                float lane=(n-1.5f)*10.85f;
                return new Vector2(lane,Max(20.4f,carts[n].y-5.4f));
            }
            float depth=StandOff*.85f;
            if(!siege){
                var centre=new Vector2(0,36.6f);
                return centre-RankFront(n)*Min(13.8f,depth+4.35f);
            }
            float offset=stage switch{
                3=>Clamp(depth,5.1f,8.07f),
                4=>defending[n]?5.1f:Min(9.42f,depth),
                _=>Min(10.55f,depth)
            };
            float z=front-Direction(n)*offset;
            if(stage==2){
                if(defending[n])z=Min(9.14f,z);
                else z=Min(-6.84f,z);
            }
            float x=0;
            // The three posts lie on one transverse line. Once one or more
            // are taken the archers can shift across without chasing a victim.
            if(stage==3&&openCamps!=0){
                bool a=(openCamps&1)!=0,b=(openCamps&2)!=0,c=(openCamps&4)!=0;
                x=((b?-15:a?0:15)+(c?15:a?0:-15))*.5f;
                x=Clamp(x,-18.55f+half,18.55f-half);
            }
            return new Vector2(x,z);
        }

        bool CanForm(in Fighter s)=>s.role==2 && Standing(in s) && !Travelling(in s) &&
            !Retreating(in s) && !(siege&&stage==2&&defending[s.nation]&&!show.Clearing);
        void FormBows(){
            System.Array.Clear(inLine,0,count);
            System.Array.Clear(lineSize,0,4);
            for(int k=0;k<4;k++){
                ref var line=ref sections[k];
                line.ready=line.available=line.count=0;
                line.draw=line.gift=false;
            }
            for(int i=0;i<count;i++){
                ref readonly var s=ref troops[i];
                if(CanForm(in s))lineSize[Section(s.nation)]++;
            }
            for(int group=0;group<4;group++){
                int men=lineSize[group];
                ref var unit=ref sections[group];
                if(men==0){unit.waitingSince=-1;continue;}
                int nation=-1;
                Vector2 right=default;
                for(int i=0;i<count;i++){
                    ref readonly var s=ref troops[i];
                    if(!CanForm(in s)||Section(s.nation)!=group)continue;
                    if(nation<0){nation=s.nation;right=RankRight(RankFront(nation));}
                    // Order by the actual lateral coordinate; the next man
                    // closes a gap instead of crossing the whole line.
                    float lateral=Vector2.Dot(s.pos,right);
                    int j=unit.count++;
                    while(j>0&&bowPosts[j-1].lateral>lateral){
                        bowPosts[j]=bowPosts[j-1];j--;
                    }
                    bowPosts[j]=new BowPost{unit=i,lateral=lateral};
                }
                float width=escort?5.17f:!siege?10.45f:stage<3?14.15f:stage==4?17.72f:18.55f;
                float spacing=Max(1.16f*Settings.Current.soldierScale,Settings.Current.bowFileSpacing);
                float half=ClipHalfWidth(width,men,spacing);
                var origin=RankOrigin(nation,half);
                for(int j=0;j<men;j++){
                    int i=bowPosts[j].unit;
                    var p=origin+right*FileOffset(j,men,half);
                    if(stage>=3)p=paths.Project(p);
                    firingPost[i]=p;
                    inLine[i]=true;
                }
            }
        }
        // The entire section raises its bows on one simulation tick. Hold
        // slightly for a late arrival, but never stall for a man in danger.
        void DrawTogether(){
            for(int i=0;i<count;i++){
                ref readonly var s=ref troops[i];
                if(!inLine[i] || s.recover>0 || s.counterShots>0 || s.swing.active)continue;
                ref var line=ref sections[Section(s.nation)];
                if(s.target<0&&s.horse==null)continue;
                line.available++;
                if(!s.ready || s.wind>0 || s.swing.stagger>=.29f)continue;
                line.ready++;
                if(s.swing.volley>0)line.gift=true;
            }
            for(int g=0;g<4;g++){
                ref var line=ref sections[g];
                if(line.ready==0){line.waitingSince=-1;continue;}
                if(line.waitingSince<=0)line.waitingSince=clock;
                if(clock<line.nextDraw&&!line.gift)continue;
                if(!line.gift&&clock-line.waitingSince<.38f&&
                    (line.ready<line.available||line.ready<line.count&&line.ready*2<=line.count))continue;
                line.draw=true;line.wave=++waveNumber;
                line.waitingSince=-1;
                line.nextDraw=clock+Max(Settings.Current.bowVolleyInterval,Settings.Current.drawSeconds/.67f+.23f);
            }
        }

#if UNITY_EDITOR
        public static void VerifyArcherRanks(){
            foreach(int n in new[]{1,2,3,7,13,22,36}){
                float h=ClipHalfWidth(18.55f,n,1.61f);
                for(int j=0;j<n;j++){
                    float dx=FileOffset(j,n,h);
                    if(Abs(dx)>18.56f||Abs(dx+FileOffset(n-1-j,n,h))>.001f||
                       (j>0&&dx-FileOffset(j-1,n,h)<1))
                        throw new System.Exception("Invalid bow post spacing");
                }
            }
            Debug.Log("[Archery] Verified seven transverse line widths");
        }
#endif
    }
}
