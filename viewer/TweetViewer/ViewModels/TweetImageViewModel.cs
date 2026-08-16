using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TweetViewer.ViewModels;

/// <summary>
/// タイムラインに出す画像 1 枚。表示倍率は既定倍率 (settings.json の DefaultImageScale)
/// を初期値とし、個別の一時変更は「見ている間だけ大きくして確認する」用途のセッション
/// 状態で DB には持たない — リスト再構築 (ユーザー切替・絞り込み・再起動) で既定倍率に
/// 戻る。コンテナはリサイクルされるので、状態は必ずここ (VM) に置くこと。
/// </summary>
public sealed partial class TweetImageViewModel : ObservableObject
{
    private readonly ImageBaseSize _baseSize;

    /// <summary>「このサイズを既定にする」の届け先 (TweetListViewModel.SetDefaultImageScale)。</summary>
    private readonly Action<ImageScale>? _promoteDefault;

    /// <summary>ユーザーが SetScaleCommand で個別に倍率を変えたか。true なら既定変更に追随しない。</summary>
    private bool _hasOverride;

    /// <summary>現在の既定倍率 (SetAsDefault の CanExecute 判定用)。</summary>
    private ImageScale _currentDefault;

    public TweetImageViewModel(
        string localPath, ImageBaseSize baseSize,
        ImageScale initialScale = ImageScale.Normal, Action<ImageScale>? promoteDefault = null)
    {
        LocalPath = localPath;
        _baseSize = baseSize;
        _scale = initialScale;
        _currentDefault = initialScale;
        _promoteDefault = promoteDefault;
    }

    /// <summary>
    /// 解決済みのローカルパス (実ファイルが無いものは呼び出し側で除外済み)。
    /// Path という名前にすると System.IO.Path を隠してしまうため LocalPath。
    /// </summary>
    public string LocalPath { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MaxDisplayWidth))]
    [NotifyPropertyChangedFor(nameof(MaxDisplayHeight))]
    [NotifyPropertyChangedFor(nameof(DecodeWidth))]
    [NotifyCanExecuteChangedFor(nameof(SetAsDefaultCommand))]
    private ImageScale _scale;

    public double MaxDisplayWidth => ImageScales.Scaled(_baseSize.MaxWidth, Scale);
    public double MaxDisplayHeight => ImageScales.Scaled(_baseSize.MaxHeight, Scale);

    /// <summary>
    /// StretchDirection=DownOnly なので、拡大にはデコード画素そのものを増やす必要がある
    /// (Stretch を変えると 400px の絵を引き伸ばしたボケた絵になり、確認用途に使えない)。
    /// </summary>
    public int DecodeWidth => ImageScales.ScaledDecodeWidth(_baseSize.DecodeWidth, Scale);

    // ユーザー操作 (SetScaleCommand) だけを override 扱いにする。Scale の public setter
    // への直接代入 (テスト等) は既定追随のままにしたいので、ここでフラグを立てる
    [RelayCommand]
    private void SetScale(ImageScale scale)
    {
        _hasOverride = true;
        Scale = scale;
    }

    /// <summary>既定倍率の変更を反映。個別変更済み (override) の画像は表示を変えない。</summary>
    public void ApplyDefault(ImageScale newDefault)
    {
        _currentDefault = newDefault;
        if (!_hasOverride)
            Scale = newDefault;   // 派生プロパティ通知 + CanExecute 更新は属性経由
        else
            SetAsDefaultCommand.NotifyCanExecuteChanged();   // Scale 不変でも既定は変わった
    }

    [RelayCommand(CanExecute = nameof(CanSetAsDefault))]
    private void SetAsDefault() => _promoteDefault?.Invoke(Scale);

    /// <summary>Mac 版と同じく、実効倍率が既定と同じときはメニューを無効化する。</summary>
    private bool CanSetAsDefault() => Scale != _currentDefault;
}
