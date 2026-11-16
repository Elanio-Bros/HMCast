using System;
using System.Collections.Generic;
using System.Linq;
using ErsatzTV.Core.Domain;

namespace ErsatzTV.Core.Scheduling;

public record ChannelTimelineEntry(
    int? PlayoutId,
    Playout Playout,
    PlayoutItem Item,
    DateTimeOffset Start,
    DateTimeOffset Finish,
    bool IsGap);

public static class ChannelTimelineCalculator
{
    public static IReadOnlyList<ChannelTimelineEntry> Build(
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
            .Where(p => p != null && p.IsEnabled && (!p.CompletedAt.HasValue || p.CompletedAt.Value > from))
            .ToList() ?? new List<Playout>();

        if (validPlayouts.Count == 0)
        {
            return new List<ChannelTimelineEntry>
            {
                new(null, null, null, from, to, IsGap: true)
            };
        }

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
                if (w.End > from && w.Start < to)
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
        var result = new List<ChannelTimelineEntry>();
        DateTimeOffset cursor = from;

        foreach (ChannelTimelineEntry seg in segments)
        {
            if (seg.Finish <= from)
            {
                continue;
            }

            if (seg.Start >= to)
            {
                break;
            }

            if (seg.Start > cursor)
            {
                // Lacuna antes do item
                result.Add(new ChannelTimelineEntry(null, null, null, cursor, seg.Start, IsGap: true));
                cursor = seg.Start;
            }

            DateTimeOffset effectiveStart = seg.Start < cursor && result.Count > 0 ? cursor : seg.Start;
            DateTimeOffset effectiveFinish = seg.Finish;

            if (effectiveStart < effectiveFinish)
            {
                result.Add(seg with { Start = effectiveStart, Finish = effectiveFinish });
                if (effectiveFinish > cursor)
                {
                    cursor = effectiveFinish;
                }
            }
        }

        if (cursor < to)
        {
            // Lacuna final até 'to'
            result.Add(new ChannelTimelineEntry(null, null, null, cursor, to, IsGap: true));
        }

        return result;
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
