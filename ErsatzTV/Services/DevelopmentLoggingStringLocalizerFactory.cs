using System;
using System.Collections.Generic;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Services;

public class DevelopmentLoggingStringLocalizerFactory : IStringLocalizerFactory
{
    private readonly IStringLocalizerFactory _innerFactory;
    private readonly ILoggerFactory _loggerFactory;

    public DevelopmentLoggingStringLocalizerFactory(
        IStringLocalizerFactory innerFactory,
        ILoggerFactory loggerFactory)
    {
        _innerFactory = innerFactory ?? throw new ArgumentNullException(nameof(innerFactory));
        _loggerFactory = loggerFactory ?? throw new ArgumentNullException(nameof(loggerFactory));
    }

    public IStringLocalizer Create(Type resourceSource)
    {
        IStringLocalizer inner = _innerFactory.Create(resourceSource);
        ILogger logger = _loggerFactory.CreateLogger($"Localization.{resourceSource.Name}");
        return new DevelopmentLoggingStringLocalizer(inner, logger, resourceSource.FullName ?? resourceSource.Name);
    }

    public IStringLocalizer Create(string baseName, string location)
    {
        IStringLocalizer inner = _innerFactory.Create(baseName, location);
        ILogger logger = _loggerFactory.CreateLogger($"Localization.{baseName}");
        return new DevelopmentLoggingStringLocalizer(inner, logger, $"{location}.{baseName}");
    }
}

public class DevelopmentLoggingStringLocalizer : IStringLocalizer
{
    private readonly IStringLocalizer _inner;
    private readonly ILogger _logger;
    private readonly string _resourceName;

    public DevelopmentLoggingStringLocalizer(IStringLocalizer inner, ILogger logger, string resourceName)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _resourceName = resourceName ?? string.Empty;
    }

    public LocalizedString this[string name]
    {
        get
        {
            LocalizedString localizedString = _inner[name];
            if (localizedString.ResourceNotFound)
            {
                _logger.LogWarning(
                    "Localization key '{Key}' not found for resource '{Resource}'",
                    name,
                    _resourceName);
            }

            return localizedString;
        }
    }

    public LocalizedString this[string name, params object[] arguments]
    {
        get
        {
            LocalizedString localizedString = _inner[name, arguments];
            if (localizedString.ResourceNotFound)
            {
                _logger.LogWarning(
                    "Localization key '{Key}' not found for resource '{Resource}'",
                    name,
                    _resourceName);
            }

            return localizedString;
        }
    }

    public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) =>
        _inner.GetAllStrings(includeParentCultures);
}
