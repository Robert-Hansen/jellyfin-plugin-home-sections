using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.Dto;
using Moq;

namespace Jellyfin.Plugin.HomeScreenSections.Tests.Support;

/// <summary>
/// Best-effort recursive delete for the per-test temp sandboxes. Cleanup must never fail
/// a test, so IO/permission errors are swallowed.
/// </summary>
public static class TestIO
{
    public static void DeleteBestEffort(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>
/// Shared stubs for the repeated IDtoService.GetBaseItemDtos setups. Expression trees cannot
/// be compiled against optional parameters, and Jellyfin 12 adds a fifth one, so the full
/// argument list is matched explicitly here in one place.
/// </summary>
public static class TestDtos
{
    /// <summary>
    /// Maps each requested item to a BaseItemDto carrying its Id and Name.
    /// </summary>
    public static void StubPassthrough(Mock<IDtoService> dtoService)
    {
        StubGetBaseItemDtos(
            dtoService,
            list => list.Select(item => new BaseItemDto { Id = item.Id, Name = item.Name }).ToArray()
        );
    }

    public static void StubGetBaseItemDtos(
        Mock<IDtoService> dtoService,
        Func<IReadOnlyList<BaseItem>, IReadOnlyList<BaseItemDto>> respond
    )
    {
#if JELLYFIN_V12
        dtoService
            .Setup(service =>
                service.GetBaseItemDtos(
                    It.IsAny<IReadOnlyList<BaseItem>>(),
                    It.IsAny<DtoOptions>(),
                    It.IsAny<User>(),
                    It.IsAny<BaseItem>(),
                    It.IsAny<bool>()
                )
            )
            .Returns((IReadOnlyList<BaseItem> list, DtoOptions _, User _, BaseItem _, bool _) => respond(list));
#else
        dtoService
            .Setup(service =>
                service.GetBaseItemDtos(
                    It.IsAny<IReadOnlyList<BaseItem>>(),
                    It.IsAny<DtoOptions>(),
                    It.IsAny<User>(),
                    It.IsAny<BaseItem>()
                )
            )
            .Returns((IReadOnlyList<BaseItem> list, DtoOptions _, User _, BaseItem _) => respond(list));
#endif
    }
}
