using Microsoft.FeatureManagement.FeatureFilters;
using WeatherResilienceDemo.Domain;

namespace WeatherResilienceDemo.Features;

public sealed class DemoTargetingContextAccessor(IHttpContextAccessor httpContextAccessor,
    IHostEnvironment environment) : ITargetingContextAccessor
{
    public ValueTask<TargetingContext> GetContextAsync()
    {
        var userId = environment.IsDevelopment()
            ? httpContextAccessor.HttpContext?.Request.Query["user"].FirstOrDefault() ?? "ana" : "visitor";
        var user = DemoCatalog.Users.FirstOrDefault(x => x.Id == userId) ?? DemoCatalog.Users[1];
        return ValueTask.FromResult(new TargetingContext { UserId = user.Id, Groups = user.Groups });
    }
}
