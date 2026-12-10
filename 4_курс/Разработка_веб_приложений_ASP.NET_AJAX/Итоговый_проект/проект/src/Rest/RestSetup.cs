using System.Reflection;
using System.Security.Cryptography;
using System.Security.Claims;
using System.IdentityModel.Tokens.Jwt;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Kanban.Rest;

public static class RestSetup
{
    public static void AddKanbanRest(this WebApplicationBuilder builder, string storage)
    {
        var config = builder.Configuration.GetSection("Jwt");
        var issuer = config["Issuer"] ?? "Kanban";
        var audience = config["Audience"] ?? "Kanban.Api";
        var minutes = config.GetValue("LifetimeMinutes", 30);
        if (minutes is < 1 or > 60)
            throw new InvalidOperationException("Jwt:LifetimeMinutes должен быть от 1 до 60.");
        if (string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(audience))
            throw new InvalidOperationException("Jwt:Issuer и Jwt:Audience обязательны.");

        var jwt = new JwtSettings(issuer, audience, TimeSpan.FromMinutes(minutes),
            new SymmetricSecurityKey(LoadKey(config["Key"], storage)));
        builder.Services.AddSingleton(jwt);
        builder.Services.AddAuthentication().AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = jwt.Issuer,
                ValidateAudience = true,
                ValidAudience = jwt.Audience,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = jwt.Key,
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                ValidateLifetime = true,
                ClockSkew = TimeSpan.Zero,
                NameClaimType = "email",
                RoleClaimType = "role"
            };
            options.Events = new JwtBearerEvents
            {
                OnTokenValidated = context =>
                {
                    var identity = (ClaimsIdentity?)context.Principal?.Identity;
                    var subject = identity?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
                    if (identity is null || string.IsNullOrWhiteSpace(subject))
                        context.Fail("Токен не содержит идентификатор пользователя.");
                    else
                        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, subject));
                    return Task.CompletedTask;
                }
            };
        });

        builder.Services.AddControllers();
        builder.Services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("kanban", new OpenApiInfo
            {
                Title = "Трек — Kanban REST API",
                Version = "v1 и v2",
                Description = "Войдите через /api/auth/login и вставьте accessToken в Authorize. " +
                    "Версия v2 добавляет сведения об исполнителе и спринте."
            });
            var xmlDocs = Path.Combine(AppContext.BaseDirectory, $"{Assembly.GetExecutingAssembly().GetName().Name}.xml");
            if (File.Exists(xmlDocs))
                options.IncludeXmlComments(xmlDocs);
            options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "Вставьте accessToken из ответа /api/auth/login."
            });
            options.OperationFilter<BearerOperationFilter>();
        });
    }

    public static void UseKanbanRest(this WebApplication app)
    {
        app.UseSwagger();
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/swagger/kanban/swagger.json", "Трек v1 и v2");
            options.IndexStream = () => typeof(RestSetup).Assembly
                .GetManifestResourceStream("Kanban.Rest.SwaggerIndex.html")!;
        });
        app.MapControllers();
    }

    private static byte[] LoadKey(string? configured, string storage)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            if (configured.Length < 32)
                throw new InvalidOperationException("Jwt:Key должен содержать минимум 32 символа.");
            return Encoding.UTF8.GetBytes(configured);
        }

        const string encodingPrefix = "base64url:";
        Directory.CreateDirectory(storage);
        var path = Path.Combine(storage, "appsettings.json");
        if (!File.Exists(path))
        {
            var legacyPath = Path.Combine(storage, "jwt.key");
            var key = File.Exists(legacyPath) ? File.ReadAllBytes(legacyPath) : RandomNumberGenerator.GetBytes(32);
            if (key.Length != 32)
                throw new InvalidOperationException("Файл jwt.key повреждён. Укажите рабочий ключ в Jwt:Key.");

            var temp = Path.Combine(storage, $"jwt-{Guid.NewGuid():N}.tmp");
            try
            {
                var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
                if (!OperatingSystem.IsWindows())
                    options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                using (var stream = new FileStream(temp, options))
                {
                    JsonSerializer.Serialize(stream, new { Jwt = new { Key = encodingPrefix + Base64UrlEncoder.Encode(key) } });
                    stream.Flush(flushToDisk: true);
                }

                try { File.Move(temp, path); }
                catch (IOException) when (File.Exists(path)) { } // Another startup published its settings.
            }
            finally
            {
                File.Delete(temp);
            }
        }

        using var settings = JsonDocument.Parse(File.ReadAllBytes(path));
        var stored = settings.RootElement.GetProperty("Jwt").GetProperty("Key").GetString();
        if (stored is null || !stored.StartsWith(encodingPrefix, StringComparison.Ordinal))
            throw new InvalidOperationException("Локальный appsettings.json не содержит сгенерированный Jwt:Key.");

        var signingKey = Base64UrlEncoder.DecodeBytes(stored[encodingPrefix.Length..]);
        if (signingKey.Length != 32)
            throw new InvalidOperationException("Локальный appsettings.json содержит повреждённый Jwt:Key.");
        return signingKey;
    }
}

public sealed record JwtSettings(string Issuer, string Audience, TimeSpan Lifetime, SymmetricSecurityKey Key);

internal sealed class BearerOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (context.MethodInfo.GetCustomAttribute<AllowAnonymousAttribute>() is not null ||
            !context.MethodInfo.DeclaringType!.IsDefined(typeof(AuthorizeAttribute), inherit: true))
            return;

        operation.Security.Add(new OpenApiSecurityRequirement
        {
            [new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Id = "Bearer", Type = ReferenceType.SecurityScheme }
            }] = Array.Empty<string>()
        });
    }
}
