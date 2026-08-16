using System.IO;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using TweetViewer.Data;
using TweetViewer.Models;
using TweetViewer.Services;
using TweetViewer.ViewModels;

namespace TweetViewer.Tests;

/// <summary>
/// 閲覧専用モード (mode=ro&amp;immutable=1)。開けて読めること・一切書かないことを固定する。
/// Mac 版 SchemaMigrationTests.swift の readOnly 系テストと同等のケースを維持する。
/// </summary>
public sealed class ReadOnlyModeTests : IDisposable
{
    private readonly string _dataDir;

    public ReadOnlyModeTests()
    {
        _dataDir = Path.Combine(Path.GetTempPath(), "SubakoTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dataDir);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_dataDir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string DbPath => Path.Combine(_dataDir, "viewer.db");

    /// <summary>書込モードで現行版 DB を作り、正データを 1 行ずつ入れて WAL を畳む。</summary>
    private void CreateCurrentDatabaseWithData()
    {
        var setup = new ViewerDatabase(_dataDir);
        setup.EnsureCreated();
        using (var conn = setup.OpenConnection())
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO users (username, display_name, added_at)
                  VALUES ('alice', 'Alice', '2026-01-01T00:00:00Z');
                INSERT INTO tweets (tweet_id, id_int, username, created_at_utc, sort_key,
                                    tweet_type, full_text, raw_offset, raw_length)
                  VALUES ('1', 1, 'alice', '2026-01-01T00:00:00Z', 100, 0, 'hello', 0, 10);
                INSERT INTO read_state VALUES ('1', 'alice', '2026-01-02T00:00:00Z');
                INSERT INTO tags (name) VALUES ('絵師');
                """;
            cmd.ExecuteNonQuery();
        }
        setup.Checkpoint();
        // immutable で開く前に、書込モードのプール接続 (WAL を掴んでいる) を確実に手放す
        SqliteConnection.ClearAllPools();
    }

    private ViewerDatabase OpenReadOnly()
    {
        var db = new ViewerDatabase(_dataDir, readOnly: true);
        db.EnsureCreated();
        return db;
    }

    [Fact]
    public async Task 現行版DBを開けて読める()
    {
        CreateCurrentDatabaseWithData();

        var db = OpenReadOnly();
        Assert.True(db.IsReadOnly);
        var page = await new TweetRepository(db).GetPageAsync(
            ["alice"], unreadOnly: false, after: null, limit: 10);
        Assert.Single(page.Rows);
        Assert.Equal("hello", page.Rows[0].FullText);
        Assert.True(page.Rows[0].IsRead);   // read_state も読める
    }

    [Fact]
    public async Task 全書込メソッドが例外を投げる()
    {
        CreateCurrentDatabaseWithData();
        var db = OpenReadOnly();
        var tweets = new TweetRepository(db);
        var tags = new TagRepository(db);
        var users = new UserRepository(db);
        var importer = new JsonlImporter(db);

        await Assert.ThrowsAsync<ReadOnlyDatabaseException>(
            () => tweets.SetReadAsync("1", "alice", read: false));
        await Assert.ThrowsAsync<ReadOnlyDatabaseException>(() => tags.AddAsync("new"));
        await Assert.ThrowsAsync<ReadOnlyDatabaseException>(() => tags.AssignAsync("alice", 1));
        await Assert.ThrowsAsync<ReadOnlyDatabaseException>(() => tags.AssignManyAsync(["alice"], [1]));
        await Assert.ThrowsAsync<ReadOnlyDatabaseException>(() => tags.UnassignAsync("alice", 1));
        await Assert.ThrowsAsync<ReadOnlyDatabaseException>(() => tags.DeleteAsync(1));
        await Assert.ThrowsAsync<ReadOnlyDatabaseException>(() => users.AddAsync("bob"));
        await Assert.ThrowsAsync<ReadOnlyDatabaseException>(
            () => users.AddManyAsync([("bob", null)]));
        await Assert.ThrowsAsync<ReadOnlyDatabaseException>(
            () => users.RegisterExistingDataDirsAsync());
        await Assert.ThrowsAsync<ReadOnlyDatabaseException>(
            () => users.RegisterExistingSearchDirsAsync());
        await Assert.ThrowsAsync<ReadOnlyDatabaseException>(() => users.DeleteArchiveAsync("alice"));
        await Assert.ThrowsAsync<ReadOnlyDatabaseException>(() => importer.ImportUserAsync("alice"));
        await Assert.ThrowsAsync<ReadOnlyDatabaseException>(() => importer.RebuildUserAsync("alice"));

        // Checkpoint は throw せず no-op
        db.Checkpoint();
    }

    [Fact]
    public void 旧版DBは閲覧専用では開けない()
    {
        // v4 相当: 現行 DDL で作ってから版だけ下げる (RO は版完全一致のみ許す仕様の検証なので
        // テーブル定義の細部は問わない)
        var setup = new ViewerDatabase(_dataDir);
        setup.EnsureCreated();
        using (var conn = setup.OpenConnection())
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE schema_meta SET value = '4' WHERE key = 'schema_version'";
            cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();

        var db = new ViewerDatabase(_dataDir, readOnly: true);
        var ex = Assert.Throws<ReadOnlyNeedsMigrationException>(() => db.EnsureCreated());
        Assert.Equal(4, ex.StoredVersion);
        Assert.Equal(ViewerDatabase.SchemaVersion, ex.SupportedVersion);
    }

    [Fact]
    public void DBが無いフォルダは閲覧専用では開けない()
    {
        var db = new ViewerDatabase(_dataDir, readOnly: true);
        var ex = Assert.Throws<ReadOnlyNeedsMigrationException>(() => db.EnsureCreated());
        Assert.Equal(0, ex.StoredVersion);
    }

    [Fact]
    public void 未来版DBは閲覧専用でも拒否される()
    {
        using (var conn = new SqliteConnection($"Data Source={DbPath}"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"""
                CREATE TABLE schema_meta (key TEXT PRIMARY KEY, value TEXT NOT NULL);
                INSERT INTO schema_meta VALUES ('schema_version', '{ViewerDatabase.SchemaVersion + 1}');
                """;
            cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();

        var db = new ViewerDatabase(_dataDir, readOnly: true);
        var ex = Assert.Throws<SchemaTooNewException>(() => db.EnsureCreated());
        Assert.Equal(ViewerDatabase.SchemaVersion + 1, ex.StoredVersion);
    }

    [Fact]
    public async Task 閲覧専用で開いてもDBファイルは一切変わらない()
    {
        CreateCurrentDatabaseWithData();
        var bytesBefore = SHA256.HashData(File.ReadAllBytes(DbPath));
        var mtimeBefore = File.GetLastWriteTimeUtc(DbPath);

        var db = OpenReadOnly();
        _ = await new TweetRepository(db).GetPageAsync(
            ["alice"], unreadOnly: false, after: null, limit: 10);
        db.Checkpoint();
        SqliteConnection.ClearAllPools();

        // immutable=1 の実効確認: 本体不変 + WAL/共有メモリを作らない
        Assert.Equal(bytesBefore, SHA256.HashData(File.ReadAllBytes(DbPath)));
        Assert.Equal(mtimeBefore, File.GetLastWriteTimeUtc(DbPath));
        Assert.False(File.Exists(DbPath + "-wal"));
        Assert.False(File.Exists(DbPath + "-shm"));
    }

    [Fact]
    public async Task ReadMarkQueueは何も書かない()
    {
        CreateCurrentDatabaseWithData();
        var db = OpenReadOnly();

        await using (var queue = new ReadMarkQueue(db))
        {
            queue.Enqueue("1", "alice");
            await queue.FlushAsync();
        }   // DisposeAsync (最終フラッシュ) も throw しない

        using var conn = db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM read_state";
        Assert.Equal(1L, cmd.ExecuteScalar());   // 元の 1 行のまま増えていない
    }

    [Fact]
    public async Task スクロール既読は楽観更新ごと止まる()
    {
        CreateCurrentDatabaseWithData();
        var db = OpenReadOnly();
        await using var queue = new ReadMarkQueue(db);
        var list = new TweetListViewModel(db, new TweetRepository(db), queue, new IconCache(_dataDir));
        var row = new TweetRow
        {
            TweetId = "2",
            IdInt = 2,
            Username = "alice",
            CreatedAtUtc = "2026-01-03T00:00:00Z",
            SortKey = 200,
            Type = TweetType.Tweet,
            FullText = "unread",
            IsRead = false,
        };
        var item = new TweetItemViewModel(list, row, [], [], _dataDir, "Alice", null,
            new IconCache(_dataDir), new IconCache(_dataDir, "thumbnails"));

        list.MarkSeen(item);

        // 楽観 UI 更新の前に抜けるので、UI 上も未読のまま (Mac 版と同じ)
        Assert.False(item.IsRead);
    }
}
