using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Rendering;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Streaming;
using MediatR;

namespace ErsatzTV.Application.ScreenLayouts.Commands;

public class ScreenLayoutElementDto
{
    public int Id { get; set; }
    public string Name { get; set; }
    public ScreenLayoutElementType ElementType { get; set; }
    public int ZIndex { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public double Opacity { get; set; } = 1.0;
    public string ContentPath { get; set; }
    public string TextContent { get; set; }
    public string HtmlContent { get; set; }
    public string CssContent { get; set; }
    public int FadeInMs { get; set; }
    public int FadeOutMs { get; set; }
    public int? AnimationDurationSeconds { get; set; }
    public int AnimationFps { get; set; } = 30;
}

public class ScreenLayoutRuleDto
{
    public int Id { get; set; }
    public int ElementId { get; set; }
    public ScreenLayoutRuleTrigger Trigger { get; set; }
    public ScreenLayoutRuleAction Action { get; set; }
    public int OffsetSeconds { get; set; }
    public int DurationSeconds { get; set; }
}

public record SaveScreenLayout(
    int Id,
    string Name,
    string AspectRatio = "16:9",
    List<ScreenLayoutElementDto> Elements = null,
    List<ScreenLayoutRuleDto> Rules = null) : IRequest<Either<BaseError, int>>;

public class SaveScreenLayoutHandler(
    IScreenLayoutRepository screenLayoutRepository,
    ICustomPageRenderer customPageRenderer = null,
    IScreenLayoutPngRenderer screenLayoutPngRenderer = null)
    : IRequestHandler<SaveScreenLayout, Either<BaseError, int>>
{
    public async Task<Either<BaseError, int>> Handle(
        SaveScreenLayout request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return BaseError.New("O nome do Screen Layout é obrigatório.");
        }

        var elementLookup = new Dictionary<int, ScreenLayoutElement>();
        var newElements = new List<ScreenLayoutElement>();

        foreach (var elDto in request.Elements ?? new List<ScreenLayoutElementDto>())
        {
            var element = new ScreenLayoutElement
            {
                Name = elDto.Name,
                ElementType = elDto.ElementType,
                ZIndex = elDto.ZIndex,
                X = elDto.X,
                Y = elDto.Y,
                Width = elDto.Width,
                Height = elDto.Height,
                Opacity = elDto.Opacity,
                ContentPath = elDto.ContentPath,
                TextContent = elDto.TextContent,
                HtmlContent = elDto.HtmlContent,
                CssContent = elDto.CssContent,
                FadeInMs = elDto.FadeInMs,
                FadeOutMs = elDto.FadeOutMs,
                AnimationDurationSeconds = elDto.AnimationDurationSeconds,
                AnimationFps = elDto.AnimationFps > 0 ? elDto.AnimationFps : 30
            };

            newElements.Add(element);

            if (elDto.Id > 0)
            {
                elementLookup[elDto.Id] = element;
            }
        }

        var rulesToSave = new List<(ScreenLayoutRule Rule, int SourceElementId)>();
        foreach (var ruleDto in request.Rules ?? new List<ScreenLayoutRuleDto>())
        {
            ScreenLayoutElement targetElement = null;
            if (ruleDto.ElementId > 0 && elementLookup.TryGetValue(ruleDto.ElementId, out ScreenLayoutElement mappedEl))
            {
                targetElement = mappedEl;
            }
            else if (newElements.Count > 0)
            {
                targetElement = newElements.FirstOrDefault();
            }

            var rule = new ScreenLayoutRule
            {
                Trigger = ruleDto.Trigger,
                Action = ruleDto.Action,
                OffsetSeconds = ruleDto.OffsetSeconds,
                DurationSeconds = ruleDto.DurationSeconds
            };

            if (targetElement != null)
            {
                rule.Element = targetElement;
            }
            else if (ruleDto.ElementId > 0)
            {
                rule.ElementId = ruleDto.ElementId;
            }

            rulesToSave.Add((rule, ruleDto.ElementId));
        }

        Option<ScreenLayout> maybeLayout = await screenLayoutRepository.Save(
            request.Id,
            request.Name.Trim(),
            request.AspectRatio ?? "16:9",
            newElements,
            rulesToSave,
            cancellationToken);

        if (maybeLayout.IsNone)
        {
            return BaseError.New($"Screen Layout com ID {request.Id} não encontrado.");
        }

        ScreenLayout layout = maybeLayout.First();

        if (customPageRenderer != null && layout.Elements != null)
        {
            int layoutW = request.AspectRatio == "4:3" ? 1440 : 1920;
            int layoutH = 1080;

            foreach (var el in layout.Elements)
            {
                if (el.ElementType == ScreenLayoutElementType.CustomPage &&
                    (!string.IsNullOrWhiteSpace(el.HtmlContent) || !string.IsNullOrWhiteSpace(el.CssContent)))
                {
                    int elW = el.Width > 1.0 ? (int)el.Width : (int)Math.Round((el.Width > 0 ? el.Width : 1.0) * layoutW);
                    int elH = el.Height > 1.0 ? (int)el.Height : (int)Math.Round((el.Height > 0 ? el.Height : 1.0) * layoutH);
                    int fps = el.AnimationFps > 0 ? el.AnimationFps : 30;

                    var renderRequest = new CustomPageRenderRequest(
                        el.HtmlContent,
                        el.CssContent,
                        el.AnimationDurationSeconds,
                        fps,
                        elW,
                        elH);

                    customPageRenderer.EnqueueRender(renderRequest);
                }
            }
        }

        if (screenLayoutPngRenderer != null && layout.Elements != null)
        {
            int layoutW = request.AspectRatio == "4:3" ? 1440 : 1920;
            int layoutH = 1080;
            var updatedPaths = new Dictionary<int, string>();

            foreach (var el in layout.Elements)
            {
                if (el.ElementType == ScreenLayoutElementType.Text && !string.IsNullOrWhiteSpace(el.TextContent))
                {
                    try
                    {
                        int elW = el.Width > 1.0 ? (int)Math.Round(el.Width) : (int)Math.Round((el.Width > 0 ? el.Width : 0.2) * layoutW);
                        int elH = el.Height > 1.0 ? (int)Math.Round(el.Height) : (int)Math.Round((el.Height > 0 ? el.Height : 0.05) * layoutH);

                        string renderedPath = await screenLayoutPngRenderer.RenderTextElement(el, elW, elH);
                        if (!string.IsNullOrWhiteSpace(renderedPath) && el.ContentPath != renderedPath)
                        {
                            el.ContentPath = renderedPath;
                            updatedPaths[el.Id] = renderedPath;
                        }
                    }
                    catch (Exception)
                    {
                        // Defensivo: falha na renderização de texto não impede o salvamento do layout no banco
                    }
                }
            }

            if (updatedPaths.Count > 0)
            {
                await screenLayoutRepository.UpdateElementContentPaths(updatedPaths, cancellationToken);
            }
        }

        return layout.Id;
    }
}
