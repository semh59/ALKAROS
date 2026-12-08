using ALKAROS.Host.Observability.HealthSnapshot;
using ALKAROS.Host.Observability.AnalysisRunner;
using ALKAROS.Host.Observability.BrowserErrors;
using ALKAROS.Host.Observability.MonitoringSwitch;
using ALKAROS.Host.Observability.OfflineQueueReport;
using ALKAROS.Host.Observability.ErrorEventEndpoints;
using ALKAROS.Host.Observability.PerformanceBudgetEndpoints;
using ALKAROS.Host.Observability.JourneyEndpoints;
using ALKAROS.Host.Observability.DomainDetectors;
using ALKAROS.Host.Observability.InsightRunner;
using ALKAROS.Host.Observability.NotificationWiring;
using ALKAROS.Host.Observability.SyntheticProbes;
using ALKAROS.Host.Observability.ResourceProbes;
using ALKAROS.Host.Observability.SecurityDetectors;
using ALKAROS.Host.Observability.InteractionTelemetry;
using ALKAROS.Host.Observability.ServerDetectorsDeep;
using ALKAROS.Host.Observability.TraceCorrelation;
using ALKAROS.Observability.PerformanceBudgets;
using ALKAROS.Observability.PerformanceMetrics;
using ALKAROS.Host.Observability.ServerDetectors;
using ALKAROS.Host.Observability.Wiring;
using ALKAROS.Host.Composition.Errors;
using System.Net;
using System.Globalization;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using ALKAROS.Cash.Contracts;
using ALKAROS.Cash.TenderHandler;
using ALKAROS.Payments.Allocations.Persistence;
using ALKAROS.Identity.Authentication;
using ALKAROS.Identity.Authorization;
using ALKAROS.Identity.DeviceSessions;
using ALKAROS.Kitchen.Routing;
using ALKAROS.Kitchen.TicketLifecycle;
using ALKAROS.Orders.OrderAggregate;
using ALKAROS.Orders.SubmitOrder;
using ALKAROS.Host.Composition;
using ALKAROS.Host.Composition.Modules;
using ALKAROS.Host.Experience.Authorization;
using ALKAROS.Host.Experience.Billing;
using ALKAROS.Host.Experience.Catalog;
using ALKAROS.Host.Experience.CustomerAging;
using ALKAROS.Host.Experience.CustomerCredit;
using ALKAROS.Host.Experience.Inventory;
using ALKAROS.Host.Experience.KitchenOperations;
using ALKAROS.Host.Experience.Menu;
using ALKAROS.Host.Experience.NfcOrdering;
using ALKAROS.Host.Experience.Production;
using ALKAROS.Host.Experience.Purchasing;
using ALKAROS.Host.Experience.Settings;
using ALKAROS.Host.Experience.Recipes;
using ALKAROS.Host.Experience.InventoryReporting;
using ALKAROS.Host.Experience.OrderInvoices;
using ALKAROS.Host.Experience.Reporting;
using ALKAROS.Host.Experience.Reconciliation;
using ALKAROS.Host.Experience.SecurityAdministration;
using ALKAROS.Host.Experience.Observability;
using ALKAROS.Host.Experience.OfflineReconciliation;
using ALKAROS.Host.Experience.QrOrdering;
using ALKAROS.Host.Experience.RelaySettings;
using ALKAROS.Host.Experience.TokenTerminalSettings;
using ALKAROS.Host.Experience.OnlineOrdering;
using ALKAROS.Host.Experience.InvoiceSettings;
using ALKAROS.Host.Experience.QnbCredentialSettings;
using ALKAROS.Host.Experience.Orders;
using ALKAROS.Host.Experience.Orders.OrderStockConsumption;
using ALKAROS.Host.Experience.Orders.SubmissionStockConsumption;
using ALKAROS.Host.Experience.Roles;
using ALKAROS.Host.Experience.Tables;
using ALKAROS.Host.Experience.HelpRequests;
using ALKAROS.Host.Experience.WaiterNotifications;
using ALKAROS.Host.Experience.WebPush;
using ALKAROS.Host.Outbox;
using ALKAROS.QrOrdering.RelaySecurity;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ALKAROS.Host.DualScreen;

public static partial class DualScreenApplication
{
    public const string CashierCookieName = "alkaros.cashier";
    public const string DisplayCookieName = "alkaros.customer-display";
    public const string KitchenStationEnvironmentVariable = "ALKAROS_KITCHEN_STATION_ID";

    // Absolute origin the reverse proxy serves the customer display from
    // (e.g. https://display.pos.local:8443). Returned by runtime-configuration
    // so the cashier's "customer display" link opens the isolated display
    // origin (finding B-4) instead of a same-origin /display that the api
    // refuses. Unset -> the link stays relative (single-origin / legacy).
    public const string CustomerDisplayOriginUrlEnvironmentVariable = "ALKAROS_CUSTOMER_DISPLAY_ORIGIN_URL";

    public static int Run(string[] args)
    {
        var options = DualScreenOptions.Parse(args);
        RequireKitchenStation(Environment.GetEnvironmentVariable(KitchenStationEnvironmentVariable));
        var app = Build(options);
        try
        {
            app.Run();
        }
        catch (Exception exception) when (exception is IOException or System.Net.Sockets.SocketException)
        {
            // A busy port or an unusable certificate is an operator problem, reported like the other startup errors.
            throw new DualScreenStartupException($"The server could not start: {exception.Message}");
        }

        return 0;
    }

    /// <summary>
    /// The fallback kitchen station is needed by every order submission and by the runtime configuration; a missing
    /// value used to surface as an error on the first request instead of at startup.
    /// </summary>
    public static void RequireKitchenStation(string? stationId)
    {
        if (string.IsNullOrWhiteSpace(stationId))
        {
            throw new DualScreenStartupException(
                $"{KitchenStationEnvironmentVariable} is required (the fallback kitchen station for order submission).");
        }
    }

    public static WebApplication Build(DualScreenOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [] });
        builder.WebHost.UseUrls(options.AllListenUrls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        if (options.ServesHttpsDirectly)
        {
            var serverCertificate = DualScreenTls.Resolve(options, builder.Environment.ContentRootPath);
            if (serverCertificate is not null)
            {
                builder.WebHost.ConfigureKestrel(kestrel =>
                    kestrel.ConfigureHttpsDefaults(https => https.ServerCertificate = serverCertificate));
            }
        }
        builder.Services.ConfigureHttpJsonOptions(json =>
            json.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        var dataSource = NpgsqlDataSource.Create(options.ConnectionString);
        builder.Services.AddSingleton(dataSource);
        // V1-RMD-431: every API exception becomes the shared error envelope through one IExceptionHandler.
        builder.Services.AddApiErrorHandling();
        builder.Services.AddSingleton(new HostDatabaseConnection(options.ConnectionString));
        builder.Services.AddSingleton<System.Data.Common.DbDataSource>(dataSource);

        // The bounded-context modules are the single composition root for the
        // serve host: their repository/service registrations come straight from
        // ModuleRegistry.DefaultCatalog instead of being hand-copied here where
        // they could silently drift (deep-analysis finding B-2). Applied before
        // the experience extensions so their TryAdd* calls defer to the module
        // registrations. Only genuinely host-local services are registered by
        // hand below.
        var moduleComposition = ModuleRegistry.ComposeRoot(ModuleRegistry.DefaultCatalog);
        HostComposition.ApplyComposedModuleServices(builder.Services, moduleComposition.Services);

        // The anonymization module takes its field actions from the composition root because they write other modules' stores.
        builder.Services.AddSingleton<ALKAROS.Privacy.Anonymization.IAnonymizationPlans, ALKAROS.Host.KvkkAnonymizationPlans>();

        // Drains the transactional outbox and fans each table event out to the
        // module IIntegrationEventConsumer registrations above (Order, Bill
        // reparent their rows after a table merge/transfer/unmerge).
        builder.Services.AddOutboxDispatch();

        builder.Services.AddSingleton<DualScreenStore>();
        // V1-RMD-442: the till's customer account read model (list, statement, create).
        builder.Services.AddScoped<ALKAROS.Host.Experience.CustomerAccounts.CustomerAccountsStore>();
        // manual cash-in/cash-out with the drawer ceiling and the manager approval above the threshold.
        builder.Services.AddScoped<CashMovementStore>();
        builder.Services.AddScoped<CashCloseStore>();
        // The physical drawer: opened through the receipt printer on a cash payment and by hand as "no sale".
        builder.Services.AddSingleton<ALKAROS.Kitchen.PrintQueue.ICashDrawerKicker, ALKAROS.Kitchen.PrintQueue.TcpCashDrawerKicker>();
        builder.Services.AddScoped<CashDrawerService>();
        builder.Services.AddSingleton<SubmitOrderHandler>();
        builder.Services.AddTableManagementExperience();
        builder.Services.AddCatalogManagement();
        // V1-RMD-131: found by an independent audit (2026-09-09) — the Menu
        // module (persistent named menus + the daily-specials lifecycle) was
        // fully registered by MenuModule above but had zero HTTP surface;
        // nothing could ever reach it.
        builder.Services.AddMenuManagementExperience();
        // V1-RMD-132/V1-RMD-133: same rationale — Purchasing (suppliers,
        // purchase orders, goods receipt) and Production (batch lifecycle +
        // stock effects) were both fully registered by their own modules
        // above but had zero HTTP surface.
        builder.Services.AddPurchasingManagementExperience();
        builder.Services.AddProductionManagementExperience();
        // V1-RMD-246: ISettingsService.SetValueAsync/DeactivateAsync existed
        // since V1-SET-001 with zero HTTP surface — a setting could only
        // ever change via direct database access.
        builder.Services.AddSettingsManagementExperience();
        // V1-RMD-440: per-customer credit limit and payment term (manager-only).
        builder.Services.AddCustomerCreditTermsExperience();
        builder.Services.AddCustomerAgingExperience();
        // V1-SET-008: the business's own QR-page logo — same manager gate
        // V1-RMD-246 just built for business.name/business.accent_theme.
        builder.Services.AddBusinessIdentityLogoExperience();
        // V1-RMD-143: Semih's decision (2026-09-09) that order acceptance
        // should really decrement stock needed this first — nothing could
        // ever configure which product maps to which stock item before now.
        builder.Services.AddStockMasterExperience();
        // V11-RCP-003: which recipe a catalog product corresponds to, the
        // first step towards a real actual-vs-theoretical variance report.
        builder.Services.AddRecipeCatalogMappingExperience();
        // V1-RMD-247: IRecipeCostSnapshotService (V11-RCP-002) existed with
        // zero HTTP surface — a recipe's cost could never be calculated
        // through the running application.
        builder.Services.AddRecipeCostSnapshotExperience();
        // V1-RMD-319 (independent 2026-09-26 audit, finding K7): loads recipe.unit_conversions into the
        // now-Singleton IUnitConverter at startup - see UnitConversionLoaderHostedService's own doc
        // comment for why this was needed at all (nothing ever called RegisterConversion before this fix).
        builder.Services.AddHostedService<UnitConversionLoaderHostedService>();
        // V11-RPT-002: the critical-stock report finally gets a Host
        // endpoint, plus a live low-stock alert broadcast.
        builder.Services.AddInventoryReportingExperience();
        // V1-RMD-249: IOperationalReportService (V1-RPT-001, EOD business-day
        // open/close) existed with zero HTTP surface.
        builder.Services.AddEndOfDayExperience();
        // V1-RMD-250: IReconciliationService (V1-REC-001, discrepancy case
        // lifecycle) existed with zero HTTP surface.
        builder.Services.AddReconciliationCaseExperience();
        builder.Services.AddOnlineOrderReconciliationExperience();
        builder.Services.AddSecurityAdministrationExperience();
        // V1-RMD-251: IAlertService (V1-ALT-001) and
        // IObservabilityService's health-check surface (V1-OBS-001)
        // existed with zero HTTP surface.
        builder.Services.AddObservabilityExperience();
        if (builder.Configuration.MonitoringEnabled())
        {
            builder.Services.AddMonitoringDataSource(options.ConnectionString);
            builder.Services.AddServerErrorDetection();
            builder.Services.AddSecurityDetection();
            builder.Services.AddHealthSnapshotJob();
            builder.Services.AddResourceProbes();
            builder.Services.AddNotificationDelivery();
            builder.Services.AddInsightRunner();
            builder.Services.AddAnalysisRunner();
            builder.Services.AddDomainDetectors(builder.Configuration.GetSection("Monitoring:DomainDetectors").Get<DomainDetectorOptions>());
            builder.Services.AddSlowQueryPlans();
            builder.Services.AddOfflineQueueReport();
            builder.Services.AddExternalCallDetection(builder.Configuration.GetSection("Monitoring:ExternalCalls").Get<ExternalCallOptions>());
            builder.Services.AddServerDetectorsDeep(builder.Configuration.GetSection("Monitoring:ServerDetectorsDeep").Get<ServerDetectorsDeepOptions>());
            builder.Services.AddTraceCorrelation();
            builder.Services.AddSingleton(sp =>
            {
                var recorder = new PerformanceRecorder(sp.GetRequiredService<MonitoringDataSource>().Inner);
                recorder.Start();
                return recorder;
            });
            builder.Services.AddSingleton(sp => new ActivityPerformanceFeeder(sp.GetRequiredService<PerformanceRecorder>()));
            builder.Services.AddSingleton(sp =>
            {
                var monitoring = sp.GetRequiredService<MonitoringDataSource>().Inner;
                var version = typeof(DualScreenApplication).Assembly
                    .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                    .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "unknown";
                DateTimeOffset? firstSeen;
                try
                {
                    firstSeen = new ReleaseRegistry(monitoring).RegisterAsync(version).GetAwaiter().GetResult();
                }
                catch (Exception exception) when (exception is Npgsql.NpgsqlException or TimeoutException or InvalidOperationException)
                {
                    firstSeen = null;
                }

                var runner = new PerformanceBudgetRunner(new PerformanceBudgetEvaluator(
                    monitoring, sp.GetRequiredService<ALKAROS.Observability.ErrorEvents.ErrorEventWriter>(),
                    builder.Configuration.GetSection("Monitoring:PerformanceBudgets").Get<PerformanceBudgetOptions>(),
                    releaseFirstSeenAt: firstSeen));
                runner.Start();
                return runner;
            });
            builder.Services.AddSingleton(sp => new PerformanceReader(sp.GetRequiredService<MonitoringDataSource>().Inner));
            builder.Services.AddErrorEventEndpoints();
            builder.Services.AddPerformanceBudgetEndpoints(
                builder.Configuration.GetSection("Monitoring:PerformanceBudgets").Get<PerformanceBudgetOptions>()?.DefaultRequestP95Milliseconds
                    ?? new PerformanceBudgetOptions().DefaultRequestP95Milliseconds);
            builder.Services.AddJourneyEndpoints();
            builder.Services.AddSingleton(sp => new InteractionIngest(
                sp.GetRequiredService<MonitoringDataSource>().Inner, sp.GetService<PerformanceRecorder>()));
            builder.Services.AddSingleton(sp => new BrowserErrorIngest(sp.GetRequiredService<ALKAROS.Observability.ErrorEvents.ErrorEventWriter>()));
            builder.Services.AddSyntheticProbes();
        }
        // V1-RMD-326 (independent 2026-09-26 audit, finding K14): the first real health probe - see
        // DatabaseHealthProbeHostedService's own doc comment for why this was needed at all (before this
        // fix, POST /health-checks only ever recorded whatever status a caller claimed, never anything
        // independently observed).
        builder.Services.AddHostedService<DatabaseHealthProbeHostedService>();
        builder.Services.AddKitchenOperationsExperience();
        builder.Services.AddOrderManagementExperience();
        builder.Services.AddNfcOrderingExperience();
        // V12-CWB-001: the public-relay counterpart to NFC's own trusted-LAN
        // customer ordering surface — see QrOrderingEndpoints.cs's own doc
        // comment for why it needs a session-exchange step NFC does not.
        builder.Services.AddQrOrderingExperience();
        builder.Services.AddRelaySettingsExperience();
        builder.Services.AddTokenTerminalSettingsExperience();
        builder.Services.AddQnbCredentialSettingsExperience();
        builder.Services.AddInvoiceSettingsExperience();
        builder.Services.AddYemeksepetiWebhookExperience();
        builder.Services.AddOnlineCatalogPublishingExperience();
        builder.Services.AddOnlineOperationsExperience();
        builder.Services.AddOnlinePlatformCredentialExperience();
        builder.Services.AddOnlineChannelHealthExperience();
        builder.Services.AddOnlineMenuExperience();
        builder.Services.AddOnlineProblemsExperience();
        builder.Services.AddOnlineStoreStatusExperience();
        OnlineAvailabilityPublishingHostedService.AddOnlineAvailabilityPublishingExperience(builder.Services);
        OnlineOrderPollingHostedService.AddOnlineOrderPollingExperience(builder.Services);
        builder.Services.AddTrendyolGoWebhookExperience();
        builder.Services.AddBillingSplitExperience();
        builder.Services.AddAuthorizationDecisionExperience();
        builder.Services.AddRoleManagementExperience();
        builder.Services.AddOfflineReconciliationExperience();
        builder.Services.AddWaiterNotificationsExperience();
        builder.Services.AddWebPushExperience();
        builder.Services.AddHelpRequestExperience();
        builder.Services.AddSingleton<IOrderSubmissionDispatcher>(services =>
        {
            var stationId = Environment.GetEnvironmentVariable(KitchenStationEnvironmentVariable);
            if (string.IsNullOrWhiteSpace(stationId))
            {
                throw new InvalidOperationException(
                    $"{KitchenStationEnvironmentVariable} is required before cashier order submission is enabled.");
            }

            // The env var is now the fallback station for items that no printer
            // route resolves; configured routes drive per-item station
            // assignment and produce one ticket per station
            // (deep-analysis finding B-3).
            var kitchen = new KitchenOrderSubmissionDispatcher(
                services.GetRequiredService<IKitchenTicketRepository>(),
                stationId,
                services.GetRequiredService<IKitchenPrinterRouter>(),
                services.GetRequiredService<IPrinterRepository>(),
                services.GetRequiredService<IPrinterRouteRepository>());

            // V1-RMD-144: a Cashier/Waiter order consumes its stock the moment
            // it is sent to the kitchen (QR/NFC still consume on Accept). Stock
            // runs first so an order stock cannot cover throws before any
            // kitchen ticket row exists, and the whole submission rolls back.
            return new CompositeOrderSubmissionDispatcher(
                new OrderSubmissionStockDispatcher(services.GetRequiredService<OrderStockConsumptionService>()),
                kitchen);
        });
        builder.Services.AddSignalR(options => options.EnableDetailedErrors = false);
        builder.Services.AddHubSessionTracking();
        builder.Services.Configure<HostOptions>(host => host.ShutdownTimeout = ShutdownTimeout);
        builder.Services.Configure<ForwardedHeadersOptions>(forwarded =>
        {
            forwarded.ForwardedHeaders = options.TrustedProxies is { Count: > 0 }
                || options.TrustedNetworks is { Count: > 0 }
                    ? ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
                    : ForwardedHeaders.None;
            forwarded.ForwardLimit = 1;
            forwarded.RequireHeaderSymmetry = true;
            forwarded.KnownNetworks.Clear();
            forwarded.KnownProxies.Clear();
            if (options.TrustedProxies is not null)
            {
                foreach (var proxy in options.TrustedProxies)
                    forwarded.KnownProxies.Add(proxy);
            }
            if (options.TrustedNetworks is not null)
            {
                foreach (var network in options.TrustedNetworks)
                    forwarded.KnownNetworks.Add(network);
            }
        });
        builder.Services.AddRateLimiter(rateLimiter =>
        {
            rateLimiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            rateLimiter.OnRejected = async (rejected, cancellationToken) =>
            {
                rejected.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                if (rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    var seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
                    rejected.HttpContext.Response.Headers.RetryAfter =
                        seconds.ToString(CultureInfo.InvariantCulture);
                }
                await rejected.HttpContext.Response.WriteAsJsonAsync(
                    new ApiErrorEnvelope(new ApiError(
                        "RATE_LIMITED",
                        "Çok fazla deneme yapıldı. Lütfen kısa süre sonra yeniden deneyin.",
                        StatusCodes.Status429TooManyRequests,
                        rejected.HttpContext.TraceIdentifier)),
                    cancellationToken);
            };
            rateLimiter.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                GlobalPartition(context, options.ApiRateLimitPermits, options.QrOrderAddressPermits));
            rateLimiter.AddPolicy("login", context =>
                FixedWindow(ClientPartition(context), LoginRateLimitPermits()));
            rateLimiter.AddPolicy("pairing-create", context =>
                FixedWindow($"{ClientPartition(context)}:pairing-create", 10));
            rateLimiter.AddPolicy("pairing-approve", context =>
                FixedWindow(RoutePartition(context, "terminalId", "pairing-approve"), 10));
            rateLimiter.AddPolicy("pairing-complete", context =>
                FixedWindow(RoutePartition(context, "requestId", "pairing-complete"), 60));
            rateLimiter.AddPolicy("terminal-read", context =>
                FixedWindow(RoutePartition(context, "terminalId", "terminal-read"), 240));
            rateLimiter.AddPolicy("terminal-write", context =>
                FixedWindow(RoutePartition(context, "terminalId", "terminal-write"), 120));
            // V12-NFC-001: unauthenticated customer-facing surface — unlike
            // every other write policy above (partitioned by an
            // authenticated terminal/display id), this partitions by table
            // id since there is no session to key on. A generous-but-bounded
            // limit: several guests at one table placing a few rounds each.
            // V12-ONL-001: provider-to-server webhook; keyed by caller address so an
            // unauthenticated flood is bounded before it reaches the inbox (the provider itself
            // retries a delivery at most 5 times, 10 s apart).
            rateLimiter.AddPolicy("yemeksepeti-webhook", context =>
                FixedWindow($"{ClientPartition(context)}:yemeksepeti-webhook", 300));
            // V12-TGO-002: Trendyol Go retries a failed delivery at most 3 times, a minute apart.
            rateLimiter.AddPolicy("trendyol-go-webhook", context =>
                FixedWindow($"{ClientPartition(context)}:trendyol-go-webhook", 300));
            // The table bucket is wide enough for the guests of one table; one device is bounded separately in
            // GlobalPartition so that it cannot use up a table's whole bucket alone.
            rateLimiter.AddPolicy("nfc-order", context =>
                FixedWindow(RoutePartition(context, "tableId", "nfc-order"), 120));
            // V12-CWB-001: relay-facing, so unlike every other unauthenticated
            // policy above there is no table id to partition on yet at this
            // route (a session does not exist until it succeeds) — keyed by
            // source IP alone, per RelayAbusePolicy.PerIpRequestLimit
            // (V12-QRS-002's own declared bound for exactly this endpoint).
            rateLimiter.AddPolicy("qr-session", context =>
                FixedWindow(ClientPartition(context), RelayAbusePolicy.PerIpRequestLimit));
            // Every QR customer action after session issuance shares this
            // cap, partitioned by the customer's own session token
            // (RelayAbusePolicy.PerTokenRequestLimit) rather than by IP —
            // several customers at one table share a NAT'd/mobile IP, but
            // each holds a distinct session.
            rateLimiter.AddPolicy(QrOrderPolicyName, context =>
                FixedWindow(HeaderPartition(context, QrOrderingEndpoints.SessionHeaderName, QrOrderPolicyName), RelayAbusePolicy.PerTokenRequestLimit));
            // V1-SET-007/008: /branding and /logo are deliberately session-free
            // (the page's first render happens before a session exists), so
            // HeaderPartition would collapse every visitor without a session
            // header into one shared "qr-order:missing" bucket alongside
            // qr-order's real per-session traffic — starving unrelated
            // customers' menu/order calls once enough branding/logo reads
            // land in the same window. Partitioned by IP instead, same bound
            // as qr-session.
            rateLimiter.AddPolicy("qr-public", context =>
                FixedWindow(ClientPartition(context), RelayAbusePolicy.PerIpRequestLimit));
            rateLimiter.AddPolicy("display-read", context =>
                FixedWindow(RoutePartition(context, "displayId", "display-read"), 240));
        });

        var app = builder.Build();
        // The TCP peer is read before forwarded headers can replace it: a tunnel edge sends the visitor's
        // address, which would otherwise hide that the request really came from the relay connector.
        app.Use((context, next) =>
        {
            context.Items[PeerAddressItem] = context.Connection.RemoteIpAddress;
            return next();
        });
        app.UseForwardedHeaders();
        // Set before every gate and static file so refusals, rate-limit rejections and the public QR/NFC pages carry them too.
        // Routed responses replace the policy with the full one further down.
        app.Use(async (context, next) =>
        {
            context.Response.Headers["Content-Security-Policy"] = "frame-ancestors 'none'; object-src 'none'; base-uri 'none'";
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            await next();
        });
        app.Use(async (context, next) =>
        {
            var insecureDevelopmentLoopback = app.Environment.IsDevelopment()
                && options.AllowInsecureLoopbackDevelopment
                && IPAddress.IsLoopback(context.Connection.LocalIpAddress ?? IPAddress.None)
                && IPAddress.IsLoopback(context.Connection.RemoteIpAddress ?? IPAddress.None);
            var loopbackReadinessProbe = context.Request.Path.Equals("/health/ready", StringComparison.OrdinalIgnoreCase)
                && IPAddress.IsLoopback(context.Connection.LocalIpAddress ?? IPAddress.None)
                && IPAddress.IsLoopback(context.Connection.RemoteIpAddress ?? IPAddress.None);
            // V12-CWB-001: found while first exercising the real loopback
            // relay path end-to-end (V1-RMD-140 shipped with only container-
            // topology reasoning + a test that trusted loopback as a
            // forwarded-header proxy — compose.yaml never does that, since
            // --trusted-network only covers the Docker bridge range). Without
            // this, every single NFC/QR request the Cloudflare Tunnel
            // connector forwards was rejected here with HTTPS_REQUIRED before
            // the origin gate below even ran — the whole relay path was
            // silently non-functional. Cloudflare's own edge already
            // terminated real TLS from the customer's browser; the
            // connector's hop to this process is the same kind of internal,
            // unencrypted last leg Caddy's own trusted-proxy forwarding
            // already represents for the LAN path.
            //
            // V12-QRT-005: the connector no longer shares this process's
            // loopback (its own container now) — NfcLoopbackOriginTrusted
            // still covers a genuine loopback caller (e.g. local debugging),
            // and NfcTrustedNetworks covers the connector's real production
            // path: a source address inside the small, dedicated
            // `relay-internal` Docker network (compose.yaml) joined only by
            // `api` and `connector`. Same unspoofable shape as the loopback
            // check it extends: nothing outside that specific two-container
            // network can ever present a source address inside it, same as
            // nothing outside the container could forge loopback before.
            var remoteAddress = context.Connection.RemoteIpAddress;
            var nfcRelayRequest =
                (options.NfcLoopbackOriginTrusted
                    && IPAddress.IsLoopback(context.Connection.LocalIpAddress ?? IPAddress.None)
                    && IPAddress.IsLoopback(remoteAddress ?? IPAddress.None))
                || FromRelayNetwork(context, options.NfcTrustedNetworks);
            if (!context.Request.IsHttps && !insecureDevelopmentLoopback && !loopbackReadinessProbe && !nfcRelayRequest)
            {
                await Error(
                    context,
                    StatusCodes.Status400BadRequest,
                    "HTTPS_REQUIRED",
                    "Bu adres güvenli HTTPS bağlantısı gerektirir.").ExecuteAsync(context);
                return;
            }
            await next();
        });

        // Customer-display origin isolation (deep-analysis finding B-4). The
        // display origin is a distinct browser origin from the cashier so their
        // localStorage - and the cashier terminal id / bill id - do not leak
        // across. It exposes only the display API, the display hub and the
        // static client shell; the main origin refuses the display-only routes.
        // Two ways to recognise the display origin:
        //   * a dedicated listen port (--customer-display-urls), used when the
        //     host serves the static bundles itself; or
        //   * a header the trusted reverse proxy sets on the display virtual
        //     host (--customer-display-origin-header), used in --api-only mode
        //     where the proxy owns the origin split.
        // With neither configured this middleware is not added and a single
        // origin serves everything as before.
        var customerDisplayPorts = options.CustomerDisplayPorts.ToHashSet();
        var displayOriginHeader = options.CustomerDisplayOriginHeader;
        if (customerDisplayPorts.Count > 0 || displayOriginHeader is not null)
        {
            app.Use(async (context, next) =>
            {
                // The header is only trustworthy from the reverse proxy. Reaching
                // this middleware with context.Request.IsHttps set means the
                // forwarded-headers middleware honoured X-Forwarded-Proto, which
                // it only does for a --trusted-proxy / --trusted-network peer -
                // the same peer that sets the origin header. A direct client is
                // plain HTTP here and was already stopped by the HTTPS gate, so
                // it can neither reach this code nor forge the display origin.
                var onDisplayOrigin = customerDisplayPorts.Contains(context.Connection.LocalPort)
                    || (displayOriginHeader is not null
                        && context.Request.IsHttps
                        && string.Equals(
                            context.Request.Headers[displayOriginHeader],
                            "display",
                            StringComparison.Ordinal));
                var path = context.Request.Path;
                var isApi = path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase);
                var isDisplayApi = path.StartsWithSegments("/api/v1/customer-displays", StringComparison.OrdinalIgnoreCase);
                var isDisplayHub = path.StartsWithSegments(CustomerDisplayHub.Route, StringComparison.OrdinalIgnoreCase);

                if (onDisplayOrigin && isApi && !isDisplayApi)
                {
                    await Error(context, StatusCodes.Status404NotFound, "NOT_FOUND",
                        "Bu adres müşteri ekranı origin'inde sunulmuyor.").ExecuteAsync(context);
                    return;
                }

                if (!onDisplayOrigin && (isDisplayApi || isDisplayHub))
                {
                    await Error(context, StatusCodes.Status404NotFound, "NOT_FOUND",
                        "Müşteri ekranı adresleri yalnızca ayrı origin'den sunulur.").ExecuteAsync(context);
                    return;
                }

                await next();
            });
        }

        // V1-RMD-139: found by an independent audit (2026-09-09) — the NFC
        // customer ordering page shared the exact same origin as the
        // cashier/admin bundle, so an anonymous customer's phone could reach
        // every non-NFC API too (server-side authorization already refused
        // those calls; this closes the origin itself, defense in depth).
        // Three recognition mechanisms — a dedicated port (--nfc-urls), a
        // trusted-proxy header (--nfc-origin-header), or a loopback source
        // (--nfc-loopback-origin, relay scope hardening 2026-09-09: the
        // co-located Cloudflare Tunnel connector reaches this process over
        // loopback — see DualScreenOptions.NfcLoopbackOriginTrusted's own
        // doc comment for why that is a safe signal in compose.yaml's
        // topology) — and not added at all when none is configured.
        // V12-CWB-001: QR's own endpoints (`/api/v1/qr/*`) now exist and are
        // just as customer-facing as NFC's, so this same gate covers both —
        // V1-RMD-140's own "Out of scope" flagged this exact one-line
        // extension as the follow-up once QR's HTTP surface shipped. The
        // CLI flag names stay NFC-prefixed (they predate QR and nothing
        // depends on renaming them); only the route allowlist grows.
        var nfcOriginPorts = options.NfcOriginPorts.ToHashSet();
        var nfcOriginHeader = options.NfcOriginHeader;
        var nfcLoopbackOriginTrusted = options.NfcLoopbackOriginTrusted;
        var nfcTrustedNetworks = options.NfcTrustedNetworks;
        if (nfcOriginPorts.Count > 0 || nfcOriginHeader is not null || nfcLoopbackOriginTrusted || nfcTrustedNetworks is { Count: > 0 })
        {
            app.Use(async (context, next) =>
            {
                var onNfcOrigin = nfcOriginPorts.Contains(context.Connection.LocalPort)
                    || (nfcOriginHeader is not null
                        && context.Request.IsHttps
                        && string.Equals(
                            context.Request.Headers[nfcOriginHeader],
                            "nfc",
                            StringComparison.Ordinal))
                    || (nfcLoopbackOriginTrusted
                        && context.Connection.RemoteIpAddress is { } remoteAddress
                        && IPAddress.IsLoopback(remoteAddress))
                    || FromRelayNetwork(context, nfcTrustedNetworks);
                var path = context.Request.Path;
                var isApi = path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
                    || path.StartsWithSegments("/hubs", StringComparison.OrdinalIgnoreCase);
                var isNfcApi = path.StartsWithSegments("/api/v1/nfc", StringComparison.OrdinalIgnoreCase)
                    || path.StartsWithSegments("/api/v1/qr", StringComparison.OrdinalIgnoreCase);

                if (onNfcOrigin && isApi && !isNfcApi)
                {
                    await Error(context, StatusCodes.Status404NotFound, "NOT_FOUND",
                        "Bu adres NFC/QR origin'inde sunulmuyor.").ExecuteAsync(context);
                    return;
                }

                if (!onNfcOrigin && isNfcApi)
                {
                    await Error(context, StatusCodes.Status404NotFound, "NOT_FOUND",
                        "NFC/QR sipariş adresleri yalnızca ayrı origin'den sunulur.").ExecuteAsync(context);
                    return;
                }

                await next();
            });
        }

        // RelayAbusePolicy.MaxPayloadBytes bounds a relay-facing QR request's
        // body before it is ever parsed — the relay's public internet exposure
        // has no other body-size backstop the way the LAN-only NFC/cashier
        // surfaces implicitly have. QR's own per-item/per-line bounds
        // (QrPendingOrderStore) are the primary defense for order submission.
        // A chunked body declares no Content-Length, so the bytes actually read
        // are bounded instead.
        static async Task<bool> RelayBodyWithinLimitAsync(HttpRequest request)
        {
            if (request.ContentLength is { } declared)
                return declared <= RelayAbusePolicy.MaxPayloadBytes;

            var buffered = new MemoryStream();
            var chunk = new byte[1024];
            int read;
            while ((read = await request.Body.ReadAsync(chunk)) > 0)
            {
                if (buffered.Length + read > RelayAbusePolicy.MaxPayloadBytes)
                    return false;
                buffered.Write(chunk, 0, read);
            }
            buffered.Position = 0;
            request.Body = buffered;
            return true;
        }

        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/api/v1/qr", StringComparison.OrdinalIgnoreCase)
                && !await RelayBodyWithinLimitAsync(context.Request))
            {
                await Error(context, StatusCodes.Status413PayloadTooLarge, "PAYLOAD_TOO_LARGE",
                    "İstek çok büyük.").ExecuteAsync(context);
                return;
            }

            await next();
        });

        // V12-CWB-001: the Cloudflare Tunnel connector reaches this process
        // directly over loopback and never goes through the reverse proxy
        // that normally serves every other static bundle (see
        // DualScreenOptions.QrWebRoot's own doc comment) — this is the one
        // static-file exception to "api-only serves nothing but JSON/hubs",
        // scoped to exactly the QR customer page's own small bundle.
        // Registered before UseRouting so it serves a match directly rather
        // than depending on falling through the endpoint-selection order
        // below (this content needs no origin gating either way — it is
        // public HTML/CSS/JS with no secrets in it, not an API boundary).
        if (options.QrWebRoot is { } qrWebRoot)
        {
            var qrFileProvider = new PhysicalFileProvider(qrWebRoot);
            app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = qrFileProvider, RequestPath = "/qr" });
            app.UseStaticFiles(new StaticFileOptions { FileProvider = qrFileProvider, RequestPath = "/qr" });
        }

        // V1-RMD-141: the symmetric gap for NFC (see DualScreenOptions.
        // NfcWebRoot's own doc comment) — unlike QrWebRoot's fixed-name
        // paths (/qr, /qr/menu-app.js, …), the NFC page's own URL carries a
        // variable {tableId} segment (/nfc/{tableId}), which UseStaticFiles/
        // UseDefaultFiles alone cannot resolve to index.html (there is no
        // literal file by that name). The fallback below serves it for any
        // GET under /nfc that UseStaticFiles did not already resolve to a
        // real asset file — the same SPA-shell behaviour the non-api-only
        // branch's own MapFallback gives the main bundle, just positioned
        // ahead of routing like QrWebRoot's own registration above.
        if (options.NfcWebRoot is { } nfcWebRoot)
        {
            var nfcFileProvider = new PhysicalFileProvider(nfcWebRoot);
            app.UseStaticFiles(new StaticFileOptions { FileProvider = nfcFileProvider, RequestPath = "/nfc" });
            app.Use(async (context, next) =>
            {
                if (HttpMethods.IsGet(context.Request.Method)
                    && context.Request.Path.StartsWithSegments("/nfc", StringComparison.Ordinal))
                {
                    context.Response.ContentType = "text/html; charset=utf-8";
                    await context.Response.SendFileAsync(Path.Combine(nfcWebRoot, "index.html"));
                    return;
                }

                await next();
            });
        }

        app.UseRouting();
        app.UseRateLimiter();
        app.Use(async (context, next) =>
        {
            context.Response.Headers["Content-Security-Policy"] =
                "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; " +
                "connect-src 'self' ws: wss:; object-src 'none'; base-uri 'none'; frame-ancestors 'none'";
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            context.Response.Headers["Cache-Control"] = context.Request.Path.StartsWithSegments("/api")
                ? "no-store"
                : "no-cache";
            await next();
        });
        var monitoring = app.Configuration.MonitoringEnabled();
        if (monitoring)
        {
            app.UseTraceCorrelation();
            _ = app.Services.GetRequiredService<ActivityPerformanceFeeder>();
            _ = app.Services.GetRequiredService<PerformanceBudgetRunner>();
        }

        UseDualScreenErrorHandling(app);
        UseSessionLock(app);

        MapApi(app);
        if (monitoring)
        {
            app.MapBrowserErrors();
            app.MapOfflineQueueReport();
            app.MapInteractionTelemetry();
        }

        app.MapCatalogManagement();
        app.MapMenuManagement();
        app.MapPurchasingManagement();
        app.MapProductionManagement();
        app.MapSettingsManagement();
        app.MapCustomerCreditTerms();
        app.MapCustomerAgingApi();
        app.MapBusinessIdentityLogoApi();
        app.MapStockMasterApi();
        app.MapRecipeCatalogMappingApi();
        app.MapRecipeCostSnapshotApi();
        app.MapInventoryReportingApi();
        app.MapEndOfDayApi();
        app.MapReconciliationCaseApi();
        app.MapPaymentSettlementApi();
        app.MapOnlineOrderReconciliationApi();
        app.MapChannelReportApi();
        app.MapProductMarginReportApi();
        app.MapOrderInvoiceApi();
        app.MapSecurityAdministrationApi();
        app.MapObservabilityApi();
        if (monitoring)
        {
            app.MapErrorEventEndpoints();
            app.MapPerformanceBudgetEndpoints();
            app.MapJourneyEndpoints();
        }
        app.MapTableManagementApi();
        app.MapKitchenOperationsApi();
        app.MapOrderManagementApi();
        app.MapNfcOrderingApi();
        app.MapQrOrderingApi();
        app.MapRelaySettingsApi();
        app.MapTokenTerminalSettingsApi();
        app.MapQnbCredentialSettingsApi();
        app.MapInvoiceSettingsApi();
        app.MapYemeksepetiWebhookApi();
        app.MapTrendyolGoWebhookApi();
        app.MapOnlineCatalogPublishingApi();
        app.MapOnlineOperationsApi();
        app.MapOnlinePlatformCredentialApi();
        app.MapOnlineChannelHealthApi();
        app.MapOnlineMenuApi();
        app.MapOnlineProblemsApi();
        app.MapOnlineStoreStatusApi();
        app.MapBillingSplitApi();
        app.MapAuthorizationDecisionApi();
        app.MapRoleManagementApi();
        app.MapOfflineReconciliationApi();
        app.MapWaiterNotificationsApi();
        app.MapCustomerDisplayScreensaverApi();
        app.MapWebPushApi();
        app.MapHelpRequestApi();
        app.MapCashSessionApi();
        app.MapPaymentTenderApi();
        app.MapBillReceiptApi();
        app.MapCustomerAccountApi();
        app.MapHub<CustomerDisplayHub>(CustomerDisplayHub.Route);
        app.MapMethods(
            "/api/{**path}",
            ["GET", "POST", "PUT", "PATCH", "DELETE", "OPTIONS"],
            (HttpContext context, Microsoft.AspNetCore.Routing.EndpointDataSource endpoints) =>
            {
                var allowed = MethodsAllowedAt(context.Request.Path, endpoints);
                if (allowed.Count == 0 || allowed.Contains(context.Request.Method))
                    return Error(context, StatusCodes.Status404NotFound, "NOT_FOUND", "İstenen API adresi bulunamadı.");

                context.Response.Headers.Allow = string.Join(", ", allowed);
                return Error(
                    context, StatusCodes.Status405MethodNotAllowed, "METHOD_NOT_ALLOWED", "Bu adres bu yöntemi desteklemiyor.");
            });

        if (options.ApiOnly)
        {
            // The reverse proxy serves the PosTerminal / WaiterPwa / Cashier
            // bundles and owns the SPA fallback; anything not matched by an API
            // route, hub or the QR static files (registered earlier, before
            // routing) is genuinely not found here.
            app.MapFallback((HttpContext context) => Error(
                context,
                StatusCodes.Status404NotFound,
                "NOT_FOUND",
                "İstenen adres bu API sunucusunda bulunmuyor."));
        }
        else
        {
            var fileProvider = new PhysicalFileProvider(options.WebRoot);
            app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = fileProvider });
            app.UseStaticFiles(new StaticFileOptions { FileProvider = fileProvider });
            app.MapFallback(async context =>
            {
                context.Response.ContentType = "text/html; charset=utf-8";
                await context.Response.SendFileAsync(Path.Combine(options.WebRoot, "index.html"));
            });
        }
        return app;
    }

    public static string TerminalGroup(Guid terminalId) => $"terminal:{terminalId:D}";

    /// <summary>
    /// V1-RMD-431: the Host's error pipeline, ASP.NET Core's exception handler middleware with the shared
    /// <see cref="ApiExceptionHandler"/> (ALKAROS.Host.Composition.Errors).
    /// </summary>
    public static IApplicationBuilder UseDualScreenErrorHandling(IApplicationBuilder application)
        => (application.ApplicationServices.GetService<ALKAROS.Observability.ErrorEvents.ErrorEventWriter>() is null
            ? application
            : application.UseMonitoringRequestTiming()).UseApiErrorHandling();

    // Shorter than compose's stop_grace_period, so the host finishes in-flight work and closes hubs before Docker kills it.
    public static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(35);

    private const string QrOrderPolicyName = "qr-order";

    // A QR visitor controls the session header, so the per-session cap alone is bypassed by sending a
    // different value each time (every value costs a database lookup); the per-address cap holds regardless.
    // Applies to every request before its own policy: the QR address cap above, and a per-address default
    // for any /api route that names no policy of its own.
    public const int NfcOrderAddressPermits = 20;

    private static RateLimitPartition<string> GlobalPartition(HttpContext context, int apiPermits, int qrOrderPermits)
    {
        var policy = context.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
        if (policy == QrOrderPolicyName)
            return FixedWindow($"{ClientPartition(context)}:qr-order-address", qrOrderPermits);
        if (policy == "nfc-order")
            return FixedWindow($"{ClientPartition(context)}:nfc-order-address", NfcOrderAddressPermits);
        if (policy is null && context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
            return FixedWindow($"{ClientPartition(context)}:api-default", apiPermits);
        return RateLimitPartition.GetNoLimiter("none");
    }

    private static RateLimitPartition<string> FixedWindow(string partitionKey, int permitLimit)
        => RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permitLimit,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true,
        });

    private const string PeerAddressItem = "alkaros.peer-address";

    // True when the TCP peer (not a forwarded address) sits inside the dedicated relay network.
    private static bool FromRelayNetwork(HttpContext context, IReadOnlyList<Microsoft.AspNetCore.HttpOverrides.IPNetwork>? networks)
        => networks is { Count: > 0 }
            && context.Items[PeerAddressItem] is IPAddress peer
            && networks.Any(network => network.Contains(peer));

    private static string ClientPartition(HttpContext context)
        => context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    // Root-caused while chasing a WaiterPwa E2E flake (2026-09-12): the
    // "login" policy partitions purely by remote IP (ClientPartition), 10
    // requests per rolling minute. Every Playwright test in a single suite
    // run connects from the SAME loopback IP, so the whole ~60-second run
    // shares ONE bucket - specs 01-04's own logins had already spent most
    // of the window's 10 permits by the time 05's load test fired 6 MORE
    // concurrent logins, tipping 2 of them into a real 429 (confirmed via
    // E2E_HOST_LOG, not guessed: "auth/login - 429" in the Host's own
    // access log at the exact failure). This is real production-appropriate
    // behaviour (anti-brute-force) that the E2E suite happened to trip over
    // by generating more traffic from one IP than any single real client
    // legitimately would in a minute - so the fix is a test-only override,
    // not a weaker default. ALKAROS_LOGIN_RATE_LIMIT_PERMITS lets the E2E
    // Host process opt into a generous limit; unset (every real deployment)
    // keeps today's 10/minute exactly as-is.
    private static int LoginRateLimitPermits()
        => int.TryParse(Environment.GetEnvironmentVariable("ALKAROS_LOGIN_RATE_LIMIT_PERMITS"), out var configured) && configured > 0
            ? Math.Min(configured, MaxLoginRateLimitPermits)
            : 10;

    // The override exists for end-to-end runs; a mistyped or hostile value must not remove the brute-force bound.
    public const int MaxLoginRateLimitPermits = 600;

    private static string RoutePartition(HttpContext context, string routeName, string operation)
    {
        var routeValue = context.Request.RouteValues.TryGetValue(routeName, out var value)
            ? Convert.ToString(value, CultureInfo.InvariantCulture)
            : null;
        return $"{ClientPartition(context)}:{operation}:{routeValue ?? "missing"}";
    }

    /// <summary>
    /// V12-CWB-001: same partitioning idea as <see cref="RoutePartition"/>
    /// but keyed by a request header instead of a route value — a QR
    /// customer's session token has no route segment of its own to key on.
    /// Headers (unlike the request body) are available before rate limiting
    /// runs, so this needs no special handler-side wiring.
    /// </summary>
    private static string HeaderPartition(HttpContext context, string headerName, string operation)
    {
        var headerValue = context.Request.Headers[headerName].ToString();
        return $"{operation}:{(string.IsNullOrEmpty(headerValue) ? "missing" : headerValue)}";
    }

    /// <summary>The methods the real API routes accept at a path (the catch-all fallback does not count).</summary>
    private static SortedSet<string> MethodsAllowedAt(PathString path, Microsoft.AspNetCore.Routing.EndpointDataSource endpoints)
    {
        var allowed = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var endpoint in endpoints.Endpoints.OfType<Microsoft.AspNetCore.Routing.RouteEndpoint>())
        {
            if (endpoint.RoutePattern.RawText is not { } template
                || template.Contains("{**path}", StringComparison.Ordinal)
                || endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.HttpMethodMetadata>() is not { } methods)
            {
                continue;
            }

            var matcher = new Microsoft.AspNetCore.Routing.Template.TemplateMatcher(
                Microsoft.AspNetCore.Routing.Template.TemplateParser.Parse(template), new Microsoft.AspNetCore.Routing.RouteValueDictionary());
            if (matcher.TryMatch(path, new Microsoft.AspNetCore.Routing.RouteValueDictionary()))
                allowed.UnionWith(methods.HttpMethods);
        }

        return allowed;
    }

    private static IResult Error(HttpContext context, int status, string code, string message)
        => Results.Json(
            new ApiErrorEnvelope(new ApiError(code, message, status, context.TraceIdentifier)),
            statusCode: status);

}
