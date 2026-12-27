#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Fenghuo.Game.Battle;
using Fenghuo.Game.Core;
using Fenghuo.Game.Network;
using Fenghuo.Game.Presentation;
using UnityEngine;

// Edit-mode only. Inactive, detached components. No Play, bootstrap, viewers or transport.
public static class GateIdentityChecks
{
    const BindingFlags Fields=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    static object Get(object o,string k)=>o.GetType().GetField(k,Fields).GetValue(o);
    static int Num(object o,string k)=>(int)Get(o,k);
    static void Put(object o,string k,object value)=>o.GetType().GetField(k,Fields).SetValue(o,value);
    static object Call(object o,string k,params object[] p)=>o.GetType().GetMethod(k,Fields).Invoke(o,p);
    delegate void Release<T>(LegionFormationSystem army,int index,ref T fighter);
    // Spawn(i,true) and the ref parameter must alias the very same cell. Reflection
    // with a boxed copy would lose the stamina assigned by the real spawn routine.
    static void ReleaseAt<T>(LegionFormationSystem army,int index){
        var release=(Release<T>)Delegate.CreateDelegate(typeof(Release<T>),
            typeof(LegionFormationSystem).GetMethod("ReleaseBreach",Fields));
        var roster=(T[])Get(army,"troops");
        release(army,index,ref roster[index]);
    }

    public static void Verify(){
        if(Application.isPlaying)throw new InvalidOperationException("Edit mode only");
        int assertions=0;
        var bad=new List<string>();
        void Test(bool ok,string name){
            assertions++;
            if(!ok&&!bad.Contains(name))bad.Add(name);
        }
        var game=new GameObject("Detached gate crew checks");
        game.SetActive(false);
        var cfg=ScriptableObject.CreateInstance<BattleSettings>();
        var before=BattleSettings.Current;
        var settings=typeof(BattleSettings).GetProperty("Current",BindingFlags.Static|BindingFlags.Public);
        var wood=new Material(Shader.Find("Unlit/Color")??Shader.Find("Sprites/Default"));
        try{
            settings.SetValue(null,cfg);
            cfg.rampartDefense=false;
            var show=game.AddComponent<SiegeDirector>();
            var legion=game.AddComponent<LegionFormationSystem>();
            Put(show,"legion",legion);
            Put(show,"timber",wood);
            Put(show,"block",Resources.GetBuiltinResource<Mesh>("Cube.fbx"));
            Put(show,"clock",1f);
            Put(show,"<Area>k__BackingField",2);
            var doors=(Material[])Get(show,"doorMat");
            doors[0]=doors[1]=wood;
            Put(legion,"show",show);
            Put(legion,"stage",2);
            Put(legion,"regularCount",32);
            var people=(int[])Get(legion,"enlisted");
            var file=(int[])Get(legion,"doorFile");
            var defending=(bool[])Get(legion,"defending");
            var fighters=(Array)Get(legion,"troops");
            var mounted=(IList)Get(show,"cavalry");
            var gate=new UnityStrongholdState{id="yunjinguan",maxHp=100,currentHp=78,stageOrder=2,status="Active"};
            var s=new UnityBattleSnapshot{battleId="empty",phase="Fighting",mode="OneSiegeThree",fieldReady=true,
              nations=new UnityNationState[4],strongholds=new[]{gate}};
            var ids=new[]{"Qi","Chu","Yan","Zhao"};
            for(int i=0;i<4;i++)s.nations[i]=new UnityNationState{id=ids[i],side=i==0?"Attacker":"Defender",name=ids[i]};
            Put(show,"state",s);
            int Guard()=>Num(show,"guard");
            int Ram()=>Num(show,"invader");
            void Track(){
                Put(show,"paused",s.phase=="Paused");
                Call(show,"TrackGate",s);
                for(int i=0;i<4;i++){
                    defending[i]=s.nations[i].side=="Defender";
                    people[i]=s.nations[i].activePlayers;
                    file[i]=defending[i]?Math.Min(8,people[i]*4):0;
                }
            }
            void Frame(float dt=0)=>Call(show,"Gate",dt);
            void Foot(int slot,int faction,float z,string reject=null){
                var f=Activator.CreateInstance(fighters.GetType().GetElementType());
                Put(f,"nation",faction);
                Put(f,"pos",new Vector2(3,z));
                Put(f,"stamina",reject=="exhausted"?0f:4f);
                if(reject=="recover")Put(f,reject,1f);
                else if(reject!=null&&reject!="exhausted")Put(f,reject,true);
                fighters.SetValue(f,slot);
            }
            object Ride(int n,float z){
                var rider=Activator.CreateInstance(mounted.GetType().GetGenericArguments()[0],true);
                Put(rider,"faction",n);
                Put(rider,"hp",6f);
                Put(rider,"pos",new Vector2(3,z));
                mounted.Add(rider);
                return rider;
            }
            Track();
            Test(Guard()==-1,"no viewer, no guard");
            s.nations[3].activePlayers=2;
            Track();
            Test(Guard()==3,"first Zhao joins after deployment");
            s.nations[1].activePlayers=1;
            Track();
            Test(Guard()==3,"early-index ally cannot replace bracers");
            s.nations[2].activePlayers=2;
            s.nations[3].shortName="白虎";
            s.phase="Paused";
            Track();
            Test(Guard()==3,"pause, theme swap and second ally preserve bracers");
            s.phase="Fighting";Track();
            Test(Guard()==3,"resume preserves bracers");
            s.nations[3].activePlayers=0;Track();
            Test(Guard()==1,"inactive guard gives way");
            file[1]=0;
            Track();
            Test(Guard()==2,"empty roster gives way to staffed country");
            s.nations[3].activePlayers=2;
            s.battleId="breach";
            s.nations[1].activePlayers=s.nations[2].activePlayers=0;
            gate.awaitingClearance=true;
            Track();
            Test(Guard()==-1&&Ram()==-1&&show.Clearing,"new battle and clearance drop both roles");
            gate.awaitingClearance=false;
            Track();
            Test(Guard()==3,"Zhao retakes new detail");
            s.nations[1].activePlayers=1;Track();
            Frame();
            Test(Ram()==-1&&show.RamWaiting&&Num(show,"braceFrame")==Time.frameCount,"guard remains on bar with no live ram crew");
            gate.status="Breached";gate.currentHp=0;Track();
            s.nations[2].activePlayers=1;
            Track();
            Test(Guard()==3&&show.Breaching,"breach edge preserves previous detail");
            Put(legion,"stage",3);
            for(int i=0;i<8;i++){
                int j=i*4+3;
                Foot(j,3,10);
                object[] arg={j,fighters.GetValue(j)};
                bool accepted=(bool)Call(legion,"StartBreach",arg);
                Test(accepted,"original guard accepted into court");
                if(accepted){
                    fighters.SetValue(arg[1],j);
                    Test((bool)Call(legion,"GuardStillBracing",i),"original queued bracing slot");
                    Put(show,"clock",3f);
                    typeof(GateIdentityChecks).GetMethod("ReleaseAt",BindingFlags.Static|BindingFlags.NonPublic)
                        .MakeGenericMethod(fighters.GetType().GetElementType()).Invoke(null,new object[]{legion,j});
                    var f=fighters.GetValue(j);
                    Test(Num(f,"nation")==3&&!(bool)Get(f,"queued")&&(float)Get(f,"stamina")>0&&
                         ((Vector2)Get(f,"pos")).y>14&&!(bool)Call(legion,"GuardStillBracing",i),"released court guard retains nation and is alive");
                }
            }
            Foot(1,1,9);
            Test(!(bool)Call(legion,"StartBreach",1,fighters.GetValue(1)),"late ally cannot take a released slot");
            Put(legion,"stage",2);
            gate.status="Active";gate.currentHp=62;
            s.battleId="attack";s.mode="ThreeSiegeOne";
            for(int i=0;i<4;i++){
                s.nations[i].activePlayers=1;
                s.nations[i].side=i==3?"Defender":"Attacker";
            }
            Track();
            Put(legion,"count",2);
            Foot(0,0,-19);Foot(1,2,-16);Frame(.01f);
            Test(Ram()==2,"eligible at apron edge");
            Foot(0,0,1);Frame(.01f);
            Test(Ram()==2,"ally ahead cannot replace crew");
            s.phase="Paused";Track();float age=show.AssaultTime;Frame();
            Test(Ram()==2&&show.AssaultTime==age,"paused retains ram age and identity");
            s.phase="Fighting";Track();Frame(.01f);
            Test(Ram()==2&&show.AssaultTime>age,"resume without restart");
            var selector=typeof(LegionFormationSystem).GetMethod("GateLeader",Fields);
            Test((int)selector.Invoke(legion,selector.GetParameters().Length==0?null:new object[]{Type.Missing})==0,
                 "non-preferred query still picks front rank");
            Foot(1,2,-16.001f);Frame();
            Test(Ram()==0,"withdrawn crew yields to live ally");
            foreach(string reject in new[]{"absent","recover","exhausted","onWall","queued","sortie","behindDoor"}){
                Foot(0,0,1,reject);Foot(1,2,-10);Put(show,"invader",0);Frame();
                Test(Ram()==2,"exclude foot "+reject);
            }
            Foot(0,0,-17);Foot(1,2,-17);Frame();
            Test(Ram()==-1&&show.RamWaiting&&show.AssaultTime==0&&Num(show,"braceFrame")==Time.frameCount,"all attackers gone");
            var rider=Ride(1,-8);
            Frame();
            Test(Ram()==1,"rider-only return");
            Foot(0,0,1);Frame();
            Test(Ram()==1,"eligible mounted crew retained");
            foreach(string reject in new[]{"retired","preview","inside","sally","parked"}){
                Put(rider,reject,true);Put(show,"invader",1);Frame();
                Test(Ram()==0,"exclude rider "+reject);
                Put(rider,reject,false);
            }
            // A pending rider is neither a gate crew nor an occupant. Test
            // delay on its own even if a future entry route sets sally later.
            var entrance=Activator.CreateInstance(rider.GetType().GetField("entry",Fields).FieldType,true);
            Put(entrance,"delay",1f);Put(rider,"entry",entrance);
            Put(show,"invader",1);Frame();Test(Ram()==0,"pending rider cannot operate ram");
            var inspected=new int[3];
            legion.ReadFieldPresence("Chu",inspected);
            Test(inspected[0]==0,"pending rider does not contest");
            Put(entrance,"delay",0f);
            legion.ReadFieldPresence("Chu",inspected);
            Test(inspected[0]==1,"arrived rider can contest");
            Put(rider,"entry",null);
            var seat=Get(rider,"seat").GetType();
            Put(rider,"seat",Enum.Parse(seat,"StepOff"));Put(show,"invader",1);Frame();
            Test(Ram()==0,"exclude rider changing seat");
            Put(rider,"seat",Enum.Parse(seat,"Infantry"));Put(show,"invader",1);Frame();
            Test(Ram()==1,"active dismounted commander eligible");
            Put(rider,"hp",0f);Frame();
            Test(Ram()==0,"defeated rider gives way to foot ally");
            mounted.Clear();
            people[0]=0;Frame();
            Test(Ram()==-1,"withdrawn nation cannot continue");
            Foot(0,3,2);Frame();
            Test(Ram()==-1,"defender cannot carry ram");
            s.battleId="exercise";s.exercise=true;
            foreach(var n in s.nations)n.activePlayers=0;
            Put(legion,"drill",true);
            Track();
            Test(Guard()==3&&Ram()==-1&&show.RamWaiting,"no exercise ram without a real attacker");
            Foot(1,2,-15);Frame(.02f);
            Test(Ram()==2&&!show.RamWaiting,"physical ally takes the exercise ram");
            Foot(1,2,-15,"exhausted");Frame(.02f);
            Test(Ram()==-1&&show.RamWaiting,"lost exercise crew stops the ram");
            Put(legion,"drill",false);
            s.battleId="reset";s.exercise=false;s.mode="DuelSiege";
            foreach(var n in s.nations)n.side="Neutral";
            s.nations[1].side="Defender";s.nations[2].side="Attacker";
            Track(); Frame();
            Test(Guard()==-1&&Ram()==-1,"empty custom duel reset");
            s.nations[1].activePlayers=s.nations[2].activePlayers=1;
            Track();
            Foot(0,2,-9);Frame();
            Test(Guard()==1&&Ram()==2,"custom duel nations");
            s.battleId="alliance";s.mode="DualAlliance";
            s.nations[0].side="Defender";s.nations[3].side="Attacker";
            Track();
            s.nations[0].activePlayers=s.nations[3].activePlayers=2;
            Track();Foot(1,3,-10);Frame();
            Test(Guard()==1&&Ram()==2,"two defending and attacking nations");
            for(int a=0;a<4;a++)for(int g=0;g<4;g++)if(a!=g){
                s.mode="OneSiegeThree";s.battleId="matrix"+a+g;
                for(int n=0;n<4;n++){
                    s.nations[n].side=n==a?"Attacker":"Defender";
                    s.nations[n].activePlayers=n==a||n==g?1:0;
                }
                Track();
                foreach(var n in s.nations)n.activePlayers=1;
                Track();
                Test(Guard()==g,"1v3 matrix "+a+"-"+g);
                s.mode="ThreeSiegeOne";s.battleId="matrix3"+a+g;
                for(int n=0;n<4;n++)s.nations[n].side=n==g?"Defender":"Attacker";
                Track();Foot(0,a,-14);Foot(1,g,1);Frame();
                int ally=(a+1)%4;if(ally==g)ally=(ally+1)%4;
                Foot(1,ally,0);Frame();
                Test(Ram()==a,"3v1 matrix "+a+"-"+g);
            }
            if(bad.Count!=0)throw new InvalidOperationException("[GateIdentity] FAIL "+string.Join(" | ",bad));
            Debug.Log("[GateIdentity] PASS checks="+assertions+" defendingPairs=12 attackingPairs=12 released=8");
        }finally{
            settings.SetValue(null,before);
            UnityEngine.Object.DestroyImmediate(game);
            UnityEngine.Object.DestroyImmediate(wood);
            UnityEngine.Object.DestroyImmediate(cfg);
        }
    }
}
#endif
