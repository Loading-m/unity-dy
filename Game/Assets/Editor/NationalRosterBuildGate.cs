using System;
using System.Collections.Generic;
using System.Linq;
using Fenghuo.Game.Core;
using Fenghuo.Game.Presentation;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

// Both the menu build and Build Settings must reject a missing or cross-wired roster.
// This gate depends only on the assets in Game, never a network service or a DCC tool.
public sealed class NationalRosterBuildGate : IPreprocessBuildWithReport
{
    public int callbackOrder => 0;

    [MenuItem("Fenghuo/角色/检查发行包的四国将士")]
    public static void CheckRelease()
    {
        var catalog=ExternalModelCatalog.LoadDefault();
        var settings=Resources.Load<BattleSettings>("BattleSettings");
        var leaders=Resources.Load<MarshalNations>(MarshalNations.ResourcePath);
        var riders=Resources.Load<MountedPikes>(MountedPikes.ResourcePath);
        if(!NationalInfantry.Published||!settings||!catalog||!leaders||!riders||
           !catalog.marshalPrefab||!catalog.warhorsePrefab||
           settings.externalModels&&settings.externalModels!=catalog||
           Enumerable.Range(0,3).Any(catalog.HasVatInfantry))
            throw new BuildFailedException("四国将士目录不完整，或仍指向旧的通用兵种。请先在「Fenghuo / 角色」核对四国军士、主将和轻骑。");
        var maps=new HashSet<Texture>();
        var actors=new HashSet<MountedBodyRig>();
        var troops=new HashSet<Mesh>();
        for(int n=0;n<4;n++){
            for(int r=0;r<3;r++){
                var profile=NationalInfantry.Load(n,r);
                if(!maps.Add(profile.unit.MaterialFor(0).mainTexture)||!troops.Add(profile.unit.bakedBaseMesh))
                    throw new BuildFailedException("军士误用了另一队的外观或网格 "+profile.batch);
            }
            var marshal=MarshalNations.Resolve(catalog,n);
            var pike=MountedPikes.Resolve(n);
            if(!marshal||!pike||!marshal.cloakSurface||pike.cloakSurface||
               !actors.Add(marshal)||!actors.Add(pike))
                throw new BuildFailedException("请检查主将和轻骑的独立装束 "+NationalInfantry.Country(n));
            var command=marshal.GetComponentInChildren<SkinnedMeshRenderer>(true);
            var escort=pike.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if(!command||!escort||!maps.Add(command.sharedMaterial.mainTexture)||
               escort.sharedMaterial.mainTexture!=NationalInfantry.Load(n,1).unit.MaterialFor(0).mainTexture)
                throw new BuildFailedException("主将应有独立衣甲，轻骑须领本国枪兵衣甲 "+NationalInfantry.Country(n));
        }
        if(maps.Contains(null)||maps.Count!=16||troops.Count!=12||actors.Count!=8)
            throw new BuildFailedException("四国将士校验失败。请检查武将、骑兵、刀盾兵、长枪兵和弓手。");
        // Include source mesh, weapon-contact traces, flag actors and all four actual
        // nation indices. This also catches a permutation of otherwise complete slots.
        NationalArmyInstaller.VerifyAll();
        MarshalBody.CheckCountryRouting();
        MarshalBody.CheckStature();
        Debug.Log("[RosterBuild] PASS 16 outfits, 12 infantry kits, 4 commanders, 4 mounted pikes");
    }

    public void OnPreprocessBuild(BuildReport report)=>CheckRelease();
}

public static partial class MarshalBody
{
    internal static void CheckCountryRouting()
    {
        VerifyRouting(Enumerable.Range(0,4).Select(InstalledRig).ToArray());
        VerifyPikeRouting(Enumerable.Range(0,4).Select(RiderRig).ToArray());
    }
}
