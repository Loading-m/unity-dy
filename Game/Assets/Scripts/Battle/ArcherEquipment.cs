using UnityEngine;

namespace Fenghuo.Game.Battle
{
    // Court bodies are authored with a fixed hand pose. VAT archers instead bake
    // their own weapon transforms into animation frames and must not be dressed twice.
    public sealed class ArcherEquipment : ScriptableObject
    {
        [InspectorName("独立反曲角弓")] public Mesh bow;
        [InspectorName("独立冷箭（尾扣为原点）")] public Mesh arrow;
        [InspectorName("独立箭袋")] public Mesh quiver;
        [InspectorName("实时弦段")] public Mesh stringSegment;
        [InspectorName("弓箭共用材质")] public Material material;
        public bool Ready => bow && arrow && quiver && stringSegment && material && material.enableInstancing;
    }
}
