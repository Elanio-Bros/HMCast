using System;
using System.Collections.Generic;
using System.Linq;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Scheduling;
using LanguageExt;
using static LanguageExt.Prelude;

namespace ErsatzTV.Core.Scheduling;

public record ChannelScheduleResult(
    Option<Playout> ActivePlayout,
    DateTimeOffset? NextTransitionTime);

public static class ChannelScheduleResolver
{
    public static Option<Playout> ResolveActivePlayout(
        IEnumerable<Playout> channelPlayouts,
        DateTimeOffset currentTime)
    {
        if (channelPlayouts is null)
        {
            return Option<Playout>.None;
        }

        var validPlayouts = channelPlayouts
            .Where(p => p != null && p.IsEnabled && (!p.CompletedAt.HasValue || p.CompletedAt.Value > currentTime))
            .ToList();

        if (validPlayouts.Count == 0)
        {
            return Option<Playout>.None;
        }

        // Janela local ao redor de currentTime preservando o offset original
        DateTimeOffset dayStart = new DateTimeOffset(currentTime.Year, currentTime.Month, currentTime.Day, 0, 0, 0, currentTime.Offset);
        DateTimeOffset checkStart = dayStart.AddDays(-1);
        DateTimeOffset checkEnd = dayStart.AddDays(2);

        var activeCandidates = new List<Playout>();
        foreach (Playout playout in validPlayouts)
        {
            IReadOnlyList<PlayoutWindow> windows = PlayoutWindows.For(playout, checkStart, checkEnd);
            if (windows.Any(w => w.Contains(currentTime)))
            {
                activeCandidates.Add(playout);
            }
        }

        if (activeCandidates.Count == 0)
        {
            return Option<Playout>.None;
        }

        // Precedência por nível (D16):
        // Nível 4: Datas com ano
        // Nível 3: Datas sem ano
        // Nível 2: Dias da semana
        // Nível 1: Sempre ativo
        int maxLevel = activeCandidates.Max(PlayoutCollision.GetPrecedenceLevel);
        var levelCandidates = activeCandidates
            .Where(p => PlayoutCollision.GetPrecedenceLevel(p) == maxLevel)
            .ToList();

        // No mesmo nível:
        // Playouts PlayOnce (não concluídos) vão ao ar antes, na ordem de criação (Id crescente)
        var playOnceCandidates = levelCandidates
            .Where(PlayoutCollision.IsPlayOnce)
            .OrderBy(p => p.Id)
            .ToList();

        if (playOnceCandidates.Count > 0)
        {
            return Optional(playOnceCandidates[0]);
        }

        // Depois que a fila de PlayOnce terminar (ou se não houver PlayOnce), o Loop (ou Schedule) assume
        return Optional(levelCandidates.OrderBy(p => p.Id).First());
    }

    public static ChannelScheduleResult Resolve(
        IEnumerable<Playout> channelPlayouts,
        DateTimeOffset currentTime)
    {
        Option<Playout> activePlayout = ResolveActivePlayout(channelPlayouts, currentTime);

        if (channelPlayouts is null)
        {
            return new ChannelScheduleResult(activePlayout, null);
        }

        var validPlayouts = channelPlayouts
            .Where(p => p != null && p.IsEnabled && (!p.CompletedAt.HasValue || p.CompletedAt.Value > currentTime))
            .ToList();

        if (validPlayouts.Count == 0)
        {
            return new ChannelScheduleResult(activePlayout, null);
        }

        // Horizonte de transição (próximos 7 dias)
        DateTimeOffset horizonStart = currentTime.AddDays(-1);
        DateTimeOffset horizonEnd = currentTime.AddDays(7);

        var boundaryTimes = new SortedSet<DateTimeOffset>();
        foreach (Playout playout in validPlayouts)
        {
            IReadOnlyList<PlayoutWindow> windows = PlayoutWindows.For(playout, horizonStart, horizonEnd);
            foreach (PlayoutWindow w in windows)
            {
                if (w.Start > currentTime && w.Start <= horizonEnd)
                {
                    boundaryTimes.Add(w.Start);
                }

                if (w.End > currentTime && w.End <= horizonEnd)
                {
                    boundaryTimes.Add(w.End);
                }
            }

            if (playout.CompletedAt.HasValue && playout.CompletedAt.Value > currentTime && playout.CompletedAt.Value <= horizonEnd)
            {
                boundaryTimes.Add(playout.CompletedAt.Value);
            }
        }

        int activeId = activePlayout.Match(p => p.Id, () => 0);
        DateTimeOffset? nextTransition = null;

        foreach (DateTimeOffset t in boundaryTimes)
        {
            Option<Playout> atT = ResolveActivePlayout(validPlayouts, t);
            int atTId = atT.Match(p => p.Id, () => 0);

            if (atTId != activeId)
            {
                nextTransition = t;
                break;
            }
        }

        return new ChannelScheduleResult(activePlayout, nextTransition);
    }

    public static IReadOnlyList<PlayoutWindow> GetEffectiveWindows(
        Playout playout,
        IReadOnlyList<Playout> channelPlayouts,
        DateTimeOffset rangeStart,
        DateTimeOffset rangeEnd)
    {
        if (playout is null || !playout.IsEnabled || rangeStart >= rangeEnd)
        {
            return Array.Empty<PlayoutWindow>();
        }

        if (playout.CompletedAt.HasValue && playout.CompletedAt.Value <= rangeStart)
        {
            return Array.Empty<PlayoutWindow>();
        }

        IReadOnlyList<PlayoutWindow> rawWindows = PlayoutWindows.For(playout, rangeStart, rangeEnd);
        if (rawWindows.Count == 0)
        {
            return rawWindows;
        }

        int targetLevel = PlayoutCollision.GetPrecedenceLevel(playout);
        bool targetIsPlayOnce = PlayoutCollision.IsPlayOnce(playout);

        if (targetIsPlayOnce && playout.CompletedAt.HasValue)
        {
            var trimmedRaw = new List<PlayoutWindow>();
            foreach (PlayoutWindow w in rawWindows)
            {
                if (w.Start < playout.CompletedAt.Value)
                {
                    DateTimeOffset effectiveEnd = w.End < playout.CompletedAt.Value ? w.End : playout.CompletedAt.Value;
                    trimmedRaw.Add(new PlayoutWindow(w.Start, effectiveEnd));
                }
            }

            rawWindows = trimmedRaw;
        }

        if (rawWindows.Count == 0 || channelPlayouts is null || channelPlayouts.Count == 0)
        {
            return rawWindows;
        }

        var maskWindowsList = new List<PlayoutWindow>();

        foreach (Playout other in channelPlayouts)
        {
            if (other is null || !other.IsEnabled)
            {
                continue;
            }

            if (other.CompletedAt.HasValue && other.CompletedAt.Value <= rangeStart)
            {
                continue;
            }

            if (other.Id != 0 && other.Id == playout.Id)
            {
                continue;
            }

            if (other.ChannelId != 0 && playout.ChannelId != 0 && other.ChannelId != playout.ChannelId)
            {
                continue;
            }

            int otherLevel = PlayoutCollision.GetPrecedenceLevel(other);
            bool hasHigherPrecedence = false;

            if (otherLevel > targetLevel)
            {
                hasHigherPrecedence = true;
            }
            else if (otherLevel == targetLevel)
            {
                bool otherIsPlayOnce = PlayoutCollision.IsPlayOnce(other);

                if (!targetIsPlayOnce && otherIsPlayOnce)
                {
                    // Playout PlayOnce vai ao ar antes de Loop no mesmo nível
                    hasHigherPrecedence = true;
                }
                else if (targetIsPlayOnce && otherIsPlayOnce && other.Id < playout.Id)
                {
                    // PlayOnce de menor Id criado antes
                    hasHigherPrecedence = true;
                }
            }

            if (hasHigherPrecedence)
            {
                IReadOnlyList<PlayoutWindow> otherWindows = PlayoutWindows.For(other, rangeStart, rangeEnd);

                if (PlayoutCollision.IsPlayOnce(other))
                {
                    DateTimeOffset? playOnceLimit = other.CompletedAt;
                    if (!playOnceLimit.HasValue && other.Items?.Count > 0)
                    {
                        playOnceLimit = other.Items.Max(i => (DateTimeOffset)i.FinishOffset);
                    }

                    if (playOnceLimit.HasValue)
                    {
                        var trimmedWindows = new List<PlayoutWindow>();
                        foreach (PlayoutWindow w in otherWindows)
                        {
                            if (w.Start < playOnceLimit.Value)
                            {
                                DateTimeOffset effectiveEnd = w.End < playOnceLimit.Value ? w.End : playOnceLimit.Value;
                                trimmedWindows.Add(new PlayoutWindow(w.Start, effectiveEnd));
                            }
                        }

                        otherWindows = trimmedWindows;
                    }
                }

                maskWindowsList.AddRange(otherWindows);
            }
        }

        if (maskWindowsList.Count == 0)
        {
            return rawWindows;
        }

        IReadOnlyList<PlayoutWindow> mergedMasks = PlayoutWindows.MergeWindows(maskWindowsList);
        return SubtractWindows(rawWindows, mergedMasks);
    }

    public static IReadOnlyList<PlayoutWindow> SubtractWindows(
        IReadOnlyList<PlayoutWindow> source,
        IReadOnlyList<PlayoutWindow> masks)
    {
        if (source is null || source.Count == 0)
        {
            return Array.Empty<PlayoutWindow>();
        }

        if (masks is null || masks.Count == 0)
        {
            return source;
        }

        var result = new List<PlayoutWindow>();

        foreach (PlayoutWindow src in source)
        {
            var currentPieces = new List<PlayoutWindow> { src };

            foreach (PlayoutWindow mask in masks)
            {
                if (mask.End <= src.Start || mask.Start >= src.End)
                {
                    continue;
                }

                var nextPieces = new List<PlayoutWindow>();
                foreach (PlayoutWindow piece in currentPieces)
                {
                    if (mask.End <= piece.Start || mask.Start >= piece.End)
                    {
                        nextPieces.Add(piece);
                        continue;
                    }

                    if (mask.Start <= piece.Start && mask.End >= piece.End)
                    {
                        // Coberto totalmente pela máscara
                        continue;
                    }

                    if (mask.Start <= piece.Start && mask.End < piece.End)
                    {
                        // Corta à esquerda
                        nextPieces.Add(new PlayoutWindow(mask.End, piece.End));
                        continue;
                    }

                    if (mask.Start > piece.Start && mask.End >= piece.End)
                    {
                        // Corta à direita
                        nextPieces.Add(new PlayoutWindow(piece.Start, mask.Start));
                        continue;
                    }

                    if (mask.Start > piece.Start && mask.End < piece.End)
                    {
                        // Divide ao meio
                        nextPieces.Add(new PlayoutWindow(piece.Start, mask.Start));
                        nextPieces.Add(new PlayoutWindow(mask.End, piece.End));
                    }
                }

                currentPieces = nextPieces;
                if (currentPieces.Count == 0)
                {
                    break;
                }
            }

            result.AddRange(currentPieces);
        }

        return result.Where(w => w.Start < w.End).OrderBy(w => w.Start).ToList();
    }
}

public class ChannelScheduleResolverService : IChannelScheduleResolver
{
    public Option<Playout> ResolveActivePlayout(IEnumerable<Playout> channelPlayouts, DateTimeOffset currentTime) =>
        ChannelScheduleResolver.ResolveActivePlayout(channelPlayouts, currentTime);

    public ChannelScheduleResult Resolve(IEnumerable<Playout> channelPlayouts, DateTimeOffset currentTime) =>
        ChannelScheduleResolver.Resolve(channelPlayouts, currentTime);

    public IReadOnlyList<PlayoutWindow> GetEffectiveWindows(
        Playout playout,
        IReadOnlyList<Playout> channelPlayouts,
        DateTimeOffset rangeStart,
        DateTimeOffset rangeEnd) =>
        ChannelScheduleResolver.GetEffectiveWindows(playout, channelPlayouts, rangeStart, rangeEnd);
}
