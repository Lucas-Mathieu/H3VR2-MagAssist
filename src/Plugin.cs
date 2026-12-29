// Mag Assist for RETUBED: a magazine in the other hand goes into the well of a held gun from farther away.
//
// Settings.cs       the two settings and their page
// MagWellPatch.cs   the patch
using BepInEx;
using TubeKit;

namespace MagAssist
{
    [BepInPlugin(ModInfo.Guid, ModInfo.Name, ModInfo.Version)]
    [BepInDependency(TubeKitInfo.Guid, ModInfo.TubeKit)]
    public class Plugin : BaseUnityPlugin
    {
        internal static TubeMod Mod;
        internal static Feature Patch;

        void Awake()
        {
            Mod = TubeMod.Register(this);
            Settings.Bind(Config);
            Patch = Mod.TryPatch("Mag well reach", MagWellPatch.Apply);
            Settings.AddPage(Mod);
#if !RELEASE
            SelfTests.Add(Mod);
#endif
        }
    }
}
