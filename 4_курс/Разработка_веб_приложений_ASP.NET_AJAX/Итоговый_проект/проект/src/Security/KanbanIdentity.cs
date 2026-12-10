using System.Security.Claims;
using Kanban.Data;
using Kanban.Pages.Tasks;
using Kanban.Workspace;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Kanban;

public static class KanbanIdentity
{
    public static IServiceCollection AddKanbanIdentity(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIdentity<AppUser, IdentityRole>(options =>
        {
            options.User.RequireUniqueEmail = true;
            options.Password.RequiredLength = 6;
            options.Password.RequireDigit = true;
            options.Password.RequireLowercase = false;
            options.Password.RequireUppercase = false;
            options.Password.RequireNonAlphanumeric = false;
            options.Lockout.AllowedForNewUsers = true;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        })
        .AddEntityFrameworkStores<Db>()
        .AddDefaultTokenProviders();

        services.ConfigureApplicationCookie(options =>
        {
            options.LoginPath = "/Account/Login";
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.Events.OnRedirectToLogin = context =>
            {
                if (IsWorkspaceRequest(context.Request.Path))
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                }
                else
                {
                    context.Response.Redirect(context.RedirectUri);
                }

                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            };
        });

        services.AddAuthorizationBuilder()
            .AddPolicy(WorkspaceAccess.EditTask, policy => policy.RequireAuthenticatedUser().AddRequirements(new EditTaskRequirement()));
        services.AddSingleton<IAuthorizationHandler, EditTaskHandler>();
        services.AddScoped<TaskPageChanges>();

        services.AddAntiforgery(options =>
        {
            options.HeaderName = "X-CSRF-TOKEN";
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.Cookie.SameSite = SameSiteMode.Strict;
        });
        services.AddRazorPages()
            .AddMvcOptions(options => options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));

        return services;
    }

    public static WebApplication UseKanbanSecurity(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            var headers = context.Response.Headers;
            headers.ContentSecurityPolicy = "default-src 'self'; script-src 'self'; style-src 'self'; "
                + "img-src 'self' data:; connect-src 'self'; object-src 'none'; base-uri 'self'; "
                + "frame-ancestors 'none'; form-action 'self'";
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            if (context.Request.IsHttps)
            {
                headers.StrictTransportSecurity = "max-age=31536000; includeSubDomains";
            }

            await next();
        });

        return app;
    }

    private static bool IsWorkspaceRequest(PathString path)
        => path.StartsWithSegments("/workspace") || path.StartsWithSegments("/hubs");
}

internal sealed class EditTaskRequirement : IAuthorizationRequirement { }

internal sealed class EditTaskHandler : AuthorizationHandler<EditTaskRequirement, WorkItem>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context, EditTaskRequirement requirement, WorkItem resource)
    {
        if (context.User.IsInRole("Admin") || context.User.FindFirstValue(ClaimTypes.NameIdentifier) == resource.CreatorId)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
