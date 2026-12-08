using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 仮想ジョイスティックを画面に表示するスクリプト。
///
/// VirtualStickInput が持っている「中心の位置」と「カーソルの位置」を読んで、
/// 中心の輪と、傾けている向きを示すつまみを描く。
/// 入力そのものには関与せず、見た目だけを担当する。
///
/// 【Unityエディタでの設定手順】
///   1. InGame シーンを開く
///   2. Hierarchy で右クリック → Create Empty（名前は VirtualStickDisplay など）
///   3. その GameObject にこのスクリプトをアタッチする
///   以上。Inspector での参照設定は不要（表示はコードで組み立てる）。
///
/// 4条件すべてで表示される。マウス・タッチパッドはクリックした位置、
/// 直接タッチ・ペンは触れた位置が中心になる。
/// どの条件でも「どこを基準に、どれだけ倒しているか」が見えるようにして、
/// 条件間で見え方の差が出ないようにしている。
/// </summary>
public class VirtualStickDisplay : MonoBehaviour
{
    [Header("見た目")]
    [SerializeField] private float baseDiameter = 320f;    // 中心の輪の直径(px)
    [SerializeField] private float knobDiameter = 120f;    // つまみの直径(px)

    // ゲーム画面を隠しすぎないよう、全体に半透明にしている
    private static readonly Color BaseColor = new Color(0.35f, 0.35f, 0.40f, 0.18f);
    private static readonly Color BaseEdgeColor = new Color(0.20f, 0.20f, 0.25f, 0.35f);
    private static readonly Color KnobColor = new Color(0.30f, 0.65f, 0.95f, 0.45f);

    private Image baseImage;
    private Image baseEdge;
    private Image knobImage;
    private PlayerController player;
    private bool wasPlayable;

    private void Start()
    {
        BuildUI();
    }

    private void Update()
    {
        // 操作できる区間かどうかを見る。
        //   PlayerController はプレイ中だけ有効になるので、
        //   スタート前・ゴール後・落下して復帰するまでは無効になっている。
        bool playable = IsPlayable();

        // 操作できない区間に入った瞬間、入力の状態を消す。
        // こうしないと、落下復帰のときに倒したままの状態が残り、
        // 参加者が操作していないのにペンギンが動き出してしまう。
        if (wasPlayable != playable)
        {
            // 操作できなくなった瞬間だけでなく、再び操作できるようになった瞬間にも消す。
            // 落下して復帰するまでの間に押されていた分が持ち越されないようにするため。
            InputDataManager.ResetCurrentInput();
        }
        wasPlayable = playable;

        if (!playable)
        {
            SetVisible(false);
            return;
        }

        // 入力クラスから、中心・現在位置・倒した量を取り出す。
        // マウス/タッチパッド（VirtualStickInput）でも
        // 直接タッチ/ペン（TouchScreenInput）でも同じように表示する。
        if (!TryGetStickState(out Vector2 center, out Vector2 cursor, out float ratio))
        {
            SetVisible(false);
            return;
        }

        if (PauseUtility.IsPause)
        {
            SetVisible(false);
            return;
        }

        SetVisible(true);

        baseImage.rectTransform.anchoredPosition = center;
        baseEdge.rectTransform.anchoredPosition = center;

        // つまみは、中心からカーソルの向きに、倒した量だけ離れた位置に置く
        Vector2 delta = cursor - center;
        Vector2 knobPos = (delta.sqrMagnitude < 0.01f)
            ? center
            : center + delta.normalized * (VirtualStickInput.MaxRadius * ratio);
        knobImage.rectTransform.anchoredPosition = knobPos;
    }

    /// <summary>
    /// 今が「操作できる区間」かどうか。
    ///
    /// PlayerController が有効なのはプレイ中だけなので、
    /// スタート前とゴール後はこれで判定できる。
    /// ただし落下中は PlayerController が有効なままなので、
    /// IsFalled も見て落下中を除いている。
    /// </summary>
    private bool IsPlayable()
    {
        if (player == null)
        {
            player = FindObjectOfType<PlayerController>();
            if (player == null) { return false; }
        }
        if (!player.enabled || !player.gameObject.activeInHierarchy) { return false; }
        return !player.IsFalled;
    }

    /// <summary>
    /// 今使っている入力クラスから、表示に必要な情報を取り出す。
    /// 中心が置かれていない（クリック前／指が離れている）ときは false を返す。
    /// </summary>
    private bool TryGetStickState(out Vector2 center, out Vector2 cursor, out float ratio)
    {
        center = Vector2.zero;
        cursor = Vector2.zero;
        ratio = 0f;

        IInput current = InputDataManager.CurrentInput;

        if (current is VirtualStickInput vs)
        {
            if (!vs.Center.HasValue) { return false; }
            center = vs.Center.Value;
            cursor = vs.CursorPosition;
            ratio = vs.GetTiltRatio();
            return true;
        }

        if (current is TouchScreenInput ts)
        {
            if (!ts.Center.HasValue) { return false; }
            center = ts.Center.Value;
            cursor = ts.CursorPosition;
            ratio = ts.GetTiltRatio();
            return true;
        }

        return false;   // その他の入力では表示しない
    }

    private void SetVisible(bool visible)
    {
        if (baseImage == null) { return; }
        baseImage.gameObject.SetActive(visible);
        baseEdge.gameObject.SetActive(visible);
        knobImage.gameObject.SetActive(visible);
    }

    // ================================================================
    //  表示の組み立て
    // ================================================================

    private void BuildUI()
    {
        var canvasObj = new GameObject("VirtualStickCanvas",
            typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasObj.transform.SetParent(transform, false);
        var canvas = canvasObj.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;   // ゲーム画面より手前、ポーズUIより奥
        canvasObj.GetComponent<CanvasScaler>().uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        RectTransform root = canvasObj.GetComponent<RectTransform>();

        baseImage = CreateCircle("StickBase", root, BaseColor, baseDiameter);
        baseEdge = CreateCircle("StickEdge", root, BaseEdgeColor, baseDiameter);
        baseEdge.sprite = CreateRingSprite();
        knobImage = CreateCircle("StickKnob", root, KnobColor, knobDiameter);

        SetVisible(false);
    }

    private static Image CreateCircle(string name, RectTransform parent, Color color, float diameter)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.color = color;
        img.sprite = CreateCircleSprite();
        img.raycastTarget = false;

        RectTransform rt = img.rectTransform;
        rt.anchorMin = Vector2.zero;      // 左下を基準にする（画面座標と一致させるため）
        rt.anchorMax = Vector2.zero;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(diameter, diameter);
        return img;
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
                float d = Mathf.Sqrt((x - r + 0.5f) * (x - r + 0.5f) + (y - r + 0.5f) * (y - r + 0.5f));
                pixels[y * size + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(r - d));
            }
        }
        tex.SetPixels(pixels);
        tex.Apply();
        circleSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f));
        return circleSprite;
    }

    /// <summary>中心の輪を描くための、ドーナツ形のスプライト。</summary>
    private static Sprite ringSprite;
    private static Sprite CreateRingSprite()
    {
        if (ringSprite != null) { return ringSprite; }

        const int size = 128;
        const float thickness = 5f;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;

        float r = size / 2f;
        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float d = Mathf.Sqrt((x - r + 0.5f) * (x - r + 0.5f) + (y - r + 0.5f) * (y - r + 0.5f));
                float outer = Mathf.Clamp01(r - d);
                float inner = Mathf.Clamp01(d - (r - thickness));
                pixels[y * size + x] = new Color(1f, 1f, 1f, Mathf.Min(outer, inner));
            }
        }
        tex.SetPixels(pixels);
        tex.Apply();
        ringSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f));
        return ringSprite;
    }
}
