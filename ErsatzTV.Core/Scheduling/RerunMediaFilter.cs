using System;
using System.Collections.Generic;
using System.Linq;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Scheduling;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;

namespace ErsatzTV.Core.Scheduling;

public static class RerunMediaFilter
{
    public const int DefaultWindowDays = 7;

    public static List<MediaItem> FilterForRerun(
        List<MediaItem> candidateItems,
        IEnumerable<PlayoutHistory> history,
        DateTimeOffset now,
        int? windowDays,
        ILogger logger = null)
    {
        if (candidateItems == null || candidateItems.Count == 0)
        {
            return [];
        }

        int effectiveWindow = windowDays.HasValue && windowDays.Value > 0
            ? windowDays.Value
            : DefaultWindowDays;

        System.Collections.Generic.HashSet<int> playedIds = GetRecentMediaItemIds(history, now, effectiveWindow);

        if (playedIds.Count > 0)
        {
            List<MediaItem> reruns = candidateItems.Where(m => playedIds.Contains(m.Id)).ToList();
            if (reruns.Count > 0)
            {
                logger?.LogDebug(
                    "IsRerun ativo: filtrado de {Total} para {Filtered} itens exibidos nos ultimos {Window} dias",
                    candidateItems.Count,
                    reruns.Count,
                    effectiveWindow);
                return reruns;
            }
        }

        // Fallback seguro: se não houver histórico recente ou nenhum match na janela, retorna a coleção original
        logger?.LogDebug(
            "IsRerun ativo, mas sem historico na janela de {Window} dias; fallback para colecao completa ({Total} itens)",
            effectiveWindow,
            candidateItems.Count);

        return candidateItems;
    }

    public static System.Collections.Generic.HashSet<int> GetRecentMediaItemIds(
        IEnumerable<PlayoutHistory> history,
        DateTimeOffset now,
        int? windowDays)
    {
        var result = new System.Collections.Generic.HashSet<int>();
        if (history == null)
        {
            return result;
        }

        int effectiveWindow = windowDays.HasValue && windowDays.Value > 0
            ? windowDays.Value
            : DefaultWindowDays;

        DateTime cutoff = now.AddDays(-effectiveWindow).UtcDateTime;

        foreach (PlayoutHistory h in history)
        {
            DateTime itemTime = h.When != default ? h.When : h.Finish;
            if (itemTime < cutoff)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(h.Details))
            {
                continue;
            }

            if (int.TryParse(h.Details, out int directId))
            {
                result.Add(directId);
                continue;
            }

            try
            {
                HistoryDetails.Details details = JsonConvert.DeserializeObject<HistoryDetails.Details>(h.Details);
                if (details?.MediaItemId.HasValue == true)
                {
                    result.Add(details.MediaItemId.Value);
                }
            }
            catch
            {
                // Ignora JSON mal formatado
            }
        }

        return result;
    }
}
