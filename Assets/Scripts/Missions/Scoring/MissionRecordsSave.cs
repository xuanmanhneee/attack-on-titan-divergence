using UnityEngine;

// Đọc/ghi kỷ lục bằng PlayerPrefs. Dùng chung cho MissionRecords (trong trận) và MainMenuRecordUI (menu chính).
public static class MissionRecordsSave
{
    private const string PLAYER_PREFS_BEST_SCORE = "MissionBestScore";
    private const string PLAYER_PREFS_BEST_GRADE = "MissionBestGrade";
    private const string PLAYER_PREFS_FASTEST_WIN_TIME = "MissionFastestWinTime";

    public class Data
    {
        public int bestScore;
        public MissionResult.Grade bestGrade;
        public float fastestWinTime;

        public bool HasBestScore()
        {
            return bestScore > 0;
        }

        public bool HasFastestWinTime()
        {
            return fastestWinTime > 0f;
        }

        public bool HasAnyRecord()
        {
            return HasBestScore() || HasFastestWinTime();
        }
    }

    public static Data Load()
    {
        return new Data
        {
            bestScore = PlayerPrefs.GetInt(PLAYER_PREFS_BEST_SCORE, 0),
            bestGrade = (MissionResult.Grade)PlayerPrefs.GetInt(PLAYER_PREFS_BEST_GRADE, (int)MissionResult.Grade.D),
            fastestWinTime = PlayerPrefs.GetFloat(PLAYER_PREFS_FASTEST_WIN_TIME, 0f),
        };
    }

    public static void Save(Data data)
    {
        PlayerPrefs.SetInt(PLAYER_PREFS_BEST_SCORE, data.bestScore);
        PlayerPrefs.SetInt(PLAYER_PREFS_BEST_GRADE, (int)data.bestGrade);
        PlayerPrefs.SetFloat(PLAYER_PREFS_FASTEST_WIN_TIME, data.fastestWinTime);
        PlayerPrefs.Save();
    }
}
