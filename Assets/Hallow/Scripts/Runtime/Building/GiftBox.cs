using Hallow.Combat;
using Hallow.Core;
using Hallow.Player;
using UnityEngine;

namespace Hallow.Building
{
    /// <summary>A glowing present dropped by the <see cref="GiftTree"/>. Whoever opens it (E) gets a random
    /// survival reward: coins for the team, a better gun, grenades, a medkit (+max HP) or a repair kit
    /// that fixes every door, window and turret.</summary>
    public class GiftBox : Interactable
    {
        [SerializeField] Transform visual;
        [SerializeField] Light glow;
        [SerializeField] float bob = 0.12f;

        float baseIntensity, seed;
        Vector3 visualRest;
        bool used;

        void Awake()
        {
            useRange = 2.4f;
            seed = Random.value * 10f;
            if (visual != null) visualRest = visual.localPosition;
            if (glow != null) baseIntensity = glow.intensity;
        }

        void Update()
        {
            float t = Time.time + seed;
            if (visual != null)
            {
                visual.localPosition = visualRest + Vector3.up * (Mathf.Sin(t * 2.2f) * bob + bob);
                visual.Rotate(0f, 45f * Time.deltaTime, 0f, Space.World);
            }
            if (glow != null) glow.intensity = baseIntensity * (0.7f + 0.3f * Mathf.Sin(t * 5f));
        }

        public override bool Describe(PlayerLife who, out string text, out int cost)
        {
            cost = -1;
            text = used ? null : "Archa sovg'asini ochish";
            return !used;
        }

        public override void ServerUse(PlayerLife who)
        {
            if (used || who == null || !IsSpawned) return;
            used = true;
            var w = who.GetComponent<PlayerWeapon>();
            string msg = Apply(Roll(w == null || w.Heavy.Value), who, w);
            FxManager.Instance?.Impact(transform.position + Vector3.up * 0.6f, Vector3.up, ImpactKind.Sparks);
            Gm?.Announce(msg);
            NetworkObject.Despawn(true);
        }

        /// <summary>Weighted pick; no gun once the player has the machine gun.</summary>
        public static GiftReward Roll(bool hasMachineGun)
        {
            int coins = 26, gun = hasMachineGun ? 0 : 20, grenades = 26, medkit = 14, kit = 14;
            int r = Random.Range(0, coins + gun + grenades + medkit + kit);
            if ((r -= coins) < 0) return GiftReward.Coins;
            if ((r -= gun) < 0) return GiftReward.Weapon;
            if ((r -= grenades) < 0) return GiftReward.Grenades;
            if ((r -= medkit) < 0) return GiftReward.Medkit;
            return GiftReward.RepairKit;
        }

        /// <summary>Server: give the reward, returns the announcement.</summary>
        public static string Apply(GiftReward reward, PlayerLife who, PlayerWeapon w)
        {
            var gm = GameManager.Instance;
            string name = who.DisplayName;
            switch (reward)
            {
                case GiftReward.Weapon when w != null && w.ServerUnlockHeavy():
                    return $"Archa sovg'asi: {name} {PlayerWeapon.Tiers[PlayerWeapon.MachineGun].name} oldi! (Q)";
                case GiftReward.Grenades when w != null:
                {
                    int n = w.ServerAddGrenades(3);
                    if (n > 0) return $"Archa sovg'asi: {name} {n} ta granata oldi! (G)";
                    goto default;
                }
                case GiftReward.Medkit:
                    who.Health.SetMax(who.Health.MaxHp + 25f, false);
                    who.Health.ServerRestore();
                    return $"Archa sovg'asi: aptechka! {name} to'liq davolandi, maks. sog'liq +25";
                case GiftReward.RepairKit:
                    foreach (var b in Breach.Active)
                        if (b != null) b.ServerRestoreAll();
                    foreach (var s in Structure.Active)
                        if (s != null && !s.Health.IsDead) s.Health.ServerRestore();
                    CampusBuilding.Instance?.Health.ServerHeal(300f);
                    return "Archa sovg'asi: ta'mirlash to'plami! Barcha eshik, deraza va turretlar tuzatildi";
                default:
                {
                    int amount = Random.Range(12, 23) * 10;
                    gm?.ServerAddCoins(amount);
                    return $"Archa sovg'asi: +{amount} tanga!";
                }
            }
        }
    }
}
