/// <summary>
/// ジェスチャ入力の共通設定。
///
/// DeadZone（方向を確定する最小スワイプ距離・px）を全条件で共通にするための設定。
/// もともと TouchScreenInput は 15px、DragGestureInput は 10px と異なっていたが、
/// 条件間の公平性のため、両方ともこの共通値を使うように揃える。
///
/// 使い方：
///   TouchScreenInput.cs と DragGestureInput.cs の
///     private const float DeadZone = 15f;  (または 10f)
///   の行を削除し、コード中の DeadZone を GestureInputConfig.DeadZone に置き換える。
/// </summary>
public static class GestureInputConfig
{
    /// <summary>方向を確定する最小スワイプ距離（px）。全条件共通。</summary>
    public const float DeadZone = 12f;
}
