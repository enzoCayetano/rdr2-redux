// A new copy of the mod may only delete a stand-in an earlier copy left when it is still the same ped: the same model,
// still a script (mission) ped, owned by the script thread that runs this mod, and not a handle this copy spawned
// itself. After a save load the game can hand a stray handle to one of its own people.
namespace RDR2Coop.Net
{
    public struct LeftoverPed
    {
        public bool Exists, IsPlayer, Mission, SpawnedByThisCopy;
        public uint Model, Owner;
    }

    public static class Leftovers
    {
        public static bool IsOurs(uint recordedModel, LeftoverPed now, uint ourOwner) =>
            now.Exists && !now.IsPlayer && now.Mission && !now.SpawnedByThisCopy
            && now.Model == recordedModel && ourOwner != 0 && now.Owner == ourOwner;
    }
}
