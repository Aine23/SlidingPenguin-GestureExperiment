using UnityEngine;

/// <summary>
/// 仮想ジョイスティック方式の入力クラス（マウス・タッチパッド条件で使用）。
///
/// 【操作方法】
///   1. 画面のどこかでクリック（タッチパッドなら押し込み）すると、
///      その位置が「ジョイスティックの中心」になる
///   2. あとはクリックを保持せず、カーソルを動かすだけで方向入力になる
///      （中心からカーソルへ向かう向きが、ペンギンの進む方向）
///   3. 中心を置き直したいときは、別の場所で再度クリックする
///
/// 【押し込みを保持しない理由】
///   タッチパッドで押し込みを保持し続けるのは負荷が高い。
///   また、押し込みという操作が入ると「接触性」とは別の要素が混ざり、
///   本研究が見たい directness と接触性の比較がぼやける。
///   steering 課題も「スタート地点でクリック → あとはカーソル移動」なので、
///   課題間で操作のしかたが揃う。
///
/// マウスとタッチパッドはUnity上で同じMouseButton(0)として扱われるため、
/// 実験者が物理的にデバイスを切り替えることで条件を分ける。
/// </summary>
public class VirtualStickInput : IInput
{
    public Vector3 Direction { get; set; }
    public bool Submit { get; set; }
    public bool Pause { get; set; }

    /// <summary>ジョイスティックの中心（画面座標）。未設定なら null。</summary>
    public Vector2? Center { get; private set; }

    /// <summary>現在のカーソル位置（表示用）。</summary>
    public Vector2 CursorPosition { get; private set; }

    /// <summary>中心からこの距離（px）以上離れたら方向を確定する。</summary>
    private const float DeadZone = 12f;

    /// <summary>
    /// 倒しきったとみなす距離（px）。この距離まで離すと速度が最大になる。
    ///
    /// ペンギンの速度は Direction の長さに比例する
    /// （PlayerController: target = direction * maxSpeed）。
    /// そのため、中心からの距離に応じて Direction の長さを 0〜1 で変えると、
    /// 「少し倒せばゆっくり、大きく倒せば最高速」という操作になる。
    /// 160px は約15mm（2880x1920 の Surface で）で、
    /// 指先やカーソルを無理なく動かせる範囲に収めている。
    ///
    /// 【実験上の注意】
    /// これは画面上のピクセル数で決めているため、カーソルを動かす入力
    /// （マウス・タッチパッド）では、手を実際に動かす量が
    /// OS のポインタ速度の設定で変わる。全参加者で同じ設定にすること。
    /// 直接タッチ・ペンでは、画面上の距離がそのまま手の動く距離になる。
    /// </summary>
    public const float MaxRadius = 160f;

    public void UpdateInput()
    {
        // ポーズ中は入力をゼロに
        if (PauseUtility.IsPause)
        {
            Direction = Vector3.zero;
            Submit = false;
            Pause = Input.GetButtonDown("Cancel");
            return;
        }

        CursorPosition = Input.mousePosition;

        // クリックした位置を、ジョイスティックの中心にする（置き直しも同じ操作）
        if (Input.GetMouseButtonDown(0))
        {
            Center = Input.mousePosition;
        }

        // 中心が決まっていれば、そこからカーソルへ向かう向きが入力になる
        if (Center.HasValue)
        {
            Vector2 delta = CursorPosition - Center.Value;
            float distance = delta.magnitude;

            if (distance >= DeadZone)
            {
                // 倒した量（0〜1）を速度の強さにする。
                // デッドゾーンを超えた直後は 0 に近く、MaxRadius まで離すと 1 になる。
                float strength = Mathf.Clamp01((distance - DeadZone) / (MaxRadius - DeadZone));
                Vector2 dir = delta.normalized;
                Direction = new Vector3(dir.x, 0f, dir.y) * strength;
            }
            else
            {
                Direction = Vector3.zero;
            }
        }
        else
        {
            Direction = Vector3.zero;
        }

        Submit = false;
        Pause = Input.GetButtonDown("Cancel");
    }

    /// <summary>
    /// 倒した量の割合（0〜1）。表示でつまみの位置を決めるのに使う。
    /// Direction の長さ（＝速度の強さ）と同じ値になる。
    /// </summary>
    public float GetTiltRatio()
    {
        if (!Center.HasValue) { return 0f; }
        float d = (CursorPosition - Center.Value).magnitude;
        if (d < DeadZone) { return 0f; }
        return Mathf.Clamp01((d - DeadZone) / (MaxRadius - DeadZone));
    }

    /// <summary>
    /// 入力の状態を初期に戻す。置いた中心と倒した量を消す。
    /// 落下して復帰したときや、計測区間の外で呼ぶ。
    /// </summary>
    public void ResetInput()
    {
        Center = null;
        Direction = Vector3.zero;
    }
}
