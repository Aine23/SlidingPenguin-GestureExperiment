using UnityEngine;

/// <summary>
/// 押し込みを保持しながらドラッグする方式の入力クラス。
///
/// 【操作方法】
///   - 左クリック（またはタッチパッド押し込み）を保持しながらドラッグ → 方向入力
///   - ドラッグ距離が DeadZone を超えた時点で方向が確定する
///   - クリックを離すと方向はゼロに戻る
///
/// 【現在は使っていない】
/// マウス・タッチパッド条件は VirtualStickInput（クリックで中心を置き、
/// あとはカーソル移動で操作する方式）に置き換えた。
/// 押し込みを保持し続けるのはタッチパッドで負荷が高く、また「押し込み」という
/// 操作が入ると、本研究が見たい directness と接触性の比較に別の要素が混ざるため。
///
/// ただし「押し込みの有無」自体を条件として比較する研究（6条件案）では
/// 使う可能性があるので、クラスは残している。
/// </summary>
public class DragGestureInput : IInput
{
    public Vector3 Direction { get; set; }
    public bool Submit { get; set; }
    public bool Pause { get; set; }

    // ドラッグ開始位置
    private Vector2 dragStartPos;
    private bool isDragging = false;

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

        // --- 方向入力 ---
        if (Input.GetMouseButtonDown(0))
        {
            // クリック開始：ドラッグ起点を記録
            dragStartPos = Input.mousePosition;
            isDragging = true;
        }

        if (isDragging && Input.GetMouseButton(0))
        {
            Vector2 currentPos = Input.mousePosition;
            Vector2 delta = currentPos - dragStartPos;

            if (delta.magnitude >= GestureInputConfig.DeadZone)
            {
                // ドラッグ方向を正規化してXZ平面の方向に変換
                Vector2 normalized = delta.normalized;
                Direction = new Vector3(normalized.x, 0f, normalized.y);
            }
            else
            {
                // DeadZone未満はニュートラル
                Direction = Vector3.zero;
            }
        }

        if (Input.GetMouseButtonUp(0))
        {
            // クリック解放：方向をリセット
            isDragging = false;
            Direction = Vector3.zero;
        }

        // --- スピードアップ（Submit）---
        Submit = false;

        // --- ポーズ ---
        Pause = Input.GetButtonDown("Cancel");
    }

    /// <summary>
    /// 入力の状態を初期に戻す。ドラッグ中の状態を解除する。
    /// 落下して復帰したときや、計測区間の外で呼ぶ。
    /// </summary>
    public void ResetInput()
    {
        isDragging = false;
        Direction = Vector3.zero;
    }
}
