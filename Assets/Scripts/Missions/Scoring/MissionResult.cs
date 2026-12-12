public class MissionResult
{
    public enum Grade
    {
        S,
        A,
        B,
        C,
        D,
    }

    public bool won;
    public float playTime;
    public int titanKills;
    public int napeKills;
    public int slashCount;
    public int slashHitCount;
    public float damageTaken;
    public float gasTanksUsed;
    public float topSpeed;

    public int killScore;
    public int napeKillBonus;
    public int winBonus;
    public int timeBonus;
    public int accuracyBonus;
    public int gasBonus;
    public int damagePenalty;
    public int totalScore;
    public Grade grade;

    public float GetAccuracyNormalized()
    {
        return slashCount > 0 ? (float)slashHitCount / slashCount : 0f;
    }
}
