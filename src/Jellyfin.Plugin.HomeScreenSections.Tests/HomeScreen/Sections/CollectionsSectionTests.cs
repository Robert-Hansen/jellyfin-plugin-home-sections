using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.HomeScreenSections.Configuration;
using Jellyfin.Plugin.HomeScreenSections.HomeScreen.Sections;
using Jellyfin.Plugin.HomeScreenSections.Library;
using Jellyfin.Plugin.HomeScreenSections.Model.Dto;
using Jellyfin.Plugin.HomeScreenSections.Tests.Support;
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

/// <summary>
/// Folder.GetItems is non-virtual but delegates to the protected virtual GetItemsInternal,
/// so the box set query pipeline is exercised through Moq.Protected stubs.
/// </summary>
public class CollectionsSectionTests
{
    private readonly Mock<IUserManager> _userManager = new();
    private readonly Mock<IDtoService> _dtoService = new();
    private readonly Mock<ILibraryManager> _libraryManager = new();
    private readonly User _user = new("Collector", "AuthProvider", "PasswordResetProvider");
    private readonly Guid _userId = Guid.NewGuid();

    public CollectionsSectionTests()
    {
        _userManager.Setup(manager => manager.GetUserById(_userId)).Returns(_user);

        // FilterToUserPermitted consults GetItemsResult for collection folders; an empty
        // result keeps the folder's own ItemId.
        _libraryManager
            .Setup(manager => manager.GetItemsResult(It.IsAny<InternalItemsQuery>()))
            .Returns(new QueryResult<BaseItem>([]));

        TestDtos.StubPassthrough(_dtoService);
    }

    private CollectionsSection MakeSection()
    {
        return new CollectionsSection(_userManager.Object, _dtoService.Object, _libraryManager.Object);
    }

    private static VirtualFolderInfo BoxsetFolder(Guid id)
    {
        return new VirtualFolderInfo
        {
            Name = "Collections",
            ItemId = id.ToString(),
            CollectionType = CollectionTypeOptions.boxsets,
            Locations = ["/media/collections"],
        };
    }

    [Fact]
    public void Metadata_exposes_collection_defaults()
    {
        CollectionsSection section = MakeSection();

        Assert.Equal("CollectionsSection", section.Section);
        Assert.Equal("Collections", section.DisplayText);
        Assert.Equal(1, section.Limit);
        Assert.Null(section.Route);
        Assert.Null(section.OriginalPayload);
    }

    [Fact]
    public void CreateInstances_returns_itself()
    {
        CollectionsSection section = MakeSection();

        IHomeScreenSection instance = Assert.Single(section.CreateInstances(_userId, 1));

        Assert.Same(section, instance);
    }

    [Fact]
    public void GetInfo_reports_portrait_view()
    {
        CollectionsSection section = MakeSection();

        HomeScreenSectionInfo info = section.GetInfo();

        Assert.Equal("CollectionsSection", info.Section);
        Assert.Equal(SectionViewMode.Portrait, info.ViewMode);
        Assert.Equal(1, info.Limit);
    }

    [Fact]
    public void GetResults_without_boxset_libraries_returns_empty()
    {
        _libraryManager.Setup(manager => manager.GetVirtualFolders()).Returns([]);
        _libraryManager.Setup(manager => manager.GetItemList(It.IsAny<InternalItemsQuery>())).Returns([]);

        QueryResult<BaseItemDto> result = MakeSection()
            .GetResults(new HomeScreenSectionPayload { UserId = _userId }, new FakeQueryCollection());

        Assert.Empty(result.Items);
    }

    [Fact]
    public void GetResults_orders_collections_by_date_last_media_added()
    {
        Guid folderId = Guid.NewGuid();
        TestBoxSet recent = new([])
        {
            Id = Guid.NewGuid(),
            Name = "Recent Trilogy",
            DateLastMediaAdded = DateTime.UtcNow.AddDays(-1),
        };
        TestBoxSet older = new([])
        {
            Id = Guid.NewGuid(),
            Name = "Older Trilogy",
            DateLastMediaAdded = DateTime.UtcNow.AddDays(-30),
        };
        // A non-BoxSet item sorts to the end via the DateTime.MinValue branch and is then
        // dropped when the full-item lookup cannot resolve its Id.
        Movie looseItem = new Movie { Id = Guid.NewGuid(), Name = "Loose" };

        Mock<Folder> boxsetFolder = new();
        boxsetFolder
            .Protected()
            .Setup<QueryResult<BaseItem>>("GetItemsInternal", ItExpr.IsAny<InternalItemsQuery>())
            .Returns(new QueryResult<BaseItem>([older, recent, looseItem]));

        _libraryManager.Setup(manager => manager.GetVirtualFolders()).Returns([BoxsetFolder(folderId)]);
        _libraryManager
            .Setup(manager => manager.GetParentItem(folderId, It.IsAny<Guid?>()))
            .Returns(boxsetFolder.Object);
        _libraryManager
            .Setup(manager => manager.GetItemList(It.IsAny<InternalItemsQuery>()))
            .Returns(
                (InternalItemsQuery query) =>
                {
                    if (query.ItemIds == null)
                    {
                        return [];
                    }

                    // Back FilterToUserPermitted's folder check and resolve the box sets
                    // (but not the loose item) for the final image-rich fetch.
                    BaseItem[] candidates = [recent, older];
                    List<BaseItem> matches = [];
                    if (query.ItemIds.Contains(folderId))
                    {
                        matches.Add(new Movie { Id = folderId, Name = "Collections Folder" });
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

        Assert.Equal(["Recent Trilogy", "Older Trilogy"], result.Items.Select(dto => dto.Name).ToArray());
    }

    [Fact]
    public void GetResults_falls_back_to_user_root_folder_for_non_folder_parent()
    {
        Guid folderId = Guid.NewGuid();
        TestBoxSet boxset = new([])
        {
            Id = Guid.NewGuid(),
            Name = "Saga",
            DateLastMediaAdded = DateTime.UtcNow.AddDays(-2),
        };

        Mock<Folder> rootFolder = new();
        rootFolder
            .Protected()
            .Setup<QueryResult<BaseItem>>("GetItemsInternal", ItExpr.IsAny<InternalItemsQuery>())
            .Returns(new QueryResult<BaseItem>([boxset]));

        _libraryManager.Setup(manager => manager.GetVirtualFolders()).Returns([BoxsetFolder(folderId)]);
        // A non-Folder parent item forces the GetUserRootFolder fallback branch.
        _libraryManager.Setup(manager => manager.GetParentItem(folderId, It.IsAny<Guid?>())).Returns(new Movie());
        _libraryManager.Setup(manager => manager.GetUserRootFolder()).Returns(rootFolder.Object);
        _libraryManager
            .Setup(manager => manager.GetItemList(It.IsAny<InternalItemsQuery>()))
            .Returns(
                (InternalItemsQuery query) =>
                {
                    if (query.ItemIds != null && query.ItemIds.Contains(boxset.Id))
                    {
                        return new BaseItem[] { boxset };
                    }

                    return [new Movie { Id = folderId, Name = "Collections Folder" }];
                }
            );

        QueryResult<BaseItemDto> result = MakeSection()
            .GetResults(new HomeScreenSectionPayload { UserId = _userId }, new FakeQueryCollection());

        Assert.Equal("Saga", Assert.Single(result.Items).Name);
    }
}
