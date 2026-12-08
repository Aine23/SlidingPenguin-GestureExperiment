using UnityEngine;

/// <summary>
/// ペンギンを直接指して操作する入力クラス（全4条件で共通に使う）。
///
/// 【操作方法】
///   1. 画面上のペンギンをクリック（タッチ）すると、操作できる状態になる
///   2. その状態では、ペンギンの位置を基準に、カーソル（指）がどちらにあるかで
///      進む向きが決まる。ペンギンから遠いほど速く進む
///   3. 操作を止めたいときは、カーソル（指）をペンギンの中心へ戻す
///
/// 【操作できる状態の解除】
///   マウス・タッチパッド … 落下するまで維持される（カーソルは画面に残るため）
///   直接タッチ・ペン     … 指（ペン）を離すと解除される（離れると位置が取れないため）
///
///   この違いは、タッチでは接触が終わると位置を取得できないという物理的な制約から
///   生じるもので、入力条件ごとの自然な使い方に合わせている。
///   全条件で押し込みを保持させれば操作の continuity は揃うが、タッチパッドでの
///   押し込み保持は負荷が高く、別の交絡（作業負荷の差）を生むため採用しない。
///
/// 【なぜペンギンを基準にするか】
///   画面のどこかに仮想ジョイスティックを置く方式だと、ペンギンそのものではなく
///   別の場所を操作することになり、本研究が見たい directness（画面上の対象に
///   その場で触れること）が薄れてしまう。ペンギンを直接指す方式なら、
///   直接タッチは画面上のペンギンに触れ、マウスはカーソルを介して指す、という
///   違いがそのまま directness の差として現れる。
/// </summary>
public class PenguinPointerInput : IInput
{
    public Vector3 Direction { get; set; }
    public bool Submit { get; set; }
    public bool Pause { get; set; }

    /// <summary>操作できる状態かどうか（表示側がハイライトに使う）。</summary>
    public bool IsEngaged { get; private set; }

    /// <summary>現在のカーソル（指）位置。表示に使う。</summary>
    public Vector2 PointerPosition { get; private set; }

    /// <summary>ポインタが取得できているか（タッチで指が離れていると false）。</summary>
    public bool HasPointer { get; private set; }

    /// <summary>この条件が「触れている間だけ操作できる」側か（タッチ・ペン）。</summary>
    private readonly bool isTouchCondition;

    /// <summary>ペンギンをつかめる範囲（画面上の半径, px）。</summary>
    private const float GrabRadius = 90f;

    /// <summary>この距離（px）より近ければ止まる。</summary>
    private const float DeadZone = 20f;

    /// <summary>この距離（px）で速度が最大になる。</summary>
    public const float MaxRadius = 220f;

    public PenguinPointerInput(bool isTouchCondition)
    {
        this.isTouchCondition = isTouchCondition;
    }

    public void UpdateInput()
    {
        if (PauseUtility.IsPause)
        {
            Direction = Vector3.zero;
            Submit = false;
            Pause = Input.GetButtonDown("Cancel");
            return;
        }

        UpdatePointer();
        UpdateEngagement();
        UpdateDirection();

        Submit = false;
        Pause = Input.GetButtonDown("Cancel");
    }

    /// <summary>カーソル（指）の位置を読む。</summary>
    private void UpdatePointer()
    {
        if (Input.touchCount > 0)
        {
            PointerPosition = Input.GetTouch(0).position;
            HasPointer = true;
            return;
        }

        if (isTouchCondition)
        {
            // タッチ条件：面に触れている間だけ位置が取れる。
            //
            // ペンは環境によってタッチではなくマウスとして届くため、
            // マウスボタンが押されている間も「触れている」とみなす。
            // ただし Input.mousePresent（マウスが接続されているか）で判定すると、
            // 指を離したあとも位置が残ってしまうので使わない。
            if (Input.GetMouseButton(0))
            {
                PointerPosition = Input.mousePosition;
                HasPointer = true;
                return;
            }

            // 離れている間は位置なし
            HasPointer = false;
            return;
        }

        PointerPosition = Input.mousePosition;
        HasPointer = true;
    }

    /// <summary>操作できる状態になるか、解除されるかを判断する。</summary>
    private void UpdateEngagement()
    {
        // タッチ条件：指（ペン）が離れたら解除
        if (isTouchCondition && !HasPointer)
        {
            IsEngaged = false;
            Direction = Vector3.zero;
            return;
        }

        if (!HasPointer) { return; }

        // ペンギンの画面上の位置が取れないときは何もしない
        if (!TryGetPenguinScreenPosition(out Vector2 penguinPos)) { return; }

        // ペンギンをクリック（タッチ）したら操作できる状態にする
        bool pressed = (Input.touchCount > 0 && Input.GetTouch(0).phase == TouchPhase.Began)
                       || Input.GetMouseButtonDown(0);

        if (pressed && Vector2.Distance(PointerPosition, penguinPos) <= GrabRadius)
        {
            IsEngaged = true;
        }
    }

    /// <summary>ペンギンの位置を基準に、進む向きと速さを決める。</summary>
    private void UpdateDirection()
    {
        if (!IsEngaged || !HasPointer)
        {
            Direction = Vector3.zero;
            return;
        }

        if (!TryGetPenguinScreenPosition(out Vector2 penguinPos))
        {
            Direction = Vector3.zero;
            return;
        }

        Vector2 delta = PointerPosition - penguinPos;
        float distance = delta.magnitude;

        if (distance < DeadZone)
        {
            // カーソルをペンギンの中心へ戻すと止まる
            Direction = Vector3.zero;
            return;
        }

        // 遠いほど速く進む（ペンギンの速度は Direction の長さに比例するため）
        float strength = Mathf.Clamp01((distance - DeadZone) / (MaxRadius - DeadZone));
        Vector2 dir = delta.normalized;
        Direction = new Vector3(dir.x, 0f, dir.y) * strength;
    }

    /// <summary>ペンギンの画面上の位置（px）を求める。</summary>
    public static bool TryGetPenguinScreenPosition(out Vector2 position)
    {
        position = Vector2.zero;

        PlayerController player = PenguinLocator.Current;
        if (player == null || Camera.main == null) { return false; }

        Vector3 screen = Camera.main.WorldToScreenPoint(player.transform.position);
        if (screen.z < 0f) { return false; }   // カメラの後ろにいる

        position = new Vector2(screen.x, screen.y);
        return true;
    }

    /// <summary>倒した量の割合（0〜1）。表示に使う。</summary>
    public float GetStrength()
    {
        if (!IsEngaged || !HasPointer) { return 0f; }
        if (!TryGetPenguinScreenPosition(out Vector2 penguinPos)) { return 0f; }

        float d = (PointerPosition - penguinPos).magnitude;
        if (d < DeadZone) { return 0f; }
        return Mathf.Clamp01((d - DeadZone) / (MaxRadius - DeadZone));
    }

    /// <summary>
    /// 入力の状態を初期に戻す。操作できる状態も解除する。
    /// 落下して復帰したときや、計測区間の外で呼ぶ。
    /// </summary>
    public void ResetInput()
    {
        IsEngaged = false;
        Direction = Vector3.zero;
    }
}

/// <summary>
/// ペンギン（PlayerController）を探して覚えておくための小さな入れ物。
/// 毎フレーム FindObjectOfType を呼ぶと重いので、一度見つけたら使い回す。
/// </summary>
public static class PenguinLocator
{
    private static PlayerController cached;

    public static PlayerController Current
    {
        get
        {
            if (cached == null)
            {
                cached = Object.FindObjectOfType<PlayerController>();
            }
            return cached;
        }
    }

    /// <summary>シーンを移ったときなどに、覚えていたものを忘れる。</summary>
    public static void Clear()
    {
        cached = null;
    }
}
