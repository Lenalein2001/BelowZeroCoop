using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace BelowZeroMods;

// Original, door-mounted hardware. Coordinates below are millimetres in the
// closed prefab's frame. All parts move with the hinge. No physics or save IDs.
internal static class LockerTrim
{
    internal const string MountName = "Sorting terminal";
    private static Mesh glass;
    private static Material black;
    private static readonly Dictionary<TechType, Sprite> Symbols = new();

    // The wall label projects farther than the door. Keep the screen in front
    // of it and of the standing locker's central latch.
    internal static Vector3 DisplayPosition(bool tall) =>
        tall ? new Vector3(0, 1.10f, .31f) : new Vector3(0, .01f, .383f);

    internal static MeshRenderer Mount(Transform unit, Transform door, bool tall)
    {
        if (!black)
        {
            var shader = Shader.Find("MarmosetUBER");
            if (!shader || !shader.isSupported) return null;
            black = new Material(shader) { name = "Black locker glass", color = LockerUI.RGB("07090B"),
                hideFlags = HideFlags.HideAndDontSave };
            black.EnableKeyword("_ZWRITE_ON");
            black.SetFloat("_Shininess", 6f);
            black.SetFloat("_SpecInt", .14f);
        }
        if (!glass) glass = new Shell().Bake();
        var node = new GameObject(MountName, typeof(MeshFilter), typeof(MeshRenderer));
        node.layer = door.gameObject.layer;
        node.transform.SetParent(unit, false);
        node.transform.localPosition = DisplayPosition(tall);
        node.transform.localScale = Vector3.one * .001f;
        node.transform.SetParent(door, true);
        node.GetComponent<MeshFilter>().sharedMesh = glass;
        var renderer = node.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = black;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = true;
        // Use the same interior lighting and power transitions as this door.
        var body = door.GetComponent<MeshRenderer>();
        foreach (var sky in unit.GetComponentsInChildren<SkyApplier>(true))
        {
            if (sky.renderers == null || System.Array.IndexOf(sky.renderers, body) < 0) continue;
            System.Array.Resize(ref sky.renderers, sky.renderers.Length + 1);
            sky.renderers[sky.renderers.Length - 1] = renderer;
            if (sky.InspectorSkyApplied) sky.InspectorSkyApplied.ApplyFast(renderer, 0);
            break;
        }
        return renderer;
    }

    // Draw the route symbols once, independently of the workshop artwork.
    // The same masks work for the door and the colour editor.
    internal static Sprite Symbol(TechType recipe)
    {
        if (recipe == Workshop.StandingTarget) recipe = Workshop.Target;
        if (recipe == Workshop.StandingSorter) recipe = Workshop.Sorter;
        if (Symbols.TryGetValue(recipe, out var sprite) && sprite) return sprite;
        const int size = 128;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
            { name = "Locker route", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        var pixels = new Color32[size*size];
        void Stroke(int x, int y, int endX, int endY)
        {
            var start = new Vector2(x,y);
            var line = new Vector2(endX-x,endY-y);
            for (int j = Mathf.Max(0, Mathf.Min(y,endY)-7); j <= Mathf.Min(size-1, Mathf.Max(y,endY)+7); j++)
            for (int i = Mathf.Max(0, Mathf.Min(x,endX)-7); i <= Mathf.Min(size-1, Mathf.Max(x,endX)+7); i++)
            {
                var point = new Vector2(i,j)-start;
                var closest = line*Mathf.Clamp01(Vector2.Dot(point,line)/line.sqrMagnitude);
                float alpha = Mathf.Clamp01(6.5f-(point-closest).magnitude);
                int index = j*size+i;
                if (alpha*255 > pixels[index].a) pixels[index] = new Color(1,1,1,alpha);
            }
        }
        if (recipe == Workshop.Sorter)
        {
            Stroke(64,12,64,111);
            Stroke(46,93,64,111);
            Stroke(82,93,64,111);
            foreach (int side in new[] {-1,1})
            {
                int end = 64+side*48;
                Stroke(64,35,end,78);
                Stroke(end,78,end,54);
                Stroke(end,78,end-side*24,78);
            }
        }
        else
        {
            Stroke(64,111,64,48);
            Stroke(38,74,64,48);
            Stroke(90,74,64,48);
            Stroke(15,43,15,20);
            Stroke(15,20,113,20);
            Stroke(113,20,113,43);
            if (recipe == Workshop.Unloader)
            {
                Stroke(22,80,22,106);
                Stroke(106,80,106,106);
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply(true,false);
        sprite = Sprite.Create(texture, new Rect(0,0,size,size), new Vector2(.5f,.5f));
        sprite.hideFlags = HideFlags.HideAndDontSave;
        Symbols[recipe] = sprite;
        return sprite;
    }

    // The skirt reaches the door behind the label. The canvas sits two
    // millimetres in front of this rounded face to avoid depth flicker.
    private sealed class Shell
    {
        private readonly List<Vector3> points = new();
        private readonly List<int> indices = new();
        private const int Corners = 5, N = 4 * Corners;

        internal Mesh Bake()
        {
            const float w = 570, h = 1205, radius = 47, back = -85, front = -2, b = 5;
            for (int ring = 0; ring < 4; ++ring)
            {
                float inset = ring == 3 ? b : ring == 2 ? .29f*b : 0f;
                float z = ring == 0 ? back : ring == 1 ? front-b : ring == 2 ? front-.29f*b : front;
                for (int i = 0; i < N; ++i)
                {
                    int q = i/Corners;
                    float a = (q + (float)(i%Corners)/(Corners-1))*Mathf.PI*.5f;
                    float u = (q == 0 || q == 3 ? 1 : -1)*(w*.5f-radius) + Mathf.Cos(a)*(radius-inset);
                    float v = (q < 2 ? 1 : -1)*(h*.5f-radius) + Mathf.Sin(a)*(radius-inset);
                    points.Add(new Vector3(u,v,z));
                }
                if (ring == 0) continue;
                for (int i = 0; i < N; ++i)
                {
                    int j = (ring-1)*N;
                    int l = j+i, r = j+(i+1)%N;
                    indices.Add(l); indices.Add(r); indices.Add(r+N);
                    indices.Add(l); indices.Add(r+N); indices.Add(l+N);
                }
            }
            int center = points.Count;
            points.Add(new Vector3(0,0,front));
            for (int i = 0; i < N; ++i)
            {
                indices.Add(center);
                indices.Add(center-N+i);
                indices.Add(center-N+(i+1)%N);
            }
            var mesh = new Mesh { name = "Locker screen", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(points);
            mesh.SetTriangles(indices,0,false);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
