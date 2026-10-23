import SwiftUI
import SubakoCore

/// タイムライン (無限スクロール §5.6 + スクロール自動既読 §8.1)。
struct TimelineView: View {
    @Bindable var app: AppModel
    let onOpenImage: (TweetItem, ResolvedImage) -> Void

    /// スクロール中に変わる状態はすべてここ (@State に置くと毎フレーム body が再評価される)
    @State private var tracker = ScrollTracker()
    @State private var scrollPosition = ScrollPosition()

    var body: some View {
        ScrollView {
            LazyVStack(spacing: 0) {
                ForEach(app.timelineItems) { item in
                    TweetCardView(app: app, item: item) { image in
                        onOpenImage(item, image)
                    }
                    .onGeometryChange(for: CGRect.self) { proxy in
                        proxy.frame(in: .scrollView)
                    } action: { frame in
                        let previous = tracker.cardFrames.updateValue(frame, forKey: item.id)
                        // 画像デコード完了などで寸法が変わったとき (と初出現時) は
                        // 静止判定をやり直す。位置だけの変化は onScrollGeometryChange が拾う
                        if previous?.size != frame.size {
                            restartReadTimer()
                        }
                    }
                    .onDisappear {
                        // LazyVStack が破棄したカードの古い矩形を残さない
                        // (残すと画面外のツイートを既読にしてしまう)
                        tracker.cardFrames[item.id] = nil
                    }
                }
                if app.timelineLoading {
                    ProgressView()
                        .padding()
                } else if let error = app.timelineLoadError {
                    LoadErrorView(message: error) {
                        Task { await app.retryTimelineLoad() }
                    }
                }
            }
            .scrollTargetLayout()
        }
        .scrollPosition($scrollPosition)
        .background(Color(nsColor: .textBackgroundColor))
        .overlay {
            // 読込失敗中は「ありません」と言い切らない (再試行行の方を出す)
            if app.timelineLoadedOnce, app.timelineItems.isEmpty, app.dateFilter.isActive,
               app.timelineLoadError == nil {
                Text("この期間のツイートはありません")
                    .foregroundStyle(Theme.auxTextLight)
            }
        }
        .onScrollGeometryChange(for: ScrollMetrics.self) { geometry in
            ScrollMetrics(
                offsetY: geometry.contentOffset.y,
                contentHeight: geometry.contentSize.height,
                viewportHeight: geometry.containerSize.height)
        } action: { _, metrics in
            tracker.update(from: metrics)
            // 末尾まで残り約 2 画面分で次ページ (リストが空の間は発火しない — §5.6)
            if !app.timelineItems.isEmpty, !app.timelineLoading, app.timelineHasMore,
               metrics.contentHeight - (metrics.offsetY + metrics.viewportHeight)
                   < metrics.viewportHeight * 2 {
                Task { await app.loadNextTimelinePage() }
            }
            restartReadTimer()
        }
        .keyboardScroll(
            tracker: tracker, position: $scrollPosition, refocusOn: app.generation)
        .onChange(of: app.generation) {
            // 表示切替でリストが入れ替わったら先頭へ (§5.7)。
            // 切替前のスナップショットで既読化が走らないようタイマーも止める
            tracker.readTimer?.invalidate()
            tracker.cardFrames = [:]
            tracker.readCoverage = [:]
            scrollPosition.scrollTo(edge: .top)
        }
        .onChange(of: app.timelineLoadedOnce) {
            // 初期表示分も自動既読の対象 (§8.1)
            if app.timelineLoadedOnce {
                restartReadTimer()
            }
        }
        .onDisappear {
            tracker.readTimer?.invalidate()
        }
    }

    /// スクロールが 300ms 静止したら、ビューポート内に完全表示されているカード
    /// (およびビューポートより背が高く下端を通過したカード、静止をまたいで上端から
    /// 下端まで映ったカード) を既読にする (§8.1)。
    private func restartReadTimer() {
        guard !app.isReadOnly else { return }
        tracker.readTimer?.invalidate()
        // スナップショットは取らない — 静止待ちの 300ms の間にも画像デコード完了や
        // LazyVStack の実体化でレイアウトが変わるため、発火時点の最新値で判定する
        tracker.readTimer = Timer.scheduledTimer(withTimeInterval: 0.3, repeats: false) { _ in
            Task { @MainActor in
                markVisibleAsRead()
            }
        }
    }

    @MainActor
    private func markVisibleAsRead() {
        // frames はビューポート相対 (scrollView 座標系)。contentOffset は混ぜない。
        // 累積 (readCoverage) は実体化中のカードに限らず持ち続ける — LazyVStack が
        // 画面外で破棄したカードが戻ってきたとき、続きから積めるようにするため
        let ids = ScrollReadRule.advance(
            coverage: &tracker.readCoverage,
            viewportHeight: tracker.viewportHeight,
            frames: tracker.cardFrames.map {
                ScrollReadRule.Frame(id: $0.key, top: $0.value.minY, height: $0.value.height)
            })
        if !ids.isEmpty {
            app.markRead(itemIds: ids)
        }
    }
}

/// メディアグリッド (§6.1): 3 列の正方形サムネイル。
struct MediaGridView: View {
    @Bindable var app: AppModel
    let onOpen: (MediaItem) -> Void

    @State private var tracker = ScrollTracker()
    @State private var scrollPosition = ScrollPosition()

    var body: some View {
        GeometryReader { geo in
            let cell = max(80, (geo.size.width - 4) / 3)
            ScrollView {
                LazyVGrid(
                    columns: [GridItem(.adaptive(minimum: cell, maximum: cell), spacing: 2)],
                    spacing: 2
                ) {
                    ForEach(app.mediaItems) { item in
                        ThumbCell(item: item, side: cell)
                            .onTapGesture { onOpen(item) }
                            .onAppear {
                                // 末尾近くで次ページ
                                if item.id == app.mediaItems.suffix(24).first?.id {
                                    Task { await app.loadNextMediaPage() }
                                }
                            }
                    }
                }
                if app.mediaLoading {
                    ProgressView().padding()
                } else if let error = app.mediaLoadError {
                    LoadErrorView(message: error) {
                        Task { await app.retryMediaLoad() }
                    }
                }
            }
            .scrollPosition($scrollPosition)
            .onScrollGeometryChange(for: ScrollMetrics.self) { geometry in
                ScrollMetrics(
                    offsetY: geometry.contentOffset.y,
                    contentHeight: geometry.contentSize.height,
                    viewportHeight: geometry.containerSize.height)
            } action: { _, metrics in
                tracker.update(from: metrics)
            }
            .keyboardScroll(
                tracker: tracker, position: $scrollPosition, refocusOn: app.generation)
        }
        .background(Color(nsColor: .textBackgroundColor))
        .overlay {
            if app.mediaLoadedOnce, app.mediaItems.isEmpty, app.dateFilter.isActive,
               app.mediaLoadError == nil {
                Text("この期間のメディアはありません")
                    .foregroundStyle(Theme.auxTextLight)
            }
        }
    }

    private struct ThumbCell: View {
        let item: MediaItem
        let side: CGFloat

        @State private var image: NSImage?

        var body: some View {
            Group {
                if let image {
                    Image(nsImage: image)
                        .resizable()
                        .aspectRatio(contentMode: .fill)
                } else {
                    Rectangle().fill(Theme.border)
                }
            }
            .frame(width: side, height: side)
            .clipped()
            .task(id: item.id) {
                let path = item.localPath
                let pixel = side * 2
                image = await Task.detached(priority: .utility) {
                    ImageBox(ThumbImageView.decode(path: path, maxPixel: pixel))
                }.value.image
            }
        }
    }
}
