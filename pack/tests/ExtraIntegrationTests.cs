using BelowZeroMods;

internal static partial class Integration
{
    private static void ExtraIntegrationTests()
    {
        Check(new HarmonyLib.Harmony("bz.storage.hints").CreateClassProcessor(typeof(StorageHints)).Patch().Count==2,
            "inventory redraw and close hooks");
        Check(StorageHints.Dim(true,1,false,true) && StorageHints.Dim(true,1,true,false) &&
            !StorageHints.Dim(true,1,true,true) && !StorageHints.Dim(true,.6f,false,false) &&
            !StorageHints.Dim(false,1,false,false),"respect destination restrictions and existing icon effects");
        foreach(var type in new[]{Workshop.Sorter,Workshop.StandingSorter,Workshop.Target,Workshop.StandingTarget,Workshop.Unloader})
            Check(LockerProfile.New(type).Colors[1]=="FFFFFF","new displays keep original icon colors");
        Check(ExtraIntegration.RotationDegrees(true, true, true, false, 1) == 45 &&
            ExtraIntegration.RotationDegrees(true, true, true, false, -1) == -45,
            "SnapBuilder locked preview coarse angle steps");
        Check(ExtraIntegration.RotationDegrees(true, true, true, true, 1) == 5 &&
            ExtraIntegration.RotationDegrees(true, true, true, true, -1) == -5,
            "SnapBuilder locked preview fine angle steps");
        Check(ExtraIntegration.RotationDegrees(false, true, true, false, 1) == 0 &&
            ExtraIntegration.RotationDegrees(true, false, true, false, 1) == 0 &&
            ExtraIntegration.RotationDegrees(true, true, false, false, 1) == 0 &&
            ExtraIntegration.RotationDegrees(true, true, true, false, 0) == 0,
            "SnapBuilder angle step requires feature, lock and input");
    }
}
