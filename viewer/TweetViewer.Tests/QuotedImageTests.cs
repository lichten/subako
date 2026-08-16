using System.IO;
using TweetViewer.Data;
using TweetViewer.Models;
using TweetViewer.Services;
using TweetViewer.ViewModels;

namespace TweetViewer.Tests;

/// <summary>引用先画像を引用ブロックへ出し分ける VM の振り分けテスト。</summary>
public sealed class QuotedImageTests : IAsyncDisposable
{
    private readonly string _dataDir;
    private readonly ViewerDatabase _db;
    private readonly ReadMarkQueue _readQueue;

    public QuotedImageTests()
    {
        _dataDir = Path.Combine(Path.GetTempPath(), "SubakoTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dataDir);
        _db = new ViewerDatabase(_dataDir);
        _db.EnsureCreated();
        _readQueue = new ReadMarkQueue(_db);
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

    /// <summary>ResolveImages は実ファイルが無い行を捨てるので、ダミーを置いておく。</summary>
    private void PlaceImage(string tweetId, int index, string ext = "jpg")
    {
        File.WriteAllBytes(Path.Combine(_dataDir, $"{tweetId}_{index}.{ext}"), [0]);
    }

    private TweetItemViewModel CreateItem(IReadOnlyList<TweetMediaRow> media, TweetRow row)
    {
        var list = new TweetListViewModel(
            _db, new TweetRepository(_db), _readQueue, new IconCache(_dataDir));
        // imagesDir にテンポラリ dir をそのまま使う (PlaceImage の配置先と一致させる)
        return new TweetItemViewModel(list, row, media, [], _dataDir, "owner", null,
            new IconCache(_dataDir), new IconCache(_dataDir, "thumbnails"));
    }

    private static TweetRow QuoteRow(string tweetId, string? quotedText) => new()
    {
        TweetId = tweetId,
        IdInt = long.Parse(tweetId),
        Username = "alice",
        AuthorUsername = "alice",
        CreatedAtUtc = "2026-07-21T20:23:54+00:00",
        SortKey = 1,
        Type = TweetType.Quote,
        FullText = "outer",
        QuotedUsername = "bob",
        QuotedText = quotedText,
    };

    [Fact]
    public void OwnAndRetweetedGoToBody_QuotedGoesToQuoteBlock()
    {
        PlaceImage("100", 1);
        PlaceImage("100", 2);
        PlaceImage("100", 3);
        var media = new[]
        {
            new TweetMediaRow("100", 1, "https://pbs.twimg.com/media/A.jpg", "jpg", MediaOrigin.Own),
            new TweetMediaRow("100", 2, "https://pbs.twimg.com/media/B.jpg", "jpg", MediaOrigin.Quoted),
            new TweetMediaRow("100", 3, "https://pbs.twimg.com/media/C.jpg", "jpg", MediaOrigin.Retweeted),
        };
        var vm = CreateItem(media, QuoteRow("100", "引用本文"));

        Assert.Equal(2, vm.Images.Count);               // Own + Retweeted
        Assert.EndsWith("100_1.jpg", vm.Images[0].LocalPath);
        Assert.EndsWith("100_3.jpg", vm.Images[1].LocalPath);
        Assert.True(vm.HasImages);

        Assert.Single(vm.QuotedImages);                 // Quoted のみ
        Assert.EndsWith("100_2.jpg", vm.QuotedImages[0].LocalPath);
        Assert.True(vm.HasQuotedImages);
    }

    [Fact]
    public void QuoteBlockShownWhenOnlyImageAndNoText()
    {
        PlaceImage("101", 1);
        var media = new[]
        {
            new TweetMediaRow("101", 1, "https://pbs.twimg.com/media/D.jpg", "jpg", MediaOrigin.Quoted),
        };
        // 引用先が画像だけで本文が空でも引用ブロックを出す
        var vm = CreateItem(media, QuoteRow("101", null));
        Assert.True(vm.HasQuotedImages);
        Assert.True(vm.HasQuote);
        Assert.Empty(vm.Images);
        Assert.False(vm.HasImages);
    }

    [Fact]
    public void 既定倍率は本文と引用先の両方の初期値になる()
    {
        // ctor 引数の伝播 (TweetItemViewModel → ResolveImages → TweetImageViewModel) の配線ロック
        PlaceImage("105", 1);
        PlaceImage("105", 2);
        var media = new[]
        {
            new TweetMediaRow("105", 1, "https://pbs.twimg.com/media/I.jpg", "jpg", MediaOrigin.Own),
            new TweetMediaRow("105", 2, "https://pbs.twimg.com/media/J.jpg", "jpg", MediaOrigin.Quoted),
        };
        var list = new TweetListViewModel(
            _db, new TweetRepository(_db), _readQueue, new IconCache(_dataDir));
        var vm = new TweetItemViewModel(list, QuoteRow("105", "引用本文"), media, [], _dataDir,
            "owner", null, new IconCache(_dataDir), new IconCache(_dataDir, "thumbnails"),
            defaultImageScale: ImageScale.Double);

        Assert.Equal(ImageScale.Double, vm.Images[0].Scale);
        Assert.Equal(800, vm.Images[0].MaxDisplayWidth);          // Body 400 × 2
        Assert.Equal(ImageScale.Double, vm.QuotedImages[0].Scale);
        Assert.Equal(520, vm.QuotedImages[0].MaxDisplayWidth);    // Quoted 260 × 2
    }

    [Fact]
    public void SetDefaultImageScale_は表示中の画像へ反映され_個別変更は保護される()
    {
        PlaceImage("106", 1);
        PlaceImage("106", 2);
        var media = new[]
        {
            new TweetMediaRow("106", 1, "https://pbs.twimg.com/media/K.jpg", "jpg", MediaOrigin.Own),
            new TweetMediaRow("106", 2, "https://pbs.twimg.com/media/L.jpg", "jpg", MediaOrigin.Quoted),
        };
        var list = new TweetListViewModel(
            _db, new TweetRepository(_db), _readQueue, new IconCache(_dataDir));
        var vm = new TweetItemViewModel(list, QuoteRow("106", "引用本文"), media, [], _dataDir,
            "owner", null, new IconCache(_dataDir), new IconCache(_dataDir, "thumbnails"));
        list.Items.Add(vm);
        vm.QuotedImages[0].SetScaleCommand.Execute(ImageScale.Quadruple);   // 個別変更

        // ×1 のまま (実効 == 既定) では既定化メニューは無効
        Assert.False(vm.Images[0].SetAsDefaultCommand.CanExecute(null));

        vm.Images[0].SetScaleCommand.Execute(ImageScale.Double);
        vm.Images[0].SetAsDefaultCommand.Execute(null);   // 「このサイズを既定にする」

        Assert.Equal(ImageScale.Double, list.DefaultImageScale);
        Assert.Equal(ImageScale.Double, vm.Images[0].Scale);
        Assert.Equal(ImageScale.Quadruple, vm.QuotedImages[0].Scale);   // 個別変更済みは不変
    }

    [Fact]
    public void 本文と引用先で基準サイズが違う()
    {
        // 基準サイズの取り違えは XAML でしか観測できなくなるため、ここで固定する
        PlaceImage("104", 1);
        PlaceImage("104", 2);
        var media = new[]
        {
            new TweetMediaRow("104", 1, "https://pbs.twimg.com/media/G.jpg", "jpg", MediaOrigin.Own),
            new TweetMediaRow("104", 2, "https://pbs.twimg.com/media/H.jpg", "jpg", MediaOrigin.Quoted),
        };
        var vm = CreateItem(media, QuoteRow("104", "引用本文"));

        Assert.Equal(400, vm.Images[0].MaxDisplayWidth);         // ImageBaseSize.Body
        Assert.Equal(260, vm.QuotedImages[0].MaxDisplayWidth);   // ImageBaseSize.Quoted
    }

    [Fact]
    public void NoQuotedMediaLeavesQuoteBlockTextOnly()
    {
        PlaceImage("102", 1);
        var media = new[]
        {
            new TweetMediaRow("102", 1, "https://pbs.twimg.com/media/E.jpg", "jpg", MediaOrigin.Own),
        };
        var vm = CreateItem(media, QuoteRow("102", "テキストのみ"));
        Assert.Single(vm.Images);
        Assert.Empty(vm.QuotedImages);
        Assert.False(vm.HasQuotedImages);
        Assert.True(vm.HasQuote);
    }

    [Fact]
    public void MissingLocalFileIsDropped()
    {
        // ファイルを置かない → 画像なし扱い (ダウンロード失敗に耐える既存挙動)
        var media = new[]
        {
            new TweetMediaRow("103", 1, "https://pbs.twimg.com/media/F.jpg", "jpg", MediaOrigin.Quoted),
        };
        var vm = CreateItem(media, QuoteRow("103", "本文あり"));
        Assert.Empty(vm.QuotedImages);
        Assert.False(vm.HasQuotedImages);
        Assert.True(vm.HasQuote);   // テキストがあるのでブロック自体は出る
    }
}
