using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// レイテンシ（入力してから画面が変わるまでの遅れ）を測るための画面。
///
/// 【測り方】
///   1. この画面を開き、入力条件のデバイスを用意する
///   2. スマートフォンの高速度撮影（iPhone なら 1080p/240fps のスローモーション）で、
///      指やマウスと画面の両方が映るように撮る
///   3. 画面に触れる（クリックする）と、画面全体の色がすぐ反転する
///   4. 撮った映像で「触れたコマ」と「色が変わったコマ」の差を数える
///      240fps なら 1コマ = 約4.17ms
///   5. 各条件で5〜10回くり返し、その中央値を記録する
///
/// 入力条件ごとの遅れの差を把握するための画面で、絶対値を精密に測るものではない。
/// Chen &amp; Tung (2023) はレイテンシを入力デバイス比較の最大の交絡要因として挙げており、
/// 本研究でも条件間の差を実測して報告するために用いる。
///
/// 【条件の切り替え】
///   1〜4 キーで、測定中の条件の表示を切り替えられる（マウス・タッチパッド・タッチ・ペン）。
///   測定の動作自体は変わらないので、実際に使うデバイスを持ち替えて、
///   表示を合わせてから測る。切り替えると回数が0に戻る。
///
/// 【使い方のコツ】
///   ・反転する色は白と黒なので、映像で変化が分かりやすい
///   ・画面の端に触れると、指と画面の変化を同じコマに収めやすい
///   ・押した回数は画面の隅に出るので、撮影と記録の突き合わせに使える
///   ・マウスやタッチパッドは、ボタンを押し込む指と画面が同じコマに映るよう、
///     デバイスを画面の手前に置いて、指が横から見える角度で撮ると数えやすい
///
/// 【Unityエディタでの設定手順】
///   1. 専用シーン（例：LatencyTest）を新規作成する
///   2. Hierarchy で右クリック → Create Empty（名前は LatencyTestUI など）
///   3. その GameObject にこのスクリプトをアタッチする
///   4. File → Build Settings でそのシーンをリストに追加する
/// </summary>
public class LatencyTestUI : MonoBehaviour
{
    [Header("戻り先のシーン")]
    [SerializeField] private string titleSceneName = "Title";

    [Header("反転する色")]
    [SerializeField] private Color colorA = Color.black;
    [SerializeField] private Color colorB = Color.white;

    private Image background;
    private Text infoText;
    private Text countText;
    private bool isB;
    private int pressCount;

    // 測定中の条件（数字キーで切り替える）。記録のためだけで、動作は変わらない
    private static readonly InputCondition[] Conditions =
    {
        InputCondition.Mouse, InputCondition.Touchpad,
        InputCondition.TouchScreen, InputCondition.Pen,
    };
    private static readonly string[] ConditionLabels = { "マウス", "タッチパッド", "タッチ（指）", "ペン" };
    private int conditionIndex;

    private void Start()
    {
        // フレームレートを固定しておく（描画の遅れを一定にするため）
        Application.targetFrameRate = 60;
        QualitySettings.vSyncCount = 1;

        // 入口で選ばれていた条件があれば、それを初期値にする
        if (ExperimentManager.Instance != null && ExperimentManager.Instance.IsInitialized)
        {
            int i = Array.IndexOf(Conditions, ExperimentManager.Instance.Condition);
            if (i >= 0) { conditionIndex = i; }
        }

        EnsureEventSystem();
        BuildUI();
        Apply();
    }

    private void Update()
    {
        // 入力があった瞬間に色を反転する。
        // 判定は押し下げ（触れた瞬間）だけ。離したときは反応しない。
        if (GetPressDown())
        {
            isB = !isB;
            pressCount++;
            Apply();
        }

        // 数字キーで測定する条件を切り替える（記録用の表示が変わるだけ）
        for (int i = 0; i < Conditions.Length; i++)
        {
            if (Input.GetKeyDown(KeyCode.Alpha1 + i))
            {
                conditionIndex = i;
                pressCount = 0;   // 条件を変えたら数え直す
                Apply();
            }
        }

        // Esc でタイトルへ戻る
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            // 予備実験の画面が自動で開かないよう、実験の情報を消しておく
            if (ExperimentManager.Instance != null)
            {
                ExperimentManager.Instance.ClearSession();
            }
            UnityEngine.SceneManagement.SceneManager.LoadScene(titleSceneName);
        }
    }

    /// <summary>
    /// 押し下げ（触れた瞬間・クリックした瞬間）があったか。
    /// タッチとマウスの両方を受け付ける
    /// （Windows のペンは環境によってマウスとして届くため）。
    /// </summary>
    private static bool GetPressDown()
    {
        if (Input.touchCount > 0 && Input.GetTouch(0).phase == TouchPhase.Began) { return true; }
        return Input.GetMouseButtonDown(0);
    }

    private void Apply()
    {
        background.color = isB ? colorB : colorA;

        // 文字は背景と反対の色にして、どちらの状態でも読めるようにする
        Color textColor = isB ? colorA : colorB;
        infoText.color = textColor;
        countText.color = textColor;
        countText.text = pressCount.ToString();

        infoText.text = $"レイテンシ測定　測定中の条件：{ConditionLabels[conditionIndex]}\n"
                      + "画面に触れる（クリックする）と色が反転します\n"
                      + "高速度撮影で「触れたコマ」と「色が変わったコマ」の差を数えてください\n"
                      + "1〜4 キーで条件を切り替え　Esc でタイトルへ戻る";
    }

    private static void EnsureEventSystem()
    {
        if (FindObjectOfType<EventSystem>() != null) { return; }
        new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
    }

    // ================================================================
    //  表示の組み立て
    // ================================================================

    private void BuildUI()
    {
        var canvasObj = new GameObject("LatencyTestCanvas",
            typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasObj.transform.SetParent(transform, false);
        var canvas = canvasObj.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvasObj.GetComponent<CanvasScaler>().uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        RectTransform root = canvasObj.GetComponent<RectTransform>();

        // 背景（画面全体）
        var bgObj = new GameObject("Background", typeof(RectTransform), typeof(Image));
        bgObj.transform.SetParent(root, false);
        background = bgObj.GetComponent<Image>();
        background.raycastTarget = false;
        RectTransform brt = background.rectTransform;
        brt.anchorMin = Vector2.zero;
        brt.anchorMax = Vector2.one;
        brt.offsetMin = Vector2.zero;
        brt.offsetMax = Vector2.zero;

        infoText = CreateText("Info", root, 34, TextAnchor.UpperLeft);
        infoText.rectTransform.anchorMin = new Vector2(0f, 1f);
        infoText.rectTransform.anchorMax = new Vector2(0f, 1f);
        infoText.rectTransform.pivot = new Vector2(0f, 1f);
        infoText.rectTransform.anchoredPosition = new Vector2(50f, -50f);
        infoText.rectTransform.sizeDelta = new Vector2(1600f, 200f);

        // 押した回数（撮影した映像と記録を突き合わせるのに使う）
        countText = CreateText("Count", root, 96, TextAnchor.LowerRight);
        countText.rectTransform.anchorMin = new Vector2(1f, 0f);
        countText.rectTransform.anchorMax = new Vector2(1f, 0f);
        countText.rectTransform.pivot = new Vector2(1f, 0f);
        countText.rectTransform.anchoredPosition = new Vector2(-60f, 60f);
        countText.rectTransform.sizeDelta = new Vector2(400f, 140f);
    }

    private static Text CreateText(string name, RectTransform parent, int fontSize, TextAnchor anchor)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var text = go.GetComponent<Text>();
        text.font = LoadFont();
        text.fontSize = fontSize;
        text.fontStyle = FontStyle.Bold;
        text.alignment = anchor;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.lineSpacing = 1.3f;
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
}
