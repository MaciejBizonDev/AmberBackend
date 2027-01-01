namespace AmberBackend.Combat
{
    /// <summary>
    /// Passive regeneration, in percent of the maximum per second (1 = 1%). 0 = none.
    /// </summary>
    public class RegenRates
    {
        public float HpInCombat { get; set; }
        public float HpOutOfCombat { get; set; }
        public float ManaInCombat { get; set; }
        public float ManaOutOfCombat { get; set; }

        public RegenRates() { }

        /// <summary>Same rates in and out of combat.</summary>
        public RegenRates(float hp, float mana)
        {
            HpInCombat = HpOutOfCombat = hp;
            ManaInCombat = ManaOutOfCombat = mana;
        }
    }
}
