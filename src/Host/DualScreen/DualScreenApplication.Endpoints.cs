using System.Net;
using ALKAROS.Host.Observability.SecurityDetectors;
using System.Globalization;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using ALKAROS.Identity.Authentication;
using ALKAROS.Identity.Authorization;
using ALKAROS.Identity.Authorization.Catalog;
using ALKAROS.Identity.Authorization.Offline;
using ALKAROS.Identity.DeviceSessions;
using ALKAROS.Security.IdentityHardening;
using ALKAROS.Kitchen.Routing;
using ALKAROS.Kitchen.TicketLifecycle;
using ALKAROS.Orders.OrderAggregate;
using ALKAROS.Orders.SubmitOrder;
using ALKAROS.Host.Composition;
using ALKAROS.Host.Composition.Modules;
using ALKAROS.Host.Experience.Billing;
using ALKAROS.Host.Experience.Catalog;
using ALKAROS.Host.Experience.KitchenOperations;
using ALKAROS.Host.Experience.Orders;
using ALKAROS.Host.Experience.Tables;
using ALKAROS.Host.Outbox;
using ALKAROS.Settings.GarsonFeatureToggles;
using ALKAROS.Settings.ReservationStation;
using ALKAROS.Settings.TypedSettings;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ALKAROS.Host.DualScreen;

public static partial class DualScreenApplication
{
    // V1-RMD-1269 (F0140): these calls must work on a locked session: unlock with the PIN, read the lock, sign out
    // and sign in again. Every other API or hub request that presents a locked session gets 423.
    private static readonly string[] LockExemptPaths =
    [
        "/api/v1/auth/unlock",
        "/api/v1/auth/lock-status",
        "/api/v1/auth/logout",
        "/api/v1/auth/login",
    ];

    private static void UseSessionLock(WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            var path = context.Request.Path;
            var guarded = path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
                || path.StartsWithSegments("/hubs", StringComparison.OrdinalIgnoreCase);
            if (!guarded || Array.Exists(LockExemptPaths, exempt => path.Equals(exempt, StringComparison.OrdinalIgnoreCase))
                || !await PresentedSessionLockedAsync(context))
            {
                await next();
                return;
            }

            await Error(context, StatusCodes.Status423Locked, "SESSION_LOCKED", "Ekran kilitli. Devam etmek için PIN girin.")
                .ExecuteAsync(context);
        });
    }

    /// <summary>
    /// Every session cookie the request presents is checked, so dropping one cookie cannot route around a locked
    /// session that the other cookie still carries.
    /// </summary>
    private static async Task<bool> PresentedSessionLockedAsync(HttpContext context)
    {
        var store = context.RequestServices.GetRequiredService<DualScreenStore>();
        foreach (var cookieName in new[] { CashierCookieName, CatalogManagementEndpoints.ManagerCookieName })
        {
            var session = await store.FindSessionAsync(context.Request.Cookies[cookieName], context.RequestAborted);
            if (session is { Locked: true })
                return true;
        }

        return false;
    }

    private static void MapApi(WebApplication app)
    {
        app.MapGet("/health/ready", async (DualScreenStore store, CancellationToken cancellationToken) =>
        {
            await store.CheckReadyAsync(cancellationToken);
            return Results.Ok(new { status = "Ready" });
        });

        app.MapPost("/api/v1/auth/login", async (
            LoginRequest request,
            HttpContext context,
            SuspiciousLoginAuditingAuthenticationService authentication,
            IDeviceSessionService sessions,
            DualScreenStore store,
            IRoleRepository roles,
            IOfflineAuthorityBudgetService offlineBudgets,
            IUserStore users,
            [Microsoft.AspNetCore.Mvc.FromServices] SecurityBurstDetectors? securityDetectors,
            CancellationToken cancellationToken) =>
        {
            if (request.TerminalId == Guid.Empty
                || string.IsNullOrWhiteSpace(request.Username)
                || string.IsNullOrEmpty(request.Password))
            {
                return Error(context, StatusCodes.Status400BadRequest, "VALIDATION_FAILED", "Giriş bilgileri geçersiz.");
            }

            var result = await authentication.LoginAsync(
                request.Username.Trim(), request.Password, DateTimeOffset.UtcNow, cancellationToken);
            if (result is not LoginSuccess success)
            {
                securityDetectors?.LoginFailures.Record(SecurityBurstDetectors.TerminalLabel(request.TerminalId));
                return Error(context, StatusCodes.Status401Unauthorized, "INVALID_CREDENTIALS", "Kullanıcı adı veya parola hatalı.");
            }

            // V1-RMD-406 (V1-RMD-399 H-01): every staff session lives SessionTokenIssuer.DefaultLifetime (8 h,
            // V1-IAM-031); the literal 12 h here used to override that decision.
            var deviceId = $"cashier:{request.TerminalId:D}";
            var terminalKeyCookie = TerminalKeyCookieName(request.TerminalId);
            var (keyResult, newTerminalKey) = await store.ClaimTerminalKeyAsync(
                request.TerminalId, context.Request.Cookies[terminalKeyCookie], cancellationToken);
            if (keyResult == TerminalKeyResult.Rejected)
            {
                securityDetectors?.LoginFailures.Record(SecurityBurstDetectors.TerminalLabel(request.TerminalId));
                return Error(context, StatusCodes.Status403Forbidden, "TERMINAL_KEY_MISMATCH",
                    "Bu terminal başka bir tarayıcıya bağlı. Yönetici, Güvenlik ekranından terminali sıfırlamalıdır.");
            }

            if (newTerminalKey is not null)
                AppendCookie(context, terminalKeyCookie, newTerminalKey, DateTimeOffset.UtcNow.Add(TerminalKeyLifetime));
            // V1-RMD-1269: a locked session of another user in this browser is ended, so signing in as someone
            // else cannot leave the previous person's locked session behind.
            foreach (var cookieName in new[] { CashierCookieName, CatalogManagementEndpoints.ManagerCookieName })
            {
                var previous = await store.FindSessionAsync(context.Request.Cookies[cookieName], cancellationToken);
                if (previous is { Locked: true } && previous.UserId != success.UserId)
                    await sessions.RevokeAsync(previous.SessionId, cancellationToken);
            }

            await sessions.RevokeDeviceAsync(success.UserId, deviceId, cancellationToken);
            var (session, rawToken) = await sessions.CreateSessionAsync(
                success.UserId, deviceId, SessionTokenIssuer.DefaultLifetime, cancellationToken);
            AppendCookie(context, CashierCookieName, rawToken, session.ExpiresAt);
            var capabilities = await roles.GetPermissionCodesForUserAsync(success.UserId, cancellationToken);
            await sessions.RevokeDeviceAsync(success.UserId, $"manager:{request.TerminalId:D}", cancellationToken);
            await sessions.RevokeDeviceAsync(success.UserId, $"supervisor:{request.TerminalId:D}", cancellationToken);
            // V1-RMD-403 (V1-RMD-399 H-03): a floor supervisor (the "sef garson" role) holds reports.view but never
            // catalog.manage (model §3 decision 3); without a supervisor: session the grant-decision surface and
            // every other allowSupervisor area stayed unreachable for them. Manager-only areas still refuse it.
            var managementDevice = capabilities.Contains(CatalogManagementEndpoints.ManagePermission, StringComparer.Ordinal)
                ? $"manager:{request.TerminalId:D}"
                : capabilities.Contains(ApplicationPermissions.ReportsView, StringComparer.Ordinal)
                    ? $"supervisor:{request.TerminalId:D}"
                    : null;
            if (managementDevice is not null)
            {
                var (managerSession, managerToken) = await sessions.CreateSessionAsync(
                    success.UserId, managementDevice, SessionTokenIssuer.DefaultLifetime, cancellationToken);
                AppendCookie(context, CatalogManagementEndpoints.ManagerCookieName, managerToken, managerSession.ExpiresAt);
            }
            else
            {
                context.Response.Cookies.Delete(CatalogManagementEndpoints.ManagerCookieName);
            }

            // V1-IAM-025 (C2): the device leaves the login exchange with its
            // bounded offline authority budget already in hand — no separate
            // round trip is needed before it can go offline (model §5). A
            // user with no floor role (should not happen in practice) simply
            // gets no offline budget; that is not a login failure.
            object? offlineBudget = null;
            // V1-RMD-408: the governing (most restrictive) role, the same one the grant endpoints evaluate.
            var governingRole = await roles.GetGoverningRoleForUserAsync(success.UserId, cancellationToken);
            // V1-RMD-175: found by the 2026-09-10 Garson audit — reuses the
            // exact same role lookup already done here for the offline
            // budget, so #userRole on the client has a real name to show
            // from the moment of sign-in rather than only after the next
            // /auth/session poll.
            if (governingRole is not null)
            {
                var budget = await offlineBudgets.IssueAsync(
                    success.UserId, governingRole.Code, session.SessionId, cancellationToken: cancellationToken);
                offlineBudget = new
                {
                    budgetId = budget.BudgetId,
                    // The reconnect endpoint requires RequesterRoleCode on every replayed action and
                    // checks it against this same governing role; no other response carries the code.
                    roleCode = governingRole.Code,
                    expiresAt = budget.ExpiresAt,
                    lines = budget.Lines.Select(line => new
                    {
                        permissionCode = line.PermissionCode,
                        limitAmount = line.LimitAmount,
                        maxCount = line.MaxCount,
                    }),
                };
            }

            return Results.Ok(new
            {
                userId = success.UserId,
                displayName = success.DisplayName,
                roleName = governingRole?.Name,
                terminalId = request.TerminalId,
                capabilities,
                offlineBudget,
                pinSet = (await users.GetByIdAsync(success.UserId, cancellationToken))?.PinHash is not null,
            });
        }).RequireRateLimiting("login");

        app.MapGet("/api/v1/auth/session", async (
            Guid terminalId,
            HttpContext context,
            DualScreenStore store,
            IRoleRepository roles,
            IUserStore users,
            CancellationToken cancellationToken) =>
        {
            var principal = await RequireCashierAsync(context, terminalId, store, cancellationToken);
            var capabilities = await roles.GetPermissionCodesForUserAsync(principal.UserId, cancellationToken);
            // V1-RMD-175: found by the 2026-09-10 Garson audit — this
            // response never carried the user's role at all, so the
            // waiter client's own #userRole element had nothing to read
            // and stayed on its static "Garson" HTML default regardless
            // of who actually signed in (a supervisor's own screen still
            // said "Garson"). A user's governing role's display name (V1-RMD-408)
            // is the same source the comp/void grant endpoints already
            // use to resolve "the requester's role" for the same user id.
            var role = await roles.GetGoverningRoleForUserAsync(principal.UserId, cancellationToken);
            return Results.Ok(new
            {
                userId = principal.UserId,
                displayName = principal.DisplayName,
                roleName = role?.Name,
                terminalId,
                capabilities,
                pinSet = (await users.GetByIdAsync(principal.UserId, cancellationToken))?.PinHash is not null,
                terminalName = await store.GetTerminalNameAsync(terminalId, cancellationToken),
            });
        }).RequireRateLimiting("terminal-read");

        // V1-RMD-151: unlocking an idle device. Requires a valid session
        // already — the PIN is not a credential, it only proves the same
        // person is still holding the device. Without a session this is a
        // plain 401 and the client falls back to a full sign-in.
        app.MapPost("/api/v1/auth/unlock", async (
            Guid terminalId,
            UnlockRequest request,
            HttpContext context,
            DualScreenStore store,
            AuthenticationService authentication,
            SessionRotationService rotation,
            IDeviceSessionService sessions,
            CancellationToken cancellationToken) =>
        {
            var principal = await RequireCashierAsync(context, terminalId, store, cancellationToken);
            if (request is null || string.IsNullOrWhiteSpace(request.Pin))
                return Results.BadRequest(new { error = new { code = "VALIDATION_FAILED", message = "PIN boş olamaz." } });

            var result = await authentication.UnlockAsync(
                principal.UserId, request.Pin, DateTimeOffset.UtcNow, cancellationToken);

            if (result is UnlockSuccess)
            {
                // V1-RMD-277: a correct PIN re-establishes who is holding the device, so the
                // session token is replaced (same terminal, a fresh staff-session life). A token that leaked
                // while the screen was locked or the tablet was unattended stops working here.
                var (session, rawToken) = await rotation.RotateAsync(
                    principal.UserId, $"cashier:{terminalId:D}", context.Request.Cookies[CashierCookieName]!,
                    SessionTokenIssuer.DefaultLifetime, cancellationToken);
                AppendCookie(context, CashierCookieName, rawToken, session.ExpiresAt);

                // V1-RMD-1269: a locked manager/supervisor session presented with this device is ended too; the
                // user signs in again for management screens.
                var managerSession = await store.FindSessionAsync(
                    context.Request.Cookies[CatalogManagementEndpoints.ManagerCookieName], cancellationToken);
                if (managerSession is { Locked: true })
                {
                    await sessions.RevokeAsync(managerSession.SessionId, cancellationToken);
                    context.Response.Cookies.Delete(CatalogManagementEndpoints.ManagerCookieName);
                }
            }

            if (result is UnlockFailure { Reason: UnlockFailureReason.LockedOut })
            {
                // The lock lives on the server: a locked device loses its session, so a reload or a hand-made request
                // with the same cookie cannot skip the PIN. Signing in with the password starts a fresh session.
                await sessions.RevokeDeviceAsync(principal.UserId, $"cashier:{terminalId:D}", cancellationToken);
                context.Response.Cookies.Delete(CashierCookieName);
            }

            return result switch
            {
                UnlockSuccess success => Results.Ok(new { userId = success.UserId, displayName = success.DisplayName }),
                UnlockFailure { Reason: UnlockFailureReason.LockedOut } => Results.Json(
                    new { error = new { code = "PIN_LOCKED", message = "Çok fazla hatalı deneme. Kullanıcı adı ve şifreyle giriş yapın." } },
                    statusCode: StatusCodes.Status423Locked),
                UnlockFailure { Reason: UnlockFailureReason.PinNotSet } => Results.Json(
                    new { error = new { code = "PIN_NOT_SET", message = "Bu kullanıcı için PIN tanımlı değil." } },
                    statusCode: StatusCodes.Status409Conflict),
                _ => Results.Json(
                    new { error = new { code = "INVALID_PIN", message = "PIN hatalı." } },
                    statusCode: StatusCodes.Status401Unauthorized),
            };
        }).RequireRateLimiting("terminal-read");

        // V1-RMD-1269: locks every session the request presents. Refused without a PIN, so a device is never locked
        // into a state where only a full sign-in could bring it back.
        app.MapPost("/api/v1/auth/lock", async (
            Guid terminalId,
            HttpContext context,
            DualScreenStore store,
            IUserStore users,
            IDeviceSessionService sessions,
            CancellationToken cancellationToken) =>
        {
            var principal = await RequireCashierAsync(context, terminalId, store, cancellationToken);
            if ((await users.GetByIdAsync(principal.UserId, cancellationToken))?.PinHash is null)
            {
                return Results.Json(
                    new { error = new { code = "PIN_NOT_SET", message = "Bu kullanıcı için PIN tanımlı değil." } },
                    statusCode: StatusCodes.Status409Conflict);
            }

            foreach (var cookieName in new[] { CashierCookieName, CatalogManagementEndpoints.ManagerCookieName })
            {
                var presented = await store.FindSessionAsync(context.Request.Cookies[cookieName], cancellationToken);
                if (presented is not null)
                    await sessions.LockAsync(presented.SessionId, cancellationToken);
            }

            return Results.Ok(new { locked = true });
        }).RequireRateLimiting("terminal-write");

        app.MapGet("/api/v1/auth/lock-status", async (
            Guid terminalId,
            HttpContext context,
            DualScreenStore store,
            CancellationToken cancellationToken) =>
        {
            await RequireCashierAsync(context, terminalId, store, cancellationToken);
            return Results.Ok(new { locked = await PresentedSessionLockedAsync(context) });
        }).RequireRateLimiting("terminal-read");

        // V1-RMD-151: setting or clearing one's own PIN. The current password
        // is required on top of the session, so a device someone left unlocked
        // is not enough to plant a PIN on that account.
        app.MapPost("/api/v1/auth/pin", async (
            Guid terminalId,
            SetPinRequest request,
            HttpContext context,
            DualScreenStore store,
            AuthenticationService authentication,
            CancellationToken cancellationToken) =>
        {
            var principal = await RequireCashierAsync(context, terminalId, store, cancellationToken);
            if (request is null || string.IsNullOrWhiteSpace(request.CurrentPassword))
                return Results.BadRequest(new { error = new { code = "VALIDATION_FAILED", message = "Mevcut şifre gereklidir." } });
            if (request.Pin is not null && !IsAcceptablePin(request.Pin))
                return Results.BadRequest(new { error = new { code = "VALIDATION_FAILED", message = "PIN 4 ile 12 rakam arasında olmalı; 1111 ya da 1234 gibi tahmin edilebilir PIN kabul edilmez." } });

            var applied = await authentication.SetPinAsync(
                principal.UserId, request.CurrentPassword, request.Pin, DateTimeOffset.UtcNow, cancellationToken);

            return applied
                ? Results.Ok(new { pinSet = request.Pin is not null })
                : Results.Json(
                    new { error = new { code = "INVALID_CREDENTIALS", message = "Şifre hatalı." } },
                    statusCode: StatusCodes.Status401Unauthorized);
        }).RequireRateLimiting("terminal-read");

        app.MapGet("/api/v1/auth/session/current", async (
            HttpContext context,
            DualScreenStore store,
            IRoleRepository roles,
            CancellationToken cancellationToken) =>
        {
            var cashierToken = context.Request.Cookies[CashierCookieName];
            var principal = await store.AuthenticateCashierByCookieAsync(cashierToken, cancellationToken);
            if (principal is null)
                throw new DualScreenUnauthorizedException("Cashier authentication is required.");
            var capabilities = await roles.GetPermissionCodesForUserAsync(principal.UserId, cancellationToken);
            return Results.Ok(new
            {
                userId = principal.UserId,
                displayName = principal.DisplayName,
                terminalId = principal.TerminalId,
                capabilities,
            });
        }).RequireRateLimiting("terminal-read");

        app.MapGet("/api/v1/terminals/{terminalId:guid}/runtime-configuration", async (
            Guid terminalId,
            HttpContext context,
            DualScreenStore store,
            ISettingsService settings,
            CancellationToken cancellationToken) =>
        {
            await RequireCashierAsync(context, terminalId, store, cancellationToken);
            var kitchenStationId = Environment.GetEnvironmentVariable(KitchenStationEnvironmentVariable)?.Trim();
            if (string.IsNullOrWhiteSpace(kitchenStationId))
            {
                throw new InvalidOperationException(
                    $"{KitchenStationEnvironmentVariable} is required before kitchen operations are enabled.");
            }

            var customerDisplayUrl = Environment
                .GetEnvironmentVariable(CustomerDisplayOriginUrlEnvironmentVariable)?.Trim();
            // V1-SET-003: whether this deployment has a dedicated Reservation
            // Station screen — PosTerminal shows/hides the /reservations link
            // accordingly. The underlying tables.reserve permission model is
            // unaffected either way (the cashier's own floor-plan screen
            // already gates its "Rezervasyon al" action on it regardless).
            var reservationStationEnabled = await ReservationStationSetting.IsEnabledAsync(settings, cancellationToken);

            // V1-SET-004: every optional Garson feature's per-deployment
            // on/off, in one round trip — WaiterPwa fetches this once at
            // login and hides the corresponding UI for whatever is off,
            // the same way PosTerminal already does for
            // reservationStationEnabled above.
            var toggles = await GarsonFeatureToggles.GetAllAsync(settings, cancellationToken);
            var garsonFeatures = new
            {
                courseManagement = toggles[GarsonFeature.CourseManagement],
                seatAssignment = toggles[GarsonFeature.SeatAssignment],
                personalCompBudget = toggles[GarsonFeature.PersonalCompBudget],
                shiftHandoffNotes = toggles[GarsonFeature.ShiftHandoffNotes],
                helpRequest = toggles[GarsonFeature.HelpRequest],
                guestLiveBill = toggles[GarsonFeature.GuestLiveBill],
                voluntaryTip = toggles[GarsonFeature.VoluntaryTip],
                shiftSummary = toggles[GarsonFeature.ShiftSummary],
                partySize = toggles[GarsonFeature.PartySize],
            };

            return string.IsNullOrWhiteSpace(customerDisplayUrl)
                ? Results.Ok(new { kitchenStationId, reservationStationEnabled, garsonFeatures })
                : Results.Ok(new { kitchenStationId, customerDisplayUrl, reservationStationEnabled, garsonFeatures });
        }).RequireRateLimiting("terminal-read");

        app.MapPost("/api/v1/auth/logout", async (
            Guid terminalId,
            HttpContext context,
            IDeviceSessionService sessions,
            DualScreenStore store,
            CancellationToken cancellationToken) =>
        {
            var principal = await RequireCashierAsync(context, terminalId, store, cancellationToken);
            await sessions.RevokeAsync(principal.SessionId, cancellationToken);
            await sessions.RevokeDeviceAsync(principal.UserId, $"manager:{terminalId:D}", cancellationToken);
            await sessions.RevokeDeviceAsync(principal.UserId, $"supervisor:{terminalId:D}", cancellationToken);
            context.Response.Cookies.Delete(CashierCookieName);
            context.Response.Cookies.Delete(CatalogManagementEndpoints.ManagerCookieName);
            return Results.NoContent();
        }).RequireRateLimiting("terminal-write");

        app.MapGet("/api/v1/terminals/{terminalId:guid}/catalog", async (
            Guid terminalId,
            string? category,
            string? limit,
            string? cursor,
            HttpContext context,
            DualScreenStore store,
            CancellationToken cancellationToken) =>
        {
            await RequireCashierAsync(context, terminalId, store, cancellationToken);
            var pageSize = DualScreenStore.ParseCatalogLimit(limit);
            var page = await store.GetCatalogAsync(category, pageSize, cursor, cancellationToken);
            context.Response.Headers["X-Catalog-Limit"] = pageSize.ToString(CultureInfo.InvariantCulture);
            if (page.NextCursor is not null)
                context.Response.Headers["X-Next-Cursor"] = page.NextCursor;
            return Results.Ok(page.Items);
        }).RequireRateLimiting("terminal-read");

        app.MapPost("/api/v1/terminals/{terminalId:guid}/orders", async (
            Guid terminalId,
            HttpContext context,
            DualScreenStore store,
            IAuthorizationService authorization,
            IHubContext<CustomerDisplayHub> hub,
            CancellationToken cancellationToken) =>
        {
            var principal = await RequireCashierPermissionAsync(
                context, terminalId, store, authorization, ApplicationPermissions.OrdersCreate, cancellationToken);
            var created = await store.StartOrderAsync(terminalId, principal.UserId, cancellationToken);
            await NotifyAsync(hub, terminalId, created.OrderId, created.Revision, cancellationToken);
            return Results.Created($"/api/v1/terminals/{terminalId:D}/orders/{created.OrderId:D}", created);
        }).RequireRateLimiting("terminal-write");

        app.MapPost("/api/v1/terminals/{terminalId:guid}/orders/table", async (
            Guid terminalId,
            StartOrderRequest request,
            HttpContext context,
            DualScreenStore store,
            IAuthorizationService authorization,
            IHubContext<CustomerDisplayHub> hub,
            CancellationToken cancellationToken) =>
        {
            var principal = await RequireCashierPermissionAsync(
                context, terminalId, store, authorization, ApplicationPermissions.OrdersCreate, cancellationToken);
            if (request.TableId is null)
                throw new ArgumentException("TableId is required for a table order.", nameof(request));
            var created = await store.StartOrderAsync(terminalId, principal.UserId, request, cancellationToken);
            await NotifyAsync(hub, terminalId, created.OrderId, created.Revision, cancellationToken);
            return Results.Created($"/api/v1/terminals/{terminalId:D}/orders/{created.OrderId:D}", created);
        }).RequireRateLimiting("terminal-write");

        app.MapGet("/api/v1/terminals/{terminalId:guid}/orders/active", async (
            Guid terminalId,
            HttpContext context,
            DualScreenStore store,
            ALKAROS.Billing.BillFoundation.IBillRepository bills,
            ALKAROS.Billing.Adjustments.IBillAdjustmentRepository adjustments,
            ALKAROS.Payments.PaymentAggregate.IPaymentRepository payments,
            ALKAROS.Payments.Allocations.Persistence.IPaymentAllocationRepository allocations,
            CancellationToken cancellationToken) =>
        {
            var principal = await RequireCashierAsync(context, terminalId, store, cancellationToken);
            var displayId = await store.GetActiveDisplayIdAsync(terminalId, cancellationToken) ?? Guid.Empty;
            var snapshot = await store.GetCashierSnapshotAsync(displayId, terminalId, principal.UserId, cancellationToken);
            return Results.Ok(await CustomerDisplayPaymentProgress.AttachAsync(snapshot, bills, adjustments, payments, allocations, cancellationToken));
        }).RequireRateLimiting("terminal-read");

        app.MapPost("/api/v1/terminals/{terminalId:guid}/orders/{orderId:guid}/items", async (
            Guid terminalId,
            Guid orderId,
            AddOrderItemRequest request,
            HttpContext context,
            DualScreenStore store,
            IAuthorizationService authorization,
            IHubContext<CustomerDisplayHub> hub,
            CancellationToken cancellationToken) =>
        {
            await RequireCashierPermissionAsync(
                context, terminalId, store, authorization, ApplicationPermissions.OrdersCreate, cancellationToken);
            var mutation = await store.AddItemAsync(terminalId, orderId, request, cancellationToken);
            await NotifyAsync(hub, terminalId, orderId, mutation.Revision, cancellationToken);
            return Results.Ok(mutation);
        }).RequireRateLimiting("terminal-write");

        app.MapPatch("/api/v1/terminals/{terminalId:guid}/orders/{orderId:guid}/items/{itemId:guid}", async (
            Guid terminalId,
            Guid orderId,
            Guid itemId,
            ChangeOrderItemQuantityRequest request,
            HttpContext context,
            DualScreenStore store,
            IAuthorizationService authorization,
            IHubContext<CustomerDisplayHub> hub,
            CancellationToken cancellationToken) =>
        {
            await RequireCashierPermissionAsync(
                context, terminalId, store, authorization, ApplicationPermissions.OrdersCreate, cancellationToken);
            var mutation = await store.ChangeItemQuantityAsync(
                terminalId, orderId, itemId, request, cancellationToken);
            await NotifyAsync(hub, terminalId, orderId, mutation.Revision, cancellationToken);
            return Results.Ok(mutation);
        }).RequireRateLimiting("terminal-write");

        app.MapDelete("/api/v1/terminals/{terminalId:guid}/orders/{orderId:guid}/items/{itemId:guid}", async (
            Guid terminalId,
            Guid orderId,
            Guid itemId,
            long expectedRevision,
            HttpContext context,
            DualScreenStore store,
            IAuthorizationService authorization,
            IHubContext<CustomerDisplayHub> hub,
            CancellationToken cancellationToken) =>
        {
            await RequireCashierPermissionAsync(
                context, terminalId, store, authorization, ApplicationPermissions.OrdersCreate, cancellationToken);
            var mutation = await store.RemoveItemAsync(
                terminalId, orderId, itemId, expectedRevision, cancellationToken);
            await NotifyAsync(hub, terminalId, orderId, mutation.Revision, cancellationToken);
            return Results.Ok(mutation);
        }).RequireRateLimiting("terminal-write");

        app.MapPost("/api/v1/terminals/{terminalId:guid}/orders/{orderId:guid}/submit", async (
            Guid terminalId,
            Guid orderId,
            SubmitOrderRequest request,
            HttpContext context,
            DualScreenStore store,
            IAuthorizationService authorization,
            SubmitOrderHandler handler,
            IHubContext<CustomerDisplayHub> hub,
            CancellationToken cancellationToken) =>
        {
            var principal = await RequireCashierPermissionAsync(
                context, terminalId, store, authorization, ApplicationPermissions.OrdersSend, cancellationToken);
            var result = await handler.HandleAsync(new SubmitOrderCommand(
                $"cashier:{terminalId:D}", request.OperationId, orderId, request.ExpectedRevision,
                principal.UserId, DateTimeOffset.UtcNow, "Cashier submitted order"), cancellationToken);
            await NotifyAsync(hub, terminalId, orderId, result.RowVersion, cancellationToken);
            return Results.Ok(result);
        }).RequireRateLimiting("terminal-write");

        app.MapPost("/api/v1/customer-displays/pairing-requests", async (
            PairingRequestCreate request,
            DualScreenStore store,
            CancellationToken cancellationToken) =>
        {
            var created = await store.CreatePairingRequestAsync(request.DisplayId, cancellationToken);
            return Results.Created($"/api/v1/customer-displays/pairing-requests/{created.RequestId:D}", created);
        }).RequireRateLimiting("pairing-create");

        app.MapPost("/api/v1/terminals/{terminalId:guid}/pairings/approve", async (
            Guid terminalId,
            PairingApprovalRequest request,
            HttpContext context,
            DualScreenStore store,
            IAuthorizationService authorization,
            CancellationToken cancellationToken) =>
        {
            await RequireCashierPermissionAsync(
                context, terminalId, store, authorization, ApplicationPermissions.PaymentsTake, cancellationToken);
            try
            {
                await store.ApprovePairingAsync(terminalId, request.Code, cancellationToken);
            }
            catch (DualScreenPairingException failure)
            {
                return PairingFailureResult(failure);
            }

            return Results.NoContent();
        }).RequireRateLimiting("pairing-approve");

        app.MapPost("/api/v1/customer-displays/pairing-requests/{requestId:guid}/complete", async (
            Guid requestId,
            PairingCompletionRequest request,
            HttpContext context,
            DualScreenStore store,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var completion = await store.CompletePairingAsync(requestId, request.Secret, cancellationToken);
                AppendCookie(context, DisplayCookieName, completion.RawToken, completion.Result.ExpiresAt);
                return Results.Ok(completion.Result);
            }
            catch (DualScreenPairingException failure)
            {
                return PairingFailureResult(failure);
            }
        }).RequireRateLimiting("pairing-complete");

        app.MapGet("/api/v1/customer-displays/{displayId:guid}/snapshot", async (
            Guid displayId,
            HttpContext context,
            DualScreenStore store,
            ALKAROS.Billing.BillFoundation.IBillRepository bills,
            ALKAROS.Billing.Adjustments.IBillAdjustmentRepository adjustments,
            ALKAROS.Payments.PaymentAggregate.IPaymentRepository payments,
            ALKAROS.Payments.Allocations.Persistence.IPaymentAllocationRepository allocations,
            CancellationToken cancellationToken) =>
        {
            var principal = await RequireDisplayAsync(context, displayId, store, cancellationToken);
            // The server end of the session slides with use; the browser's copy of the cookie slides with it.
            AppendCookie(context, DisplayCookieName, context.Request.Cookies[DisplayCookieName]!, principal.ExpiresAt);
            var snapshot = await store.GetSnapshotAsync(displayId, principal.TerminalId, cancellationToken);
            return Results.Ok(await CustomerDisplayPaymentProgress.AttachAsync(snapshot, bills, adjustments, payments, allocations, cancellationToken));
        }).RequireRateLimiting("display-read");

        app.MapGet("/api/v1/terminals/{terminalId:guid}/display-sessions/current", async (
            Guid terminalId,
            HttpContext context,
            DualScreenStore store,
            CancellationToken cancellationToken) =>
        {
            await RequireCashierAsync(context, terminalId, store, cancellationToken);
            var expiresAt = await store.GetDisplaySessionExpiryAsync(terminalId, cancellationToken);
            return Results.Ok(new { paired = expiresAt is not null, expiresAt });
        }).RequireRateLimiting("terminal-read");

        app.MapPost("/api/v1/terminals/{terminalId:guid}/display-sessions/revoke", async (
            Guid terminalId,
            HttpContext context,
            DualScreenStore store,
            IAuthorizationService authorization,
            CancellationToken cancellationToken) =>
        {
            await RequireCashierPermissionAsync(
                context, terminalId, store, authorization, ApplicationPermissions.PaymentsTake, cancellationToken);
            var count = await store.RevokeDisplaySessionsAsync(terminalId, cancellationToken);
            return Results.Ok(new { revoked = count });
        }).RequireRateLimiting("terminal-write");
    }

    private static IResult PairingFailureResult(DualScreenPairingException failure)
        => Results.Json(
            new { error = new { code = failure.Code, message = failure.Message } },
            statusCode: failure.StatusCode);

    private static async Task<CashierPrincipal> RequireCashierPermissionAsync(
        HttpContext context,
        Guid terminalId,
        DualScreenStore store,
        IAuthorizationService authorization,
        string permissionCode,
        CancellationToken cancellationToken)
    {
        var principal = await RequireCashierAsync(context, terminalId, store, cancellationToken);
        await authorization.AuthorizeAsync(principal.UserId, permissionCode, cancellationToken);
        return principal;
    }

    private static async Task<CashierPrincipal> RequireCashierAsync(
        HttpContext context,
        Guid terminalId,
        DualScreenStore store,
        CancellationToken cancellationToken)
    {
        var cashierToken = context.Request.Cookies[CashierCookieName];
        var principal = await store.AuthenticateCashierAsync(cashierToken, terminalId, cancellationToken);
        if (principal is not null)
            return principal;

        var displayToken = context.Request.Cookies[DisplayCookieName];
        if (await store.AuthenticateDisplayAsync(displayToken, cancellationToken) is not null)
            throw new DualScreenForbiddenException("Customer display sessions cannot mutate cashier resources.");
        throw new DualScreenUnauthorizedException("Cashier authentication is required.");
    }

    private static async Task<DisplayPrincipal> RequireDisplayAsync(
        HttpContext context,
        Guid displayId,
        DualScreenStore store,
        CancellationToken cancellationToken)
    {
        var token = context.Request.Cookies[DisplayCookieName];
        var principal = await store.AuthenticateDisplayAsync(token, cancellationToken);
        if (principal is null)
            throw new DualScreenUnauthorizedException("Customer display authentication is required.");
        if (principal.DisplayId != displayId)
            throw new DualScreenForbiddenException("Customer display is not authorized for this resource.");
        return principal;
    }

    private static Task NotifyAsync(
        IHubContext<CustomerDisplayHub> hub,
        Guid terminalId,
        Guid orderId,
        long revision,
        CancellationToken cancellationToken)
        => hub.Clients.Group(TerminalGroup(terminalId)).SendAsync(
            CustomerDisplayHub.SnapshotChanged,
            new { orderId, revision, kind = "OrderChanged" },
            cancellationToken);

    private static readonly TimeSpan TerminalKeyLifetime = TimeSpan.FromDays(5 * 365);

    // One cookie per terminal id: a browser that is used for several terminal ids keeps a key for each.
    private static string TerminalKeyCookieName(Guid terminalId) => $"alkaros.terminal-key.{terminalId:N}";

    private static void AppendCookie(
        HttpContext context,
        string name,
        string value,
        DateTimeOffset expiresAt)
    {
        context.Response.Cookies.Append(name, value, new CookieOptions
        {
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            Expires = expiresAt,
            IsEssential = true,
        });
    }

    // The keypad takes at most 12 digits, so a longer PIN could never be typed; 1111 and 1234 are the first guesses.
    private static bool IsAcceptablePin(string pin)
    {
        if (pin.Length is < 4 or > 12 || !pin.All(c => c is >= '0' and <= '9'))
            return false;
        var steps = pin.Zip(pin.Skip(1), (a, b) => b - a).ToArray();
        return !(steps.All(s => s == 0) || steps.All(s => s == 1) || steps.All(s => s == -1));
    }
}
