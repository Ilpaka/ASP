using System.ComponentModel.DataAnnotations;
using Kanban.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Kanban.Pages.Account;

public sealed class RegisterModel(
    Db db, UserManager<AppUser> userManager, SignInManager<AppUser> signInManager) : PageModel
{
    [BindProperty]
    public Registration Input { get; set; } = new();

    public IActionResult OnGet()
        => User.Identity?.IsAuthenticated == true ? RedirectToPage("/Index") : Page();

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToPage("/Index");
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        var email = Input.Email.Trim();
        var user = new AppUser { Name = Input.Name.Trim(), UserName = email, Email = email };

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var creation = await userManager.CreateAsync(user, Input.Password);
            if (!creation.Succeeded)
            {
                foreach (var error in creation.Errors)
                {
                    if (error.Code is "DuplicateEmail" or "DuplicateUserName")
                    {
                        ModelState.AddModelError("Input.Email", "Этот адрес уже зарегистрирован.");
                    }
                    else
                    {
                        ModelState.AddModelError(string.Empty, error.Description);
                    }
                }

                return Page();
            }

            var roleAssignment = await userManager.AddToRoleAsync(user, "User");
            if (!roleAssignment.Succeeded)
            {
                ModelState.AddModelError(string.Empty, "Не удалось создать аккаунт. Попробуйте ещё раз.");
                return Page();
            }

            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // A concurrent registration can claim the same username after Identity's lookup.
            db.ChangeTracker.Clear();
            if (await userManager.FindByNameAsync(email) is null)
            {
                throw;
            }

            ModelState.AddModelError("Input.Email", "Этот адрес уже зарегистрирован.");
            return Page();
        }

        await signInManager.SignInAsync(user, isPersistent: false);
        return RedirectToPage("/Index");
    }

    public sealed class Registration
    {
        [Display(Name = "Имя")]
        [Required(ErrorMessage = "Введите имя.")]
        [StringLength(100, ErrorMessage = "Имя должно содержать не более 100 символов.")]
        public string Name { get; set; } = "";

        [Display(Name = "Электронная почта")]
        [Required(ErrorMessage = "Введите электронную почту.")]
        [EmailAddress(ErrorMessage = "Проверьте формат электронной почты.")]
        [StringLength(254)]
        public string Email { get; set; } = "";

        [Display(Name = "Пароль")]
        [Required(ErrorMessage = "Введите пароль.")]
        [StringLength(100, MinimumLength = 6, ErrorMessage = "Введите от 6 до 100 символов.")]
        [RegularExpression(@"(?s).*[0-9].*", ErrorMessage = "Добавьте в пароль хотя бы одну цифру.")]
        [DataType(DataType.Password)]
        public string Password { get; set; } = "";

        [Display(Name = "Повторите пароль")]
        [Required(ErrorMessage = "Повторите пароль.")]
        [Compare(nameof(Password), ErrorMessage = "Пароли должны совпадать.")]
        [DataType(DataType.Password)]
        public string ConfirmPassword { get; set; } = "";
    }
}
