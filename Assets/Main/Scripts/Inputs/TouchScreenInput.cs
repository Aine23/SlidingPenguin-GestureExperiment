using UnityEngine;

/// <summary>
/// 直接タッチ条件・ペン条件で使用する入力クラス。
///
/// 【操作方法】
///   - 画面に触れた位置が「ジョイスティックの中心」になる
///   - そのまま指（ペン）を動かすと、中心からの向きと距離で方向・速度が決まる
///   - 指を離すと方向はゼロに戻り、中心も消える
///   - 触れ直すと、新しい位置が中心になる
///
/// マウス・タッチパッド条件の VirtualStickInput と、仕組みをそろえている。
/// どちらも「基準点を置く → そこからの変位で方向と速度を決める」という形で、
/// 違いは基準点の置き方（触れるか、クリックするか）だけ。
/// steering 課題も同じ考え方なので、課題間で操作のしかたが揃う。
///
/// Unityエディタ上でのデバッグ時はマウス入力をタッチとして代替する。
/// </summary>
public class TouchScreenInput : IInput
{
    public Vector3 Direction { get; set; }
    public bool Submit { get; set; }
    public bool Pause { get; set; }

    /// <summary>ジョイスティックの中心（画面座標）。触れていなければ null。</summary>
    public Vector2? Center { get; private set; }

    /// <summary>現在触れている位置（表示用）。</summary>
    public Vector2 CursorPosition { get; private set; }

    /// <summary>この距離（px）以上動かすと方向が決まる。</summary>
    private const float DeadZone = 12f;

    /// <summary>倒しきったとみなす距離（px）。VirtualStickInput と同じ値にする。</summary>
    public const float MaxRadius = 160f;

    public void UpdateInput()
    {
        if (PauseUtility.IsPause)
        {
            Direction = Vector3.zero;
            Submit = false;
            Pause = Input.GetButtonDown("Cancel");
            return;
        }

        // --- タッチ入力（実機）---
        if (Input.touchCount > 0)
        {
            UpdateFromTouch(Input.GetTouch(0));
        }
#if UNITY_EDITOR
        // --- エディタ上でのデバッグ用：マウスでタッチを代替 ---
        else
        {
            UpdateFromMouseFallback();
        }
#else
        else
        {
            // 指が離れたら入力をゼロに戻す
            Center = null;
            Direction = Vector3.zero;
        }
#endif

        Submit = false;
        Pause = Input.GetButtonDown("Cancel");
    }

    private void UpdateFromTouch(Touch touch)
    {
        switch (touch.phase)
        {
            case TouchPhase.Began:
                Center = touch.position;
                CursorPosition = touch.position;
                Direction = Vector3.zero;
                break;

            case TouchPhase.Moved:
            case TouchPhase.Stationary:
                CursorPosition = touch.position;
                ApplyDirection();
                break;

            case TouchPhase.Ended:
            case TouchPhase.Canceled:
                Center = null;
                Direction = Vector3.zero;
                break;
        }
    }

    /// <summary>
    /// 中心からの距離と向きから、方向と速度の強さを決める。
    ///
    /// ペンギンの速度は Direction の長さに比例するため
    /// （PlayerController: target = direction * maxSpeed）、
    /// 倒した量を長さとして返すと「少し動かせばゆっくり、大きく動かせば最高速」になる。
    /// </summary>
    private void ApplyDirection()
    {
        if (!Center.HasValue)
        {
            Direction = Vector3.zero;
            return;
        }

        Vector2 delta = CursorPosition - Center.Value;
        float distance = delta.magnitude;

        if (distance >= DeadZone)
        {
            float strength = Mathf.Clamp01((distance - DeadZone) / (MaxRadius - DeadZone));
            Vector2 dir = delta.normalized;
            Direction = new Vector3(dir.x, 0f, dir.y) * strength;
        }
        else
        {
            Direction = Vector3.zero;
        }
    }

    /// <summary>
    /// 入力の状態を初期に戻す。触れた位置（中心）と倒した量を消す。
    /// 落下して復帰したときや、計測区間の外で呼ぶ。
    /// </summary>
    public void ResetInput()
    {
        Center = null;
        Direction = Vector3.zero;
    }

    /// <summary>倒した量の割合（0〜1）。表示でつまみの位置を決めるのに使う。</summary>
    public float GetTiltRatio()
    {
        if (!Center.HasValue) { return 0f; }
        float d = (CursorPosition - Center.Value).magnitude;
        if (d < DeadZone) { return 0f; }
        return Mathf.Clamp01((d - DeadZone) / (MaxRadius - DeadZone));
    }

#if UNITY_EDITOR
    private void UpdateFromMouseFallback()
    {
        if (Input.GetMouseButtonDown(0))
        {
            Center = Input.mousePosition;
            CursorPosition = Input.mousePosition;
            Direction = Vector3.zero;
        }
        else if (Input.GetMouseButton(0))
        {
            CursorPosition = Input.mousePosition;
            ApplyDirection();
        }
        else if (Input.GetMouseButtonUp(0))
        {
            Center = null;
            Direction = Vector3.zero;
        }
    }
#endif
}
