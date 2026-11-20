using System;
using System.Collections.Generic;
using System.Linq;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Filler;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Core.FFmpeg.Engine.Filter;
using LanguageExt;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Core.Streaming;

public class ScreenLayoutEngine : IScreenLayoutEngine
{
    private readonly ICustomPageRenderer _customPageRenderer;
    private readonly ILogger<ScreenLayoutEngine> _logger;

    public ScreenLayoutEngine(
        ICustomPageRenderer customPageRenderer,
        ILogger<ScreenLayoutEngine> logger)
    {
        _customPageRenderer = customPageRenderer;
        _logger = logger;
    }

    public ScreenLayoutEngine(ILogger<ScreenLayoutEngine> logger)
        : this(null, logger)
    {
    }

    public Option<ScreenLayout> ResolveActiveLayout(ProgramScheduleItem scheduleItem, Playout playout, Channel channel)
    {
        // Prioridade de resolução de layout: faixa (scheduleItem) > playout > canal
        if (scheduleItem?.ScreenLayout != null)
        {
            return Option<ScreenLayout>.Some(scheduleItem.ScreenLayout);
        }

        if (playout?.ScreenLayout != null)
        {
            return Option<ScreenLayout>.Some(playout.ScreenLayout);
        }

        if (channel?.ScreenLayout != null)
        {
            return Option<ScreenLayout>.Some(channel.ScreenLayout);
        }

        return Option<ScreenLayout>.None;
    }

    public Option<ScreenLayout> ResolveActiveLayout(Playout playout, Channel channel) =>
        ResolveActiveLayout(null, playout, channel);

    public ScreenLayoutFilterResult GenerateFilterSteps(
        ScreenLayout layout,
        PlayoutItem playoutItem,
        DateTimeOffset now,
        int videoWidth,
        int videoHeight)
    {
        var filterSteps = new List<string>();
        var inputs = new List<string>();
        var inputOptions = new List<string>();

        if (layout == null || layout.Elements == null || layout.Elements.Count == 0)
        {
            return new ScreenLayoutFilterResult(filterSteps, inputs, inputOptions);
        }

        TimeSpan itemOffset = now > playoutItem.Start ? now - playoutItem.Start : TimeSpan.Zero;
        TimeSpan itemDuration = playoutItem.Finish > playoutItem.Start ? playoutItem.Finish - playoutItem.Start : TimeSpan.Zero;
        bool isCommercial = playoutItem.FillerKind != FillerKind.None;

        List<ScreenLayoutElement> elements = layout.Elements.OrderBy(e => e.ZIndex).ToList();

        foreach (ScreenLayoutElement element in elements)
        {
            // Avaliar regras aplicáveis ao elemento
            List<ScreenLayoutRule> rules = layout.Rules?.Where(r => r.ElementId == element.Id).ToList() ?? new List<ScreenLayoutRule>();
            bool isHidden = false;
            double? timeWindowStart = null;
            double? timeWindowEnd = null;

            foreach (ScreenLayoutRule rule in rules)
            {
                switch (rule.Trigger)
                {
                    case ScreenLayoutRuleTrigger.Always:
                        if (rule.Action == ScreenLayoutRuleAction.Hide)
                        {
                            isHidden = true;
                        }
                        break;

                    case ScreenLayoutRuleTrigger.CommercialBreak:
                        if (isCommercial && rule.Action == ScreenLayoutRuleAction.Hide)
                        {
                            isHidden = true;
                        }
                        break;

                    case ScreenLayoutRuleTrigger.ProgramStart:
                        if (rule.Action == ScreenLayoutRuleAction.Hide)
                        {
                            if (itemOffset.TotalSeconds >= rule.OffsetSeconds &&
                                itemOffset.TotalSeconds <= rule.OffsetSeconds + rule.DurationSeconds)
                            {
                                isHidden = true;
                            }
                        }
                        else if (rule.Action == ScreenLayoutRuleAction.Show)
                        {
                            timeWindowStart = rule.OffsetSeconds;
                            timeWindowEnd = rule.OffsetSeconds + rule.DurationSeconds;
                        }
                        break;

                    case ScreenLayoutRuleTrigger.ProgramEnd:
                        double endThreshold = Math.Max(0, itemDuration.TotalSeconds - rule.DurationSeconds - rule.OffsetSeconds);
                        if (rule.Action == ScreenLayoutRuleAction.Hide)
                        {
                            if (itemOffset.TotalSeconds >= endThreshold)
                            {
                                isHidden = true;
                            }
                        }
                        else if (rule.Action == ScreenLayoutRuleAction.Show)
                        {
                            timeWindowStart = endThreshold;
                            timeWindowEnd = itemDuration.TotalSeconds;
                        }
                        break;
                }
            }

            if (isHidden)
            {
                continue;
            }

            // Normalizar coordenadas para a resolução de saída (0.0-1.0 viram pixels)
            int posX = element.X <= 1.0 && element.X >= 0.0 ? (int)Math.Round(element.X * videoWidth) : (int)element.X;
            int posY = element.Y <= 1.0 && element.Y >= 0.0 ? (int)Math.Round(element.Y * videoHeight) : (int)element.Y;

            switch (element.ElementType)
            {
                case ScreenLayoutElementType.Image:
                    if (!string.IsNullOrWhiteSpace(element.ContentPath))
                    {
                        inputs.Add(element.ContentPath);
                        inputOptions.Add(string.Empty);

                        var overlayFilter = new ScreenLayoutOverlayFilter(
                            posX,
                            posY,
                            element.Opacity,
                            timeWindowStart,
                            timeWindowEnd,
                            element.FadeInMs,
                            element.FadeOutMs,
                            isVideoLoop: false);

                        filterSteps.Add(overlayFilter.Filter);
                    }
                    break;

                case ScreenLayoutElementType.Video:
                    if (!string.IsNullOrWhiteSpace(element.ContentPath))
                    {
                        inputs.Add(element.ContentPath);
                        // Clipes curtos tocam em loop pelo tempo todo da faixa, sem encerrar o stream principal
                        inputOptions.Add("-stream_loop -1");

                        var overlayFilter = new ScreenLayoutOverlayFilter(
                            posX,
                            posY,
                            element.Opacity,
                            timeWindowStart,
                            timeWindowEnd,
                            element.FadeInMs,
                            element.FadeOutMs,
                            isVideoLoop: true);

                        filterSteps.Add(overlayFilter.Filter);
                    }
                    break;

                case ScreenLayoutElementType.Text:
                    if (!string.IsNullOrWhiteSpace(element.TextContent))
                    {
                        var drawTextFilter = new ScreenLayoutDrawTextFilter(
                            element.TextContent,
                            posX,
                            posY,
                            fontSize: 24,
                            fontColor: "white",
                            opacity: element.Opacity,
                            timeWindowStart: timeWindowStart,
                            timeWindowEnd: timeWindowEnd,
                            fadeInMs: element.FadeInMs,
                            fadeOutMs: element.FadeOutMs,
                            fontFile: string.IsNullOrWhiteSpace(element.ContentPath) ? null : element.ContentPath);

                        filterSteps.Add(drawTextFilter.Filter);
                    }
                    break;

                case ScreenLayoutElementType.CustomPage:
                    if (_customPageRenderer == null)
                    {
                        _logger.LogWarning("ICustomPageRenderer não disponível; CustomPage '{Name}' ignorado", element.Name);
                        break;
                    }

                    int targetWidth = element.Width > 1.0 ? (int)element.Width : (int)Math.Round((element.Width > 0 ? element.Width : 1.0) * videoWidth);
                    int targetHeight = element.Height > 1.0 ? (int)element.Height : (int)Math.Round((element.Height > 0 ? element.Height : 1.0) * videoHeight);
                    int fps = element.AnimationFps > 0 ? element.AnimationFps : 30;

                    var renderRequest = new CustomPageRenderRequest(
                        element.HtmlContent,
                        element.CssContent,
                        element.AnimationDurationSeconds,
                        fps,
                        targetWidth,
                        targetHeight);

                    CustomPageRenderResult cachedResult = _customPageRenderer.GetCachedResult(renderRequest);

                    // Nunca renderizar na hora da transmissão: se o clipe ainda não estiver pronto, o elemento é ignorado e um aviso vai para o log
                    if (cachedResult == null ||
                        cachedResult.Status != CustomPageRenderStatus.Ready ||
                        string.IsNullOrEmpty(cachedResult.ContentPath) ||
                        !System.IO.File.Exists(cachedResult.ContentPath))
                    {
                        _logger.LogWarning(
                            "CustomPage layout element '{Name}' não está pronto (Status: {Status}); elemento ignorado para não bloquear o stream",
                            element.Name,
                            cachedResult?.Status.ToString() ?? "None");
                        break;
                    }

                    // Elemento pronto: entra no pipeline como Imagem (estático) ou Vídeo em loop (animado)
                    if (cachedResult.IsVideo)
                    {
                        inputs.Add(cachedResult.ContentPath);
                        inputOptions.Add("-stream_loop -1");

                        var overlayFilter = new ScreenLayoutOverlayFilter(
                            posX,
                            posY,
                            element.Opacity,
                            timeWindowStart,
                            timeWindowEnd,
                            element.FadeInMs,
                            element.FadeOutMs,
                            isVideoLoop: true);

                        filterSteps.Add(overlayFilter.Filter);
                    }
                    else
                    {
                        inputs.Add(cachedResult.ContentPath);
                        inputOptions.Add(string.Empty);

                        var overlayFilter = new ScreenLayoutOverlayFilter(
                            posX,
                            posY,
                            element.Opacity,
                            timeWindowStart,
                            timeWindowEnd,
                            element.FadeInMs,
                            element.FadeOutMs,
                            isVideoLoop: false);

                        filterSteps.Add(overlayFilter.Filter);
                    }
                    break;
            }
        }

        return new ScreenLayoutFilterResult(filterSteps, inputs, inputOptions);
    }
}
