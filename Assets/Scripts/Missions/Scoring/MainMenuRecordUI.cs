using UnityEngine;
using UnityEngine.UI;

// Khung kỷ lục cá nhân ở menu chính: có kỷ lục thì hiện, chưa có thì ẩn.
public class MainMenuRecordUI : MonoBehaviour
{
    [SerializeField] private Text bestScoreText;
    [SerializeField] private Text fastestWinText;

    private void Start()
    {
        MissionRecordsSave.Data records = MissionRecordsSave.Load();
        if (!records.HasAnyRecord())
        {
            Hide();
            return;
        }

        UpdateVisual(records);
        Show();
    }

    private void UpdateVisual(MissionRecordsSave.Data records)
    {
        bestScoreText.text = records.bestScore + "  ·  RANK " + records.bestGrade;
        fastestWinText.text = records.HasFastestWinTime()
            ? "Fastest win  " + FormatTime(records.fastestWinTime)
            : "No victory yet";
    }

    private string FormatTime(float seconds)
    {
        int totalSeconds = Mathf.RoundToInt(seconds);
        return (totalSeconds / 60).ToString("00") + ":" + (totalSeconds % 60).ToString("00");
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
