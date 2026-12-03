using NLog;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.Weapons;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using VRage.Game;
using VRage.Game.ModAPI;

namespace DeathCounterRecounted
{

    public static class DamagePatch
    {
        private static void SendServerMessage(string message)
        {

            Core.ChatManager.SendMessageAsOther(
                null,
                message,
                default(VRageMath.Color),
                0uL
            );
        }

        private static readonly Random Random = new Random();

        private static bool _init;
        private static readonly Logger Log = LogManager.GetCurrentClassLogger();
        public static ConcurrentDictionary<ulong, int> DeathCounterRecounted = new ConcurrentDictionary<ulong, int>();
        public static ConcurrentDictionary<ulong, int> KillStreak = new ConcurrentDictionary<ulong, int>();
        public static ulong _lastKiller;
        public static ConcurrentDictionary<ulong, int> DeathStreak = new ConcurrentDictionary<ulong, int>();

        private static Config Config => Core.Instance.Config;
        
        private static bool IsPlayerReal(ulong steamId)
        {
            var player = MySession.Static.Players.GetPlayerById(new MyPlayer.PlayerId(steamId));
            return player != null && player.IsRealPlayer;
        }

        // Guards against ArgumentOutOfRangeException when a config message list is empty.
        private static string GetRandomMessage(List<string> messages, string listName, string fallback = "died")
        {
            if (messages == null || messages.Count == 0)
            {
                Log.Warn($"DeathCounterRecounted: '{listName}' is {(messages == null ? "null" : "empty")} — using fallback message \"{fallback}\"");
                return fallback;
            }

            return messages[Random.Next(messages.Count)];
        }
        public static void Init()
        {
            if (_init) return;

            _init = true;

            MyAPIGateway.Session.DamageSystem.RegisterBeforeDamageHandler(1, ProcessDamage);
            MissileTracker.Register();
        }

        public static void Shutdown()
        {
            if (!_init) return;

            MissileTracker.Unregister();
            _init = false;
        }

        private static void ProcessDamage(object target, ref MyDamageInformation info)
        {
            var character = target as MyCharacter;
            if (character == null)
                return;

            var identity = character.GetIdentity();

            if (identity == null)
            {
                Log.Warn($"Character has no identity: {character.DisplayName}");
                return;
            }

            var steamId = MySession.Static.Players.TryGetSteamId(identity.IdentityId);
            string victim = "";
            string causeOfDeath = "";
            if (character.Integrity - info.Amount > 0) return;
            victim = character?.DisplayName;
            if (info.Type != null) causeOfDeath = info.Type.String;
            // Debug: identify projectile damage types and ammo subtypes
           // string damageType = info.Type.String ?? "Unknown";
           // string extraInfo = info.ExtraInfo.HasValue
             //   ? info.ExtraInfo.Value.String
               // : "None";

            //Log.Info($"DAMAGE DEBUG | Type: {damageType} | ExtraInfo: {extraInfo}");
            var attackingIdentity = MySession.Static.Players.TryGetIdentity(info.AttackerId);

            // now removing suicide from death streak means pressing backspace wont increase ur death streak.

            bool isSuicide = causeOfDeath.Equals("suicide", StringComparison.OrdinalIgnoreCase);

            var playerId = new MyPlayer.PlayerId(steamId);
            MyPlayer player = MySession.Static.Players.GetPlayerById(playerId);

            bool victim_is_real_player = (player != null) && (player.IsRealPlayer);
            if (victim_is_real_player && !isSuicide)
            {
                DeathCounterRecounted.AddOrUpdate(steamId, 1, (l, i) => i + 1);

                DeathStreak.AddOrUpdate(steamId, 1, (l, i) => i + 1);

                var currentDeathStreak = DeathStreak[steamId];

                if (Config.AnnounceDeathStreak &&
                    currentDeathStreak >= 5 &&
                    currentDeathStreak % 5 == 0)
                {
                    var msg = GetRandomMessage(Config.DeathStreakMessages, "DeathStreakMessages", "COUNT death streak!");

                    msg = $"{character.DisplayName} {msg}";

                    msg = msg.Replace("COUNT", currentDeathStreak.ToString());

                    SendServerMessage(msg);
                }
            }

            if (info.AttackerId == 0 &&
                causeOfDeath.Equals("Rocket", StringComparison.OrdinalIgnoreCase) &&
                    MissileTracker.TryGetShooter(character.EntityId, out var shooterId))
            {
                attackingIdentity = MySession.Static.Players.TryGetIdentity(shooterId);
            }

            //Log.Info($"ATTACKER DEBUG | Raw AttackerId: {info.AttackerId}");

            if (MyEntities.TryGetEntityById(info.AttackerId, out var attacker, true))
            {

                //Log.Info($"ATTACKER DEBUG | ID: {info.AttackerId} | Entity Type: {attacker?.GetType().FullName ?? "NULL"}");

                switch (attacker)
                {
                    case MyCubeBlock block:
                        attackingIdentity = MySession.Static.Players.TryGetIdentity(block.CubeGrid.BigOwners.FirstOrDefault());
                        break;
                    case MyVoxelBase _:

                        // exceptoion damages causes.
                        if (causeOfDeath.Equals("Explosion", StringComparison.OrdinalIgnoreCase))
                            break;

                        if (!Config.AnnounceCollisionDeath)
                            return;

                        causeOfDeath = GetRandomMessage(Config.VoxelMessages, "VoxelMessages", "collided with terrain");
                        victim = string.Empty;
                        attackingIdentity = character.GetIdentity();
                        break;
                    case MyCubeGrid grid:
                        if (!Config.AnnounceCollisionDeath) return;
                        causeOfDeath = GetRandomMessage(Config.GridMessages, "GridMessages", "was crushed by a grid");
                        attackingIdentity = MySession.Static.Players.TryGetIdentity(grid.BigOwners.FirstOrDefault());
                        break;
                    case IMyHandheldGunObject<MyGunBase> rifle:
                        attackingIdentity = MySession.Static.Players.TryGetIdentity(rifle.OwnerIdentityId);
                        break;
                    case IMyHandheldGunObject<MyToolBase> handTool:
                        attackingIdentity = MySession.Static.Players.TryGetIdentity(handTool.OwnerIdentityId);
                        break;
                }

            }
            if (causeOfDeath.Equals("suicide", StringComparison.OrdinalIgnoreCase) && Config.AnnounceSuicide)
            {
                causeOfDeath = GetRandomMessage(Config.SuicideMessages, "SuicideMessages", "gave up");
                victim = string.Empty;
                attackingIdentity = character.GetIdentity();
            }

            if (causeOfDeath.Equals("lowpressure", StringComparison.OrdinalIgnoreCase))
            {
                if (!Config.AnnounceSuffocationDeath) return;
                causeOfDeath = GetRandomMessage(Config.SuffocationMessages, "SuffocationMessages", "ran out of air");
                victim = string.Empty;
                attackingIdentity = character.GetIdentity();
            }

            if (causeOfDeath.Equals("Hunger", StringComparison.OrdinalIgnoreCase))
            {
                causeOfDeath = GetRandomMessage(Config.HungerMessages, "HungerMessages", "starved");
                victim = string.Empty;
                attackingIdentity = character.GetIdentity();
            }

            if (causeOfDeath.Equals("Radioactivity", StringComparison.OrdinalIgnoreCase))
            {
                causeOfDeath = GetRandomMessage(Config.RadioactivityMessages, "RadioactivityMessages", "succumbed to radiation");
                victim = string.Empty;
                attackingIdentity = character.GetIdentity();
            }
            if (causeOfDeath.Equals("Environment", StringComparison.OrdinalIgnoreCase))
            {
                causeOfDeath = GetRandomMessage(Config.EnvironmentMessages, "EnvironmentMessages", "was claimed by the environment");
                victim = string.Empty;
                attackingIdentity = character.GetIdentity();
            }

            if (causeOfDeath.Equals("Weather", StringComparison.OrdinalIgnoreCase))
            {
                causeOfDeath = GetRandomMessage(Config.WeatherMessages, "WeatherMessages", "was struck down by the weather");
                victim = string.Empty;
                attackingIdentity = character.GetIdentity();
            }
            if (causeOfDeath.Equals("Spider", StringComparison.OrdinalIgnoreCase) ||
                causeOfDeath.Equals("Wolf", StringComparison.OrdinalIgnoreCase))
            {
                causeOfDeath = GetRandomMessage(Config.CreatureDeathMessages, "CreatureDeathMessages", "was mauled");

                victim = string.Empty;

                attackingIdentity = character.GetIdentity();
            }

           // Log.Info($"DAMAGE DEBUG | Cause: {causeOfDeath} | Attacker: {(attackingIdentity?.DisplayName ?? "NULL")}");

            if (attackingIdentity == null) return;

            if (causeOfDeath.Equals("Bullet", StringComparison.OrdinalIgnoreCase) ||
                    causeOfDeath.Equals("Rocket", StringComparison.OrdinalIgnoreCase))
            {
                causeOfDeath = GetRandomMessage(Config.ProjectileMessages, "ProjectileMessages", "was shot");
            }

            if (causeOfDeath.Equals("Weld", StringComparison.OrdinalIgnoreCase))
            {
                causeOfDeath = GetRandomMessage(Config.WeldMessages, "WeldMessages", "was welded to death");
            }

            if (causeOfDeath.Equals("Drill", StringComparison.OrdinalIgnoreCase))
            {
                causeOfDeath = GetRandomMessage(Config.DrillMessages, "DrillMessages", "was drilled");
            }

            if (causeOfDeath.Equals("Explosion", StringComparison.OrdinalIgnoreCase))
            {
                causeOfDeath = GetRandomMessage(Config.ExplosionMessages, "ExplosionMessages", "was blown up");
            }

            if (causeOfDeath.Equals("Grind", StringComparison.OrdinalIgnoreCase))
            {
                causeOfDeath = GetRandomMessage(Config.GrindMessages, "GrindMessages", "was ground up");
            }

            if (causeOfDeath.Equals("Thruster", StringComparison.OrdinalIgnoreCase))
            {
                causeOfDeath = GetRandomMessage(Config.ThrusterMessages, "ThrusterMessages", "was cooked by a thruster");
                victim = string.Empty;
                attackingIdentity = character.GetIdentity();
            }

            // If the attacker is a player, get their Steam ID

            var attackerSteamId = MySession.Static.Players.TryGetSteamId(attackingIdentity.IdentityId);

            // Check if the victim and attacker are real players

            bool victimIsRealPlayer = victim_is_real_player;
            bool attackerIsRealPlayer = IsPlayerReal(attackerSteamId);

            // NPC killed a player
            if (victimIsRealPlayer && !attackerIsRealPlayer && !Config.AnnounceNPCKills)
                return;

            // Player killed an NPC
            if (!victimIsRealPlayer && attackerIsRealPlayer && !Config.AnnounceNPCDeaths)
                return;

            if (!victimIsRealPlayer)
                victim = $"NPC {victim}";
            string attackerName = attackerIsRealPlayer ? attackingIdentity.DisplayName : $"NPC {attackingIdentity.DisplayName}";

            Log.Info($"DeathCounterRecounted DEBUG | FinalMessage={attackerName} {causeOfDeath} {victim}");

            SendServerMessage($"{attackerName} {causeOfDeath} {victim}");

            if (DeathCounterRecounted.TryGetValue(steamId, out var deaths))
            {
                Log.Info($"{character.DisplayName} died = {deaths} total death");
            }
            if (!attackerIsRealPlayer)
                return;

            if (((steamId <= 0 || attackerSteamId <= 0) && string.IsNullOrEmpty(victim)) ||
                steamId == attackerSteamId) return;

            DeathStreak.TryRemove(attackerSteamId, out _);
            if (_lastKiller == attackerSteamId)
            {
                KillStreak.AddOrUpdate(attackerSteamId, 2, (l, i) => i + 1);

                SendServerMessage($"{attackingIdentity.DisplayName} on {KillStreak[attackerSteamId]} kill streak");


            }
            else
            {
                KillStreak.Clear();
                KillStreak[attackerSteamId] = 1;
            }

            _lastKiller = attackerSteamId;
        }
    }

}
