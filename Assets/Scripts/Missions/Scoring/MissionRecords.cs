using System;
using UnityEngine;

// Kỷ lục cá nhân lưu bằng PlayerPrefs: điểm cao nhất (kèm hạng) và thời gian thắng nhanh nhất.
// Được tạo cùng GameManager (GameManager.AutoCreate).
public class MissionRecords : MonoBehaviour
{
    private const string PLAYER_PREFS_BEST_SCORE = "MissionBestScore";
    private const string PLAYER_PREFS_BEST_GRADE = "MissionBestGrade";
    private const string PLAYER_PREFS_FASTEST_WIN_TIME = "MissionFastestWinTime";

    public static MissionRecords Instance { get; private set; }

    public event EventHandler<OnRecordsUpdatedEventArgs> OnRecordsUpdated;
    public class OnRecordsUpdatedEventArgs : EventArgs
    {
        public bool isNewBestScore;
        public bool isNewFastestWin;
    }

    private int bestScore;
    private MissionResult.Grade bestGrade;
    private float fastestWinTime;

    private void Awake()
    {
        if (Instance != null)
        {
            Debug.LogError("There is more than one MissionRecords instance");
        }
        Instance = this;

        LoadRecords();
    }

    private void Start()
    {
        MissionStats.Instance.OnMissionEvaluated += MissionStats_OnMissionEvaluated;
    }

    private void OnDestroy()
    {
        if (MissionStats.Instance != null)
        {
            MissionStats.Instance.OnMissionEvaluated -= MissionStats_OnMissionEvaluated;
        }
        if (Instance == this)
        {
            Instance = null;
        }
    }

    private void MissionStats_OnMissionEvaluated(object sender, MissionStats.OnMissionEvaluatedEventArgs e)
    {
        bool isNewBestScore = TryUpdateBestScore(e.missionResult);
        bool isNewFastestWin = TryUpdateFastestWin(e.missionResult);

        if (isNewBestScore || isNewFastestWin)
        {
            SaveRecords();
        }

        OnRecordsUpdated?.Invoke(this, new OnRecordsUpdatedEventArgs
        {
            isNewBestScore = isNewBestScore,
            isNewFastestWin = isNewFastestWin
        });
    }

    private bool TryUpdateBestScore(MissionResult missionResult)
    {
        if (missionResult.totalScore <= bestScore) return false;

        bestScore = missionResult.totalScore;
        bestGrade = missionResult.grade;
        return true;
    }

    private bool TryUpdateFastestWin(MissionResult missionResult)
    {
        if (!missionResult.won) return false;
        if (HasFastestWinTime() && missionResult.playTime >= fastestWinTime) return false;

        fastestWinTime = missionResult.playTime;
        return true;
    }

    private void LoadRecords()
    {
        bestScore = PlayerPrefs.GetInt(PLAYER_PREFS_BEST_SCORE, 0);
        bestGrade = (MissionResult.Grade)PlayerPrefs.GetInt(PLAYER_PREFS_BEST_GRADE, (int)MissionResult.Grade.D);
        fastestWinTime = PlayerPrefs.GetFloat(PLAYER_PREFS_FASTEST_WIN_TIME, 0f);
    }

    private void SaveRecords()
    {
        PlayerPrefs.SetInt(PLAYER_PREFS_BEST_SCORE, bestScore);
        PlayerPrefs.SetInt(PLAYER_PREFS_BEST_GRADE, (int)bestGrade);
        PlayerPrefs.SetFloat(PLAYER_PREFS_FASTEST_WIN_TIME, fastestWinTime);
        PlayerPrefs.Save();
    }

    public bool HasBestScore()
    {
        return bestScore > 0;
    }

    public int GetBestScore()
    {
        return bestScore;
    }

    public MissionResult.Grade GetBestGrade()
    {
        return bestGrade;
    }

    public bool HasFastestWinTime()
    {
        return fastestWinTime > 0f;
    }

    public float GetFastestWinTime()
    {
        return fastestWinTime;
    }
}
