using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 予備実験モードの入口と設定画面。
///
/// タイトル画面の左上に「予備実験モード」ボタンを出し、押すと予備実験用の画面
/// （参加者ID・入力条件4つ・プレイ番号・ステージ・開始）に切り替わる。
/// 本実験用の既存UI（ConditionSelectUI など）には一切手を加えない。
///
/// UIはこのスクリプトが実行時にすべて組み立てるので、Inspector での参照設定は不要。
///
/// 【Unityエディタでの設定手順】
///   1. Title シーンを開く
///   2. Hierarchy で右クリック → Create Empty（名前は PilotModeUI など）
///   3. その GameObject にこのスクリプトをアタッチする
///   以上。
///
/// 【動作】
///   - 「開始」を押すと ExperimentManager を Pilot モードで初期化して InGame へ移る
///   - プレイ後に Result → Home でタイトルへ戻ると、自動的に予備実験画面が開き、
///     参加者IDは入力済みの状態になる（条件とプレイ番号は毎回選び直す）
///   - 「本実験の画面へ戻る」で、元のタイトル画面（本実験用）に戻る
/// </summary>
public class PilotModeUI : MonoBehaviour
{
    [Header("遷移先")]
    [SerializeField] private string gameSceneName = "InGame";
    [SerializeField] private string fittsSceneName = "FittsTask";
    [SerializeField] private string steeringSceneName = "SteeringTask";

    [Header("本番を何回続けるか")]
    [Tooltip("本番を選んだとき、同じ条件で続けてプレイする回数")]
    [SerializeField] private int trialsPerCondition = 2;

    [Header("使用するステージ（全条件で共通：ステージ1）")]
    [Tooltip("StageTypeの何番目を使うか。1=ステージ1。全条件・全プレイで同じコースを使う")]
    [SerializeField] private int fixedStageIndex = 1;

    // ===== 色 =====
    private static readonly Color PanelColor = new Color(0.87f, 0.87f, 0.89f, 1f);
    private static readonly Color ButtonColor = new Color(0.98f, 0.98f, 0.98f, 1f);
    private static readonly Color SelectedColor = new Color(0.55f, 0.90f, 0.55f, 1f);
    private static readonly Color StartColor = new Color(0.35f, 0.65f, 0.95f, 1f);
    private static readonly Color TextColor = new Color(0.12f, 0.12f, 0.14f, 1f);
    private static readonly Color ErrorColor = new Color(0.80f, 0.15f, 0.15f, 1f);

    // 条件ボタンの表示順とラベル
    private static readonly InputCondition[] Conditions =
    {
        InputCondition.Mouse, InputCondition.Touchpad, InputCondition.TouchScreen, InputCondition.Pen,
    };
    private static readonly string[] ConditionLabels = { "マウス", "タッチパッド", "タッチ（指）", "ペン" };

    private Font font;
    private GameObject openButtonObj;
    private GameObject panelObj;
    private InputField idInput;
    private Text messageText;
    private Text lastRunText;

    private readonly List<Image> conditionImages = new List<Image>();
    private readonly List<Image> playImages = new List<Image>();

    private int selectedConditionIndex = -1;
    private int selectedPlayNumber = -1;
    private readonly List<GameObject> gameOnlyObjects = new List<GameObject>();   // ゲーム選択時だけ出す
    private int selectedTask = -1;             // 0=Fitts課題, 1=steering課題, 2=ゲーム（未選択は -1）
    private readonly List<Image> taskImages = new List<Image>();

    // ================================================================
    //  初期化
    // ================================================================

    private void Start()
    {
        font = LoadFont();
        EnsureEventSystem();
        BuildUI();

        // 予備実験のプレイから戻ってきたときは、予備実験画面を自動で開く
        var em = ExperimentManager.Instance;
        bool returningFromPilot = em != null && em.IsInitialized && em.Mode == ExperimentMode.Pilot;
        if (returningFromPilot)
        {
            idInput.text = em.SessionId;
            string kind;
            if (em.PlayNumber < 0) { kind = "Fitts / steering課題"; }
            else if (em.IsPractice) { kind = "練習"; }
            else { kind = $"本番 {em.PlayNumber}/{em.TrialsPerCondition}"; }
            lastRunText.text = $"前回：{LabelOf(em.Condition)} ／ {kind}";
            SetPanelOpen(true);
        }
        else
        {
            SetPanelOpen(false);
        }
    }

    private static Font LoadFont()
    {
        try
        {
            Font f = Font.CreateDynamicFontFromOSFont(
                new[] { "Yu Gothic UI", "Meiryo UI", "Meiryo", "MS Gothic" }, 32);
            if (f != null) { return f; }
        }
        catch (Exception) { }
        return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
    }

    private static void EnsureEventSystem()
    {
        if (FindObjectOfType<EventSystem>() != null) { return; }
        new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
    }

    private static string LabelOf(InputCondition c)
    {
        int i = Array.IndexOf(Conditions, c);
        return i >= 0 ? ConditionLabels[i] : c.ToString();
    }

    // ================================================================
    //  UI の組み立て
    // ================================================================

    private void BuildUI()
    {
        // --- 専用キャンバス（既存UIより手前に表示）---
        var canvasObj = new GameObject("PilotModeCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasObj.transform.SetParent(transform, false);
        var canvas = canvasObj.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        var scaler = canvasObj.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        Transform root = canvasObj.transform;

        // 入口は TitleMenuUI が受け持つので、ここでは作らない。
        // （openButtonObj は使わないが、他の処理で参照しているため空のままにしておく）

        // --- 予備実験画面（全面を覆う）---
        panelObj = new GameObject("PilotPanel", typeof(RectTransform), typeof(Image));
        panelObj.transform.SetParent(root, false);
        var prt = panelObj.GetComponent<RectTransform>();
        prt.anchorMin = Vector2.zero;
        prt.anchorMax = Vector2.one;
        prt.offsetMin = Vector2.zero;
        prt.offsetMax = Vector2.zero;
        panelObj.GetComponent<Image>().color = PanelColor;   // 下の本実験用UIへのクリックも遮る
        Transform p = panelObj.transform;
        Vector2 center = new Vector2(0.5f, 0.5f);

        CreateText("Title", p, center, new Vector2(0f, 455f), new Vector2(1600f, 90f), "予備実験モード", 64, TextColor);
        lastRunText = CreateText("LastRun", p, center, new Vector2(0f, 385f), new Vector2(1600f, 50f), "", 30, TextColor);

        // 参加者ID
        CreateText("IdLabel", p, center, new Vector2(-420f, 300f), new Vector2(300f, 70f), "参加者ID", 40, TextColor);
        idInput = CreateInputField("IdInput", p, center, new Vector2(80f, 300f), new Vector2(620f, 90f), "IDを入力", 44);

        // 課題の選択
        CreateText("TaskLabel", p, center, new Vector2(-620f, 205f), new Vector2(360f, 60f), "課題", 40, TextColor);
        string[] taskLabels = { "Fitts課題", "steering課題", "ゲーム" };
        for (int i = 0; i < taskLabels.Length; i++)
        {
            int task = i;
            Button b = CreateButton("Task_" + i, p, center, new Vector2(-240f + i * 360f, 205f),
                new Vector2(330f, 90f), taskLabels[i], 34, () => SelectTask(task));
            taskImages.Add(b.GetComponent<Image>());
        }

        // 入力条件
        CreateText("CondLabel", p, center, new Vector2(0f, 115f), new Vector2(1600f, 60f), "入力条件", 40, TextColor);
        for (int i = 0; i < Conditions.Length; i++)
        {
            int index = i;
            Button b = CreateButton("Cond_" + Conditions[i], p, center, new Vector2(RowX(i, Conditions.Length, 400f), 25f),
                new Vector2(370f, 110f), ConditionLabels[i], 44, () => SelectCondition(index));
            conditionImages.Add(b.GetComponent<Image>());
        }
        CreateText("CondHint", p, center, new Vector2(0f, -55f), new Vector2(1700f, 45f),
            "マウス↔タッチパッド、指↔ペンは、実験者が実物のデバイスを切り替えてください", 28, TextColor);

        // 練習 / 本番（ゲームを選んだときだけ表示する）
        Text playLabel = CreateText("PlayLabel", p, center, new Vector2(0f, -120f),
            new Vector2(1600f, 60f), "プレイ種別", 40, TextColor);
        gameOnlyObjects.Add(playLabel.gameObject);

        string[] playLabels = { "練習（1回のみ）", $"本番（{trialsPerCondition}回続けて行います）" };
        for (int n = 0; n < 2; n++)
        {
            int number = n;   // 0=練習, 1=本番の1回目
            Button b = CreateButton("Play_" + n, p, center, new Vector2(RowX(n, 2, 640f), -200f),
                new Vector2(600f, 100f), playLabels[n], 34, () => SelectPlayNumber(number));
            playImages.Add(b.GetComponent<Image>());
            gameOnlyObjects.Add(b.gameObject);
        }

        // ステージ（全条件で共通のため選択不可。表示のみ）
        Text stageLabel = CreateText("StageLabel", p, center, new Vector2(0f, -290f), new Vector2(1700f, 60f),
            $"ステージ：ステージ{fixedStageIndex}（全条件共通）", 36, TextColor);
        gameOnlyObjects.Add(stageLabel.gameObject);

        // メッセージ・開始・戻る
        messageText = CreateText("Message", p, center, new Vector2(0f, -355f), new Vector2(1700f, 55f), "", 36, ErrorColor);
        Button start = CreateButton("StartPilotButton", p, center, new Vector2(0f, -430f),
            new Vector2(520f, 110f), "開始", 52, OnStartClicked);
        start.GetComponent<Image>().color = StartColor;
        CreateButton("BackButton", p, new Vector2(0f, 0f), new Vector2(260f, 75f),
            new Vector2(400f, 90f), "メニューへ戻る", 32, () => SetPanelOpen(false));

        // 記録したCSVの保存先フォルダを開く（エクスプローラ等）
        CreateButton("OpenDataButton", p, new Vector2(1f, 0f), new Vector2(-280f, 75f),
            new Vector2(500f, 90f), "データフォルダを開く", 32, OpenDataFolder);


        UpdateGameOnlyVisibility();
        RefreshHighlights();
    }

    /// <summary>横一列に count 個並べるときの i 番目の x 座標（中央揃え）。</summary>
    private static float RowX(int i, int count, float pitch)
    {
        return (i - (count - 1) * 0.5f) * pitch;
    }

    // ================================================================
    //  操作
    // ================================================================

    /// <summary>外（TitleMenuUI）から予備実験の画面を開く。</summary>
    public void OpenPanel()
    {
        SetPanelOpen(true);
    }

    private void SetPanelOpen(bool open)
    {
        panelObj.SetActive(open);
        if (openButtonObj != null) { openButtonObj.SetActive(!open); }
        if (open) { messageText.text = ""; }

        // 閉じたときは、タイトルの入口メニューへ戻す
        if (!open)
        {
            var menu = FindObjectOfType<TitleMenuUI>();
            if (menu != null) { menu.BackToMenu(); }
        }
    }

    private void SelectTask(int task)
    {
        selectedTask = task;
        messageText.text = "";
        UpdateGameOnlyVisibility();
        RefreshHighlights();
    }

    /// <summary>練習/本番とステージの表示は、ゲームを選んだときだけにする。</summary>
    private void UpdateGameOnlyVisibility()
    {
        bool isGame = selectedTask == 2;
        foreach (GameObject obj in gameOnlyObjects)
        {
            if (obj != null) { obj.SetActive(isGame); }
        }
    }

    private void SelectCondition(int index)
    {
        selectedConditionIndex = index;
        messageText.text = "";
        RefreshHighlights();
    }

    private void SelectPlayNumber(int number)
    {
        selectedPlayNumber = number;
        messageText.text = "";
        RefreshHighlights();
    }

    private void RefreshHighlights()
    {
        for (int i = 0; i < taskImages.Count; i++)
        {
            taskImages[i].color = i == selectedTask ? SelectedColor : ButtonColor;
        }
        for (int i = 0; i < conditionImages.Count; i++)
        {
            conditionImages[i].color = i == selectedConditionIndex ? SelectedColor : ButtonColor;
        }
        for (int i = 0; i < playImages.Count; i++)
        {
            playImages[i].color = i == selectedPlayNumber ? SelectedColor : ButtonColor;
        }
    }

    /// <summary>
    /// 実験データ（CSV）の保存先フォルダを、OSのファイル管理ソフトで開く。
    /// experiment フォルダが未作成のとき（まだ1回も記録していないとき）は、
    /// その親である persistentDataPath を開く。
    /// </summary>
    private void OpenDataFolder()
    {
        string path = Path.Combine(Application.persistentDataPath, "experiment");
        if (!Directory.Exists(path))
        {
            path = Application.persistentDataPath;
            messageText.text = "まだ実験データがありません。保存先の親フォルダを開きます";
        }
        else
        {
            messageText.text = "";
        }

        Debug.Log($"[PilotModeUI] データフォルダを開きます: {path}");

        try
        {
            switch (Application.platform)
            {
                case RuntimePlatform.WindowsEditor:
                case RuntimePlatform.WindowsPlayer:
                    System.Diagnostics.Process.Start(path.Replace('/', '\\'));
                    break;
                case RuntimePlatform.OSXEditor:
                case RuntimePlatform.OSXPlayer:
                    System.Diagnostics.Process.Start("open", path);
                    break;
                case RuntimePlatform.LinuxEditor:
                case RuntimePlatform.LinuxPlayer:
                    System.Diagnostics.Process.Start("xdg-open", path);
                    break;
                default:
                    messageText.text = "この環境ではフォルダを開けません";
                    break;
            }
        }
        catch (Exception e)
        {
            Debug.LogError($"[PilotModeUI] フォルダを開けませんでした: {path}\n{e.Message}");
            messageText.text = "フォルダを開けませんでした（Consoleにパスを出力しました）";
        }
    }

    private void OnStartClicked()
    {
        string sessionId = idInput.text.Trim();
        if (string.IsNullOrEmpty(sessionId)) { messageText.text = "参加者IDを入力してください"; return; }
        if (selectedTask < 0) { messageText.text = "課題を選んでください"; return; }
        if (selectedConditionIndex < 0) { messageText.text = "入力条件を選んでください"; return; }
        if (selectedTask == 2 && selectedPlayNumber < 0) { messageText.text = "練習か本番かを選んでください"; return; }

        if (ExperimentManager.Instance == null)
        {
            new GameObject("ExperimentManager").AddComponent<ExperimentManager>();
        }

        if (selectedTask != 2)
        {
            // Fitts / steering 課題：プレイ番号とステージは使わない
            ExperimentManager.Instance.Initialize(
                sessionId, Conditions[selectedConditionIndex], ExperimentMode.Pilot, -1, 1);
            string sceneName = selectedTask == 0 ? fittsSceneName : steeringSceneName;
            if (Application.CanStreamedLevelBeLoaded(sceneName))
            {
                SceneManager.LoadScene(sceneName);
            }
            else
            {
                // シーン名の綴り違いや Build Settings への追加忘れをここで知らせる
                messageText.text = $"シーン「{sceneName}」が見つかりません（Build Settings を確認）";
                Debug.LogError($"[PilotModeUI] シーン「{sceneName}」を読み込めません。"
                             + "名前の綴りと、File → Build Settings に追加されているかを確認してください。");
            }
        }
        else
        {
            ExperimentManager.Instance.Initialize(
                sessionId, Conditions[selectedConditionIndex], ExperimentMode.Pilot,
                selectedPlayNumber, trialsPerCondition);
            StageGenerator.SetStageType((StageType)fixedStageIndex);
            SceneManager.LoadScene(gameSceneName);
        }
    }

    // ================================================================
    //  UI 部品の生成
    // ================================================================

    /// <summary>
    /// 角丸の四角形スプライトを作って返す（コードで描画）。
    /// 9-slice（border）を設定しているので、ボタンの大きさが変わっても角の丸みは保たれる。
    /// </summary>
    private static Sprite CreateRoundedSprite(int radius)
    {
        int size = radius * 2 + 2;              // 角2つ分＋引き伸ばし用の2px
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;

        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                // 最も近い角の中心からの距離で、内側か外側かを判定する
                float cx = x < radius ? radius - 0.5f : (x > size - radius - 1 ? size - radius - 0.5f : x);
                float cy = y < radius ? radius - 0.5f : (y > size - radius - 1 ? size - radius - 0.5f : y);
                float dist = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                // 縁を1pxぼかして、ギザギザを目立たなくする
                float alpha = Mathf.Clamp01(radius - dist + 0.5f);
                pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
            }
        }
        tex.SetPixels(pixels);
        tex.Apply();

        return Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
            SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
    }

    private static Sprite roundedSprite;
    private static Sprite RoundedSprite
    {
        get
        {
            if (roundedSprite == null) { roundedSprite = CreateRoundedSprite(24); }
            return roundedSprite;
        }
    }

    /// <summary>Imageを角丸にする。</summary>
    private static void MakeRounded(Image image)
    {
        image.sprite = RoundedSprite;
        image.type = Image.Type.Sliced;
        image.pixelsPerUnitMultiplier = 1f;
    }

    private static RectTransform CreateRect(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = anchor;
        rt.anchorMax = anchor;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        return rt;
    }

    private static void Stretch(RectTransform rt, float paddingX)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(paddingX, 0f);
        rt.offsetMax = new Vector2(-paddingX, 0f);
    }

    private Text CreateText(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size,
        string content, int fontSize, Color color)
    {
        RectTransform rt = CreateRect(name, parent, anchor, pos, size);
        var text = rt.gameObject.AddComponent<Text>();
        text.font = font;
        text.fontSize = fontSize;
        text.fontStyle = FontStyle.Bold;
        text.color = color;
        text.alignment = TextAnchor.MiddleCenter;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.raycastTarget = false;
        text.text = content;
        return text;
    }

    private Button CreateButton(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size,
        string label, int fontSize, UnityEngine.Events.UnityAction onClick)
    {
        RectTransform rt = CreateRect(name, parent, anchor, pos, size);
        var image = rt.gameObject.AddComponent<Image>();
        image.color = ButtonColor;
        MakeRounded(image);
        var button = rt.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(onClick);

        Text text = CreateText("Label", rt, new Vector2(0.5f, 0.5f), Vector2.zero, size, label, fontSize, TextColor);
        Stretch(text.rectTransform, 0f);
        return button;
    }

    private InputField CreateInputField(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size,
        string placeholder, int fontSize)
    {
        RectTransform rt = CreateRect(name, parent, anchor, pos, size);
        var image = rt.gameObject.AddComponent<Image>();
        image.color = Color.white;
        MakeRounded(image);
        var input = rt.gameObject.AddComponent<InputField>();
        input.targetGraphic = image;

        Text text = CreateText("Text", rt, new Vector2(0.5f, 0.5f), Vector2.zero, size, "", fontSize, TextColor);
        Stretch(text.rectTransform, 20f);
        text.alignment = TextAnchor.MiddleLeft;
        text.fontStyle = FontStyle.Normal;
        text.supportRichText = false;

        Text ph = CreateText("Placeholder", rt, new Vector2(0.5f, 0.5f), Vector2.zero, size, placeholder, fontSize,
            new Color(0.55f, 0.55f, 0.58f, 1f));
        Stretch(ph.rectTransform, 20f);
        ph.alignment = TextAnchor.MiddleLeft;
        ph.fontStyle = FontStyle.Normal;

        input.textComponent = text;
        input.placeholder = ph;
        input.lineType = InputField.LineType.SingleLine;
        return input;
    }
}
