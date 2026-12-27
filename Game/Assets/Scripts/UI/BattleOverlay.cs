using System.Collections.Generic;
using UnityEngine;
using Fenghuo.Game.Battle;
using BroadcastViewport=Fenghuo.Game.Core.BroadcastViewport;
using Fenghuo.Game.Network;
using Fenghuo.Game.Presentation;
using Fenghuo.Game.SceneBuilder;

public class BattleOverlay : MonoBehaviour
{
    public SiegeDirector show;
    public UnityBattleSnapshot state;
    public BattleWebSocketClient client;
    public System.Action OpenDesk { get; set; }
    GUIStyle label;
    Font font;
    bool controls;
    LegionFormationSystem legion;
    Fenghuo.Game.CameraRig.PortraitCameraRig rig;
    static readonly Color ink=new(.044f,.038f,.065f,.92f), gold=new(1,.822f,.505f);
    static readonly string[] stages={"青岚渡","云津关","三印台","王旗台"};

    // Public summaries are authored by the server from successful commands.
    // Never use raw console input, a player name or a log message as a fallback.
    readonly Queue<long> seenCommands=new();
    readonly Queue<(string text,string battle,float received)> dispatches=new();
    string commandText,commandTail,commandBattle;
    float commandStart,commandDuration;
    static bool PublicDispatch(string summary)
    {
        if(string.IsNullOrWhiteSpace(summary)||summary.Length>24||
           summary.Contains("测试")||summary.Contains("模拟")||summary.Contains("演武")||
           summary.Contains("调试")||summary.Contains("昵称")||summary.Contains("账号")||
           summary.Contains("姓名")||summary.Contains("密码")||summary.Contains("房间"))return false;
        int digits=0;
        foreach(char c in summary){
            if(c>='0'&&c<='9'){if(++digits>6)return false;continue;}
            digits=0;
            if(c>='\u4e00'&&c<='\u9fff'||" ·、，。:：＋+－-−×%％/（）().".IndexOf(c)>=0)continue;
            return false;
        }
        return true;
    }
    public void EnqueueControlNotice(long sequence,string summary)
    {
        if(sequence<=0||seenCommands.Contains(sequence)||!PublicDispatch(summary))return;
        if(seenCommands.Count>=128)seenCommands.Dequeue();
        seenCommands.Enqueue(sequence);
        if(state?.exercise==true||state?.settled==true)return;
        if(dispatches.Count>=6)dispatches.Dequeue();
        dispatches.Enqueue((summary.Trim(),state?.battleId,Time.unscaledTime));
    }
    bool AdvanceDispatch()
    {
        if(Event.current.type!=EventType.Repaint||state==null)return false;
        if(state.exercise||state.settled||show.Showing){
            dispatches.Clear();commandText=null;
            return false;
        }
        float now=Time.unscaledTime;
        if(now-commandStart>=commandDuration||commandBattle!=state.battleId)commandText=null;
        if(controls)return false;
        while(commandText==null&&dispatches.Count!=0){
            var msg=dispatches.Dequeue();
            if(now-msg.received>15||msg.battle!=null&&msg.battle!=state.battleId)continue;
            commandText=msg.text;
            commandTail=null;
            if(commandText.Length>16){
                int split=commandText.Length/2;
                commandTail=commandText.Substring(split).TrimStart();
                commandText=commandText.Substring(0,split).TrimEnd();
            }
            commandBattle=state.battleId;
            commandStart=now;
            commandDuration=dispatches.Count>1?2.45f:3.5f;
        }
        return commandText!=null;
    }
    void Start()
    {
        rig=GetComponent<Fenghuo.Game.CameraRig.PortraitCameraRig>();
        legion=GetComponent<LegionFormationSystem>();
        font=Font.CreateDynamicFontFromOSFont(new[]{"PingFang SC","Microsoft YaHei","Arial Unicode MS"},32);
        if(System.Array.IndexOf(System.Environment.GetCommandLineArgs(),"-preview")>=0)Invoke(nameof(Capture),6);
    }
    void Update()
    {
        if(show && show.Capturing)return;
        if(Input.GetKeyDown(KeyCode.Tab))controls=!controls;
        if(Input.GetKeyDown(KeyCode.F9))OpenDesk?.Invoke();
    }
    void Capture(){
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(Application.temporaryCachePath,"Battle.png"));
        Debug.Log(Application.temporaryCachePath);
    }
    static void Panel(float x,float y,float w,float h,Color c)
    {
        GUI.color=c;GUI.DrawTexture(new Rect(x,y,w,h),Texture2D.whiteTexture);GUI.color=Color.white;
    }
    void Caption(float x,float y,float w,float h,string value,int size,Color c,bool bold=false)
    {
        label.fontStyle=FontStyle.Normal;
        label.fontSize=bold?size+1:size;label.normal.textColor=c;
        GUI.Label(new Rect(x,y,w,h),value,label);
    }
    void Button(float x,string value,System.Action click)
    {
        Panel(x,690,150,53,ink);
        Caption(x,690,150,53,value,21,gold);
        if(GUI.Button(new Rect(x,690,150,53),GUIContent.none,GUIStyle.none))click();
    }

    // Four columns share the objective strip's alignment. The next line of
    // messages starts at y=159 (193 for the seals); keep the combat view clear.
    const int BoardX=23, BoardWidth=500, BoardHeight=94, Column=123, FirstX=BoardX+4;
    static readonly Color slate=new(.075f,.071f,.062f), brass=new(.75f,.565f,.325f),
        muted=new(.76f,.735f,.676f), bright=new(1,.958f,.832f), neutral=new(.67f,.65f,.60f);
    struct ArmyLine
    {
        public string tint,viewers,soldiers,spirit,attack;
        public Color colour;
        public int joined,count,resolve,bonus;
        public static string Headcount(int value)
        {
            // Preserve five digits on a phone. Use the Chinese compact form
            // for larger countries; the shared total above stays exact.
            if(value<100000)return value.ToString();
            bool hundredMillion=value>=100000000;
            double units=value/(hundredMillion?100000000d:10000d);
            units=units<100?System.Math.Floor(units*10)/10:System.Math.Floor(units);
            return units.ToString("0.#",System.Globalization.CultureInfo.InvariantCulture)
                +(hundredMillion?"亿":"万");
        }
        public void Update(string primary,int enrolled,int alive,float morale,float attackPercent)
        {
            if(tint!=primary||colour.a==0){
                tint=primary;
                if(string.IsNullOrEmpty(primary)||!ColorUtility.TryParseHtmlString(primary,out colour))colour=brass;
            }
            if(viewers==null||joined!=enrolled){joined=enrolled;viewers=Headcount(enrolled);}
            if(soldiers==null||count!=alive){count=alive;soldiers=alive.ToString();}
            int value=Mathf.RoundToInt(Mathf.Clamp(morale,0,100));
            if(spirit==null||resolve!=value){resolve=value;spirit="士气 "+value;}
            int tenths=Mathf.RoundToInt(attackPercent*10);
            if(attack==null||bonus!=tenths){
                bonus=tenths;
                attack="攻+"+(bonus*.1f).ToString("0.#",System.Globalization.CultureInfo.InvariantCulture)+"%";
            }
        }
    }
    readonly ArmyLine[] army=new ArmyLine[4];
    readonly GUIContent caption=new();
    GUIStyle ledger;
    Texture2D sash;
    string strength;
    bool lastReview;
    int lastStrength=-1;
    long lastAudience=-1;

    // A single tintable strip, with a folded leading end for the country name.
    static Texture2D Weave(bool wide=false)
    {
        const int w=240,h=56;
        var map=new Texture2D(w,h,TextureFormat.RGBA32,false)
            {name="军报色带",hideFlags=HideFlags.HideAndDontSave,wrapMode=TextureWrapMode.Clamp};
        var pixels=new Color32[w*h];
        for(int y=0;y<h;y++)for(int x=0;x<w;x++){
            float u=x/(w-1f),v=y/(h-1f);
            float fold=x-((wide?79:62)+v*16);
            float a=fold<0?.79f:Mathf.Lerp(.61f,.18f,u);
            a+=.095f*(v-.5f)+((x+y)%5==0?.028f:0);
            if(fold>=0&&fold<3)a*=.58f;
            if(y==h-1)a+=.15f;
            pixels[x+w*y]=new Color(1,1,1,a);
        }
        map.SetPixels32(pixels);
        map.Apply(false,true);
        return map;
    }
    // Inlaid bronze corners and a fine woven lacquer ground. Cache each rail
    // once, keeping score updates independent from the decorative pass.
    Texture2D wideSash,scoreRail,orderRail,stageRail,vermilion,cheerRail;
    static Texture2D Rail(int width,int height,bool highlight=false)
    {
        int w=2*width,h=2*height;
        var strip=new Texture2D(w,h,TextureFormat.RGBA32,false){
            name=highlight?"朱漆军令":"乌金嵌边",hideFlags=HideFlags.HideAndDontSave,wrapMode=TextureWrapMode.Clamp};
        var px=new Color32[w*h];
        Color dark=highlight?new Color(.255f,.055f,.032f,.96f):new Color(.053f,.061f,.078f,.945f);
        Color high=highlight?new Color(.547f,.177f,.072f,.965f):new Color(.169f,.122f,.073f,.979f);
        Color bronze=new(.47f,.30f,.158f),edge=new(.994f,.848f,.544f);
        for(int y=0;y<h;y++){
            float v=(float)y/(h-1),dy=.5f*Mathf.Min(y,h-y-1);
            for(int x=0;x<w;x++){
                float dx=.5f*Mathf.Min(x,w-x-1),u=(float)x/(w-1);
                float shine=.23f+Mathf.Abs(Mathf.Cos(6.2832f*(u+.18f*v)))*.61f;
                float cut=dx+dy;
                var gilding=Color.Lerp(bronze,edge,shine);
                float c=highlight?.31f+.60f*v:.11f+.34f*v*v+.25f*Mathf.Exp(-dx*.048f);
                if(((x+y*2)%13==0||(x-y*2)%17==0)&&dy>1.5f)c+=.062f;
                Color shade=Color.Lerp(dark,high,c);
                if(cut<3)shade=Color.clear;
                else if(cut<=4.5f||dy<1||dx<.7f)shade=gilding;
                else if((dy==2.5f&&dx<19)||(dx==2.5f&&dy<10)||
                        (cut>=7.5f&&cut<=8.5f&&dy>2&&dx>2))shade=Color.Lerp(bronze,gilding,.45f);
                else if(dy<2)shade=Color.Lerp(shade,bronze,.29f);
                else if(dx<22&&Mathf.Abs(dx-15)+Mathf.Abs(dy-3)<1.9f)shade=edge;
                px[x+w*y]=shade;
            }
        }
        strip.SetPixels32(px);strip.Apply(false,true);
        return strip;
    }
    static void Plaque(ref Texture2D tex,int x,int y,int width,int height,bool accent=false)
    {
        if(Event.current.type!=EventType.Repaint)return;
        if(!tex)tex=Rail(width,height,accent);
        GUI.DrawTexture(new Rect(x,y,width,height),tex);
    }
    void OnDestroy(){
        foreach(var item in new[]{sash,wideSash,scoreRail,orderRail,stageRail,vermilion,cheerRail})
            if(item)Destroy(item);
    }

    void Readout(float x,float y,float width,float height,string text,int size,Color colour)
    {
        ledger??=new GUIStyle(label){padding=new RectOffset(),wordWrap=false,fontStyle=FontStyle.Normal};
        caption.text=text;
        ledger.fontSize=size;
        while(size>12&&ledger.CalcSize(caption).x>width-1)ledger.fontSize=--size;
        ledger.normal.textColor=colour;
        // Center the PingFang glyphs (whose baseline sits below the rect's centre).
        GUI.Label(new Rect(x,y-1.5f,width,height),caption,ledger);
    }
    void DrawDispatch(float x,float y,float width)
    {
        float age=Time.unscaledTime-commandStart;
        float reveal=Mathf.SmoothStep(0,1,age/.22f);
        float a=reveal*Mathf.SmoothStep(0,1,(commandDuration-age)/.34f);
        Color Tint(Color c){c.a*=a;return c;}
        x-=4*(1-reveal);
        var previous=GUI.color;
        Panel(x,y,width,38,Tint(slate));
        Panel(x,y,width,1,Tint(brass));
        Panel(x,y+37,width,1,Tint(brass));
        Panel(x+3,y+3,48,32,Tint(new Color(.46f,.115f,.062f)));
        Panel(x+52,y+6,1,26,Tint(brass));
        Readout(x+3,y,48,38,"军务",17,Tint(gold));
        if(commandTail==null)Readout(x+58,y,width-63,38,commandText,18,Tint(bright));
        else{
            Readout(x+58,y+1,width-63,18,commandText,15,Tint(bright));
            Readout(x+58,y+19,width-63,18,commandTail,15,Tint(bright));
        }
        Panel(x+1,y+36,(width-2)*Mathf.Clamp01(1-age/commandDuration),2,Tint(gold));
        GUI.color=previous;
    }

    // Only report occupants from a fresh, authoritative snapshot. Castle gates
    // have their own ram sequence and must never display occupation progress.
    UnityBattleSnapshot observed;
    float snapshotAt;
    bool FieldLive=>!state.exercise&&!show.LinkStalled&&client&&client.IsConnected&&Time.unscaledTime-snapshotAt<2.5f&&
                    (state.phase=="Fighting"||state.phase=="FinalBattle");
    bool Reports(UnityStrongholdState h)=>h!=null&&h.status=="Active"&&h.stageOrder!=2&&
        !h.awaitingMarch&&!h.awaitingClearance&&state.fieldReady&&FieldLive;
    static bool FinalHold(UnityStrongholdState h)=>h.stageOrder is 1 or 3&&h.attackersPresent>0&&h.defendersPresent==0&&
        h.currentHp==1&&h.shield==0;
    static string HoldTime(UnityStrongholdState h)=>"独占 "+Mathf.Clamp(h.occupationSeconds,0,4)+"/4秒";
    string CampReport(UnityStrongholdState h)
    {
        if(h.status=="Breached")return "已夺";
        string hp=ArmyLine.Headcount(h.currentHp);
        if(h.attackersPresent<1000&&h.defendersPresent<1000)hp="余"+hp;
        if(!Reports(h))return hp;
        if(FinalHold(h))return hp+" "+HoldTime(h);
        if(h.currentHp==1 && h.shield==0 && h.defendersPresent>0)
            return hp+" 清守军"+h.defendersPresent;
        if(h.attackersPresent==0)return hp+(h.defendersPresent==0?" 待兵":" 守"+h.defendersPresent);
        return hp+" 攻"+h.attackersPresent+"守"+h.defendersPresent;
    }
    // Only a positive server counter proves that there are no defenders
    // anywhere on the field or queued for dispatch. A local empty platform
    // or 1 point of durability cannot start the four-second camp timer here.
    public static string FlagReport(int confirmed,bool relief,bool compact){
        if(relief)return compact?"守军尚未清尽":"清尽守军与援军 · 再守台 7 秒";
        if(confirmed<=0)return compact?"清场后守台 7 秒":"清尽守军后连续守台 7 秒";
        int remaining=Mathf.Clamp(7-confirmed,0,7);
        return compact?"夺旗还需 "+remaining+" 秒":"攻方夺旗 · 还需 "+remaining+" 秒";
    }
    string ObjectiveReport(UnityStrongholdState h,int gate,string sides,bool compact)
    {
        if(gate==3&&state.exercise&&!state.settled&&GetComponent<ExercisePlayer>()?.StandNote is string note)return note;
        if(gate==2&&state.exercise&&state.strongholds!=null){
            if(GetComponent<ExercisePlayer>()?.Reviewing(state)==true)return "三营对练 · 不计占领";
            int captured=0;
            foreach(var post in state.strongholds)if(post.stageOrder==3&&post.status=="Breached")captured++;
            return captured==3?"三营已夺 · 进军王旗台":"争夺三营 · 已夺 "+captured+"/3";
        }
        if(h==null||h.stageOrder!=gate+1||!FieldLive)
            return gate==2?"三营交战 · 等待前线回报":gate==3?"王旗决战  ·  夺旗定胜负":sides;
        if(!Reports(h))return h.stageOrder==2?sides:"等待前线回报";
        if(gate==0&&h.waitingForContact)return "守军正在赶赴渡口";
        if(gate==2){
            int taken=0,clashes=0,occupied=0;
            foreach(var camp in state.strongholds){
                if(camp.stageOrder!=3)continue;
                if(camp.status=="Breached"){taken++;continue;}
                if(camp.attackersPresent>0){
                    occupied++;
                    if(camp.defendersPresent>0)clashes++;
                }
            }
            return "已夺 "+taken+"/3 营  ·  "+(clashes>0?clashes+" 营交战":occupied>0?"攻军占营中":"等待攻军入营");
        }
        string hp=ArmyLine.Headcount(h.currentHp);
        string shield=h.shield>0?ArmyLine.Headcount(h.shield):null;
        int a=h.attackersPresent,d=h.defendersPresent;
        if(gate==3){
            if(a>0&&d>0)return compact?"台上攻"+a+"守"+d:"王旗交锋 · 攻"+a+" 人 守"+d+" 人";
            if(d>0)return "台上守军 "+d+" 人 · 等待攻军";
            if(a==0)return "王旗台 · 等待攻军入场";
            bool relief=false;
            if(state.nations!=null)foreach(var nation in state.nations){
                if(nation?.side!="Defender")continue;
                if(nation.pendingSorties?.Length>0){relief=true;break;}
                if(!legion)continue;
                legion.GetArmyStatus(nation.id,out int defenders,out _,out _);
                if(defenders>0||legion.PendingStrength(nation.id)+show.PendingLeaders(nation.id)>0){relief=true;break;}
            }
            return FlagReport(h.occupationSeconds,relief,compact);
        }
        if(FinalHold(h))return "耐久 1  ·  攻军"+HoldTime(h);
        if(d>0 && a>0 && h.currentHp==1 && h.shield==0)
            return compact?"余1 · 待清守军"+d:"耐久 1  ·  清守军 "+d+" 人后独占";
        if(compact){
            string rest=shield!=null?"余"+hp+"+"+shield+" ":"耐久"+hp+" · ";
            if(a==0)return rest+(d==0?"等待进驻":"守"+d+"待攻");
            return rest+(d==0?"攻"+a+"进占":"攻"+a+"守"+d);
        }
        string durability="耐久 "+hp+(shield!=null?" 盾"+shield:"")+" · ";
        if(a==0)return durability+(d==0?"等待进驻":"守军 "+d+"  待攻军抵达");
        return durability+(d==0?"攻军 "+a+" 人进占":"交战 攻"+a+"守"+d);
    }
    UnityBattleSnapshot checkedReserves;
    string rally;
    string RallyOffer()
    {
        if(!FieldLive||!legion||state.nations==null)return null;
        if(checkedReserves==state)return rally;
        checkedReserves=state;
        string names="";
        for(int i=0;i<Mathf.Min(army.Length,state.nations.Length);i++){
            var n=state.nations[i];
            if(!state.Playing(i)||n.activePlayers<=0||army[i].count!=0)continue;
            int id=n.id switch{"Qi"=>0,"Chu"=>1,"Yan"=>2,"Zhao"=>3,_=>-1};
            if(legion.CanRally(id))names+=(names.Length==0?"":"·")+n.shortName;
        }
        return rally=names.Length>0?names.Length>5?"兵尽可发令1增援":names+"兵尽 · 发令1增援":null;
    }
    public static string ReliefClock(int seconds)=>"等候援军 · "+Mathf.Max(0,seconds)+" 秒后守方胜";

    public static string ClockLabel(string phase,int seconds)
    {
        seconds=Mathf.Max(0,seconds);
        return $"{phase}   {seconds/60:00}:{seconds%60:00}";
    }

    void FieldReport(string title,string clock,UnityStrongholdState hold)
    {
        if(Event.current.type!=EventType.Repaint)return;
        if(observed!=state){observed=state;snapshotAt=Time.unscaledTime;}
        if(!legion)legion=GetComponent<LegionFormationSystem>();
        if(!sash)sash=Weave();
        Plaque(ref scoreRail,BoardX,33,BoardWidth,BoardHeight);
        Panel(165,40,1,16,brass);
        Panel(311,40,1,16,brass);
        Readout(FirstX,33,136,hold?.shield>0?23:hold!=null?26:29,title,hold?.shield>0?18:21,gold);
        Readout(169,33,138,29,clock,20,bright);
        if(hold!=null){
            const int bar=FirstX+6;
            float hp=Mathf.Max(1,hold.maxHp);
            Panel(bar,59,124,3,new Color(.28f,.14f,.09f));
            Panel(bar,59,124*Mathf.Clamp01(hold.currentHp/hp),3,gold);
            if(hold.shield>0)Panel(bar,56,124*Mathf.Clamp01(hold.shield/hp),2,Color.cyan);
        }
        if(!legion||state?.nations==null){
            Readout(BoardX,69,BoardWidth,42,"等待战况同步",19,muted);
            return;
        }

        int total=0;
        bool review=state?.exercise==true&&show&&show.Showing;
        long audience=0;
        for(int slot=0;slot<state.ActiveSides;slot++){
            int i=state.NationAt(slot);
            if(!state.Playing(i)||i>=army.Length)continue;
            var n=state.nations[i];
            // The server counts distinct entrants assigned to this nation in
            // this match. Field strength comes from the living army instead.
            int enrolled=Mathf.Max(0,n.activePlayers);
            audience+=enrolled;
            legion.GetArmyStatus(n.id,out int alive,out float spirit,out float percent);
            total+=alive;
            ref var a=ref army[i];
            a.Update(n.primaryColor,enrolled,alive,spirit,percent);
            int x=FirstX+slot*Column*(state.Duel?2:1);
            if(state.Duel){
                const int span=2*Column;
                var tint=GUI.color;
                GUI.color=a.colour;
                GUI.DrawTexture(new Rect(x+2,63,span-4,38),sash);
                GUI.color=tint;
                Readout(x+4,63,64,38,n.shortName+(slot==0?" 攻":" 守"),23,Color.white);
                Panel(x+153,68,1,28,new Color(1,.91f,.72f,.32f));
                Readout(x+73,63,80,18,review?"阵营":"入国",16,bright);
                Readout(x+154,63,89,18,"余兵",16,gold);
                Readout(x+73,79,80,22,review?(slot==0?"攻城":"守城"):a.viewers,20,Color.white);
                Readout(x+154,79,89,22,a.soldiers,23,gold);
                Readout(x+4,101,115,21,a.spirit,17,spirit>0?bright:muted);
                Readout(x+120,101,120,21,a.attack,17,a.bonus>0?gold:neutral);
                Panel(x+3,121,span-6,3,new Color(.27f,.215f,.158f));
                if(spirit>0)Panel(x+3,121,(span-6)*Mathf.Clamp01(spirit*.01f),3,gold);
                continue;
            }
            bool wide=n.shortName?.Length==2;
            if(wide&&!wideSash)wideSash=Weave(true);
            int census=wide?42:36;
            var was=GUI.color;
            GUI.color=a.colour;
            GUI.DrawTexture(new Rect(x+2,63,Column-4,38),wide?wideSash:sash);
            GUI.color=was;
            Readout(x+2,63,census-3,38,n.shortName,wide?18:23,Color.white);
            Panel(x+78,68,1,28,new Color(1,.91f,.72f,.22f));
            Readout(x+census,63,78-census,18,review?"阵营":"入国",15,bright);
            Readout(x+79,63,42,18,"余兵",15,gold);
            Readout(x+census,78,78-census,22,review?(n.side=="Defender"?"守":"攻"):a.viewers,19,Color.white);
            Readout(x+79,78,42,22,a.soldiers,21,gold);
            Readout(x+1,101,63,21,a.spirit,16,spirit>0?bright:muted);
            Readout(x+65,101,57,21,a.attack,16,a.bonus>0?gold:neutral);
            Panel(x+3,121,Column-6,3,new Color(.27f,.215f,.158f));
            if(spirit>0)Panel(x+3,121,(Column-6)*Mathf.Clamp01(spirit*.01f),3,gold);
        }
        if(lastStrength!=total||lastAudience!=audience||lastReview!=review){
            lastStrength=total;lastAudience=audience;lastReview=review;
            strength=review?$"演武场 · 余兵 {total}":$"入国观众 {audience} · 余兵 {total}";
        }
        Readout(316,33,199,29,strength,18,bright);
    }
    // Receipts are display-only. Deduplicate by battle + source + sequence;
    // no comment body, account id, price or arbitrary server text is rendered.
    string cheerBattle,cheerRoom,cheerCount,cheerLine;
    long latestCheer,totalCheer;
    float cheerAt=-10,cheerUntil=-10,priorityUntil=-10,beatAt=-10;
    public static string DescribeCheer(UnityCheerReceipt c)=>c.reason switch {
        "stored"=>"已存招 · 命中扣除",
        "order"=>"军令已下",
        "buff"=>"全军得令",
        "guard"=>"加强防守",
        "preparing"=>"备战中 · 暂不出兵",
        "paused"=>"暂停中 · 暂不出兵",
        "match_settled"=>"已结算 · 仅助威",
        "nation_inactive"=>"本局该国未参战",
        "gift_requires_nation"=>"发国名可参战",
        "gift_disabled" or "gift_unmapped" or "unavailable"=>"本次仅助威",
        "no_target"=>"暂无合适目标",
        "cooldown"=>"蓄力中 · 仅助威",
        // A capped like may still fill the drum and add merit. "Only cheer"
        // is accurate for a ward at capacity, not a partially credited beat.
        "capped" when c.kind=="like"=>"点赞助威",
        "capped"=>"已达上限 · 仅助威",
        _=>c.kind=="like"?"点赞助威":"为三军助威"
    };
    static string CheerActor(string value){
        if(string.IsNullOrWhiteSpace(value))return "观众";
        var parts=new System.Globalization.StringInfo(value);
        return parts.LengthInTextElements>6?parts.SubstringByTextElements(0,6)+"…":value;
    }
    void DrawCheers(bool dispatch=false){
        if(Event.current.type!=EventType.Repaint||state==null||state.exercise||show.Showing||controls)return;
        float now=Time.unscaledTime;
        if(cheerBattle!=state.battleId||cheerRoom!=state.dataPartition||totalCheer>state.cheerTotal){
            cheerBattle=state.battleId;cheerRoom=state.dataPartition;
            latestCheer=totalCheer=0;cheerLine=null;priorityUntil=cheerUntil=beatAt=-10;
        }
        if(state.cheerTotal<=0)return;
        if(totalCheer!=state.cheerTotal){
            long inc=state.cheerTotal-totalCheer;
            totalCheer=state.cheerTotal;
            cheerCount="助威 "+totalCheer.ToString("N0",System.Globalization.CultureInfo.InvariantCulture);
            UnityCheerReceipt last=null,gift=null;
            long time=System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if(state.recentCheers!=null)foreach(var c in state.recentCheers){
                if(c==null||c.sequence<=latestCheer||c.units<=0)continue;
                latestCheer=c.sequence;
                // Old snapshots after reconnect may update the running total
                // but must not start a second announcement for a previous gift.
                if(c.timestampMs<=0||time-c.timestampMs>4200)continue;
                last=c;if(c.kind=="gift")gift=c;
            }
            if(last!=null&&now-beatAt>.38f)beatAt=now;
            if(gift!=null||last!=null&&now>priorityUntil&&now-cheerAt>.65f){
                var c=gift??last;
                cheerAt=now;
                cheerUntil=now+(gift==null?2.25f:4.05f);
                if(gift!=null)priorityUntil=cheerUntil;
                cheerLine=gift==null&&inc>c.units&&inc<totalCheer
                    ? $"众人齐声助威  +{inc}"
                    : $"{CheerActor(c.nickname)}  +{c.units}  ·  {DescribeCheer(c)}";
            }
        }
        bool active=now<cheerUntil&&cheerLine!=null;
        bool busy=dispatch&&state.phase=="Preparing";
        bool live=!state.settled&&!show.Waiting;
        bool lift=active&&!state.settled&&show.WallMessage==null;
        if(busy&&!lift)return;
        // Gathering starts at y=539. The invitation's decorated edge
        // reaches y=511. Neither can share the fighting text position.
        int y=lift?(show.Waiting?461:state.phase=="Preparing"?498:549):state.settled?603:live?725:691;
        // A single shared rail. Keep wall orders, the command keys, dispatches
        // and the actual arrival counter clear even under sustained comments.
        if(!active){
            Panel(27,y,153,27,ink);
            Readout(32,y,143,27,cheerCount,16,gold);
            return;
        }
        Plaque(ref cheerRail,27,y,486,32);
        Panel(168,y+7,1,18,brass);
        float beat=Mathf.Clamp01((now-beatAt)/.62f);
        float glow=Mathf.Sin(beat*Mathf.PI);
        if(glow>.01f){
            float extent=22+beat*213;
            var flare=new Color(1,.81f,.45f,glow*.84f);
            Panel(270-extent,y,extent*2,1.6f,flare);
            Panel(270-extent,y+30,extent*2,1.6f,flare);
        }
        Readout(32,y,131,32,cheerCount,17+Mathf.RoundToInt(glow*1.6f),gold);
        Readout(174,y,333,32,cheerLine,18,bright);
    }
    // Text height is measured in canvas coordinates before drawing the panel.
    GUIStyle resultStyle;
    int FitText(string value,float width,int preferred,int min=12){
        label.fontSize=preferred;
        var content=new GUIContent(value);
        while(label.fontSize>min&&label.CalcSize(content).x>width)label.fontSize--;
        return label.fontSize;
    }
    // Choose a clause boundary near the middle before the default text
    // wrapper gets the chance to break a number from its unit or a team name.
    public static int VerdictBreak(string result){
        int split=0,smallest=int.MaxValue;
        bool team=false;
        for(int i=0;i<result.Length-1;i++){
            char mark=result[i];
            if(mark=='【')team=true;
            if(mark=='】')team=false;
            if(team||mark!='，'&&mark!='！'&&mark!='。'&&mark!='】')continue;
            int balance=Mathf.Abs(result.Length-2*(i+1))+(mark=='】'?5:0);
            if(balance<smallest){split=i+1;smallest=balance;}
        }
        return split;
    }
    void Settlement(){
        var top=state.leaders!=null&&state.leaders.Length>0?state.leaders:state.leaderboards?.currentMatchTop;
        int lines=Mathf.Min(3,top?.Length??0);
        string result=string.IsNullOrWhiteSpace(state.winnerSummary)?"本局战斗已结束":state.winnerSummary;
        resultStyle??=new GUIStyle(label){wordWrap=true,clipping=TextClipping.Overflow,alignment=TextAnchor.MiddleCenter};
        resultStyle.normal.textColor=Color.white;
        resultStyle.fontSize=21;
        const float width=458;
        var content=new GUIContent(result);
        if(result.IndexOf('\n')<0&&resultStyle.CalcSize(content).x>width){
            // Keep the names and whole victory clause intact on narrow phones.
            int split=VerdictBreak(result);
            if(split>0){
                content.text=result.Insert(split,"\n");
                while(resultStyle.fontSize>16&&resultStyle.CalcSize(content).x>width)resultStyle.fontSize--;
            }
        }
        while(resultStyle.fontSize>13&&resultStyle.CalcHeight(content,width)>155)resultStyle.fontSize--;
        float textHeight=Mathf.Max(44,Mathf.Ceil(resultStyle.CalcHeight(content,width))+12);
        float height=111+textHeight+Mathf.Max(1,lines)*42;
        float y=386-height*.5f;
        Panel(41,y+5,506,height,new Color(0,0,0,.48f));
        Panel(41,y,506,height,new Color(.066f,.043f,.066f,.97f));
        Panel(41,y,506,2,gold);Panel(41,y+height-2,506,2,gold);
        show.FinalSeal(294,y+6);
        GUI.Label(new Rect(65,y+55,width,textHeight),content,resultStyle);
        float first=y+60+textHeight;
        Caption(65,first,458,32,"本 局 功 勋",17,gold,true);
        if(lines==0)Caption(65,first+32,458,38,"本局暂无功勋记录",17,new Color(.78f,.74f,.69f));
        for(int i=0;i<lines;i++){
            var leader=top[i];
            float row=first+35+i*42;
            var color=bright;
            Panel(61,row,466,39,new Color(.9f,.66f,.34f,.095f));
            string name=leader.nickname??"无名将士";
            string score=leader.merit+" 功勋";
            Caption(65,row,45,39,(i+1).ToString(),20,gold);
            Caption(110,row,245,39,name,FitText(name,237,20),color);
            Caption(355,row,169,39,score,FitText(score,160,18),gold);
        }
    }
    BattlefieldScenes scenery;
    float sceneryStart=-1;
    void OnGUI()
    {
        var frame=new BroadcastViewport(Screen.width,Screen.height);
        if(frame.Scale<=0)return;
        if(sceneryStart<0){
            if(!scenery)scenery=GetComponent<BattlefieldScenes>();
            if(scenery&&!scenery.SceneryReady&&Time.realtimeSinceStartup<12){
                Panel(0,0,Screen.width,Screen.height,new Color(.043f,.036f,.059f,1f));
                label??=new GUIStyle(GUI.skin.label){alignment=TextAnchor.MiddleCenter,font=font,richText=false,clipping=TextClipping.Clip};
                label.normal.textColor=gold;
                label.fontSize=Mathf.Clamp(Screen.width/23,21,68);
                GUI.Label(new Rect(0,0,Screen.width,Screen.height),"四 境 烽 火",label);
                return;
            }
            sceneryStart=Time.unscaledTime;
        }
        if(rig)rig.DrawTransition();
        if(Time.unscaledTime-sceneryStart<.45f)
            Panel(0,0,Screen.width,Screen.height,new Color(.043f,.036f,.059f,Mathf.Clamp01(1-(Time.unscaledTime-sceneryStart)/.45f)));
        label??=new GUIStyle(GUI.skin.label){alignment=TextAnchor.MiddleCenter,font=font,richText=false,clipping=TextClipping.Clip};
        const int w=BroadcastViewport.Width,h=BroadcastViewport.Height;
        GUI.matrix=Matrix4x4.TRS(new Vector3(frame.Pixels.x,frame.Pixels.y,0),Quaternion.identity,
            new Vector3(frame.Scale,frame.Scale,1));
        show.PrepareLettering(font);
        if(state?.settled==true&&legion&&legion.ResultsOnly){
            Settlement();
            DrawCheers();
            DrawMargins(frame.Pixels);
            return;
        }
        if(show.ChangingFlag){
            show.StandardTitle();
            DrawMargins(frame.Pixels);
            return;
        }
        var hold=state?.strongholds==null?null:System.Array.Find(state.strongholds,s=>s.status=="Active");
        int t=show.Showing?Mathf.CeilToInt(show.ReelSeconds):state?.remainingSeconds??0;
        bool waiting=show.Waiting;
        bool dispatch=AdvanceDispatch();
        string phase=waiting?"候战":show.Showing?"演武":state?.phase switch {"Fighting"=>"交战","FinalBattle"=>"决战","Paused"=>"暂停","Settlement"=>"结算",_=>"备战"};
        // Keep the arena visible behind the phone's top and bottom overlays.
        bool siege=state?.Campaign==true;
        int gate=Mathf.Clamp(show.Area-1,0,3);
        bool camps=siege?gate==2:state?.mode is "FourSeals" or "DiplomacyWar";
        string title=siege ? stages[gate] : state?.mode=="DiplomacyWar"?"合纵连横":"四国夺印";
        if(show.Marching&&!show.Breaching)title="进军"+title;
        var playingDrill=state?.exercise==true&&!show.Showing?GetComponent<ExercisePlayer>():null;
        int drillTime=playingDrill?.DisplaySeconds??-1;
        string clock=state?.settled==true?"战局已结束":drillTime>=0?ClockLabel("用时",drillTime):
            show.LinkStalled?"等待战场同步":state?.exercise==true||client.IsConnected?ClockLabel(phase,t):"等待连接";
        FieldReport(title,clock,siege?hold:null);
        Plaque(ref stageRail,BoardX,129,BoardWidth,30);
        if(siege){
            for(int i=0;i<4;i++){
                if(gate==i)Plaque(ref vermilion,FirstX+Column*i+2,130,Column-4,28,true);
                bool cleared=state?.strongholds!=null&&System.Array.Exists(state.strongholds,s=>s.stageOrder==i+1)
                           &&!System.Array.Exists(state.strongholds,s=>s.stageOrder==i+1&&s.status!="Breached");
                Readout(FirstX+Column*i,129,Column,30,(cleared?"已夺 ":i+1+" ")+stages[i],18,cleared?new Color(.49f,.91f,.75f):i==gate?gold:muted);
            }
        }else if(state?.nations!=null){
            for(int i=0;i<Mathf.Min(4,state.nations.Length);i++){
                var n=state.nations[i];if(n==null)continue;
                if(i>0)Panel(FirstX+Column*i,136,1,16,new Color(.78f,.66f,.47f,.36f));
                Readout(FirstX+Column*i,129,Column,30,n.shortName+" "+(n.sealScore+"分"),18,gold);
            }
        }
        if(hold!=null&&siege&&hold.stageOrder==3&&Event.current.type==EventType.Repaint){
            // Keep all three objectives readable even when the portrait lens
            // cannot simultaneously frame both wings.
            for(int i=0;i<3;i++){
                int lane=i==0?2:i==1?1:3;
                var seal=System.Array.Find(state.strongholds,s=>s.stageOrder==3&&s.laneIndex==lane);
                if(seal==null)continue;
                // Reserve two additional glyphs for 中军大营.
                float x=FirstX+(i==0?0:i==1?154:340),width=i==1?184:152;
                bool taken=seal.status=="Breached";
                Panel(x,161,width,32,slate);
                bool contest=Reports(seal)&&seal.attackersPresent>0&&seal.defendersPresent>0;
                var c=taken?new Color(.49f,.93f,.71f):contest?new Color(1,.68f,.44f):gold;
                Readout(x+2,161,width-4,27,BattlefieldScenes.CampName(lane)+" "+CampReport(seal),16,c);
                float hp=Mathf.Max(1,seal.maxHp);
                Panel(x+6,188,width-12,3,new Color(.28f,.14f,.09f));
                Panel(x+6,188,(width-12)*(taken?1:Mathf.Clamp01(seal.currentHp/hp)),3,c);
                if(!taken&&seal.shield>0)Panel(x+6,185,(width-12)*Mathf.Clamp01(seal.shield/hp),2,Color.cyan);
            }
        }
        show.Overlay(w,h,w,font);
        if(waiting)show.InviteToBattle(291);
        else if(state?.settled!=true){
        Plaque(ref orderRail,27,636,486,47);
        for(int i=0;i<3;i++){
            float x=27+i*162;
            string order=show.OrderLabel(i);
            // Keep the command keys in numerical order below the left/centre/right
            // status strip. The longer centre name still fits after a live order.
            float key=camps&&i==0?(order==null?62:77):80;
            if(order!=null){
                Panel(x+2,638,158,43,new Color(.78f,.50f,.16f,.22f));
                Readout(x+2,636,key,47,order,19,gold);
            }else Caption(x,636,key+2,47,"令"+(i+1),22,gold,true);
            if(camps)Readout(x+key+2,636,156-key,47,BattlefieldScenes.CampName(i+1),21,Color.white);
            else Caption(x+79,636,69,47,i==0?"正面":i==1?"左翼":"右翼",21,Color.white);
            if(i!=2)Panel(x+161,649,1,21,gold);
        }
        if(state!=null&&!state.settled&&Event.current.type==EventType.Repaint){
            string detail="",side=null,coalition=null,offence=null,defence=null;
            if(state.exercise)side="演武  ·  "+(state.mode switch{"DuelSiege"=>"两国攻城","ThreeSiegeOne"=>"三国围城","FourSeals"=>"四国夺印","DiplomacyWar"=>"合纵连横","OneSiegeThree"=>"三国联防",_=>"双盟攻关"});
            if(state.phase=="Preparing"){
                show.Gathering(284);
            }else if(state.phase=="Paused"){
                side="战局暂停";detail="等待恢复交战";
            }else if(show.LinkStalled){
                side="战局已保留";detail="等待战场同步";
            }else if(siege){
                string atk="",def="";
                foreach(var n in state.nations){
                    if(n.side=="Defender")def+=(def.Length==0?"":"·")+n.shortName;
                    else if(n.side=="Attacker")atk+=(atk.Length==0?"":"·")+n.shortName;
                }
                string sides=atk+" 攻  /  "+def+" 守";
                if(!state.Duel&&!dispatch){
                    coalition=sides;
                    offence="攻   "+atk;
                    defence="守   "+def;
                }
                if(show.Marching&&gate==3&&legion&&legion.LastWatch>0&&side==null)
                    side="守旗军 "+legion.LastWatch+" 人出营";
                if(!show.Marching&&!show.Breaching){
                    side=RallyOffer()??side;
                    if(side==null&&Reports(hold))side=sides;
                }
                detail=show.Marching&&!show.Breaching?("进军"+stages[gate]+"  "+Mathf.RoundToInt(100*show.ColumnProgress)+"%"):show.Clearing?"关外守军  ·  余 "+Mathf.Max(0,show.Outside)+" 人":show.Breaching?"关门已破  ·  进城夺营":show.RamWaiting?"撞木待命  ·  等候攻军":show.AtGate?"撞木攻门  ·  第 "+(show.RamHits+1)+" 击":
                       ObjectiveReport(hold,gate,sides,dispatch);
                if(gate==3&&show.GuardAtArms>0){
                    string guards="殿前守将 "+show.GuardAtArms+" 人";
                    if(show.ArrivingGuards>0){
                        side=guards;detail="守将赶赴王旗台 · 迎战后夺旗";
                    }
                    else if(show.PalaceLens>.08f){side=guards;detail="殿门已开 · 守将出战";}
                    else if(!show.Marching){
                        side=RallyOffer()??guards;
                        if(!dispatch&&playingDrill?.StandNote==null)detail="击退守军后守台 7 秒";
                    }
                }
                // In a drill the final stand can outlast the scripted snapshots.
                // Never cover a live relief deadline with the generic capture hint.
                int aid=drillTime>=0?playingDrill.AidCountdown:state.counterattackSeconds;
                if(aid>0&&!show.Marching&&!show.LinkStalled){
                    side=RallyOffer()??(atk.Length==1?atk+"军告急":"攻军告急");
                    detail=ReliefClock(aid);
                }
            }else if(state.mode=="DiplomacyWar"&&state.diplomacy?.votingOpen==true){
                detail="结盟投票 · 发「盟"+state.nations[1].shortName+"」等选盟友";
            }else if(state.diplomacy?.activeAlliances?.Length>0){
                var a=state.diplomacy.activeAlliances[0];
                string Tag(string id)=>System.Array.Find(state.nations,n=>n.id==id)?.shortName;
                detail=Tag(a.nationA)+"与"+Tag(a.nationB)+"结盟";
                if(state.diplomacy.activeAlliances.Length>1){
                    var b=state.diplomacy.activeAlliances[1];
                    detail+=" · "+Tag(b.nationA)+"与"+Tag(b.nationB)+"结盟";
                }else detail+=" · 共享占营分";
            }else detail="每次计分占一营得 25 分";
            if(side==null&&detail.Length>0)side=FieldLive?"发弹幕下军令":"发国名参战";
            if(detail.Length>0){
                if(dispatch){
                    // Share the tactical strip. Leave the command keys, troop
                    // queue and camera drag surface entirely interactive.
                    Panel(27,587,202,42,ink);
                    if(side!=null)Readout(30,587,196,20,side,16,gold);
                    Readout(30,side==null?587:606,196,side==null?42:23,detail,17,bright);
                    DrawDispatch(235,589,278);
                }else{
                    if(side!=null){
                        Panel(27,590,172,36,ink);
                        if(side==coalition){
                            Readout(30,590,166,18,offence,15,gold);
                            Readout(30,608,166,18,defence,15,bright);
                        }else Readout(30,590,166,36,side,17,side==rally?bright:gold);
                    }
                    float x=side!=null?202:166;
                    float span=side!=null?311:294;
                    Panel(x,590,span,36,ink);
                    Readout(x+4,590,span-8,36,detail,18,gold);
                }
            }
            if(siege&&show.WallMessage!=null){
                string alert=show.WallMessage;
                Panel(122,542,367,35,new Color(.27f,.045f,.01f,.9f));
                Panel(122,542,367,2,gold);
                Caption(122,542,367,35,alert,FitText(alert,355,18),new Color(1,.81f,.46f),true);
            }
        }
        }
        // No tactical strip during muster. Keep the live arrival counter clear.
        if(dispatch&&state.phase=="Preparing"){
            bool reserves=false;
            if(legion)for(int i=0;i<4;i++)if(legion.ReinforcementCount(i)+legion.QueueCount(i)>0){reserves=true;break;}
            DrawDispatch(27,reserves?726:waiting?669:689,486);
        }
        if(state?.settled==true)Settlement();
        DrawCheers(dispatch);
        if(state?.camera?.showSafeZones==true){
            Color safe=new(.28f,.91f,.9f,.28f);
            Panel(0,h*.85f,w,h*.15f,safe);Panel(w*.86f,132,w*.14f,h*.85f-132,safe);
        }
        if((!show||!show.Capturing)&&GUI.Button(new Rect(BoardX,33,BoardWidth,BoardHeight),GUIContent.none,GUIStyle.none))controls=!controls;
        if(controls){
            Panel(16,678,509,78,ink);
            if(state?.exercise==true||state?.AllowsPreview==true)
                Button(26,state?.exercise==true?"结束演武":"整局  F7",()=>{GetComponent<ExercisePlayer>().Toggle();controls=false;});
            else Readout(26,690,150,53,"仅空局可演武",18,muted);
            Button(190,show.Muted?"开音  M":"静音  M",show.ToggleMute);
            Button(354,"中控  F9",()=>{controls=false;OpenDesk?.Invoke();});
        }
        DrawMargins(frame.Pixels);
    }
    void DrawMargins(Rect feed)
    {
        GUI.matrix=Matrix4x4.identity;
        float marginX=feed.x,marginY=feed.y;
        if(marginX>.5f){Panel(0,0,marginX,Screen.height,Color.black);Panel(Screen.width-marginX,0,marginX,Screen.height,Color.black);}
        if(marginY>.5f){Panel(0,0,Screen.width,marginY,Color.black);Panel(0,Screen.height-marginY,Screen.width,marginY,Color.black);}
    }
}
