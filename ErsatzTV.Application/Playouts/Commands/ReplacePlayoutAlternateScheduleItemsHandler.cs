using System.Threading.Channels;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Scheduling;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Application.Playouts;

public class ReplacePlayoutAlternateScheduleItemsHandler(
    IPlayoutRepository playoutRepository,
    ChannelWriter<IBackgroundServiceRequest> channel,
    ILogger<ReplacePlayoutAlternateScheduleItemsHandler> logger)
    : IRequestHandler<ReplacePlayoutAlternateScheduleItems, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(
        ReplacePlayoutAlternateScheduleItems request,
        CancellationToken cancellationToken)
    {
        if (request.Items.Count == 0)
        {
            return BaseError.New("Playout alternate schedule items must not be empty");
        }

        try
        {
            Option<Playout> maybePlayout =
                await playoutRepository.GetByIdWithScheduleAndAlternates(request.PlayoutId, cancellationToken);

            foreach (Playout playout in maybePlayout)
            {
                var existingScheduleMap = new Dictionary<DateTimeOffset, ProgramSchedule>();
                var daysToCheck = new List<DateTimeOffset>();

                Option<PlayoutItem> maybeLastPlayoutItem =
                    await playoutRepository.GetLastPlayoutItem(request.PlayoutId, cancellationToken);

                foreach (PlayoutItem lastPlayoutItem in maybeLastPlayoutItem)
                {
                    DateTimeOffset start = DateTimeOffset.Now;
                    daysToCheck = Enumerable.Range(0, (lastPlayoutItem.StartOffset - start).Days + 1)
                        .Select(d => start.AddDays(d))
                        .ToList();

                    foreach (DateTimeOffset dayToCheck in daysToCheck)
                    {
                        ProgramSchedule schedule = AlternateScheduleSelector
                            .GetScheduleForDate(playout.ProgramScheduleAlternates, dayToCheck)
                            .Match(s => s.ProgramSchedule, playout.ProgramSchedule);

                        existingScheduleMap.Add(dayToCheck, schedule);
                    }
                }

                // exclude highest index
                int maxIndex = request.Items.Map(x => x.Index).Max();
                ReplacePlayoutAlternateSchedule highest = request.Items.First(x => x.Index == maxIndex);

                ProgramScheduleAlternate[] existing = playout.ProgramScheduleAlternates.ToArray();

                var incoming = request.Items.Except([highest]).ToList();

                var toAdd = incoming.Filter(x => existing.All(e => e.Id != x.Id)).ToList();
                var toRemoveIds = existing.Filter(e => incoming.All(m => m.Id != e.Id)).Map(e => e.Id).ToList();
                var toUpdate = incoming.Except(toAdd).ToList();

                List<ProgramScheduleAlternate> toAddEntities = toAdd.Map(add => new ProgramScheduleAlternate
                {
                    PlayoutId = playout.Id,
                    Index = add.Index,
                    ProgramScheduleId = add.ProgramScheduleId,
                    DaysOfWeek = add.DaysOfWeek,
                    DaysOfMonth = add.DaysOfMonth,
                    MonthsOfYear = add.MonthsOfYear,
                    LimitToDateRange = add.LimitToDateRange,
                    StartMonth = add.StartMonth,
                    StartDay = add.StartDay,
                    StartYear = add.StartYear,
                    EndMonth = add.EndMonth,
                    EndDay = add.EndDay,
                    EndYear = add.EndYear,
                    SpecificDates = add.SpecificDates
                }).ToList();

                List<ProgramScheduleAlternate> toUpdateEntities = toUpdate.Map(update => new ProgramScheduleAlternate
                {
                    Id = update.Id,
                    PlayoutId = playout.Id,
                    Index = update.Index,
                    ProgramScheduleId = update.ProgramScheduleId,
                    DaysOfWeek = update.DaysOfWeek,
                    DaysOfMonth = update.DaysOfMonth,
                    MonthsOfYear = update.MonthsOfYear,
                    LimitToDateRange = update.LimitToDateRange,
                    StartMonth = update.StartMonth,
                    StartDay = update.StartDay,
                    StartYear = update.StartYear,
                    EndMonth = update.EndMonth,
                    EndDay = update.EndDay,
                    EndYear = update.EndYear,
                    SpecificDates = update.SpecificDates
                }).ToList();

                await playoutRepository.ReplaceAlternateSchedules(
                    playout.Id,
                    highest.ProgramScheduleId,
                    toAddEntities,
                    toUpdateEntities,
                    toRemoveIds,
                    cancellationToken);

                if (maybeLastPlayoutItem.IsSome)
                {
                    Option<Playout> maybeUpdatedPlayout =
                        await playoutRepository.GetByIdWithScheduleAndAlternates(request.PlayoutId, cancellationToken);

                    foreach (Playout updatedPlayout in maybeUpdatedPlayout)
                    {
                        foreach (DateTimeOffset dayToCheck in daysToCheck)
                        {
                            ProgramSchedule schedule = AlternateScheduleSelector
                                .GetScheduleForDate(updatedPlayout.ProgramScheduleAlternates, dayToCheck)
                                .Match(s => s.ProgramSchedule, updatedPlayout.ProgramSchedule);

                            if (existingScheduleMap.TryGetValue(dayToCheck, out ProgramSchedule existingValue) &&
                                existingValue.Id != schedule.Id)
                            {
                                logger.LogInformation(
                                    "Alternate schedule change detected for day {Day}, schedule {One} => {Two}; will refresh playout",
                                    dayToCheck,
                                    existingValue.Name,
                                    schedule.Name);

                                await channel.WriteAsync(
                                    new BuildPlayout(request.PlayoutId, PlayoutBuildMode.Refresh),
                                    cancellationToken);

                                break;
                            }
                        }
                    }
                }
            }

            return Unit.Default;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error saving alternate schedule items");
            return BaseError.New(ex.Message);
        }
    }
}
