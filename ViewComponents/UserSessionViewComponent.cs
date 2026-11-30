using Microsoft.AspNetCore.Mvc;

namespace LedgerPro.ViewComponents;

/// <summary>Shows the signed-in user and the previous request timestamp stored in session.</summary>
public sealed class UserSessionViewComponent(IHttpContextAccessor httpContextAccessor) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var context = httpContextAccessor.HttpContext;
        if (context is null) return Content(string.Empty);

        var previousVisit = context.Session.GetString("LedgerPro.LastVisitUtc");
        context.Session.SetString("LedgerPro.LastVisitUtc", DateTimeOffset.UtcNow.ToString("O"));

        var model = new UserSessionViewModel(
            User.Identity?.Name ?? "User",
            previousVisit);

        return View(model);
    }

    public sealed record UserSessionViewModel(string UserName, string? PreviousVisitUtc);
}
