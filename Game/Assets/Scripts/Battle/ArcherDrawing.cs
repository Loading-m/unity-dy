using UnityEngine;
using UnityEngine.Rendering;

namespace Fenghuo.Game.Battle
{
    public sealed partial class LegionFormationSystem
    {
        ArcherEquipment archery;
        readonly Matrix4x4[] shafts=new Matrix4x4[Capacity];
        MaterialPropertyBlock drawProps;
        int arrowCount;
        void EquipArchers(){
            drawProps=new MaterialPropertyBlock();
            archery=Resources.Load<ArcherEquipment>("Siege/ArcherEquipment");
            if(!archery||!archery.Ready) throw new System.InvalidOperationException("Install the independent archery kit");
            Debug.Log($"[ArcherKit] bow={archery.bow.name} shaft={archery.arrow.name} quiver={archery.quiver.name} instanced=True");
        }
        // The two points come from the same worn bow and posed fingers as the vertex atlas.
        Vector3 NockAt(in Fighter s,float time,bool tip=false)=>
            At(s,Infantry(s.nation,2).Contact(time,tip));
        void ArrowVisual(Vector3 tail,Vector3 axis,int kind,bool flying,int phase=0){
            if(arrowCount==Capacity)FlushArrows();
            shafts[arrowCount++]=Matrix4x4.TRS(tail,Quaternion.LookRotation(axis),Vector3.one);
            if(flying)show.ArrowModel(tail,axis,kind,true,true,Mathf.Repeat(phase*.618034f,1));
        }
        void FlushArrows(){
            if(arrowCount==0)return;
            drawProps.SetFloat("_Gear",3);
            Graphics.DrawMeshInstanced(archery.arrow,0,archery.material,shafts,arrowCount,drawProps,ShadowCastingMode.Off,true);
            arrowCount=0;
        }
    }
}
