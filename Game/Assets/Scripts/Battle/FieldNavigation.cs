using UnityEngine;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Battle
{
    // Three fixed sites shared by the importer, camera and clearance tests.
    // The cart race uses the same road before the tents have been pitched.
    public readonly struct CampSite {
        // file is the approved FBX. node is an individual pitch in the yard.
        public readonly string node,file;
        public readonly Vector2 center;
        public readonly float radius,scale,yaw,ceiling;
        CampSite(string key,float x,float z,float r,float top){
            node=file=key;center=new Vector2(x,z);radius=r;scale=1;yaw=0;ceiling=top;
        }
        CampSite(string key,int source,float x,float z,float r,float size,float angle){
            var original=All[source];
            file=original.file;node=key;center=new Vector2(x,z);radius=r;scale=size;yaw=angle;
            ceiling=.60f+size*(original.ceiling-.60f);
        }
        // Only these three entries are respawn landmarks and control points.
        public static readonly CampSite[] All={
            new("CampCenter",0,45.75f,4.5f,4.98f),
            new("CampLeft",-14.5f,44.95f,3.82f,3.57f),
            new("CampRight",14.5f,44.95f,3.82f,3.30f)
        };
        // Rear pickets leave the centre road and both ±8 m columns open.
        public static readonly CampSite[] Layout={
            All[0],All[1],All[2],
            new("CampReserveWest",2,-4.10f,58.82f,2.48f,.645f,-23),
            new("CampReserveEast",1, 4.19f,59.45f,2.48f,.645f, 38),
            new("CampWatchWest",  1,-12.1f,54.80f,2.65f,.690f,16),
            new("CampWatchEast",  2, 12.2f,55.00f,2.65f,.690f,-22),
            new("CampFlankWest",  2,-22.45f,38.55f,2.25f,.58f,-49),
            new("CampFlankEast",  1,22.35f,38.65f,2.25f,.58f,61)
        };
        public bool Contains(Vector2 p,float pad=0)=>(p-center).sqrMagnitude<=(radius+pad)*(radius+pad);
    }
    // Ground routes account for tents, wrecks, the royal standard and moving carts.
    public sealed class FieldNavigation
    {
        public static readonly Vector2[] Fires={new(-22,27),new(22,27),new(-22,46),new(22,46)};
        const int Sides=8, MaxObstacles=24, MaxNodes=2+Sides*MaxObstacles;
        const float Left=-26,Right=26,Near=19.1f;
        float Far=>royalGround?95.3f:55.3f;
        bool royalGround,staticMap;
        float lastPadding;
        // Reuse the visibility graph for every file on the same static field.
        readonly float[] links=new float[MaxNodes*MaxNodes];
        readonly Vector2[] centers=new Vector2[MaxObstacles],nodes=new Vector2[MaxNodes];
        readonly float[] radius=new float[MaxObstacles],cost=new float[MaxNodes];
        readonly bool[] closed=new bool[MaxNodes];
        readonly int[] first=new int[MaxNodes];
        int obstacles,vertices;
        bool dirty;

        public void Configure(bool royal,Vector2[] carts,float padding,int cartMask=-1)
        {
            if(carts==null&&staticMap&&royal==royalGround&&lastPadding==padding)return;
            staticMap=carts==null;
            lastPadding=padding;
            obstacles=0;royalGround=royal;
            if(staticMap)foreach(var camp in CampSite.Layout)Add(camp.center,camp.radius+padding);
            foreach(var pos in Fires)Add(pos,2+padding);
            if(royal){
                foreach(var pos in Fires)Add(pos+Vector2.up*40,2+padding);
                Add(new Vector2(0,95.56f),1.23f+padding);
                // The red colonnade leaves a 32 m avenue through to the last court.
                for(int side=-1;side<=1;side+=2)Add(new Vector2(side*21.55f,56.84f),5.15f+padding);
            }
            if(carts!=null)for(int i=0;i<carts.Length;i++)
                if((cartMask&(1<<i))!=0)Add(carts[i],1.44f+padding);
            dirty=true;
        }
        void Add(Vector2 p,float r){centers[obstacles]=p;radius[obstacles++]=r;}

        public bool Walkable(Vector2 p){
            if(p.x<Left||p.x>Right||p.y<Near||p.y>Far)return false;
            for(int j=0;j<obstacles;j++)
                if((p-centers[j]).sqrMagnitude<radius[j]*radius[j])return false;
            return true;
        }

        // Keep even a knockback or a moving wagon from pushing a body into scenery.
        public Vector2 Project(Vector2 p)
        {
            p.x=Clamp(p.x,Left,Right);p.y=Clamp(p.y,Near,Far);
            for(int i=0;i<obstacles;i++){
                var v=p-centers[i];
                float r=radius[i]+.035f;
                if(v.sqrMagnitude>=r*r)continue;
                if(v.sqrMagnitude<.00001f)v=Vector2.right;
                p=centers[i]+v.normalized*r;
                if(p.y<Near||p.y>Far||p.x<Left||p.x>Right){
                    p.y=Clamp(p.y,Near,Far);
                    float dz=p.y-centers[i].y;
                    float x=Sqrt(Max(0,r*r-dz*dz));
                    float side=Sign(v.x);
                    if(Abs(centers[i].x+side*x)>Right)side=-side;
                    p.x=centers[i].x+x*side;
                }
            }
            return p;
        }

        static readonly float[] PortalZ={10.81f,19.09f};
        public bool Clear(Vector2 a,Vector2 b){
            var ab=b-a;
            if(Min(a.y,b.y)<19.1f && Max(a.y,b.y)>10.8f){
                // Segments crossing a wall need both ends of the tunnel inside the doorway.
                if(Abs(ab.y)<.001f)return Max(Abs(a.x),Abs(b.x))<3.65f;
                foreach(float threshold in PortalZ)
                    if(Abs(a.x+ab.x*Clamp01((threshold-a.y)/ab.y))>3.65f)return false;
            }
            float inv=1/Max(.000001f,ab.sqrMagnitude);
            for(int i=0;i<obstacles;i++){
                var ac=centers[i]-a;
                float t=Clamp01(Vector2.Dot(ac,ab)*inv);
                if((ac-ab*t).sqrMagnitude<radius[i]*radius[i])return false;
            }
            return true;
        }

        void BuildNodes(){
            vertices=2;
            for(int i=0;i<obstacles;i++){
                float r=(radius[i]+.12f)/Cos(PI/Sides);
                for(int j=0;j<Sides;j++){
                    float a=j*(PI*2/Sides);
                    var p=centers[i]+new Vector2(Cos(a),Sin(a))*r;
                    if(Walkable(p))nodes[vertices++]=p;
                }
            }
            if(staticMap)for(int i=2;i<vertices;i++)for(int j=2;j<i;j++){
                float d=Clear(nodes[i],nodes[j])?(nodes[i]-nodes[j]).magnitude:float.PositiveInfinity;
                links[i*MaxNodes+j]=links[j*MaxNodes+i]=d;
            }
            dirty=false;
        }

        // A* over visible corners. Keep only the first waypoint, as both the
        // opponent and the obstacles may move before the next decision.
        public Vector2 Next(Vector2 start,Vector2 end){
            end=Project(end);
            if(Clear(start,end))return end;
            if(dirty)BuildNodes();
            nodes[0]=start;nodes[1]=end;
            for(int i=0;i<vertices;i++){cost[i]=float.PositiveInfinity;closed[i]=false;}
            cost[0]=0;
            while(true){
                int current=-1;float best=float.PositiveInfinity;
                for(int j=0;j<vertices;j++){
                    if(closed[j]||cost[j]>=best)continue;
                    float score=cost[j]+(nodes[j]-end).magnitude;
                    if(score<best){best=score;current=j;}
                }
                if(current<0)return start;
                if(current==1)return nodes[first[1]];
                closed[current]=true;
                var from=nodes[current];
                for(int j=1;j<vertices;j++){
                    if(closed[j]||cost[j]<=cost[current])continue;
                    bool known=staticMap&&current>=2&&j>=2;
                    float d=cost[current]+(known?links[current*MaxNodes+j]:(nodes[j]-from).magnitude);
                    if(d>=cost[j]||!known&&!Clear(from,nodes[j]))continue;
                    first[j]=current==0?j:first[current];
                    cost[j]=d;
                }
            }
        }
    }
}
