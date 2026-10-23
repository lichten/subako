import Foundation
import Testing
@testable import SubakoCore

/// スクロール自動既読の可視判定 (§8.1)。規則は C# Behaviors/ScrollReadBehavior.cs と同一。
@Suite struct ScrollReadRuleTests {
    private static let viewport: CGFloat = 800

    private func ids(_ frames: [ScrollReadRule.Frame]) -> [String] {
        ScrollReadRule.visibleIds(viewportHeight: Self.viewport, frames: frames)
    }

    @Test func fullyVisibleCardIsMarked() {
        #expect(ids([.init(id: "a", top: 100, height: 300)]) == ["a"])
    }

    @Test func cardTouchingBothEdgesExactlyIsMarked() {
        #expect(ids([.init(id: "a", top: 0, height: 800)]) == ["a"])
    }

    @Test func cardHangingBelowTheFoldIsNotMarked() {
        #expect(ids([.init(id: "a", top: 600, height: 300)]).isEmpty)
    }

    @Test func cardClippedAtTheTopIsNotMarked() {
        #expect(ids([.init(id: "a", top: -10, height: 300)]).isEmpty)
    }

    @Test func cardScrolledAwayAboveIsNotMarked() {
        #expect(ids([.init(id: "a", top: -900, height: 300)]).isEmpty)
    }

    @Test func tallCardIsMarkedOnceItsBottomEntersTheViewport() {
        // ビューポート (800) より背が高いカードは完全表示になりえない
        #expect(ids([.init(id: "a", top: -500, height: 1200)]) == ["a"])
    }

    @Test func tallCardStillBelowTheFoldIsNotMarked() {
        #expect(ids([.init(id: "a", top: -100, height: 1200)]).isEmpty)
    }

    @Test func tallCardScrolledCompletelyAwayIsNotMarked() {
        // bottom < 0 — 下端が画面上端より上。C# の bottom >= 0 に相当
        #expect(ids([.init(id: "a", top: -1300, height: 1200)]).isEmpty)
    }

    @Test func emptyViewportMarksNothing() {
        let frames = [ScrollReadRule.Frame(id: "a", top: 0, height: 100)]
        #expect(ScrollReadRule.visibleIds(viewportHeight: 0, frames: frames).isEmpty)
    }

    /// 回帰: 判定はビューポート相対の矩形だけで決まり、スクロール量に依存しない。
    /// (contentOffset を混ぜていた頃は、先頭を離れると一切既読が付かなくなっていた)
    @Test func resultDoesNotDependOnScrollOffset() {
        let frames = [
            ScrollReadRule.Frame(id: "above", top: -400, height: 300),
            ScrollReadRule.Frame(id: "visible", top: 50, height: 400),
            ScrollReadRule.Frame(id: "below", top: 700, height: 400),
        ]
        // 同じ矩形群なら、リストの先頭にいようが 1 万 px スクロール済みだろうが同じ結果
        #expect(ids(frames) == ["visible"])
    }

    // --- 許容誤差 (±1pt)。SwiftUI の端数座標 (Retina で 0.5pt 刻み) 対策 ---

    @Test func fractionalOverhangWithinToleranceIsMarked() {
        #expect(ids([.init(id: "a", top: -0.5, height: 300)]) == ["a"])
        #expect(ids([.init(id: "b", top: 500.5, height: 300)]) == ["b"])  // bottom 800.5
    }

    @Test func overhangExactlyAtToleranceIsMarked() {
        #expect(ids([.init(id: "a", top: -1, height: 300)]) == ["a"])
        #expect(ids([.init(id: "b", top: 501, height: 300)]) == ["b"])  // bottom 801
    }

    @Test func overhangBeyondToleranceIsNotMarked() {
        #expect(ids([.init(id: "a", top: -1.5, height: 300)]).isEmpty)
        #expect(ids([.init(id: "b", top: 501.5, height: 300)]).isEmpty)  // bottom 801.5
    }

    @Test func tallCardBottomFractionallyBelowViewportBottomIsMarked() {
        // 下限で静止したときの端数ずれ (bottom 800.5) を取りこぼさない
        #expect(ids([.init(id: "a", top: -399.5, height: 1200)]) == ["a"])
    }

    @Test func tallCardBottomFractionallyAboveViewportTopIsMarked() {
        // bottom -0.5 — 通過済みなので既読側に倒す
        #expect(ids([.init(id: "a", top: -1200.5, height: 1200)]) == ["a"])
    }

    @Test func tallClassificationStaysStrictAtExactViewportHeight() {
        // height == viewport ちょうどは tall 扱いせず、完全表示規則で判定する
        #expect(ids([.init(id: "a", top: -5, height: 800)]).isEmpty)
    }

    @Test func mixedFramesKeepInputOrder() {
        let frames = [
            ScrollReadRule.Frame(id: "a", top: 0, height: 100),
            ScrollReadRule.Frame(id: "b", top: 900, height: 100),
            ScrollReadRule.Frame(id: "c", top: 200, height: 100),
        ]
        #expect(ids(frames) == ["a", "c"])
    }

    // --- 静止をまたいだ累積 (上半分 → 下半分と分かれて映ったカードを取りこぼさない) ---

    /// 1 回の静止を累積に反映し、既読にすべき id を返す
    private func settle(
        _ coverage: inout [String: CGFloat], _ frames: [ScrollReadRule.Frame]
    ) -> [String] {
        ScrollReadRule.advance(coverage: &coverage, viewportHeight: Self.viewport, frames: frames)
    }

    @Test func cardSplitAcrossTwoPagesIsMarkedOnTheSecondRest() {
        // Space (= 800 − 48 = 752px) の前後。1 回目は下端で 200px だけ見えている
        var coverage: [String: CGFloat] = [:]
        #expect(settle(&coverage, [.init(id: "a", top: 600, height: 300)]).isEmpty)
        #expect(coverage["a"] == 200)
        // 2 回目は上端が 152px 切れている (= 1 回目に見た 200px の内側から続く)
        #expect(settle(&coverage, [.init(id: "a", top: -152, height: 300)]) == ["a"])
    }

    @Test func markedCardIsRemovedFromCoverage() {
        var coverage: [String: CGFloat] = [:]
        _ = settle(&coverage, [.init(id: "a", top: 600, height: 300)])
        _ = settle(&coverage, [.init(id: "a", top: -152, height: 300)])
        #expect(coverage["a"] == nil)
    }

    @Test func gapBetweenRestsDoesNotConnectCoverage() {
        // 1 回目に見た 200px の先 (260px) から見え始めた = 途中 60px が映っていない
        var coverage: [String: CGFloat] = [:]
        _ = settle(&coverage, [.init(id: "a", top: 600, height: 300)])
        #expect(settle(&coverage, [.init(id: "a", top: -260, height: 300)]).isEmpty)
        #expect(coverage["a"] == 200)   // 積まれない
    }

    @Test func cardWhoseTopWasNeverSeenIsNotMarked() {
        // Shift+Space で上から入ってきた下半分だけのカード
        var coverage: [String: CGFloat] = [:]
        #expect(settle(&coverage, [.init(id: "a", top: -100, height: 300)]).isEmpty)
        #expect(coverage["a"] == nil)
    }

    @Test func cardOutsideViewportLeavesCoverageUntouched() {
        var coverage: [String: CGFloat] = ["a": 200]
        _ = settle(&coverage, [.init(id: "a", top: 900, height: 300)])    // 下に流れた
        _ = settle(&coverage, [.init(id: "a", top: -400, height: 300)])   // 上に流れた
        #expect(coverage["a"] == 200)
    }

    @Test func tallCardReadAcrossPagesIsMarkedWhenItsBottomIsReached() {
        // 1200px のカードを top 100 → Space (−752) → top −652 で読み切る
        var coverage: [String: CGFloat] = [:]
        #expect(settle(&coverage, [.init(id: "a", top: 100, height: 1200)]).isEmpty)
        #expect(coverage["a"] == 700)
        #expect(settle(&coverage, [.init(id: "a", top: -652, height: 1200)]) == ["a"])
    }

    @Test func cardThatGrewAfterPartialCoverageWaitsForItsNewBottom() {
        // 上半分を見たあと画像デコードで 300 → 1000px に伸びた。旧高さぶんの 300px を
        // 見終えても既読にはせず、新しい下端が映るまで待つ
        var coverage: [String: CGFloat] = [:]
        _ = settle(&coverage, [.init(id: "a", top: 600, height: 300)])
        #expect(settle(&coverage, [.init(id: "a", top: -152, height: 1000)]).isEmpty)
        #expect(coverage["a"] == 952)
        #expect(settle(&coverage, [.init(id: "a", top: -300, height: 1000)]) == ["a"])
    }

    @Test func coverageJoinWithinToleranceConnects() {
        // 端数座標で可視開始が累積を 0.5pt だけ超えても接続扱い
        var coverage: [String: CGFloat] = ["a": 200]
        #expect(settle(&coverage, [.init(id: "a", top: -200.5, height: 300)]) == ["a"])
    }

    @Test func coverageJoinBeyondToleranceDoesNotConnect() {
        var coverage: [String: CGFloat] = ["a": 200]
        #expect(settle(&coverage, [.init(id: "a", top: -201.5, height: 300)]).isEmpty)
    }

    @Test func statelessRuleEqualsAdvanceWithEmptyCoverage() {
        // visibleIds は「累積なしの 1 回判定」。従来規則の上位互換であることの回帰ガード
        let frames = [
            ScrollReadRule.Frame(id: "full", top: 100, height: 300),
            ScrollReadRule.Frame(id: "clipped", top: -10, height: 300),
            ScrollReadRule.Frame(id: "tall", top: -500, height: 1200),
            ScrollReadRule.Frame(id: "below", top: 700, height: 300),
        ]
        var coverage: [String: CGFloat] = [:]
        #expect(settle(&coverage, frames) == ["full", "tall"])
        #expect(ids(frames) == ["full", "tall"])
        // 画面内に一部でも映った未読カードだけが累積に残る
        #expect(coverage == ["below": 100])
    }
}
