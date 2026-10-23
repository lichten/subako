namespace TweetViewer.Behaviors;

/// <summary>
/// スクロール自動既読の可視判定 (viewer-features.md §8.1)。WPF 非依存の純ロジックで、
/// Mac 版 SubakoCore/Scroll/ScrollReadRule.swift と同一規則。
///
/// 静止のたびに「カード上端から連続して画面に映った高さ」(coverage) を累積し、
/// 下端まで映ったら既読にする。完全表示なら 1 回で既読 (従来規則の上位互換)。
///
/// 累積が必要な理由: Space/PageDown の移動量は 1 画面 − 48px (§5.7) なので、
/// 画面下端で 48px より多く見えていたカードは次の静止で上端が切れた状態になり、
/// どちらの静止でも「完全表示」にならず既読が付かなかった。上半分 → 下半分と
/// 分かれて映った場合も、つなげれば全体を見ているので既読にする。
///
/// 逆に、上端を一度も見ていないカード (Shift+Space で上から入ってきた下半分だけのカード)
/// や、End などで 1 画面以上飛んで途中が映っていないカードは既読にしない。
///
/// 座標はビューポート相対 (可視領域の上端が 0、上へ流れると負)。
/// Mac 版だけ ±1pt の許容誤差を持つが、WPF はレイアウト丸めで整数座標のため厳密比較。
/// </summary>
public static class ScrollReadRule
{
    /// <summary>
    /// 1 回の静止をカード 1 枚ぶん <paramref name="coverage"/> に反映し、既読にすべきなら true。
    /// 既読にした id は coverage から取り除く。画面外のカードの値は触らない
    /// (次に入ってきたときに続きから積む)。呼び出し側はリスト内容のリセットで coverage を空にする。
    /// </summary>
    public static bool Advance(
        IDictionary<string, double> coverage, string id, double top, double height, double viewportHeight)
    {
        if (viewportHeight <= 0)
            return false;

        var covered = ExtendCoverage(coverage.TryGetValue(id, out var c) ? c : 0, top, height, viewportHeight);
        if (covered >= height || TallItemPassed(top, height, viewportHeight))
        {
            coverage.Remove(id);
            return true;
        }
        if (covered > 0)
            coverage[id] = covered;
        return false;
    }

    /// <summary>今回の静止で映った範囲 (カード座標) を、既存の累積につながる場合だけ足した値。</summary>
    private static double ExtendCoverage(double covered, double top, double height, double viewportHeight)
    {
        var visibleStart = Math.Max(0, -top);
        var visibleEnd = Math.Min(height, viewportHeight - top);
        if (visibleEnd <= visibleStart)
            return covered;   // 画面外
        // 可視範囲の始まりが累積済みの範囲 (上端から covered まで) に接していなければ
        // 途中が飛んでいるので積まない。covered == 0 のときは上端が映っていることが条件
        if (visibleStart > covered)
            return covered;
        return Math.Max(covered, visibleEnd);
    }

    /// <summary>
    /// 背の高いカードは完全表示になりえないので、下端が画面内へ入ったら既読扱い。
    /// 上へ流れ去ったもの (bottom &lt; 0) は対象外。累積が途切れた (End で飛んだ) 場合の保険としても働く。
    /// </summary>
    private static bool TallItemPassed(double top, double height, double viewportHeight)
    {
        var bottom = top + height;
        return height > viewportHeight && bottom <= viewportHeight && bottom >= 0;
    }
}
