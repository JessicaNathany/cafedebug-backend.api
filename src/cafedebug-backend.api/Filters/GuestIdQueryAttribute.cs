using Microsoft.AspNetCore.Mvc.Filters;

namespace cafedebug_backend.api.Filters;

[AttributeUsage(AttributeTargets.Method)]
public sealed class GuestIdQueryAttribute : Attribute, IResourceFilter
{
    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        // Nullable integer binding treats blank input as absent and silently picks the first repeated value.
        if (context.HttpContext.Request.Query.TryGetValue("guestId", out var values) &&
            (values.Count != 1 || string.IsNullOrWhiteSpace(values[0])))
            context.ModelState.AddModelError("guestId", "Supply a single positive guest ID.");
    }

    public void OnResourceExecuted(ResourceExecutedContext context) { }
}
