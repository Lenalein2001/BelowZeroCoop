using BepInEx;
using HarmonyLib;

namespace BelowZeroMods;

[BepInPlugin("lena.bz.solo", "Below Zero extras", "0.14.0")]
[BepInProcess("SubnauticaZero.exe")]
[BepInDependency(SoloSpeed.PluginId, BepInDependency.DependencyFlags.SoftDependency)]
public sealed class SoloPlugin : BaseUnityPlugin
{
    // Let BepInEx finish loading optional plugins before looking up EasyCraft.
    private void Start()
    {
        foreach(var assembly in System.AppDomain.CurrentDomain.GetAssemblies())
        {
            if(assembly.GetName().Name!="EasyCraft_BZ") continue;
            try { LockerPrivacy.Attach(new Harmony("lena.bz.storage"),assembly); }
            catch(System.Exception e) { Logger.LogWarning("Couldn't apply EasyCraft locker privacy. "+e.Message); }
            break;
        }
    }

    private void Awake()
    {
        if (typeof(Player).Assembly.GetType("SubnauticaBootstrap") != null)
        {
            Logger.LogError("The multiplayer assembly is still installed. Close the game and run BZ Solo.");
            return;
        }
        Runtime.Enable();
        if (BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue(SoloSpeed.PluginId, out var speed) &&
            speed.Metadata.Version == new System.Version(2, 2, 2) && speed.Instance)
        {
            try { SoloSpeed.Attach(new Harmony("lena.bz.speed"), speed.Instance.GetType().Assembly); }
            catch (System.Exception e) { Logger.LogWarning("Couldn't isolate the solo speed mod. " + e.Message); }
        }
    }
}
