namespace AmberBackend.Combat
{
    /// <summary>Players and enemies fight each other. Neutral entities (NPCs) fight nobody.</summary>
    public enum Team
    {
        Neutral,
        Player,
        Enemy
    }

    public class PlayerStats
    {
        public string PlayerId { get; set; }
        public int Hp { get; set; }
        public int MaxHp { get; set; }
        public int Mana { get; set; }
        public int MaxMana { get; set; }
        public int Level { get; set; }
        public int AttackPower { get; set; }
        public bool IsAttackable { get; set; } = true;
        public Team Team { get; set; } = Team.Neutral;

        // Regeneration and combat state
        private const double CombatSeconds = 5;   // in combat until this long after the last combat event
        public RegenRates Regen { get; set; } = new RegenRates();
        public bool HasRegenerated { get; set; }  // since the last stats broadcast
        private System.DateTime _lastCombatAt = System.DateTime.MinValue;
        private float _hpCarry;    // fractions of a point, so low rates still add up correctly
        private float _manaCarry;

        public bool IsInCombat => (System.DateTime.UtcNow - _lastCombatAt).TotalSeconds < CombatSeconds;

        public PlayerStats()
        {
            // Default starting stats
            Hp = 10000;
            MaxHp = 10000;
            Mana = 50;
            MaxMana = 50;
            Level = 1;
            AttackPower = 10;
        }

        public void TakeDamage(int amount)
        {
            Hp = System.Math.Max(0, Hp - amount);
        }

        public void Heal(int amount)
        {
            Hp = System.Math.Min(MaxHp, Hp + amount);
        }

        public void EnterCombat()
        {
            _lastCombatAt = System.DateTime.UtcNow;
        }

        public void Regenerate(float deltaSeconds)
        {
            bool inCombat = IsInCombat;
            int hp = RegenPoints(Hp, MaxHp, inCombat ? Regen.HpInCombat : Regen.HpOutOfCombat, deltaSeconds, ref _hpCarry);
            int mana = RegenPoints(Mana, MaxMana, inCombat ? Regen.ManaInCombat : Regen.ManaOutOfCombat, deltaSeconds, ref _manaCarry);

            if (hp == 0 && mana == 0)
                return;

            Hp += hp;
            Mana += mana;
            HasRegenerated = true;
        }

        private static int RegenPoints(int current, int max, float percentPerSecond, float deltaSeconds, ref float carry)
        {
            if (current >= max)
            {
                carry = 0f;
                return 0;
            }

            carry += max * percentPerSecond / 100f * deltaSeconds;
            int points = (int)carry;
            carry -= points;
            return System.Math.Min(points, max - current);
        }

        public bool IsDead => Hp <= 0;
    }
}