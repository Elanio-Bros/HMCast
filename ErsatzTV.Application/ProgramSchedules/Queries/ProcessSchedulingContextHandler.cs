using System.Text.Json;
using System.Text.Json.Serialization;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Scheduling;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace ErsatzTV.Application.ProgramSchedules;

public class ProcessSchedulingContextHandler(IProgramScheduleRepository programScheduleRepository)
    : IRequestHandler<ProcessSchedulingContext, Option<string>>
{
    private static readonly JsonSerializerOptions Options = new()
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true
    };

    public async Task<Option<string>> Handle(ProcessSchedulingContext request, CancellationToken cancellationToken)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(request.SerializedContext);
            if (doc.RootElement.TryGetProperty(nameof(ClassicSchedulingContext.ScheduleId), out _))
            {
                var classicContext = JsonSerializer.Deserialize<ClassicSchedulingContext>(request.SerializedContext, Options);
                if (classicContext is not null && classicContext.ScheduleId > 0)
                {
                    return await GetClassicDetails(classicContext, cancellationToken);
                }
            }
        }
        catch (JsonException)
        {
            // not a valid json string, or not a context we can process
        }

        return request.SerializedContext;
    }

    private async Task<Option<string>> GetClassicDetails(
        ClassicSchedulingContext classicContext,
        CancellationToken cancellationToken)
    {
        Option<ProgramSchedule> maybeSchedule =
            await programScheduleRepository.GetById(classicContext.ScheduleId, cancellationToken);
        string scheduleName = maybeSchedule.Match(s => s.Name, () => string.Empty);

        Option<ProgramScheduleItem> maybeScheduleItem =
            await programScheduleRepository.GetItemWithCollectionsById(classicContext.ItemId, cancellationToken);

        var name = "Classic";

        ClassicContextScheduleItem item = maybeScheduleItem.Match(
            scheduleItem =>
            {
                string collectionName = scheduleItem.CollectionType switch
                {
                    CollectionType.Collection => scheduleItem.Collection.Name,
                    CollectionType.Playlist => scheduleItem.Playlist.Name,
                    CollectionType.SmartCollection => scheduleItem.SmartCollection.Name,
                    _ => null
                };

                return new ClassicContextScheduleItem(scheduleItem.Id, scheduleItem.CollectionType, collectionName);
            },
            () => new ClassicContextScheduleItem(classicContext.ItemId, null, null));

        var context = new ClassicContext(
            new ContextScheduler(name, classicContext.Scheduler),
            new ClassicContextSchedule(classicContext.ScheduleId, scheduleName),
            item,
            new ContextEnumerator(classicContext.Enumerator, classicContext.Seed, classicContext.Index));

        return JsonSerializer.Serialize(context, Options);
    }

    private sealed record ClassicContext(
        ContextScheduler Scheduler,
        ClassicContextSchedule Schedule,
        ClassicContextScheduleItem ScheduleItem,
        ContextEnumerator Enumerator);

    private sealed record ContextScheduler(string Type, string Mode);

    private sealed record ClassicContextSchedule(int Id, string Name);

    private sealed record ClassicContextScheduleItem(int Id, CollectionType? CollectionType, string CollectionName);

    private sealed record ContextEnumerator(string Name, int Seed, int Index);
}
