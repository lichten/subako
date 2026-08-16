namespace TweetViewer.ViewModels;

/// <summary>
/// 画像の表示倍率 (右クリックメニューの選択肢)。既定倍率は settings.json
/// (DefaultImageScale) に永続化し、個別画像の一時変更はセッション限り。
/// double ではなく enum なのは、RelayCommand&lt;double&gt; だと CommandParameter から
/// 渡る文字列を (double?) にキャストして実行時例外になるため。
/// </summary>
public enum ImageScale
{
    Half,
    Normal,
    Double,
    Quadruple,
}

/// <summary>倍率 1.0 のときの寸法。本文と引用先で違う (引用先は小さめという既存の設計)。</summary>
public readonly record struct ImageBaseSize(double MaxWidth, double MaxHeight, int DecodeWidth)
{
    /// <summary>本文・RT元の画像。MainWindow.xaml の従来の literal と同値。</summary>
    public static readonly ImageBaseSize Body = new(400, 280, 400);

    /// <summary>引用ブロック内の画像。MainWindow.xaml の従来の literal と同値。</summary>
    public static readonly ImageBaseSize Quoted = new(260, 180, 260);
}

/// <summary>倍率の適用 (XAML 非依存の純関数。テストはここに当てる)。</summary>
public static class ImageScales
{
    /// <summary>
    /// デコード幅の上限。既定の倍率では届かないが、倍率を増やしたときに
    /// 1 枚で数十 MB のビットマップを作らないための歯止め。
    /// </summary>
    public const int MaxDecodeWidth = 2048;

    public static double Factor(ImageScale scale) => scale switch
    {
        ImageScale.Half => 0.5,
        ImageScale.Double => 2.0,
        ImageScale.Quadruple => 4.0,
        _ => 1.0,
    };

    /// <summary>
    /// settings.json の値 (倍率の double) から段階へ。既知の段階 (0.5/1/2/4) 以外は
    /// 等倍に落とす — 最近傍丸めではない (Mac 版 ImageScale(rawValue:) ?? .normal と
    /// 共通規則。どちらかを変えたら両方直す)。0.5/1/2/4 は double で正確に表現でき
    /// JSON 往復も無損失なので、厳密一致で安全。
    /// </summary>
    public static ImageScale FromFactor(double? factor) => factor switch
    {
        0.5 => ImageScale.Half,
        1.0 => ImageScale.Normal,
        2.0 => ImageScale.Double,
        4.0 => ImageScale.Quadruple,
        _ => ImageScale.Normal,   // null / NaN / 未知値すべてここ
    };

    public static double Scaled(double baseValue, ImageScale scale) => baseValue * Factor(scale);

    public static int ScaledDecodeWidth(int baseDecodeWidth, ImageScale scale) =>
        Math.Min((int)Math.Round(baseDecodeWidth * Factor(scale)), MaxDecodeWidth);
}
