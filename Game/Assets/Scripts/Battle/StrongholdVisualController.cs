using System.Collections.Generic;
using UnityEngine;
using Fenghuo.Game.Network;

namespace Fenghuo.Game.Battle
{
    /// <summary>
    /// Controls visual state of the 4 siege stages:
    /// 1. 青岚渡 (Main Bridge)  2. 云津关 (Crimson Gate)
    /// 3. 三印台 (3 Blazing Bronze Braziers)  4. 王旗台 (Imperial Hall & Royal Banner)
    /// Triggers gate collapse, flag color swaps, and battle feedback.
    /// </summary>
    public sealed class StrongholdVisualController : MonoBehaviour
    {
        private readonly Dictionary<string, GameObject> _strongholdNodes = new();

        public void RegisterStrongholdNode(string id, GameObject node)
        {
            _strongholdNodes[id] = node;
        }

        public void ApplySnapshot(UnityBattleSnapshot snapshot)
        {
            if (snapshot?.strongholds == null) return;

            foreach (var sh in snapshot.strongholds)
            {
                if (_strongholdNodes.TryGetValue(sh.id, out var go) && go != null)
                {
                    if (sh.id == "yunjinguan" && go.name == "Doors") { go.SetActive(sh.status != "Breached"); continue; }
                    if (sh.status == "Breached")
                    {
                        // Animate gate / brazier lowered when breached
                        go.transform.localScale = Vector3.Lerp(go.transform.localScale, new Vector3(1f, 0.25f, 1f), Time.deltaTime * 4f);
                    }
                    else
                    {
                        go.transform.localScale = Vector3.Lerp(go.transform.localScale, Vector3.one, Time.deltaTime * 4f);
                    }
                }
            }
        }
    }
}
