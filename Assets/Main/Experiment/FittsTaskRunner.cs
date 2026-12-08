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
/// Unity版の Fitts 則課題（ISO 9241-411 多方向タッピング）。
///
/// Python版を Unity に移したもの。移した理由は、Windows のペン入力が
/// pygame では拾えなかったのに対し、Unity では問題なく動くため。
/// これで4条件（マウス・タッチパッド・直接タッチ・ペン）がすべて
/// 同じ入力経路を通るので、ゲーム課題との比較も素直になる。
///
/// 【仕様】
///   12標的の円環、条件は F1〜F4（A=64/160mm × W=8/16mm、ID 2.32〜4.39）
///   振幅と標的幅は mm で定義し、画面の物理幅から px に換算する
///   1ブロック = 4条件（順不同）× 12タップ、各条件 2ブロック
///   最初のタップは基準点なので移動時間を記録しない（2回目以降の11回を記録）
///   軌跡は約60Hzでサンプリング
///
/// 【入力条件】
///   マウス / タッチパッド → マウス入力で受ける
///   直接タッチ / ペン     → タッチ入力で受ける（ペンもタッチとして届く）
///
/// 【Unityエディタでの設定手順】
///   1. 専用シーン（例：FittsTask）を新規作成する
///   2. Hierarchy で右クリック → Create Empty（名前は FittsTaskRunner など）
///   3. その GameObject にこのスクリプトをアタッチする
///   4. File → Build Settings でそのシーンをリストに追加する
///   以上。Inspector での参照設定は不要（UIはコードで組み立てる）。
/// </summary>
public class FittsTaskRunner : MonoBehaviour
{
    [Header("終了後に戻るシーン")]
    [SerializeField] private string titleSceneName = "Title";

    // ===== 色（PilotModeUI と揃える）=====
    private static readonly Color BgColor = new Color(0.87f, 0.87f, 0.89f, 1f);
    private static readonly Color IdleTargetColor = new Color(0.62f, 0.62f, 0.65f, 1f);
    private static readonly Color NextTargetColor = new Color(0.24f, 0.92f, 0.27f, 1f);  // 蛍光緑
    private static readonly Color HitFlashColor = new Color(0.98f, 0.98f, 0.98f, 1f);
    private static readonly Color MissFlashColor = new Color(0.82f, 0.24f, 0.24f, 1f);
    private static readonly Color TextColor = new Color(0.12f, 0.12f, 0.14f, 1f);
    private static readonly Color AccentColor = new Color(0.16f, 0.47f, 0.90f, 1f);

    // ===== 画面 =====
    private Canvas canvas;
    private RectTransform canvasRect;
    private Text hudText;
    private Text messageText;
    private readonly List<Image> targetImages = new List<Image>();
    private Image flashImage;
    private float flashUntil;

    // ===== 進行状態 =====
    private enum Phase { WaitStart, Running, Finished }
    private Phase phase = Phase.WaitStart;

    private int blockIndex;
    private List<FittsCondition> blockConditions;
    private int conditionIndex;
    private int[] tappingOrder;
    private int orderIndex;

    private Vector2[] targetPositions;
    private float targetRadiusPx;

    private float mmPerPx;
    private float lastTapTime = -1f;
    private Vector2 lastTapPos;
    private int reentryCount;
    private bool wasInside;
    private float nextSampleTime;
    private readonly List<TrajectoryPoint> trajectory = new List<TrajectoryPoint>();

    // ===== 記録 =====
    private readonly List<TrialRecord> trials = new List<TrialRecord>();
    private DateTime sessionStartTime;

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
        public string fittsCond;
        public float amplitudeMm;
        public float widthMm;
        public float idBits;
        public int trialInCond;
        public float fromX, fromY;
        public float targetX, targetY;
        public float tapX, tapY;
        public float mtMs;
        public bool hit;
        public int reentry;
        public string inputType;   // Touch か Mouse か（ペンがどちらで届いたかの確認用）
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
            Debug.LogError("[FittsTaskRunner] ExperimentManager が未初期化です。タイトルから開始してください。");
            SceneManager.LoadScene(titleSceneName);
            return;
        }

        Application.targetFrameRate = 60;
        sessionStartTime = DateTime.Now;

        EnsureEventSystem();
        BuildUI();

        // 画面の物理幅から mm/px を算出する（Python版と同じ考え方）
        mmPerPx = FittsConfig.PhysicalWidthMm / Screen.width;
        CheckScreenFits();

        blockIndex = 0;
        ShowMessage(BuildStartMessage());
        phase = Phase.WaitStart;
    }

    /// <summary>
    /// 画面が想定どおりか確かめ、問題があれば知らせる。
    ///
    /// mm/px は画面の横幅から算出しているので、縦横比が実機（3:2）と違うと
    /// 縦方向が足りず、円環が画面からはみ出す。Unity の Game View が
    /// 16:9 などになっていると起こるので、黙って崩れないよう警告を出す。
    /// </summary>
    private void CheckScreenFits()
    {
        // 必要な高さ＝いちばん大きい円環の直径＋標的の幅
        float neededMm = 0f;
        foreach (FittsCondition c in FittsConfig.Conditions)
        {
            float need = c.amplitudeMm + c.widthMm;
            if (need > neededMm) { neededMm = need; }
        }

        float screenHeightMm = Screen.height * mmPerPx;
        float expectedAspect = FittsConfig.PhysicalWidthMm / FittsConfig.PhysicalHeightMm;
        float actualAspect = (float)Screen.width / Screen.height;

        Debug.Log($"[FittsTaskRunner] 画面 {Screen.width}x{Screen.height}px / "
                + $"mm_per_px={mmPerPx:F5} / 画面高さ={screenHeightMm:F0}mm（必要{neededMm:F0}mm）");

        if (screenHeightMm < neededMm)
        {
            string msg = $"画面の縦が足りません（{screenHeightMm:F0}mm < 必要{neededMm:F0}mm）。"
                       + $"\n現在 {Screen.width}x{Screen.height}（縦横比 {actualAspect:F2}）、"
                       + $"想定は 2880x1920（{expectedAspect:F2}）。"
                       + "\nGame View の解像度を 2880x1920 にするか、実機でフルスクリーン実行してください。";
            Debug.LogError("[FittsTaskRunner] " + msg);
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
        string verb = IsTouchCondition(em.Condition) ? "タッチ" : "クリック";
        return $"緑の円を、できるだけ速く正確に{verb}してください\n\n"
             + $"入力条件：{em.Condition}　ブロック {blockIndex + 1}/{FittsConfig.Blocks}\n\n"
             + "画面をタップ（またはクリック）で開始";
    }

    private static bool IsTouchCondition(InputCondition c)
    {
        return c == InputCondition.TouchScreen || c == InputCondition.Pen;
    }

    // ================================================================
    //  毎フレームの処理
    // ================================================================

    private void Update()
    {
        switch (phase)
        {
            case Phase.WaitStart:
                if (GetTapPosition(out _, out string startType))
                {
                    Debug.Log($"[FittsTaskRunner] 入力は {startType} として届いています"
                            + $"（条件: {ExperimentManager.Instance.Condition}）");
                    StartBlock();
                }
                break;

            case Phase.Running:
                UpdateRunning();
                break;

            case Phase.Finished:
                if (GetTapPosition(out _)) { SceneManager.LoadScene(titleSceneName); }
                break;
        }

        // ヒット/ミスの一瞬の光を消す
        if (flashImage != null && Time.unscaledTime > flashUntil)
        {
            flashImage.gameObject.SetActive(false);
        }
    }

    private void UpdateRunning()
    {
        Vector2 target = targetPositions[tappingOrder[orderIndex]];

        // --- 軌跡のサンプリング（約60Hz）---
        if (lastTapTime >= 0f && Time.unscaledTime >= nextSampleTime)
        {
            nextSampleTime += 1f / FittsConfig.SampleHz;
            if (Time.unscaledTime >= nextSampleTime) { nextSampleTime = Time.unscaledTime; }

            if (GetPointerPosition(out Vector2 cur))
            {
                trajectory.Add(new TrajectoryPoint
                {
                    tMs = (Time.unscaledTime - lastTapTime) * 1000f,
                    x = cur.x,
                    y = cur.y,
                });

                // 標的への出入りを数える（内→外→内 で +1）
                bool inside = Vector2.Distance(cur, target) <= targetRadiusPx;
                if (inside && !wasInside) { reentryCount++; }
                wasInside = inside;
            }
        }

        // --- タップ判定 ---
        if (GetTapPosition(out Vector2 tapPos, out string inputType))
        {
            RegisterTap(tapPos, target, inputType);
        }
    }

    // ================================================================
    //  入力の取得（条件によってマウス/タッチを切り替える）
    // ================================================================

    /// <summary>
    /// この瞬間にタップ（押し下げ）があったか。あれば位置を返す。
    ///
    /// タッチ条件（直接タッチ・ペン）でも、タッチとマウスの両方を受け付ける。
    /// Windows のペンは環境によってタッチではなくマウスとして届くことがあるため。
    /// ペン条件では物理的にペンしか使わないので、どちらで届いても記録上は問題ない。
    /// </summary>
    private bool GetTapPosition(out Vector2 position)
    {
        return GetTapPosition(out position, out _);
    }

    /// <summary>
    /// タップを取得し、それがタッチとマウスのどちらで届いたかも返す。
    ///
    /// Windows のペンは、環境によってタッチではなくマウスとして届く。
    /// その場合、OS がペンの入力をマウスに変換する際に遅延・間引きが起きることがあり、
    /// 「触れた瞬間」ではなく少し遅れた位置が記録される恐れがある。
    /// どちらで届いたかを記録しておくと、あとから切り分けられる。
    /// </summary>
    private bool GetTapPosition(out Vector2 position, out string inputType)
    {
        position = Vector2.zero;
        inputType = "";

        if (Input.touchCount > 0 && Input.GetTouch(0).phase == TouchPhase.Began)
        {
            position = Input.GetTouch(0).position;
            inputType = "Touch";
            return true;
        }
        if (Input.GetMouseButtonDown(0))
        {
            position = Input.mousePosition;
            inputType = "Mouse";
            return true;
        }
        return false;
    }

    /// <summary>
    /// 現在のポインタ位置（軌跡用）。
    /// タッチ中ならその位置、そうでなければマウス位置を返す。
    /// </summary>
    private bool GetPointerPosition(out Vector2 position)
    {
        if (Input.touchCount > 0)
        {
            position = Input.GetTouch(0).position;
            return true;
        }
        position = Input.mousePosition;
        return true;
    }

    // ================================================================
    //  進行
    // ================================================================

    private void StartBlock()
    {
        HideMessage();

        // 4条件をシャッフルして並べる
        blockConditions = new List<FittsCondition>(FittsConfig.Conditions);
        for (int i = blockConditions.Count - 1; i > 0; i--)
        {
            int j = UnityEngine.Random.Range(0, i + 1);
            (blockConditions[i], blockConditions[j]) = (blockConditions[j], blockConditions[i]);
        }

        conditionIndex = 0;
        phase = Phase.Running;
        SetupCondition();
    }

    private void SetupCondition()
    {
        FittsCondition cond = blockConditions[conditionIndex];

        targetRadiusPx = (cond.widthMm / 2f) / mmPerPx;
        float ringRadiusPx = (cond.amplitudeMm / 2f) / mmPerPx;
        targetPositions = BuildTargetPositions(ringRadiusPx);
        tappingOrder = BuildTappingOrder(FittsConfig.TargetCount);

        orderIndex = 0;
        lastTapTime = -1f;
        reentryCount = 0;
        wasInside = false;
        trajectory.Clear();

        DrawTargets();
        UpdateHud();
    }

    /// <summary>円環上に標的を等間隔で配置する（画面中央が中心、上を起点）。</summary>
    private Vector2[] BuildTargetPositions(float ringRadiusPx)
    {
        var positions = new Vector2[FittsConfig.TargetCount];
        Vector2 center = new Vector2(Screen.width / 2f, Screen.height / 2f);
        for (int i = 0; i < FittsConfig.TargetCount; i++)
        {
            float angle = 2f * Mathf.PI * i / FittsConfig.TargetCount + Mathf.PI / 2f;
            positions[i] = center + new Vector2(
                ringRadiusPx * Mathf.Cos(angle),
                ringRadiusPx * Mathf.Sin(angle));
        }
        return positions;
    }

    /// <summary>
    /// ISO 9241-411 のジグザグ順序（ほぼ真向かいへ渡りながら全標的を一巡）。
    ///
    /// 毎回 (n+1)/2 ずつ進むことで、標的数が奇数なら
    ///   ・全標的をちょうど一度ずつ訪れる
    ///   ・隣り合う試行の移動距離が常に等しくなる
    /// という ISO の前提を満たす。15標的なら [0,8,1,9,2,10,...] の順。
    /// </summary>
    private static int[] BuildTappingOrder(int n)
    {
        int step = (n + 1) / 2;
        var order = new int[n];
        for (int k = 0; k < n; k++)
        {
            order[k] = (k * step) % n;
        }
        return order;
    }

    private void RegisterTap(Vector2 tapPos, Vector2 target, string inputType)
    {
        bool hit = Vector2.Distance(tapPos, target) <= targetRadiusPx;
        FittsCondition cond = blockConditions[conditionIndex];

        if (lastTapTime < 0f)
        {
            // シーケンス最初のタップは基準点（移動時間は測らない）
            lastTapTime = Time.unscaledTime;
            lastTapPos = tapPos;
            nextSampleTime = Time.unscaledTime;
        }
        else
        {
            float mtMs = (Time.unscaledTime - lastTapTime) * 1000f;
            trials.Add(new TrialRecord
            {
                sessionId = ExperimentManager.Instance.SessionId,
                condition = ExperimentManager.Instance.Condition.ToString(),
                block = blockIndex,
                fittsCond = cond.id,
                amplitudeMm = cond.amplitudeMm,
                widthMm = cond.widthMm,
                idBits = cond.IndexOfDifficulty,
                trialInCond = orderIndex,
                fromX = lastTapPos.x, fromY = lastTapPos.y,
                targetX = target.x, targetY = target.y,
                tapX = tapPos.x, tapY = tapPos.y,
                mtMs = mtMs,
                hit = hit,
                reentry = reentryCount,
                inputType = inputType,
                timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"),
                trajectory = new List<TrajectoryPoint>(trajectory),
            });
            lastTapTime = Time.unscaledTime;
            lastTapPos = tapPos;
        }

        ShowFlash(target, hit);
        trajectory.Clear();
        reentryCount = 0;
        wasInside = false;

        orderIndex++;
        if (orderIndex >= tappingOrder.Length)
        {
            AdvanceCondition();
        }
        else
        {
            DrawTargets();
            UpdateHud();
        }
    }

    private void AdvanceCondition()
    {
        conditionIndex++;
        if (conditionIndex < blockConditions.Count)
        {
            SetupCondition();
            return;
        }

        // このブロックが終わった
        blockIndex++;
        ClearTargets();
        if (blockIndex < FittsConfig.Blocks)
        {
            phase = Phase.WaitStart;
            ShowMessage(BuildStartMessage());
        }
        else
        {
            Save();
            phase = Phase.Finished;
            ShowMessage($"完了しました（{trials.Count}試行を記録）\n\n画面をタップで条件選択に戻ります");
        }
    }

    // ================================================================
    //  描画
    // ================================================================

    private void BuildUI()
    {
        var canvasObj = new GameObject("FittsCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasObj.transform.SetParent(transform, false);
        canvas = canvasObj.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasObj.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;   // px をそのまま使う
        canvasRect = canvasObj.GetComponent<RectTransform>();

        // 背景
        var bg = CreateImage("Background", canvasRect);
        bg.color = BgColor;
        bg.rectTransform.anchorMin = Vector2.zero;
        bg.rectTransform.anchorMax = Vector2.one;
        bg.rectTransform.offsetMin = Vector2.zero;
        bg.rectTransform.offsetMax = Vector2.zero;

        // 標的（最大数ぶん先に作って、使う分だけ表示する）
        for (int i = 0; i < FittsConfig.TargetCount; i++)
        {
            Image img = CreateImage("Target_" + i, canvasRect);
            img.sprite = CreateCircleSprite(128);
            img.gameObject.SetActive(false);
            targetImages.Add(img);
        }

        // ヒット/ミスの光
        flashImage = CreateImage("Flash", canvasRect);
        flashImage.sprite = CreateCircleSprite(128);
        flashImage.gameObject.SetActive(false);

        // HUD（左上）
        hudText = CreateText("Hud", canvasRect, 32, TextAnchor.UpperLeft);
        hudText.rectTransform.anchorMin = new Vector2(0f, 1f);
        hudText.rectTransform.anchorMax = new Vector2(0f, 1f);
        hudText.rectTransform.pivot = new Vector2(0f, 1f);
        hudText.rectTransform.anchoredPosition = new Vector2(40f, -40f);
        hudText.rectTransform.sizeDelta = new Vector2(1200f, 120f);

        // メッセージ（中央）
        messageText = CreateText("Message", canvasRect, 52, TextAnchor.MiddleCenter);
        messageText.color = AccentColor;
        messageText.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
        messageText.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        messageText.rectTransform.anchoredPosition = Vector2.zero;
        messageText.rectTransform.sizeDelta = new Vector2(1800f, 600f);
    }

    private void DrawTargets()
    {
        float diameter = targetRadiusPx * 2f;
        int nextIndex = tappingOrder[orderIndex];

        for (int i = 0; i < targetImages.Count; i++)
        {
            Image img = targetImages[i];
            img.gameObject.SetActive(true);
            img.color = (i == nextIndex) ? NextTargetColor : IdleTargetColor;
            img.rectTransform.anchorMin = Vector2.zero;
            img.rectTransform.anchorMax = Vector2.zero;
            img.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            img.rectTransform.sizeDelta = new Vector2(diameter, diameter);
            img.rectTransform.anchoredPosition = targetPositions[i];
        }
    }

    private void ClearTargets()
    {
        foreach (Image img in targetImages) { img.gameObject.SetActive(false); }
    }

    private void ShowFlash(Vector2 position, bool hit)
    {
        float diameter = targetRadiusPx * 2f;
        flashImage.gameObject.SetActive(true);
        flashImage.color = hit ? HitFlashColor : MissFlashColor;
        flashImage.rectTransform.anchorMin = Vector2.zero;
        flashImage.rectTransform.anchorMax = Vector2.zero;
        flashImage.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        flashImage.rectTransform.sizeDelta = new Vector2(diameter, diameter);
        flashImage.rectTransform.anchoredPosition = position;
        flashImage.transform.SetAsLastSibling();
        flashUntil = Time.unscaledTime + 0.12f;
    }

    private void UpdateHud()
    {
        FittsCondition cond = blockConditions[conditionIndex];
        hudText.text = $"{ExperimentManager.Instance.Condition}  ブロック{blockIndex + 1}/{FittsConfig.Blocks}  "
                     + $"{cond.id}  A={cond.amplitudeMm}mm W={cond.widthMm}mm "
                     + $"ID={cond.IndexOfDifficulty:F2}  {orderIndex}/{FittsConfig.TargetCount}";
    }

    private void ShowMessage(string text)
    {
        messageText.text = text;
        messageText.gameObject.SetActive(true);
        hudText.text = "";
    }

    private void HideMessage()
    {
        messageText.gameObject.SetActive(false);
    }

    // ================================================================
    //  UI 部品の生成
    // ================================================================

    private static Image CreateImage(string name, RectTransform parent)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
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

    /// <summary>円形のスプライトをコードで作る。</summary>
    private static Sprite circleSprite;
    private static Sprite CreateCircleSprite(int size)
    {
        if (circleSprite != null) { return circleSprite; }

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
                float alpha = Mathf.Clamp01(r - dist);   // 縁を1pxぼかす
                pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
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
        if (trials.Count == 0) { return; }

        try
        {
            var em = ExperimentManager.Instance;
            string root = Path.Combine(Application.persistentDataPath, "experiment");
            string stamp = sessionStartTime.ToString("yyyyMMdd_HHmmss");
            string dir = Path.Combine(root, SafeName(em.SessionId), $"{stamp}_Fitts_{em.Condition}");
            Directory.CreateDirectory(dir);

            WriteCsv(Path.Combine(dir, "fitts_trials.csv"));
            WriteJson(Path.Combine(dir, "fitts_full.json"));
            AppendAll(Path.Combine(root, "fitts_all_trials.csv"));

            Debug.Log($"[FittsTaskRunner] 保存しました（{trials.Count}試行）\n保存先: {dir}");
        }
        catch (Exception e)
        {
            Debug.LogError($"[FittsTaskRunner] 保存に失敗しました: {e}");
        }
    }

    private const string CsvHeader =
        "session_id,condition,block,fitts_cond,A_mm,W_mm,ID_bits,trial_in_cond," +
        "from_x,from_y,target_x,target_y,tap_x,tap_y,MT_ms,hit,reentry,input_type,timestamp";

    private string CsvRow(TrialRecord t)
    {
        var inv = CultureInfo.InvariantCulture;
        return string.Join(",",
            t.sessionId, t.condition, t.block.ToString(), t.fittsCond,
            t.amplitudeMm.ToString("F1", inv), t.widthMm.ToString("F1", inv),
            t.idBits.ToString("F3", inv), t.trialInCond.ToString(),
            t.fromX.ToString("F1", inv), t.fromY.ToString("F1", inv),
            t.targetX.ToString("F1", inv), t.targetY.ToString("F1", inv),
            t.tapX.ToString("F1", inv), t.tapY.ToString("F1", inv),
            t.mtMs.ToString("F1", inv), t.hit ? "1" : "0",
            t.reentry.ToString(), t.inputType, t.timestamp);
    }

    private void WriteCsv(string path)
    {
        var sb = new StringBuilder();
        sb.AppendLine(CsvHeader);
        foreach (TrialRecord t in trials) { sb.AppendLine(CsvRow(t)); }
        File.WriteAllBytes(path, Utf8WithBom(sb.ToString()));
    }

    private void AppendAll(string path)
    {
        var sb = new StringBuilder();
        foreach (TrialRecord t in trials) { sb.AppendLine(CsvRow(t)); }
        if (!File.Exists(path))
        {
            File.WriteAllBytes(path, Utf8WithBom(CsvHeader + Environment.NewLine + sb));
        }
        else
        {
            File.AppendAllText(path, sb.ToString(), new UTF8Encoding(false));
        }
    }

    /// <summary>軌跡を含む完全な記録を JSON で残す。</summary>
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
        sb.AppendLine($"  \"physical_width_mm\": {FittsConfig.PhysicalWidthMm.ToString("F1", inv)},");
        sb.AppendLine($"  \"sample_hz\": {FittsConfig.SampleHz.ToString("F0", inv)},");
        sb.AppendLine($"  \"target_count\": {FittsConfig.TargetCount},");
        sb.AppendLine("  \"trials\": [");

        for (int i = 0; i < trials.Count; i++)
        {
            TrialRecord t = trials[i];
            sb.Append("    {");
            sb.Append($"\"block\": {t.block}, \"fitts_cond\": \"{t.fittsCond}\", ");
            sb.Append($"\"A_mm\": {t.amplitudeMm.ToString("F1", inv)}, \"W_mm\": {t.widthMm.ToString("F1", inv)}, ");
            sb.Append($"\"ID_bits\": {t.idBits.ToString("F3", inv)}, \"trial_in_cond\": {t.trialInCond}, ");
            sb.Append($"\"MT_ms\": {t.mtMs.ToString("F1", inv)}, \"hit\": {(t.hit ? "true" : "false")}, ");
            sb.Append($"\"reentry\": {t.reentry}, ");
            sb.Append($"\"from_px\": [{t.fromX.ToString("F1", inv)}, {t.fromY.ToString("F1", inv)}], ");
            sb.Append($"\"target_px\": [{t.targetX.ToString("F1", inv)}, {t.targetY.ToString("F1", inv)}], ");
            sb.Append($"\"tap_px\": [{t.tapX.ToString("F1", inv)}, {t.tapY.ToString("F1", inv)}], ");
            sb.Append("\"trajectory\": [");
            for (int j = 0; j < t.trajectory.Count; j++)
            {
                TrajectoryPoint p = t.trajectory[j];
                sb.Append($"[{p.tMs.ToString("F1", inv)},{p.x.ToString("F1", inv)},{p.y.ToString("F1", inv)}]");
                if (j < t.trajectory.Count - 1) { sb.Append(","); }
            }
            sb.Append("]}");
            if (i < trials.Count - 1) { sb.Append(","); }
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
