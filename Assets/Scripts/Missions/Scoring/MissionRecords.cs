using System;
using UnityEngine;

// Kỷ lục cá nhân: chỉ lượt thắng mới được so, điểm cao hơn thì lưu điểm, hạng và thời gian của lượt đó.
// Được tạo cùng GameManager (GameManager.AutoCreate).
public class MissionRecords : MonoBehaviour
{
    public static MissionRecords Instance { get; private set; }

    public event EventHandler<OnRecordEvaluatedEventArgs> OnRecordEvaluated;
    public class OnRecordEvaluatedEventArgs : EventArgs
    {
        public bool isNewRecord;
        public MissionRecordsSave.Data previousRecord;
    }

    private MissionRecordsSave.Data record;

    private void Awake()
    {
        if (Instance != null)
        {
            Debug.LogError("There is more than one MissionRecords instance");
        }
        Instance = this;

        record = MissionRecordsSave.Load();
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
        MissionRecordsSave.Data previousRecord = record;
        bool isNewRecord = IsNewRecord(e.missionResult);

        if (isNewRecord)
        {
            record = new MissionRecordsSave.Data
            {
                score = e.missionResult.totalScore,
                grade = e.missionResult.grade,
                playTime = e.missionResult.playTime
            };
            MissionRecordsSave.Save(record);
        }

        OnRecordEvaluated?.Invoke(this, new OnRecordEvaluatedEventArgs
        {
            isNewRecord = isNewRecord,
            previousRecord = previousRecord
        });
    }

    private bool IsNewRecord(MissionResult missionResult)
    {
        if (!missionResult.won) return false;
        if (!record.HasRecord()) return true;

        return missionResult.totalScore > record.score;
    }
}
