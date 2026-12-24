using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Microsoft.AspNetCore.SignalR;
using TripleBackend.Authorization;
using TripleBackend.Data;
using TripleBackend.Hubs;
using TripleBackend.Options;
using TripleBackend.Services;

namespace TripleBackend
{
    public class Program
    {
        public static void Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            builder.Services.AddControllers();
            builder.Services.AddOpenApi();
            builder.Services.AddHttpContextAccessor();
            // The server notices a vanished client within 20 seconds instead of the default 30: a
            // phone that froze the game in the background is away from then (see Absence). Not
            // lower, because builds already installed ping every 15 seconds; new builds ping every
            // 5, so they are never near it.
            builder.Services.AddSignalR(options =>
            {
                options.ClientTimeoutInterval = TimeSpan.FromSeconds(20);
            });

            // Nginx terminates TLS and proxies to us over plain HTTP on the loopback, so the
            // original scheme and client IP only survive in the X-Forwarded-* headers.
            builder.Services.Configure<ForwardedHeadersOptions>(options =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                // Safe to accept from any source because Kestrel is bound to 127.0.0.1,
                // so nothing but the local reverse proxy can reach it.
                options.KnownIPNetworks.Clear();
                options.KnownProxies.Clear();
            });

            // Fail at startup rather than on the first request if configuration is missing.
            builder.Services.AddOptions<GoogleOptions>()
                .Bind(builder.Configuration.GetSection(GoogleOptions.SectionName))
                .ValidateDataAnnotations()
                .ValidateOnStart();

            // Optional: without an app id and secret the Facebook endpoint refuses every token and
            // says so in the log, and the rest of the server runs as before.
            builder.Services.Configure<FacebookOptions>(builder.Configuration.GetSection(FacebookOptions.SectionName));

            // How often ads are shown, sent to the game with /api/me. Every number has a default,
            // so a missing section changes nothing.
            builder.Services.Configure<AdsOptions>(builder.Configuration.GetSection(AdsOptions.SectionName));
            builder.Services.Configure<GooglePlayOptions>(builder.Configuration.GetSection(GooglePlayOptions.SectionName));

            // Who may list the players online by name. Empty, nobody can.
            builder.Services.Configure<AdminOptions>(builder.Configuration.GetSection(AdminOptions.SectionName));

            // The admin's phone hears when somebody comes to play. No address, nothing is sent.
            builder.Services.Configure<AdminAlertOptions>(builder.Configuration.GetSection(AdminAlertOptions.SectionName));
            builder.Services.AddHttpClient(AdminAlerts.HttpClientName, client =>
                client.Timeout = TimeSpan.FromSeconds(10));
            builder.Services.AddSingleton<IAdminAlerts, AdminAlerts>();
            builder.Services.AddHttpClient<IFacebookTokenVerifier, FacebookTokenVerifier>(client =>
                client.Timeout = TimeSpan.FromSeconds(10));

            builder.Services.AddOptions<JwtOptions>()
                .Bind(builder.Configuration.GetSection(JwtOptions.SectionName))
                .ValidateDataAnnotations()
                .ValidateOnStart();

            // Retry is on because a bare UseNpgsql has no cushion at all: one slow connection
            // attempt becomes the caller's error. That is not hypothetical -- on 8 September a
            // sign-in failed with Npgsql timing out inside ConnectAsync while Postgres itself
            // was idle and healthy, and the same call succeeded moments later in 4.9 s. Opening
            // a fresh connection on this box is occasionally that slow, so the fix belongs here
            // rather than in a longer client timeout: the client cannot tell a slow connect from
            // a dead server, and three quick retries cost nothing when the first one works.
            //
            // Safe to enable because nothing here opens an explicit transaction. An execution
            // strategy refuses to wrap user-initiated transactions, so if BeginTransaction is
            // ever added it must go through strategy.ExecuteAsync -- otherwise it throws at
            // runtime, not at build.
            builder.Services.AddDbContext<AppDbContext>(options =>
                options.UseNpgsql(
                    builder.Configuration.GetConnectionString("Postgres"),
                    npgsql => npgsql.EnableRetryOnFailure(
                        maxRetryCount: 3,
                        maxRetryDelay: TimeSpan.FromSeconds(2),
                        errorCodesToAdd: null)));

            builder.Services.AddScoped<IGoogleTokenVerifier, GoogleTokenVerifier>();
            builder.Services.AddScoped<ITokenService, TokenService>();
            builder.Services.AddScoped<IRefreshTokenService, RefreshTokenService>();
            builder.Services.AddScoped<IUserService, UserService>();
            builder.Services.AddScoped<IEntitlementService, EntitlementService>();
            builder.Services.AddScoped<IPurchaseService, PurchaseService>();
            builder.Services.AddSingleton<IGooglePlayClient, GooglePlayClient>();
            builder.Services.AddSingleton<IPubSubPushVerifier, PubSubPushVerifier>();
            builder.Services.AddScoped<IFriendshipService, FriendshipService>();
            builder.Services.AddScoped<IBlockService, BlockService>();
            builder.Services.AddScoped<IReportService, ReportService>();
            builder.Services.AddScoped<IErrorReportService, ErrorReportService>();
            builder.Services.AddScoped<IUsageService, UsageService>();
            builder.Services.AddScoped<IDirectMessageService, DirectMessageService>();

            // Singleton: the last few messages of each pair live here, in memory and nowhere
            // else, until a report writes them down or they are forgotten.
            builder.Services.AddSingleton<IChatMemory, ChatMemory>();

            // Singleton: holds the pairs on an end screen who asked to keep talking.
            builder.Services.AddSingleton<IAfterMatchChat, AfterMatchChat>();

            // Singleton: it is called from the match flow, which is one too, and opens its own
            // scope for the database rather than borrowing a request's.
            builder.Services.AddSingleton<ISeriesRatingService, SeriesRatingService>();

            // Addresses messages to a player rather than a socket, which invitations need.
            // Required because inbound claim mapping is off, so the default provider finds
            // nothing to identify the connection with.
            builder.Services.AddSingleton<IUserIdProvider, SubjectUserIdProvider>();

            // Both hold live connection state, so they must be process-wide singletons.
            builder.Services.AddSingleton<IOnlineTracker, OnlineTracker>();
            builder.Services.AddSingleton<IProfileWatchers, ProfileWatchers>();
            builder.Services.AddSingleton<IAddressCountry, AddressCountry>();
            builder.Services.AddSingleton<IMatchmakingService, MatchmakingService>();
            builder.Services.AddSingleton<IRematchService, RematchService>();
            builder.Services.AddSingleton<IInviteService, InviteService>();
            builder.Services.AddSingleton<IMatchFlowService, MatchFlowService>();
            builder.Services.AddHostedService<MoveTimeoutService>();

            // Scoped because it reads friendships and blocks, which sit on the request's database
            // context. The hub gets one per call; the queue sweep opens a scope when it has a
            // match to start.
            builder.Services.AddScoped<IMatchStarter, MatchStarter>();

            // Pairs a blocked pair once nobody else has come for them -- see QueueSweepService.
            builder.Services.AddHostedService<QueueSweepService>();

            // Keeps error reports to the 90 days the privacy policy promises, and play time to a year.
            builder.Services.AddHostedService<ErrorReportSweepService>();

            var jwt = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>()
                      ?? throw new InvalidOperationException("Jwt section is missing.");

            builder.Services
                .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddJwtBearer(options =>
                {
                    // Keep "sub" as "sub" instead of letting the handler rewrite it to
                    // the long ClaimTypes.NameIdentifier URI.
                    options.MapInboundClaims = false;
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuer = true,
                        ValidIssuer = jwt.Issuer,
                        ValidateAudience = true,
                        ValidAudience = jwt.Audience,
                        ValidateIssuerSigningKey = true,
                        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
                        ValidateLifetime = true,
                        ClockSkew = TimeSpan.FromSeconds(30),
                        NameClaimType = JwtRegisteredClaimNames.Sub
                    };

                    options.Events = new JwtBearerEvents
                    {
                        OnMessageReceived = context =>
                        {
                            // A WebSocket handshake cannot carry an Authorization header,
                            // so SignalR passes the token in the query string instead.
                            // Restricted to the hub path so ordinary endpoints keep
                            // requiring a real header.
                            var token = context.Request.Query["access_token"];
                            var path = context.HttpContext.Request.Path;

                            if (!string.IsNullOrEmpty(token) && path.StartsWithSegments("/hubs/game"))
                                context.Token = token;

                            return Task.CompletedTask;
                        }
                    };
                });

            // No policies left: being signed in is the whole requirement everywhere. The
            // ActiveEntitlement policy was removed with the trial on 16 August — it guarded
            // multiplayer, and multiplayer is no longer something an account can lose.
            builder.Services.AddAuthorization();

            var app = builder.Build();

            // "dotnet TripleBackend.dll migrate" brings the schema up to date and exits. Kubernetes
            // runs it from the same image before the server starts.
            if (args is ["migrate"])
            {
                using var scope = app.Services.CreateScope();
                scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.Migrate();
                return;
            }

            app.UseForwardedHeaders();

            // Staging is the server-side test deployment and wants the schema browsable;
            // production does not advertise it.
            if (app.Environment.IsDevelopment() || app.Environment.IsStaging())
            {
                app.MapOpenApi();
            }

            // Behind nginx the redirect belongs in nginx: Kestrel only ever sees HTTP here
            // and has no HTTPS port to redirect to.
            if (app.Environment.IsDevelopment())
            {
                app.UseHttpsRedirection();
            }

            app.UseAuthentication();
            app.UseAuthorization();

            app.MapControllers();
            app.MapHub<GameHub>("/hubs/game");

            // Alive: the process answers. Ready: it can also reach the database. They are apart
            // because the first one restarts the server, and a restart drops every match.
            app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
            app.MapGet("/health/ready", async (AppDbContext db, CancellationToken aborted) =>
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(aborted);
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                try
                {
                    if (await db.Database.CanConnectAsync(timeout.Token))
                    {
                        return Results.Ok(new { status = "ready" });
                    }
                }
                catch (OperationCanceledException)
                {
                }

                return Results.Json(new { status = "no database" }, statusCode: 503);
            });

            app.Run();
        }
    }
}
