using UnityEngine;

/// <summary>
/// Fitts 課題の設定。
///
/// Python版（fitts_task.py）と同じ仕様：
///   ISO 9241-411 の多方向タッピング、12標的の円環
///   振幅A・標的幅W は mm で定義し、画面の物理サイズから px に換算する
///   条件は Chen & Tung (2023) の ID レンジ（約2.2〜4.7 bits）を踏襲
/// </summary>
public static class FittsConfig
{
    /// <summary>Surface Pro 9 の表示領域の物理幅(mm)。実測で微調整可。</summary>
    public const float PhysicalWidthMm = 274.7f;

    /// <summary>
    /// Surface Pro 9 の表示領域の物理高さ(mm)。画面が想定どおりの縦横比か確かめるのに使う。
    /// 2880x1920（3:2）が前提。Unity の Game View が 16:9 などになっていると
    /// 縦が足りず、円環が上下にはみ出す。
    /// </summary>
    public const float PhysicalHeightMm = 183.2f;

    /// <summary>
    /// 円環上の標的数。必ず奇数にすること。
    ///
    /// 偶数だと、ジグザグ順序で「真向かい（直径）を通る移動」と「そうでない移動」が
    /// 混在し、全試行で移動距離が一定にならない。その状態で throughput を計算すると
    /// 値が誤りになる（Ayres & Mehta 2025 ほかが指摘）。
    /// 15標的なら、最初の1タップを基準点として除いても実質14試行となり、
    /// 先行研究で標準的な15〜20試行に近づく。
    /// </summary>
    public const int TargetCount = 15;

    /// <summary>各入力条件あたりのブロック数。</summary>
    public const int Blocks = 2;

    /// <summary>軌跡のサンプリング周波数(Hz)。ゲーム側（約60Hz）と揃える。</summary>
    public const float SampleHz = 60f;

    /// <summary>Fitts の条件（振幅A・標的幅W、mm）。</summary>
    /// <summary>
    /// Fitts の条件（振幅A・標的幅W、mm）。
    /// 15標的だと A=64mm・W=16mm では標的が重なるため、A の小さい方を 96mm にしている。
    /// A の大きい方は、画面高さ183mm に対し A+W=166mm となり上下に約8mm の余裕が残る 150mm。
    /// （160mm だと余裕が 3.6mm しかなく、標的の縁が画面端にかかりやすい）
    /// </summary>
    public static readonly FittsCondition[] Conditions =
    {
        new FittsCondition("F1", 96f, 16f),    // ID = 2.81
        new FittsCondition("F2", 96f, 8f),     // ID = 3.70
        new FittsCondition("F3", 150f, 16f),   // ID = 3.38
        new FittsCondition("F4", 150f, 8f),    // ID = 4.30
    };
}

/// <summary>Fitts の1条件（振幅と標的幅）。</summary>
[System.Serializable]
public struct FittsCondition
{
    public string id;
    public float amplitudeMm;
    public float widthMm;

    public FittsCondition(string id, float amplitudeMm, float widthMm)
    {
        this.id = id;
        this.amplitudeMm = amplitudeMm;
        this.widthMm = widthMm;
    }

    /// <summary>Shannon 形式の難易度指標 ID = log2(A/W + 1)。</summary>
    public float IndexOfDifficulty
    {
        get { return Mathf.Log(amplitudeMm / widthMm + 1f, 2f); }
    }
}
