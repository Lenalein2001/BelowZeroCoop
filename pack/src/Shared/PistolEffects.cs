using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace BelowZeroMods;

// Presentation only. Never spawn the donor's grab lines, colliders or damage scripts.
internal sealed class PistolEffects : MonoBehaviour
{
    private static FMODAsset weld;
    private static bool loading;
    private static Material glowMaterial, beamMaterial;
    private static Sprite halo, plasma;
    private LineRenderer line;
    private int aimedFrame;
    private FMOD_CustomEmitter sound;
    private float burstAt, diameter;
    private bool bursting;
    internal byte Mode { get; private set; }

    internal static void Prepare()
    {
        if (!weld && !loading) UWE.CoroutineHost.StartCoroutine(LoadSound());
    }

    // The original uses the repair tool loop. Read only the BZ event reference.
    private static IEnumerator LoadSound()
    {
        loading = true;
        try
        {
            var request = CraftData.GetPrefabForTechTypeAsync(TechType.Welder);
            yield return request;
            var prefab = request.GetResult();
            if (prefab && prefab.TryGetComponent<Welder>(out var tool) && tool.weldSound)
                weld = tool.weldSound.asset;
        }
        finally { loading = false; }
    }

    private static Color Tint(byte mode) => mode switch
    {
        TechPistol.Big => new Color(.16f, 1, .24f),
        TechPistol.Small => new Color(1, .18f, .06f),
        _ => new Color(.08f, .65f, 1)
    };

    // Draw after the BZ ocean's transparent pass. Its surface can otherwise
    // cut a hole through a beam in midair. Keep normal depth testing for walls.
    private static bool Ready()
    {
        if (glowMaterial && beamMaterial && halo && plasma) return true;
        var shader = Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default");
        if (!shader) return false;
        glowMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave, renderQueue = 3990 };
        var stripe = new Texture2D(4, 64, TextureFormat.RGBA32, false)
            { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        for (int y = 0; y < stripe.height; y++)
        {
            float f = (y + .5f) / 32 - 1;
            float alpha = Mathf.Pow(1 - f * f, 3);
            for (int x = 0; x < stripe.width; x++) stripe.SetPixel(x, y, new Color(1, 1, 1, alpha));
        }
        stripe.Apply(false, true);
        beamMaterial = new Material(glowMaterial) { mainTexture = stripe, hideFlags = HideFlags.HideAndDontSave };
        const int size = 64;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = (x + .5f) / 32 - 1, dy = (y + .5f) / 32 - 1;
                float falloff = Mathf.Clamp01(1 - dx * dx - dy * dy);
                texture.SetPixel(x, y, new Color(1, 1, 1, falloff * falloff));
            }
        texture.Apply(false, true);
        halo = Sprite.Create(texture, new Rect(0, 0, size, size), Vector2.one * .5f, size, 0, SpriteMeshType.FullRect);
        halo.hideFlags = HideFlags.HideAndDontSave;
        plasma = MakeShell();
        return true;
    }

    // A bright rim keeps the edge of the shot visible against sky and snow.
    private static Sprite MakeShell()
    {
        const int size = 96;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = (x + .5f) / 48 - 1, dy = (y + .5f) / 48 - 1;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float disk = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.46f, .58f, r));
                float haze = Mathf.Max(0, 1 - r);
                float rim = Mathf.Clamp01(1 - Mathf.Abs(r - .46f) * 24);
                Color c = Color.Lerp(new Color(.1f, .42f, 1), new Color(.44f, .98f, 1), rim);
                c.a = Mathf.Clamp01(disk + 1.6f * haze * haze);
                texture.SetPixel(x, y, c);
            }
        texture.Apply(false, true);
        var shell = Sprite.Create(texture, new Rect(0, 0, size, size), Vector2.one * .5f, size, 0, SpriteMeshType.FullRect);
        shell.hideFlags = HideFlags.HideAndDontSave;
        return shell;
    }

    private static SpriteRenderer Glow(Transform parent, Color tint, float size, Sprite sprite = null)
    {
        var glow = new GameObject("Plasma").AddComponent<SpriteRenderer>();
        glow.transform.SetParent(parent, false);
        glow.transform.localScale = Vector3.one * size;
        glow.sprite = sprite ? sprite : halo;
        glow.sharedMaterial = glowMaterial;
        glow.color = tint;
        return glow;
    }

    internal static PistolEffects Beam(Transform muzzle, byte mode)
    {
        if (!Ready()) return null;
        Prepare();
        var effect = new GameObject("Tech Pistol beam").AddComponent<PistolEffects>();
        effect.Mode = mode;
        effect.transform.SetParent(muzzle, false);
        effect.line = effect.gameObject.AddComponent<LineRenderer>();
        effect.line.sharedMaterial = beamMaterial;
        effect.line.shadowCastingMode = ShadowCastingMode.Off;
        effect.line.receiveShadows = false;
        effect.line.useWorldSpace = true;
        effect.line.positionCount = 2;
        effect.line.sortingOrder = 10;
        effect.line.widthMultiplier = .052f;
        effect.line.startColor = effect.line.endColor = Tint(mode);
        Glow(effect.transform, Tint(mode), .16f);
        return effect;
    }

    internal void Aim(Vector3 muzzle, Vector3 target)
    {
        aimedFrame = Time.frameCount;
        transform.position = muzzle;
        line.SetPosition(0, muzzle);
        line.SetPosition(1, target);
        if (MainCamera.camera) transform.rotation = MainCamera.camera.transform.rotation;
        if (!sound && weld)
        {
            sound = gameObject.AddComponent<FMOD_CustomEmitter>();
            sound.followParent = true;
            sound.SetAsset(weld);
            sound.Play();
        }
    }

    // Physics drives the position. Rendering can be unavailable without
    // affecting whether the authoritative shot can hit something.
    internal static PistolEffects Orb(Vector3 origin, float strength, FMODAsset shot)
    {
        if (shot) Utils.PlayFMODAsset(shot, origin, 1f);
        if (!Ready()) return null;
        var orb = new GameObject("Tech Pistol plasma").AddComponent<PistolEffects>();
        orb.transform.position = origin;
        orb.diameter = PlasmaPath.Diameter(strength);
        Glow(orb.transform, Color.white, 1.6f, plasma);
        Glow(orb.transform, Color.white, .72f).sortingOrder = 1;
        orb.transform.localScale = Vector3.one * orb.diameter;
        return orb;
    }

    internal void Burst(Vector3 point)
    {
        transform.position = point;
        burstAt = Time.time;
        bursting = true;
    }

    private void LateUpdate()
    {
        if (Runtime.Current?[Key.Pistol] != 1 || !Player.main || (line && Time.timeScale <= 0))
        {
            Close();
            return;
        }
        if (line)
        {
            // If the input owner or network update loop goes away while the
            // donor survives, the effect must still shut its own emitter down.
            if (Time.frameCount - aimedFrame > 1) Close();
            return;
        }
        if (MainCamera.camera) transform.rotation = MainCamera.camera.transform.rotation;
        if (!bursting) return;
        float impact = (Time.time - burstAt) / .16f;
        if (impact >= 1) Close();
        else if (impact >= 0) transform.localScale = Vector3.one * (diameter * 2 * (1 - impact));
    }

    internal void Close()
    {
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    private void OnDisable()
    {
        if (sound) sound.Stop();
    }
}
