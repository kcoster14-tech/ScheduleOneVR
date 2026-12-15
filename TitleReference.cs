using System;
using UnityEngine;
using Object = UnityEngine.Object;
using static ScheduleOneVR.VRCameraRig;

namespace ScheduleOneVR
{
    // Entirely independent of Canvas, EventSystem and UI material availability.
    internal sealed class TitleReference
    {
        internal const int Layer = 30;
        internal const int Mask = 1 << Layer;
        GameObject cube, lamp;
        Material finish;
        Renderer renderer;
        bool reported;

        internal void Open(Vector3 origin, Quaternion facing)
        {
            try
            {
                cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.name = "ScheduleOneVR title reference";
                cube.layer = Layer;
                var collider = cube.GetComponent<Collider>();
                if (collider) { collider.enabled = false; Object.Destroy(collider); }
                cube.transform.localScale = Vector3.one * .15f;
                cube.transform.SetPositionAndRotation(origin + facing * new Vector3(0, .84f, 1.65f),
                    facing * Quaternion.Euler(21f, 33f, 8f));
                renderer = cube.GetComponent<Renderer>();
                lamp = new GameObject("ScheduleOneVR title light");
                lamp.layer = Layer;
                lamp.transform.position = origin + facing * new Vector3(-.38f, 1.12f, 1.07f);
                var light = lamp.AddComponent<Light>();
                light.type = LightType.Point;
                light.cullingMask = Mask;
                light.color = Color.white;
                light.range = 2.5f;
                light.intensity = 4f;
                // Reuse the primitive's own shader. Never mutate its shared asset.
                if (Alive(renderer) && Alive(renderer.sharedMaterial))
                {
                    finish = new Material(renderer.sharedMaterial);
                    var orange = new Color(1f, .44f, .055f, 1f);
                    if (finish.HasProperty("_BaseColor")) finish.SetColor("_BaseColor", orange);
                    if (finish.HasProperty("_Color")) finish.SetColor("_Color", orange);
                    renderer.sharedMaterial = finish;
                }
            }
            catch (Exception e) { Game.Log("Title reference setup incomplete: " + e.Message); }
        }

        internal void Report(Camera camera)
        {
            if (reported || !Alive(cube)) return;
            reported = true;
            try
            {
                var p = camera.WorldToViewportPoint(cube.transform.position);
                Game.Info($"Title cube viewport=({p.x:F2},{p.y:F2}), depth={p.z:F2}m, renderer={Alive(renderer) && renderer.enabled}, mask={(camera.cullingMask & Mask) != 0}.");
            }
            catch (Exception e) { Game.Log("Title cube projection unavailable: " + e.Message); }
        }

        internal void Close()
        {
            if (Alive(lamp)) { lamp.SetActive(false); Object.Destroy(lamp); }
            if (Alive(cube)) { cube.SetActive(false); Object.Destroy(cube); }
            if (Alive(finish)) Object.Destroy(finish);
            lamp = cube = null;
            finish = null;
            renderer = null;
            reported = false;
        }
    }
}
