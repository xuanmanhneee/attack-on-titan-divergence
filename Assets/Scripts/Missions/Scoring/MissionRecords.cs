using System;
using UnityEngine;

// Kỷ lục cá nhân: điểm cao nhất (kèm hạng) và thời gian thắng nhanh nhất; lưu qua MissionRecordsSave.
// Được tạo cùng GameManager (GameManager.AutoCreate).
public class MissionRecords : MonoBehaviour
{
    public static MissionRecords Instance { get; private set; }

    public event EventHandler<OnRecordsUpdatedEventArgs> OnRecordsUpdated;
    public class OnRecordsUpdatedEventArgs : EventArgs
    {
        public bool isNewBestScore;
        public bool isNewFastestWin;
    }

    private MissionRecordsSave.Data records;

    private void Awake()
    {
        if (Instance != null)
        {
            Debug.LogError("There is more than one MissionRecords instance");
        }
        Instance = this;

        records = MissionRecordsSave.Load();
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
            MissionRecordsSave.Save(records);
        }

        OnRecordsUpdated?.Invoke(this, new OnRecordsUpdatedEventArgs
        {
            isNewBestScore = isNewBestScore,
            isNewFastestWin = isNewFastestWin
        });
    }

    private bool TryUpdateBestScore(MissionResult missionResult)
    {
        if (missionResult.totalScore <= records.bestScore) return false;

        records.bestScore = missionResult.totalScore;
        records.bestGrade = missionResult.grade;
        return true;
    }

    private bool TryUpdateFastestWin(MissionResult missionResult)
    {
        if (!missionResult.won) return false;
        if (records.HasFastestWinTime() && missionResult.playTime >= records.fastestWinTime) return false;

        records.fastestWinTime = missionResult.playTime;
        return true;
    }

    public bool HasBestScore()
    {
        return records.HasBestScore();
    }

    public int GetBestScore()
    {
        return records.bestScore;
    }

    public MissionResult.Grade GetBestGrade()
    {
        return records.bestGrade;
    }

    public bool HasFastestWinTime()
    {
        return records.HasFastestWinTime();
    }

    public float GetFastestWinTime()
    {
        return records.fastestWinTime;
    }
}
