using UnityEngine;
using Fenghuo.Game.Network;

namespace Fenghuo.Game.UI
{
    /// <summary>
    /// Synchronizes two native uGUI + TextMeshPro layouts from the same BattleSnapshot:
    /// - Mobile 9:16 (1080x1920): Top 8% stage/timer, 12% four nations, 45% main battle,
    ///   12% rotating merit/reports, 8% command bar, 15% bottom safe clearance for Douyin chat/gifts,
    ///   and right-margin clearance for Douyin interactive buttons.
    /// - Desktop 16:9 (1920x1080): Left/Right sidebars for permanent/season/match leaderboards
    ///   & diplomacy panel, wide central battlefield, bottom command & scrolling battle ticker.
    /// </summary>
    public sealed class DualLayoutUIManager : MonoBehaviour
    {
        [SerializeField] private GameObject portraitHudRoot;
        [SerializeField] private GameObject landscapeHudRoot;
        [SerializeField] private GameObject safeZoneOverlay;

        private const bool PortraitOnly = true;

        public void ApplySnapshot(UnityBattleSnapshot snapshot)
        {
            if (snapshot?.camera == null) return;

            bool showPortrait = PortraitOnly;
            bool showLandscape = !PortraitOnly;

            if (portraitHudRoot != null) portraitHudRoot.SetActive(showPortrait);
            if (landscapeHudRoot != null) landscapeHudRoot.SetActive(showLandscape);
            if (safeZoneOverlay != null) safeZoneOverlay.SetActive(snapshot.camera.showSafeZones);
        }
    }
}
