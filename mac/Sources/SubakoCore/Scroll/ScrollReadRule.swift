import Foundation

/// スクロール自動既読の可視判定 (viewer-features.md §8.1)。
/// C# Behaviors/ScrollReadRule.cs と同一規則 —
/// ビューポート内に完全表示されているカード、およびビューポートより背が高く
/// 下端が通過したカードを既読にする。さらに、静止のたびに「カード上端から連続して
/// 画面に映った高さ」(coverage) を累積し、下端まで映ったら既読にする。
///
/// 累積が必要な理由: Space/PageDown の移動量は 1 画面 − 48px (§5.7) なので、
/// 画面下端で 48px より多く見えていたカードは次の静止で上端が切れた状態になり、
/// どちらの静止でも「完全表示」にならず既読が付かなかった。上半分 → 下半分と
/// 分かれて映った場合も、つなげれば全体を見ているので既読にする。
///
/// 逆に、上端を一度も見ていないカード (Shift+Space で上から入ってきた下半分だけのカード)
/// や、End などで 1 画面以上飛んで途中が映っていないカードは既読にしない。
///
/// 座標はすべて**ビューポート相対** (可視領域の上端が 0、上へ流れると負)。
/// SwiftUI の `proxy.frame(in: .scrollView)` と WPF の
/// `TransformToAncestor(scrollViewer)` がこの座標系にあたる。
/// スクロール量 (contentOffset) を混ぜてはいけない。
///
/// 規則 (§8.1) は C# と同一だが、Mac 側だけ境界比較に ±1pt の許容誤差を持つ。
/// SwiftUI は Retina (2x) で 0.5pt 刻みの端数座標を生むため、厳密比較だと
/// 最下端ぴったりのカードを取りこぼす (WPF はレイアウト丸めで整数座標のため不要)。
public enum ScrollReadRule {
    /// 判定対象のカード 1 枚。
    public struct Frame: Sendable, Equatable {
        public let id: String
        /// カード上端の位置 (ビューポート上端が 0)。
        public let top: CGFloat
        public let height: CGFloat

        public init(id: String, top: CGFloat, height: CGFloat) {
            self.id = id
            self.top = top
            self.height = height
        }
    }

    /// 既読にすべきカードの id (累積なし = 今回の静止だけで判定)。順序は入力順。
    public static func visibleIds(viewportHeight: CGFloat, frames: [Frame]) -> [String] {
        var coverage: [String: CGFloat] = [:]
        return advance(coverage: &coverage, viewportHeight: viewportHeight, frames: frames)
    }

    /// 1 回の静止を `coverage` に反映し、既読にすべきカードの id を返す。順序は入力順。
    ///
    /// `coverage[id]` = そのカードの上端から連続して画面に映った高さ。既読にした id は
    /// `coverage` から取り除く。画面外のカードの値は触らない (次に入ってきたときに続きから
    /// 積む)。呼び出し側は表示対象の切替で `coverage` を空に戻す。
    public static func advance(
        coverage: inout [String: CGFloat], viewportHeight: CGFloat, frames: [Frame]
    ) -> [String] {
        guard viewportHeight > 0 else { return [] }
        var marked: [String] = []
        for frame in frames {
            let covered = extendCoverage(
                coverage[frame.id] ?? 0, frame: frame, viewportHeight: viewportHeight)
            if covered >= frame.height - tolerance || tallItemPassed(frame, viewportHeight: viewportHeight) {
                coverage[frame.id] = nil
                marked.append(frame.id)
            } else if covered > 0 {
                coverage[frame.id] = covered
            }
        }
        return marked
    }

    /// 境界比較の許容誤差 (pt)。端数の吸収には十分大きく、「一部が隠れている」と
    /// 視認できる量よりは十分小さい。高さの分類 (tall かどうか) には適用しない
    static let tolerance: CGFloat = 1

    /// 今回の静止で映った範囲 (カード座標) を、既存の累積につながる場合だけ足した値。
    static func extendCoverage(_ covered: CGFloat, frame: Frame, viewportHeight: CGFloat) -> CGFloat {
        let visibleStart = max(0, -frame.top)
        let visibleEnd = min(frame.height, viewportHeight - frame.top)
        guard visibleEnd > visibleStart else { return covered }   // 画面外
        // 可視範囲の始まりが累積済みの範囲 (上端から covered まで) に接していなければ
        // 途中が飛んでいるので積まない。covered == 0 のときは上端が映っていることが条件
        guard visibleStart <= covered + tolerance else { return covered }
        return max(covered, visibleEnd)
    }

    /// 背の高いカードは完全表示になりえないので、下端が画面内へ入ったら既読扱い。
    /// 上へ流れ去ったもの (bottom < -tolerance) は対象外。累積が途切れた
    /// (End で飛んだ) 場合の保険としても働く。
    static func tallItemPassed(_ frame: Frame, viewportHeight: CGFloat) -> Bool {
        let bottom = frame.top + frame.height
        return frame.height > viewportHeight
            && bottom <= viewportHeight + tolerance && bottom >= -tolerance
    }
}
