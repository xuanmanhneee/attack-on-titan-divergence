using System;
using UnityEngine;

// Đếm số liệu một lượt chơi và chấm điểm khi trận kết thúc.
// Được tạo cùng GameManager (GameManager.AutoCreate); chỉ đếm khi đang ở trạng thái Playing.
public class MissionStats : MonoBehaviour
{
    private const string MISSION_SCORING_RESOURCE_PATH = "Missions/MissionScoring";

    public static MissionStats Instance { get; private set; }

    public event EventHandler<OnMissionEvaluatedEventArgs> OnMissionEvaluated;
    public class OnMissionEvaluatedEventArgs : EventArgs
    {
        public MissionResult missionResult;
    }

    private MissionScoringSO missionScoringSO;
    private GameManager gameManager;
    private ODMController odmController;
    private Health playerHealth;

    private int titanKills;
    private int napeKills;
    private int slashCount;
    private int slashHitCount;
    private float damageTaken;
    private float gasUsed;
    private float topSpeed;
    private float lastGasAmount;
    private bool hasLastGasAmount;

    private void Awake()
    {
        if (Instance != null)
        {
            Debug.LogError("There is more than one MissionStats instance");
        }
        Instance = this;

        missionScoringSO = Resources.Load<MissionScoringSO>(MISSION_SCORING_RESOURCE_PATH);
        if (missionScoringSO == null)
        {
            Debug.LogError("Missing MissionScoringSO at Resources/" + MISSION_SCORING_RESOURCE_PATH);
        }
    }

    private void Start()
    {
        gameManager = GetComponent<GameManager>();
        odmController = FindAnyObjectByType<ODMController>();
        playerHealth = odmController.GetComponent<Health>();

        gameManager.OnGameEnded += GameManager_OnGameEnded;
        playerHealth.Damaged += PlayerHealth_Damaged;
        PlayerCombat.OnAnySlash += PlayerCombat_OnAnySlash;
        Titan.Killed += Titan_Killed;
    }

    private void OnDestroy()
    {
        if (gameManager != null)
        {
            gameManager.OnGameEnded -= GameManager_OnGameEnded;
        }
        if (playerHealth != null)
        {
            playerHealth.Damaged -= PlayerHealth_Damaged;
        }
        PlayerCombat.OnAnySlash -= PlayerCombat_OnAnySlash;
        Titan.Killed -= Titan_Killed;
        if (Instance == this)
        {
            Instance = null;
        }
    }

    private void Update()
    {
        if (!IsCounting())
        {
            hasLastGasAmount = false;
            return;
        }

        TrackGasUsed();
        TrackTopSpeed();
    }

    private void GameManager_OnGameEnded(object sender, GameManager.OnGameEndedEventArgs e)
    {
        MissionResult missionResult = EvaluateMission(e.won);

        OnMissionEvaluated?.Invoke(this, new OnMissionEvaluatedEventArgs
        {
            missionResult = missionResult
        });

        LogMissionResult(missionResult);
    }

    private void PlayerHealth_Damaged(float damageAmount)
    {
        if (!IsCounting()) return;

        damageTaken += damageAmount;
    }

    private void PlayerCombat_OnAnySlash(object sender, PlayerCombat.OnAnySlashEventArgs e)
    {
        if (!IsCounting()) return;

        slashCount++;
        if (e.hitTitan)
        {
            slashHitCount++;
        }
        if (e.killedByNape)
        {
            napeKills++;
        }
    }

    private void Titan_Killed(Titan titan)
    {
        if (!IsCounting()) return;

        titanKills++;
    }

    private bool IsCounting()
    {
        return gameManager != null && gameManager.Current == GameManager.State.Playing;
    }

    private void TrackGasUsed()
    {
        float gasAmount = odmController.GasNormalized * odmController.maxGas;

        // Chỉ cộng phần gas bị xả; nạp ở điểm tiếp tế (gas tăng) thì bỏ qua
        if (hasLastGasAmount && gasAmount < lastGasAmount)
        {
            gasUsed += lastGasAmount - gasAmount;
        }
        lastGasAmount = gasAmount;
        hasLastGasAmount = true;
    }

    private void TrackTopSpeed()
    {
        if (odmController.enabled && odmController.Speed > topSpeed)
        {
            topSpeed = odmController.Speed;
        }
    }

    private MissionResult EvaluateMission(bool won)
    {
        MissionResult missionResult = new MissionResult
        {
            won = won,
            playTime = gameManager.PlayTime,
            titanKills = titanKills,
            napeKills = Mathf.Min(napeKills, titanKills),
            slashCount = slashCount,
            slashHitCount = slashHitCount,
            damageTaken = damageTaken,
            gasTanksUsed = gasUsed / Mathf.Max(1f, odmController.maxGas),
            topSpeed = topSpeed,
        };

        missionResult.killScore = missionResult.titanKills * missionScoringSO.pointsPerKill;
        missionResult.napeKillBonus = missionResult.napeKills * missionScoringSO.pointsPerNapeKill;
        missionResult.accuracyBonus = Mathf.RoundToInt(missionScoringSO.accuracyBonusMax * missionResult.GetAccuracyNormalized());
        missionResult.damagePenalty = CalculateDamagePenalty();

        if (won)
        {
            missionResult.winBonus = missionScoringSO.winPoints;
            missionResult.timeBonus = CalculateTimeBonus(missionResult.playTime);
            missionResult.gasBonus = CalculateGasBonus(missionResult.gasTanksUsed);
        }

        int totalScore = missionResult.killScore
            + missionResult.napeKillBonus
            + missionResult.winBonus
            + missionResult.timeBonus
            + missionResult.accuracyBonus
            + missionResult.gasBonus
            - missionResult.damagePenalty;
        missionResult.totalScore = Mathf.Max(0, totalScore);
        missionResult.grade = GetGrade(missionResult.totalScore, won);

        return missionResult;
    }

    private int CalculateTimeBonus(float playTime)
    {
        float timeBonusRange = Mathf.Max(1f, missionScoringSO.timeBonusZeroSeconds - missionScoringSO.timeBonusFullSeconds);
        float timeBonusNormalized = Mathf.Clamp01((missionScoringSO.timeBonusZeroSeconds - playTime) / timeBonusRange);
        return Mathf.RoundToInt(missionScoringSO.timeBonusMax * timeBonusNormalized);
    }

    private int CalculateGasBonus(float gasTanksUsed)
    {
        float gasBonusNormalized = Mathf.Clamp01(1f - gasTanksUsed / Mathf.Max(0.01f, missionScoringSO.gasBonusZeroTanks));
        return Mathf.RoundToInt(missionScoringSO.gasBonusMax * gasBonusNormalized);
    }

    private int CalculateDamagePenalty()
    {
        float lostHealthBars = damageTaken / Mathf.Max(1f, playerHealth.maxHealth);
        int damagePenalty = Mathf.RoundToInt(missionScoringSO.damagePenaltyPerFullHealth * lostHealthBars);
        return Mathf.Min(missionScoringSO.damagePenaltyMax, damagePenalty);
    }

    private MissionResult.Grade GetGrade(int totalScore, bool won)
    {
        MissionResult.Grade grade;
        if (totalScore >= missionScoringSO.gradeSScore) grade = MissionResult.Grade.S;
        else if (totalScore >= missionScoringSO.gradeAScore) grade = MissionResult.Grade.A;
        else if (totalScore >= missionScoringSO.gradeBScore) grade = MissionResult.Grade.B;
        else if (totalScore >= missionScoringSO.gradeCScore) grade = MissionResult.Grade.C;
        else grade = MissionResult.Grade.D;

        // Enum xếp từ S (tốt nhất) tới D, nên hạng tệ hơn có giá trị lớn hơn
        if (!won && grade < missionScoringSO.bestGradeOnLoss)
        {
            grade = missionScoringSO.bestGradeOnLoss;
        }
        return grade;
    }

    private void LogMissionResult(MissionResult missionResult)
    {
        Debug.Log("[MissionStats] " + (missionResult.won ? "Won" : "Lost")
            + " | Grade " + missionResult.grade
            + " | Score " + missionResult.totalScore
            + "\nKills " + missionResult.titanKills + " (nape " + missionResult.napeKills + ")"
            + ", slashes hit " + missionResult.slashHitCount + "/" + missionResult.slashCount
            + ", time " + Mathf.RoundToInt(missionResult.playTime) + "s"
            + ", damage taken " + Mathf.RoundToInt(missionResult.damageTaken)
            + ", gas " + missionResult.gasTanksUsed.ToString("0.0") + " tanks"
            + ", top speed " + Mathf.RoundToInt(missionResult.topSpeed) + " m/s"
            + "\nKill +" + missionResult.killScore
            + ", nape +" + missionResult.napeKillBonus
            + ", win +" + missionResult.winBonus
            + ", time +" + missionResult.timeBonus
            + ", accuracy +" + missionResult.accuracyBonus
            + ", gas +" + missionResult.gasBonus
            + ", damage -" + missionResult.damagePenalty);
    }
}
