using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.HomeScreenSections.Configuration;
using Jellyfin.Plugin.HomeScreenSections.HomeScreen.Sections.RecentlyAdded;
using Jellyfin.Plugin.HomeScreenSections.Library;
using Jellyfin.Plugin.HomeScreenSections.Model.Dto;
using Jellyfin.Plugin.HomeScreenSections.Tests.Support;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;
using Moq;
using Moq.Protected;

namespace Jellyfin.Plugin.HomeScreenSections.Tests.HomeScreen.Sections.RecentlyAdded;

/// <summary>
/// The folder query pipeline runs through the protected virtual GetItemsInternal, and the
/// groupEpisodes admin toggle lives in the plugin configuration, so this class shares the
/// plugin fixture collection.
/// </summary>
[Collection("Plugin Instance")]
public class RecentlyAddedInLibrarySectionTests : IDisposable
{
    private readonly PluginFixture _fixture;
    private readonly Mock<IUserViewManager> _userViewManager = new();
    private readonly Mock<IUserManager> _userManager = new();
    private readonly Mock<ILibraryManager> _libraryManager = new();
    private readonly Mock<IDtoService> _dtoService = new();
    private readonly TestServiceProvider _serviceProvider;
    private readonly User _user = new("LibraryViewer", "AuthProvider", "PasswordResetProvider");
    private readonly Guid _userId = Guid.NewGuid();

    public RecentlyAddedInLibrarySectionTests(PluginFixture fixture)
    {
        _fixture = fixture;
        _serviceProvider = new TestServiceProvider(fixture.Paths);

        _userManager.Setup(manager => manager.GetUserById(_userId)).Returns(_user);

        // FilterToUserPermitted consults GetItemsResult for collection folders; an empty
        // result keeps the folder's own ItemId.
        _libraryManager
            .Setup(manager => manager.GetItemsResult(It.IsAny<InternalItemsQuery>()))
            .Returns(new QueryResult<BaseItem>([]));

        TestDtos.StubSinglePassthrough(_dtoService);
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        // The groupEpisodes tests mutate the shared plugin configuration.
        _fixture.Plugin.Configuration.SectionSettings = [];
    }

    private RecentlyAddedInLibrarySection MakeSection()
    {
        return new RecentlyAddedInLibrarySection(
            _userViewManager.Object,
            _userManager.Object,
            _libraryManager.Object,
            _dtoService.Object,
            _serviceProvider
        );
    }

    [Fact]
    public void Metadata_exposes_in_library_defaults()
    {
        RecentlyAddedInLibrarySection section = MakeSection();

        Assert.Equal("RecentlyAddedInLibrary", section.Section);
        Assert.Equal("Recently Added In Library", section.DisplayText);
        Assert.Equal("originalpayload", section.Route);
        Assert.Equal(999, section.Limit);
    }

    [Fact]
    public void CreateInstances_yields_one_section_per_root_folder_child()
    {
        Mock<Folder> firstFolder = new();
        Mock<Folder> secondFolder = new();
        Mock<Folder> rootFolder = new();
        rootFolder
            .Setup(folder => folder.GetChildren(It.IsAny<User>(), true, It.IsAny<InternalItemsQuery>()))
            .Returns(new BaseItem[] { firstFolder.Object, secondFolder.Object });
        _libraryManager.Setup(manager => manager.GetUserRootFolder()).Returns(rootFolder.Object);

        List<IHomeScreenSection> instances = [.. MakeSection().CreateInstances(_userId, 1)];

        Assert.Equal(2, instances.Count);
        Assert.All(
            instances,
            instance =>
            {
                RecentlyAddedInLibrarySection inLibrary = Assert.IsType<RecentlyAddedInLibrarySection>(instance);
                Assert.NotNull(inLibrary.OriginalPayload);
                Assert.NotNull(inLibrary.TranslationMetadata);
                Assert.Equal(TranslationType.Pattern, inLibrary.TranslationMetadata!.Type);
            }
        );
    }

    [Fact]
    public void GetResults_without_additional_data_returns_empty()
    {
        QueryResult<BaseItemDto> result = MakeSection()
            .GetResults(new HomeScreenSectionPayload { UserId = _userId }, new FakeQueryCollection());

        Assert.Empty(result.Items);
    }

    [Fact]
    public void GetResults_returns_empty_when_folder_is_not_accessible()
    {
        Guid folderId = Guid.NewGuid();
        _libraryManager.Setup(manager => manager.GetItemById<Folder>(folderId, _user)).Returns((Folder?)null);

        QueryResult<BaseItemDto> result = MakeSection()
            .GetResults(
                new HomeScreenSectionPayload { UserId = _userId, AdditionalData = folderId.ToString() },
                new FakeQueryCollection()
            );

        Assert.Empty(result.Items);
    }

    [Fact]
    public void GetResults_queries_the_folder_override_directly()
    {
        Guid folderId = Guid.NewGuid();
        Movie recentMovie = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Fresh Movie",
            DateCreated = DateTime.UtcNow.AddHours(-2),
        };

        Mock<Folder> folder = new();
        folder
            .Protected()
            .Setup<QueryResult<BaseItem>>("GetItemsInternal", ItExpr.IsAny<InternalItemsQuery>())
            .Returns(new QueryResult<BaseItem>([recentMovie]));

        _libraryManager.Setup(manager => manager.GetItemById<Folder>(folderId, _user)).Returns(folder.Object);
        // The folder override is the sole query source, so no virtual folders are needed.
        _libraryManager.Setup(manager => manager.GetVirtualFolders()).Returns([]);

        QueryResult<BaseItemDto> result = MakeSection()
            .GetResults(
                new HomeScreenSectionPayload { UserId = _userId, AdditionalData = folderId.ToString() },
                new FakeQueryCollection()
            );

        Assert.Equal("Fresh Movie", Assert.Single(result.Items).Name);
    }

    [Fact]
    public void GetResults_groups_episodes_when_admin_option_enabled()
    {
        // Enable the groupEpisodes admin toggle that drives the collapse pipeline.
        _fixture.Plugin.Configuration.SectionSettings =
        [
            new SectionSettings
            {
                SectionId = "RecentlyAddedInLibrary",
                PluginConfigurations =
                [
                    new PluginConfigurationEntry
                    {
                        Key = "groupEpisodes",
                        Value = "true",
                        Type = "boolean",
                    },
                ],
            },
        ];

        Guid folderId = Guid.NewGuid();
        Guid seriesId = Guid.NewGuid();
        Guid seasonId = Guid.NewGuid();
        Episode firstEpisode = new Episode
        {
            Id = Guid.NewGuid(),
            Name = "Episode 1",
            SeriesId = seriesId,
            SeasonId = seasonId,
            DateCreated = DateTime.UtcNow.AddHours(-1),
        };
        Episode secondEpisode = new Episode
        {
            Id = Guid.NewGuid(),
            Name = "Episode 2",
            SeriesId = seriesId,
            SeasonId = seasonId,
            DateCreated = DateTime.UtcNow.AddHours(-3),
        };
        Movie movie = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Regular Movie",
            DateCreated = DateTime.UtcNow.AddHours(-2),
        };
        Season season = new Season { Id = seasonId, Name = "Season 1" };

        Mock<Folder> folder = new();
        folder
            .Protected()
            .Setup<QueryResult<BaseItem>>("GetItemsInternal", ItExpr.IsAny<InternalItemsQuery>())
            .Returns(new QueryResult<BaseItem>([firstEpisode, secondEpisode, movie]));

        _libraryManager.Setup(manager => manager.GetItemById<Folder>(folderId, _user)).Returns(folder.Object);
        _libraryManager.Setup(manager => manager.GetVirtualFolders()).Returns([]);
        _libraryManager.Setup(manager => manager.GetItemById(seasonId)).Returns(season);

        QueryResult<BaseItemDto> result = MakeSection()
            .GetResults(
                new HomeScreenSectionPayload { UserId = _userId, AdditionalData = folderId.ToString() },
                new FakeQueryCollection()
            );

        // The two episodes collapse into their single season; the movie stays standalone.
        Assert.Equal(2, result.Items.Count);
        Assert.Contains(result.Items, dto => string.Equals(dto.Name, "Season 1", StringComparison.Ordinal));
        Assert.Contains(result.Items, dto => string.Equals(dto.Name, "Regular Movie", StringComparison.Ordinal));
    }
}
