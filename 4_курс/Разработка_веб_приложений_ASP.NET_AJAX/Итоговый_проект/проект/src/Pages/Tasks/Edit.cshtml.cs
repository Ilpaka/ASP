using System.ComponentModel.DataAnnotations;
using Kanban.Data;
using Kanban.Workspace;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kanban.Pages.Tasks;

public sealed class EditModel(Db db, WorkspaceAccess access, IAuthorizationService authorization, TaskPageChanges changes)
    : TaskFormPage(db, access, authorization)
{
    [BindProperty]
    public EditInput Input { get; set; } = new();

    public async Task<IActionResult> OnGetAsync([FromRoute] string id, CancellationToken cancellationToken)
    {
        if (await LoadAsync(id, requireEdit: true, cancellationToken) is { } failure)
        {
            return failure;
        }

        Input = new EditInput { Version = Item.Version, Title = Item.Title, Description = Item.Description };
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

        var title = Input.Title.Trim();
        if (title.Length < 2)
        {
            ModelState.AddModelError("Input.Title", "Введите название от 2 до 120 символов.");
            return RenderForm();
        }

        var outcome = await changes.EditAsync(id, Input.Version, title, Input.Description?.Trim() ?? "",
            User, cancellationToken);
        return Finish(outcome, "/Tasks/Details", new { id });
    }

    public sealed class EditInput
    {
        [Range(1, int.MaxValue, ErrorMessage = "Отсутствует версия задачи. Откройте задачу заново.")]
        public int Version { get; set; }

        [Display(Name = "Название")]
        [Required(ErrorMessage = "Введите название задачи.")]
        [StringLength(120, MinimumLength = 2, ErrorMessage = "Введите название от 2 до 120 символов.")]
        public string Title { get; set; } = "";

        [Display(Name = "Описание")]
        [StringLength(3000, ErrorMessage = "Описание должно содержать не более 3000 символов.")]
        public string? Description { get; set; }
    }
}
