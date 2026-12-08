using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Unity版の steering 則課題（Accot &amp; Zhai のトンネル通過）。
///
/// 直線トンネルと円弧トンネルの両方を扱う。原法どおり、はみ出しても止めず、
/// 壁に触れた回数を数えながら最後まで通す。通過時間は接触の有無に関わらず計測する。
///
/// 【進行】
///   スタート地点（緑の円）にポインタを入れる → ゴール方向へ動き出すと計時開始
///   → トンネルをなぞる → ゴール（橙の円）に到達で計時終了
///
/// 【経路の表し方】
///   経路を細かい点列（中心線）で持ち、点と点の間を小さな矩形で描いてトンネルにする。
///   当たり判定は「中心線までの最短距離が W/2 以内か」で行うので、直線でも円弧でも同じ処理になる。
///
/// 【Unityエディタでの設定手順】
///   1. 専用シーン（例：SteeringTask）を新規作成する
///   2. Hierarchy で右クリック → Create Empty（名前は SteeringTaskRunner など）
///   3. その GameObject にこのスクリプトをアタッチする
///   4. File → Build Settings でそのシーンをリストに追加する
/// </summary>
public class SteeringTaskRunner : MonoBehaviour
{
    [Header("終了後に戻るシーン")]
    [SerializeField] private string titleSceneName = "Title";

    // ===== 色 =====
    private static readonly Color BgColor = new Color(0.87f, 0.87f, 0.89f, 1f);
    private static readonly Color TunnelColor = new Color(0.78f, 0.83f, 0.92f, 1f);
    private static readonly Color StartColor = new Color(0.24f, 0.92f, 0.27f, 1f);
    private static readonly Color GoalColor = new Color(0.88f, 0.20f, 0.20f, 1f);   // 赤
    private static readonly Color CursorColor = new Color(0.16f, 0.16f, 0.18f, 1f);
    private static readonly Color TrailColor = new Color(0.20f, 0.55f, 0.30f, 0.85f);   // 軌跡
    private static readonly Color TextColor = new Color(0.12f, 0.12f, 0.14f, 1f);
    private static readonly Color AccentColor = new Color(0.16f, 0.47f, 0.90f, 1f);

    // ===== 画面 =====
    private RectTransform canvasRect;
    private Text hudText;
    private Text messageText;
    private readonly List<Image> tunnelSegments = new List<Image>();
    private Image startMarker;
    private Image goalMarker;
    private Image cursorMarker;
    private Text startLabel;
    private Text goalLabel;
    private Text guideText;   // 参加者向けの案内（中央に大きく）
    private readonly List<Image> trailSegments = new List<Image>();   // 軌跡の線
    private int trailUsed;

    // ===== 進行 =====
    private enum Phase { WaitStart, Ready, Running, Finished }
    private Phase phase = Phase.WaitStart;

    private int blockIndex;
    private bool isPractice;   // 練習ブロック中か（記録しない）
    private List<TrialSpec> blockTrials;
    private int trialIndex;

    private Vector2[] centerLine;      // 経路の中心線（px）
    private float halfWidthPx;
    private float startZoneRadiusPx;
    private Vector2 startPoint;
    private Vector2 goalPoint;

    private float mmPerPx;
    private float startTime;
    private int wallContacts;
    private bool wasOutside;
    private float nextSampleTime;
    private float ignoreSignalUntil;   // この時刻まで開始合図を受け付けない
    private bool usingTouch;           // 入力がタッチとして届いているか（ペンはマウス扱いのことがある）
    private int restartCount;          // この試行で途中中断してやり直した回数
    private readonly List<TrajectoryPoint> trajectory = new List<TrajectoryPoint>();

    private readonly List<TrialRecord> records = new List<TrialRecord>();
    private DateTime sessionStartTime;

    private struct TrialSpec
    {
        public SteeringCondition condition;
        public bool reversed;   // 逆向き（ゴールとスタートを入れ替える）
        public bool mirrored;   // 上下反転（曲がる向きを変える）
    }

    [Serializable]
    private struct TrajectoryPoint
    {
        public float tMs;
        public float x;
        public float y;
    }

    [Serializable]
    private class TrialRecord
    {
        public string sessionId;
        public string condition;
        public int block;
        public string steerCond;
        public float lengthMm;
        public float widthMm;
        public string shape;
        public float angleDegrees;
        public float id;
        public string direction;
        public string mirrored;
        public int restarts;           // 途中で中断してやり直した回数
        public float mtMs;
        public int wallContacts;
        public string timestamp;
        public List<TrajectoryPoint> trajectory;
    }

    // ================================================================
    //  初期化
    // ================================================================

    private void Start()
    {
        if (ExperimentManager.Instance == null || !ExperimentManager.Instance.IsInitialized)
        {
            Debug.LogError("[SteeringTaskRunner] ExperimentManager が未初期化です。タイトルから開始してください。");
            SceneManager.LoadScene(titleSceneName);
            return;
        }

        Application.targetFrameRate = 60;
        sessionStartTime = DateTime.Now;

        EnsureEventSystem();
        BuildUI();

        mmPerPx = SteeringConfig.PhysicalWidthMm / Screen.width;
        CheckScreenFits();

        blockIndex = 0;
        isPractice = true;   // 最初は練習ブロック
        ShowMessage(BuildStartMessage());
        phase = Phase.WaitStart;
    }

    /// <summary>
    /// 画面が想定どおりか確かめ、問題があれば知らせる（Fitts と同じ考え方）。
    /// 半円はいちばん縦を使う形なので、その外形が入るかを見る。
    /// </summary>
    private void CheckScreenFits()
    {
        // 半円は半径ぶんの高さを使う。折れ線・直線はそれより小さい
        float neededMm = 0f;
        foreach (SteeringCondition c in SteeringConfig.Conditions)
        {
            float need = c.shape == PathShape.Arc
                ? c.ArcRadiusMm + c.widthMm
                : c.lengthMm / 3f + c.widthMm;
            if (need > neededMm) { neededMm = need; }
        }

        float screenHeightMm = Screen.height * mmPerPx;
        float actualAspect = (float)Screen.width / Screen.height;
        float expectedAspect = SteeringConfig.PhysicalWidthMm / SteeringConfig.PhysicalHeightMm;

        Debug.Log($"[SteeringTaskRunner] 画面 {Screen.width}x{Screen.height}px / "
                + $"mm_per_px={mmPerPx:F5} / 画面高さ={screenHeightMm:F0}mm（必要{neededMm:F0}mm）");

        if (screenHeightMm < neededMm)
        {
            string msg = $"画面の縦が足りません（{screenHeightMm:F0}mm < 必要{neededMm:F0}mm）。"
                       + $"\n現在 {Screen.width}x{Screen.height}（縦横比 {actualAspect:F2}）、"
                       + $"想定は 2880x1920（{expectedAspect:F2}）。"
                       + "\nGame View の解像度を 2880x1920 にするか、実機でフルスクリーン実行してください。";
            Debug.LogError("[SteeringTaskRunner] " + msg);
            ShowMessage("【設定を確認してください】\n\n" + msg);
        }
    }

    private static void EnsureEventSystem()
    {
        if (FindObjectOfType<EventSystem>() != null) { return; }
        new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
    }

    private string BuildStartMessage()
    {
        var em = ExperimentManager.Instance;
        bool touchCond = IsTouchCondition(em.Condition);

        string how = touchCond
            ? "緑の丸に触れてから、そのまま"
            : "緑の丸でクリックしてから（押したままにする必要はありません）";

        // タッチ条件では、指（ペン）が離れるとその試行はやり直しになる。
        // 知らないとやり直しの理由が分からず戸惑うため、あらかじめ伝えておく。
        string note = touchCond
            ? "\n※ 途中で指（ペン）が離れると、その試行は最初からやり直しになります"
            : "";

        string head = isPractice
            ? "【練習】慣れるための練習です（記録しません）"
            : $"入力条件：{em.Condition}　ブロック {blockIndex + 1}/{SteeringConfig.Blocks}";

        return $"{how}\n赤の丸まで通路から出ないよう、できるだけ速く正確になぞってください"
             + note
             + "\n\n" + head
             + "\n\n画面をタップ（またはクリック）で開始";
    }

    private static bool IsTouchCondition(InputCondition c)
    {
        return c == InputCondition.TouchScreen || c == InputCondition.Pen;
    }

    // ================================================================
    //  毎フレーム
    // ================================================================

    private void Update()
    {
        switch (phase)
        {
            case Phase.WaitStart:
                if (GetTapDown(out _))
                {
                    Debug.Log($"[SteeringTaskRunner] 入力は {(Input.touchCount > 0 ? "Touch" : "Mouse")} として届いています"
                            + $"（条件: {ExperimentManager.Instance.Condition}）");
                    StartBlock();
                }
                break;

            case Phase.Ready:
            case Phase.Running:
                UpdateTrial();
                break;

            case Phase.Finished:
                if (GetTapDown(out _)) { SceneManager.LoadScene(titleSceneName); }
                break;
        }
    }

    private void UpdateTrial()
    {
        bool hasPos = GetPointerPosition(out Vector2 cur);

        if (hasPos)
        {
            cursorMarker.gameObject.SetActive(true);
            cursorMarker.rectTransform.anchoredPosition = cur;
        }
        else
        {
            cursorMarker.gameObject.SetActive(false);
        }

        switch (phase)
        {
            case Phase.Ready:
                // スタート地点で合図（クリック／接触）があったら計測開始
                if (hasPos
                    && Vector2.Distance(cur, startPoint) <= startZoneRadiusPx
                    && GetStartSignal())
                {
                    phase = Phase.Running;
                    startTime = Time.unscaledTime;
                    nextSampleTime = startTime;
                    wallContacts = 0;
                    wasOutside = false;
                    trajectory.Clear();
                    ClearTrail();
                    startMarker.rectTransform.sizeDelta = Vector2.one * startZoneRadiusPx * 2.4f;
                    UpdateHud();
                }
                break;

            case Phase.Running:
                if (!hasPos)
                {
                    // タッチ条件で指を離した＝なぞるのが途切れたのでやり直し
                    ResetTrial();
                    break;
                }

                // 軌跡のサンプリング
                if (Time.unscaledTime >= nextSampleTime)
                {
                    nextSampleTime += 1f / SteeringConfig.SampleHz;
                    if (Time.unscaledTime >= nextSampleTime) { nextSampleTime = Time.unscaledTime; }

                    if (trajectory.Count > 0)
                    {
                        TrajectoryPoint last = trajectory[trajectory.Count - 1];
                        DrawTrailSegment(new Vector2(last.x, last.y), cur);
                    }
                    trajectory.Add(new TrajectoryPoint
                    {
                        tMs = (Time.unscaledTime - startTime) * 1000f,
                        x = cur.x,
                        y = cur.y,
                    });
                }

                // 壁接触（中心線から W/2 より離れたら外）
                bool outside = DistanceToCenterLine(cur) > halfWidthPx;
                if (outside && !wasOutside) { wallContacts++; UpdateHud(); }
                wasOutside = outside;

                // ゴール到達
                if (Vector2.Distance(cur, goalPoint) <= startZoneRadiusPx)
                {
                    FinishTrial();
                }
                break;
        }
    }

    /// <summary>
    /// なぞるのが途切れたとき、この試行を最初からやり直す。
    ///
    /// Accot &amp; Zhai の原法はペンタブレットやマウスを想定しており、
    /// 「途中で入力が途切れる」状況は扱っていない。タッチでは指が離れると
    /// 位置が取れなくなるため、本研究ではその試行をやり直す扱いとした。
    /// steering 則がひと続きの軌道追従を前提とするためである。
    /// やり直した回数は記録し、条件間で接触が途切れやすさに差があるかを見る。
    /// </summary>
    private void ResetTrial()
    {
        restartCount++;
        phase = Phase.Ready;
        startMarker.rectTransform.sizeDelta = Vector2.one * startZoneRadiusPx * 2f;
        trajectory.Clear();
        ClearTrail();
        UpdateHud();
    }

    // ================================================================
    //  入力
    // ================================================================

    /// <summary>
    /// この瞬間にタップ（押し下げ）があったか。あれば位置を返す。
    ///
    /// タッチ条件（直接タッチ・ペン）でも、タッチとマウスの両方を受け付ける。
    /// Windows のペンは環境によってタッチではなくマウスとして届くことがあるため。
    /// ペン条件では物理的にペンしか使わないので、どちらで届いても記録上は問題ない。
    /// </summary>
    private bool GetTapDown(out Vector2 position)
    {
        position = Vector2.zero;

        if (Input.touchCount > 0 && Input.GetTouch(0).phase == TouchPhase.Began)
        {
            position = Input.GetTouch(0).position;
            return true;
        }
        if (Input.GetMouseButtonDown(0))
        {
            position = Input.mousePosition;
            return true;
        }
        return false;
    }

    /// <summary>
    /// 現在のポインタ位置。
    ///
    /// 位置が取れるかどうかは、条件ではなく「実際にどう届いているか」で決める。
    ///   タッチとして届いている … 触れている間だけ位置が取れる（離したら取れない）
    ///   マウスとして届いている … いつでもカーソル位置が取れる
    ///
    /// ペンは Windows の環境によって、タッチではなくマウスとして届くことがある。
    /// 条件が Pen だからといってタッチ扱いにすると、マウスとして届いている場合に
    /// 位置が取れず、まったく反応しなくなってしまう。
    /// </summary>
    private bool GetPointerPosition(out Vector2 position)
    {
        position = Vector2.zero;

        // タッチとして届いている場合
        if (Input.touchCount > 0)
        {
            position = Input.GetTouch(0).position;
            usingTouch = true;
            return true;
        }

        // 直前までタッチで届いていたのに指が離れた場合は、位置なしとする
        if (usingTouch)
        {
            return false;
        }

        // マウスとして届いている場合（ペンがマウス扱いのときもここ）
        position = Input.mousePosition;
        return true;
    }

    /// <summary>
    /// 計測を始める合図があったか。
    ///   マウス・タッチパッド … クリック（押し込み）した瞬間
    ///   直接タッチ・ペン     … 画面に触れた瞬間
    /// どちらも一瞬の動作で済むので、押し続ける負荷がない。
    /// </summary>
    private bool GetStartSignal()
    {
        // ブロック開始のクリックが、そのまま最初の試行の合図として
        // 拾われないよう、少しの間は受け付けない
        if (Time.unscaledTime < ignoreSignalUntil) { return false; }

        if (Input.touchCount > 0 && Input.GetTouch(0).phase == TouchPhase.Began) { return true; }
        return Input.GetMouseButtonDown(0);
    }

    // ================================================================
    //  進行
    // ================================================================

    private void StartBlock()
    {
        HideMessage();
        ignoreSignalUntil = Time.unscaledTime + 0.3f;

        // 全条件 × 両方向 を作ってシャッフル。
        // 曲がる経路（半円・折れ線）は上下反転した形も作る。
        // こうすると参加者が曲がる向きを前もって予想しにくくなり、学習効果を抑えられる
        // （Chen & Fels, CHI 2025 が同じ狙いで試行の鏡映を用いている）。
        blockTrials = new List<TrialSpec>();
        if (isPractice)
        {
            // 練習は各形状を1回ずつ（短く慣れるだけ）
            foreach (SteeringCondition c in SteeringConfig.Conditions)
            {
                blockTrials.Add(new TrialSpec { condition = c, reversed = false, mirrored = false });
            }
        }
        else
        {
            // 本番：全条件 × 両方向、曲がる経路は鏡映も
            foreach (SteeringCondition c in SteeringConfig.Conditions)
            {
                bool curved = c.shape != PathShape.Straight;
                for (int r = 0; r < 2; r++)
                {
                    blockTrials.Add(new TrialSpec { condition = c, reversed = r == 1, mirrored = false });
                    if (curved)
                    {
                        blockTrials.Add(new TrialSpec { condition = c, reversed = r == 1, mirrored = true });
                    }
                }
            }
        }
        for (int i = blockTrials.Count - 1; i > 0; i--)
        {
            int j = UnityEngine.Random.Range(0, i + 1);
            (blockTrials[i], blockTrials[j]) = (blockTrials[j], blockTrials[i]);
        }

        trialIndex = 0;
        SetupTrial();
    }

    private void SetupTrial()
    {
        TrialSpec spec = blockTrials[trialIndex];
        SteeringCondition cond = spec.condition;

        halfWidthPx = (cond.widthMm / 2f) / mmPerPx;

        // 始点・終点の円は経路の幅と同じ太さにする（Accot & Zhai の原法に合わせる）。
        // 入口と出口が道幅と一致することで、「幅Wの経路を通り抜ける」課題として
        // 幾何学的に完結する。
        startZoneRadiusPx = halfWidthPx;
        centerLine = BuildCenterLine(cond, spec.mirrored);
        if (spec.reversed) { Array.Reverse(centerLine); }

        startPoint = centerLine[0];
        goalPoint = centerLine[centerLine.Length - 1];

        ClearTrail();
        usingTouch = false;   // 届き方は毎回みなおす
        restartCount = 0;
        DrawTunnel();
        phase = Phase.Ready;
        UpdateHud();
    }

    /// <summary>
    /// 経路の中心線を点列で作る。形ごとに作り方を変え、最後に画面中央へ寄せる。
    /// 当たり判定は「中心線までの最短距離」で行うので、どの形でも同じ処理で扱える。
    /// </summary>
    private Vector2[] BuildCenterLine(SteeringCondition cond, bool mirrored)
    {
        Vector2[] points;
        switch (cond.shape)
        {
            case PathShape.Arc:    points = BuildArc(cond); break;
            case PathShape.Zigzag: points = BuildZigzag(cond); break;
            default:               points = BuildStraight(cond); break;
        }

        // 上下反転（曲がる向きが逆になる）
        if (mirrored)
        {
            for (int i = 0; i < points.Length; i++)
            {
                points[i] = new Vector2(points[i].x, -points[i].y);
            }
        }

        return CenterOnScreen(points);
    }

    /// <summary>直線：水平に伸びる経路。</summary>
    private Vector2[] BuildStraight(SteeringCondition cond)
    {
        const int segments = 32;
        float lengthPx = cond.lengthMm / mmPerPx;
        var points = new Vector2[segments + 1];
        for (int i = 0; i <= segments; i++)
        {
            points[i] = new Vector2(lengthPx * i / segments, 0f);
        }
        return points;
    }

    /// <summary>円弧：中心角 angleDegrees の弧（180度なら半円）。弧長が lengthMm になる。</summary>
    private Vector2[] BuildArc(SteeringCondition cond)
    {
        const int segments = 96;   // 半円でも滑らかに見えるよう細かく分ける
        float radiusPx = cond.ArcRadiusMm / mmPerPx;
        float totalAngle = cond.angleDegrees * Mathf.Deg2Rad;

        var points = new Vector2[segments + 1];
        for (int i = 0; i <= segments; i++)
        {
            float a = Mathf.PI - totalAngle * i / segments;   // 左端から右回りに進む
            points[i] = new Vector2(radiusPx * Mathf.Cos(a), radiusPx * Mathf.Sin(a));
        }
        return points;
    }

    /// <summary>
    /// 折れ線：同じ長さの直線区間を、角で交互に折り返しながらつなぐ。
    /// 区間3つ・コーナー2つの「N字」になる。角度はコーナーでの進行方向の変化量。
    /// </summary>
    private Vector2[] BuildZigzag(SteeringCondition cond)
    {
        const int segmentCount = 3;            // 直線区間の数
        const int pointsPerSegment = 16;
        float segLengthPx = (cond.lengthMm / mmPerPx) / segmentCount;
        float turn = cond.angleDegrees * Mathf.Deg2Rad;

        var points = new List<Vector2>();
        Vector2 pos = Vector2.zero;
        points.Add(pos);

        for (int s = 0; s < segmentCount; s++)
        {
            // 1区間目は右上、2区間目は右下、3区間目は右上…と交互に折れる
            float dirAngle = (s % 2 == 0) ? turn / 2f : -turn / 2f;
            Vector2 dir = new Vector2(Mathf.Cos(dirAngle), Mathf.Sin(dirAngle));
            for (int i = 1; i <= pointsPerSegment; i++)
            {
                points.Add(pos + dir * (segLengthPx * i / pointsPerSegment));
            }
            pos += dir * segLengthPx;
        }
        return points.ToArray();
    }

    /// <summary>経路のバウンディングボックスの中心を、画面中央に合わせる。</summary>
    private static Vector2[] CenterOnScreen(Vector2[] points)
    {
        float minX = float.MaxValue, maxX = float.MinValue;
        float minY = float.MaxValue, maxY = float.MinValue;
        foreach (Vector2 p in points)
        {
            if (p.x < minX) { minX = p.x; }
            if (p.x > maxX) { maxX = p.x; }
            if (p.y < minY) { minY = p.y; }
            if (p.y > maxY) { maxY = p.y; }
        }
        Vector2 offset = new Vector2(Screen.width / 2f, Screen.height / 2f)
                       - new Vector2((minX + maxX) / 2f, (minY + maxY) / 2f);

        var result = new Vector2[points.Length];
        for (int i = 0; i < points.Length; i++) { result[i] = points[i] + offset; }
        return result;
    }

    /// <summary>ポインタから経路中心線までの最短距離(px)。</summary>
    private float DistanceToCenterLine(Vector2 p)
    {
        float min = float.MaxValue;
        for (int i = 0; i < centerLine.Length - 1; i++)
        {
            float d = DistancePointToSegment(p, centerLine[i], centerLine[i + 1]);
            if (d < min) { min = d; }
        }
        return min;
    }

    private static float DistancePointToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float lenSq = ab.sqrMagnitude;
        if (lenSq < 0.0001f) { return Vector2.Distance(p, a); }
        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq);
        return Vector2.Distance(p, a + ab * t);
    }

    private void FinishTrial()
    {
        TrialSpec spec = blockTrials[trialIndex];
        SteeringCondition cond = spec.condition;

        if (!isPractice)
        {
        records.Add(new TrialRecord
        {
            sessionId = ExperimentManager.Instance.SessionId,
            condition = ExperimentManager.Instance.Condition.ToString(),
            block = blockIndex,
            steerCond = cond.id,
            lengthMm = cond.lengthMm,
            widthMm = cond.widthMm,
            shape = cond.shape.ToString(),
            angleDegrees = cond.angleDegrees,
            id = cond.IndexOfDifficulty,
            direction = spec.reversed ? "reverse" : "forward",
            mirrored = spec.mirrored ? "mirrored" : "normal",
            restarts = restartCount,
            mtMs = (Time.unscaledTime - startTime) * 1000f,
            wallContacts = wallContacts,
            timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"),
            trajectory = new List<TrajectoryPoint>(trajectory),
        });
        }

        trialIndex++;
        if (trialIndex < blockTrials.Count)
        {
            SetupTrial();
            return;
        }

        // ブロック終了
        ClearTunnel();

        if (isPractice)
        {
            isPractice = false;
            blockIndex = 0;
            phase = Phase.WaitStart;
            ShowMessage(BuildStartMessage());
            return;
        }

        blockIndex++;
        if (blockIndex < SteeringConfig.Blocks)
        {
            phase = Phase.WaitStart;
            ShowMessage(BuildStartMessage());
        }
        else
        {
            Save();
            phase = Phase.Finished;
            ShowMessage($"完了しました（{records.Count}試行を記録）\n\n画面をタップで条件選択に戻ります");
        }
    }

    // ================================================================
    //  描画
    // ================================================================

    private void BuildUI()
    {
        var canvasObj = new GameObject("SteeringCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasObj.transform.SetParent(transform, false);
        var canvas = canvasObj.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvasObj.GetComponent<CanvasScaler>().uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        canvasRect = canvasObj.GetComponent<RectTransform>();

        Image bg = CreateImage("Background", canvasRect, BgColor);
        bg.rectTransform.anchorMin = Vector2.zero;
        bg.rectTransform.anchorMax = Vector2.one;
        bg.rectTransform.offsetMin = Vector2.zero;
        bg.rectTransform.offsetMax = Vector2.zero;

        // トンネルの帯（小さな矩形を並べて経路を描く）
        for (int i = 0; i < 100; i++)
        {
            Image seg = CreateImage("Seg_" + i, canvasRect, TunnelColor);
            seg.gameObject.SetActive(false);
            tunnelSegments.Add(seg);
        }

        startMarker = CreateImage("Start", canvasRect, StartColor);
        startMarker.sprite = CreateCircleSprite();
        startMarker.gameObject.SetActive(false);

        goalMarker = CreateImage("Goal", canvasRect, GoalColor);
        goalMarker.sprite = CreateCircleSprite();
        goalMarker.gameObject.SetActive(false);

        // 軌跡の線（点と点を結ぶ細い矩形を並べる）
        for (int i = 0; i < 400; i++)
        {
            Image seg = CreateImage("Trail_" + i, canvasRect, TrailColor);
            seg.gameObject.SetActive(false);
            trailSegments.Add(seg);
        }

        startLabel = CreateText("StartLabel", canvasRect, 36, TextAnchor.MiddleCenter);
        startLabel.color = new Color(0.10f, 0.45f, 0.15f, 1f);
        startLabel.text = "スタート";
        startLabel.gameObject.SetActive(false);

        goalLabel = CreateText("GoalLabel", canvasRect, 36, TextAnchor.MiddleCenter);
        goalLabel.color = new Color(0.65f, 0.10f, 0.10f, 1f);
        goalLabel.text = "ゴール";
        goalLabel.gameObject.SetActive(false);

        cursorMarker = CreateImage("Cursor", canvasRect, CursorColor);
        cursorMarker.sprite = CreateCircleSprite();
        // 他のマーカーと同じく左下を基準にする。
        // 既定のままだと画面中央が基準になり、位置が反転したように見える
        cursorMarker.rectTransform.anchorMin = Vector2.zero;
        cursorMarker.rectTransform.anchorMax = Vector2.zero;
        cursorMarker.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        cursorMarker.rectTransform.sizeDelta = Vector2.one * 18f;
        cursorMarker.gameObject.SetActive(false);

        hudText = CreateText("Hud", canvasRect, 32, TextAnchor.UpperLeft);
        hudText.rectTransform.anchorMin = new Vector2(0f, 1f);
        hudText.rectTransform.anchorMax = new Vector2(0f, 1f);
        hudText.rectTransform.pivot = new Vector2(0f, 1f);
        hudText.rectTransform.anchoredPosition = new Vector2(40f, -40f);
        hudText.rectTransform.sizeDelta = new Vector2(1600f, 120f);

        // 参加者向けの案内。経路と重ならないよう画面の上寄りに置く
        guideText = CreateText("Guide", canvasRect, 56, TextAnchor.MiddleCenter);
        guideText.color = AccentColor;
        guideText.rectTransform.anchorMin = new Vector2(0.5f, 1f);
        guideText.rectTransform.anchorMax = new Vector2(0.5f, 1f);
        guideText.rectTransform.pivot = new Vector2(0.5f, 1f);
        guideText.rectTransform.anchoredPosition = new Vector2(0f, -120f);
        guideText.rectTransform.sizeDelta = new Vector2(1800f, 90f);
        guideText.gameObject.SetActive(false);

        messageText = CreateText("Message", canvasRect, 50, TextAnchor.MiddleCenter);
        messageText.color = AccentColor;
        messageText.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
        messageText.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        messageText.rectTransform.anchoredPosition = Vector2.zero;
        messageText.rectTransform.sizeDelta = new Vector2(1800f, 600f);
    }

    private void DrawTunnel()
    {
        float thickness = halfWidthPx * 2f;

        for (int i = 0; i < tunnelSegments.Count; i++)
        {
            Image seg = tunnelSegments[i];
            if (i >= centerLine.Length - 1) { seg.gameObject.SetActive(false); continue; }

            Vector2 a = centerLine[i];
            Vector2 b = centerLine[i + 1];
            Vector2 mid = (a + b) / 2f;
            Vector2 dir = b - a;
            // 継ぎ目に隙間ができないよう少し長めに描く
            float length = dir.magnitude + 2f;

            seg.gameObject.SetActive(true);
            seg.sprite = null;
            RectTransform rt = seg.rectTransform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.zero;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(length, thickness);
            rt.anchoredPosition = mid;
            rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg);
        }

        float markerSize = startZoneRadiusPx * 2f;
        startMarker.gameObject.SetActive(true);
        startMarker.rectTransform.anchorMin = Vector2.zero;
        startMarker.rectTransform.anchorMax = Vector2.zero;
        startMarker.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        startMarker.rectTransform.sizeDelta = Vector2.one * markerSize;
        startMarker.rectTransform.anchoredPosition = startPoint;
        startMarker.transform.SetAsLastSibling();

        goalMarker.gameObject.SetActive(true);
        goalMarker.rectTransform.anchorMin = Vector2.zero;
        goalMarker.rectTransform.anchorMax = Vector2.zero;
        goalMarker.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        goalMarker.rectTransform.sizeDelta = Vector2.one * markerSize;
        goalMarker.rectTransform.anchoredPosition = goalPoint;
        goalMarker.transform.SetAsLastSibling();

        // スタート・ゴールの文字を、丸の少し上に置く
        PlaceLabel(startLabel, startPoint, markerSize);
        PlaceLabel(goalLabel, goalPoint, markerSize);

        cursorMarker.transform.SetAsLastSibling();
    }

    /// <summary>スタート・ゴールの文字を、丸の少し上に配置する。</summary>
    private void PlaceLabel(Text label, Vector2 point, float markerSize)
    {
        label.gameObject.SetActive(true);
        RectTransform rt = label.rectTransform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.zero;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(300f, 60f);
        rt.anchoredPosition = point + new Vector2(0f, markerSize / 2f + 40f);
        label.transform.SetAsLastSibling();
    }

    /// <summary>軌跡の線を1区間ぶん描く。</summary>
    private void DrawTrailSegment(Vector2 from, Vector2 to)
    {
        if (trailUsed >= trailSegments.Count) { return; }   // 使い切ったら描かない

        Vector2 dir = to - from;
        if (dir.sqrMagnitude < 0.01f) { return; }

        Image seg = trailSegments[trailUsed++];
        seg.gameObject.SetActive(true);
        RectTransform rt = seg.rectTransform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.zero;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(dir.magnitude + 2f, 6f);
        rt.anchoredPosition = (from + to) / 2f;
        rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg);
        seg.transform.SetAsLastSibling();
        cursorMarker.transform.SetAsLastSibling();
    }

    private void ClearTrail()
    {
        for (int i = 0; i < trailUsed; i++) { trailSegments[i].gameObject.SetActive(false); }
        trailUsed = 0;
    }

    private void ClearTunnel()
    {
        foreach (Image seg in tunnelSegments) { seg.gameObject.SetActive(false); }
        startMarker.gameObject.SetActive(false);
        goalMarker.gameObject.SetActive(false);
        cursorMarker.gameObject.SetActive(false);
        startLabel.gameObject.SetActive(false);
        goalLabel.gameObject.SetActive(false);
        guideText.gameObject.SetActive(false);
        ClearTrail();
    }

    private void UpdateHud()
    {
        if (blockTrials == null || trialIndex >= blockTrials.Count) { return; }
        TrialSpec spec = blockTrials[trialIndex];
        SteeringCondition c = spec.condition;
        bool touchCond = IsTouchCondition(ExperimentManager.Instance.Condition);
        string state = phase == Phase.Ready ? "開始待ち" : $"接触:{wallContacts}";
        string mirror = spec.mirrored ? "・反転" : "";

        // 参加者が見る案内は、中央に大きく出す
        if (phase == Phase.Ready)
        {
            guideText.text = touchCond ? "緑の丸に触れて開始" : "緑の丸でクリックして開始";
            guideText.gameObject.SetActive(true);
        }
        else
        {
            guideText.gameObject.SetActive(false);
        }
        string blockLabel = isPractice ? "練習" : $"ブロック{blockIndex + 1}/{SteeringConfig.Blocks}";
        hudText.text = $"{ExperimentManager.Instance.Condition}  {blockLabel}  "
                     + $"{c.id}（{c.ShapeLabel}{mirror}）A={c.lengthMm}mm W={c.widthMm}mm ID={c.IndexOfDifficulty:F0}  "
                     + $"{trialIndex + 1}/{blockTrials.Count}  {state}";
    }

    private void ShowMessage(string text)
    {
        messageText.text = text;
        messageText.gameObject.SetActive(true);
        hudText.text = "";
        if (guideText != null) { guideText.gameObject.SetActive(false); }
    }

    private void HideMessage()
    {
        messageText.gameObject.SetActive(false);
    }

    // ================================================================
    //  UI 部品
    // ================================================================

    private static Image CreateImage(string name, RectTransform parent, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    private static Text CreateText(string name, RectTransform parent, int fontSize, TextAnchor anchor)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var text = go.GetComponent<Text>();
        text.font = LoadFont();
        text.fontSize = fontSize;
        text.fontStyle = FontStyle.Bold;
        text.color = TextColor;
        text.alignment = anchor;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.raycastTarget = false;
        return text;
    }

    private static Font LoadFont()
    {
        try
        {
            Font f = Font.CreateDynamicFontFromOSFont(
                new[] { "Yu Gothic UI", "Meiryo UI", "Meiryo", "MS Gothic" }, 40);
            if (f != null) { return f; }
        }
        catch (Exception) { }
        return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
    }

    private static Sprite circleSprite;
    private static Sprite CreateCircleSprite()
    {
        if (circleSprite != null) { return circleSprite; }

        const int size = 128;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;

        float r = size / 2f;
        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dist = Mathf.Sqrt((x - r + 0.5f) * (x - r + 0.5f) + (y - r + 0.5f) * (y - r + 0.5f));
                pixels[y * size + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(r - dist));
            }
        }
        tex.SetPixels(pixels);
        tex.Apply();

        circleSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f));
        return circleSprite;
    }

    // ================================================================
    //  保存
    // ================================================================

    private void Save()
    {
        if (records.Count == 0) { return; }

        try
        {
            var em = ExperimentManager.Instance;
            string root = Path.Combine(Application.persistentDataPath, "experiment");
            string stamp = sessionStartTime.ToString("yyyyMMdd_HHmmss");
            string dir = Path.Combine(root, SafeName(em.SessionId), $"{stamp}_Steering_{em.Condition}");
            Directory.CreateDirectory(dir);

            WriteCsv(Path.Combine(dir, "steering_trials.csv"));
            WriteJson(Path.Combine(dir, "steering_full.json"));
            AppendAll(Path.Combine(root, "steering_all_trials.csv"));

            Debug.Log($"[SteeringTaskRunner] 保存しました（{records.Count}試行）\n保存先: {dir}");
        }
        catch (Exception e)
        {
            Debug.LogError($"[SteeringTaskRunner] 保存に失敗しました: {e}");
        }
    }

    private const string CsvHeader =
        "session_id,condition,block,steer_cond,shape,A_mm,W_mm,angle_deg,ID,direction,mirrored,restarts,MT_ms,wall_contacts,timestamp";

    private string CsvRow(TrialRecord t)
    {
        var inv = CultureInfo.InvariantCulture;
        return string.Join(",",
            t.sessionId, t.condition, t.block.ToString(), t.steerCond,
            t.shape,
            t.lengthMm.ToString("F1", inv), t.widthMm.ToString("F1", inv),
            t.angleDegrees.ToString("F0", inv), t.id.ToString("F1", inv),
            t.direction, t.mirrored, t.restarts.ToString(), t.mtMs.ToString("F1", inv),
            t.wallContacts.ToString(), t.timestamp);
    }

    private void WriteCsv(string path)
    {
        var sb = new StringBuilder();
        sb.AppendLine(CsvHeader);
        foreach (TrialRecord t in records) { sb.AppendLine(CsvRow(t)); }
        File.WriteAllBytes(path, Utf8WithBom(sb.ToString()));
    }

    private void AppendAll(string path)
    {
        var sb = new StringBuilder();
        foreach (TrialRecord t in records) { sb.AppendLine(CsvRow(t)); }
        if (!File.Exists(path))
        {
            File.WriteAllBytes(path, Utf8WithBom(CsvHeader + Environment.NewLine + sb));
        }
        else
        {
            File.AppendAllText(path, sb.ToString(), new UTF8Encoding(false));
        }
    }

    private void WriteJson(string path)
    {
        var em = ExperimentManager.Instance;
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();

        sb.AppendLine("{");
        sb.AppendLine($"  \"session_id\": \"{em.SessionId}\",");
        sb.AppendLine($"  \"condition\": \"{em.Condition}\",");
        sb.AppendLine($"  \"session_start\": \"{sessionStartTime:yyyy-MM-dd HH:mm:ss}\",");
        sb.AppendLine($"  \"screen_px\": [{Screen.width}, {Screen.height}],");
        sb.AppendLine($"  \"mm_per_px\": {mmPerPx.ToString("F5", inv)},");
        sb.AppendLine($"  \"sample_hz\": {SteeringConfig.SampleHz.ToString("F0", inv)},");
        sb.AppendLine("  \"trials\": [");

        for (int i = 0; i < records.Count; i++)
        {
            TrialRecord t = records[i];
            sb.Append("    {");
            sb.Append($"\"block\": {t.block}, \"steer_cond\": \"{t.steerCond}\", ");
            sb.Append($"\"shape\": \"{t.shape}\", ");
            sb.Append($"\"A_mm\": {t.lengthMm.ToString("F1", inv)}, \"W_mm\": {t.widthMm.ToString("F1", inv)}, ");
            sb.Append($"\"angle_deg\": {t.angleDegrees.ToString("F0", inv)}, \"ID\": {t.id.ToString("F1", inv)}, ");
            sb.Append($"\"direction\": \"{t.direction}\", \"mirrored\": \"{t.mirrored}\", ");
            sb.Append($"\"restarts\": {t.restarts}, ");
            sb.Append($"\"MT_ms\": {t.mtMs.ToString("F1", inv)}, ");
            sb.Append($"\"wall_contacts\": {t.wallContacts}, ");
            sb.Append("\"trajectory\": [");
            for (int j = 0; j < t.trajectory.Count; j++)
            {
                TrajectoryPoint p = t.trajectory[j];
                sb.Append($"[{p.tMs.ToString("F1", inv)},{p.x.ToString("F1", inv)},{p.y.ToString("F1", inv)}]");
                if (j < t.trajectory.Count - 1) { sb.Append(","); }
            }
            sb.Append("]}");
            if (i < records.Count - 1) { sb.Append(","); }
            sb.AppendLine();
        }

        sb.AppendLine("  ]");
        sb.AppendLine("}");
        File.WriteAllBytes(path, Utf8WithBom(sb.ToString()));
    }

    private static string SafeName(string value)
    {
        if (string.IsNullOrEmpty(value)) { return "unknown"; }
        foreach (char c in Path.GetInvalidFileNameChars()) { value = value.Replace(c, '_'); }
        return value;
    }

    private static byte[] Utf8WithBom(string text)
    {
        byte[] bom = Encoding.UTF8.GetPreamble();
        byte[] body = Encoding.UTF8.GetBytes(text);
        var result = new byte[bom.Length + body.Length];
        Buffer.BlockCopy(bom, 0, result, 0, bom.Length);
        Buffer.BlockCopy(body, 0, result, bom.Length, body.Length);
        return result;
    }
}
