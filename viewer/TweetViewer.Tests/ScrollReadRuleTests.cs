using TweetViewer.Behaviors;

namespace TweetViewer.Tests;

/// <summary>
/// スクロール自動既読の可視判定 (§8.1、ScrollViewer 非依存の純ロジック)。
/// 規則は Mac 版 SubakoCore/Scroll/ScrollReadRule.swift と同一 (許容誤差を除く)。
/// </summary>
public class ScrollReadRuleTests
{
    private const double Viewport = 800;

    private static bool Settle(Dictionary<string, double> coverage, double top, double height, string id = "a") =>
        ScrollReadRule.Advance(coverage, id, top, height, Viewport);

    // --- 1 回の静止だけで決まる従来規則 ---

    [Fact]
    public void FullyVisibleCard_IsMarked()
    {
        Assert.True(Settle(new(), top: 100, height: 300));
    }

    [Fact]
    public void CardTouchingBothEdgesExactly_IsMarked()
    {
        Assert.True(Settle(new(), top: 0, height: 800));
    }

    [Fact]
    public void CardHangingBelowTheFold_IsNotMarked()
    {
        Assert.False(Settle(new(), top: 600, height: 300));
    }

    [Fact]
    public void CardClippedAtTheTop_IsNotMarked()
    {
        Assert.False(Settle(new(), top: -10, height: 300));
    }

    [Fact]
    public void TallCard_IsMarkedOnceItsBottomEntersTheViewport()
    {
        Assert.True(Settle(new(), top: -500, height: 1200));
    }

    [Fact]
    public void TallCardStillBelowTheFold_IsNotMarked()
    {
        Assert.False(Settle(new(), top: -100, height: 1200));
    }

    [Fact]
    public void TallCardScrolledCompletelyAway_IsNotMarked()
    {
        Assert.False(Settle(new(), top: -1300, height: 1200));
    }

    [Fact]
    public void ZeroViewport_MarksNothing()
    {
        Assert.False(ScrollReadRule.Advance(new Dictionary<string, double>(), "a", 0, 100, viewportHeight: 0));
    }

    // --- 静止をまたいだ累積 (上半分 → 下半分と分かれて映ったカードを取りこぼさない) ---

    [Fact]
    public void CardSplitAcrossTwoPages_IsMarkedOnTheSecondRest()
    {
        // Space (= 800 − 48 = 752px) の前後。1 回目は下端で 200px だけ見えている
        var coverage = new Dictionary<string, double>();
        Assert.False(Settle(coverage, top: 600, height: 300));
        Assert.Equal(200, coverage["a"]);
        // 2 回目は上端が 152px 切れている (= 1 回目に見た 200px の内側から続く)
        Assert.True(Settle(coverage, top: -152, height: 300));
    }

    [Fact]
    public void MarkedCard_IsRemovedFromCoverage()
    {
        var coverage = new Dictionary<string, double>();
        Settle(coverage, top: 600, height: 300);
        Settle(coverage, top: -152, height: 300);
        Assert.False(coverage.ContainsKey("a"));
    }

    [Fact]
    public void GapBetweenRests_DoesNotConnectCoverage()
    {
        // 1 回目に見た 200px の先 (260px) から見え始めた = 途中 60px が映っていない
        var coverage = new Dictionary<string, double>();
        Settle(coverage, top: 600, height: 300);
        Assert.False(Settle(coverage, top: -260, height: 300));
        Assert.Equal(200, coverage["a"]);
    }

    [Fact]
    public void CardWhoseTopWasNeverSeen_IsNotMarked()
    {
        // Shift+Space で上から入ってきた下半分だけのカード
        var coverage = new Dictionary<string, double>();
        Assert.False(Settle(coverage, top: -100, height: 300));
        Assert.Empty(coverage);
    }

    [Fact]
    public void CardOutsideViewport_LeavesCoverageUntouched()
    {
        var coverage = new Dictionary<string, double> { ["a"] = 200 };
        Settle(coverage, top: 900, height: 300);    // 下に流れた
        Settle(coverage, top: -400, height: 300);   // 上に流れた
        Assert.Equal(200, coverage["a"]);
    }

    [Fact]
    public void TallCardReadAcrossPages_IsMarkedWhenItsBottomIsReached()
    {
        // 1200px のカードを top 100 → Space (−752) → top −652 で読み切る
        var coverage = new Dictionary<string, double>();
        Assert.False(Settle(coverage, top: 100, height: 1200));
        Assert.Equal(700, coverage["a"]);
        Assert.True(Settle(coverage, top: -652, height: 1200));
    }

    [Fact]
    public void CardThatGrewAfterPartialCoverage_WaitsForItsNewBottom()
    {
        // 上半分を見たあと画像デコードで 300 → 1000px に伸びた
        var coverage = new Dictionary<string, double>();
        Settle(coverage, top: 600, height: 300);
        Assert.False(Settle(coverage, top: -152, height: 1000));
        Assert.Equal(952, coverage["a"]);
        Assert.True(Settle(coverage, top: -300, height: 1000));
    }

    [Fact]
    public void CoverageIsKeyedPerCard()
    {
        var coverage = new Dictionary<string, double>();
        Settle(coverage, top: 600, height: 300, id: "a");
        // 別カードは a の累積を借りられない
        Assert.False(Settle(coverage, top: -152, height: 300, id: "b"));
        Assert.True(Settle(coverage, top: -152, height: 300, id: "a"));
    }
}
