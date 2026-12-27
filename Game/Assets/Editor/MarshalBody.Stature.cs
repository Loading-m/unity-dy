using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Fenghuo.Game.Core;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

public static partial class MarshalBody
{
    // Read skeleton landmarks in the playable pose. A feather, a shield edge, the
    // tip of a spear or the height of the saddle must never set someone's scale.
    static Vector3 IdleLandmarks(int n,int r)
    {
        string fbx=$"Assets/Art/NationalArmy/{NationalInfantry.Key(n,r)}/{NationalInfantry.Profession(r)}.fbx";
        var body=Object.Instantiate(Asset<GameObject>(fbx));
        try
        {
            var driver=new FootPoseBaker(body,r);
            Transform a=driver.Need("LeftArm"), b=driver.Need("RightArm"), head=driver.Need("Head");
            var sample=Vector3.zero;
            for(int i=0;i<16;i++){
                driver.Sample(0,i/16f);
                sample+=new Vector3((a.position.y+b.position.y)*.5f,head.position.y,(a.position-b.position).magnitude);
            }
            return sample/16f;
        }
        finally{Object.DestroyImmediate(body);}
    }

    [MenuItem("Fenghuo/角色/核对全军站姿比例")]
    public static void CheckStature()
    {
        var cfg=Asset<BattleSettings>("Assets/Resources/BattleSettings.asset");
        var catalog=Asset<ExternalModelCatalog>(Catalog);
        var foot=cfg.soldierScale;
        var mounted=cfg.RiderStature*catalog.cavalryScale;
        var report=new StringBuilder("army,role,shoulder_m,head_joint_m,shoulder_span_m\n");
        string Value(float v)=>v.ToString("F5",CultureInfo.InvariantCulture);
        void Row(int n,string role,Vector3 data){
            Check(float.IsFinite(data.sqrMagnitude)&&data.x>0&&data.y>data.x&&data.z>0,"Unexpected standing skeleton "+Countries[n]+role);
            report.AppendLine($"{Countries[n]},{role},{Value(data.x)},{Value(data.y)},{Value(data.z)}");
        }
        var all=new Vector3[16];
        for(int n=0;n<4;n++){
            var leader=Standing(InstalledRig(n));
            all[12+n]=new Vector3(leader.shoulder,leader.headBase,leader.width)*mounted;
            Row(n,"Marshal",all[12+n]);
            for(int r=0;r<3;r++){
                all[n*3+r]=IdleLandmarks(n,r)*foot;
                Row(n,NationalInfantry.Profession(r),all[n*3+r]);
            }
        }
        Directory.CreateDirectory(ReportPath);
        File.WriteAllText(ReportPath+"stature.csv",report.ToString());
        var soldiers=all.Take(12).ToArray();
        var officers=all.Skip(12).ToArray();
        float sh=soldiers.Average(v=>v.x),head=soldiers.Average(v=>v.y);
        var shoulderRatio=officers.Average(v=>v.x)/sh;
        var headRatio=officers.Average(v=>v.y)/head;
        Debug.Log($"[RosterScale] mean infantry shoulder={sh:F4}m heads={head:F4}m general shoulder={shoulderRatio:P2} heads={headRatio:P2} soldiers={soldiers.Min(v=>v.x):F3}..{soldiers.Max(v=>v.x):F3}m");
        Check(officers.All(v=>Mathf.Abs(v.x/sh-1)<.08f&&Mathf.Abs(v.y/head-1)<.10f),"Commander scale out of range");
        Check(soldiers.All(v=>Mathf.Abs(v.x/sh-1)<.10f&&Mathf.Abs(v.y/head-1)<.10f),"Infantry scale out of range");
    }
}
