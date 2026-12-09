// What an entity is doing, taken from the game's own task list (plan step 1 of the sync framework).
//
// RDR2 has no "what are you doing" value to read; it has 736 task types and the game answers
// GET_IS_TASK_ACTIVE(ped, index) for each. The indices below are eTaskType for 1491.50, cross-checked
// against a live scan on 8 Dec 2026 (idle, walk, run, aim, sweep, draw/holster, fire, reload, punch,
// whistle, mount, dismount). Names follow the community enum (Halen84/RDR3-Native-Flags-And-Enums);
// the recipes are ours.
//
// The owner scans only catalog indices, so the cost is a few dozen checks per ped, not 736.
namespace RDR2Coop.Net
{
    public enum TaskId : ushort
    {
        None = 0,
        HandsUp = 0,            // TASK_HANDS_UP
        Animation = 3,          // TASK_ANIMATION
        Eat = 14,               // TASK_EAT
        PlayDead = 15,          // TASK_PLAY_DEAD
        KnockedOut = 11,        // TASK_KNOCKEDOUT
        DyingDead = 121,        // TASK_DYING_DEAD
        RagdollFrame = 122,     // TASK_RAGDOLL_FRAME
        Incapacitated = 123,    // TASK_INCAPACITATED
        Cower = 147,            // TASK_COWER
        Crouch = 148,           // TASK_CROUCH
        Grapple = 149,          // TASK_GRAPPLE
        Grappled = 150,         // TASK_GRAPPLED
        MoveGrapple = 151,      // TASK_MOVE_GRAPPLE
        Melee = 152,            // TASK_MELEE
        MoveMelee = 153,        // TASK_MOVE_MELEE_MOVEMENT
        MeleeResult = 154,      // TASK_MELEE_ACTION_RESULT
        MeleeUpperBody = 155,   // TASK_MELEE_UPPERBODY_ANIM
        Dodge = 160,            // TASK_DODGE
        LassoReact = 168,       // TASK_LASSO_REACT
        Hogtieable = 170,       // TASK_HOGTIEABLE
        AimedAt = 171,          // TASK_REACT_TO_GUN_AIMED_AT
        DuckAndCover = 172,     // TASK_ON_FOOT_DUCK_AND_COVER
        Flee = 257,             // TASK_FLEE
        FleeInterior = 258,     // TASK_INTERIOR_FLEE
        Wander = 261,           // TASK_WANDER
        GoToAiming = 280,       // TASK_GO_TO_POINT_AIMING
        Scenario = 138,         // TASK_USE_SCENARIO
        ScenarioNearest = 139,  // TASK_USE_NEAREST_SCENARIO
        ChatScenario = 131,     // TASK_CHAT_SCENARIO
        Aiming = 343,           // TASK_MOTION_AIMING
        ReloadArm = 345,        // TASK_MOTION_WEAPON_RELOAD_ARM
        StrafeIdle = 349,       // TASK_MOTION_STRAFE_IDLE
        StrafeIntro = 350,      // TASK_MOTION_STRAFE_IDLE_INTRO
        WeaponMotion = 355,     // TASK_MOTION_WEAPON
        WeaponAiming = 357,     // TASK_MOTION_WEAPON_AIMING
        WeaponIntro = 358,      // TASK_MOTION_WEAPON_INTRO
        WeaponOutro = 360,      // TASK_MOTION_WEAPON_OUTRO
        Gun = 428,              // TASK_GUN
        ReloadGun = 430,        // TASK_RELOAD_GUN
        LootAlive = 442,        // TASK_LOOT_ALIVE_PED
        LootNew = 445,          // TASK_LOOT_NEW
        Hogtie = 452,           // TASK_HOGTIE
        Carriable = 451,        // TASK_CARRIABLE_NEW
        Revive = 486,           // TASK_REVIVE
        ReviveTarget = 487,     // TASK_REVIVE_TARGET
        Whistle = 490,          // TASK_WHISTLE_ANIM
        Combat = 523,           // TASK_COMBAT
        ShootAtTarget = 539,    // TASK_SHOOT_AT_TARGET
        StayInCover = 543,      // TASK_STAY_IN_COVER
        Drive = 184,            // TASK_PLAYER_DRIVE
        ControlVehicle = 193,   // TASK_CONTROL_VEHICLE
        DetailedCombat = 543,   // TASK_STAY_IN_COVER
        Police = 80,            // TASK_POLICE
        ArrestPed = 89,         // TASK_ARREST_PED
        Busted = 91,            // TASK_BUSTED
        PlayerArrested = 26,    // TASK_PLAYER_ARRESTED
        Mounted = 226,          // TASK_MOUNTED
        RideHorseLoco = 214,    // TASK_MOTION_RIDE_HORSE_LOCO
        ItemInteraction = 470,  // TASK_ITEM_INTERACTION
        ItemState = 471,        // TASK_ITEM_INTERACTION_STATE
    }

    /// <summary>How the copy should play a task back. Only these few shapes exist.</summary>
    public enum TaskPlay : byte
    {
        Nothing = 0,    // locomotion and defaults: the transform part already covers it
        StandStill = 1,
        AimAtPoint = 2,     // needs the aim part; the copy aims at the helper entity
        AimAtTarget = 3,    // needs a target net id
        Fire = 4,           // plays the gun's own fire animation (no damage on the copy)
        Reload = 5,
        Melee = 6,          // needs a target net id
        Grapple = 7,        // attacker side
        Grappled = 8,       // victim side
        Flee = 9,
        Cower = 10,
        HandsUp = 11,
        Scenario = 12,      // needs the scenario hash
        KnockOut = 13,
        Dead = 14,
        Mounted = 15,
        Drive = 16,
        Loot = 17,
        ItemUse = 18,       // needs the item id and state
        Restrained = 19,    // hogtied or lassoed
    }

    public static class TaskCatalog
    {
        /// <summary>Scan order: earlier entries win. Kept small on purpose.</summary>
        public static readonly TaskId[] Interesting =
        {
            TaskId.KnockedOut, TaskId.DyingDead, TaskId.RagdollFrame, TaskId.Incapacitated,
            TaskId.Grapple, TaskId.Grappled, TaskId.Melee, TaskId.MeleeUpperBody,
            TaskId.Hogtieable, TaskId.Hogtie, TaskId.Carriable,
            TaskId.Cower, TaskId.HandsUp, TaskId.Flee, TaskId.FleeInterior, TaskId.DuckAndCover,
            TaskId.AimedAt, TaskId.Dodge,
            TaskId.LootNew, TaskId.LootAlive, TaskId.ItemInteraction, TaskId.ItemState, TaskId.Eat,
            TaskId.Scenario, TaskId.ScenarioNearest, TaskId.ChatScenario, TaskId.Whistle,
            TaskId.Gun, TaskId.ReloadGun, TaskId.ReloadArm, TaskId.Aiming, TaskId.WeaponAiming,
            TaskId.Combat, TaskId.ShootAtTarget, TaskId.StayInCover,
            TaskId.ArrestPed, TaskId.Busted, TaskId.PlayerArrested,
            TaskId.Mounted, TaskId.RideHorseLoco, TaskId.Drive,
        };

        public static TaskPlay Play(TaskId id)
        {
            switch (id)
            {
                case TaskId.HandsUp: return TaskPlay.HandsUp;
                case TaskId.Cower:
                case TaskId.DuckAndCover: return TaskPlay.Cower;
                case TaskId.KnockedOut:
                case TaskId.Incapacitated: return TaskPlay.KnockOut;
                case TaskId.DyingDead:
                case TaskId.PlayDead: return TaskPlay.Dead;
                case TaskId.Grapple:
                case TaskId.MoveGrapple: return TaskPlay.Grapple;
                case TaskId.Grappled: return TaskPlay.Grappled;
                case TaskId.Melee:
                case TaskId.MoveMelee:
                case TaskId.MeleeResult: return TaskPlay.Melee;
                case TaskId.Hogtieable:
                case TaskId.Hogtie:
                case TaskId.Carriable:
                case TaskId.LassoReact: return TaskPlay.Restrained;
                case TaskId.Flee:
                case TaskId.FleeInterior: return TaskPlay.Flee;
                case TaskId.AimedAt: return TaskPlay.AimAtTarget;
                case TaskId.Aiming:
                case TaskId.WeaponAiming:
                case TaskId.StrafeIdle: return TaskPlay.AimAtPoint;
                case TaskId.Gun:
                case TaskId.ShootAtTarget: return TaskPlay.Fire;
                case TaskId.ReloadGun:
                case TaskId.ReloadArm: return TaskPlay.Reload;
                case TaskId.Scenario:
                case TaskId.ScenarioNearest:
                case TaskId.ChatScenario:
                case TaskId.Whistle: return TaskPlay.Scenario;
                case TaskId.LootNew:
                case TaskId.LootAlive: return TaskPlay.Loot;
                case TaskId.ItemInteraction:
                case TaskId.ItemState:
                case TaskId.Eat: return TaskPlay.ItemUse;
                case TaskId.Mounted:
                case TaskId.RideHorseLoco: return TaskPlay.Mounted;
                case TaskId.Drive: return TaskPlay.Drive;
                case TaskId.ArrestPed:
                case TaskId.PlayerArrested: return TaskPlay.StandStill;
                default: return TaskPlay.Nothing;
            }
        }

        /// <summary>True when the task only makes sense with another entity (target net id).</summary>
        public static bool NeedsTarget(TaskId id)
        {
            switch (id)
            {
                case TaskId.AimedAt:
                case TaskId.Melee:
                case TaskId.Grapple:
                case TaskId.Grappled:
                case TaskId.Combat:
                case TaskId.ShootAtTarget:
                case TaskId.LootNew:
                case TaskId.LootAlive:
                case TaskId.ReviveTarget:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>The highest-priority interesting task running on a ped, given the scan's answer.</summary>
        public static TaskId Highest(System.Func<TaskId, bool> isActive)
        {
            foreach (var id in Interesting) if (isActive(id)) return id;
            return TaskId.None;
        }
    }
}
