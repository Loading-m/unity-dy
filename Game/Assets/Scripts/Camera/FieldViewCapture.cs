using UnityEngine;

namespace Fenghuo.Game.CameraRig
{
    // Attached to the actual portrait camera, which may be separate from
    // the game's controller. Only the built-in camera image reaches this tap.
    [DisallowMultipleComponent]
    public sealed class FieldViewCapture : MonoBehaviour
    {
        internal PortraitCameraRig owner;
        void OnRenderImage(RenderTexture source,RenderTexture destination)
        {
            if(owner&&owner.isActiveAndEnabled)owner.SaveAngle(source);
            Graphics.Blit(source,destination);
        }
    }
}
