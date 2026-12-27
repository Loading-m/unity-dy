using UnityEditor;
using UnityEngine;
using Fenghuo.Game.Battle;
using System;

public static class FieldChecks {
    [MenuItem("Fenghuo/验证战场寻路")]
    public static void Verify(){
        if(BattleOverlay.ClockLabel("用时",127)!="用时   02:07"||BattleOverlay.ClockLabel("交战",-1)!="交战   00:00")
            throw new Exception("Unexpected drill or campaign clock");
        if(BattleOverlay.ReliefClock(36)!="等候援军 · 36 秒后守方胜")
            throw new Exception("Missing defender victory countdown");
        foreach(var ending in new[]{"防守方【楚、燕、赵】反击获胜！","殿前守将反击获胜，王旗台守住了！"}){
            const string lead="攻方兵力耗尽，45 秒内未等到援军，";
            if(BattleOverlay.VerdictBreak(lead+ending)!=lead.Length)
                throw new Exception("Counterattack timer or result split across lines");
        }
        var capped=new Fenghuo.Game.Network.UnityCheerReceipt{reason="capped",kind="like",units=90};
        if(BattleOverlay.DescribeCheer(capped)!="点赞助威")
            throw new Exception("A partially credited like was reported as rejected");
        capped.kind="gift";
        if(!BattleOverlay.DescribeCheer(capped).Contains("已达上限"))
            throw new Exception("Ward cap receipt lost");
        if(!BattleOverlay.FlagReport(0,false,false).Contains("7 秒") ||
           !BattleOverlay.FlagReport(3,false,true).Contains("4 秒") ||
           BattleOverlay.FlagReport(3,true,true).Contains("还需") ||
           BattleOverlay.FlagReport(0,true,false).Contains("/4"))
            throw new Exception("Palace hold must match the confirmed seven-second flag timer");
        if(Fenghuo.Game.Presentation.SiegeDirector.ShortName("醉清风呀🐎冲",5)!="醉清风呀🐎")
            throw new Exception("Rider tag split a Unicode text element");
        var nav=new FieldNavigation();
        int count=0;
        void Route(Vector2 a,Vector2 b){
            a=nav.Project(a);b=nav.Project(b);
            if(nav.Clear(a,b))throw new Exception("Expected an obstruction");
            for(int i=0;i<32 && (a-b).sqrMagnitude>.001f;i++){
                var dest=nav.Next(a,b);
                if(!nav.Walkable(dest)||!nav.Clear(a,dest)||(dest-a).sqrMagnitude<.0001f)
                    throw new Exception($"Blocked waypoint {a} to {b} via {dest}");
                a=dest;
            }
            if((a-b).sqrMagnitude>.001f)throw new Exception("Route incomplete");
            count++;
        }
        foreach(float padding in new[]{.35f,.56f,.76f}){
            nav.Configure(false,null,padding);
            foreach(var pos in FieldNavigation.Fires){
                Route(pos+Vector2.down*4,pos+Vector2.up*4);
                Route(pos+Vector2.up*4,pos+Vector2.down*4);
                if(!nav.Walkable(nav.Project(pos)))throw new Exception("Invalid spawn");
            }
            for(int step=0;step<=8;step++){
                float z=22+2*step;
                var convoy=new[]{new Vector2(-7.2f,z),new Vector2(-2.4f,z),new Vector2(2.4f,z),new Vector2(7.2f,z)};
                nav.Configure(false,convoy,padding);
                foreach(var p in convoy)Route(p+Vector2.down*3,p+Vector2.up*3);
                Route(new Vector2(-11,z),new Vector2(11,z));
            }
            nav.Configure(true,null,padding);
            Route(new Vector2(-4,95.22f),new Vector2(4,95.22f));
            Route(new Vector2(-23,50),new Vector2(-23,69));
            Route(new Vector2(23,50),new Vector2(23,69));
            foreach(var pos in FieldNavigation.Fires)
                Route(pos+Vector2.up*36,pos+Vector2.up*44);
            Route(new Vector2(0,38),new Vector2(0,88));
            foreach(var camp in CampSite.All){
                if(nav.Walkable(camp.center)||!nav.Walkable(nav.Project(camp.center)))
                    throw new Exception("Incorrect tent boundary "+camp.file);
                Route(camp.center+Vector2.down*7,camp.center+Vector2.up*7);
                Route(camp.center+Vector2.up*7,camp.center+Vector2.down*7);
            }
            foreach(int sign in new[]{-1,1})
                if(!nav.Clear(new Vector2(sign*8,38),new Vector2(sign*8,88)))
                    throw new Exception("No avenue between camps");
            Route(new Vector2(-25,27),new Vector2(25,27));
            Route(new Vector2(25,46),new Vector2(-25,46));
            if(nav.Walkable(new Vector2(0,95.24f)) || !nav.Walkable(new Vector2(25.9f,94)))
                throw new Exception("Royal flag or city bounds out of sync");
            nav.Configure(false,System.Array.Empty<Vector2>(),padding);
            if(!nav.Clear(new Vector2(0,38),new Vector2(0,55)))
                throw new Exception("Convoy blocked by camp scenery");
        }
        Debug.Log($"[Navigation] Verified {count} detours");
        CampPathChecks.Verify();
        VerifyTerrain();
        LegionFormationSystem.VerifyArmyStatus();
        Fenghuo.Game.Presentation.ForegroundRelease.Verify();
        LegionFormationSystem.VerifyDuelMuster();
        LegionFormationSystem.VerifyArcherRanks();
        LegionFormationSystem.VerifyFraming();
        LegionFormationSystem.VerifyCampPresence();
        LegionFormationSystem.VerifyLastWatch();
        LegionFormationSystem.VerifyEscortRaids();
        LegionFormationSystem.VerifyMountContact();
        Fenghuo.Game.Presentation.SiegeDirector.CheckDismount();
        Fenghuo.Game.Presentation.SiegeDirector.VerifyStandards();
        Fenghuo.Game.Presentation.SiegeDirector.VerifyPalace();
        var maps=FourFieldInstaller.ScenePaths;
        if(EditorBuildSettings.scenes.Length<maps.Length)throw new Exception("Missing battlefield in Build Settings");
        for(int j=0;j<maps.Length;j++){
            var actual=EditorBuildSettings.scenes[j];
            if(!actual.enabled||actual.path!=maps[j]||!AssetDatabase.LoadAssetAtPath<SceneAsset>(maps[j]))
                throw new Exception("Missing playable scenery "+maps[j]);
        }
        bool national=Fenghuo.Game.Core.NationalInfantry.Published;
        if(!national)for(int role=0;role<3;role++)for(int detail=0;detail<3;detail++){
            var resting=Resources.Load<Mesh>("Siege/RestPose"+role+"_"+detail);
            if(!resting||resting.vertexCount<120||resting.bounds.size.y>1.25f)
                throw new Exception($"Invalid fallen pose for role {role} detail {detail}");
        }
        VerifyWeapons();
        var settings=Resources.Load<Fenghuo.Game.Core.BattleSettings>("BattleSettings");
        var roster=Fenghuo.Game.Core.ExternalModelCatalog.LoadDefault();
        if(!roster||!roster.marshalPrefab||!roster.warhorsePrefab||settings.externalModels&&settings.externalModels!=roster)
            throw new Exception("Missing or stale character catalog");
        if(national)MarshalBody.CheckStature();
        else{
            // The current armoured roster has been measured from the ground,
            // not from weapon tips, feathers or the top of a horse.
            float body=settings.RiderStature*roster.cavalryScale;
            float shoulder=body*1.400f/(settings.soldierScale*((1.314f+1.365f+1.310f)/3));
            float eyes=body*1.647f/(settings.soldierScale*((1.515f+1.620f+1.540f)/3));
            if(!float.IsFinite(shoulder)||!float.IsFinite(eyes)||Mathf.Abs(shoulder-1)>.08f||Mathf.Abs(eyes-1)>.08f)
                throw new Exception("Officer body exceeds the measured infantry range. Check import units and rider trim.");
            Debug.Log($"[Roster] PASS officers={body:F3} soldiers={settings.soldierScale:F3} shoulder={shoulder:F3} eyes={eyes:F3}");
        }
        var unknownKit=new Fenghuo.Game.Core.ExternalModelCatalog.VatUnitEntry();
        if(unknownKit.GearAt(0)||unknownKit.GearAt(1)||unknownKit.GearAt(4))
            throw new Exception("Untagged body surfaces retained on withdrawal");
        if(!national)for(int role=0;role<3;role++){
            var skin=roster.GetVatInfantry(role)?.vatMaterial;
            if(!skin||!skin.mainTexture||skin.mainTexture.width<2048||skin.mainTexture.height<2048)
                throw new Exception("Missing character color texture for role "+role);
        }
        foreach(var key in new[]{"Blade0","Bow0","Pike0","Rider0","Courser","RamGuard","GateGuard"})
            if(Resources.Load<Mesh>("Siege/"+key))throw new Exception("Retired actor present: "+key);
        Vector3 Step(Vector3 p,Vector2 drag,float wheel)=>Fenghuo.Game.CameraRig.PortraitCameraRig.AdjustOrbit(p,drag,wheel,1440,settings);
        var start=new Vector3(356,40,20);
        var moved=Step(start,new Vector2(100,-30),2);
        if(moved.x>100||moved.y<=40||moved.z>=20)throw new Exception("Orbit direction");
        if((Step(moved,new Vector2(-100,30),-2)-start).magnitude>.01f)throw new Exception("Orbit return");
        var limit=Step(start,new Vector2(0,9999),-999);
        if(limit.y!=7||limit.z!=44)throw new Exception("Orbit limits");
        var center=new Vector3(0,2,-2);
        Vector3 Clear(Vector3 v)=>Fenghuo.Game.CameraRig.PortraitCameraRig.ClearOrbit(center,v,false);
        var clear=new Vector3(0,9,-19);
        if(Clear(clear)!=clear)throw new Exception("Unobstructed orbit changed");
        foreach(var blocked in new[]{new Vector3(0,6,17),new Vector3(23,6,0),new Vector3(-23,6,0)}){
            var safe=Clear(blocked);
            if(safe.y<=blocked.y||Mathf.Abs(safe.magnitude-blocked.magnitude)>.001f)
                throw new Exception("Orbit intersected gatehouse or canyon");
        }
        Debug.Log("[Orbit] drag, wheel, wrap, clamps, walls and canyon verified");
        VerifyFbxPipeline();
        MountedRigChecks.Verify();
        MarshalClothChecks.Verify();
        MarshalLance.Verify();
        ArcherEquipmentInstaller.Verify();
        FieldArmyInstaller.Verify();
        WarhorseBody.Verify();
        CombatMotionChecks.Verify();
        Debug.Log($"[MountedArt] maxAnchorError={Fenghuo.Game.Presentation.MountedLancePose.Verify():G5}m");
    }

    public static void VerifyTerrain(){
        var shader=Shader.Find("Fenghuo/Frontier");
        if(!shader||!shader.isSupported||ShaderUtil.ShaderHasError(shader))throw new Exception("Battlefield shader missing or invalid");
        int count=0,points=0;
        var sections=Fenghuo.Game.SceneBuilder.BattlefieldScenes.Names;
        foreach(string section in sections){
            int meshes=0;
            bool ground=false;
            foreach(string path in AssetDatabase.GetDependencies(Fenghuo.Game.SceneBuilder.BattlefieldScenes.AssetPath(section))){
                if(!path.StartsWith("Assets/Maps/"+section+"/")||!path.EndsWith(".asset"))continue;
                var mesh=AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if(!mesh)continue;
                var mat=AssetDatabase.LoadAssetAtPath<Material>(path.Replace(".asset",".mat"));
                if(!mat||mat.shader!=shader)throw new Exception("Missing campaign material "+path);
                int mode=Mathf.RoundToInt(mat.GetFloat("_Mode"));
                count++;meshes++;
                // Check the imported surfaces, rather than the dormant legacy Pass meshes.
                if(section=="Qinglan"&&mode==15&&mesh.bounds.max.y>.596f)points+=mesh.vertexCount;
                if(mode==14||mode==15){
                    if(mode==14&&!mat.GetTexture("_Loam"))throw new Exception("Missing soil relief "+path);
                    var bounds=mesh.bounds;
                    float station=section switch {"Qinglan"=>-45,"YunjinPass"=>5,"Sanyin"=>34,_=>88};
                    if(bounds.min.x<-14.99f&&bounds.max.x>14.99f&&bounds.min.z<station&&bounds.max.z>station
                        &&Mathf.Abs(bounds.max.y-.6f)<.005f)ground=true;
                }
                if(mesh.name.StartsWith("Camp"))throw new Exception("Retired camp mesh still linked: "+path);
                if(mode==12)continue; // grass blades are not solid obstacles
                foreach(var v in mesh.vertices){
                    if(v.y<.686f||v.y>4||v.z< -73.98f||v.z>95.3f)continue;
                    float x=Mathf.Abs(v.x);
                    if(x>26)continue;
                    bool blocked;
                    if(v.z<=10.81f)blocked=x<14.95f;
                    else if(v.z<19.1f)blocked=x<3.65f||Mathf.Abs(x-11)<1.15f;
                    else{
                        var p=new Vector2(x,v.z);
                        blocked=Vector2.Distance(p,new Vector2(21.55f,56.84f))>5.15f
                            &&Vector2.Distance(p,new Vector2(0,95.56f))>1.24f;
                        foreach(var fire in FieldNavigation.Fires){
                            if(Vector2.Distance(p,fire)<=2.07f||Vector2.Distance(p,fire+Vector2.up*40)<=2.07f)
                                blocked=false;
                        }
                    }
                    if(blocked)throw new Exception("Solid prop in walkable area "+mesh.name+" "+v);
                }
            }
            if(!ground||meshes==0)throw new Exception("Incomplete terrain "+section);
        }
        CampInstallation.CheckSavedYard();
        if(points<100*5*4)throw new Exception("Missing bridge planks");
        Debug.Log($"[Terrain] {count} imported meshes, one 32 m timber deck, open portals, three tent footprints, clear routes and eight wrecks");
        Fenghuo.Game.Presentation.CombatFeedbackChecks.Verify();
    }
    public static void VerifyFbxPipeline(){
        var shader=Shader.Find("Fenghuo/FactionPBR");
        if(!shader||!shader.isSupported)throw new Exception("Fenghuo/FactionPBR shader missing or unsupported");
        var baseMat=new Material(shader){enableInstancing=true};

        var weaponMat=new Material(shader){color=Color.red};
        var unitRoot=new GameObject("VatPipelineTestUnit");
        Mesh limbMesh=null,weaponMesh=null;
        AnimationClip idleClip=null,swingClip=null;
        FbxArmyImporter.VatBakeResult baked=default;
        try{
            var rootBone=new GameObject("Root").transform;
            rootBone.SetParent(unitRoot.transform,false);
            var hipBone=new GameObject("Hip").transform;
            hipBone.SetParent(rootBone,false);
            hipBone.localPosition=new Vector3(0f,0.9f,0f);
            var armBone=new GameObject("Arm").transform;
            armBone.SetParent(hipBone,false);
            armBone.localPosition=new Vector3(0f,0.5f,0f);

            // Attach a 3-joint Cape chain under Hip to verify SpringBoneChain auto-discovery & Verlet physics
            var cape0=new GameObject("Cape_0").transform;
            cape0.SetParent(hipBone,false);
            cape0.localPosition=new Vector3(0f,0.42f,-0.26f);
            var cape1=new GameObject("Cape_1").transform;
            cape1.SetParent(cape0,false);
            cape1.localPosition=new Vector3(0f,-0.32f,-0.02f);
            var cape2=new GameObject("Cape_2").transform;
            cape2.SetParent(cape1,false);
            cape2.localPosition=new Vector3(0f,-0.32f,-0.02f);

            // Construct procedural 3-bone SkinnedMeshRenderer (Root -> Hip -> Arm)
            var skinGo=new GameObject("BodyMesh");
            skinGo.transform.SetParent(unitRoot.transform,false);
            var smr=skinGo.AddComponent<SkinnedMeshRenderer>();

            limbMesh=new Mesh{name="TestSkinnedBody"};
            limbMesh.vertices=new[]{
                new Vector3(-0.15f,0f,0f), new Vector3(0.15f,0f,0f), new Vector3(0f,0.2f,0.12f),
                new Vector3(-0.16f,0.9f,0f), new Vector3(0.16f,0.9f,0f), new Vector3(0f,1.1f,0.14f),
                new Vector3(-0.08f,1.4f,0.75f), new Vector3(0.08f,1.4f,0.75f), new Vector3(0f,1.48f,0.85f)
            };
            limbMesh.uv=new Vector2[9];
            limbMesh.triangles=new[]{0,2,1, 3,5,4, 6,8,7, 0,3,1, 3,6,4};
            limbMesh.RecalculateNormals();
            limbMesh.boneWeights=new[]{
                new BoneWeight{boneIndex0=0,weight0=1f}, new BoneWeight{boneIndex0=0,weight0=1f}, new BoneWeight{boneIndex0=0,weight0=1f},
                new BoneWeight{boneIndex0=1,weight0=1f}, new BoneWeight{boneIndex0=1,weight0=1f}, new BoneWeight{boneIndex0=1,weight0=1f},
                new BoneWeight{boneIndex0=2,weight0=1f}, new BoneWeight{boneIndex0=2,weight0=1f}, new BoneWeight{boneIndex0=2,weight0=1f}
            };
            Matrix4x4 skinLocalToWorld=skinGo.transform.localToWorldMatrix;
            limbMesh.bindposes=new[]{
                rootBone.worldToLocalMatrix*skinLocalToWorld,
                hipBone.worldToLocalMatrix*skinLocalToWorld,
                armBone.worldToLocalMatrix*skinLocalToWorld
            };
            smr.bones=new[]{rootBone,hipBone,armBone};
            smr.rootBone=rootBone;
            smr.sharedMesh=limbMesh;
            smr.sharedMaterial=baseMat;

            // Attach rigid hand weapon under Arm bone to verify rigid weapon + skinned mesh merge
            var swordGo=new GameObject("HandWeapon");
            swordGo.transform.SetParent(armBone,false);
            swordGo.transform.localPosition=new Vector3(0f,0f,0.85f);
            weaponMesh=new Mesh{
                name="TestBlade",
                vertices=new[]{new Vector3(-0.03f,0f,0f),new Vector3(0.03f,0f,0f),new Vector3(0f,0.02f,0.65f)},
                uv=new Vector2[3],
                triangles=new[]{0,2,1}
            };
            weaponMesh.RecalculateNormals();
            swordGo.AddComponent<MeshFilter>().sharedMesh=weaponMesh;
            swordGo.AddComponent<MeshRenderer>().sharedMaterial=weaponMat;

            // Build keyframed Mecanim rotation AnimationClips via EditorCurveBinding
            static void SetRotationCurves(AnimationClip clip,string path,Quaternion q0,Quaternion qMid,Quaternion q1,float dur){
                float half=dur*0.5f;
                AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve(path,typeof(Transform),"m_LocalRotation.x"),
                    new AnimationCurve(new Keyframe(0f,q0.x),new Keyframe(half,qMid.x),new Keyframe(dur,q1.x)));
                AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve(path,typeof(Transform),"m_LocalRotation.y"),
                    new AnimationCurve(new Keyframe(0f,q0.y),new Keyframe(half,qMid.y),new Keyframe(dur,q1.y)));
                AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve(path,typeof(Transform),"m_LocalRotation.z"),
                    new AnimationCurve(new Keyframe(0f,q0.z),new Keyframe(half,qMid.z),new Keyframe(dur,q1.z)));
                AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve(path,typeof(Transform),"m_LocalRotation.w"),
                    new AnimationCurve(new Keyframe(0f,q0.w),new Keyframe(half,qMid.w),new Keyframe(dur,q1.w)));
                clip.EnsureQuaternionContinuity();
            }
            idleClip=new AnimationClip{name="TestIdle"};
            SetRotationCurves(idleClip,"Root/Hip/Arm",Quaternion.identity,Quaternion.identity,Quaternion.identity,0.5f);

            swingClip=new AnimationClip{name="TestSwing"};
            SetRotationCurves(swingClip,"Root/Hip/Arm",Quaternion.identity,Quaternion.Euler(82f,18f,0f),Quaternion.identity,1.0f);

            var idleIn=new FbxArmyImporter.VatClipInput{name="Idle",clip=idleClip,sampleFps=10,loop=true};
            var atkIn=new FbxArmyImporter.VatClipInput{name="Attack",clip=swingClip,sampleFps=10,loop=false};
            baked=FbxArmyImporter.BakeSkinnedHierarchyToVat(unitRoot,idleIn,idleIn,atkIn,atkIn,baseMat);

            if(!baked.bakedBaseMesh||baked.bakedBaseMesh.vertexCount!=12)
                throw new Exception($"Unexpected VAT merged vertex count: {baked.bakedBaseMesh?.vertexCount}");
            if(baked.bakedBaseMesh.subMeshCount!=2||baked.subMaterials.Length!=2||
               baked.bakedBaseMesh.GetTriangles(1).Length!=3||baked.subMaterials[1].color!=Color.red||
               baked.subMaterials[1].GetTexture("_VatPos")!=baked.posTex)
                throw new Exception("Character / weapon VAT surface binding mismatch");
            int expectedFrames=(int)(baked.idleClip.y+baked.runClip.y+baked.attackClip.y+baked.deathClip.y);
            if(!baked.posTex||baked.posTex.width!=12||baked.posTex.height!=expectedFrames)
                throw new Exception($"Invalid VAT posTex dimensions: {baked.posTex?.width}x{baked.posTex?.height} vs 12x{expectedFrames}");
            if(!baked.normTex||baked.normTex.width!=12||baked.normTex.height!=expectedFrames)
                throw new Exception($"Invalid VAT normTex dimensions: {baked.normTex?.width}x{baked.normTex?.height}");
            if(!baked.vatMaterial||!baked.vatMaterial.enableInstancing||baked.vatMaterial.GetFloat("_UseVAT")<0.5f)
                throw new Exception("VAT material instancing or _UseVAT not configured");

            int atkStart=(int)baked.attackClip.x;
            int atkMid=atkStart+((int)baked.attackClip.y)/2;
            Color cArm0=baked.posTex.GetPixel(8,atkStart);
            Color cArmMid=baked.posTex.GetPixel(8,atkMid);
            float armDisp=Vector3.Distance(new Vector3(cArm0.r,cArm0.g,cArm0.b),new Vector3(cArmMid.r,cArmMid.g,cArmMid.b));
            if(armDisp<=0.1f)throw new Exception($"VAT skeletal displacement too small: {armDisp:F4}m (expected > 0.1m)");

            Color cSword0=baked.posTex.GetPixel(11,atkStart);
            Color cSwordMid=baked.posTex.GetPixel(11,atkMid);
            float swordDisp=Vector3.Distance(new Vector3(cSword0.r,cSword0.g,cSword0.b),new Vector3(cSwordMid.r,cSwordMid.g,cSwordMid.b));
            if(swordDisp<=armDisp)throw new Exception($"Merged hand-weapon tip did not swing further than arm: {swordDisp:F4}m <= {armDisp:F4}m");

            // Verify SpringBoneChain auto-attachment, wind response & spherical torso anti-penetration
            int attached=Fenghuo.Game.Presentation.SpringBoneChain.AttachAutoChains(unitRoot.transform,hipBone,0.22f);
            if(attached!=1)throw new Exception($"Expected 1 auto-attached SpringBoneChain, got {attached}");
            var chain=cape0.GetComponent<Fenghuo.Game.Presentation.SpringBoneChain>();
            Vector3 capeBefore=cape2.position;
            for(int step=0;step<12;step++)chain.StepPhysics(1f/60f,new Vector3(0f,0f,-8f));
            float capeMove=Vector3.Distance(capeBefore,cape2.position);
            if(float.IsNaN(capeMove)||capeMove<0.02f)throw new Exception($"SpringBoneChain did not respond to wind: {capeMove}");
            if(Vector3.Distance(cape1.position,hipBone.position)<0.21f)throw new Exception("SpringBoneChain penetrated torso sphere");

            // Verify DynamicBowstring 3-point LineRenderer draw & damped release recoil
            var bowGo=new GameObject("TestRecurveBow");
            bowGo.transform.SetParent(unitRoot.transform,false);
            var bowstring=bowGo.AddComponent<Fenghuo.Game.Presentation.DynamicBowstring>();
            bowstring.Configure(bowGo.transform,null,new Vector3(0f,0.6f,-0.08f),new Vector3(0f,-0.6f,-0.08f));
            bowstring.drawHandBone=armBone;
            bowstring.drawWeight=1f;
            bowstring.StepBowstring(1f/60f);
            var lr=bowGo.GetComponent<LineRenderer>();
            if(lr.positionCount!=3||(lr.GetPosition(1)-armBone.position).magnitude>1e-3f)
                throw new Exception("DynamicBowstring nock point did not track draw hand");
            bowstring.drawWeight=0f;
            bowstring.StepBowstring(1f/60f);
            if(float.IsNaN(lr.GetPosition(1).z))throw new Exception("DynamicBowstring release produced NaN");

            Debug.Log("[FBXPipeline] Verified VAT skeletal baker, faction PBR shader, bowstring & spring-bone physics");
        }finally{
            if(baked.bakedBaseMesh)UnityEngine.Object.DestroyImmediate(baked.bakedBaseMesh);
            if(baked.posTex)UnityEngine.Object.DestroyImmediate(baked.posTex);
            if(baked.normTex)UnityEngine.Object.DestroyImmediate(baked.normTex);
            if(baked.subMaterials!=null)foreach(var m in baked.subMaterials)if(m)UnityEngine.Object.DestroyImmediate(m);
            UnityEngine.Object.DestroyImmediate(weaponMat);
            if(idleClip)UnityEngine.Object.DestroyImmediate(idleClip);
            if(swingClip)UnityEngine.Object.DestroyImmediate(swingClip);
            if(limbMesh)UnityEngine.Object.DestroyImmediate(limbMesh);
            if(weaponMesh)UnityEngine.Object.DestroyImmediate(weaponMesh);
            if(baseMat)UnityEngine.Object.DestroyImmediate(baseMat);
            if(unitRoot)UnityEngine.Object.DestroyImmediate(unitRoot);
        }
    }

    static void VerifyWeapons(){
        int tests=0;
        void Check(bool ok,string name){if(!ok)throw new Exception(name);tests++;}
        Vector3 bodyLow=new(0,.44f,1.11f),bodyHigh=new(0,1.43f,1.11f);
        var hand=CombatMotion.Weapon(0,false,0);
        var raised=CombatMotion.Weapon(0,true,0);
        var end=CombatMotion.Weapon(0,true,1);
        var grip=CombatMotion.Weapon(0,false,1);
        Check(!CombatMotion.Swept(hand,raised,hand,raised,bodyLow,bodyHigh,.31f,out _),"resting blade");
        Check(CombatMotion.Swept(hand,raised,grip,end,bodyLow,bodyHigh,.31f,out _),"blade hit");
        Check(!CombatMotion.Swept(hand,raised,grip,end,bodyLow+Vector3.left,bodyHigh+Vector3.left,.31f,out _),"blade misses flank");
        var shaft=CombatMotion.Weapon(1,false,1);
        var point=CombatMotion.Weapon(1,true,1);
        Check(CombatMotion.Swept(shaft,point,shaft,point,bodyLow+Vector3.forward*1.3f,bodyHigh+Vector3.forward*1.3f,.31f,out _),"pike thrust");
        Check(!CombatMotion.Swept(shaft,point,shaft,point,bodyLow+Vector3.forward*3,bodyHigh+Vector3.forward*3,.31f,out _),"pike misses");
        Vector3 a=new(0,1,0),b=new(0,1,2.15f);
        Check(CombatMotion.Swept(a,a,b,b,bodyLow,bodyHigh,.24f,out _),"arrow through torso");
        Check(!CombatMotion.Swept(a+Vector3.up,a+Vector3.up,b+Vector3.up,b+Vector3.up,bodyLow,bodyHigh,.24f,out _),"arrow overhead");
        Check(CombatMotion.DistanceSquared(a,b,bodyLow,bodyHigh,out _)<.0001f,"crossing weapons");
        Check(CombatMotion.DistanceSquared(a,b,a+Vector3.right,b+Vector3.right,out _)> .99f,"parallel weapons");
        Debug.Log($"[Combat] Passed {tests} weapon geometry checks");
    }
}
