using System.IO;
using System.Text;
using TweetViewer.Data;
using TweetViewer.Models;
using TweetViewer.Services;
using TweetViewer.ViewModels;

namespace TweetViewer.Tests;

/// <summary>
/// ページ読込失敗時のリカバリ (viewer-features.md §5.6)。失敗しても HasMore・カーソルを
/// 保ったまま LoadError が立ち、再試行・リセットで復帰できることを固定する。
/// </summary>
public sealed class LoadErrorRecoveryTests : IAsyncDisposable
{
    private readonly string _dataDir;
    private readonly ViewerDatabase _db;
    private readonly ReadMarkQueue _readQueue;
    private readonly FailingTweetRepository _repo;

    public LoadErrorRecoveryTests()
    {
        _dataDir = Path.Combine(Path.GetTempPath(), "SubakoTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dataDir);
        _db = new ViewerDatabase(_dataDir);
        _db.EnsureCreated();
        _readQueue = new ReadMarkQueue(_db);
        _repo = new FailingTweetRepository(_db);
    }

    public async ValueTask DisposeAsync()
    {
        await _readQueue.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_dataDir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>読取メソッドを差し替えて失敗を注入する (Gate は世代ガードテスト用の保留)。</summary>
    private sealed class FailingTweetRepository(ViewerDatabase db) : TweetRepository(db)
    {
        public bool FailPage;
        public bool FailMedia;
        public TaskCompletionSource? Gate;

        public override async Task<TweetPage> GetPageAsync(
            IReadOnlyList<string> usernames, bool unreadOnly, (long SortKey, long IdInt)? after,
            int limit, DateRangeFilter? range = null, bool ascending = false,
            CancellationToken ct = default)
        {
            var fail = FailPage;   // Gate 解放までに状態が変わっても呼び出し時点の指示に従う
            if (Gate is { } gate)
                await gate.Task;
            if (fail)
                throw new IOException("注入した読込失敗");
            return await base.GetPageAsync(usernames, unreadOnly, after, limit, range, ascending, ct);
        }

        public override async Task<List<MediaPageRow>> GetMediaPageAsync(
            IReadOnlyList<string> usernames, (long SortKey, long IdInt, int Idx)? after, int limit,
            DateRangeFilter? range = null, bool ascending = false, CancellationToken ct = default)
        {
            if (FailMedia)
                throw new IOException("注入した読込失敗");
            return await base.GetMediaPageAsync(usernames, after, limit, range, ascending, ct);
        }
    }

    // 2026-07-25 は土曜 (曜日が合わないと日付が落ちて sort_key=0 になる — AscendingOrderTests 参照)。
    // id から分・秒を割り当てて sort_key を一意にする (201 件のページングテスト用)
    private static string TweetLine(long id, string? photo = null)
    {
        var entities = photo is null
            ? ""
            : $$""","entities":[{"type":"photo","link":"{{photo}}","preview":""}]""";
        return $$"""{"id":"{{id}}","created_at":"Sat Jul 25 20:{{id % 60:00}}:{{id / 60 % 60:00}} +0000 2026","full_text":"tweet {{id}}","user":{"username":"alice"}{{entities}}}""";
    }

    private async Task ImportAsync(int count, bool withPhotos = false)
    {
        await new UserRepository(_db).AddAsync("alice");
        var lines = Enumerable.Range(1, count)
            .Select(i => TweetLine(i, withPhotos ? $"https://pbs.twimg.com/media/F{i}.jpg" : null));
        File.AppendAllText(_db.JsonlPath("alice"),
            string.Join("", lines.Select(l => l + "\n")), new UTF8Encoding(false));
        await new JsonlImporter(_db).ImportUserAsync("alice");
    }

    private TweetListViewModel CreateList() =>
        new(_db, _repo, _readQueue, new IconCache(_dataDir));

    private static readonly IReadOnlyList<ArchiveInfo> Alice = [new ArchiveInfo("alice", "Alice", null)];

    // MARK: タイムライン

    [Fact]
    public async Task 失敗してもページングを止めない不変条件()
    {
        await ImportAsync(3);
        var vm = CreateList();
        var failures = new List<Exception>();
        vm.LoadFailed += failures.Add;
        _repo.FailPage = true;

        var range = new DateRangeFilter(0, long.MaxValue);
        await vm.ResetAsync(Alice, unreadOnly: false, range);

        Assert.NotNull(vm.LoadError);
        Assert.True(vm.HasLoadError);
        Assert.True(vm.HasMore);                 // 失敗で HasMore を落とさない (再試行可能)
        Assert.Empty(vm.Items);
        Assert.False(vm.ShowEmptyNotice);        // 失敗中に「ありません」と言い切らない
        Assert.Single(failures);
    }

    [Fact]
    public async Task 再試行で復帰する()
    {
        await ImportAsync(3);
        var vm = CreateList();
        _repo.FailPage = true;
        await vm.ResetAsync(Alice, unreadOnly: false, dateRange: null);
        Assert.NotNull(vm.LoadError);

        _repo.FailPage = false;
        await vm.LoadMoreCommand.ExecuteAsync(null);   // バナーの「再試行」と同じ経路

        Assert.Null(vm.LoadError);
        Assert.Equal(3, vm.Items.Count);
    }

    [Fact]
    public async Task 二ページ目の失敗でカーソルが温存される()
    {
        await ImportAsync(201);   // PageSize (200) + 1
        var vm = CreateList();
        await vm.ResetAsync(Alice, unreadOnly: false, dateRange: null);
        Assert.Equal(200, vm.Items.Count);
        Assert.True(vm.HasMore);

        _repo.FailPage = true;
        await vm.LoadMoreCommand.ExecuteAsync(null);
        Assert.NotNull(vm.LoadError);
        Assert.Equal(200, vm.Items.Count);   // 失敗ページは積まれない

        _repo.FailPage = false;
        await vm.LoadMoreCommand.ExecuteAsync(null);

        // カーソルが温存されているので、201 件目が重複なくちょうど 1 件載る
        Assert.Null(vm.LoadError);
        Assert.Equal(201, vm.Items.Count);
        Assert.Equal(201, vm.Items.Select(i => i.TweetId).Distinct().Count());
    }

    [Fact]
    public async Task リセットでエラーが消える()
    {
        await ImportAsync(3);
        var vm = CreateList();
        _repo.FailPage = true;
        await vm.ResetAsync(Alice, unreadOnly: false, dateRange: null);
        Assert.NotNull(vm.LoadError);

        _repo.FailPage = false;
        await vm.ResetAsync(Alice, unreadOnly: false, dateRange: null);

        Assert.Null(vm.LoadError);
        Assert.Equal(3, vm.Items.Count);
    }

    [Fact]
    public async Task 旧世代の失敗を新しい表示に出さない()
    {
        await ImportAsync(3);
        var vm = CreateList();
        var failures = new List<Exception>();
        vm.LoadFailed += failures.Add;

        // 1 回目のロードを Gate で保留したまま失敗する運命にしておく
        // (GetPageAsync は呼び出し時点の FailPage を捕捉する)
        _repo.FailPage = true;
        var gate = new TaskCompletionSource();
        _repo.Gate = gate;
        var staleReset = vm.ResetAsync(Alice, unreadOnly: false, dateRange: null);

        // 保留中に新しいリセット (成功する) を開始・完了させる
        _repo.FailPage = false;
        _repo.Gate = null;
        await vm.ResetAsync(Alice, unreadOnly: false, dateRange: null);
        Assert.Equal(3, vm.Items.Count);

        // 旧世代を解放して失敗させても、新しい表示にエラーは出ない (catch の世代ガード)
        gate.SetResult();
        await staleReset;

        Assert.Null(vm.LoadError);
        Assert.Empty(failures);
        Assert.Equal(3, vm.Items.Count);
    }

    // MARK: メディアグリッド

    private MediaGridViewModel CreateGrid() => new(_db, _repo);

    [Fact]
    public async Task メディア側も失敗で止めない()
    {
        await ImportAsync(4, withPhotos: true);
        var vm = CreateGrid();
        var failures = new List<Exception>();
        vm.LoadFailed += failures.Add;
        _repo.FailMedia = true;

        await vm.ResetAsync(["alice"], dateRange: new DateRangeFilter(0, long.MaxValue));

        Assert.NotNull(vm.LoadError);
        Assert.True(vm.HasMore);
        Assert.Empty(vm.Rows);
        Assert.Empty(vm.FlatItems);
        Assert.False(vm.ShowEmptyNotice);
        Assert.Single(failures);
    }

    [Fact]
    public async Task メディア側は再試行後も行の詰めが正しい()
    {
        await ImportAsync(4, withPhotos: true);
        var vm = CreateGrid();
        _repo.FailMedia = true;
        await vm.ResetAsync(["alice"], dateRange: null);
        Assert.NotNull(vm.LoadError);

        _repo.FailMedia = false;
        await vm.LoadMoreCommand.ExecuteAsync(null);

        Assert.Null(vm.LoadError);
        Assert.Equal(4, vm.FlatItems.Count);
        Assert.Equal(2, vm.Rows.Count);            // 3 + 1 の 2 行
        Assert.Equal(3, vm.Rows[0].Cells.Count);
        Assert.Single(vm.Rows[1].Cells);
    }

    [Fact]
    public async Task メディア側もリセットでエラーが消える()
    {
        await ImportAsync(4, withPhotos: true);
        var vm = CreateGrid();
        _repo.FailMedia = true;
        await vm.ResetAsync(["alice"], dateRange: null);
        Assert.NotNull(vm.LoadError);

        _repo.FailMedia = false;
        await vm.ResetAsync(["alice"], dateRange: null);

        Assert.Null(vm.LoadError);
        Assert.Equal(4, vm.FlatItems.Count);
    }
}
