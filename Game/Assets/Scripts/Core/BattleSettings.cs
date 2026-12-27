using UnityEngine;

namespace Fenghuo.Game.Core
{
    [CreateAssetMenu(menuName="四境烽火/战场参数")]
    public sealed class BattleSettings : ScriptableObject
    {
        public static BattleSettings Current { get; internal set; }

        [InspectorName("鼠标环视灵敏度"),Range(.35f,3f)]public float orbitSpeed=1;
        [InspectorName("鼠标滚轮速度"),Range(.25f,2f)]public float wheelSpeed=1;
        [Header("手机直播  ·  3:4")]
        [InspectorName("窗口宽度（构建后生效）"),Range(540,1620)] public int windowWidth=1080;
        [InspectorName("目标帧率"),Range(30,120)] public int fps=60;
        [InspectorName("镜头视野"),Range(32,78)] public float fov=54;
        [InspectorName("手机默认战场放大倍数"),Range(.9f,1.45f)] public float broadcastZoom=1.18f;
        [InspectorName("青岚渡机位偏移")] public Vector3 ferryView=new(8.65f,15.7f,-19.8f);
        [InspectorName("王旗台机位偏移")] public Vector3 royalView=new(4,17,-18);
        [InspectorName("云津关机位偏移")] public Vector3 bridgeView=new(2.5f,14,-21);
        [InspectorName("三印台过门机位偏移")] public Vector3 courtView=new(2,21,-13);
        [InspectorName("营帐与据点同框机位偏移")] public Vector3 campView=new(2.15f,15.4f,-21.65f);
        [InspectorName("三营自动机位前瞻（米）"),Range(0,6)] public float campLead=4.26f;
        [InspectorName("主将特写偏移")] public Vector3 heroView=new(9.5f,7,9.7f);
        [InspectorName("骑兵跟拍偏移")] public Vector3 chargeView=new(3.67f,8.13f,-13.31f);
        [InspectorName("礼物镜头强度"),Range(0,1)] public float zoom=.78f;
        [InspectorName("震屏强度"),Range(0,2)] public float shake=.68f;
        [InspectorName("镜头摆幅"),Range(0,3)] public float sway=.62f;

        [Header("军团与增援")]
        [InspectorName("演武基础人数（正式局不使用）"),Range(0,600)] public int baseSoldiers=120;
        [InspectorName("人数上限"),Range(80,1000)] public int maxSoldiers=480;
        [InspectorName("正式局每位参战观众出兵"),Range(1,8)] public int perViewer=4;
        [Tooltip("双联盟、三打一正式对局，每个普通兵位每个场景可从营地自动补位的次数。0 为只接受新加入和主动整军，云津关关外守军始终不自动补位。启用时，三营已有观众的守方各从王旗台补员名额中预留至多一队，扣除存活与已排队兵员。")]
        [InspectorName("攻城每景每兵位自动补员次数"),Range(0,4)] public int replacementsPerField=1;
        [InspectorName("在场步兵援军上限"),Range(6,48)] public int reinforcementLimit=24;
        [InspectorName("援军标记秒数"),Range(2,10)] public float reinforcementMarkTime=5;
        [InspectorName("各国常规补位出营间隔（秒）"),Range(.5f,4f)] public float replacementInterval=2.15f;
        [InspectorName("全军身高基准"),Range(.65f,1.15f)] public float soldierScale=.89f;
        [Header("连续进军与关防")]
        [InspectorName("行军速度（米／秒）"),Range(2,5.4f)] public float marchSpeed=3.62f;
        [InspectorName("城防器械启用")] public bool rampartDefense=true;
        [InspectorName("城防投放间隔（秒）"),Range(2.3f,9)] public float wallInterval=3.45f;
        [InspectorName("城防落点预警（秒）"),Range(.72f,2.2f)] public float wallWarning=1.12f;
        [InspectorName("城防伤害倍率"),Range(.2f,1.55f)] public float wallPower=1;
        [InspectorName("移动速度"),Range(.6f,7)] public float speed=3.95f;
        [InspectorName("避让力度"),Range(1,15)] public float separation=8.2f;
        [InspectorName("障碍安全间距"),Range(.35f,.76f)] public float obstaclePadding=.56f;
        [InspectorName("绕路重算间隔（秒）"),Range(.1f,.8f)] public float routeInterval=.32f;
        [InspectorName("刀盾攻击距离"),Range(.5f,2)] public float bladeRange=.95f;
        [InspectorName("长枪攻击距离"),Range(.6f,3)] public float pikeRange=1.47f;
        [Header("弓兵列阵与齐射")]
        [InspectorName("弓阵后撤基准（米）"),Range(6,13)] public float bowRange=9.4f;
        [InspectorName("射程向前延伸（米）"),Range(3,11)] public float bowReachExtra=7.65f;
        [InspectorName("弓手横排间距（米）"),Range(1.15f,2.6f)] public float bowFileSpacing=1.59f;
        [InspectorName("两轮齐射间隔（秒）"),Range(1.45f,3.8f)] public float bowVolleyInterval=1.81f;
        [InspectorName("单支箭命中伤害"),Range(.55f,3)] public float bowDamage=2.06f;
        [InspectorName("弓手遭刀枪近击伤害倍率"),Range(1,4)] public float bowMeleeExposure=2.64f;
        [InspectorName("弓手停射避敌距离"),Range(3,6)] public float bowSafety=4.3f;
        [InspectorName("弓手连续急退时间（秒）"),Range(.4f,3.2f)] public float bowDodgeSeconds=1.55f;
        [InspectorName("刀兵追弓速度"),Range(2.5f,5f)] public float pursuitSpeed=3.52f;
        [InspectorName("步兵出营间隔（秒）"),Range(.18f,.75f)] public float marchInterval=.38f;
        [Header("交锋表现  ·  不改变伤害、硬直和命中")]
        [InspectorName("兵器交击金星"),Range(0,1.6f)]public float clashSparks=1;
        [InspectorName("甲片碎屑"),Range(0,1.6f)]public float armourChips=1;
        [InspectorName("受击后仰与错步"),Range(0,1.4f)]public float flinchWeight=1;
        [InspectorName("马蹄扬尘"),Range(0,1.6f)]public float hoofDust=1;
        [InspectorName("赤焰技能辉光"),Range(0,1.6f)]public float skillFlame=1;
        [InspectorName("主将绝技辉光"),Range(0,1.6f)]public float artIntensity=1;

        [Header("拼杀与受击")]
        [Tooltip("按本国士气线性计算。0.10 表示满士气伤害 +10%，只作用于命中兵将的伤害。")]
        [InspectorName("满士气攻击加成上限"),Range(0,.25f)]public float moraleAttack=.10f;
        [InspectorName("士气满值时收招后恢复加速"),Range(0,.35f)]public float moraleRecovery=.18f;
        [InspectorName("士兵耐力倍率"),Range(.8f,2.2f)]public float endurance=1;
        [InspectorName("刀枪出手周期（秒）"),Range(.7f,1.8f)]public float swingSeconds=1.13f;
        [InspectorName("要害有效半径（米）"),Range(0,.115f),Tooltip("零关闭一击倒地。仅普通步兵未能格挡的高位兵刃接触。")]
        public float weakPointRadius=.067f;
        [InspectorName("举盾概率"),Range(0,.9f)]public float guardChance=.46f;
        [InspectorName("拉弓蓄力（秒）"),Range(.48f,1.8f)]public float drawSeconds=.88f;
        [InspectorName("箭速（米/秒）"),Range(8,24)]public float arrowSpeed=12.5f;
        [InspectorName("补兵间隔（秒）"),Range(1,5)]public float downTime=2.74f;
        [InspectorName("骑将生命值"),Range(6,60)]public float commanderHP=16;
        [Tooltip("攻军抵达王旗台时，每个守国派一名同等强度的殿前主将，血量随整局时长变化。")]
        [InspectorName("殿前主将血量"),Range(12,80)]public float palaceGeneralHP=32;
        [InspectorName("殿前将领耐受"),Range(0,35)]public float palaceResolve=9;
        [InspectorName("殿门出将间隔（秒）"),Range(.28f,2.4f)]public float palaceInterval=.63f;
        [InspectorName("骑将耐受值"),Range(0,35)]public float commanderGuard=6;
        [Tooltip("满耐受时本体承伤降低的比例。命中时生命、耐受同时下降，耐受用尽后承受全部伤害。")]
        [InspectorName("骑将满耐受减伤"),Range(0,.75f)]public float guardReduction=.5f;
        [Header("人马分判 · 离鞍与步战")]
        [InspectorName("主将坐骑生命"),Range(3,40)]public float marshalHorseHP=4.8f;
        [InspectorName("普通战马生命"),Range(2,25)]public float escortHorseHP=3.2f;
        [InspectorName("摔落伤害 / 人物生命上限"),Range(.05f,.55f)]public float fallDamageFraction=.18f;
        [InspectorName("近敌未命中后下马（秒）"),Range(2,15)]public float dismountAfter=5.4f;
        [InspectorName("落马后起身用时（秒）"),Range(.7f,3)]public float getUpTime=1.38f;
        [InspectorName("离鞍步战速度"),Range(1.6f,5.4f)]public float marshalFootSpeed=3.45f;
        [InspectorName("主将血条大小"),Range(.7f,1.45f)]public float barScale=1;
        [InspectorName("骑兵接战（秒）"),Range(3,14)]public float mountedMelee=6.8f;
        [Header("宽桥与内城  ·  交锋间距")]
        [InspectorName("近战组间距"),Range(1.3f,3.2f)]public float duelSpacing=2.68f;
        [InspectorName("遗落装备避让力度"),Range(0f,2f)]public float fallenAvoidance=1f;
        [InspectorName("骑兵重新选敌间隔"),Range(.18f,1.2f)]public float mountedRetarget=.48f;
        [InspectorName("战马间隔"),Range(1.15f,3f)]public float horseGap=1.46f;
        [InspectorName("骑兵冲锋限速"),Range(4,12)]public float chargeSpeed=7.8f;
        [Tooltip("相对全军身高，骑乘与步战共用。默认按三种步兵与骑将的眼高、肩高校准；军衔不改变体型。")]
        [InspectorName("骑兵及将领体型微调"),Range(.96f,1.04f)] public float riderTrim=1;
        // Measured shoulder heights at scale 1: infantry 1.314/1.365/1.310 m, officer 1.400 m.
        public float RiderStature=>soldierScale*(.87f/.89f)*Mathf.Clamp(riderTrim,.96f,1.04f);
        [Tooltip("调节马背、头颈与骑手随步起伏的幅度。步频和四蹄行进速度保持原值。")]
        [InspectorName("战马步态起伏"),Range(.5f,1.35f)] public float horseHeave=1;
        [InspectorName("骑兵横向间距"),Range(.92f,2)] public float wedge=1.32f;
        [InspectorName("铁骑冲锋时长"),Range(2.8f,7)] public float chargeTime=4.55f;
        [InspectorName("主将演出时长"),Range(3.4f,9)] public float marshalTime=5.45f;
        [InspectorName("箭雨数量倍率"),Range(.3f,2)] public float arrows=1;
        [InspectorName("礼物播报大小"),Range(.72f,1.13f)] public float titleScale=1;
        [InspectorName("礼物播报高度"),Range(145,310)] public float titleY=191;
        [InspectorName("礼物高光强度"),Range(0,1.6f)] public float shine=1;
        [InspectorName("演武速度"),Range(.5f,3)] public float demoSpeed=1;

        [Header("礼物主将  ·  动态披风")]
        [InspectorName("启用主将布料")]public bool marshalCloth=true;
        [InspectorName("风力"),Range(0,2)]public float cloakWind=.18f;
        [InspectorName("每步约束迭代"),Range(2,10)]public int cloakIterations=5;

        [Header("模型与材质  ·  替换后重新 Play")]
        [InspectorName("外部 FBX 角色与战马库")]public ExternalModelCatalog externalModels;
        [InspectorName("撞城木锤")]public Mesh ramMesh;
        [InspectorName("撞击周期（秒）"),Range(2,5)]public float ramPeriod=2.66f;
        [HideInInspector]public Mesh convoy;
        [Tooltip("骑将和骑兵共用，原点在右手握点，枪尖沿本地 +Z。请同时指定枪和材质。")]
        [InspectorName("骑兵马枪")]public Mesh marshalLance;
        [InspectorName("马枪材质")]public Material marshalLanceMaterial;
        [InspectorName("军旗")]public Mesh pennon;
        [InspectorName("军旗、披风与器械材质")]public Material armor;
        [InspectorName("齐国")]public Color qi=new(.021f,.54f,.47f);
        [InspectorName("楚国")]public Color chu=new(.81f,.095f,.061f);
        [InspectorName("燕国")]public Color yan=new(.087f,.311f,.68f);
        [InspectorName("赵国")]public Color zhao=new(.92f,.488f,.023f);
        public Color Team(int id)=>id switch{0=>qi,1=>chu,2=>yan,_=>zhao};

        [Header("音效  ·  音量实时生效，换音源后重新 Play")]
        [InspectorName("战场环境音量"),Range(0,1)] public float bed=.108f;
        [InspectorName("动作总音量"),Range(0,1)] public float volume=.58f;
        [InspectorName("主将登场与阵亡"),Range(0,1.4f)]public float heroSound=1;
        [InspectorName("近战与步兵触地"),Range(0,1.4f)]public float skirmishSound=1;
        internal float ActionLevel(string key)=>key switch{
            "CourtArmy" or "RedMarshal" or "WhiteMarshal"=>heroSound,
            "MarshalDown"=>heroSound*.76f,
            "Body" or "Foot" or "Impact" or "Clash" or "Clash2" or "ArrowLoose"=>skirmishSound,
            "DragonThrust" or "Crescent" or "ReturnLance"=>1.26f,
            _=>1
        };
        [InspectorName("候战 · 风过渡口")]public AudioClip campAmbience;
        [InspectorName("青岚渡 · 行军")]public AudioClip riverMusic;
        [InspectorName("云津关与军营 · 攻坚")]public AudioClip siegeMusic;
        [InspectorName("王旗台 · 决战")]public AudioClip palaceMusic;
        [InspectorName("赤马主将出战")]public AudioClip redRide;
        [InspectorName("白马主将出战")]public AudioClip whiteRide;
        [InspectorName("守将出殿")]public AudioClip courtArmy;
        [InspectorName("主将阵亡")]public AudioClip marshalDown;
        [InspectorName("守城或夺印得胜")]public AudioClip standFast;
        [InspectorName("格挡最短音效间隔（秒）"),Range(2,10)]public float clashGap=3.9f;
        [InspectorName("木锤击门")]public AudioClip ram;
        [InspectorName("王旗易主与三军齐呼")] public AudioClip seize;
        [InspectorName("战场底声")]public AudioClip battle;
        [InspectorName("马蹄")]public AudioClip gallop;
        [InspectorName("嘶鸣")]public AudioClip whinny;
        [InspectorName("军旗")]public AudioClip banner;
        [InspectorName("兵器")]public AudioClip clash;
        [InspectorName("箭雨")]public AudioClip volley;
        [InspectorName("主将战鼓")]public AudioClip marshal;
        [InspectorName("护盾")]public AudioClip ward;
        [InspectorName("破城")]public AudioClip breach;
        public int Width=>Mathf.RoundToInt(windowWidth/3f)*3;
        public int Height=>Width/3*4;
    }
}
