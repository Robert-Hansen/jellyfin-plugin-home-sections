using Jellyfin.Data.Enums;
using Jellyfin.Plugin.HomeScreenSections.Helpers;
using Jellyfin.Plugin.HomeScreenSections.Tests.Support;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;
using Moq;

namespace Jellyfin.Plugin.HomeScreenSections.Tests.Helpers;

/// <summary>
/// IsMixedFolder dereferences HomeScreenSectionsPlugin.Instance for its cache, so these
/// tests share the plugin fixture collection. Cache entries are removed again so other
/// tests in the collection observe a clean state.
/// </summary>
[Collection("Plugin Instance")]
public class MixedFolderTests
{
    private readonly PluginFixture _fixture;
    private readonly Mock<ILibraryManager> _libraryManager = new();

    public MixedFolderTests(PluginFixture fixture)
    {
        _fixture = fixture;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void IsMixedFolder_returns_cached_status_without_querying_the_library(bool cachedStatus)
    {
        _fixture.Plugin.CollectionFolderMixedStatus["Cached Library"] = cachedStatus;
        try
        {
            VirtualFolderInfo folder = new VirtualFolderInfo { Name = "Cached Library" };

            Assert.Equal(cachedStatus, folder.IsMixedFolder(_libraryManager.Object));

            _libraryManager.Verify(manager => manager.GetItemsResult(It.IsAny<InternalItemsQuery>()), Times.Never());
        }
        finally
        {
            _fixture.Plugin.CollectionFolderMixedStatus.Remove("Cached Library");
        }
    }

    private void SetupLibraryQuery(BaseItem collectionFolder, bool hasEpisodes, bool hasMovies)
    {
        _libraryManager
            .Setup(manager => manager.GetItemsResult(It.IsAny<InternalItemsQuery>()))
            .Returns(
                (InternalItemsQuery query) =>
                {
                    BaseItemKind? kind = query.IncludeItemTypes?.FirstOrDefault();
                    if (kind == BaseItemKind.CollectionFolder)
                    {
                        return new QueryResult<BaseItem>([collectionFolder]);
                    }

                    if (query.ParentId == collectionFolder.Id)
                    {
                        if (kind == BaseItemKind.Episode && hasEpisodes)
                        {
                            return new QueryResult<BaseItem>([new Episode { Id = Guid.NewGuid() }]);
                        }

                        if (kind == BaseItemKind.Movie && hasMovies)
                        {
                            return new QueryResult<BaseItem>([new Movie { Id = Guid.NewGuid() }]);
                        }
                    }

                    return new QueryResult<BaseItem>([]);
                }
            );
    }

    [Fact]
    public void IsMixedFolder_true_when_library_has_episodes_and_movies()
    {
        Movie collectionFolder = new Movie { Id = Guid.NewGuid(), Name = "Everything" };
        SetupLibraryQuery(collectionFolder, hasEpisodes: true, hasMovies: true);

        VirtualFolderInfo folder = new VirtualFolderInfo { Name = "Everything" };

        Assert.True(folder.IsMixedFolder(_libraryManager.Object));
    }

    [Fact]
    public void IsMixedFolder_false_when_library_has_only_episodes()
    {
        Movie collectionFolder = new Movie { Id = Guid.NewGuid(), Name = "TV Only" };
        SetupLibraryQuery(collectionFolder, hasEpisodes: true, hasMovies: false);

        VirtualFolderInfo folder = new VirtualFolderInfo { Name = "TV Only" };

        Assert.False(folder.IsMixedFolder(_libraryManager.Object));
    }

    [Fact]
    public void IsMixedFolder_false_when_library_has_only_movies()
    {
        Movie collectionFolder = new Movie { Id = Guid.NewGuid(), Name = "Movies Only" };
        SetupLibraryQuery(collectionFolder, hasEpisodes: false, hasMovies: true);

        VirtualFolderInfo folder = new VirtualFolderInfo { Name = "Movies Only" };

        Assert.False(folder.IsMixedFolder(_libraryManager.Object));
    }

    [Fact]
    public void IsMixedFolder_false_when_no_matching_collection_folder_exists()
    {
        // Without a matching CollectionFolder the episode/movie probes run with an empty
        // ParentId and find nothing.
        _libraryManager
            .Setup(manager => manager.GetItemsResult(It.IsAny<InternalItemsQuery>()))
            .Returns(new QueryResult<BaseItem>([]));

        VirtualFolderInfo folder = new VirtualFolderInfo { Name = "Unknown Library" };

        Assert.False(folder.IsMixedFolder(_libraryManager.Object));
    }
}
