namespace TweetViewer.Data;

/// <summary>
/// 閲覧専用モードで開いた viewer.db の schema_version が古い (または DB 未作成)。
/// 閲覧専用では DDL・マイグレーションを実行できないため、版が完全一致の DB しか
/// 開けない (Mac 版 ViewerDatabaseError.readOnlyNeedsMigration と共通仕様)。
/// SchemaTooNewException と同じく専用型でクラッシュダイアログを避ける。
/// </summary>
public sealed class ReadOnlyNeedsMigrationException : Exception
{
    public int StoredVersion { get; }
    public int SupportedVersion { get; }

    public ReadOnlyNeedsMigrationException(int storedVersion, int supportedVersion)
        : base(storedVersion == 0
            ? "viewer.db がまだ作成されていないか古い形式です。閲覧専用モードでは" +
              "作成・更新できないため、設定で閲覧専用モードを解除して一度起動してください。"
            : $"viewer.db のスキーマバージョン {storedVersion} は古い形式です" +
              $" (このアプリは v{supportedVersion})。閲覧専用モードでは更新できないため、" +
              "設定で閲覧専用モードを解除して一度起動してください。")
    {
        StoredVersion = storedVersion;
        SupportedVersion = supportedVersion;
    }
}
