using UnityEngine;

/// <summary>
/// 実験のモード。
///   Main  … 本実験（タイトル画面の既存UI＝ConditionSelectUI から開始）
///   Pilot … 予備実験（PilotModeUI から開始）
/// </summary>
public enum ExperimentMode
{
    Main,
    Pilot,
}

/// <summary>
/// 実験全体を管理するシングルトン。
/// セッションID・入力条件・モード・プレイ番号を保持し、シーンをまたいで参照できる。
/// ConditionSelectUI（本実験）または PilotModeUI（予備実験）から初期化される。
/// </summary>
public class ExperimentManager : MonoBehaviour
{
    public static ExperimentManager Instance { get; private set; }

    // ===== 実験情報 =====
    public string SessionId { get; private set; }
    public InputCondition Condition { get; private set; }
    public ExperimentMode Mode { get; private set; } = ExperimentMode.Main;

    /// <summary>プレイ番号（0=練習、1以上=本番の何回目か）。未指定のときは -1。</summary>
    public int PlayNumber { get; private set; } = -1;

    /// <summary>練習かどうか（PlayNumber が 0 なら練習）。</summary>
    public bool IsPractice => PlayNumber == 0;

    /// <summary>本番を何回続けるか（既定2回）。PilotModeUI から設定する。</summary>
    public int TrialsPerCondition { get; private set; } = 2;

    /// <summary>本番の最後の回かどうか。練習のときは常に true 扱い。</summary>
    public bool IsLastTrial => IsPractice || PlayNumber >= TrialsPerCondition;

    // ===== 初期化済みフラグ =====
    public bool IsInitialized { get; private set; } = false;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    /// <summary>
    /// 本実験用（既存の ConditionSelectUI から呼ばれる）。これまでと同じ呼び方で動く。
    /// </summary>
    public void Initialize(string sessionId, InputCondition condition)
    {
        Initialize(sessionId, condition, ExperimentMode.Main, -1);
    }

    /// <summary>
    /// モードとプレイ番号も指定する初期化（予備実験の PilotModeUI から呼ばれる）。
    /// </summary>
    public void Initialize(string sessionId, InputCondition condition, ExperimentMode mode, int playNumber)
    {
        Initialize(sessionId, condition, mode, playNumber, TrialsPerCondition);
    }

    /// <summary>
    /// 本番の連続回数も指定する初期化。
    /// </summary>
    public void Initialize(string sessionId, InputCondition condition, ExperimentMode mode,
        int playNumber, int trialsPerCondition)
    {
        SessionId = sessionId;
        Condition = condition;
        Mode = mode;
        PlayNumber = playNumber;
        TrialsPerCondition = Mathf.Max(1, trialsPerCondition);
        IsInitialized = true;

        Debug.Log($"[ExperimentManager] Mode={Mode}, SessionId={SessionId}, Condition={Condition}, "
                  + $"PlayNumber={PlayNumber}（{(IsPractice ? "練習" : $"本番 {PlayNumber}/{TrialsPerCondition}")}）");
    }

    /// <summary>
    /// 実験の情報を消す。
    ///
    /// レイテンシ測定のように、実験の記録とは関係なくシーンを行き来する場合に使う。
    /// これを呼ばずにタイトルへ戻ると、予備実験から戻ってきたと判断されて
    /// 予備実験の画面が自動で開いてしまう。
    /// </summary>
    public void ClearSession()
    {
        IsInitialized = false;
        SessionId = null;
        PlayNumber = -1;
        Mode = ExperimentMode.Main;
    }

    /// <summary>
    /// 同じ条件のまま、本番の次の回へ進む（PlayNumber を1つ増やす）。
    /// </summary>
    public void AdvanceToNextTrial()
    {
        if (IsPractice) { return; }
        PlayNumber++;
        Debug.Log($"[ExperimentManager] 次の試行へ: PlayNumber={PlayNumber}/{TrialsPerCondition}");
    }

    /// <summary>
    /// 条件に応じたIInputインスタンスを生成して返す。
    /// InputDataManagerのセットアップ時に呼ぶ。
    /// </summary>
    public IInput CreateInput()
    {
        // 全条件で「ペンギンを直接指して操作する」方式を使う。
        // 画面のどこかに仮想ジョイスティックを置く方式だと、ペンギンそのものではなく
        // 別の場所を操作することになり、本研究が見たい directness が薄れてしまうため。
        //
        // 違いは、操作できる状態をどう解除するかだけ：
        //   マウス・タッチパッド … 落下するまで維持（カーソルは画面に残る）
        //   直接タッチ・ペン     … 指（ペン）を離すと解除（離れると位置が取れない）
        bool isTouch = Condition == InputCondition.TouchScreen || Condition == InputCondition.Pen;
        return new PenguinPointerInput(isTouch);
    }
}
