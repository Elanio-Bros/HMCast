using System.Collections.Generic;
using System.Linq;
using ErsatzTV.Application.ScreenLayouts.Commands;
using ErsatzTV.Application.ScreenLayouts.Queries;
using ErsatzTV.Core.Domain;

namespace ErsatzTV.Application.ScreenLayouts;

public static class Mapper
{
    public static ScreenLayoutDetailViewModel ProjectToViewModel(ScreenLayout layout) =>
        new()
        {
            Id = layout.Id,
            Name = layout.Name,
            AspectRatio = layout.AspectRatio ?? "16:9",
            Elements = (layout.Elements ?? new List<ScreenLayoutElement>()).Select(e => new ScreenLayoutElementDto
            {
                Id = e.Id,
                Name = e.Name,
                ElementType = e.ElementType,
                ZIndex = e.ZIndex,
                X = e.X,
                Y = e.Y,
                Width = e.Width,
                Height = e.Height,
                Opacity = e.Opacity,
                ContentPath = e.ContentPath,
                TextContent = e.TextContent,
                FadeInMs = e.FadeInMs,
                FadeOutMs = e.FadeOutMs,
                HtmlContent = e.HtmlContent,
                CssContent = e.CssContent,
                AnimationDurationSeconds = e.AnimationDurationSeconds,
                AnimationFps = e.AnimationFps
            }).ToList(),
            Rules = (layout.Rules ?? new List<ScreenLayoutRule>()).Select(r => new ScreenLayoutRuleDto
            {
                Id = r.Id,
                ElementId = r.ElementId,
                Trigger = r.Trigger,
                Action = r.Action,
                OffsetSeconds = r.OffsetSeconds,
                DurationSeconds = r.DurationSeconds
            }).ToList()
        };
}
