using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// 入力管理。ExperimentManager が持つ入力条件に応じて、使う入力クラスを決める。
///
///   マウス / タッチパッド … VirtualStickInput
///       クリックした位置をジョイスティックの中心にして、あとはカーソル移動で操作。
///       押し込みを保持しないので負荷が低く、steering 課題と操作のしかたが揃う。
///   直接タッチ / ペン     … TouchScreenInput
///       触れた位置を起点に、そこからの移動方向で操作。
///
/// 現在使っている入力クラスは CurrentInput で取れる。
/// 仮想ジョイスティックの表示（VirtualStickDisplay）がこれを見て描画する。
/// </summary>
public class InputDataManager : MonoBehaviour
{
    public static InputDataManager Instance;

    [HideInInspector]
    public InputData inputData;

    /// <summary>今使っている入力クラス（表示などから参照する用）。</summary>
    public static IInput CurrentInput { get; private set; }

    private List<IInput> inputs;

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }
        else
        {
            Destroy(gameObject);
            return;
        }

        SetupInput();
    }

    private void OnEnable()
    {
        // シーンを移ったあとも、条件に合う入力クラスを使うようにする
        if (Instance == this && CurrentInput == null) { SetupInput(); }
    }

    private void Start()
    {
        // シーンが変わるとペンギンも別のものになるので、覚えていたものを忘れる
        PenguinLocator.Clear();
        CurrentInput?.ResetInput();
    }

    private void SetupInput()
    {
        IInput input = (ExperimentManager.Instance != null && ExperimentManager.Instance.IsInitialized)
            ? ExperimentManager.Instance.CreateInput()
            : new DefaultInput();   // 条件が未設定のときは既定の入力（キーボード等）

        PenguinLocator.Clear();

        CurrentInput = input;
        inputs = new List<IInput> { input };

        Debug.Log($"[InputDataManager] 入力クラス: {input.GetType().Name}");
    }

    private void Update()
    {
        if (inputs == null) { return; }

        foreach (IInput input in inputs)
        {
            input.UpdateInput();

            // 各入力データを InputData に流し込む（他の入力機構と競合しないように、値を加算して流し込む）
            inputData.direction = (inputData.direction + input.Direction).normalized;
            inputData.submit |= input.Submit;
            Instance.inputData.pause |= input.Pause;
        }
    }

    private void LateUpdate()
    {
        // 次のフレームのためにリセットする
        inputData.ResetInput();
    }

    public void TriggerPauseInput()
    {
        inputData.pause = true;
    }

    /// <summary>
    /// 入力の状態を初期に戻す。
    ///
    /// ジョイスティック方式では、置いた中心と倒した量が消える。
    /// コースから落ちて復帰したときに呼ばないと、倒したままの状態が残り、
    /// 参加者が操作していないのにペンギンが動き出してしまう。
    /// 計測区間の外（スタート前・ゴール後）でも呼んで、操作を受け付けないようにする。
    /// </summary>
    public static void ResetCurrentInput()
    {
        if (CurrentInput == null) { return; }
        CurrentInput.ResetInput();
        if (Instance != null) { Instance.inputData.ResetInput(); }
    }
}
