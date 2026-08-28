using System.Reflection;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.HomeScreenSections.Configuration;
using Jellyfin.Plugin.HomeScreenSections.HomeScreen.Sections;
using Jellyfin.Plugin.HomeScreenSections.JellyfinVersionSpecific;
using Jellyfin.Plugin.HomeScreenSections.Library;
using Jellyfin.Plugin.HomeScreenSections.Model.Dto;
using Jellyfin.Plugin.HomeScreenSections.Tests.Support;
using MediaBrowser.Controller.Collections;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;
using Moq;
using Moq.Protected;

namespace Jellyfin.Plugin.HomeScreenSections.Tests.HomeScreen.Sections;

public class GenreSectionTests
{
    private readonly Mock<IUserManager> _userManager = new();
    private readonly Mock<ILibraryManager> _libraryManager = new();
    private readonly Mock<ICollectionManager> _collectionManager = new();
    private readonly Mock<IUserDataManager> _userDataManager = new();
    private readonly Mock<IDtoService> _dtoService = new();
    private readonly Mock<IUserViewManager> _userViewManager = new();

    public GenreSectionTests()
    {
        // v12's FilterToUserPermitted consults GetItemsResult for collection folders; an empty
        // result keeps the folder's own ItemId.
        _libraryManager
            .Setup(manager => manager.GetItemsResult(It.IsAny<InternalItemsQuery>()))
            .Returns(new QueryResult<BaseItem>([]));
    }

    private GenreSection MakeSection()
    {
        return new GenreSection(
            _userManager.Object,
            _libraryManager.Object,
            new CollectionManagerProxy(_collectionManager.Object),
            _userDataManager.Object,
            _dtoService.Object,
            _userViewManager.Object
        );
    }

    [Fact]
    public void Section_metadata_exposes_genre_defaults()
    {
        GenreSection section = MakeSection();

        Assert.Equal("Genre", section.Section);
        Assert.Equal("Genre", section.DisplayText);
        Assert.Equal(5, section.Limit);
        // v12 links the section title to the genre item via OriginalPayload.
        Assert.Equal("originalpayload", section.Route);
    }

    [Fact]
    public void GetInfo_reports_landscape_and_hide_watched_support()
    {
        GenreSection section = MakeSection();

        HomeScreenSectionInfo info = section.GetInfo();

        Assert.Equal(SectionViewMode.Landscape, info.ViewMode);
        Assert.True(info.AllowHideWatched);
        Assert.Equal(5, info.Limit);
    }

    [Fact]
    public void GetResults_without_additional_data_returns_empty()
    {
        GenreSection section = MakeSection();

        QueryResult<BaseItemDto> result = section.GetResults(new HomeScreenSectionPayload(), new FakeQueryCollection());

        Assert.Empty(result.Items);
    }

    [Fact]
    public void CreateInstances_throws_when_user_missing()
    {
        GenreSection section = MakeSection();

        Assert.Throws<InvalidOperationException>(() => section.CreateInstances(null, 1).ToList());
        Assert.Throws<InvalidOperationException>(() => section.CreateInstances(Guid.Empty, 1).ToList());
    }

    [Fact]
    public void CreateInstances_yields_nothing_when_user_has_no_movie_libraries()
    {
        Guid userId = Guid.NewGuid();
        User user = new("GenreViewer", "AuthProvider", "PasswordResetProvider");
        _userManager.Setup(manager => manager.GetUserById(userId)).Returns(user);
        _libraryManager.Setup(manager => manager.GetVirtualFolders()).Returns([]);

        GenreSection section = MakeSection();

        Assert.Empty(section.CreateInstances(userId, 3));
    }

    [Fact]
    public void CombineGenreScores_unions_keys_and_sums_scores()
    {
        Dictionary<string, int> playCount = new(StringComparer.Ordinal) { ["Action"] = 10, ["Drama"] = 5 };
        Dictionary<string, int> recent = new(StringComparer.Ordinal) { ["Action"] = 4, ["Comedy"] = 2 };
        Dictionary<string, int> liked = new(StringComparer.Ordinal) { ["Drama"] = 1 };

        (string Genre, int Score)[] combined = ((string Genre, int Score)[])
            InvokeGenreStatic("CombineGenreScores", playCount, recent, liked)!;

        Dictionary<string, int> byGenre = combined.ToDictionary(x => x.Genre, x => x.Score, StringComparer.Ordinal);
        Assert.Equal(14, byGenre["Action"]);
        Assert.Equal(6, byGenre["Drama"]);
        Assert.Equal(2, byGenre["Comedy"]);
        Assert.Equal(3, combined.Length);
    }

    [Fact]
    public void BuildPlayCountScores_sums_play_counts_per_genre()
    {
        Movie actionMovie = new Movie { Id = Guid.NewGuid(), Genres = ["Action", "Thriller"] };
        Movie dramaMovie = new Movie { Id = Guid.NewGuid(), Genres = ["Drama"] };

        Dictionary<Guid, UserItemData?> userDataCache = new()
        {
            [actionMovie.Id] = new UserItemData { Key = "a", PlayCount = 3 },
            [dramaMovie.Id] = new UserItemData { Key = "d", PlayCount = 2 },
        };

        Dictionary<string, int> scores =
            (Dictionary<string, int>)
                InvokeGenreStatic(
                    "BuildPlayCountScores",
                    new List<Movie> { actionMovie, dramaMovie },
                    userDataCache,
                    10
                )!;

        Assert.Equal(30, scores["Action"]);
        Assert.Equal(30, scores["Thriller"]);
        Assert.Equal(20, scores["Drama"]);
    }

    [Fact]
    public void BuildRecentlyWatchedScores_only_counts_movies_played_within_cutoff()
    {
        Movie recent = new Movie { Id = Guid.NewGuid(), Genres = ["Sci-Fi"] };
        Movie old = new Movie { Id = Guid.NewGuid(), Genres = ["Horror"] };
        Movie unknown = new Movie { Id = Guid.NewGuid(), Genres = ["Mystery"] };

        Dictionary<Guid, UserItemData?> userDataCache = new()
        {
            [recent.Id] = new UserItemData { Key = "r", LastPlayedDate = DateTime.Now },
            [old.Id] = new UserItemData { Key = "o", LastPlayedDate = DateTime.Today.Subtract(TimeSpan.FromDays(30)) },
            [unknown.Id] = null,
        };

        Dictionary<string, int> scores =
            (Dictionary<string, int>)
                InvokeGenreStatic(
                    "BuildRecentlyWatchedScores",
                    new List<Movie> { recent, old, unknown },
                    userDataCache,
                    5
                )!;

        Assert.Equal(5, scores["Sci-Fi"]);
        Assert.False(scores.ContainsKey("Horror"));
        Assert.False(scores.ContainsKey("Mystery"));
    }

    [Fact]
    public void SelectGenreByWeight_returns_the_only_scored_genre()
    {
        (string Genre, int Score)[] scores = [("Action", 100)];
        (string Genre, int Score)[] available = [("Action", 100)];

        string? selected = (string?)InvokeGenreStatic("SelectGenreByWeight", scores, available, new Random(1));

        Assert.Equal("Action", selected);
    }

    [Fact]
    public void SelectGenreByWeight_falls_back_to_uniform_pick_when_all_scores_zero()
    {
        (string Genre, int Score)[] scores = [("A", 0), ("B", 0)];
        (string Genre, int Score)[] available = [("A", 0), ("B", 0)];

        string? selected = (string?)InvokeGenreStatic("SelectGenreByWeight", scores, available, new Random(42));

        Assert.Contains(selected, s_twoGenres, StringComparer.Ordinal);
    }

    [Fact]
    public void PickWeightedGenres_yields_genres_from_the_input_set()
    {
        (string Genre, int Score)[] scores = [("A", 10), ("B", 20), ("C", 30)];

        List<string> picked = InvokePickWeightedGenres(scores, 2);

        // The picker is seeded from the clock and may repeat genres, so assert the stable
        // invariants: at least one pick, never more than requested, and only known genres.
        Assert.InRange(picked.Count, 1, 2);
        Assert.All(picked, g => Assert.Contains(g, s_threeGenres, StringComparer.Ordinal));
    }

    [Fact]
    public void PickWeightedGenres_stops_at_requested_instance_count()
    {
        (string Genre, int Score)[] scores = [("A", 10), ("B", 20)];

        List<string> picked = InvokePickWeightedGenres(scores, 5);

        Assert.InRange(picked.Count, 1, 5);
        Assert.All(picked, g => Assert.Contains(g, s_twoGenres, StringComparer.Ordinal));
    }

    private static VirtualFolderInfo MoviesFolder(Guid id)
    {
        return new VirtualFolderInfo
        {
            Name = "Movies",
            ItemId = id.ToString(),
            CollectionType = CollectionTypeOptions.movies,
            Locations = ["/media/movies"],
        };
    }

    private void SetupMovieFolderPipeline(Guid folderId, Mock<Folder> folder)
    {
        _libraryManager.Setup(manager => manager.GetVirtualFolders()).Returns([MoviesFolder(folderId)]);
        _libraryManager
            .Setup(manager => manager.GetItemList(It.IsAny<InternalItemsQuery>()))
            .Returns(
                (InternalItemsQuery query) =>
                    query.ItemIds != null && query.ItemIds.Contains(folderId)
                        ? new BaseItem[]
                        {
                            new Movie { Id = folderId, Name = "Movies" },
                        }
                        : []
            );
        _libraryManager.Setup(manager => manager.GetParentItem(folderId, It.IsAny<Guid?>())).Returns(folder.Object);
    }

    [Fact]
    public void GetResults_returns_movies_matching_the_genre()
    {
        Guid userId = Guid.NewGuid();
        User user = new("GenreFan", "AuthProvider", "PasswordResetProvider");
        _userManager.Setup(manager => manager.GetUserById(userId)).Returns(user);

        Guid folderId = Guid.NewGuid();
        Movie first = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "First Action Movie",
            Genres = ["Action"],
        };
        Movie second = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Second Action Movie",
            Genres = ["Action"],
        };

        Mock<Folder> folder = new();
        folder
            .Protected()
            .Setup<QueryResult<BaseItem>>("GetItemsInternal", ItExpr.IsAny<InternalItemsQuery>())
            .Returns(new QueryResult<BaseItem>([first, second]));
        SetupMovieFolderPipeline(folderId, folder);

        Genre genre = new Genre { Id = Guid.NewGuid(), Name = "Action" };
        _libraryManager.Setup(manager => manager.GetGenre("Action")).Returns(genre);
        TestDtos.StubPassthrough(_dtoService);

        QueryResult<BaseItemDto> result = MakeSection()
            .GetResults(
                new HomeScreenSectionPayload { UserId = userId, AdditionalData = "Action" },
                new FakeQueryCollection()
            );

        Assert.Equal(
            ["First Action Movie", "Second Action Movie"],
            result.Items.Select(x => x.Name).Order(StringComparer.Ordinal).ToArray()
        );
    }

    [Fact]
    public void CreateInstances_builds_sections_from_played_and_liked_movies()
    {
        Guid userId = Guid.NewGuid();
        User user = new("GenreFan", "AuthProvider", "PasswordResetProvider");
        _userManager.Setup(manager => manager.GetUserById(userId)).Returns(user);

        Guid folderId = Guid.NewGuid();
        Movie playedMovie = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Played",
            Genres = ["Action"],
        };
        Movie likedMovie = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Liked",
            Genres = ["Comedy"],
        };

        // Register the catch-all first; Moq honours the most recently registered matching
        // setup, so the query-specific stubs below win for their queries.
        Mock<Folder> folder = new();
        folder
            .Protected()
            .Setup<QueryResult<BaseItem>>("GetItemsInternal", ItExpr.IsAny<InternalItemsQuery>())
            .Returns(new QueryResult<BaseItem>([]));
        folder
            .Protected()
            .Setup<QueryResult<BaseItem>>(
                "GetItemsInternal",
                ItExpr.Is<InternalItemsQuery>(query => query.IsPlayed == true)
            )
            .Returns(new QueryResult<BaseItem>([playedMovie]));
        folder
            .Protected()
            .Setup<QueryResult<BaseItem>>(
                "GetItemsInternal",
                ItExpr.Is<InternalItemsQuery>(query => query.IsFavoriteOrLiked == true)
            )
            .Returns(new QueryResult<BaseItem>([likedMovie]));
        SetupMovieFolderPipeline(folderId, folder);

        _userDataManager
            .Setup(manager => manager.GetUserData(user, It.IsAny<BaseItem>()))
            .Returns(
                (User _, BaseItem item) =>
                    new UserItemData
                    {
                        Key = item.Id.ToString("N"),
                        PlayCount = 3,
                        LastPlayedDate = DateTime.Now,
                    }
            );

        _libraryManager
            .Setup(manager => manager.GetGenre(It.IsAny<string>()))
            .Returns((string name) => new Genre { Id = Guid.NewGuid(), Name = name });
        TestDtos.StubSinglePassthrough(_dtoService);

        List<IHomeScreenSection> instances = [.. MakeSection().CreateInstances(userId, 2)];

        Assert.Equal(2, instances.Count);
        string?[] genres = instances
            .Select(x => Assert.IsType<GenreSection>(x).AdditionalData)
            .Order(StringComparer.Ordinal)
            .ToArray();
        // The picker is seeded from the clock, and until the duplicate-genre fix from the
        // fix/unique-genre-sections branch lands, a high-weight genre can be drawn twice.
        // Assert the candidate set instead of an exact distribution.
        Assert.All(genres, genre => Assert.Contains(genre, s_expectedGenres, StringComparer.Ordinal));
        Assert.All(
            instances,
            instance =>
            {
                GenreSection genreSection = (GenreSection)instance;
                Assert.EndsWith(" Movies", genreSection.DisplayText, StringComparison.Ordinal);
                Assert.NotNull(genreSection.OriginalPayload);
                Assert.NotNull(genreSection.TranslationMetadata);
                Assert.Equal(genreSection.AdditionalData, genreSection.TranslationMetadata!.AdditionalContent);
            }
        );
    }

    private static readonly string[] s_twoGenres = ["A", "B"];
    private static readonly string[] s_threeGenres = ["A", "B", "C"];
    private static readonly string?[] s_expectedGenres = ["Action", "Comedy"];

    private static object? InvokeGenreStatic(string name, params object?[] args)
    {
        MethodInfo method =
            typeof(GenreSection).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException($"Private static '{name}' not found on {nameof(GenreSection)}.");
        return method.Invoke(null, args);
    }

    private static List<string> InvokePickWeightedGenres((string Genre, int Score)[] scores, int instanceCount)
    {
        object? enumerable = InvokeGenreStatic("PickWeightedGenres", scores, instanceCount);
        return ((System.Collections.IEnumerable)enumerable!).Cast<string>().ToList();
    }
}
