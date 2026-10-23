using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Xaml.Behaviors;
using TweetViewer.ViewModels;

namespace TweetViewer.Behaviors;

/// <summary>
/// スクロールが 300ms 静止したら、ビューポート内に完全表示されている
/// (またはビューポートより背が高く下端を通過した)ツイートを既読にする。
/// さらに静止をまたいで「上端から連続して映った高さ」を累積し、Space/PageDown で
/// 上半分 → 下半分と分かれて映ったツイートも下端まで映れば既読にする (規則は
/// <see cref="ScrollReadRule"/>)。実体化済みコンテナのみ走査するため 33k 行でも軽い。
/// </summary>
public sealed class ScrollReadBehavior : Behavior<ListBox>
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);

    private ScrollViewer? _scrollViewer;
    private DispatcherTimer? _timer;
    private INotifyCollectionChanged? _items;
    /// <summary>
    /// tweet_id → 上端から連続して映った高さ (px)。既読になったら消え、リスト内容の
    /// リセット (表示対象の切替) で空に戻す。実体化中かどうかに関係なく持ち続ける —
    /// 仮想化パネルが画面外で破棄した行が戻ってきたとき、続きから積めるようにするため。
    /// </summary>
    private readonly Dictionary<string, double> _coverage = new();

    protected override void OnAttached()
    {
        base.OnAttached();
        AssociatedObject.Loaded += OnLoaded;
        AssociatedObject.Unloaded += OnUnloaded;
        _items = AssociatedObject.Items;
        _items.CollectionChanged += OnCollectionChanged;
    }

    protected override void OnDetaching()
    {
        AssociatedObject.Loaded -= OnLoaded;
        AssociatedObject.Unloaded -= OnUnloaded;
        if (_items is not null)
            _items.CollectionChanged -= OnCollectionChanged;
        _items = null;
        _coverage.Clear();
        Unhook();
        base.OnDetaching();
    }

    /// <summary>
    /// 表示対象の切替 (ObservableCollection.Clear = Reset 通知) で累積を捨てる。
    /// 別アーカイブの同じ tweet_id に半分だけの累積を持ち越さない。
    /// </summary>
    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
            _coverage.Clear();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _scrollViewer = FindDescendant<ScrollViewer>(AssociatedObject);
        if (_scrollViewer is null)
            return;
        _scrollViewer.ScrollChanged += OnScrollChanged;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = Debounce };
        _timer.Tick += OnSettled;
        // 初期表示分も既読対象にする
        _timer.Start();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => Unhook();

    private void Unhook()
    {
        if (_scrollViewer is not null)
            _scrollViewer.ScrollChanged -= OnScrollChanged;
        _scrollViewer = null;
        if (_timer is not null)
        {
            _timer.Stop();
            _timer.Tick -= OnSettled;
            _timer = null;
        }
    }

    private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        // スクロール中はタイマーを巻き戻す(静止した時点のビューポートだけ数える)
        _timer?.Stop();
        _timer?.Start();
    }

    private void OnSettled(object? sender, EventArgs e)
    {
        _timer?.Stop();
        if (_scrollViewer is null)
            return;
        if (AssociatedObject.DataContext is not TweetListViewModel listVm)
            return;

        var panel = FindDescendant<VirtualizingStackPanel>(AssociatedObject);
        if (panel is null)
            return;

        var viewportHeight = _scrollViewer.ViewportHeight;
        // ScrollUnit=Pixel なので ViewportHeight はピクセル
        foreach (var child in panel.Children)
        {
            if (child is not ListBoxItem container)
                continue;
            if (container.DataContext is not TweetItemViewModel item || item.IsRead)
                continue;

            double top;
            try
            {
                top = container.TransformToAncestor(_scrollViewer).Transform(new Point(0, 0)).Y;
            }
            catch (InvalidOperationException)
            {
                continue;   // リサイクル直後などツリー未接続
            }
            if (ScrollReadRule.Advance(_coverage, item.TweetId, top, container.ActualHeight, viewportHeight))
                listVm.MarkSeen(item);
        }
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
                return match;
            if (FindDescendant<T>(child) is { } nested)
                return nested;
        }
        return null;
    }
}
