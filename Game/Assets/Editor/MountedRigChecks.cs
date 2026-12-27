using System;
using Fenghuo.Game.Core;
using Fenghuo.Game.Presentation;
using UnityEngine;
using Object = UnityEngine.Object;

public static class MountedRigChecks
{
    static GameObject Child(string name, Transform parent, Vector3 at)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = at;
        return go;
    }

    static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException("[MountedRigChecks] " + reason);
    }

    // In-memory edit-mode test. Does not overwrite the user's model catalog.
    public static void Verify()
    {
        var catalog = ScriptableObject.CreateInstance<ExternalModelCatalog>();
        var owner = new GameObject("MountedRigChecks");
        try
        {
            Check(!HeroRigController.SpawnMountedHero(catalog, Color.red), "Missing models did not fall back");
            catalog.warhorsePrefab = Child("Horse", owner.transform, Vector3.zero);
            Child("Saddle", catalog.warhorsePrefab.transform, new Vector3(0, 1.56f, -0.1f));
            catalog.marshalPrefab = Child("Commander", owner.transform, Vector3.zero);
            var hips = Child("Hips", catalog.marshalPrefab.transform, Vector3.up * 0.9f);
            Child("RightHand", hips.transform, new Vector3(0.28f, 0.4f, 0.2f));
            catalog.lancePrefab = Child("Lance", owner.transform, Vector3.zero);
            Child("WeaponTip", catalog.lancePrefab.transform, Vector3.forward * 2.8f);
            Child("BladeBase", catalog.lancePrefab.transform, Vector3.forward * 2.1f);

            var rig = HeroRigController.SpawnMountedHero(catalog, Color.yellow, false, owner.transform);
            Check(rig && rig.HasMountedWeapon, "No mounted lance");
            var saddle = rig.horseInstance.transform.Find("Saddle");
            var pelvis = rig.riderInstance.transform.Find("Hips");
            var hand = pelvis.Find("RightHand");
            Check(rig.riderInstance.transform.parent == saddle && rig.rightWeaponInstance.transform.parent == hand,
                "Saddle or hand binding failed");
            var at = new Vector3(2, 0.63f, -8);
            rig.DrivePose(at, 180f, 1.25f, 0.85f, 1f, 0f);
            rig.FinishPose();
            Check((pelvis.position - saddle.position).sqrMagnitude < 0.000001f, "Pelvis slipped off saddle");
            var tip = rig.WeaponTipWorld;
            Check(Mathf.Abs((tip - rig.WeaponBaseWorld).magnitude - 0.875f) < 0.001f, "Blade scale mismatch");
            Check(tip.z < hand.position.z && tip.y < hand.position.y, "Thrust is facing away");
            hand.position += Vector3.right * 0.3f;
            rig.FinishPose();
            Check((tip + Vector3.right * 0.3f - rig.WeaponTipWorld).sqrMagnitude < 0.000001f,
                "Weapon did not follow the updated hand bone");

            rig.DriveFall(at, 180f, 1.25f, 1f);
            var corpse = rig.riderInstance.transform.position;
            Check(rig.riderInstance.transform.parent == rig.transform && corpse.y < at.y + 0.5f,
                "Rider did not slide off saddle");
            rig.DriveFall(at, 180f, 1.25f, 1f);
            Check((corpse - rig.riderInstance.transform.position).sqrMagnitude < 0.000001f, "Fallen pose drifts");
            rig.Release();
            Check(!rig || !rig.gameObject.activeSelf, "Expired rider still active");

            // With no authored marker, the tip must follow a rotated child mesh.
            catalog.lancePrefab = null;
            catalog.pikeWeaponPrefab = Child("Pike", owner.transform, Vector3.zero);
            var shaft = GameObject.CreatePrimitive(PrimitiveType.Cube);
            shaft.transform.SetParent(catalog.pikeWeaponPrefab.transform, false);
            shaft.transform.localScale = new Vector3(0.03f, 3f, 0.03f);
            shaft.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            shaft.transform.localPosition = Vector3.forward;
            rig = HeroRigController.SpawnMountedHero(catalog, Color.blue, false, owner.transform);
            Check(rig.HasMountedWeapon && Mathf.Abs((rig.WeaponTipWorld -
                rig.rightWeaponInstance.transform.position).magnitude - 2.5f) < 0.001f, "Unmarked pike bounds");
            Debug.Log("[MountedRigChecks] PASS | fallback, saddle, hand, lance, rotated pike, fall, disposal");
        }
        finally
        {
            Object.DestroyImmediate(owner);
            Object.DestroyImmediate(catalog);
        }
        var shipped=ExternalModelCatalog.LoadDefault();
        if(shipped&&shipped.marshalPrefab&&shipped.marshalPrefab.GetComponent<MountedBodyRig>())
            MarshalBody.Verify();
    }
}
