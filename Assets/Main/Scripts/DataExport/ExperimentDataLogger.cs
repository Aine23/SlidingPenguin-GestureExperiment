using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// 実験データを記録し、CSV形式で出力するクラス。
///
/// 出力先（Application.persistentDataPath 以下）：
///   experiment/{SessionId}/{日時}_{Mode}_{Condition}_p{プレイ番号}/
///       session_info.csv   … このプレイの情報（1行）
///       game_result.csv    … ゲーム成績（1行）
///       input_log.csv      … フレーム毎の操作ログ
///   experiment/all_results.csv … 全プレイの成績を1行ずつ追記した一覧（集計用）
///
/// 以前の版からの変更点：
///   - 1プレイごとに別フォルダへ出力する（同じIDで複数条件・複数プレイを行っても上書きしない）
///   - クリア時だけでなく、ゲームオーバー時・中断時にも出力する（outcome 列で区別）
///   - total_score を ScoreManager から取得する
///   - モード（Main/Pilot）・プレイ番号・ステージを記録する
///   - プレイ時間は「実際に操作できる間」だけ数える（コース紹介やカウントダウンを含めない）
///
/// 呼び出し側（PlayerController など）の使い方はこれまでと同じ：
///   StartSession() → 毎フレーム LogInput() → クリア時 NotifyClear() と EndSession()
/// </summary>
public class ExperimentDataLogger : MonoBehaviour
{
    public static ExperimentDataLogger Instance { get; private set; }

    // ===== 内部状態 =====
    private string sessionId;
    private InputCondition condition;
    private ExperimentMode mode;
    private int playNumber;
    private string stageName;
    private DateTime sessionStartTime;
    private bool isRecording = false;

    // 操作ログのバッファ
    private readonly List<InputLogEntry> inputLogBuffer = new List<InputLogEntry>();

    // ゲーム成績
    private int courseOutCount = 0;
    private float playTime = 0f;
    private bool isClear = false;

    // ゲームオーバー検出用
    private GameStateMachine gameStateMachine;

    // ===== 操作ログ1件分 =====
    private struct InputLogEntry
    {
        public float time;
        public int frame;
        public float dirX;
        public float dirZ;
        public float dirMagnitude;
    }

    // ===== Unity ライフサイクル =====

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    private void Update()
    {
        if (!isRecording) { return; }

        // クリア判定（ゲーム側がクリア状態に入ったら覚えておく）
        if (ScoreManager.Instance != null && ScoreManager.Instance.isStageCleared)
        {
            isClear = true;
        }

        // ゲームオーバー検出：操作が始まった後に GameOverCanvas が表示されたら終了とみなす
        if (playTime > 0f && !isClear)
        {
            if (gameStateMachine == null)
            {
                gameStateMachine = FindObjectOfType<GameStateMachine>();
            }
            if (gameStateMachine != null
                && gameStateMachine.GameOverCanvas != null
                && gameStateMachine.GameOverCanvas.activeInHierarchy)
            {
                Finish("gameover");
            }
        }
    }

    private void OnDestroy()
    {
        // シーンを離れる時点でまだ記録中なら、ここで出力する。
        //   クリア演出の途中でシーンが切り替わった場合 → clear
        //   ポーズメニューからタイトルへ戻った・リトライした場合 → aborted
        if (isRecording)
        {
            Finish(isClear ? "clear" : "aborted");
        }
        if (Instance == this) { Instance = null; }
    }

    // ===== 公開API =====

    /// <summary>ゲーム開始時に呼ぶ。記録を開始する。</summary>
    public void StartSession()
    {
        if (ExperimentManager.Instance == null || !ExperimentManager.Instance.IsInitialized)
        {
            Debug.LogError("[ExperimentDataLogger] ExperimentManagerが未初期化です。");
            return;
        }

        sessionId = ExperimentManager.Instance.SessionId;
        condition = ExperimentManager.Instance.Condition;
        mode = ExperimentManager.Instance.Mode;
        playNumber = ExperimentManager.Instance.PlayNumber;
        stageName = StageGenerator.GetStageType().ToString();
        sessionStartTime = DateTime.Now;
        playTime = 0f;
        courseOutCount = 0;
        isClear = false;
        inputLogBuffer.Clear();

        // 前のプレイのクリアフラグが残っていると誤判定するので、開始時に戻しておく
        if (ScoreManager.Instance != null) { ScoreManager.Instance.SetCleared(false); }

        isRecording = true;

        Debug.Log($"[ExperimentDataLogger] 記録開始: {sessionId} / {mode} / {condition} / play={playNumber} / {stageName}");
    }

    /// <summary>
    /// 毎フレーム呼ぶ。PlayerControllerのUpdateから呼ぶことを想定。
    /// PlayerController は実際のプレイ中だけ有効になるので、プレイ時間もここで数える。
    /// </summary>
    public void LogInput(Vector3 direction)
    {
        if (!isRecording) return;

        playTime += Time.deltaTime;

        inputLogBuffer.Add(new InputLogEntry
        {
            time = playTime,
            frame = Time.frameCount,
            dirX = direction.x,
            dirZ = direction.z,
            dirMagnitude = direction.magnitude,
        });
    }

    /// <summary>コースアウト発生時に呼ぶ。</summary>
    public void NotifyCourseOut()
    {
        if (!isRecording) return;
        courseOutCount++;
    }

    /// <summary>ゲームクリア時に呼ぶ。</summary>
    public void NotifyClear()
    {
        if (!isRecording) return;
        isClear = true;
    }

    /// <summary>ゲーム終了時に呼ぶ。記録を停止しCSVを出力する。</summary>
    public void EndSession()
    {
        if (!isRecording) return;
        Finish(isClear ? "clear" : "gameover");
    }

    // ===== 終了処理 =====

    private void Finish(string outcome)
    {
        if (!isRecording) return;
        isRecording = false;

        int totalScore = 0;
        try
        {
            if (ScoreManager.Instance != null)
            {
                totalScore = ScoreManager.Instance.GetTotalScore();
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[ExperimentDataLogger] スコアの取得に失敗しました: {e.Message}");
        }

        try
        {
            string dir = Export(outcome, totalScore);
            Debug.Log($"[ExperimentDataLogger] 記録終了・出力完了: {sessionId} ({outcome})\n保存先: {dir}");
        }
        catch (Exception e)
        {
            Debug.LogError($"[ExperimentDataLogger] CSVの出力に失敗しました: {e}");
        }
    }

    // ===== CSV出力 =====

    private string Export(string outcome, int totalScore)
    {
        string root = Path.Combine(Application.persistentDataPath, "experiment");
        string playLabel = playNumber >= 0 ? playNumber.ToString() : "NA";
        string stamp = sessionStartTime.ToString("yyyyMMdd_HHmmss");
        string playDirName = $"{stamp}_{mode}_{condition}_p{playLabel}";
        string baseDir = Path.Combine(root, SafeName(sessionId), playDirName);
        Directory.CreateDirectory(baseDir);

        WriteSessionInfo(baseDir, playLabel);
        WriteGameResult(baseDir, playLabel, outcome, totalScore);
        WriteInputLog(baseDir);
        AppendAllResults(root, playLabel, outcome, totalScore);
        return baseDir;
    }

    private const string ResultHeader =
        "session_id,mode,condition,play_number,stage,outcome,is_clear,play_time_sec,course_out_count,total_score,start_datetime";

    private string ResultRow(string playLabel, string outcome, int totalScore)
    {
        return string.Join(",",
            EscapeCsv(sessionId),
            mode.ToString(),
            condition.ToString(),
            playLabel,
            EscapeCsv(stageName),
            outcome,
            outcome == "clear" ? "1" : "0",
            playTime.ToString("F3", CultureInfo.InvariantCulture),
            courseOutCount.ToString(),
            totalScore.ToString(),
            sessionStartTime.ToString("yyyy-MM-dd HH:mm:ss"));
    }

    /// session_info.csv：このプレイの情報
    private void WriteSessionInfo(string baseDir, string playLabel)
    {
        var sb = new StringBuilder();
        sb.AppendLine("session_id,mode,condition,play_number,stage,start_datetime");
        sb.AppendLine(string.Join(",",
            EscapeCsv(sessionId),
            mode.ToString(),
            condition.ToString(),
            playLabel,
            EscapeCsv(stageName),
            sessionStartTime.ToString("yyyy-MM-dd HH:mm:ss")));
        File.WriteAllBytes(Path.Combine(baseDir, "session_info.csv"), AddBom(sb.ToString()));
    }

    /// game_result.csv：ゲーム成績
    private void WriteGameResult(string baseDir, string playLabel, string outcome, int totalScore)
    {
        var sb = new StringBuilder();
        sb.AppendLine(ResultHeader);
        sb.AppendLine(ResultRow(playLabel, outcome, totalScore));
        File.WriteAllBytes(Path.Combine(baseDir, "game_result.csv"), AddBom(sb.ToString()));
    }

    /// input_log.csv：フレーム毎の操作ログ
    private void WriteInputLog(string baseDir)
    {
        var sb = new StringBuilder();
        sb.AppendLine("session_id,condition,time_sec,frame,dir_x,dir_z,dir_magnitude");
        string sessionEsc = EscapeCsv(sessionId);
        string condEsc = condition.ToString();
        var inv = CultureInfo.InvariantCulture;
        foreach (var entry in inputLogBuffer)
        {
            sb.AppendLine(string.Join(",",
                sessionEsc,
                condEsc,
                entry.time.ToString("F4", inv),
                entry.frame.ToString(),
                entry.dirX.ToString("F4", inv),
                entry.dirZ.ToString("F4", inv),
                entry.dirMagnitude.ToString("F4", inv)));
        }
        File.WriteAllBytes(Path.Combine(baseDir, "input_log.csv"), AddBom(sb.ToString()));
    }

    /// all_results.csv：全プレイの成績を1行ずつ追記する（無ければ見出し付きで新規作成）
    private void AppendAllResults(string root, string playLabel, string outcome, int totalScore)
    {
        string path = Path.Combine(root, "all_results.csv");
        string row = ResultRow(playLabel, outcome, totalScore) + Environment.NewLine;
        if (!File.Exists(path))
        {
            File.WriteAllBytes(path, AddBom(ResultHeader + Environment.NewLine + row));
        }
        else
        {
            File.AppendAllText(path, row, new UTF8Encoding(false));
        }
    }

    // ===== ユーティリティ =====

    private static string EscapeCsv(string value)
    {
        if (value == null) return string.Empty;
        if (value.Contains(",") || value.Contains("\"") || value.Contains("\n"))
            return $"\"{value.Replace("\"", "\"\"")}\"";
        return value;
    }

    /// フォルダ名に使えない文字を _ に置き換える
    private static string SafeName(string value)
    {
        if (string.IsNullOrEmpty(value)) return "unknown";
        foreach (char c in Path.GetInvalidFileNameChars())
        {
            value = value.Replace(c, '_');
        }
        return value;
    }

    private static byte[] AddBom(string text)
    {
        var bom = Encoding.UTF8.GetPreamble();
        var body = Encoding.UTF8.GetBytes(text);
        var result = new byte[bom.Length + body.Length];
        Buffer.BlockCopy(bom, 0, result, 0, bom.Length);
        Buffer.BlockCopy(body, 0, result, bom.Length, body.Length);
        return result;
    }
}
