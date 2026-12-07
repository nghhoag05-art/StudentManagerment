using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using StudentManagement.Infrastructure.Persistence;
namespace StudentManagement.Infrastructure.Auth;
public sealed class AcademicAccessMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext ctx,ApplicationDbContext db)
    {
        var controller=ctx.Request.RouteValues["controller"]?.ToString();
        var action=ctx.Request.RouteValues["action"]?.ToString();
        var api=ctx.Request.Path.StartsWithSegments("/api");
        if((controller=="Auth" || controller=="Account") && (action=="Register" || action=="VerifyRegistration"))
        {
            ctx.Response.StatusCode=404;
            return;
        }
        if(ctx.User.Identity?.IsAuthenticated==true)
        {
            var uid=int.Parse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            if(controller!="Password" && !(controller=="Account" && action=="Logout") && await db.Users.AnyAsync(u=>u.Id==uid && u.MustChangePassword)){
                if(api){ctx.Response.StatusCode=403;await ctx.Response.WriteAsJsonAsync(new{message="Đổi mật khẩu tại /api/account/password."});}
                else ctx.Response.Redirect("/Password/Change");return;
            }
            if((!api && controller=="Home" && action=="Index" && (ctx.User.IsInRole("Admin") || ctx.User.IsInRole("Student") || ctx.User.IsInRole("Instructor"))) ||
                (!api && controller=="Courses" && ctx.User.IsInRole("Student"))){
                ctx.Response.Redirect("/Academic");return;
            }
        }
        await next(ctx);
    }
}
