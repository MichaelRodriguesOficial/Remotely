using Microsoft.OpenApi;
using Monitaris.Shared.Models.Dtos;
using Monitaris.Server.Extensions;
using Bitbound.SimpleMessenger;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Monitaris.Server.Auth;
using Monitaris.Server.Components.Account;
using Monitaris.Server.Data;
using Monitaris.Server.Hubs;
using Monitaris.Server.Models;
using Monitaris.Server.Options;
using Monitaris.Server.Services;
using Monitaris.Server.Services.Stores;
using Monitaris.Shared.Entities;
using Monitaris.Shared.Interfaces;
using Monitaris.Shared.Services;
using Monitaris.Shared.Utilities;
using Monitaris.Server.Utilities;
using Serilog;
using System.Net;
using System.Threading.RateLimiting;
using RatePolicyNames = Monitaris.Server.RateLimiting.PolicyNames;
using Monitaris.Server.Filters;

var builder = WebApplication.CreateBuilder(args);
var configuration = builder.Configuration;
var services = builder.Services;

// "Remotely_" é o prefixo de antes da troca de nome: quem já usa continua funcionando sem mexer
// no docker-compose. Se os dois existirem, vale o novo.
configuration.AddEnvironmentVariables(LegacyNames.EnvironmentPrefix);
configuration.AddEnvironmentVariables("Monitaris_");
LegacyNames.UseExistingSqliteDatabase(configuration);

services.Configure<ApplicationOptions>(
    configuration.GetSection(ApplicationOptions.SectionKey));

var appOptions = configuration
    .GetSection(ApplicationOptions.SectionKey)
    .Get<ApplicationOptions>();

services
    .AddRazorComponents()
    .AddInteractiveServerComponents();

services.AddRazorPages();
// Registra o ApiExplorer dos controllers, usado pelo Swagger.
services.AddControllers();

services.AddCascadingAuthenticationState();
services.AddScoped<IdentityUserAccessor>();
services.AddScoped<IdentityRedirectManager>();
services.AddScoped<AuthenticationStateProvider, IdentityRevalidatingAuthenticationStateProvider>();

var dbProvider = appOptions?.DbProvider?.ToLower();

switch (dbProvider)
{
    case "sqlite":
        services.AddDbContext<AppDb, SqliteDbContext>(
            contextLifetime: ServiceLifetime.Transient,
            optionsLifetime: ServiceLifetime.Transient);
        break;

    case "sqlserver":
        services.AddDbContext<AppDb, SqlServerDbContext>(
            contextLifetime: ServiceLifetime.Transient,
            optionsLifetime: ServiceLifetime.Transient);
        break;

    case "postgresql":
        services.AddDbContext<AppDb, PostgreSqlDbContext>(
            contextLifetime: ServiceLifetime.Transient,
            optionsLifetime: ServiceLifetime.Transient);
        break;

    default:
        throw new InvalidOperationException(
            $"Invalid DBProvider: {dbProvider}.  Ensure a valid value " +
            $"is set in appsettings.json or environment variables.");
}

using AppDb appDb = dbProvider switch
{
    "sqlite" => new SqliteDbContext(builder.Configuration, builder.Environment),
    "sqlserver" => new SqlServerDbContext(builder.Configuration, builder.Environment),
    "postgresql" => new PostgreSqlDbContext(builder.Configuration, builder.Environment),
    _ => throw new InvalidOperationException($"Invalid DBProvider: {dbProvider}")
};

await appDb.Database.MigrateAsync();
var settings = await appDb.GetAppSettings();

ConfigureSerilog(builder, settings);

builder.Logging.AddConfiguration(builder.Configuration.GetSection("Logging"));

if (OperatingSystem.IsWindows() && settings.EnableWindowsEventLog)
{
    builder.Logging.AddEventLog();
}

builder.Services.AddAuthentication(options =>
{
    options.DefaultScheme = IdentityConstants.ApplicationScheme;
    options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
})
    .AddIdentityCookies();

// Guarda o último acesso ao painel (aparece na aba Usuários e em Minha conta).
services.ConfigureApplicationCookie(options =>
{
    options.Events.OnSignedIn = async context =>
    {
        var userId = context.Principal?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (!string.IsNullOrWhiteSpace(userId))
        {
            await context.HttpContext.RequestServices.GetRequiredService<IDataService>().SetLastLogin(userId);
        }
    };
});

services.AddIdentityCore<MonitarisUser>(options =>
{
    options.Stores.MaxLengthForKeys = 128;

    // As regras de senha vêm da política configurável (ConfigurablePasswordValidator);
    // o validador padrão do Identity fica sem exigências para não duplicar as mensagens.
    options.Password.RequireNonAlphanumeric = false;
    options.Password.RequireDigit = false;
    options.Password.RequireUppercase = false;
    options.Password.RequireLowercase = false;
    options.Password.RequiredLength = 1;
    options.Password.RequiredUniqueChars = 1;

    // Bloqueio por tentativas erradas: valores reais aplicados da configuração (PasswordPolicy.ApplyLockout).
    options.Lockout.AllowedForNewUsers = true;
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
})
    .AddPasswordValidator<ConfigurablePasswordValidator>()
    .AddEntityFrameworkStores<AppDb>()
    .AddSignInManager()
    .AddDefaultTokenProviders();

// Anota quando a senha mudou, para a validade configurável.
services.AddScoped<IPasswordHasher<MonitarisUser>, TrackingPasswordHasher>();

services.AddScoped<IAuthorizationHandler, TwoFactorRequiredHandler>();
services.AddScoped<IAuthorizationHandler, OrganizationAdminRequirementHandler>();
services.AddScoped<IAuthorizationHandler, ServerAdminRequirementHandler>();
services.AddSingleton<IEmailSender<MonitarisUser>, IdentityNoOpEmailSender>();

services.AddAuthorization(options =>
{
    options.AddPolicy(PolicyNames.TwoFactorRequired, builder =>
    {
        builder.Requirements.Add(new TwoFactorRequiredRequirement());
    });

    options.AddPolicy(PolicyNames.OrganizationAdminRequired, builder =>
    {
        builder.Requirements.Add(new OrganizationAdminRequirement());
    });

    options.AddPolicy(PolicyNames.ServerAdminRequired, builder =>
    {
        builder.Requirements.Add(new ServerAdminRequirement());
    });
});

services.AddDatabaseDeveloperPageExceptionFilter();

if (settings.UseHttpLogging)
{
    services.AddHttpLogging(options =>
    {
        options.RequestHeaders.Add("X-Forwarded-For");
        options.RequestHeaders.Add("X-Forwarded-Proto");
        options.RequestHeaders.Add("X-Forwarded-Host");
        options.RequestHeaders.Add("X-Original-For");
        options.RequestHeaders.Add("X-Original-Proto");
        options.RequestHeaders.Add("X-Original-Host");
        options.RequestHeaders.Add("Host");
    });
}

services.AddCors(options =>
{
    if (settings.TrustedCorsOrigins is { Count: > 0 } trustedOrigins)
    {
        options.AddPolicy("TrustedOriginPolicy", builder => builder
            .WithOrigins(trustedOrigins.ToArray())
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials()
        );
    }
});

services.Configure<ForwardedHeadersOptions>(options =>
{
    // Só IP do cliente e esquema (http/https). X-Forwarded-Host fica de fora: um
    // cliente poderia mandar esse cabeçalho através do proxy e trocar o endereço
    // usado nos links de e-mail (ex.: redefinição de senha apontando para outro site).
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = null;

    // Default Docker host. We want to allow forwarded headers from this address.
    if (IPAddress.TryParse(appOptions?.DockerGatewayIp, out var dockerGatewayIp))
    {
        options.KnownProxies.Add(dockerGatewayIp);
    }

    var runningInContainer = string.Equals(
        Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase);

    if (appOptions?.TrustPrivateNetworkProxies == true)
    {
        // Ligado explicitamente: qualquer endereço de rede privada pode ser o proxy.
        foreach (var network in new[] { "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "fc00::/7" })
        {
            options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
        }
    }
    else if (appOptions?.TrustPrivateNetworkProxies != false && runningInContainer)
    {
        // Padrão no Docker: confia só nas redes internas do próprio contêiner (a ponte
        // do Docker, por onde chega o proxy reverso). Computadores da rede local que
        // acessam a porta publicada diretamente não podem forjar IP nem esquema.
        foreach (var network in ContainerNetworks.GetLocalNetworks())
        {
            options.KnownIPNetworks.Add(network);
        }
    }

    if (settings.KnownProxies is { Count: > 0 } knownProxies)
    {
        foreach (var proxy in knownProxies)
        {
            if (IPAddress.TryParse(proxy, out var ip))
            {
                options.KnownProxies.Add(ip);
            }
        }
    }
});

services.AddSignalR(options =>
{
    options.EnableDetailedErrors = builder.Environment.IsDevelopment();
    options.MaximumReceiveMessageSize = 100_000;
})
    .AddJsonProtocol(options =>
    {
        options.PayloadSerializerOptions.PropertyNameCaseInsensitive = true;
    })
    .AddMessagePackProtocol()
    // O inventário (compactado) dos agentes pode passar dos 100 KB em máquinas
    // com muitos softwares instalados.
    .AddHubOptions<AgentHub>(options => options.MaximumReceiveMessageSize = 2_000_000)
    // Viewer do controle remoto: pings mais frequentes para perceber logo um navegador
    // que sumiu sem avisar (queda de rede, notebook fechado) e liberar a sessão do usuário.
    .AddHubOptions<ViewerHub>(options =>
    {
        options.KeepAliveInterval = TimeSpan.FromSeconds(5);
        options.ClientTimeoutInterval = TimeSpan.FromSeconds(20);
    });

// Persist Data Protection keys (used for auth cookies, antiforgery tokens, etc.)
// in AppData so they survive container restarts and upgrades.  Without this,
// every restart would generate new keys and sign out all users.
var dataProtectionKeysDir = Path.Combine(builder.Environment.ContentRootPath, "AppData", "DataProtectionKeys");
Directory.CreateDirectory(dataProtectionKeysDir);
services
    .AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeysDir));

services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    var authPermitLimit = appOptions is { AuthRateLimitPerMinute: > 0 } ?
        appOptions.AuthRateLimitPerMinute :
        20;

    // Throttle authentication endpoints per client IP to slow down
    // brute-force and credential-stuffing attempts.
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
    {
        if (!IsAuthenticationRequest(httpContext.Request))
        {
            return RateLimitPartition.GetNoLimiter("unlimited");
        }

        var clientIp = $"{httpContext.Connection.RemoteIpAddress}";
        return RateLimitPartition.GetFixedWindowLimiter($"auth:{clientIp}", _ => new FixedWindowRateLimiterOptions()
        {
            PermitLimit = authPermitLimit,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });
    });

    options.AddConcurrencyLimiter(RatePolicyNames.AgentUpdateDownloads, clOptions =>
    {
        clOptions.QueueLimit = int.MaxValue;

        clOptions.PermitLimit =
            settings.MaxConcurrentUpdates <= 0 ?
                10 :
                settings.MaxConcurrentUpdates;
    });
});
services.AddHttpClient();
services.AddLogging();
if (builder.Environment.IsDevelopment())
{
    services.AddScoped<IEmailSenderEx, EmailSenderFake>();
}
else
{
    services.AddScoped<IEmailSender<MonitarisUser>, EmailSenderEx>();
    services.AddScoped<IEmailSenderEx, EmailSenderEx>();
}
services.AddSingleton<IAppDbFactory, AppDbFactory>();
services.AddSingleton<Monitaris.Server.Services.Email.IEmailRenderer, Monitaris.Server.Services.Email.EmailRenderer>();
services.AddSingleton<IEmailQueue, EmailQueueService>();
services.AddSingleton<IAccessProfileService, AccessProfileService>();
services.AddSingleton<IUninstallQueue, UninstallQueue>();
services.AddScoped<IOrganizationRemover, OrganizationRemover>();
services.AddSingleton<IPciIdsDatabase, PciIdsDatabase>();
services.AddTransient<IDataService, DataService>();
services.AddScoped<ApiAuthorizationFilter>();
services.AddScoped<LocalOnlyFilter>();
services.AddScoped<ExpiringTokenFilter>();
services.AddHostedService<DataCleanupService>();
if (!builder.Environment.IsDevelopment())
{
    services.AddHostedService<EmailQueueWorker>();
}
services.AddSingleton<ServerResources>();
services.AddSingleton<IServerResources>(x => x.GetRequiredService<ServerResources>());
services.AddHostedService(x => x.GetRequiredService<ServerResources>());
services.AddHostedService<ScriptScheduler>();
services.AddHostedService<ScheduledDiagnosticsService>();
services.AddSingleton<Monitaris.Server.Services.Deploy.IDeployService, Monitaris.Server.Services.Deploy.DeployService>();
services.AddSingleton<Monitaris.Server.Services.Deploy.IPolicyService, Monitaris.Server.Services.Deploy.PolicyService>();
services.AddScoped<Monitaris.Server.Services.Dashboard.IDashboardService, Monitaris.Server.Services.Dashboard.DashboardService>();
services.AddSingleton<Monitaris.Server.Services.Monitoring.IMonitoringService, Monitaris.Server.Services.Monitoring.MonitoringService>();
services.AddHostedService<Monitaris.Server.Services.Monitoring.MonitorWorker>();
services.AddSingleton<Monitaris.Server.Services.Location.ILocationService, Monitaris.Server.Services.Location.LocationService>();
services.AddHostedService<Monitaris.Server.Services.Location.LostModeWorker>();
services.AddSingleton<Monitaris.Server.Services.Compliance.IComplianceService, Monitaris.Server.Services.Compliance.ComplianceService>();
services.AddHostedService<Monitaris.Server.Services.Compliance.ComplianceWorker>();
services.AddSingleton<Monitaris.Server.Services.Wipe.IRemoteWipeService, Monitaris.Server.Services.Wipe.RemoteWipeService>();
services.AddHostedService<Monitaris.Server.Services.Wipe.RemoteWipeWorker>();
services.AddSingleton<Monitaris.Server.Services.Reports.IReportScheduleService, Monitaris.Server.Services.Reports.ReportScheduleService>();
services.AddHostedService<Monitaris.Server.Services.Reports.ReportScheduleWorker>();
services.AddSingleton<Monitaris.Server.Services.Deploy.DeployDispatcher>();
services.AddSingleton<Monitaris.Server.Services.Deploy.IDeployDispatcher>(x => x.GetRequiredService<Monitaris.Server.Services.Deploy.DeployDispatcher>());
services.AddHostedService(x => x.GetRequiredService<Monitaris.Server.Services.Deploy.DeployDispatcher>());
services.AddSingleton<IUpgradeService, UpgradeService>();
services.AddSingleton<AgentUpdater>();
services.AddSingleton<IAgentUpdater>(x => x.GetRequiredService<AgentUpdater>());
services.AddHostedService(x => x.GetRequiredService<AgentUpdater>());
services.AddScoped<IToastService, ToastService>();
services.AddScoped<IModalService, ModalService>();
services.AddScoped<IConfirmService, ConfirmService>();
services.AddScoped<IJsInterop, JsInterop>();
services.AddScoped<IPanelBrandingNotifier, PanelBrandingNotifier>();
services.AddSingleton<IAgentBrandingNotifier, AgentBrandingNotifier>();
services.AddScoped<Monitaris.Server.Services.Audit.IAuditLog, Monitaris.Server.Services.Audit.AuditLog>();
services.AddScoped<ICircuitConnection, CircuitConnection>();
services.AddScoped(x => (CircuitHandler)x.GetRequiredService<ICircuitConnection>());
services.AddSingleton<ICircuitManager, CircuitManager>();
services.AddScoped<IAuthService, AuthService>();
services.AddScoped<ITagCatalog, TagCatalog>();
services.AddScoped<ISelectedCardsStore, SelectedCardsStore>();
services.AddScoped<IDeviceListState, DeviceListState>();
services.AddScoped<IDeviceModalState, DeviceModalState>();
services.AddScoped<IExpiringTokenService, ExpiringTokenService>();
services.AddScoped<IScriptScheduleDispatcher, ScriptScheduleDispatcher>();
services.AddScoped<IAgentScriptRunner, AgentScriptRunner>();
services.AddSingleton<IOtpProvider, OtpProvider>();
services.AddSingleton<IEmbeddedServerDataProvider, EmbeddedServerDataProvider>();
services.AddSingleton<ILogsManager, LogsManager>();
services.AddScoped<IThemeProvider, ThemeProvider>();
services.AddScoped<IChatSessionStore, ChatSessionStore>();
services.AddScoped<ITerminalStore, TerminalStore>();
services.AddScoped<ViewerAuthorizationFilter>();
services.AddSingleton(WeakReferenceMessenger.Default);
services.AddSingleton<ISessionRecordingSink, SessionRecordingSink>();
services.AddSingleton<IDesktopStreamCache, DesktopStreamCache>();
services.AddSingleton<IRemoteControlSessionCache, RemoteControlSessionCache>();
services.AddSingleton<IRemoteControlAuditService, RemoteControlAuditService>();
services.AddSingleton<IRemoteSessionNotifier, RemoteSessionNotifier>();
services.AddSingleton<IRemoteControlLauncher, RemoteControlLauncher>();
services.AddSingleton<IGlpiClient, GlpiClient>();
services.AddHostedService<RemoteControlIdleMonitor>();
services.AddSingleton<ISystemTime, SystemTime>();
services.AddSingleton<IAgentHubSessionCache, AgentHubSessionCache>();
services.AddHostedService<RemoteControlSessionCleaner>();
services.AddHostedService<RemoteControlSessionReconnector>();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Monitaris API",
        Version = AppVersionHelper.GetAppVersion(),
        Description =
            "API do Monitaris para integrar com GLPI, n8n, scripts e outras ferramentas.\n\n" +
            "**Autenticação:** crie uma chave em **Administração → Chaves de API** e envie o cabeçalho " +
            "`X-Api-Key: {id-da-chave}:{segredo}`. Nesta página, as chamadas também funcionam com a sua sessão do painel.\n\n" +
            "**Permissões:** cada chave só chama o que foi liberado para ela (ex.: `devices.read` para ler computadores, " +
            "`scripts.run` para distribuir pacotes). Sem a permissão, a resposta é **403** com a permissão que faltou. " +
            "Chaves criadas antes da v1.43 podem tudo.\n\n" +
            "**Erros:** respostas 400, 403, 404 e 409 trazem `{ \"error\": \"motivo\" }`.",
        Contact = new OpenApiContact
        {
            Name = "Michael Rodrigues",
            Url = new Uri("https://github.com/MichaelRodriguesOficial/Monitaris")
        },
        License = new OpenApiLicense
        {
            Name = "GPL-3.0",
            Url = new Uri("https://github.com/MichaelRodriguesOficial/Monitaris/blob/master/LICENSE")
        }
    });

    options.AddSecurityDefinition("ApiKey", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.ApiKey,
        In = ParameterLocation.Header,
        Name = "X-Api-Key",
        Description = "Chave de API no formato {id-da-chave}:{segredo}."
    });

    // Swashbuckle 10 / Microsoft.OpenApi 2: a exigência referencia o esquema pelo documento.
    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("ApiKey", document)] = []
    });

    // Comentários dos controllers (resumos e parâmetros) na documentação.
    var xmlDocs = Path.Combine(AppContext.BaseDirectory, "Monitaris_Server.xml");
    if (File.Exists(xmlDocs))
    {
        options.IncludeXmlComments(xmlDocs, includeControllerXmlComments: true);
    }

    // Seções em português, na ordem do menu.
    options.TagActionsBy(api => [Monitaris.Server.API.ApiDocTags.For(api.ActionDescriptor.RouteValues["controller"])]);
    options.OrderActionsBy(api => $"{Monitaris.Server.API.ApiDocTags.Order(api.ActionDescriptor.RouteValues["controller"]):D2}_{api.RelativePath}");

    // Tipos com o mesmo nome em namespaces diferentes não podem colidir no documento.
    options.CustomSchemaIds(type => type.FullName?.Replace("+", "."));
    options.ResolveConflictingActions(descriptions => descriptions.First());

    // Só os endpoints /api entram na documentação; as rotas internas de login ficam de fora.
    options.DocInclusionPredicate((_, description) =>
        description.RelativePath?.StartsWith("api/", StringComparison.OrdinalIgnoreCase) == true);
});

var app = builder.Build();

// Bloqueio por tentativas erradas conforme a política de senha salva.
PasswordPolicy.ApplyLockout(app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<IdentityOptions>>().Value, settings);

app.UseForwardedHeaders();

// Agentes instalados antes da troca de nome pedem o instalador e os pacotes pelo nome antigo.
app.UseLegacyContentNames();

app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["X-Content-Type-Options"] = "nosniff";
    headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    headers["X-Permitted-Cross-Domain-Policies"] = "none";
    // O painel não usa câmera, microfone, localização do navegador, pagamentos nem USB.
    headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";

    // Clickjacking protection.  Monitaris can only be framed by itself unless
    // additional origins are explicitly allowed in ApplicationOptions.
    // Só a lista de origens: um ";" na configuração não pode acrescentar outras regras ao cabeçalho.
    var frameAncestors = appOptions?.AllowedFrameAncestors?.Replace(";", " ").Replace(",", " ").Trim();
    if (string.IsNullOrWhiteSpace(frameAncestors))
    {
        headers["X-Frame-Options"] = "SAMEORIGIN";
        headers["Content-Security-Policy"] = "frame-ancestors 'self'; object-src 'none'; base-uri 'self'";
    }
    else
    {
        headers["Content-Security-Policy"] = $"frame-ancestors 'self' {frameAncestors}; object-src 'none'; base-uri 'self'";
    }

    await next();
});

app.UseRateLimiter();

if (settings.UseHttpLogging)
{
    app.UseHttpLogging();
}

if (app.Environment.IsDevelopment())
{
    app.UseDeveloperExceptionPage();
    app.UseMigrationsEndPoint();
}
else
{
    app.UseExceptionHandler("/Error");
    if (settings.UseHsts)
    {
        app.UseHsts();
    }
    // Só redireciona quando o próprio servidor tem uma porta HTTPS. Atrás de proxy
    // (Docker + aaPanel/Nginx) quem faz o HTTPS é o proxy; o servidor só escuta HTTP
    // e o redirecionamento não teria para onde ir (gerava o aviso
    // "Failed to determine the https port for redirect").
    var serverHasHttps =
        !string.IsNullOrWhiteSpace(app.Configuration["HTTPS_PORTS"]) ||
        !string.IsNullOrWhiteSpace(app.Configuration["HTTPS_PORT"]) ||
        !string.IsNullOrWhiteSpace(app.Configuration["ASPNETCORE_HTTPS_PORTS"]) ||
        !string.IsNullOrWhiteSpace(app.Configuration["ASPNETCORE_HTTPS_PORT"]) ||
        (app.Configuration["URLS"] ?? app.Configuration["ASPNETCORE_URLS"] ?? string.Empty)
            .Contains("https://", StringComparison.OrdinalIgnoreCase) ||
        app.Configuration.GetSection("Kestrel:Endpoints").GetChildren()
            .Any(x => (x["Url"] ?? string.Empty).StartsWith("https://", StringComparison.OrdinalIgnoreCase));

    if (settings.RedirectToHttps && serverHasHttps)
    {
        app.UseHttpsRedirection();
    }
}

app.UseViewerAssetVersioning();
ConfigureStaticFiles();

app.UseRouting();

// CORS must run after routing and before authentication/authorization.
app.UseCors("TrustedOriginPolicy");
app.UseAuthentication();
app.UseAuthorization();

// Senha vencida (política com validade): leva para a troca de senha antes de abrir o painel.
app.Use(async (context, next) =>
{
    var path = context.Request.Path;
    if (HttpMethods.IsGet(context.Request.Method) &&
        context.User.Identity?.IsAuthenticated == true &&
        !path.StartsWithSegments("/Account") &&
        !path.StartsWithSegments("/_blazor") &&
        !path.StartsWithSegments("/_framework") &&
        !path.StartsWithSegments("/_content") &&
        !path.StartsWithSegments("/api") &&
        !path.StartsWithSegments("/hubs") &&
        !Path.HasExtension(path.Value) &&
        context.Request.Headers.Accept.ToString().Contains("text/html"))
    {
        var dataService = context.RequestServices.GetRequiredService<IDataService>();
        var policy = await dataService.GetSettings();
        var userId = context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (policy.PasswordMaxAgeDays > 0 && userId is not null)
        {
            var user = await dataService.GetUserById(userId);
            if (user is not null && !string.IsNullOrEmpty(user.PasswordHash) && user.PasswordChangedAt is null)
            {
                // Senha anterior à política: o prazo começa a contar agora.
                await dataService.SetPasswordChangedAt(userId, DateTimeOffset.Now);
            }
            else if (user is not null && PasswordPolicy.IsExpired(policy, user, DateTimeOffset.Now))
            {
                context.Response.Redirect("/Account/Manage/ChangePassword?vencida=1");
                return;
            }
        }
    }
    await next();
});

if (app.Environment.IsDevelopment() || appOptions?.EnableSwagger != false)
{
    // A documentação da API fica disponível só para usuários logados no painel.
    app.Use(async (context, next) =>
    {
        if (context.Request.Path.StartsWithSegments("/swagger") &&
            context.User.Identity?.IsAuthenticated != true)
        {
            if (context.Request.Path.Value?.EndsWith(".json", StringComparison.OrdinalIgnoreCase) == true)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            var returnUrl = Uri.EscapeDataString($"{context.Request.PathBase}{context.Request.Path}");
            context.Response.Redirect($"{context.Request.PathBase}/Account/Login?ReturnUrl={returnUrl}");
            return;
        }

        // Documentação da API: só administradores (é o mesmo público das Chaves de API, em Integrações).
        if (context.Request.Path.StartsWithSegments("/swagger"))
        {
            var authorization = context.RequestServices.GetRequiredService<Microsoft.AspNetCore.Authorization.IAuthorizationService>();
            var allowed = await authorization.AuthorizeAsync(context.User, PolicyNames.OrganizationAdminRequired);
            if (!allowed.Succeeded)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
        }

        await next();
    });

    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.DocumentTitle = "Monitaris API";
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "Monitaris API v1");
        options.DisplayRequestDuration();
        options.EnableTryItOutByDefault();
    });
}

app.UseAntiforgery();


app.MapRazorPages();
app.MapHub<DesktopHub>("/hubs/desktop");
app.MapHub<ViewerHub>("/hubs/viewer");

// sendBeacon do viewer ao fechar a página: encerra a sessão de controle remoto na hora.
// O token é secreto, de uso único e preso à conexão; sem ele o pedido não faz nada.
app.MapPost("/api/viewer/closed", async (HttpContext http, IHubContext<DesktopHub, IDesktopHubClient> desktopHub, IRemoteControlAuditService audit) =>
{
    var buffer = new char[129];
    using var reader = new StreamReader(http.Request.Body);
    var read = await reader.ReadBlockAsync(buffer, 0, buffer.Length);
    var token = new string(buffer, 0, read).Trim();
    if (token.Length is < 32 or > 128 || !token.All(char.IsAsciiHexDigit))
    {
        return Results.BadRequest();
    }

    await ViewerHub.CloseByToken(token, desktopHub, audit);
    return Results.NoContent();
}).DisableAntiforgery().ExcludeFromDescription();
// "Reconectar" do visualizador: abre uma sessão nova no mesmo computador (com as regras de
// aceite e o perfil de quem pede) e devolve o endereço do visualizador quando o app está pronto.
app.MapPost("/api/viewer/reconnect", async (HttpContext http, ViewerReconnectRequest request, IDataService dataService, IRemoteControlLauncher launcher) =>
{
    if (string.IsNullOrWhiteSpace(request.DeviceId) || http.User.Identity?.Name is not { } userName)
    {
        return Results.BadRequest();
    }

    var userResult = await dataService.GetUserByName(userName);
    if (!userResult.IsSuccess)
    {
        return Results.Unauthorized();
    }

    var launch = await launcher.Launch(userResult.Value, request.DeviceId, request.ViewOnly, $"viewer-reconnect-{Guid.NewGuid():N}");
    if (!launch.IsSuccess)
    {
        return Results.Json(new { error = launch.Reason }, statusCode: StatusCodes.Status409Conflict);
    }

    var session = launch.Value;
    if (!await session.WaitForSessionReady(TimeSpan.FromSeconds(30)))
    {
        return Results.Json(new { error = "O computador não abriu o acesso a tempo. Tente de novo." }, statusCode: StatusCodes.Status504GatewayTimeout);
    }

    return Results.Json(new
    {
        url = ViewerUrl.Unattended(session.UnattendedSessionId, session.AccessKey, request.ViewOnly, session.DeviceId)
    });
}).RequireAuthorization(PolicyNames.TwoFactorRequired).DisableAntiforgery().ExcludeFromDescription();

// Anexos do chat avulso (enviados pelo técnico ou pelo usuário), só para quem é da organização do arquivo.
app.MapGet("/api/chat-files/{id}", async (HttpContext http, string id, IDataService dataService) =>
{
    if (http.User.Identity?.Name is not { } userName)
    {
        return Results.Unauthorized();
    }

    var userResult = await dataService.GetUserByName(userName);
    var fileResult = await dataService.GetSharedFiled(id);
    if (!userResult.IsSuccess || !fileResult.IsSuccess ||
        fileResult.Value.OrganizationID != userResult.Value.OrganizationID)
    {
        return Results.NotFound();
    }

    var file = fileResult.Value;
    var name = Path.GetFileName(file.FileName ?? "arquivo");
    var contentType = ChatLimits.ContentTypeFor(name);
    var inline = ChatLimits.IsImage(contentType, name) && !http.Request.Query.ContainsKey("download");
    http.Response.Headers["X-Content-Type-Options"] = "nosniff";
    return inline
        ? Results.File(file.FileContents, contentType)
        : Results.File(file.FileContents, "application/octet-stream", name);
}).RequireAuthorization(PolicyNames.TwoFactorRequired).ExcludeFromDescription();

// Gravação de uma sessão remota (histórico de sessões). Só administradores da organização da sessão.
app.MapGet("/api/recordings/{logId}", async (HttpContext http, string logId, IDataService dataService, IRemoteControlAuditService audit) =>
{
    if (http.User.Identity?.Name is not { } userName)
    {
        return Results.Unauthorized();
    }

    var userResult = await dataService.GetUserByName(userName);
    if (!userResult.IsSuccess || !userResult.Value.IsAdministrator)
    {
        return Results.Forbid();
    }

    var log = await audit.GetSession(logId);
    if (log is null || log.OrganizationID != userResult.Value.OrganizationID)
    {
        return Results.NotFound();
    }

    var path = SessionRecordingSink.ResolveRecordingPath(log.RecordingFile);
    if (path is null || !File.Exists(path))
    {
        return Results.NotFound();
    }

    var download = http.Request.Query.ContainsKey("download");
    return Results.File(path, "video/webm", download ? Path.GetFileName(path) : null, enableRangeProcessing: true);
}).RequireAuthorization(PolicyNames.TwoFactorRequired).ExcludeFromDescription();

app.MapHub<AgentHub>("/hubs/service");
app.MapControllers();

// No .NET 10 o script do Blazor (_framework/blazor.web.js) é um "static web asset"
// servido pelo manifesto de endpoints. Sem isto, a página carrega mas nenhum botão funciona.
app.MapStaticAssets();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.MapAdditionalIdentityEndpoints();

using (var scope = app.Services.CreateScope())
{
    var dataService = scope.ServiceProvider.GetRequiredService<IDataService>();

    await dataService.SetAllDevicesNotOnline();
    await dataService.CleanupOldRecords();
}

await app.RunAsync();

static bool IsAuthenticationRequest(HttpRequest request)
{
    if (!HttpMethods.IsPost(request.Method))
    {
        return false;
    }

    var path = request.Path;
    return
        path.StartsWithSegments("/Account/Login", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/Account/LoginWith2fa", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/Account/LoginWithRecoveryCode", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/Account/Register", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/Account/ForgotPassword", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/Account/ResetPassword", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/Account/ResendEmailConfirmation", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/api/Login", StringComparison.OrdinalIgnoreCase) ||
        // Legacy remote control endpoint that accepts email/password in the body.
        path.Equals("/api/RemoteControl", StringComparison.OrdinalIgnoreCase) ||
        // Cadastro de computador sem login (instalador com -DeviceAlias/-DeviceGroup): limita por IP.
        path.Equals("/api/Devices", StringComparison.OrdinalIgnoreCase) ||
        // Formulário público de pedido de suporte (manda e-mail para a organização).
        path.StartsWithSegments("/get-support", StringComparison.OrdinalIgnoreCase);
}

void ConfigureStaticFiles()
{
    var provider = new FileExtensionContentTypeProvider();
    provider.Mappings[".ps1"] = "application/octet-stream";
    provider.Mappings[".exe"] = "application/octet-stream";
    provider.Mappings[".dll"] = "application/octet-stream";
    provider.Mappings[".appimage"] = "application/octet-stream";
    provider.Mappings[".zip"] = "application/octet-stream";
    provider.Mappings[".config"] = "application/octet-stream";
    app.UseStaticFiles();
    var contentPath = Path.Combine(app.Environment.WebRootPath, "Content");

    if (Directory.Exists(contentPath))
    {
        app.UseStaticFiles(new StaticFileOptions()
        {
            FileProvider = new PhysicalFileProvider(Path.Combine(app.Environment.WebRootPath, "Content")),
            ServeUnknownFileTypes = true,
            RequestPath = new PathString("/Content"),
            ContentTypeProvider = provider,
            DefaultContentType = "application/octet-stream"
        });
    }

    // Needed for Let's Encrypt.
    if (Directory.Exists(Path.Combine(app.Environment.ContentRootPath, ".well-known")))
    {
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new PhysicalFileProvider(Path.Combine(app.Environment.ContentRootPath, @".well-known")),
            RequestPath = new PathString("/.well-known"),
            ServeUnknownFileTypes = true
        });
    }
}

void ConfigureSerilog(WebApplicationBuilder webAppBuilder, SettingsModel settings)
{
    try
    {
        var dataRetentionDays = settings.DataRetentionInDays;
        if (dataRetentionDays <= 0)
        {
            dataRetentionDays = 7;
        }

        var logPath = LogsManager.DefaultLogsDirectory;

        void ApplySharedLoggerConfig(LoggerConfiguration loggerConfiguration)
        {
            loggerConfiguration
                .Enrich.FromLogContext()
                .Enrich.WithThreadId()
                .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj} {Properties}{NewLine}{Exception}")
                .WriteTo.File($"{logPath}/Monitaris_Server.log",
                    rollingInterval: RollingInterval.Day,
                    retainedFileTimeLimit: TimeSpan.FromDays(dataRetentionDays),
                    outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj} {Properties}{NewLine}{Exception}",
                    shared: true);
        }

        // https://github.com/serilog/serilog-aspnetcore#two-stage-initialization
        var loggerConfig = new LoggerConfiguration();
        ApplySharedLoggerConfig(loggerConfig);
        Log.Logger = loggerConfig.CreateBootstrapLogger();

        builder.Host.UseSerilog((context, services, configuration) =>
        {
            configuration
                .ReadFrom.Configuration(context.Configuration)
                .ReadFrom.Services(services);

            ApplySharedLoggerConfig(configuration);
        });
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Failed to configure Serilog file logging.  Error: {ex.Message}");
    }
}

/// <summary>Pedido de "Reconectar" do visualizador.</summary>
internal sealed record ViewerReconnectRequest(string DeviceId, bool ViewOnly);
