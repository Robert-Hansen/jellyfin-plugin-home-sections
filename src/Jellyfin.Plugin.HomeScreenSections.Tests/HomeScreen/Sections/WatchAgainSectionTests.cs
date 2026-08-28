using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.HomeScreenSections.HomeScreen.Sections;
using Jellyfin.Plugin.HomeScreenSections.JellyfinVersionSpecific;
using Jellyfin.Plugin.HomeScreenSections.Model.Dto;
using Jellyfin.Plugin.HomeScreenSections.Tests.Support;
using MediaBrowser.Controller.Collections;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.TV;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;
using Moq;
using Moq.Protected;

namespace Jellyfin.Plugin.HomeScreenSections.Tests.HomeScreen.Sections;

/// <summary>
/// Drives the full GetResults candidate pipeline (box sets + movies) through the
/// protected virtual GetItemsInternal seam on Folder. The IsMixedFolder fallback for
/// non-tvshow folders dereferences HomeScreenSectionsPlugin.Instance, hence the shared
/// plugin fixture collection.
/// </summary>
[Collection("Plugin Instance")]
public class WatchAgainSectionTests
{
    private readonly Mock<ICollectionManager> _collectionManager = new();
    private readonly Mock<IUserManager> _userManager = new();
    private readonly Mock<IDtoService> _dtoService = new();
    private readonly Mock<IUserDataManager> _userDataManager = new();
    private readonly Mock<ITVSeriesManager> _tvSeriesManager = new();
    private readonly Mock<ILibraryManager> _libraryManager = new();
    private readonly Mock<IUserViewManager> _userViewManager = new();
    private readonly User _user = new("Rewatcher", "AuthProvider", "PasswordResetProvider");
    private readonly Guid _userId = Guid.NewGuid();

    public WatchAgainSectionTests(PluginFixture fixture)
    {
        _ = fixture;
        _userManager.Setup(manager => manager.GetUserById(_userId)).Returns(_user);

        // FilterToUserPermitted consults GetItemsResult for collection folders; an empty
        // result keeps the folder's own ItemId.
        _libraryManager
            .Setup(manager => manager.GetItemsResult(It.IsAny<InternalItemsQuery>()))
            .Returns(new QueryResult<BaseItem>([]));

        TestDtos.StubPassthrough(_dtoService);
    }

    private WatchAgainSection MakeSection()
    {
        return new WatchAgainSection(
            _collectionManager.Object,
            _userManager.Object,
            _dtoService.Object,
            _userDataManager.Object,
            _tvSeriesManager.Object,
            _libraryManager.Object,
            new CollectionManagerProxy(_collectionManager.Object),
            _userViewManager.Object
        );
    }

    private static readonly string?[] s_expectedNames = ["Finished Trilogy", "Old Favourite"];

    private static Mock<Folder> FolderReturning(params BaseItem[] items)
    {
        Mock<Folder> folder = new();
        folder
            .Protected()
            .Setup<QueryResult<BaseItem>>("GetItemsInternal", ItExpr.IsAny<InternalItemsQuery>())
            .Returns(new QueryResult<BaseItem>(items));
        return folder;
    }

    private void SetupPlayed(Movie movie, DateTime lastPlayed)
    {
        _userDataManager
            .Setup(manager => manager.GetUserData(_user, movie))
            .Returns(
                new UserItemData
                {
                    Key = movie.Id.ToString("N"),
                    Played = true,
                    LastPlayedDate = lastPlayed,
                }
            );
    }

    [Fact]
    public void GetResults_returns_old_fully_played_box_sets_and_movies()
    {
        DateTime oldDate = DateTime.Now.Subtract(TimeSpan.FromDays(60));
        Guid boxsetFolderId = Guid.NewGuid();
        Guid movieFolderId = Guid.NewGuid();

        Movie boxsetMovieOne = new Movie { Id = Guid.NewGuid(), Name = "Box Set Movie 1" };
        Movie boxsetMovieTwo = new Movie { Id = Guid.NewGuid(), Name = "Box Set Movie 2" };
        TestBoxSet boxset = new([boxsetMovieOne, boxsetMovieTwo]) { Id = Guid.NewGuid(), Name = "Finished Trilogy" };
        Movie oldMovie = new Movie { Id = Guid.NewGuid(), Name = "Old Favourite" };

        SetupPlayed(boxsetMovieOne, oldDate);
        SetupPlayed(boxsetMovieTwo, oldDate);
        SetupPlayed(oldMovie, oldDate);

        Mock<Folder> boxsetFolder = FolderReturning(boxset);
        Mock<Folder> movieFolder = FolderReturning(oldMovie);

        _libraryManager
            .Setup(manager => manager.GetVirtualFolders())
            .Returns([
                new VirtualFolderInfo
                {
                    Name = "Collections",
                    ItemId = boxsetFolderId.ToString(),
                    CollectionType = CollectionTypeOptions.boxsets,
                    Locations = ["/media/collections"],
                },
                new VirtualFolderInfo
                {
                    Name = "Movies",
                    ItemId = movieFolderId.ToString(),
                    CollectionType = CollectionTypeOptions.movies,
                    Locations = ["/media/movies"],
                },
            ]);
        _libraryManager
            .Setup(manager => manager.GetParentItem(boxsetFolderId, It.IsAny<Guid?>()))
            .Returns(boxsetFolder.Object);
        _libraryManager
            .Setup(manager => manager.GetParentItem(movieFolderId, It.IsAny<Guid?>()))
            .Returns(movieFolder.Object);
        _libraryManager
            .Setup(manager => manager.GetItemList(It.IsAny<InternalItemsQuery>()))
            .Returns(
                (InternalItemsQuery query) =>
                {
                    if (query.ItemIds == null)
                    {
                        // No played-episode candidates -> the series pipeline finds nothing.
                        return [];
                    }

                    List<BaseItem> matches = [];
                    BaseItem[] candidates = [boxset, oldMovie];
                    if (query.ItemIds.Contains(boxsetFolderId))
                    {
                        matches.Add(new Movie { Id = boxsetFolderId, Name = "Collections Folder" });
                    }

                    if (query.ItemIds.Contains(movieFolderId))
                    {
                        matches.Add(new Movie { Id = movieFolderId, Name = "Movies Folder" });
                    }

                    foreach (Guid id in query.ItemIds)
                    {
                        BaseItem? match = candidates.FirstOrDefault(item => item.Id == id);
                        if (match != null && !matches.Contains(match))
                        {
                            matches.Add(match);
                        }
                    }

                    return matches.ToArray();
                }
            );

        QueryResult<BaseItemDto> result = MakeSection()
            .GetResults(new HomeScreenSectionPayload { UserId = _userId }, new FakeQueryCollection());

        // Shuffle order is nondeterministic; assert the candidate set instead.
        Assert.Equal(2, result.Items.Count);
        string?[] names = result.Items.Select(dto => dto.Name).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(s_expectedNames, names);
    }

    [Fact]
    public void GetResults_skips_recently_played_movies()
    {
        Guid movieFolderId = Guid.NewGuid();
        Movie recentMovie = new Movie { Id = Guid.NewGuid(), Name = "Just Watched" };
        SetupPlayed(recentMovie, DateTime.Now.Subtract(TimeSpan.FromDays(2)));

        Mock<Folder> movieFolder = FolderReturning(recentMovie);

        _libraryManager
            .Setup(manager => manager.GetVirtualFolders())
            .Returns([
                new VirtualFolderInfo
                {
                    Name = "Movies",
                    ItemId = movieFolderId.ToString(),
                    CollectionType = CollectionTypeOptions.movies,
                    Locations = ["/media/movies"],
                },
            ]);
        _libraryManager
            .Setup(manager => manager.GetParentItem(movieFolderId, It.IsAny<Guid?>()))
            .Returns(movieFolder.Object);
        _libraryManager
            .Setup(manager => manager.GetItemList(It.IsAny<InternalItemsQuery>()))
            .Returns(
                (InternalItemsQuery query) =>
                    query.ItemIds != null && query.ItemIds.Contains(movieFolderId)
                        ? new BaseItem[]
                        {
                            new Movie { Id = movieFolderId, Name = "Movies Folder" },
                        }
                        : []
            );

        QueryResult<BaseItemDto> result = MakeSection()
            .GetResults(new HomeScreenSectionPayload { UserId = _userId }, new FakeQueryCollection());

        Assert.Empty(result.Items);
    }
}
