using UnityEngine;

/// <summary>
/// 入力クラスが守る約束。
/// これを実装していれば、ゲーム本体は中身を知らずに同じように扱える。
/// </summary>
public interface IInput
{
    public Vector3 Direction { get; set; }
    public bool Submit { get; set; }
    public bool Pause { get; set; }
    public void UpdateInput();

    /// <summary>
    /// 入力の状態を初期に戻す。
    ///
    /// ジョイスティック方式では、置いた中心と倒した量を消す。
    /// これをしないと、コースから落ちて復帰したときに倒したままの状態が残り、
    /// 参加者が操作していないのにペンギンが動き出してしまう。
    /// 計測区間の外（スタート前・ゴール後）でも呼んで、操作を受け付けないようにする。
    /// </summary>
    public void ResetInput();
}
