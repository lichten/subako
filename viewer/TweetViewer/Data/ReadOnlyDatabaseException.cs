namespace TweetViewer.Data;

/// <summary>
/// 閲覧専用モード中に書込メソッドが呼ばれた (ViewerDatabase.ThrowIfReadOnly)。
/// UI 側の無効化が正しければ到達しない — 到達したらゲート漏れのバグ。
/// SQLite 自身の mode=ro 拒否 (SQLITE_READONLY) が最後の防衛線としてこの奥にある。
/// </summary>
public sealed class ReadOnlyDatabaseException : InvalidOperationException
{
    public ReadOnlyDatabaseException()
        : base("閲覧専用モードのため書き込みできません。")
    {
    }
}
