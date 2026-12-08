using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 練習のときだけ、ゲームが始まる前に操作方法と注意事項を出すスクリプト。
///
/// 予備実験モードで「練習」を選んだときにだけ表示される。
/// 本番や Fitts / steering 課題では何もしない。
///
/// 表示している間はゲームの時間を止めるので、コース紹介もカウントダウンも進まない。
/// ボタンを押すと閉じて、そこからゲームが始まる。
///
/// 【Unityエディタでの設定手順】
///   1. InGame シーンを開く
///   2. Hierarchy で右クリック → Create Empty（名前は PracticeInstructionUI など）
///   3. その GameObject にこのスクリプトをアタッチする
///   以上。Inspector での参照設定は不要（表示はコードで組み立てる）。
/// </summary>
public class PracticeInstructionUI : MonoBehaviour
{
    [Header("本文：マウス・タッチパッド条件のとき")]
    [TextArea(3, 10)]
    [SerializeField]
    private string bodyForCursor =
        "・ペンギンをクリックすると、操作できる状態になります（まわりが光ります）\n" +
        "・ペンギンから見てカーソルがある向きに、ペンギンが進みます\n" +
        "・ペンギンから遠いほど速く進みます\n" +
        "・止めたいときは、カーソルをペンギンの中心へ戻してください\n" +
        "\n" +
        "・コースから落ちると、操作がいったん解除されます\n" +
        "　復帰したら、もう一度ペンギンをクリックしてください";

    [Header("本文：直接タッチ・ペン条件のとき")]
    [TextArea(3, 10)]
    [SerializeField]
    private string bodyForTouch =
        "・ペンギンに触れると、操作できる状態になります（まわりが光ります）\n" +
        "・ペンギンから見て指（ペン）がある向きに、ペンギンが進みます\n" +
        "・ペンギンから遠いほど速く進みます\n" +
        "・止めたいときは、指をペンギンの中心へ戻してください\n" +
        "\n" +
        "・指を離すと操作できる状態が解除されます\n" +
        "　続けるには、もう一度ペンギンに触れてください\n" +
        "・コースから落ちたときも解除されます";

    [Header("ボタンの文字")]
    [SerializeField] private string buttonLabel = "はじめる";

    // ===== 色（他の実験用UIと揃える）=====
    private static readonly Color OverlayColor = new Color(0.10f, 0.10f, 0.12f, 0.80f);
    private static readonly Color PanelColor = new Color(0.93f, 0.93f, 0.95f, 1f);
    private static readonly Color TextColor = new Color(0.12f, 0.12f, 0.14f, 1f);
    private static readonly Color TitleColor = new Color(0.16f, 0.47f, 0.90f, 1f);
    private static readonly Color ButtonColor = new Color(0.35f, 0.65f, 0.95f, 1f);

    private GameObject overlay;
    private float savedTimeScale = 1f;
    private bool closing;
    private GameStateMachine stateMachine;

    /// <summary>予備実験の「練習」のときだけ表示する。</summary>
    private static bool ShouldShow()
    {
        var em = ExperimentManager.Instance;
        return em != null
            && em.IsInitialized
            && em.Mode == ExperimentMode.Pilot
            && em.IsPractice;
    }

    private void Start()
    {
        // 予備実験の「練習」のときだけ出す
        var em = ExperimentManager.Instance;
        if (!ShouldShow())
        {
            enabled = false;
            return;
        }

        EnsureEventSystem();
        BuildUI(em.Condition);

        // 読んでいる間はゲームの時間を止める
        savedTimeScale = Time.timeScale;
        Time.timeScale = 0f;
    }

    /// <summary>
    /// 説明を読んでいる間、ゲームの進行を止める。
    ///
    /// 時間（Time.timeScale）を止めるだけでは足りない。
    /// コース紹介は毎フレームの処理の中で Input.anyKeyDown を見てスキップ判定をしており、
    /// 時間が止まっていてもフレーム自体は進むので、クリックを拾ってしまう。
    ///
    /// そこで GameStateMachine の Update を止める。
    /// Start() は走らせるので、PlayerController や各 Canvas の初期化は済んだ状態になる
    /// （コンポーネントごと無効にすると Start() が走らず、初期化されないままになる）。
    /// </summary>
    private void LateUpdate()
    {
        if (closing) { return; }

        if (stateMachine == null)
        {
            stateMachine = FindObjectOfType<GameStateMachine>();
        }
        if (stateMachine != null && stateMachine.enabled)
        {
            stateMachine.enabled = false;
        }
    }

    /// <summary>説明を閉じて、ゲームを進める。</summary>
    private void Close()
    {
        if (closing) { return; }
        closing = true;
        StartCoroutine(CloseRoutine());
    }

    /// <summary>
    /// 閉じる処理。
    ///
    /// コース紹介は Input.anyKeyDown でスキップされる作りなので、
    /// 「はじめる」を押したクリックがそのままスキップとして拾われてしまう。
    /// そこで、時間を戻す前にクリックが離されるのを待ち、さらに1フレーム置く。
    /// </summary>
    private System.Collections.IEnumerator CloseRoutine()
    {
        // 画面はすぐ消して、押した感触を返す
        if (overlay != null) { overlay.SetActive(false); }

        // ボタンから指（ボタン）が離れるまで待つ
        while (Input.GetMouseButton(0) || Input.touchCount > 0)
        {
            yield return null;   // 時間が止まっていても1フレームずつ進む
        }
        // 離した直後のフレームには GetMouseButtonUp などが残るので、2フレーム置く
        yield return null;
        yield return null;

        Time.timeScale = savedTimeScale <= 0f ? 1f : savedTimeScale;

        // 進行を再開する
        if (stateMachine != null) { stateMachine.enabled = true; }

        if (overlay != null) { Destroy(overlay); }
        enabled = false;
    }

    private void OnDestroy()
    {
        // 説明を出したままシーンが切り替わっても、止めっぱなしにならないようにする
        if (Time.timeScale == 0f) { Time.timeScale = 1f; }
        if (stateMachine != null) { stateMachine.enabled = true; }
    }

    private static void EnsureEventSystem()
    {
        if (FindObjectOfType<EventSystem>() != null) { return; }
        new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
    }

    // ================================================================
    //  表示の組み立て
    // ================================================================

    private void BuildUI(InputCondition condition)
    {
        // 条件に合わせて本文を選ぶ
        bool touch = condition == InputCondition.TouchScreen || condition == InputCondition.Pen;
        string body = touch ? bodyForTouch : bodyForCursor;

        var canvasObj = new GameObject("PracticeInstructionCanvas",
            typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasObj.transform.SetParent(transform, false);
        var canvas = canvasObj.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 200;   // 他のUIより手前に出す
        var scaler = canvasObj.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        overlay = canvasObj;

        // 背景（画面全体を覆って、下のUIを押せないようにする）
        Image bg = CreateImage("Overlay", canvasObj.transform, OverlayColor);
        bg.rectTransform.anchorMin = Vector2.zero;
        bg.rectTransform.anchorMax = Vector2.one;
        bg.rectTransform.offsetMin = Vector2.zero;
        bg.rectTransform.offsetMax = Vector2.zero;
        bg.raycastTarget = true;

        // 本体のパネル
        Image panel = CreateImage("Panel", canvasObj.transform, PanelColor);
        panel.sprite = CreateRoundedSprite(24);
        panel.type = Image.Type.Sliced;
        panel.pixelsPerUnitMultiplier = 1f;
        RectTransform prt = panel.rectTransform;
        prt.anchorMin = new Vector2(0.5f, 0.5f);
        prt.anchorMax = new Vector2(0.5f, 0.5f);
        prt.pivot = new Vector2(0.5f, 0.5f);
        prt.sizeDelta = new Vector2(1400f, 760f);
        prt.anchoredPosition = Vector2.zero;

        CreateText("Title", panel.transform, "練習：操作方法の確認", 54, TitleColor,
            new Vector2(0f, 290f), new Vector2(1300f, 80f), TextAnchor.MiddleCenter);

        CreateText("Condition", panel.transform, $"入力条件：{LabelOf(condition)}", 34, TextColor,
            new Vector2(0f, 220f), new Vector2(1300f, 50f), TextAnchor.MiddleCenter);

        CreateText("Body", panel.transform, body, 36, TextColor,
            new Vector2(0f, -10f), new Vector2(1240f, 420f), TextAnchor.UpperLeft);

        CreateButton("StartButton", panel.transform, buttonLabel,
            new Vector2(0f, -290f), new Vector2(420f, 100f), Close);
    }

    private static string LabelOf(InputCondition c)
    {
        switch (c)
        {
            case InputCondition.Mouse: return "マウス";
            case InputCondition.Touchpad: return "タッチパッド";
            case InputCondition.TouchScreen: return "タッチ（指）";
            case InputCondition.Pen: return "ペン";
            default: return c.ToString();
        }
    }

    // ================================================================
    //  UI 部品
    // ================================================================

    private static Image CreateImage(string name, Transform parent, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    private static Text CreateText(string name, Transform parent, string content, int fontSize,
        Color color, Vector2 pos, Vector2 size, TextAnchor anchor)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var text = go.GetComponent<Text>();
        text.font = LoadFont();
        text.fontSize = fontSize;
        text.fontStyle = FontStyle.Bold;
        text.color = color;
        text.alignment = anchor;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.lineSpacing = 1.35f;
        text.raycastTarget = false;
        text.text = content;

        RectTransform rt = text.rectTransform;
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        return text;
    }

    private static void CreateButton(string name, Transform parent, string label,
        Vector2 pos, Vector2 size, UnityEngine.Events.UnityAction onClick)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);

        var img = go.GetComponent<Image>();
        img.color = ButtonColor;
        img.sprite = CreateRoundedSprite(24);
        img.type = Image.Type.Sliced;
        img.pixelsPerUnitMultiplier = 1f;
        img.raycastTarget = true;

        RectTransform rt = img.rectTransform;
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;

        var button = go.GetComponent<Button>();
        button.targetGraphic = img;
        button.onClick.AddListener(onClick);

        Text text = CreateText("Label", go.transform, label, 42,
            new Color(1f, 1f, 1f, 1f), Vector2.zero, size, TextAnchor.MiddleCenter);
        text.rectTransform.anchorMin = Vector2.zero;
        text.rectTransform.anchorMax = Vector2.one;
        text.rectTransform.offsetMin = Vector2.zero;
        text.rectTransform.offsetMax = Vector2.zero;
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

    /// <summary>角丸の四角形スプライト（他の実験用UIと同じ作り方）。</summary>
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
