using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// ペンギンを直接指して操作する方式の、画面表示を担当するスクリプト。
///
/// 操作できる状態のとき、ペンギンからカーソル（指）へ向かう線と、
/// カーソル位置の印を出して、どちらへどれだけ進もうとしているかを示す。
/// 線があること自体が「操作できる状態である」ことを表す。
///
/// ペンギンを輪で囲む案もあったが、ペンギン自体が操作の基準点になったため、
/// 上に重ねるとペンギンが見えにくくなる。線と印だけで、
/// 操作中かどうか・向き・速さの3つが伝わる。
/// 入力そのものには関与せず、見た目だけを受け持つ。
///
/// 【Unityエディタでの設定手順】
///   1. InGame シーンを開く
///   2. Hierarchy で右クリック → Create Empty（名前は PenguinPointerDisplay など）
///   3. その GameObject にこのスクリプトをアタッチする
///   以上。Inspector での参照設定は不要。
/// </summary>
public class PenguinPointerDisplay : MonoBehaviour
{
    [Header("見た目")]
    [SerializeField] private float pointerDiameter = 40f;      // カーソル位置の印の直径(px)
    [SerializeField] private float lineThickness = 8f;         // 線の太さ(px)

    private static readonly Color PointerColor = new Color(0.30f, 0.65f, 0.95f, 0.65f);
    private static readonly Color LineColor = new Color(0.30f, 0.65f, 0.95f, 0.40f);

    private Image pointer;      // カーソル位置の印
    private Image line;         // ペンギンとカーソルを結ぶ線
    private PlayerController player;
    private bool wasPlayable;

    private void Start()
    {
        BuildUI();
    }

    private void Update()
    {
        bool playable = IsPlayable();

        // 操作できる区間から外れた（または戻った）瞬間に、入力の状態を消す
        if (wasPlayable != playable)
        {
            InputDataManager.ResetCurrentInput();
        }
        wasPlayable = playable;

        if (!playable || PauseUtility.IsPause)
        {
            SetVisible(false);
            return;
        }

        var input = InputDataManager.CurrentInput as PenguinPointerInput;
        if (input == null || !input.IsEngaged || !input.HasPointer)
        {
            SetVisible(false);
            return;
        }

        if (!PenguinPointerInput.TryGetPenguinScreenPosition(out Vector2 penguinPos))
        {
            SetVisible(false);
            return;
        }

        SetVisible(true);

        // カーソル位置の印
        Vector2 pointerPos = input.PointerPosition;
        pointer.rectTransform.anchoredPosition = pointerPos;

        // ペンギンとカーソルを結ぶ線（どちらへ進もうとしているかを示す）
        Vector2 delta = pointerPos - penguinPos;
        if (delta.sqrMagnitude < 1f)
        {
            line.gameObject.SetActive(false);
        }
        else
        {
            line.gameObject.SetActive(true);
            RectTransform rt = line.rectTransform;
            rt.sizeDelta = new Vector2(delta.magnitude, lineThickness);
            rt.anchoredPosition = penguinPos + delta * 0.5f;
            rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
        }
    }

    /// <summary>
    /// 今が「操作できる区間」かどうか。
    /// PlayerController はプレイ中だけ有効になるので、スタート前とゴール後は除かれる。
    /// 落下中は有効なままなので、IsFalled も見る。
    /// </summary>
    private bool IsPlayable()
    {
        if (player == null)
        {
            player = PenguinLocator.Current;
            if (player == null) { return false; }
        }
        if (!player.enabled || !player.gameObject.activeInHierarchy) { return false; }
        return !player.IsFalled;
    }

    private void SetVisible(bool visible)
    {
        if (pointer == null) { return; }
        pointer.gameObject.SetActive(visible);
        if (!visible) { line.gameObject.SetActive(false); }
    }

    // ================================================================
    //  表示の組み立て
    // ================================================================

    private void BuildUI()
    {
        var canvasObj = new GameObject("PenguinPointerCanvas",
            typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasObj.transform.SetParent(transform, false);
        var canvas = canvasObj.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;
        canvasObj.GetComponent<CanvasScaler>().uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        RectTransform root = canvasObj.GetComponent<RectTransform>();

        line = CreateImage("Line", root, LineColor, new Vector2(10f, lineThickness));
        line.sprite = null;

        pointer = CreateImage("Pointer", root, PointerColor,
            new Vector2(pointerDiameter, pointerDiameter));
        pointer.sprite = CreateCircleSprite();

        SetVisible(false);
    }

    private static Image CreateImage(string name, RectTransform parent, Color color, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.color = color;
        img.raycastTarget = false;

        RectTransform rt = img.rectTransform;
        rt.anchorMin = Vector2.zero;   // 左下を基準にして画面座標と合わせる
        rt.anchorMax = Vector2.zero;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = size;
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

}
