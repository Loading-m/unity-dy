using UnityEngine;

namespace Fenghuo.Game.Presentation
{
    // Independent from the commander's rig. Missing slots do not borrow court
    // attire, another country's colours or a fallback humanoid.
    public sealed class MountedPikes : ScriptableObject
    {
        public const string ResourcePath="Siege/MountedPikes";
        [Header("骑兵及护骑 · 各国长枪兵整装上马")]
        [InspectorName("齐国轻骑")] public MountedBodyRig qi;
        [InspectorName("楚国轻骑")] public MountedBodyRig chu;
        [InspectorName("燕国轻骑")] public MountedBodyRig yan;
        [InspectorName("赵国轻骑")] public MountedBodyRig zhao;

        public MountedBodyRig Choose(int nation) => nation switch {
            0=>qi, 1=>chu, 2=>yan, 3=>zhao, _=>null
        };

        static MountedPikes active;
        static bool loaded;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Clear(){ active=null;loaded=false; }

        public static MountedBodyRig Resolve(int nation)
        {
            if(nation<0||nation>3)return null;
            if(!loaded||!Application.isPlaying){
                active=Resources.Load<MountedPikes>(ResourcePath);
                loaded=true;
            }
            return active?active.Choose(nation):null;
        }
    }
}
