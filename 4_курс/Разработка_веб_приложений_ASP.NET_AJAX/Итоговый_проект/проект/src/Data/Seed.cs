using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Kanban.Data;

public static class Seed
{
    private static readonly (string UserName, string Name, string Password, string Role)[] DemoUsers =
    [
        ("demo", "Анна Морозова", "KanbanDemo42!", "User"),
        ("member", "Илья Соколов", "KanbanMember42!", "User"),
        ("admin", "Мария Волкова", "KanbanAdmin42!", "Admin"),
        ("mila", "Мила Орлова", "KanbanMila42!", "User"),
        ("kirill", "Кирилл Белов", "KanbanKirill42!", "User")
    ];

    public static async Task InitializeAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Db>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        await db.Database.MigrateAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();

        foreach (var role in new[] { "Admin", "User" })
        {
            if (!await roles.RoleExistsAsync(role))
                RequireSuccess(await roles.CreateAsync(new IdentityRole(role)));
        }

        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (username, name, password, role) in DemoUsers)
        {
            var user = await users.FindByNameAsync(username);
            if (user is null)
            {
                user = new AppUser { UserName = username, Name = name, Email = username + "@kanban.local", EmailConfirmed = true };
                RequireSuccess(await users.CreateAsync(user, password));
            }

            if (!await users.IsInRoleAsync(user, role))
                RequireSuccess(await users.AddToRoleAsync(user, role));

            ids[username] = user.Id;
        }

        if (!await db.Projects.AnyAsync(project => project.Id == "orbita"))
        {
            AddProjects(db, ids);
            await db.SaveChangesAsync();
        }

        await transaction.CommitAsync();
    }

    private static void AddProjects(Db db, IReadOnlyDictionary<string, string> ids)
    {
        db.Projects.AddRange(
            new Project { Id = "orbita", Key = "ORB", NextIssueNumber = 114, Name = "Орбита", Description = "Команда развивает личный кабинет и сценарий первого запуска.", CreatorId = ids["demo"] },
            new Project { Id = "pulse", Key = "PLS", NextIssueNumber = 102, Name = "Пульс", Description = "Уведомления и лента событий для редакторов.", CreatorId = ids["admin"] },
            new Project { Id = "atelier", Key = "ATL", NextIssueNumber = 102, Name = "Ателье", Description = "Библиотека компонентов для веб-продуктов.", CreatorId = ids["mila"] });

        db.ProjectMembers.AddRange(
            new ProjectMember { ProjectId = "orbita", UserId = ids["demo"], Role = "owner" },
            new ProjectMember { ProjectId = "orbita", UserId = ids["member"], Role = "member" },
            new ProjectMember { ProjectId = "orbita", UserId = ids["admin"], Role = "member" },
            new ProjectMember { ProjectId = "orbita", UserId = ids["mila"], Role = "member" },
            new ProjectMember { ProjectId = "orbita", UserId = ids["kirill"], Role = "member" },
            new ProjectMember { ProjectId = "pulse", UserId = ids["admin"], Role = "owner" },
            new ProjectMember { ProjectId = "pulse", UserId = ids["kirill"], Role = "member" },
            new ProjectMember { ProjectId = "atelier", UserId = ids["mila"], Role = "owner" },
            new ProjectMember { ProjectId = "atelier", UserId = ids["kirill"], Role = "member" });

        db.Boards.AddRange(
            new Board { Id = "orbita-product", ProjectId = "orbita", Name = "Команда продукта" },
            new Board { Id = "orbita-support", ProjectId = "orbita", Name = "Поддержка" },
            new Board { Id = "pulse-delivery", ProjectId = "pulse", Name = "Доставка уведомлений" },
            new Board { Id = "pulse-editorial", ProjectId = "pulse", Name = "Редакторская команда" },
            new Board { Id = "atelier-library", ProjectId = "atelier", Name = "Компоненты" });

        var monday = new DateOnly(2026, 12, 7);
        db.Sprints.AddRange(
            MakeSprint("orbita-sprint-07", "orbita-product", "Спринт 07", "Подготовить новый сценарий первого входа и проверку профиля.", "active", monday),
            MakeSprint("orbita-sprint-08", "orbita-product", "Спринт 08", "Добавить настройки уведомлений и выгрузку данных.", "planned", monday.AddDays(14)),
            MakeSprint("orbita-sprint-06", "orbita-product", "Спринт 06", "Обновить навигацию личного кабинета.", "closed", monday.AddDays(-14)),
            MakeSprint("pulse-sprint-03", "pulse-delivery", "Спринт 03", "Обновить шаблоны доставки.", "active", monday),
            MakeSprint("atelier-sprint-01", "atelier-library", "Спринт 01", "Собрать базовые компоненты.", "planned", monday.AddDays(7)));

        var entries = new (string Title, string Description, string Status, string Priority, string Type, string Creator, string? Assignee)[]
        {
            ("Экран первого входа", "Показать шаги настройки сразу после первого входа. На мобильном экране сохранить порядок шагов.", "todo", "high", "story", "demo", "mila"),
            ("Добавить пустое состояние профиля", "Подсказать, какие поля стоит заполнить, пока у пользователя нет данных в профиле.", "todo", "medium", "task", "demo", "member"),
            ("Уточнить тексты писем", "Согласовать тему и верхний абзац письма с командой поддержки.", "todo", "low", "task", "member", null),
            ("Настроить вход по ссылке", "Проверить срок действия ссылки и показать понятную ошибку, если она истекла.", "inProgress", "high", "story", "demo", "member"),
            ("Исправить загрузку аватара", "Устранить сбой при загрузке HEIC с телефона.", "inProgress", "urgent", "bug", "member", "kirill"),
            ("Проверить форму редактирования профиля", "Прогнать форму с коротким именем, апострофом и уже существующим адресом.", "review", "medium", "task", "demo", "mila"),
            ("События аналитики первого запуска", "Зафиксировать начало, завершение и пропуск шагов в единой схеме событий.", "review", "high", "task", "member", "demo"),
            ("Подготовить макеты настроек", "Добавить состояния новых и заполненных настроек в рабочий файл.", "done", "medium", "story", "demo", "mila"),
            ("Обновить правила проверки полей", "Договориться о допустимых символах и об одинаковых подсказках для браузера и сервера.", "done", "low", "task", "demo", "kirill"),
            ("История входов в аккаунт", "Вывести список устройств и время последних входов.", "todo", "medium", "story", "demo", null),
            ("Экспорт настроек пользователя", "Сформировать машиночитаемый файл с настройками.", "todo", "low", "task", "member", null),
            ("Сократить пункты в меню", "Свести настройки профиля и безопасности в один раздел.", "done", "medium", "task", "demo", "member"),
            ("Настройки уведомлений", "Добавить переключатели для писем и уведомлений внутри приложения.", "todo", "high", "story", "demo", "mila")
        };

        for (var index = 0; index < entries.Length; index++)
        {
            var (title, description, status, priority, type, creator, assignee) = entries[index];
            var sprint = index switch
            {
                < 9 => "orbita-sprint-07",
                11 => "orbita-sprint-06",
                12 => "orbita-sprint-08",
                _ => null
            };
            db.Tasks.Add(new WorkItem
            {
                Id = $"orbita-task-{index + 1:d2}", Key = $"ORB-{index + 101}", BoardId = "orbita-product", SprintId = sprint,
                Title = title, Description = description, Status = status, Priority = priority, Type = type,
                CreatorId = ids[creator], AssigneeId = assignee is null ? null : ids[assignee],
                CreatedAt = new DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.Zero).AddMinutes(index)
            });
        }

        db.Tasks.AddRange(
            new WorkItem { Id = "pulse-task-01", Key = "PLS-101", BoardId = "pulse-delivery", SprintId = "pulse-sprint-03", Title = "Проверить очередь повторов", Description = "Проверить повторную доставку при временной ошибке.", CreatorId = ids["admin"] },
            new WorkItem { Id = "atelier-task-01", Key = "ATL-101", BoardId = "atelier-library", SprintId = "atelier-sprint-01", Title = "Компонент выбора даты", Description = "Подготовить состояния и клавиатурное управление.", CreatorId = ids["mila"] });

        var comments = new[]
        {
            "Первый шаг уже согласован с командой поддержки.",
            "В пустом состоянии оставим одну подсказку и одну кнопку.",
            "Заголовок письма проверим на мобильном экране.",
            "Нужно добавить тест на истёкшую ссылку.",
            "Сбой стабильно воспроизводится на файлах HEIC."
        };
        for (var index = 0; index < comments.Length; index++)
        {
            db.Comments.Add(new TaskComment
            {
                Id = $"comment-{index + 1:d2}", TaskId = $"orbita-task-{index + 1:d2}", AuthorId = ids["member"],
                Body = comments[index], CreatedAt = new DateTimeOffset(2026, 12, 8, 10, index, 0, TimeSpan.Zero)
            });
        }
    }

    private static Sprint MakeSprint(string id, string board, string name, string goal, string status, DateOnly start) =>
        new() { Id = id, BoardId = board, Name = name, Goal = goal, Status = status, StartDate = start, EndDate = start.AddDays(11) };

    private static void RequireSuccess(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException(string.Join(", ", result.Errors.Select(error => error.Description)));
    }
}
