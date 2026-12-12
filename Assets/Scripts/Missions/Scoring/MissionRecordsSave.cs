using UnityEngine;

// Đọc/ghi kỷ lục bằng PlayerPrefs. Dùng chung cho MissionRecords (trong trận) và MainMenuRecordUI (menu chính).
// Kỷ lục chỉ tính lượt thắng: điểm cao nhất, kèm hạng và thời gian của chính lượt đó.
public static class MissionRecordsSave
{
    private const string PLAYER_PREFS_RECORD_SCORE = "MissionRecordScore";
    private const string PLAYER_PREFS_RECORD_GRADE = "MissionRecordGrade";
    private const string PLAYER_PREFS_RECORD_PLAY_TIME = "MissionRecordPlayTime";

    public class Data
    {
        public int score;
        public MissionResult.Grade grade;
        public float playTime;

        public bool HasRecord()
        {
            return playTime > 0f;
        }
    }

    public static Data Load()
    {
        return new Data
        {
            score = PlayerPrefs.GetInt(PLAYER_PREFS_RECORD_SCORE, 0),
            grade = (MissionResult.Grade)PlayerPrefs.GetInt(PLAYER_PREFS_RECORD_GRADE, (int)MissionResult.Grade.D),
            playTime = PlayerPrefs.GetFloat(PLAYER_PREFS_RECORD_PLAY_TIME, 0f),
        };
    }

    public static void Save(Data data)
    {
        PlayerPrefs.SetInt(PLAYER_PREFS_RECORD_SCORE, data.score);
        PlayerPrefs.SetInt(PLAYER_PREFS_RECORD_GRADE, (int)data.grade);
        PlayerPrefs.SetFloat(PLAYER_PREFS_RECORD_PLAY_TIME, data.playTime);
        PlayerPrefs.Save();
    }
}
