using System.ComponentModel.DataAnnotations;
using Kanban.Data;
using Kanban.Workspace;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kanban.Pages.Tasks;

public sealed class DeleteModel(Db db, WorkspaceAccess access, IAuthorizationService authorization, TaskPageChanges changes)
    : TaskFormPage(db, access, authorization)
{
    [BindProperty]
    [Range(1, int.MaxValue, ErrorMessage = "Отсутствует версия задачи. Откройте задачу заново.")]
    public int Version { get; set; }

    public async Task<IActionResult> OnGetAsync([FromRoute] string id, CancellationToken cancellationToken)
    {
        if (await LoadAsync(id, requireEdit: true, cancellationToken) is { } failure)
        {
            return failure;
        }

        Version = Item.Version;
        return RenderForm();
    }

    public async Task<IActionResult> OnPostAsync([FromRoute] string id, CancellationToken cancellationToken)
    {
        if (await LoadAsync(id, requireEdit: true, cancellationToken) is { } failure)
        {
            return failure;
        }

        if (!ModelState.IsValid)
        {
            return RenderForm();
        }

        var outcome = await changes.DeleteAsync(id, Version, User, cancellationToken);
        return Finish(outcome, "/Boards");
    }
}
