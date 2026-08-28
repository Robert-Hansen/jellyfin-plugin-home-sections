using Jellyfin.Database.Implementations.Entities;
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
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;
using Moq;
using Moq.Protected;

namespace Jellyfin.Plugin.HomeScreenSections.Tests.HomeScreen.Sections;

/// <summary>
/// Exercises the recently-played/similar-movie pipelines through the protected virtual
/// GetItemsInternal seam on Folder.
/// </summary>
public class BecauseYouWatchedSectionTests
{
    private readonly Mock<IUserDataManager> _userDataManager = new();
    private readonly Mock<IUserManager> _userManager = new();
    private readonly Mock<ILibraryManager> _libraryManager = new();
    private readonly Mock<IDtoService> _dtoService = new();
    private readonly Mock<ICollectionManager> _collectionManager = new();
    private readonly Mock<IServiceProvider> _serviceProvider = new();
    private readonly User _user = new("Watcher", "AuthProvider", "PasswordResetProvider");
    private readonly Guid _userId = Guid.NewGuid();

    public BecauseYouWatchedSectionTests()
    {
        _userManager.Setup(manager => manager.GetUserById(_userId)).Returns(_user);

        // FilterToUserPermitted consults GetItemsResult for collection folders; an empty
        // result keeps the folder's own ItemId.
        _libraryManager
            .Setup(manager => manager.GetItemsResult(It.IsAny<InternalItemsQuery>()))
            .Returns(new QueryResult<BaseItem>([]));
    }

    private BecauseYouWatchedSection MakeSection()
    {
        return new BecauseYouWatchedSection(
            _userDataManager.Object,
            _userManager.Object,
            _libraryManager.Object,
            _dtoService.Object,
            _collectionManager.Object,
            new CollectionManagerProxy(_collectionManager.Object),
            _serviceProvider.Object
        );
    }

    private void SetupMoviesFolderPipeline(Guid folderId, Mock<Folder> folder)
    {
        _libraryManager
            .Setup(manager => manager.GetVirtualFolders())
            .Returns([
                new VirtualFolderInfo
                {
                    Name = "Movies",
                    ItemId = folderId.ToString(),
                    CollectionType = CollectionTypeOptions.movies,
                    Locations = ["/media/movies"],
                },
            ]);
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
    public void CreateInstances_yields_sections_for_recently_played_movies()
    {
        Guid folderId = Guid.NewGuid();
        Movie first = new Movie { Id = Guid.NewGuid(), Name = "First Watched" };
        Movie second = new Movie { Id = Guid.NewGuid(), Name = "Second Watched" };

        Mock<Folder> folder = new();
        folder
            .Protected()
            .Setup<QueryResult<BaseItem>>("GetItemsInternal", ItExpr.IsAny<InternalItemsQuery>())
            .Returns(new QueryResult<BaseItem>([first, second]));
        SetupMoviesFolderPipeline(folderId, folder);
        TestDtos.StubSinglePassthrough(_dtoService);

        List<IHomeScreenSection> instances = [.. MakeSection().CreateInstances(_userId, 2)];

        Assert.Equal(2, instances.Count);
        Assert.All(
            instances,
            instance =>
            {
                BecauseYouWatchedSection watched = Assert.IsType<BecauseYouWatchedSection>(instance);
                Assert.StartsWith("Because You Watched ", watched.DisplayText, StringComparison.Ordinal);
                Assert.NotNull(watched.OriginalPayload);
                Assert.NotNull(watched.TranslationMetadata);
                Assert.Equal(TranslationType.Pattern, watched.TranslationMetadata!.Type);
            }
        );
        // recentlyPlayedMovies is shuffled before picking, so compare sorted id sets.
        string[] expected = [first.Id.ToString(), second.Id.ToString()];
        Assert.Equal(
            expected.Order(StringComparer.Ordinal).ToArray(),
            instances.Select(x => x.AdditionalData).Order(StringComparer.Ordinal).ToArray()
        );
    }

    [Fact]
    public void CreateInstances_supports_anonymous_users()
    {
        Guid folderId = Guid.NewGuid();
        Movie watched = new Movie { Id = Guid.NewGuid(), Name = "Anonymous Pick" };

        Mock<Folder> folder = new();
        folder
            .Protected()
            .Setup<QueryResult<BaseItem>>("GetItemsInternal", ItExpr.IsAny<InternalItemsQuery>())
            .Returns(new QueryResult<BaseItem>([watched]));
        SetupMoviesFolderPipeline(folderId, folder);
        TestDtos.StubSinglePassthrough(_dtoService);

        BecauseYouWatchedSection instance = Assert.IsType<BecauseYouWatchedSection>(
            Assert.Single(MakeSection().CreateInstances(null, 1))
        );

        Assert.Equal(watched.Id.ToString(), instance.AdditionalData);
        Assert.NotNull(instance.OriginalPayload);
    }

    [Fact]
    public void GetResults_returns_similar_movies()
    {
        Guid folderId = Guid.NewGuid();
        Guid sourceMovieId = Guid.NewGuid();
        Movie similar = new Movie { Id = Guid.NewGuid(), Name = "Similar Movie" };

        Mock<Folder> folder = new();
        folder
            .Protected()
            .Setup<QueryResult<BaseItem>>("GetItemsInternal", ItExpr.IsAny<InternalItemsQuery>())
            .Returns(new QueryResult<BaseItem>([similar]));
        SetupMoviesFolderPipeline(folderId, folder);
        TestDtos.StubPassthrough(_dtoService);

        QueryResult<BaseItemDto> result = MakeSection()
            .GetResults(
                new HomeScreenSectionPayload { UserId = _userId, AdditionalData = sourceMovieId.ToString() },
                new FakeQueryCollection()
            );

        Assert.Equal("Similar Movie", Assert.Single(result.Items).Name);
    }

#if JELLYFIN_V12
    [Fact]
    public async Task GetSimilarItems_uses_the_similar_items_manager()
    {
        Movie watched = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Watched",
            Genres = ["Drama"],
        };
        Movie similar = new Movie { Id = Guid.NewGuid(), Name = "Similar" };

        Mock<ISimilarItemsManager> similarItemsManager = new();
        similarItemsManager
            .Setup(manager =>
                manager.GetSimilarItemsAsync(
                    It.IsAny<BaseItem>(),
                    It.IsAny<IReadOnlyList<Guid>>(),
                    It.IsAny<User>(),
                    It.IsAny<DtoOptions>(),
                    It.IsAny<int?>(),
                    It.IsAny<LibraryOptions>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync((IReadOnlyList<BaseItem>)new[] { similar });
        _serviceProvider
            .Setup(provider => provider.GetService(typeof(ISimilarItemsManager)))
            .Returns(similarItemsManager.Object);

        IReadOnlyList<BaseItem> results = await MakeSection()
            .GetSimilarItems(watched, new DtoOptions(), _user, limit: 10);

        Assert.Equal("Similar", Assert.Single(results).Name);
    }
#else
    [Fact]
    public async Task GetSimilarItems_scores_candidates_by_shared_genres_and_tags()
    {
        Guid folderId = Guid.NewGuid();
        Movie watched = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Watched",
            Genres = ["Drama", "Romance"],
            Tags = ["classic"],
        };
        Movie strongMatch = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Strong Match",
            Genres = ["Drama", "Romance"],
            Tags = ["classic"],
        };
        Movie genreMatch = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Genre Match",
            Genres = ["Drama"],
        };
        Movie noMatch = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "No Match",
            Genres = ["Horror"],
        };

        Mock<Folder> folder = new();
        folder
            .Protected()
            .Setup<QueryResult<BaseItem>>("GetItemsInternal", ItExpr.IsAny<InternalItemsQuery>())
            .Returns(new QueryResult<BaseItem>([strongMatch, genreMatch, noMatch]));
        SetupMoviesFolderPipeline(folderId, folder);

        IReadOnlyList<BaseItem> results = await MakeSection()
            .GetSimilarItems(watched, new DtoOptions(), _user, limit: 10);

        // The Horror movie shares no genres and is dropped; the rest are shuffled.
        Assert.Equal(2, results.Count);
        Assert.Contains(results, item => string.Equals(item.Name, "Strong Match", StringComparison.Ordinal));
        Assert.Contains(results, item => string.Equals(item.Name, "Genre Match", StringComparison.Ordinal));
    }
#endif
}
