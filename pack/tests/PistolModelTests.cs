using System;
using System.Linq;
using BelowZeroMods;
using UnityEngine;

internal static partial class Integration
{
    private static void PistolModelTests()
    {
        var gameData = System.IO.Path.Combine(System.IO.Path.GetPathRoot(System.IO.Path.GetTempPath()),
            "SteamLibrary", "steamapps", "common", "SubnauticaZero", "SubnauticaZero_Data");
        var paths = PistolModel.Paths(gameData,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        Check(paths[0].EndsWith(@"common\Subnautica\BepInEx\plugins\TechPistol\Assets\TechPistol") &&
            paths[1].EndsWith(@"BelowZeroCoopMods\Assets\TechPistol"), "local-only bundle paths");
        Check(PistolModel.VerifiedBundle(typeof(PistolModel).Assembly.Location) == null &&
            PistolModel.VerifiedBundle(null) == null, "reject unrelated or absent asset");
        var local = Environment.GetEnvironmentVariable("BZ_LOCAL_PISTOL_BUNDLE");
        if (!string.IsNullOrEmpty(local))
        {
            var bytes = PistolModel.VerifiedBundle(local);
            Check(bytes != null && System.Text.Encoding.ASCII.GetString(bytes, 0, 7) == "UnityFS",
                "installed Subnautica bundle matches inspected version");
            using (var shortFile = new System.IO.MemoryStream(bytes,0,bytes.Length-1))
                Check(PistolArtwork.Verified(shortFile)==null,"reject incomplete pistol download");
            using (var longFile = new System.IO.MemoryStream(bytes.Concat(new byte[]{1}).ToArray()))
                Check(PistolArtwork.Verified(longFile)==null,"reject trailing bytes after the approved bundle");
            bytes[bytes.Length-1]^=1;
            using (var wrongFile = new System.IO.MemoryStream(bytes))
                Check(PistolArtwork.Verified(wrongFile)==null,"reject same-size artwork substitution");
        }
        Check(PistolModel.Parts.SequenceEqual(new[] { "GunMain", "GunCylinder", "GunTriggerCover",
            "GunTrigger", "TargetDisplay" }), "donor render pieces");
        var origin = PistolModel.LocalSocket;
        var offset=PistolSight.Centre-origin;
        Check(Math.Abs(offset.y-.2117f)<.00001f && Math.Abs(offset.z-.075f)<.00001f &&
            Math.Abs(offset.x)+PistolSight.Width/2<.0425f && PistolSight.Height/2<.0225f,"sight inside local frame");
        Check(PistolSight.Lines("Laser",79.2f,"Peeper","3/4 HP",-1).SequenceEqual(new[]{"Laser   79%","Peeper","3/4 HP"}),
            "sight shows mode, charge and creature");
        Check(PistolSight.Lines("Cannon",100,null,null,.73f)[2]=="73%" &&
            PistolSight.Lines("Big",100,null,null,-1)[2]=="","sight charging and target clear");
        var grip = origin + new Vector3(0, .2323f, -.09578f);
        Check((grip - new Vector3(.00645f, .098f, -.09f)).magnitude < .00001f, "donor wrist centre");
        var muzzle = new Vector3(origin.y, origin.z, origin.x) + PistolModel.BindOffset;
        Check((muzzle - new Vector3(-.2950452f, -.04175257f, .00479346f)).magnitude < .00001f,
            "donor beam socket");
        var mesh = PistolModel.Read();
        Check(mesh.Points.Length > 0 && mesh.Points.Length == mesh.Normals.Length &&
            mesh.Faces.Length == 6 && mesh.Faces.Sum(f => f.Length) < 90000, "pistol render budget");
        Check(mesh.Normals.All(n => Math.Abs(n.sqrMagnitude - 1) < .001f), "pistol unit normals");
        Check(mesh.Glow.Count(g => g > 0) == 2 && mesh.Glow[5] > 0 && mesh.Colors[3].b == 255,
            "capacitor, coil and hot aperture");
        var front = mesh.Points.Min(v => v.y);
        var aperture = mesh.Points.Where(p => p.y == front).ToArray();
        var tip = new Vector3((aperture.Min(p => p.x) + aperture.Max(p => p.x)) / 2, front,
            (aperture.Min(p => p.z) + aperture.Max(p => p.z)) / 2);
        var bind = new Vector3(tip.y - .1607452f, tip.z - .04753257f, tip.x - .00165664f);
        Check((bind - new Vector3(-.371897f, -.04620044f, .00479346f)).magnitude < .00001f,
            "aperture fits original muzzle in body bind space");
        var hand = new Vector3(-.030f, -.049f, -.062f);
        Check(mesh.Points.Any(p => (p - hand).sqrMagnitude < .000625f), "support hand under the rail");
        Check(mesh.Points.Any(p => Math.Abs(p.x) < .025f && Math.Abs(p.y - .098f) < .03f &&
            Math.Abs(p.z + .09f) < .01f), "rig grip centre");
        Check(mesh.Points.All(p => Math.Abs(p.x) < .063f && p.z > -.18f && p.z < .09f &&
            p.y >= -.212f && p.y < .2f), "world tool bounds");
        foreach (var faces in mesh.Faces)
        {
            bool valid = true;
            for (int i = 0; i < faces.Length; i += 3)
            {
                int a = faces[i], b = faces[i+1], c = faces[i+2];
                var normal = Vector3.Cross(mesh.Points[b] - mesh.Points[a], mesh.Points[c] - mesh.Points[a]);
                valid &= Vector3.Dot(normal, mesh.Normals[a] + mesh.Normals[b] + mesh.Normals[c]) > 0;
            }
            Check(valid, "pistol triangle winding and nonzero area");
        }
    }
}
