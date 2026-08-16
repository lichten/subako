namespace TweetViewer.ViewModels;

/// <summary>
/// タイムライン文字サイズの倍率 (XAML 非依存の純ロジック。テストはここに当てる)。
/// 段階と丸めは Mac 版 mac/Sources/SubakoCore/Text/TimelineFontScale.swift と
/// 共通仕様 — どちらかを変えたら両方直すこと。
/// 連続値ではなく段階を持たせるのは、Ctrl+± の 1 打ごとに変化が体感できる粒度に揃えるため。
/// </summary>
public static class TimelineFontScale
{
    public const double Normal = 1.0;

    /// <summary>選択できる倍率。ブラウザのズーム段階に近い刻み。</summary>
    public static readonly IReadOnlyList<double> Steps = [0.85, 1.0, 1.15, 1.3, 1.5, 1.75, 2.0];

    /// <summary>
    /// 未知の値 (手書きされた settings.json、将来の刻み変更) を最も近い段階に丸める。
    /// AppSettings はデシリアライズするだけでバリデーション機構を持たないため、
    /// 壊れた値がそのまま描画に流れないようここで受け止める。
    /// </summary>
    public static double Normalize(double scale)
    {
        if (!double.IsFinite(scale))
            return Normal;
        // 同着は先勝ち (小さい方の段階) — Swift 版 min(by:) と同じ規則
        var nearest = Normal;
        var bestDistance = double.PositiveInfinity;
        foreach (var step in Steps)
        {
            var distance = Math.Abs(step - scale);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                nearest = step;
            }
        }
        return nearest;
    }

    /// <summary>1 段大きく。最大段ならそのまま。</summary>
    public static double Larger(double scale)
    {
        var current = Normalize(scale);
        var index = IndexOf(current);
        return index + 1 < Steps.Count ? Steps[index + 1] : current;
    }

    /// <summary>1 段小さく。最小段ならそのまま。</summary>
    public static double Smaller(double scale)
    {
        var current = Normalize(scale);
        var index = IndexOf(current);
        return index > 0 ? Steps[index - 1] : current;
    }

    /// <summary>ツールバーボタンの有効/無効判定用。</summary>
    public static bool IsLargest(double scale) => Normalize(scale) == Steps[^1];

    public static bool IsSmallest(double scale) => Normalize(scale) == Steps[0];

    // Normalize が返す値は Steps の要素そのものなので、double の等値比較で安全。
    // 呼び出し側が Normalize を通す規約のため既定値 (未発見) は到達しない
    private static int IndexOf(double step)
    {
        for (var i = 0; i < Steps.Count; i++)
        {
            if (Steps[i] == step)
                return i;
        }
        return 1;   // Steps 内の Normal の位置
    }
}

/// <summary>倍率 1.0 のときの FontSize。MainWindow.xaml の従来の literal と同値。</summary>
public static class TimelineFontBase
{
    /// <summary>本文。</summary>
    public const double Body = 14;

    /// <summary>ヘッダ行 (表示名・@username)。</summary>
    public const double Header = 13;

    /// <summary>引用ブロック内の本文。</summary>
    public const double QuotedBody = 13;

    /// <summary>メタ情報 (RT ヘッダ・日時・返信ヘッダ・引用ヘッダ・カウント)。</summary>
    public const double Meta = 12;
}
