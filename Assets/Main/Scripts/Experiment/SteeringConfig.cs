using UnityEngine;

/// <summary>
/// 経路の形。
///   Straight … 直線
///   Arc      … 円弧（半円など、なめらかに曲がる）
///   Zigzag   … 折れ線（角でカクッと曲がる）
/// </summary>
public enum PathShape
{
    Straight,
    Arc,
    Zigzag,
}

/// <summary>
/// steering 課題の設定。
///
/// Accot &amp; Zhai (1997) のトンネル通過課題。原法どおり、はみ出しても止めず、
/// 壁に触れた回数を数えながら最後まで通す。
///
/// 直線に加えて、円弧（半円）と折れ線（ジグザグ）を用意している。
///   円弧   … 曲率が steering の難易度に影響することは確立しており、
///            Accot &amp; Zhai 以降も円弧経路が扱われている。
///   折れ線 … Pastel (2006) がコーナーを含む経路を扱い、コーナーの角度が
///            移動時間に有意に影響すること、コーナー手前で減速・停止してから
///            再加速する挙動を示した。Yamanaka ら (CHI 2017) は直線区間を
///            つないだ経路を扱っている。
///
/// Sliding Penguin はカーブのあるコースを滑るゲームなので、直線だけでは
/// ゲームの運動特性を代表しきれない。なめらかな曲がり（円弧）と
/// 急な曲がり（折れ線）の両方を入れることで、対応がより正確になる。
///
/// 【幅について】
/// 通路の幅が広いとユーザーは角を斜めに突っ切る「コーナーカット」をしてしまい、
/// 曲がる難しさが測れなくなる（Pastel 2006）。そのため折れ線条件では
/// 幅を狭めに設定している。
/// </summary>
public static class SteeringConfig
{
    /// <summary>Surface Pro 9 の表示領域の物理幅(mm)。FittsConfig と揃える。</summary>
    public const float PhysicalWidthMm = 274.7f;

    /// <summary>表示領域の物理高さ(mm)。画面の縦横比の確認に使う。</summary>
    public const float PhysicalHeightMm = 183.2f;

    /// <summary>各入力条件あたりのブロック数。</summary>
    public const int Blocks = 2;

    /// <summary>軌跡のサンプリング周波数(Hz)。</summary>
    public const float SampleHz = 60f;

    /// <summary>スタート・ゴール地点の判定半径(mm)。</summary>
    public const float StartZoneRadiusMm = 10f;

    /// <summary>
    /// steering の条件。経路長 A は、直線・弧長・折れ線の全長で揃えている。
    /// ID = A / W。
    /// </summary>
    public static readonly SteeringCondition[] Conditions =
    {
        // 直線（基準）
        new SteeringCondition("S1", PathShape.Straight, 160f, 16f, 0f),   // ID=10
        new SteeringCondition("S2", PathShape.Straight, 160f, 8f,  0f),   // ID=20

        // 半円（なめらかに曲がる）
        new SteeringCondition("C1", PathShape.Arc, 160f, 16f, 180f),      // ID=10
        new SteeringCondition("C2", PathShape.Arc, 160f, 8f,  180f),      // ID=20

        // 折れ線（急に曲がる）。コーナーカットを防ぐため幅は狭い方のみ
        new SteeringCondition("Z1", PathShape.Zigzag, 160f, 8f, 90f),     // ID=20
    };
}

/// <summary>steering の1条件。</summary>
[System.Serializable]
public struct SteeringCondition
{
    public string id;
    public PathShape shape;
    /// <summary>経路の全長(mm)。円弧なら弧長、折れ線なら区間長の合計。</summary>
    public float lengthMm;
    /// <summary>経路幅(mm)。</summary>
    public float widthMm;
    /// <summary>曲がり角(度)。円弧なら中心角（180で半円）、折れ線ならコーナーの曲がり角。</summary>
    public float angleDegrees;

    public SteeringCondition(string id, PathShape shape, float lengthMm, float widthMm, float angleDegrees)
    {
        this.id = id;
        this.shape = shape;
        this.lengthMm = lengthMm;
        this.widthMm = widthMm;
        this.angleDegrees = angleDegrees;
    }

    /// <summary>難易度指標 ID = A / W。</summary>
    public float IndexOfDifficulty { get { return lengthMm / widthMm; } }

    /// <summary>円弧の半径(mm)。弧長 = 半径 × 中心角(ラジアン) から求める。</summary>
    public float ArcRadiusMm
    {
        get { return shape == PathShape.Arc ? lengthMm / (angleDegrees * Mathf.Deg2Rad) : 0f; }
    }

    /// <summary>画面に出す形の名前。</summary>
    public string ShapeLabel
    {
        get
        {
            switch (shape)
            {
                case PathShape.Arc: return angleDegrees >= 179.9f ? "半円" : $"円弧{angleDegrees:F0}°";
                case PathShape.Zigzag: return $"折れ線{angleDegrees:F0}°";
                default: return "直線";
            }
        }
    }
}
