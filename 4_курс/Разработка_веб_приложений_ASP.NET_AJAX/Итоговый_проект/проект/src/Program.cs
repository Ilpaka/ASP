using Kanban;
using Kanban.Data;
using Kanban.Rest;
using Kanban.Workspace;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

var contentRoot = Directory.GetCurrentDirectory();
var siblingAssets = Path.GetFullPath(Path.Combine(contentRoot, "..", "wwwroot"));
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    WebRootPath = Directory.Exists(siblingAssets) ? siblingAssets : "wwwroot"
});
var storage = Path.GetFullPath(builder.Configuration["StoragePath"] ?? "App_Data", builder.Environment.ContentRootPath);
Directory.CreateDirectory(storage);
builder.Services.AddDbContext<Db>(options =>
    options.UseSqlite(Db.ConnectionString(Path.Combine(storage, "kanban.db"))));
builder.Services.AddDataProtection()
    .SetApplicationName("Kanban")
    .PersistKeysToFileSystem(Directory.CreateDirectory(Path.Combine(storage, "keys")));
builder.Services.AddKanbanIdentity(builder.Configuration);
builder.AddKanbanRest(storage);
builder.Services.AddSignalR();
builder.Services.AddScoped<WorkspaceAccess>();
builder.Services.AddScoped<BoardEvents>();
builder.Services.AddScoped<WorkspaceMutations>();

var app = builder.Build();
app.UseKanbanSecurity();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseKanbanRest();
app.MapRazorPages();
app.MapHub<BoardHub>("/hubs/board");
app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));
await Seed.InitializeAsync(app.Services);
await app.RunAsync();

public partial class Program { }
