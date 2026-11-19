using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ErsatzTV.Core.Domain;

namespace ErsatzTV.Core.Scheduling;

public record ChannelTimelineEntry(
    int? PlayoutId,
    Playout Playout,
    PlayoutItem Item,
    DateTimeOffset Start,
    DateTimeOffset Finish,
    bool IsGap,
    bool IsScheduleNotGenerated = false,
    string CustomTitle = null,
    bool IsPeriodEnd = false);

public static class ChannelTimelineCalculator
{
    public const string DefaultNoFallbackText = "Sem fallback: o canal mostrará a tela de erro";
    public const string DefaultScheduleGeneratedUntilPrefix = "Programação gerada até";

    public static IReadOnlyList<ChannelTimelineEntry> Build(
        IReadOnlyList<Playout> channelPlayouts,
        IReadOnlyList<PlayoutItem> allItems,
        DateTimeOffset from,
        DateTimeOffset to,
        DateTimeOffset? scheduleGeneratedUntil = null,
        string fallbackTitle = null,
        bool distinguishHorizon = true)
    {
        if (from >= to)
        {
            return Array.Empty<ChannelTimelineEntry>();
        }

        string effectiveFallback = !string.IsNullOrWhiteSpace(fallbackTitle) && !fallbackTitle.StartsWith("Sem fallback", StringComparison.OrdinalIgnoreCase)
            ? (fallbackTitle.StartsWith("Fallback:", StringComparison.OrdinalIgnoreCase) ? fallbackTitle : $"Fallback: {fallbackTitle}")
            : DefaultNoFallbackText;

        var validPlayouts = channelPlayouts?
            .Where(p => p != null && p.IsEnabled && (!p.CompletedAt.HasValue || p.CompletedAt.Value > from))
            .ToList() ?? new List<Playout>();

        if (validPlayouts.Count == 0)
        {
            return new List<ChannelTimelineEntry>
            {
                new(null, null, null, from, to, IsGap: true, IsScheduleNotGenerated: false, CustomTitle: effectiveFallback, IsPeriodEnd: true)
            };
        }

        // Se distinguir horizonte e scheduleGeneratedUntil estiver definido e antes de 'to':
        DateTimeOffset effectiveTo = (distinguishHorizon && scheduleGeneratedUntil.HasValue && scheduleGeneratedUntil.Value < to)
            ? (scheduleGeneratedUntil.Value > from ? scheduleGeneratedUntil.Value : from)
            : to;

        DateTimeOffset searchStart = from.AddDays(-1);
        DateTimeOffset searchEnd = to.AddDays(1);

        // 1. Obter todas as janelas efetivas de todos os playouts
        var allWindows = new List<(Playout Playout, PlayoutWindow Window)>();
        foreach (Playout playout in validPlayouts)
        {
            IReadOnlyList<PlayoutWindow> eff = ChannelScheduleResolver.GetEffectiveWindows(
                playout,
                validPlayouts,
                searchStart,
                searchEnd);

            foreach (PlayoutWindow w in eff)
            {
                if (w.End > from && w.Start < effectiveTo)
                {
                    allWindows.Add((playout, w));
                }
            }
        }

        allWindows = allWindows.OrderBy(w => w.Window.Start).ToList();

        // 2. Extrair os segmentos dos itens dentro de cada janela efetiva
        var segments = new List<ChannelTimelineEntry>();
        var itemsList = allItems ?? (IReadOnlyList<PlayoutItem>)Array.Empty<PlayoutItem>();

        for (int i = 0; i < allWindows.Count; i++)
        {
            var (playout, window) = allWindows[i];
            DateTimeOffset? nextWindowStart = (i + 1 < allWindows.Count) ? allWindows[i + 1].Window.Start : null;

            // Itens deste playout que cruzam a janela
            var pItems = itemsList
                .Where(it => it.PlayoutId == playout.Id && it.StartOffset < window.End && it.FinishOffset > window.Start)
                .OrderBy(it => it.StartOffset)
                .ToList();

            for (int j = 0; j < pItems.Count; j++)
            {
                PlayoutItem item = pItems[j];
                DateTimeOffset segStart = item.StartOffset > window.Start ? item.StartOffset : window.Start;
                DateTimeOffset segFinish;

                if (playout.WindowEndBehavior == PlayoutWindowEndBehavior.CortarNoHorario)
                {
                    segFinish = item.FinishOffset < window.End ? item.FinishOffset : window.End;
                }
                else
                {
                    segFinish = item.FinishOffset;
                    if (nextWindowStart.HasValue && segFinish > nextWindowStart.Value)
                    {
                        segFinish = nextWindowStart.Value;
                    }
                }

                if (segFinish > effectiveTo)
                {
                    segFinish = effectiveTo;
                }

                // Não sobrepor com o próximo item do mesmo playout na mesma janela
                if (j + 1 < pItems.Count && segFinish > pItems[j + 1].StartOffset)
                {
                    segFinish = pItems[j + 1].StartOffset;
                }

                if (segStart < segFinish)
                {
                    segments.Add(new ChannelTimelineEntry(playout.Id, playout, item, segStart, segFinish, IsGap: false));
                }
            }
        }

        // Ordenar todos os segmentos por Start
        segments = segments.OrderBy(s => s.Start).ToList();

        // 3. Mesclar itens e preencher lacunas (gaps)
        var rawEntries = new List<ChannelTimelineEntry>();
        DateTimeOffset cursor = from;

        foreach (ChannelTimelineEntry seg in segments)
        {
            if (seg.Finish <= from)
            {
                continue;
            }

            if (seg.Start >= effectiveTo)
            {
                break;
            }

            if (seg.Start > cursor)
            {
                // Lacuna antes do item
                rawEntries.Add(new ChannelTimelineEntry(null, null, null, cursor, seg.Start, IsGap: true, IsScheduleNotGenerated: false, CustomTitle: effectiveFallback));
                cursor = seg.Start;
            }

            DateTimeOffset effectiveStart = seg.Start < cursor && rawEntries.Count > 0 ? cursor : seg.Start;
            DateTimeOffset effectiveFinish = seg.Finish;

            if (effectiveStart < effectiveFinish)
            {
                rawEntries.Add(seg with { Start = effectiveStart, Finish = effectiveFinish });
                if (effectiveFinish > cursor)
                {
                    cursor = effectiveFinish;
                }
            }
        }

        if (cursor < effectiveTo)
        {
            // Lacuna final até effectiveTo
            rawEntries.Add(new ChannelTimelineEntry(null, null, null, cursor, effectiveTo, IsGap: true, IsScheduleNotGenerated: false, CustomTitle: effectiveFallback));
            cursor = effectiveTo;
        }

        // Se o horizonte for menor que 'to' e a distinção estiver ativa:
        if (distinguishHorizon && scheduleGeneratedUntil.HasValue && scheduleGeneratedUntil.Value < to)
        {
            DateTimeOffset noticeStart = scheduleGeneratedUntil.Value > from ? scheduleGeneratedUntil.Value : from;
            string dateStr = scheduleGeneratedUntil.Value.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
            string noticeText = $"{DefaultScheduleGeneratedUntilPrefix} {dateStr}";
            rawEntries.Add(new ChannelTimelineEntry(null, null, null, noticeStart, to, IsGap: false, IsScheduleNotGenerated: true, CustomTitle: noticeText, IsPeriodEnd: true));
        }

        // 4. Unir lacunas adjacentes em uma só linha e marcar IsPeriodEnd
        var merged = new List<ChannelTimelineEntry>();
        foreach (ChannelTimelineEntry entry in rawEntries)
        {
            if (merged.Count > 0 && merged[^1].IsGap && entry.IsGap)
            {
                ChannelTimelineEntry prev = merged[^1];
                merged[^1] = prev with
                {
                    Finish = entry.Finish,
                    IsPeriodEnd = entry.Finish >= to
                };
            }
            else
            {
                bool isEnd = entry.Finish >= to;
                merged.Add(entry with { IsPeriodEnd = isEnd });
            }
        }

        return merged;
    }

    /// <summary>
    /// Implementação ingênua (SelectMany nos itens sem considerar janelas efetivas ou precedência).
    /// Utilizada exclusivamente para testes de mutação (D14).
    /// </summary>
    public static IReadOnlyList<ChannelTimelineEntry> BuildNaiveUnion(
        IReadOnlyList<Playout> channelPlayouts,
        IReadOnlyList<PlayoutItem> allItems,
        DateTimeOffset from,
        DateTimeOffset to)
    {
        if (from >= to)
        {
            return Array.Empty<ChannelTimelineEntry>();
        }

        var validPlayouts = channelPlayouts?
            .Where(p => p != null && p.IsEnabled)
            .ToList() ?? new List<Playout>();

        var validPlayoutsDict = validPlayouts.ToDictionary(p => p.Id);

        var naiveItems = (allItems ?? Array.Empty<PlayoutItem>())
            .Where(i => validPlayoutsDict.ContainsKey(i.PlayoutId) && i.Start < to.UtcDateTime && i.Finish > from.UtcDateTime)
            .OrderBy(i => i.Start)
            .ToList();

        return naiveItems.Select(i => new ChannelTimelineEntry(
            i.PlayoutId,
            validPlayoutsDict[i.PlayoutId],
            i,
            i.StartOffset,
            i.FinishOffset,
            IsGap: false)).ToList();
    }
}
