using HarmonyLib;

namespace DispenserEverywhere.Patches
{
    internal static class PatchRegistry
    {
        internal static void InstallAll(Harmony harmony)
        {
            harmony.PatchAll(typeof(PatchRegistry).Assembly);
        }
    }
}
