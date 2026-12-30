using System;
using System.IO;
using UnityEngine;

namespace BelowZeroMods;

internal static class PistolModel
{
    internal sealed class Geometry
    {
        internal Vector3[] Points, Normals;
        internal int[][] Faces;
        internal Color32[] Colors;
        internal byte[] Gloss, Metal, Glow;
    }

    // Installed PropulsionCannon static mesh space, in metres. -Y fires,
    // +Z is up and +X is the player's right. Anchor the bore at the native
    // muzzle, accounting for the translation of the body bind pose.
    private static readonly Vector3 socket = new(.00645010f, -.21115181f, .00133213f);
    private static Mesh world;
    private static Material[] finishes;

    // Optional, read-only dependency. These paths and dimensions apply to the
    // inspected Unity 2019.4.36f1 release only. No plugin code is loaded.
    private static AssetBundle bundle;
    private static Sprite icon;
    private static bool searched, original;

    internal static string[] Paths(string dataDirectory, string appData) =>
        PistolArtwork.Paths(Path.Combine(dataDirectory, ".."), Path.Combine(appData, "BelowZeroCoopMods"));

    internal static byte[] VerifiedBundle(string path) => PistolArtwork.Read(path);

    private static AssetBundle FindBundle()
    {
        if (bundle || searched) return bundle;
        searched = true;
#if COOP
        // Both the sprite and the gun consume the exact bytes verified at
        // profile activation. Never read a previous guest's inactive cache.
        if (ModShare.Pistol != null)
        {
            bundle = AssetBundle.LoadFromMemory(ModShare.Pistol);
            return bundle;
        }
#endif
        foreach (string path in Paths(Application.dataPath,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)))
        {
            try
            {
                var bytes = VerifiedBundle(path);
                if (bytes == null) continue;
                bundle = AssetBundle.LoadFromMemory(bytes);
                if (bundle) break;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[BZ Mods] Could not read the local Tech Pistol. " + e.Message);
            }
        }
        return bundle;
    }

    internal static bool TryIcon(out Sprite sprite)
    {
        sprite = icon;
        if (sprite) return true;
        try
        {
            var local = FindBundle();
            if (!local) return false;
            var texture = local.LoadAsset<Texture2D>("assets/techpistol/icon.png");
            if (!texture) return false;
            sprite = icon = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
            icon.hideFlags = HideFlags.HideAndDontSave;
            return true;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[BZ Mods] Could not load the local pistol icon. " + e.Message);
            return false;
        }
    }

    internal static readonly string[] Parts = { "GunMain", "GunCylinder", "GunTriggerCover", "GunTrigger", "TargetDisplay" };

    // Mesh origin is set by the donor's grip, measured in metres. The original
    // Point socket sits 232.3 mm forward and 95.78 mm above that grip.
    internal static readonly Vector3 LocalSocket = new(.00645010f, -.1343f, .00578f);
    internal static readonly Vector3 BindOffset = new(-.1607452f, -.04753257f, -.00165664f);

    // The short original model needs a one-handed clip. The built-in
    // fallback has a longer foregrip for the cannon's support hand.
    internal static TechType ArmPose => original ? TechType.LaserCutter : TechType.PropulsionCannon;
    internal static readonly Vector3 GripOffset = new(.0145f, .0468f, -.0693f);
    internal static readonly Quaternion GripRotation = new(-.530635f, -.418192f, -.694450f, .247549f);
    internal static Vector3 WorldSocket => original ? LocalSocket : socket;
    internal static Vector3 Muzzle => GripOffset + GripRotation * LocalSocket;

    private static bool TryOriginal()
    {
        try
        {
            var local = FindBundle();
            if (!local) return false;
            // Only the icon and the prefab are public bundle entries. Read
            // dependencies off the asset, never instantiate the prefab or
            // transfer any of its behaviours, effects or physics components.
            var asset = local.LoadAsset<GameObject>("assets/techpistol/techpistol.prefab");
            var gun = asset ? asset.transform.Find("HandGun/GunMain") : null;
            var point = gun ? gun.Find("GunCylinder/Point") : null;
            var shader = Shader.Find("MarmosetUBER");
            if (!point || !shader) throw new InvalidDataException("Local pistol rig or shader unavailable.");
            var pieces = new CombineInstance[Parts.Length];
            Material source = null;
            // HandGun has -90 degrees about Y. In the native mesh space this
            // maps (right, up, forward) to (right, -forward, up).
            var origin = gun.InverseTransformPoint(point.position);
            if ((origin - new Vector3(0, 1.536f, .9763f)).sqrMagnitude > .00000001f)
                throw new InvalidDataException("Local pistol socket moved.");
            var pose = Matrix4x4.TRS(LocalSocket, Quaternion.Euler(90f, 0, 0), Vector3.one)
                * Matrix4x4.Translate(-origin);
            for (int i = 0; i < Parts.Length; ++i)
            {
                var part = i == 0 ? gun : gun.Find(Parts[i]);
                var shape = part ? part.GetComponent<MeshFilter>()?.sharedMesh : null;
                var surface = part ? part.GetComponent<MeshRenderer>()?.sharedMaterial : null;
                if (!shape || !shape.isReadable || !surface || (i > 0 && surface != source))
                    throw new InvalidDataException("Incomplete local pistol part " + Parts[i]);
                source = surface;
                pieces[i] = new CombineInstance
                {
                    mesh = shape,
                    transform = pose * gun.worldToLocalMatrix * part.localToWorldMatrix
                };
            }
            // Match the source mod's proxy-to-Marmoset conversion. Keep its
            // actual diffuse, normal, specular and illuminated texture maps.
            var finish = new Material(source) { shader = shader, name = "Tech Pistol", hideFlags = HideFlags.HideAndDontSave };
            foreach (string key in new[] { "_MainTex", "_BumpMap", "_SpecTex", "_Illum" })
                if (!finish.HasProperty(key) || !finish.GetTexture(key))
                    throw new InvalidDataException("Missing local pistol texture " + key);
            finish.EnableKeyword("MARMO_NORMALMAP");
            finish.EnableKeyword("MARMO_EMISSION");
            finish.EnableKeyword("MARMO_SPECMAP");
            var combined = new Mesh { name = "Tech Pistol", hideFlags = HideFlags.HideAndDontSave };
            combined.CombineMeshes(pieces, true, true);
            if (combined.vertexCount != 605 || combined.GetIndexCount(0) != 1344)
                throw new InvalidDataException("Incomplete local pistol mesh.");
            world = combined;
            finishes = new[] { finish };
            Debug.Log("[BZ Mods] Using the installed Subnautica Tech Pistol model.");
            return true;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[BZ Mods] Using the bundled pistol model. " + e.Message);
            return false;
        }
    }

    internal static Geometry Read()
    {
        using var stream = typeof(PistolModel).Assembly.GetManifestResourceStream("BelowZeroMods.TechPistol.mesh")
            ?? throw new InvalidDataException("Missing pistol mesh.");
        using var reader = new BinaryReader(stream);
        if (reader.ReadUInt32() != 0x31505A42) throw new InvalidDataException("Unknown pistol format.");
        int count = reader.ReadUInt16();
        int slots = reader.ReadByte();
        if (count < 3 || slots != 6) throw new InvalidDataException("Invalid mesh header.");
        var data = new Geometry
        {
            Points = new Vector3[count], Normals = new Vector3[count],
            Faces = new int[slots][], Colors = new Color32[slots],
            Gloss = new byte[slots], Metal = new byte[slots], Glow = new byte[slots]
        };
        for (int i = 0; i < count; ++i)
        {
            // Blender millimetres (+X forward, +Z up). This cyclic axis
            // conversion preserves handedness in mesh space and face order.
            float x = reader.ReadInt16() / 20000f;
            float y = reader.ReadInt16() / 20000f;
            float z = reader.ReadInt16() / 20000f;
            data.Points[i] = socket + new Vector3(y, -x, z);
            int nx = reader.ReadSByte(), ny = reader.ReadSByte(), nz = reader.ReadSByte();
            data.Normals[i] = new Vector3(ny, -nx, nz).normalized;
        }
        for (int slot = 0; slot < slots; ++slot)
        {
            data.Colors[slot] = new Color32(reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), 255);
            data.Gloss[slot] = reader.ReadByte();
            data.Metal[slot] = reader.ReadByte();
            data.Glow[slot] = reader.ReadByte();
            int size = reader.ReadUInt16();
            if (size == 0 || size % 3 != 0) throw new InvalidDataException("Invalid triangle count.");
            var faces = data.Faces[slot] = new int[size];
            for (int j = 0; j < size; ++j)
            {
                faces[j] = reader.ReadUInt16();
                if (faces[j] >= count) throw new InvalidDataException("Invalid pistol index.");
            }
        }
        if (stream.Position != stream.Length) throw new InvalidDataException("Unexpected pistol data.");
        return data;
    }

    private static Mesh CreateMesh(Geometry data)
    {
        var mesh = new Mesh { name = "Pistol shell", vertices = data.Points };
        mesh.normals = data.Normals;
        mesh.subMeshCount = data.Faces.Length;
        for (int i = 0; i < data.Faces.Length; ++i) mesh.SetTriangles(data.Faces[i], i, false);
        mesh.RecalculateBounds();
        return mesh;
    }

    private static Material[] CreateMaterials(Geometry data)
    {
        var shader = Shader.Find("Standard");
        if (!shader) throw new InvalidOperationException("Standard shader unavailable.");
        var result = new Material[data.Colors.Length];
        for (int i = 0; i < result.Length; ++i)
        {
            Color color = data.Colors[i];
            var mat = new Material(shader) { name = "Pistol finish " + i, color = color };
            mat.SetFloat("_Metallic", data.Metal[i] / 255f);
            mat.SetFloat("_Glossiness", data.Gloss[i] / 255f);
            if (data.Glow[i] > 0)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", color * data.Glow[i]);
            }
            result[i] = mat;
        }
        return result;
    }

    internal static void Apply(GameObject prefab)
    {
        try
        {
            var first = prefab.transform.Find("1st person model/Propulsion_Cannon_anim/Propulsion_Cannon_geo")
                ?.GetComponent<SkinnedMeshRenderer>();
            var third = prefab.transform.Find("3rd person model/model/Propulsion_Cannon")
                ?.GetComponent<MeshRenderer>();
            var filter = third ? third.GetComponent<MeshFilter>() : null;
            if (!first || !filter) throw new InvalidOperationException("Incomplete tool rig.");
            var armature = first.transform.parent;
            var body = armature.Find("body");
            if (!body || !body.Find("muzzle")) throw new InvalidOperationException("Missing pistol socket.");
            var mounted = body.Find("Pistol shell");
            var tool = prefab.GetComponent<PropulsionCannonWeapon>();
            if (tool) tool.hasFirstUseAnimation = false;
            if (world && filter.sharedMesh == world && mounted) return;
            if (!world || finishes == null || !finishes[0])
            {
                original = TryOriginal();
                if (!original)
                {
                    var data = Read();
                    finishes = CreateMaterials(data);
                    world = CreateMesh(data);
                }
            }

            // This build optimizes the animator (no renderer bone array).
            // Attach rigidly to its exposed socket parent so that every clip
            // drives the casing and the beam together, even during reload.
            var shell = mounted ? mounted.gameObject : new GameObject("Pistol shell");
            shell.layer = first.gameObject.layer;
            shell.transform.SetParent(body, false);
            shell.transform.localRotation = original ? GripRotation : Quaternion.LookRotation(Vector3.up, Vector3.right);
            shell.transform.localPosition = original ? GripOffset : BindOffset;
            var mesh = shell.GetComponent<MeshFilter>() ?? shell.AddComponent<MeshFilter>();
            var view = shell.GetComponent<MeshRenderer>() ?? shell.AddComponent<MeshRenderer>();
            view.shadowCastingMode = first.shadowCastingMode;
            view.receiveShadows = first.receiveShadows;
            view.enabled = first.enabled;
            view.sharedMaterials = finishes;
            mesh.sharedMesh = world;

            // Preserve PlayerTool draw/holster visibility and the reference
            // used by PropulsionCannon for its stock shader parameters.
            if (tool && tool.renderers != null)
            {
                for (int i = 0; i < tool.renderers.Length; ++i)
                    if (tool.renderers[i] == first) tool.renderers[i] = view;
            }
            third.sharedMaterials = finishes;
            filter.sharedMesh = world;
            first.sharedMesh = null;
            var cell = armature.Find("battery_geo")?.GetComponent<SkinnedMeshRenderer>();
            var battery = third.transform.Find("battery")?.GetComponent<MeshFilter>();
            if (cell) cell.sharedMesh = null;
            if (battery) battery.sharedMesh = null;
            foreach (var sky in prefab.GetComponentsInChildren<SkyApplier>(true))
            {
                if (sky.renderers == null) continue;
                for (int i = 0; i < sky.renderers.Length; ++i)
                    if (sky.renderers[i] == first) sky.renderers[i] = view;
            }
            var target = armature.Find("leftAttach/left_hand_target");
            if (original)
            {
                if(!shell.GetComponent<PistolSight>()) shell.AddComponent<PistolSight>();
                // Keep the emitter at the barrel through draw and holster.
                body.Find("muzzle").localPosition = Muzzle;
                if (tool)
                {
                    tool.ikAimLeftArm = false;
                    tool.leftHandIKTarget = null;
                    tool.useLeftAimTargetOnPlayer = false;
                }
            }
            else if (target)
            {
                // Reach under the new foregrip. Preserve the native wrist
                // rotation and leftAttach animation. This puts the palm
                // 162 mm aft, 63 mm below and 30 mm left of the aperture.
                target.localPosition = new Vector3(-.204365f, -.085215f, .128934f);
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[BZ Mods] Could not fit the pistol model. " + e.Message);
        }
    }
}
