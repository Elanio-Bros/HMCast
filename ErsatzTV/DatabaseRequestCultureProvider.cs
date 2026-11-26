using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using Microsoft.AspNetCore.Localization;

namespace ErsatzTV;

public class DatabaseRequestCultureProvider(AcceptLanguageHeaderRequestCultureProvider defaultProvider)
    : RequestCultureProvider
{
    public override async Task<ProviderCultureResult> DetermineProviderCultureResult(HttpContext httpContext)
    {
        var defaultResult = await defaultProvider.DetermineProviderCultureResult(httpContext);
        var systemStartup = httpContext.RequestServices.GetService<SystemStartup>();

        string configuredLanguage = "en";
        if (systemStartup is { IsDatabaseReady: true })
        {
            var configElementRepository = httpContext.RequestServices.GetService<IConfigElementRepository>();
            if (configElementRepository != null)
            {
                configuredLanguage = await configElementRepository.GetValue<string>(
                        ConfigElementKey.PagesLanguage,
                        httpContext.RequestAborted)
                    .IfNoneAsync("en");
            }
        }

        if (defaultResult != null)
        {
            return new ProviderCultureResult(defaultResult.Cultures, [configuredLanguage]);
        }

        return new ProviderCultureResult(configuredLanguage);
    }
}
