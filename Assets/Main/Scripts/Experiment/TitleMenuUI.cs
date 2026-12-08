using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// タイトル画面を実験者用の入口にするスクリプト。
///
/// タイトルを開いた時点では「本実験」「予備実験」「レイテンシ測定」の3つだけを出し、
/// 本実験の条件選択（参加者ID・条件ボタン・ステージ選択など）は隠しておく。
/// 「本実験」を押したときだけ、もとの条件選択UIを表示する。
///
/// もとの UI（ConditionSelectUI が使っているオブジェクト）には手を加えず、
/// 表示・非表示を切り替えるだけなので、本実験の仕様が固まってから
/// 作り直すこともできる。
///
/// 予備実験は PilotModeUI が担当しているので、このスクリプトは
/// その画面を開くきっかけを作るだけ。
///
/// 【Unityエディタでの設定手順】
///   1. Title シーンを開く
///   2. Hierarchy で右クリック → Create Empty（名前は TitleMenuUI など）
///   3. その GameObject にこのスクリプトをアタッチする
///   以上。Inspector での参照設定は不要。
/// </summary>
public class TitleMenuUI : MonoBehaviour
{
    [Header("本実験の条件選択に使うオブジェクト名")]
    [Tooltip("ここに挙げた名前のオブジェクトを、「本実験」を押したときだけ表示する")]
    [SerializeField]
    private string[] mainExperimentObjects =
    {
        "PerticipantID_Input",
        "ConditionButton_Mouse",
        "ConditionButton_TouchPad",
        "ConditionButton_TouchScreen",
        "CountButton_0", "CountButton_1", "CountButton_2",
        "CountButton_3", "CountButton_4", "CountButton_5",
        "StageSelectScrollView",
        "StartButton",
        "ErrorText",
        "ExperimentUI",
    };

    [Header("遷移先")]
    [SerializeField] private string latencySceneName = "LatencyTest";

    // ===== 色（他の実験用UIと揃える）=====
    private static readonly Color PanelColor = new Color(0.87f, 0.87f, 0.89f, 1f);
    private static readonly Color ButtonColor = new Color(0.98f, 0.98f, 0.98f, 1f);
    private static readonly Color MainColor = new Color(0.35f, 0.65f, 0.95f, 1f);
    private static readonly Color TextColor = new Color(0.12f, 0.12f, 0.14f, 1f);

    private GameObject menuPanel;
    private GameObject backButtonObj;   // 本実験の画面に出す「メニューへ戻る」
    private readonly List<GameObject> mainObjects = new List<GameObject>();
    private Font font;

    private void Start()
    {
        font = LoadFont();
        EnsureEventSystem();
        CacheMainObjects();
        BuildMenu();

        // 予備実験から戻ってきたときは、PilotModeUI が自分で画面を開くので
        // この入口は隠しておく
        var em = ExperimentManager.Instance;
        bool returningFromPilot = em != null && em.IsInitialized && em.Mode == ExperimentMode.Pilot;

        ShowMenu(!returningFromPilot);
        ShowMainExperiment(false);
    }

    /// <summary>
    /// 本実験の画面に出す「メニューへ戻る」ボタン。
    /// もとの条件選択UIには手を加えず、上に重ねる形で置く。
    /// </summary>
    private void BuildBackButton(Transform parent)
    {
        Button back = CreateButton("BackToMenuButton", parent, new Vector2(0f, 1f),
            new Vector2(260f, -80f), new Vector2(420f, 90f), "メニューへ戻る", 32, BackToMenu);
        backButtonObj = back.gameObject;
        backButtonObj.SetActive(false);
    }

    /// <summary>本実験の条件選択に使うオブジェクトを集めておく。</summary>
    private void CacheMainObjects()
    {
        foreach (string name in mainExperimentObjects)
        {
            GameObject obj = GameObject.Find(name);
            if (obj != null) { mainObjects.Add(obj); }
            // 見つからなくても止めない（シーンの構成が変わっても動くように）
        }
    }

    private void ShowMainExperiment(bool visible)
    {
        foreach (GameObject obj in mainObjects)
        {
            if (obj != null) { obj.SetActive(visible); }
        }
        // 本実験の画面を出している間だけ、戻るボタンも出す
        if (backButtonObj != null) { backButtonObj.SetActive(visible); }
    }

    private void ShowMenu(bool visible)
    {
        if (menuPanel != null) { menuPanel.SetActive(visible); }
    }

    // ================================================================
    //  各ボタンの動作
    // ================================================================

    /// <summary>本実験：もとの条件選択UIを表示する。</summary>
    private void OnMainExperiment()
    {
        ShowMenu(false);
        ShowMainExperiment(true);
    }

    /// <summary>予備実験：PilotModeUI の画面を開く。</summary>
    private void OnPilotExperiment()
    {
        var pilot = FindObjectOfType<PilotModeUI>();
        if (pilot == null)
        {
            Debug.LogError("[TitleMenuUI] PilotModeUI が見つかりません。"
                         + "Title シーンにアタッチされているか確認してください。");
            return;
        }
        ShowMenu(false);
        pilot.OpenPanel();
    }

    /// <summary>レイテンシ測定の画面へ移る。</summary>
    private void OnLatencyTest()
    {
        if (!Application.CanStreamedLevelBeLoaded(latencySceneName))
        {
            Debug.LogError($"[TitleMenuUI] シーン「{latencySceneName}」を読み込めません。"
                         + "Build Settings を確認してください。");
            return;
        }

        if (ExperimentManager.Instance == null)
        {
            new GameObject("ExperimentManager").AddComponent<ExperimentManager>();
        }
        ExperimentManager.Instance.Initialize("latency", InputCondition.Mouse, ExperimentMode.Pilot, -1, 1);
        SceneManager.LoadScene(latencySceneName);
    }

    /// <summary>予備実験の画面を閉じたときに、この入口へ戻る。</summary>
    public void BackToMenu()
    {
        ShowMainExperiment(false);
        ShowMenu(true);
    }

    // ================================================================
    //  メニューの組み立て
    // ================================================================

    private void BuildMenu()
    {
        var canvasObj = new GameObject("TitleMenuCanvas",
            typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasObj.transform.SetParent(transform, false);
        var canvas = canvasObj.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 90;   // もとのUIより手前、予備実験画面より奥
        var scaler = canvasObj.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        menuPanel = new GameObject("MenuPanel", typeof(RectTransform), typeof(Image));
        menuPanel.transform.SetParent(canvasObj.transform, false);
        var prt = menuPanel.GetComponent<RectTransform>();
        prt.anchorMin = Vector2.zero;
        prt.anchorMax = Vector2.one;
        prt.offsetMin = Vector2.zero;
        prt.offsetMax = Vector2.zero;
        menuPanel.GetComponent<Image>().color = PanelColor;

        Transform p = menuPanel.transform;
        Vector2 center = new Vector2(0.5f, 0.5f);

        CreateText("Title", p, center, new Vector2(0f, 300f), new Vector2(1600f, 100f),
            "Sliding Penguin 実験", 72, TextColor);

        Button main = CreateButton("MainButton", p, center, new Vector2(0f, 60f),
            new Vector2(700f, 120f), "本実験", 48, OnMainExperiment);
        main.GetComponent<Image>().color = MainColor;

        CreateButton("PilotButton", p, center, new Vector2(0f, -90f),
            new Vector2(700f, 120f), "予備実験", 48, OnPilotExperiment);

        CreateButton("LatencyButton", p, center, new Vector2(0f, -240f),
            new Vector2(700f, 100f), "レイテンシ測定", 38, OnLatencyTest);

        // 本実験の画面用の戻るボタン（メニューとは別に、常に手前へ置く）
        BuildBackButton(canvasObj.transform);
    }

    // ================================================================
    //  UI 部品
    // ================================================================

    private static RectTransform CreateRect(string name, Transform parent, Vector2 anchor,
        Vector2 pos, Vector2 size)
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

    private Text CreateText(string name, Transform parent, Vector2 anchor, Vector2 pos,
        Vector2 size, string content, int fontSize, Color color)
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

    private Button CreateButton(string name, Transform parent, Vector2 anchor, Vector2 pos,
        Vector2 size, string label, int fontSize, UnityEngine.Events.UnityAction onClick)
    {
        RectTransform rt = CreateRect(name, parent, anchor, pos, size);
        var image = rt.gameObject.AddComponent<Image>();
        image.color = ButtonColor;
        image.sprite = CreateRoundedSprite(24);
        image.type = Image.Type.Sliced;
        image.pixelsPerUnitMultiplier = 1f;

        var button = rt.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(onClick);

        Text text = CreateText("Label", rt, new Vector2(0.5f, 0.5f), Vector2.zero, size,
            label, fontSize, TextColor);
        text.rectTransform.anchorMin = Vector2.zero;
        text.rectTransform.anchorMax = Vector2.one;
        text.rectTransform.offsetMin = Vector2.zero;
        text.rectTransform.offsetMax = Vector2.zero;
        return button;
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

    private static void EnsureEventSystem()
    {
        if (FindObjectOfType<EventSystem>() != null) { return; }
        new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
    }

    private static Sprite roundedSprite;
    private static Sprite CreateRoundedSprite(int radius)
    {
        if (roundedSprite != null) { return roundedSprite; }

        int size = radius * 2 + 2;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;

        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float cx = x < radius ? radius - 0.5f : (x > size - radius - 1 ? size - radius - 0.5f : x);
                float cy = y < radius ? radius - 0.5f : (y > size - radius - 1 ? size - radius - 0.5f : y);
                float dist = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                pixels[y * size + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(radius - dist + 0.5f));
            }
        }
        tex.SetPixels(pixels);
        tex.Apply();

        roundedSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f),
            100f, 0, SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
        return roundedSprite;
    }
}
