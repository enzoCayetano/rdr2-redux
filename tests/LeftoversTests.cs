// A new copy of the mod deletes the stand-ins an earlier copy spawned and left behind, but only ones that are still
// ours: the same model, still a script (mission) ped, owned by the same script thread as a ped this copy spawned, and
// not a handle this copy spawned itself. After a save load the game can reuse a handle for one of its own people.
using RDR2Coop.Net;

static class LeftoversTests
{
    const uint Arthur = 0x0D7114C9, Other = 0x53DD98DF, Ours = 0x6758BF00, Theirs = 0x14BB5C57;

    static LeftoverPed Ped(bool exists = true, bool player = false, bool mission = true, uint model = Arthur, uint owner = Ours, bool mine = false) =>
        new LeftoverPed { Exists = exists, IsPlayer = player, Mission = mission, Model = model, Owner = owner, SpawnedByThisCopy = mine };

    public static void Run(System.Action<bool, string> check)
    {
        check(Leftovers.IsOurs(Arthur, Ped(), Ours), "leftovers: our script ped, same model and owner, is ours");
        check(!Leftovers.IsOurs(Arthur, Ped(exists: false), Ours), "leftovers: gone already, nothing to delete");
        check(!Leftovers.IsOurs(Arthur, Ped(player: true), Ours), "leftovers: never a player");
        check(!Leftovers.IsOurs(Arthur, Ped(mission: false), Ours), "leftovers: not a script ped any more: the game's");
        check(!Leftovers.IsOurs(Arthur, Ped(model: Other), Ours), "leftovers: another model: the handle was reused");
        check(!Leftovers.IsOurs(Arthur, Ped(owner: Theirs), Ours), "leftovers: another script owns it: the game's");
        check(!Leftovers.IsOurs(Arthur, Ped(owner: 0), 0), "leftovers: our owner unknown, nothing is deleted");
        check(!Leftovers.IsOurs(Arthur, Ped(mine: true), Ours), "leftovers: a handle this copy spawned is never deleted");
    }
}
