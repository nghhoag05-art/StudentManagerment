using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using StudentManagement.Application.Models;
using StudentManagement.Application.Services;
using StudentManagement.Controllers;
using Xunit;

namespace StudentManagement.IntegrationTests;

public sealed class AcademicClassTests
{
    [Fact]
    public async Task Academic_API_creates_classes_without_a_cohort_and_preserves_old_metadata()
    {
        using var database = new TestDatabase();
        await database.LoadLegacyFixtureAsync();
        await database.UpgradeAsync();
        await using var app = database.CreateApp();
        await using var scope = app.Services.CreateAsyncScope();

        var service = ActivatorUtilities.CreateInstance<AcademicPortalService>(scope.ServiceProvider);
        var controller = new AcademicApiController(service)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                    [
                        new Claim(ClaimTypes.NameIdentifier, "1"),
                        new Claim(ClaimTypes.Role, "Admin"),
                    ], authenticationType: "IntegrationTest")),
                },
            },
        };

        var result = await controller.Save(new AcademicCommand
        {
            Action = "section",
            Name = "LEG101-TEST",
            CourseId = 501,
            TermId = 601,
            InstructorId = 421,
            Number = 25,
        });
        Assert.IsType<NoContentResult>(result);
        Assert.Single(await database.RowsAsync("""
            SELECT c.Id FROM ClassSection c
            JOIN TeachingAssignment a ON a.ClassSectionId = c.Id AND a.EndedAt IS NULL AND a.Role = 'Primary'
            WHERE c.Code = 'LEG101-TEST' AND c.CourseId = 501 AND c.TermId = 601
                AND c.Capacity = 25 AND c.CohortId IS NULL AND a.InstructorId = 421
            """));

        foreach (var obsoleteCommand in new[] { "program", "intake", "cohort" })
        {
            Assert.IsType<BadRequestObjectResult>(await controller.Save(new AcademicCommand
            {
                Action = obsoleteCommand,
                Name = "Unsupported command should not insert metadata",
            }));
        }

        Assert.Equal("Legacy program", await database.ScalarAsync<string>("SELECT Name FROM StudyProgram WHERE Id = 101"));
        Assert.Equal("Legacy cohort", await database.ScalarAsync<string>("SELECT Name FROM Cohort WHERE Id = 201"));
        Assert.Equal(201L, await database.ScalarAsync<long>("SELECT CohortId FROM ClassSection WHERE Id = 701"));
        Assert.Empty(await database.RowsAsync("PRAGMA foreign_key_check"));

        var academicResponse = Assert.IsType<OkObjectResult>(await controller.Get(
            week: null, term: 601, section: null, instructor: null, student: null, status: null, course: null));
        var json = JsonSerializer.SerializeToElement(academicResponse.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.False(json.TryGetProperty("programs", out _));
        Assert.False(json.TryGetProperty("intakes", out _));
        Assert.False(json.TryGetProperty("cohorts", out _));
        var sections = json.GetProperty("sections").EnumerateArray().ToArray();
        Assert.Contains(sections, section => section.GetProperty("sectionCode").GetString() == "LEG101-TEST");
        Assert.All(sections, section => Assert.False(section.TryGetProperty("cohortId", out _)));
    }
}
