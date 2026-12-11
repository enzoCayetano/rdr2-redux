// When an NPC copy aims (sync step 5.2): whenever the owner's NPC holds a gun and names a player as its target,
// standing still and not busy with something else. Before, copies aimed only between shots (EntityFlags.Shooting),
// so a lawman holding someone at gunpoint stood idle on the other screen. Pure.
namespace RDR2Coop.Net
{
    public static class CopyAim
    {
        public const float MaxSpeed = 1f;   // faster than this the copy walks its path instead (Peds.Steer)

        public static bool ShouldAim(bool holdsGun, byte target, float speed, EntityFlags flags, EntityAction action)
            => holdsGun && target != 0 && speed < MaxSpeed && action == EntityAction.None
               && (flags & (EntityFlags.Fleeing | EntityFlags.Dead)) == 0;
    }
}
