using Kanban.Data;
using Kanban.Workspace;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kanban.Pages.Tasks;

public sealed class DetailsModel(Db db, WorkspaceAccess access, IAuthorizationService authorization)
    : TaskPage(db, access, authorization)
{
    public async Task<IActionResult> OnGetAsync(string id, CancellationToken cancellationToken)
        => await LoadAsync(id, requireEdit: false, cancellationToken) ?? Page();
}
