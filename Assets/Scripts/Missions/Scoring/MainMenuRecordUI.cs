using UnityEngine;
using UnityEngine.UI;

// Khung kỷ lục cá nhân ở menu chính: điểm, hạng và thời gian của lượt thắng giữ kỷ lục; chưa có thì ẩn.
public class MainMenuRecordUI : MonoBehaviour
{
    [SerializeField] private Text scoreText;
    [SerializeField] private Text playTimeText;

    private void Start()
    {
        MissionRecordsSave.Data record = MissionRecordsSave.Load();
        if (!record.HasRecord())
        {
            Hide();
            return;
        }

        UpdateVisual(record);
        Show();
    }

    private void UpdateVisual(MissionRecordsSave.Data record)
    {
        scoreText.text = record.score + "  ·  RANK " + record.grade;
        playTimeText.text = "Clear time  " + FormatTime(record.playTime);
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
