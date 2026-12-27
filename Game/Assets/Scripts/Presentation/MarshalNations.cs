using Fenghuo.Game.Core;
using UnityEngine;

namespace Fenghuo.Game.Presentation
{
    // Only the human rig changes. Horse, lance, reins, stats and user-scale
    // controls still belong to the active battle and its external catalog.
    public sealed class MarshalNations : ScriptableObject
    {
        public const string ResourcePath = "Siege/MarshalNations";
        [Header("主将与殿前守将 · 赵国沿用外部模型目录中的银发金甲主将")]
        [InspectorName("齐国主将")] public MountedBodyRig qi;
        [InspectorName("楚国主将")] public MountedBodyRig chu;
        [InspectorName("燕国主将")] public MountedBodyRig yan;

        public MountedBodyRig Choose(int nation, MountedBodyRig original)
        {
            switch (nation)
            {
                case 0: return qi;
                case 1: return chu;
                case 2: return yan;
                case 3: return original;
                default: return null;
            }
        }

        static MarshalNations active;
        static bool loaded;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Clear()
        {
            active = null;
            loaded = false;
        }

        public static MountedBodyRig Resolve(ExternalModelCatalog catalog, int nation)
        {
            if (!catalog || !catalog.marshalPrefab || nation < 0 || nation > 3 ||
                !catalog.marshalPrefab.TryGetComponent(out MountedBodyRig original)) return null;
            if (!loaded || !Application.isPlaying)
            {
                active = Resources.Load<MarshalNations>(ResourcePath);
                loaded = true;
            }
            // Missing outfits must not silently substitute a different country's commander.
            return active ? active.Choose(nation, original) : null;
        }
    }
}
