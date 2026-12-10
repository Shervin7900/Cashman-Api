using Cashman.Api.Contracts;
using Cashman.Api.Domain.Entities;
using Cashman.Api.Infrastructure;
using Cashman.Api.Infrastructure.Errors;
using Cashman.Api.Infrastructure.Persistence;
using Cashman.Api.Infrastructure.Security;
using BaseApi.Domain.Common;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace Cashman.Api.Features.Notifications;

// ---------- Requests ----------

public sealed class ListNotificationsRequest
{
    /// <summary>all (default) or unread.</summary>
    public string? Scope { get; set; }
}

// ---------- Endpoints ----------

public sealed class ListNotificationsEndpoint(CashmanDbContext db)
    : Endpoint<ListNotificationsRequest, Result<NotificationListDto>>
{
    public override void Configure()
    {
        Get("/api/notifications");
        Description(x => x
            .WithTags("Cashman - Notifications")
            .WithSummary("Notification center grouped by day")
            .WithDescription(
                "Returns the notification center grouped into Today, Yesterday and Earlier, newest " +
                "first. The `unreadCount` always counts every unread notification, regardless of scope.\n\n" +
                "**Query parameters**\n" +
                "- `scope` - `all` (default) or `unread`.\n\n" +
                "**Errors** - `400` `notification.scope_invalid` when scope is neither `all` nor `unread`.")
            .Produces<Result<NotificationListDto>>(200)
            .Produces<Result>(400));
    }

    public override async Task HandleAsync(ListNotificationsRequest req, CancellationToken ct)
    {
        var scope = string.IsNullOrWhiteSpace(req.Scope) ? "all" : req.Scope.Trim().ToLowerInvariant();
        if (scope is not ("all" or "unread"))
        {
            await Send.ResponseAsync(Result<NotificationListDto>.Failure(ApiErrors.NotificationScopeInvalid()), 400, ct);
            return;
        }

        var userId = HttpContext.User.GetUserId();

        var query = db.Notifications.AsNoTracking().Where(n => n.UserId == userId);
        if (scope == "unread") query = query.Where(n => !n.IsRead);

        var rows = await query.OrderByDescending(n => n.OccurredAt).ToListAsync(ct);
        var unreadCount = await db.Notifications.AsNoTracking().CountAsync(n => n.UserId == userId && !n.IsRead, ct);

        var groups = rows
            .GroupBy(n => CashmanTime.NotificationGroupLabel(n.OccurredAt))
            .Select(g => new NotificationGroupDto(
                g.Key,
                g.Select(n => new NotificationDto(
                    n.Id, n.Type, n.Title, n.Body, n.IconTone, n.IsRead, n.OccurredAt, CashmanTime.Relative(n.OccurredAt)))
                    .ToList()))
            .ToList();

        await Send.ResponseAsync(Result<NotificationListDto>.Success(new NotificationListDto(scope, unreadCount, groups)), 200, ct);
    }
}

public sealed class MarkNotificationReadEndpoint(CashmanDbContext db)
    : EndpointWithoutRequest<Result<NotificationReadDto>>
{
    public override void Configure()
    {
        Post("/api/notifications/{id}/read");
        Description(x => x
            .WithTags("Cashman - Notifications")
            .WithSummary("Mark one notification as read")
            .WithDescription(
                "Marks one notification as read and returns its id, the new read flag and the new unread " +
                "count. The id is taken from the route.\n\n" +
                "**Errors** - `400` invalid id; `404` the notification does not belong to you.")
            .Produces<Result<NotificationReadDto>>(200)
            .Produces<Result>(400)
            .Produces<Result>(404));
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        if (!Guid.TryParse(HttpContext.Request.RouteValues["id"]?.ToString(), out var id))
        {
            await Send.ResponseAsync(Result<NotificationReadDto>.Failure(ApiErrors.NotificationIdInvalid()), 400, ct);
            return;
        }

        var userId = HttpContext.User.GetUserId();
        var notification = await db.Notifications.FirstOrDefaultAsync(n => n.Id == id && n.UserId == userId, ct);
        if (notification is null)
        {
            await Send.ResponseAsync(Result<NotificationReadDto>.Failure(ApiErrors.NotificationNotFound()), 404, ct);
            return;
        }

        notification.IsRead = true;
        await db.SaveChangesAsync(ct);

        var unread = await db.Notifications.AsNoTracking().CountAsync(n => n.UserId == userId && !n.IsRead, ct);
        await Send.ResponseAsync(Result<NotificationReadDto>.Success(new NotificationReadDto(notification.Id, true, unread)), 200, ct);
    }
}

public sealed class MarkNotificationUnreadEndpoint(CashmanDbContext db)
    : EndpointWithoutRequest<Result<NotificationReadDto>>
{
    public override void Configure()
    {
        Post("/api/notifications/{id}/unread");
        Description(x => x
            .WithTags("Cashman - Notifications")
            .WithSummary("Mark one notification as unread (undo)")
            .WithDescription(
                "Marks one notification as unread again, backing the Undo action, and returns the new " +
                "unread count. The id is taken from the route.\n\n" +
                "**Errors** - `400` invalid id; `404` the notification does not belong to you.")
            .Produces<Result<NotificationReadDto>>(200)
            .Produces<Result>(400)
            .Produces<Result>(404));
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        if (!Guid.TryParse(HttpContext.Request.RouteValues["id"]?.ToString(), out var id))
        {
            await Send.ResponseAsync(Result<NotificationReadDto>.Failure(ApiErrors.NotificationIdInvalid()), 400, ct);
            return;
        }

        var userId = HttpContext.User.GetUserId();
        var notification = await db.Notifications.FirstOrDefaultAsync(n => n.Id == id && n.UserId == userId, ct);
        if (notification is null)
        {
            await Send.ResponseAsync(Result<NotificationReadDto>.Failure(ApiErrors.NotificationNotFound()), 404, ct);
            return;
        }

        notification.IsRead = false;
        await db.SaveChangesAsync(ct);

        var unread = await db.Notifications.AsNoTracking().CountAsync(n => n.UserId == userId && !n.IsRead, ct);
        await Send.ResponseAsync(Result<NotificationReadDto>.Success(new NotificationReadDto(notification.Id, false, unread)), 200, ct);
    }
}

public sealed class MarkAllNotificationsReadEndpoint(CashmanDbContext db) : EndpointWithoutRequest<Result<int>>
{
    public override void Configure()
    {
        Post("/api/notifications/read-all");
        Description(x => x
            .WithTags("Cashman - Notifications")
            .WithSummary("Mark every notification as read")
            .WithDescription(
                "Marks every unread notification of the signed-in user as read and returns how many " +
                "changed.")
            .Produces<Result<int>>(200));
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var userId = HttpContext.User.GetUserId();
        var unread = await db.Notifications
            .Where(n => n.UserId == userId && !n.IsRead)
            .ToListAsync(ct);

        foreach (var notification in unread) notification.IsRead = true;
        await db.SaveChangesAsync(ct);

        await Send.ResponseAsync(Result<int>.Success(unread.Count, "All notifications marked as read."), 200, ct);
    }
}
