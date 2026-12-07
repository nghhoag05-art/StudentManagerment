using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.IdentityModel.Tokens;
using StudentManagement.Application.Repositories;
using StudentManagement.Domain.Constants;
using StudentManagement.Infrastructure;
using StudentManagement.Infrastructure.Auth;
using StudentManagement.Infrastructure.Persistence;

static string ResolveContentRootPath()
{
    static bool HasContent(string path) =>
        File.Exists(Path.Combine(path, "appsettings.json")) &&
        Directory.Exists(Path.Combine(path, "wwwroot"));

    var applicationDirectory = AppContext.BaseDirectory;
    var projectDirectory = Path.GetFullPath(Path.Combine(applicationDirectory, "..", "..", ".."));
    // A normal bin/{configuration}/{framework} build shares the source app's SQLite database.
    if (File.Exists(Path.Combine(projectDirectory, "StudentManagerment.csproj")) && HasContent(projectDirectory))
    {
        return projectDirectory;
    }

    var workingDirectory = Directory.GetCurrentDirectory();
    var candidates = new[]
    {
        applicationDirectory,
        workingDirectory,
        Path.Combine(workingDirectory, "StudentManagerment")
    };

    foreach (var candidate in candidates)
    {
        if (HasContent(candidate))
        {
            return candidate;
        }
    }

    throw new InvalidOperationException("Could not find the content root containing appsettings.json and wwwroot.");
}

var contentRoot = ResolveContentRootPath();
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = contentRoot,
    WebRootPath = Path.Combine(contentRoot, "wwwroot")
});

const string jwtKeyPath = JwtOptions.SectionName + ":Key";
var jwtKey = builder.Configuration[jwtKeyPath];
if (string.IsNullOrWhiteSpace(jwtKey))
{
    jwtKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    builder.Configuration[jwtKeyPath] = jwtKey;
}

if (Encoding.UTF8.GetByteCount(jwtKey) < 32)
{
    throw new InvalidOperationException("Jwt:Key must contain at least 32 bytes.");
}

builder.Services.AddScoped<StudentManagement.Application.Services.ProfileProvisioner>();
builder.Services.AddControllersWithViews();
builder.Services.AddStudentManagement(builder.Configuration, builder.Environment.ContentRootPath);

var dataProtectionKeysPath = builder.Configuration["DataProtection:KeysPath"];
if (!string.IsNullOrWhiteSpace(dataProtectionKeysPath))
{
    builder.Services.AddDataProtection()
        .PersistKeysToFileSystem(new DirectoryInfo(Path.GetFullPath(dataProtectionKeysPath, contentRoot)));
}

var jwtSection = builder.Configuration.GetSection(JwtOptions.SectionName);
var jwtIssuer = string.IsNullOrWhiteSpace(jwtSection["Issuer"]) ? "StudentManagement" : jwtSection["Issuer"]!;
var jwtAudience = string.IsNullOrWhiteSpace(jwtSection["Audience"]) ? "StudentManagementClients" : jwtSection["Audience"]!;

builder.Services.AddAuthentication(options =>
{
    options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultForbidScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuer = jwtIssuer,
        ValidateAudience = true,
        ValidAudience = jwtAudience,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        ValidateLifetime = true,
        ClockSkew = TimeSpan.Zero,
        NameClaimType = ClaimTypes.Name,
        RoleClaimType = ClaimTypes.Role
    };
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            // API calls opt in to authentication by sending Authorization; browser forms use the cookie.
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                return Task.CompletedTask;
            }

            if (context.Request.Cookies.TryGetValue(AuthConstants.JwtCookieName, out var cookieToken) &&
                !string.IsNullOrWhiteSpace(cookieToken))
            {
                context.Token = cookieToken;
            }
            else
            {
                context.NoResult();
            }

            return Task.CompletedTask;
        },
        OnTokenValidated = async context =>
        {
            var userIdRaw = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdRaw, out var userId))
            {
                context.Fail("Invalid user identifier claim.");
                return;
            }

            var userRepository = context.HttpContext.RequestServices.GetRequiredService<IUserRepository>();
            var user = await userRepository.GetByIdAsync(userId, context.HttpContext.RequestAborted);
            var roleClaim = context.Principal?.FindFirstValue(ClaimTypes.Role);
            var tokenVersion = context.Principal?.FindFirstValue(AuthConstants.TokenVersionClaim);
            if (user is null || !user.IsActive ||
                !string.Equals(user.Role, roleClaim, StringComparison.Ordinal) ||
                !string.Equals(user.TokenVersion, tokenVersion, StringComparison.Ordinal))
            {
                context.Fail("The user account no longer accepts this token.");
            }
        },
        OnChallenge = async context =>
        {
            context.HandleResponse();
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.Headers.WWWAuthenticate = "Bearer";
                await context.Response.WriteAsJsonAsync(new
                {
                    message = "Bạn chưa đăng nhập hoặc Token JWT không hợp lệ."
                });
                return;
            }

            if (context.Request.Cookies.ContainsKey(AuthConstants.JwtCookieName))
            {
                context.Response.Cookies.Delete(AuthConstants.JwtCookieName, new CookieOptions
                {
                    HttpOnly = true,
                    SameSite = SameSiteMode.Lax,
                    Secure = context.Request.IsHttps,
                    Path = "/"
                });
            }

            string? returnUrl = null;
            if (HttpMethods.IsGet(context.Request.Method))
            {
                returnUrl = context.Request.PathBase.Add(context.Request.Path).ToUriComponent() +
                    context.Request.QueryString.ToUriComponent();
            }
            else if (Uri.TryCreate(context.Request.Headers.Referer.ToString(), UriKind.Absolute, out var referer) &&
                     string.Equals(referer.Host, context.Request.Host.Host, StringComparison.OrdinalIgnoreCase) &&
                     referer.Port == (context.Request.Host.Port ?? (string.Equals(referer.Scheme, "https", StringComparison.OrdinalIgnoreCase) ? 443 : 80)))
            {
                returnUrl = referer.PathAndQuery;
            }

            var loginUrl = context.Request.PathBase.Add("/Account/Login").ToUriComponent();
            var queryParts = new List<string>();
            if (!string.IsNullOrEmpty(returnUrl) && returnUrl != "/")
            {
                queryParts.Add($"returnUrl={Uri.EscapeDataString(returnUrl)}");
            }
            if (!HttpMethods.IsGet(context.Request.Method))
            {
                queryParts.Add("expired=1");
            }
            if (queryParts.Count > 0)
            {
                loginUrl += "?" + string.Join("&", queryParts);
            }

            context.Response.Redirect(loginUrl);
        },
        OnForbidden = async context =>
        {
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new
                {
                    message = "Bạn không có quyền thực hiện chức năng này."
                });
                return;
            }

            context.Response.Redirect(context.Request.PathBase.Add("/Account/Denied").ToUriComponent());
        }
    };
});

builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();

    foreach (var policy in AppPolicies.All)
    {
        options.AddPolicy(policy, policyBuilder =>
            policyBuilder.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(policy)));
    }
});

builder.Services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<StudentManagement.Infrastructure.Auth.AcademicAccessMiddleware>();
app.MapControllers();
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

await app.InitializeDatabaseAsync();
await app.RunAsync();



