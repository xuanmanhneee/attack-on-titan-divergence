using UnityEngine;
using UnityEngine.UI;

// Bảng tổng kết cuối trận: số liệu, hạng và điểm. Nằm đè lên khung số liệu của trang kết quả (MangaMenu).
public class MissionResultUI : MonoBehaviour
{
    [SerializeField] private Text titanKillsText;
    [SerializeField] private Text accuracyText;
    [SerializeField] private Text playTimeText;
    [SerializeField] private Text damageTakenText;
    [SerializeField] private Text gasUsedText;
    [SerializeField] private Text topSpeedText;
    [SerializeField] private Text gradeText;
    [SerializeField] private Text scoreText;
    [SerializeField] private Text recordText;
    [SerializeField] private GameObject newRecordGameObject;

    [SerializeField] private Color highGradeColor;
    [SerializeField] private Color normalGradeColor;
    [SerializeField] private Color lowGradeColor;

    private void Awake()
    {
        // Font manga là font hệ thống tạo lúc chạy nên không lưu được trong prefab (giống SettingsMenu)
        foreach (Text text in GetComponentsInChildren<Text>(true))
        {
            if (text == gradeText) continue;
            text.font = MangaStyle.Font;
        }
    }

    private void Start()
    {
        MissionStats.Instance.OnMissionEvaluated += MissionStats_OnMissionEvaluated;
        MissionRecords.Instance.OnRecordsUpdated += MissionRecords_OnRecordsUpdated;

        newRecordGameObject.SetActive(false);
        Hide();
    }

    private void OnDestroy()
    {
        if (MissionStats.Instance != null)
        {
            MissionStats.Instance.OnMissionEvaluated -= MissionStats_OnMissionEvaluated;
        }
        if (MissionRecords.Instance != null)
        {
            MissionRecords.Instance.OnRecordsUpdated -= MissionRecords_OnRecordsUpdated;
        }
    }

    private void MissionStats_OnMissionEvaluated(object sender, MissionStats.OnMissionEvaluatedEventArgs e)
    {
        UpdateVisual(e.missionResult);
        Show();
    }

    private void MissionRecords_OnRecordsUpdated(object sender, MissionRecords.OnRecordsUpdatedEventArgs e)
    {
        UpdateRecordVisual();
        newRecordGameObject.SetActive(e.isNewBestScore || e.isNewFastestWin);
    }

    private void UpdateRecordVisual()
    {
        MissionRecords missionRecords = MissionRecords.Instance;
        if (!missionRecords.HasBestScore() && !missionRecords.HasFastestWinTime())
        {
            recordText.text = "Chưa có kỷ lục";
            return;
        }

        string record = "Kỷ lục";
        if (missionRecords.HasBestScore())
        {
            record += "  " + missionRecords.GetBestScore() + " (" + missionRecords.GetBestGrade() + ")";
        }
        if (missionRecords.HasFastestWinTime())
        {
            record += "  ·  " + FormatTime(missionRecords.GetFastestWinTime());
        }
        recordText.text = record;
    }

    private void UpdateVisual(MissionResult missionResult)
    {
        titanKillsText.text = missionResult.titanKills + "  <size=22>(gáy " + missionResult.napeKills + ")</size>";
        accuracyText.text = Mathf.RoundToInt(missionResult.GetAccuracyNormalized() * 100f) + "%  <size=22>(" + missionResult.slashHitCount + "/" + missionResult.slashCount + ")</size>";
        playTimeText.text = FormatTime(missionResult.playTime);
        damageTakenText.text = Mathf.RoundToInt(missionResult.damageTaken).ToString();
        gasUsedText.text = missionResult.gasTanksUsed.ToString("0.0") + " bình";
        topSpeedText.text = Mathf.RoundToInt(missionResult.topSpeed) + " m/s";

        gradeText.text = missionResult.grade.ToString();
        gradeText.color = GetGradeColor(missionResult.grade);
        scoreText.text = missionResult.totalScore + " ĐIỂM";
    }

    private string FormatTime(float seconds)
    {
        int totalSeconds = Mathf.RoundToInt(seconds);
        return (totalSeconds / 60).ToString("00") + ":" + (totalSeconds % 60).ToString("00");
    }

    private Color GetGradeColor(MissionResult.Grade grade)
    {
        switch (grade)
        {
            case MissionResult.Grade.S:
            case MissionResult.Grade.A:
                return highGradeColor;
            case MissionResult.Grade.D:
                return lowGradeColor;
            default:
                return normalGradeColor;
        }
    }

    private void Show()
    {
        gameObject.SetActive(true);
    }

    private void Hide()
    {
        gameObject.SetActive(false);
    }
}
