using TweetViewer.ViewModels;

namespace TweetViewer.Tests;

/// <summary>
/// タイムライン文字サイズの段階と丸め (XAML 非依存の純ロジック)。
/// Mac 版 TimelineFontScaleTests.swift と同等のケースを維持する。
/// </summary>
public class TimelineFontScaleTests
{
    [Fact]
    public void Stepsは昇順で等倍を含む()
    {
        Assert.Equal(TimelineFontScale.Steps.Order(), TimelineFontScale.Steps);
        Assert.Contains(TimelineFontScale.Normal, TimelineFontScale.Steps);
    }

    [Fact]
    public void Largerで1段上がる()
    {
        Assert.Equal(1.15, TimelineFontScale.Larger(1.0));
        Assert.Equal(1.3, TimelineFontScale.Larger(1.15));
    }

    [Fact]
    public void Smallerで1段下がる()
    {
        Assert.Equal(0.85, TimelineFontScale.Smaller(1.0));
        Assert.Equal(1.15, TimelineFontScale.Smaller(1.3));
    }

    [Fact]
    public void 最大段では据え置き()
    {
        Assert.Equal(2.0, TimelineFontScale.Larger(2.0));
        Assert.True(TimelineFontScale.IsLargest(2.0));
    }

    [Fact]
    public void 最小段では据え置き()
    {
        Assert.Equal(0.85, TimelineFontScale.Smaller(0.85));
        Assert.True(TimelineFontScale.IsSmallest(0.85));
    }

    [Fact]
    public void 等倍は端ではない()
    {
        Assert.False(TimelineFontScale.IsLargest(TimelineFontScale.Normal));
        Assert.False(TimelineFontScale.IsSmallest(TimelineFontScale.Normal));
    }

    // 手書き settings.json への耐性

    [Theory]
    [InlineData(0.85)]
    [InlineData(1.0)]
    [InlineData(1.15)]
    [InlineData(1.3)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    [InlineData(2.0)]
    public void Normalizeは既知の段階を保つ(double step)
    {
        Assert.Equal(step, TimelineFontScale.Normalize(step));
    }

    [Theory]
    [InlineData(1.2, 1.15)]
    [InlineData(1.4, 1.3)]
    [InlineData(1.7, 1.75)]
    public void Normalizeは最近傍へ丸める(double value, double expected)
    {
        Assert.Equal(expected, TimelineFontScale.Normalize(value));
    }

    [Theory]
    [InlineData(0.1, 0.85)]
    [InlineData(99, 2.0)]
    [InlineData(-5, 0.85)]
    public void Normalizeは範囲外をクランプ(double value, double expected)
    {
        Assert.Equal(expected, TimelineFontScale.Normalize(value));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Normalizeは非有限値を等倍へ(double value)
    {
        Assert.Equal(TimelineFontScale.Normal, TimelineFontScale.Normalize(value));
    }

    [Fact]
    public void 未知の値からの段階移動は先に吸着する()
    {
        // 1.2 は 1.15 に吸着してから ±1 段動く
        Assert.Equal(1.3, TimelineFontScale.Larger(1.2));
        Assert.Equal(1.0, TimelineFontScale.Smaller(1.2));
    }

    [Fact]
    public void 基準サイズは従来のXAML_literalと一致する()
    {
        // 回帰ロック: 等倍のときに見た目が 1px も変わらないことの保証。
        // 変更前の MainWindow.xaml では本文 14、表示名・@username 13、引用本文 13、
        // RT ヘッダ・日時・返信ヘッダ・引用ヘッダ・カウントが 12 だった
        Assert.Equal(14, TimelineFontBase.Body);
        Assert.Equal(13, TimelineFontBase.Header);
        Assert.Equal(13, TimelineFontBase.QuotedBody);
        Assert.Equal(12, TimelineFontBase.Meta);
    }
}
