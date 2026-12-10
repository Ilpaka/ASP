using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Kanban.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;

namespace Kanban.Rest;

public sealed class LoginInput
{
    [Required, EmailAddress, StringLength(254)]
    public string Email { get; init; } = "";

    [Required, StringLength(256)]
    public string Password { get; init; } = "";
}

public sealed record LoginResponse(string AccessToken, string TokenType, int ExpiresIn);

[ApiController, IgnoreAntiforgeryToken]
[Route("api/auth")]
public sealed class AuthController(UserManager<AppUser> users, SignInManager<AppUser> signIn, JwtSettings jwt) : ControllerBase
{
    /// <summary>Проверяет e-mail и пароль и выдаёт токен Bearer для API.</summary>
    [AllowAnonymous, HttpPost("login")]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<LoginResponse>> Login(LoginInput input)
    {
        var user = await users.FindByEmailAsync(input.Email.Trim());
        if (user is null || !(await signIn.CheckPasswordSignInAsync(user, input.Password, lockoutOnFailure: true)).Succeeded)
            return Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Неверный e-mail или пароль.");

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id),
            new(JwtRegisteredClaimNames.Email, user.Email!),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))
        };
        claims.AddRange((await users.GetRolesAsync(user)).Select(role => new Claim("role", role)));

        var now = DateTime.UtcNow;
        var token = new JwtSecurityToken(jwt.Issuer, jwt.Audience, claims, now, now + jwt.Lifetime,
            new SigningCredentials(jwt.Key, SecurityAlgorithms.HmacSha256));
        Response.Headers.CacheControl = "no-store";
        return Ok(new LoginResponse(new JwtSecurityTokenHandler().WriteToken(token), "Bearer", (int)jwt.Lifetime.TotalSeconds));
    }
}
