using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 予備実験モードのときだけ、リザルト画面を実験用に整えるスクリプト。
///
/// 【出し分け】
///   練習のとき（1回のみ）
///     「条件選択に戻る」 … タイトルの予備実験画面へ（これだけ表示）
///     ※ 何度もやり直せるとコースを覚えてしまい、本番に学習効果が持ち込まれるため、
///        やり直しボタンは出さない。
///   本番で、まだ最後の回ではないとき（例：2回中の1回目）
///     「次のプレイへ」   … 同じ条件のまま次の回を始める（これだけ表示）
///   本番で、最後の回のとき（例：2回中の2回目）
///     「条件選択に戻る」 … タイトルの予備実験画面へ（これだけ表示）
///
/// もとからある「次のステージ」(NextStage) は、全条件で同じステージを使うため常に隠す。
/// 本実験モードのときは何もしないので、これまで通りの画面のまま。
///
/// 【Unityエディタでの設定手順】
///   1. Result シーンを開く
///   2. Hierarchy で右クリック → Create Empty（名前は PilotResultUI など）
///   3. その GameObject にこのスクリプトをアタッチする
///   以上。Inspector での参照設定は不要。
///
/// ※ データの保存は ExperimentDataLogger が終了時に自動で行うため、
///    どのボタンで画面を離れても記録は残る。
/// </summary>
public class PilotResultUI : MonoBehaviour
{
    [Header("シーン名")]
    [SerializeField] private string gameSceneName = "InGame";
    [SerializeField] private string titleSceneName = "Title";

    [Header("もとからあるボタンの名前")]
    [SerializeField] private string retryButtonName = "Retry";
    [SerializeField] private string nextStageButtonName = "NextStage";
    [SerializeField] private string homeButtonName = "Home";

    [Header("ボタンの見た目")]
    [SerializeField] private Vector2 buttonSize = new Vector2(440f, 110f);
    [SerializeField] private int buttonFontSize = 38;
    [SerializeField] private int cornerRadius = 24;

    private void Start()
    {
        var em = ExperimentManager.Instance;
        if (em == null || !em.IsInitialized || em.Mode != ExperimentMode.Pilot)
        {
            return;   // 本実験モードでは何もしない
        }

        // 全条件で同じステージを使うので「次のステージ」は常に隠す
        Hide(nextStageButtonName);

        if (em.IsPractice)
        {
            // 練習：1回のみ。何度もやり直すとコースを覚えてしまい、
            // 本番に学習効果が持ち込まれるため、やり直しボタンは出さない。
            Hide(retryButtonName);
            Relabel(homeButtonName, "条件選択に戻る", () => SceneManager.LoadScene(titleSceneName));
        }
        else if (!em.IsLastTrial)
        {
            // 本番の途中（1回目など）：次のプレイへ進むボタンだけを出す
            Hide(homeButtonName);
            Relabel(retryButtonName, $"次のプレイへ（{em.PlayNumber + 1}/{em.TrialsPerCondition}）", () =>
            {
                em.AdvanceToNextTrial();
                SceneManager.LoadScene(gameSceneName);
            });
        }
        else
        {
            // 本番の最後の回：条件選択に戻るボタンだけを出す
            Hide(retryButtonName);
            Relabel(homeButtonName, "条件選択に戻る", () => SceneManager.LoadScene(titleSceneName));
        }
    }

    /// <summary>指定した名前のボタンを隠す。</summary>
    private void Hide(string name)
    {
        GameObject obj = GameObject.Find(name);
        if (obj != null) { obj.SetActive(false); }
        else { Debug.LogWarning($"[PilotResultUI] ボタン '{name}' が見つかりませんでした。"); }
    }

    /// <summary>
    /// もとからあるボタンを、文字だけのシンプルなボタンに作り替える。
    /// アイコンなどの子オブジェクトを消し、文字ラベルを付け、押したときの動作を差し替える。
    /// </summary>
    private void Relabel(string name, string label, UnityEngine.Events.UnityAction onClick)
    {
        GameObject obj = GameObject.Find(name);
        if (obj == null)
        {
            Debug.LogWarning($"[PilotResultUI] ボタン '{name}' が見つかりませんでした。");
            return;
        }

        // 子オブジェクト（アイコンなど）を消す
        foreach (Transform child in obj.transform)
        {
            Destroy(child.gameObject);
        }

        // 背景を無地の角丸にする
        var image = obj.GetComponent<Image>();
        if (image == null) { image = obj.AddComponent<Image>(); }
        image.enabled = true;
        image.color = new Color(0.95f, 0.95f, 0.96f, 1f);
        image.sprite = CreateRoundedSprite(cornerRadius);
        image.type = Image.Type.Sliced;
        image.pixelsPerUnitMultiplier = 1f;
        image.raycastTarget = true;   // これがクリックを受け取る

        // 文字が入るよう大きさを広げる
        var rt = obj.GetComponent<RectTransform>();
        if (rt != null) { rt.sizeDelta = buttonSize; }

        // 押したときの動作を、もとのハンドラから差し替える。
        // 止めるのは「名前が Handler で終わる自作スクリプト」だけ。
        // Image など Unity の表示用コンポーネントまで止めると、
        // 背景が消えてクリックも効かなくなるので対象から外す。
        var components = obj.GetComponents<MonoBehaviour>();
        foreach (var c in components)
        {
            if (c == null || c == this) { continue; }
            if (c is Graphic || c is Selectable) { continue; }   // Image・Text・Button など
            if (c.GetType().Name.EndsWith("Handler")) { c.enabled = false; }
        }
        var button = obj.GetComponent<Button>();
        if (button == null) { button = obj.AddComponent<Button>(); }
        button.enabled = true;
        button.interactable = true;
        button.targetGraphic = image;   // 背景画像でクリックを受け取る
        button.onClick.RemoveAllListeners();
        button.onClick.AddListener(onClick);

        // 文字ラベルを作る
        var labelObj = new GameObject("Label", typeof(RectTransform));
        labelObj.transform.SetParent(obj.transform, false);
        var lrt = labelObj.GetComponent<RectTransform>();
        lrt.anchorMin = Vector2.zero;
        lrt.anchorMax = Vector2.one;
        lrt.offsetMin = Vector2.zero;
        lrt.offsetMax = Vector2.zero;

        var text = labelObj.AddComponent<Text>();
        text.font = LoadFont();
        text.fontSize = buttonFontSize;
        text.fontStyle = FontStyle.Bold;
        text.color = new Color(0.12f, 0.12f, 0.14f, 1f);
        text.alignment = TextAnchor.MiddleCenter;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.raycastTarget = false;
        text.text = label;
    }

    /// <summary>
    /// 角丸の四角形スプライトを作って返す（PilotModeUI と同じ作り方）。
    /// 9-slice なのでボタンの大きさが変わっても角の丸みは保たれる。
    /// </summary>
    private static Sprite CreateRoundedSprite(int radius)
    {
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
                float alpha = Mathf.Clamp01(radius - dist + 0.5f);
                pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
            }
        }
        tex.SetPixels(pixels);
        tex.Apply();

        return Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
            SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
    }

    private static Font LoadFont()
    {
        try
        {
            Font f = Font.CreateDynamicFontFromOSFont(
                new[] { "Yu Gothic UI", "Meiryo UI", "Meiryo", "MS Gothic" }, 40);
            if (f != null) { return f; }
        }
        catch (System.Exception) { }
        return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
    }
}
