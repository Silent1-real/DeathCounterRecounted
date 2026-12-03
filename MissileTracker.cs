using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.Weapons;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using System.Collections.Concurrent;

namespace DeathCounterRecounted
{
    // Tracks missiles and their shooters, and records the last shooter to hit a character.
    //keen does not expose attacker identity for rocket damage, so this is a workaround to get the shooter identity for rocket kills.
    // huge work for a small feature, but it works fuck my life
    public static class MissileTracker
    {
        private const int WindowTicks = 5;
        private static bool _registered;

        // missile id -> shooter identity, and victim entity id -> last hit
        private static readonly ConcurrentDictionary<long, long> Shooters = new ConcurrentDictionary<long, long>();
        private static readonly ConcurrentDictionary<long, (long Shooter, int Tick)> Hits =
            new ConcurrentDictionary<long, (long Shooter, int Tick)>();

        private static int Tick => MySession.Static.GameplayFrameCounter;
        // Registers the missile event handlers. Should be called once at game start.
        public static void Register()
        {
            if (_registered || MyAPIGateway.Missiles == null) return;
            MyAPIGateway.Missiles.OnMissileAdded += OnAdded;
            MyAPIGateway.Missiles.OnMissileCollided += OnCollided;
            MyAPIGateway.Missiles.OnMissileRemoved += OnRemoved;
            _registered = true;
        }

        public static void Unregister()
        {
            if (!_registered) return;
            if (MyAPIGateway.Missiles != null)
            {
                MyAPIGateway.Missiles.OnMissileAdded -= OnAdded;
                MyAPIGateway.Missiles.OnMissileCollided -= OnCollided;
                MyAPIGateway.Missiles.OnMissileRemoved -= OnRemoved;
            }
            Shooters.Clear();
            Hits.Clear();
            _registered = false;
        }

        // Resolve at launch, while the launcher still exists.
        private static void OnAdded(IMyMissile missile)
        {
            if (!MyEntities.TryGetEntityById(missile.LauncherId, out var launcher, true)) return;

            long shooter = 0;
            if (launcher is MyCubeBlock block) shooter = block.OwnerId;
            else if (launcher is IMyHandheldGunObject<MyGunBase> gun) shooter = gun.OwnerIdentityId;
            else if (launcher is MyCharacter c) shooter = c.GetIdentity()?.IdentityId ?? 0;

            if (shooter != 0) Shooters[missile.EntityId] = shooter;
        }
        // Record the last shooter to hit a character, if the hit was recent and from a different shooter.
        private static void OnCollided(IMyMissile missile)
        {
            if (!(missile.CollidedEntity is MyCharacter victim)) return;
            if (!Shooters.TryGetValue(missile.EntityId, out var shooter)) return;

            var hit = (Shooter: shooter, Tick: Tick);
            // Two different shooters in the same window: 0 means "don't guess".
            Hits.AddOrUpdate(victim.EntityId, hit, (id, old) =>
                hit.Tick - old.Tick <= WindowTicks && old.Shooter != shooter ? (0L, hit.Tick) : hit);
        }
        // Remove the missile from tracking when it is removed.
        private static void OnRemoved(IMyMissile missile) => Shooters.TryRemove(missile.EntityId, out _);

        public static bool TryGetShooter(long victimEntityId, out long shooterIdentityId)
        {
            shooterIdentityId = 0;
            if (!Hits.TryGetValue(victimEntityId, out var hit) || Tick - hit.Tick > WindowTicks) return false;
            shooterIdentityId = hit.Shooter;
            return shooterIdentityId != 0;
        }
    }
}