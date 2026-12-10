using System.ComponentModel.DataAnnotations;
using Kanban.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Kanban.Pages.Account;

public sealed class LoginModel(SignInManager<AppUser> signInManager, UserManager<AppUser> userManager) : PageModel
{
    [BindProperty]
    public Credentials Input { get; set; } = new();

    public string? ReturnUrl { get; private set; }

    public IActionResult OnGet(string? returnUrl)
    {
        ReturnUrl = Url.IsLocalUrl(returnUrl) ? returnUrl : null;
        return User.Identity?.IsAuthenticated == true ? ContinueAfterLogin() : Page();
    }

    public async Task<IActionResult> OnPostAsync(string? returnUrl)
    {
        ReturnUrl = Url.IsLocalUrl(returnUrl) ? returnUrl : null;
        if (!ModelState.IsValid)
        {
            return Page();
        }

        var login = Input.Login.Trim();
        var user = await userManager.FindByNameAsync(login)
            ?? await userManager.FindByEmailAsync(login);
        if (user is not null)
        {
            var result = await signInManager.PasswordSignInAsync(user, Input.Password,
                isPersistent: false, lockoutOnFailure: true);
            if (result.Succeeded)
            {
                return ContinueAfterLogin();
            }

            if (result.IsLockedOut)
            {
                ModelState.AddModelError(string.Empty, "Вход временно заблокирован. Попробуйте через 15 минут.");
                return Page();
            }
        }

        ModelState.AddModelError(string.Empty, "Проверьте логин и пароль.");
        return Page();
    }

    private IActionResult ContinueAfterLogin() => ReturnUrl is not null
        ? LocalRedirect(ReturnUrl)
        : RedirectToPage("/Board");

    public sealed class Credentials
    {
        [Display(Name = "Логин или электронная почта")]
        [Required(ErrorMessage = "Введите логин или электронную почту.")]
        [StringLength(254)]
        public string Login { get; set; } = "";

        [Display(Name = "Пароль")]
        [Required(ErrorMessage = "Введите пароль.")]
        [DataType(DataType.Password)]
        public string Password { get; set; } = "";
    }
}
