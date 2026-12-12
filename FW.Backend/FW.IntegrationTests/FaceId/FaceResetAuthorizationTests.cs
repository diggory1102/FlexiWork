using System.Net;
using System.Security.Claims;
using System.Text.Json;
using FW.API.Controllers;
using FW.API.Middlewares;
using FW.API.Services;
using FW.Application.Common.Interfaces;
using FW.Application.Common.Security;
using FW.Application.Common.Settings;
using FW.Application.Features.FaceId;
using FW.Domain.Entities;
using FW.Domain.Enums;
using FW.Infrastructure.Repositories;
using FW.Infrastructure.Services.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace FW.IntegrationTests.FaceId;

[Collection(DatabaseCollection.Name)]
public class FaceResetAuthorizationTests(DatabaseFixture db)
{
    [SkippableFact]
    public async Task Hr_delete_face_endpoint_returns_403_and_preserves_admin_profile_and_image()
    {
        Skip.IfNot(db.IsAvailable, db.SkipReason);
        await using var session = db.CreateSession();
        var users = new UserRepository(session);
        var profiles = new FaceProfileRepository(session);
        var code = $"F{Guid.NewGuid():N}"[..12];
        var admin = new User
        {
            EmployeeCode = code, Email = $"{code}@test.flexiwork.vn", PasswordHash = "x",
            FullName = "Admin kiểm thử Face ID", BranchId = 1
        };
        await users.AddAsync(admin);
        var adminRole = await new RoleRepository(session).GetByNameAsync(RoleNames.Admin);
        await users.SetRolesAsync(admin.Id, new[] { adminRole!.Id });

        var uploadsRoot = Path.Combine(Path.GetTempPath(), "flexiwork-face-reset", Guid.NewGuid().ToString("N"));
        var storage = new LocalFileStorageService(uploadsRoot, "http://localhost");
        try
        {
            var imageBytes = new byte[] { 1, 2, 3 };
            var image = await storage.UploadImageAsync(new MemoryStream(imageBytes), "face.jpg", "faces");
            var original = new FaceProfile
            {
                UserId = admin.Id, FaceEncoding = Enumerable.Repeat(0.1f, FaceProfile.EmbeddingSize).ToArray(),
                SampleImageUrl = image.Url, SampleImagePublicId = image.PublicId
            };
            await profiles.UpsertAsync(original);

            // Isolated HTTP pipeline: no production Program, configuration, jobs or external storage.
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
            builder.Configuration.Sources.Clear();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Attrition:JobEnabled"] = "false" });
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
            builder.Services.AddHttpContextAccessor();
            builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
            builder.Services.AddAuthorization();
            builder.Services.AddControllers().AddApplicationPart(typeof(UsersController).Assembly).AddControllersAsServices();
            builder.Services.AddScoped<IFaceProfileService>(sp => new FaceProfileService(
                profiles, users, null!, storage, sp.GetRequiredService<ICurrentUserService>(),
                Options.Create(new FaceRecognitionSettings()), NullLogger<FaceProfileService>.Instance));
            // ResetFace uses only IFaceProfileService; recognition and IUserService are never invoked.
            builder.Services.AddScoped(sp => new UsersController(null!, sp.GetRequiredService<IFaceProfileService>()));

            await using var app = builder.Build();
            app.UseMiddleware<GlobalExceptionMiddleware>();
            app.UseRouting();
            app.Use(async (context, next) =>
            {
                context.User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim(AppClaimTypes.UserId, "4"), new Claim(AppClaimTypes.Role, RoleNames.Hr)
                }, "TestHr", AppClaimTypes.Name, AppClaimTypes.Role));
                await next();
            });
            app.UseAuthorization();
            app.MapControllers();
            await app.StartAsync();
            try
            {
                using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
                using var response = await client.DeleteAsync($"/api/users/{admin.Id}/face");

                Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
                using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                Assert.Equal("Bạn không có quyền quản lý tài khoản này.", body.RootElement.GetProperty("message").GetString());
                var remaining = await profiles.GetByUserIdAsync(admin.Id);
                Assert.NotNull(remaining);
                Assert.Equal(original.FaceEncoding, remaining.FaceEncoding);
                Assert.Equal(image.Url, remaining.SampleImageUrl);
                Assert.Equal(image.PublicId, remaining.SampleImagePublicId);
                Assert.Equal(imageBytes, await File.ReadAllBytesAsync(Path.Combine(uploadsRoot, image.PublicId)));
            }
            finally
            {
                await app.StopAsync();
            }
        }
        finally
        {
            if (Directory.Exists(uploadsRoot)) Directory.Delete(uploadsRoot, recursive: true);
        }
    }
}
