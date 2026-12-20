using OverShell.Core.Shelf;

namespace OverShell.Core.Extensibility;

/// <summary>Trusted, in-process API. Bookmarks never close terminals. Remote callers use the scoped control service.</summary>
public interface ISavedWorkLibrary
{
    Task<WorkRow[]> SearchAsync(string query);
    Task<SavedWork> BookmarkAsync(string tabId, WorkHandoff? handoff = null);
    Task<string> ResumeAsync(Guid id);
}
