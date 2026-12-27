#if UNITY_EDITOR
using UnityEngine;
using Settings = Fenghuo.Game.Core.BattleSettings;

namespace Fenghuo.Game.Presentation
{
    // Pure geometry checks. No action event, network, time step or live battle.
    public static class CombatFeedbackChecks
    {
        public static void Verify(){
            var previous=Settings.Current;
            var config=ScriptableObject.CreateInstance<Settings>();
            config.hoofDust=config.skillFlame=config.armourChips=config.clashSparks=1;
            try{
                Settings.Current=config;
                CombatFeedback.CheckGeometry(config);
            }finally{
                Settings.Current=previous;
                Object.DestroyImmediate(config);
            }
        }
    }
    internal sealed partial class CombatFeedback
    {
        internal static void CheckGeometry(Settings config){
            void Require(bool condition,string error){
                if(!condition)throw new System.InvalidOperationException(error);
            }
            var fx=new CombatFeedback(null,null);
            bool Has(Part kind){
                for(int i=0;i<fx.count;i++)if(fx.pieces[i].kind==kind)return true;
                return false;
            }
            var forward=Vector3.forward;
            var core=new Vector3(.2f,1.68f,4.52f);
            void Hit(bool block,bool fire=false)=>fx.Contact(core,Vector3.right,forward,.62f,block,0,fire);
            Hit(true);
            Require(Has(Part.Spark)&&!Has(Part.Flake)&&!Has(Part.Coal),"Parry particles");
            fx.Clear();
            Hit(false);
            Require(Has(Part.Flake)&&!Has(Part.Coal)&&!Has(Part.Earth),"Hit particles");
            fx.Clear();
            Hit(false,true);
            Require(Has(Part.Coal)&&fx.brands==1,"Ignition geometry");
            fx.Clear();
            void Land(float x,float z,float y=.625f){
                var p=new Vector3(x,y,z);
                fx.Hoof(p,forward,1,1);
                fx.Dislodge(p,forward,1);
            }
            Land(0,-53);Land(-8,-31);Land(1,11.5f);Land(0,15);Land(0,19);Land(0,32);
            Land(15,34);Land(-15,34);Land(18,36);Land(0,95.55f);Land(16,7,7.87f);
            Require(fx.ActiveCount==0,"Solid, elevated or timber surface emitted trail");
            foreach(float station in new[]{-24f,4f,27f,51f,89f}){
                fx.Clear();Land(2,station);
                Require(Has(Part.Earth)&&fx.plumes>0,"Missing dirt at "+station);
            }
            for(int q=3;q>=1;q--){
                fx.Quality=q;
                Require(fx.ActiveCount<=q*(352+56+16),"Quality switch retained excess geometry");
                for(int i=0;i<1100;i++){Hit(false,true);Land(-1.25f,5);}
                Require(fx.count==352*q&&fx.plumes==56*q&&fx.brands==16*q,"Pool limit");
            }
            fx.Clear();
            config.hoofDust=config.skillFlame=config.armourChips=config.clashSparks=0;
            Hit(false,true);Hit(true);Land(1.2f,5);
            Require(fx.ActiveCount==0,"Zero-strength effects emitted");
            Debug.Log("[Effects] block, damage, flame, 11 hard/elevated contacts, 5 earth contacts, 3 pool caps and off switch passed");
        }
    }
}
#endif
