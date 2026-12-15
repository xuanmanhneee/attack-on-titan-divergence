using UnityEngine;

[CreateAssetMenu(fileName = "MissionScoring", menuName = "Missions/Mission Scoring")]
public class MissionScoringSO : ScriptableObject
{
    [Header("Điểm cộng")]
    public int pointsPerKill = 100;
    public int pointsPerNapeKill = 50;
    public int winPoints = 1000;

    [Header("Thưởng thời gian (chỉ khi thắng)")]
    public int timeBonusMax = 1000;
    public float timeBonusFullSeconds = 300f;
    public float timeBonusZeroSeconds = 900f;

    [Header("Thưởng chém chính xác")]
    public int accuracyBonusMax = 500;

    [Header("Thưởng tiết kiệm gas (chỉ khi thắng)")]
    public int gasBonusMax = 300;
    public float gasBonusZeroTanks = 4f;

    [Header("Trừ điểm khi mất máu")]
    public int damagePenaltyPerFullHealth = 400;
    public int damagePenaltyMax = 800;

    [Header("Ngưỡng xếp hạng")]
    public int gradeSScore = 4000;
    public int gradeAScore = 3200;
    public int gradeBScore = 2400;
    public int gradeCScore = 1600;
    public MissionResult.Grade bestGradeOnLoss = MissionResult.Grade.C;
}
