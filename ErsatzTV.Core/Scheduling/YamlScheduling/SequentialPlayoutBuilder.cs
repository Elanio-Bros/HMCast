using System.Collections.Immutable;
using System.IO.Abstractions;
using System.Security.Cryptography;
using System.Text;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Core.Domain.Filler;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Scheduling;
//using ErsatzTV.Core.Scheduling.Engine;
using ErsatzTV.Core.Scheduling.YamlScheduling.Handlers;
using ErsatzTV.Core.Scheduling.YamlScheduling.Models;
using ErsatzTV.Core.Search;
using LanguageExt.UnsafeValueAccess;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace ErsatzTV.Core.Scheduling.YamlScheduling;

public class SequentialPlayoutBuilder(
    //ISchedulingEngine schedulingEngine,
    IFileSystem fileSystem,
    IConfigElementRepository configElementRepository,
    IMediaCollectionRepository mediaCollectionRepository,
    ISequentialScheduleValidator sequentialScheduleValidator,
    ILogger<SequentialPlayoutBuilder> logger)
    : ISequentialPlayoutBuilder
{
    public async Task<Either<BaseError, PlayoutBuildResult>> Build(
        DateTimeOffset start,
        Playout playout,
        PlayoutReferenceData referenceData,
        PlayoutBuildMode mode,
        CancellationToken cancellationToken)
    {
        //schedulingEngine.WithMode(mode);
        //schedulingEngine.WithSeed(playout.Seed);

        PlayoutBuildResult result = PlayoutBuildResult.Empty;

        if (playout.SourceKind == ProgramScheduleSourceKind.Playlist || string.IsNullOrWhiteSpace(playout.ScheduleFile) || !fileSystem.File.Exists(playout.ScheduleFile))
        {
            if (playout.SourceId.HasValue || playout.SourceKind == ProgramScheduleSourceKind.Playlist)
            {
                return await BuildFromDatabasePlaylist(start, playout, referenceData, mode, cancellationToken);
            }

            logger.LogWarning("Sequential schedule file {File} does not exist; aborting.", playout.ScheduleFile);
            return BaseError.New($"Sequential schedule file {playout.ScheduleFile} does not exist");
        }

        Option<YamlPlayoutDefinition> maybePlayoutDefinition =
            await LoadYamlDefinition(playout.ScheduleFile, false, cancellationToken);
        if (maybePlayoutDefinition.IsNone)
        {
            logger.LogWarning("Sequential schedule file {File} is invalid; aborting.", playout.ScheduleFile);
            return BaseError.New($"Sequential schedule file {playout.ScheduleFile} is invalid");
        }

        // using ValueUnsafe to avoid nesting
        YamlPlayoutDefinition playoutDefinition = maybePlayoutDefinition.ValueUnsafe();

        foreach (string import in playoutDefinition.Import)
        {
            try
            {
                string path = import;
                if (!File.Exists(import))
                {
                    path = Path.Combine(
                        Path.GetDirectoryName(playout.ScheduleFile) ?? string.Empty,
                        import ?? string.Empty);
                    if (!File.Exists(path))
                    {
                        logger.LogError("YAML playout import {File} does not exist.", path);
                        return result;
                    }
                }

                Option<YamlPlayoutDefinition> maybeImportedDefinition =
                    await LoadYamlDefinition(path, true, cancellationToken);
                foreach (YamlPlayoutDefinition importedDefinition in maybeImportedDefinition)
                {
                    IEnumerable<YamlPlayoutContentItem> contentToAdd = importedDefinition.Content
                        .Where(c => playoutDefinition.Content.All(c2 => !string.Equals(
                            c2.Key,
                            c.Key,
                            StringComparison.OrdinalIgnoreCase)));

                    playoutDefinition.Content.AddRange(contentToAdd);

                    IEnumerable<YamlPlayoutSequenceItem> sequencesToAdd = importedDefinition.Sequence
                        .Where(s => playoutDefinition.Sequence.All(s2 => !string.Equals(
                            s2.Key,
                            s.Key,
                            StringComparison.OrdinalIgnoreCase)));

                    playoutDefinition.Sequence.AddRange(sequencesToAdd);
                }

                if (maybeImportedDefinition.IsNone)
                {
                    logger.LogWarning("YAML playout import {File} is invalid; aborting.", import);
                    return BaseError.New($"YAML playout import {import} is invalid");
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unexpected exception loading YAML playout import");
                return BaseError.New($"Unexpected exception loading YAML playout import: {ex}");
            }
        }

        int daysToBuild = await GetDaysToBuild(cancellationToken);
        DateTimeOffset finish = start.AddDays(daysToBuild);

        IReadOnlyList<Playout> channelPlayouts = referenceData?.ChannelPlayouts ?? new[] { playout };
        IReadOnlyList<PlayoutWindow> effectiveWindows = ChannelScheduleResolver.GetEffectiveWindows(
            playout,
            channelPlayouts,
            start,
            finish);

        if (effectiveWindows.Count == 0)
        {
            logger.LogInformation("YAML Playout {PlayoutId} has no effective windows between {Start} and {Finish}", playout.Id, start, finish);
            return result with
            {
                RemoveBefore = start,
                ClearItems = mode is PlayoutBuildMode.Reset
            };
        }

        Dictionary<YamlPlayoutInstruction, IYamlPlayoutHandler> handlers = new();
        Dictionary<string, List<YamlPlayoutInstruction>> fillerSequences = new();
        var enumeratorCache = new EnumeratorCache(mediaCollectionRepository, logger);

        var context = new YamlPlayoutContext(playout, playoutDefinition, 1)
        {
            CurrentTime = start

            // no need to init default value and throw off visited count
            // InstructionIndex = 0
        };

        //schedulingEngine.BuildBetween(start, finish);

        // logger.LogDebug(
        //     "Default yaml context from {Start} to {Finish}, instruction {Instruction}",
        //     context.CurrentTime,
        //     finish,
        //     context.InstructionIndex);

        // remove old items
        // importantly, this should not remove their history
        result = result with { RemoveBefore = start };
        //schedulingEngine.RemoveBefore(start);

        //schedulingEngine.RestoreOrReset(Optional(playout.Anchor));

        // load saved state
        if (mode is not PlayoutBuildMode.Reset)
        {
            foreach (PlayoutAnchor prevAnchor in Optional(playout.Anchor))
            {
                context.Reset(prevAnchor, start);
            }
        }
        else
        {
            // reset (remove items and "currently active" history)

            // for testing
            // start = start.AddHours(-2);

            // erase items, not history
            result = result with { ClearItems = true };

            // remove any future or "currently active" history items
            // this prevents "walking" the playout forward by repeatedly resetting
            var toRemove = new List<PlayoutHistory>();
            toRemove.AddRange(
                referenceData.PlayoutHistory.Filter(h =>
                    h.When > start.UtcDateTime || h.When <= start.UtcDateTime && h.Finish >= start.UtcDateTime));
            foreach (PlayoutHistory history in toRemove)
            {
                result.HistoryToRemove.Add(history.Id);
            }
        }

        // logger.LogDebug(
        //     "Saved yaml context from {Start} to {Finish}, instruction {Instruction}",
        //     context.CurrentTime,
        //     finish,
        //     context.InstructionIndex);

        // apply all (filtered) history
        var filteredHistory = referenceData.PlayoutHistory.ToList();
        filteredHistory.RemoveAll(h => result.HistoryToRemove.Contains(h.Id));
        var applyHistoryHandler = new YamlPlayoutApplyHistoryHandler(enumeratorCache);
        foreach (YamlPlayoutContentItem contentItem in playoutDefinition.Content)
        {
            // if (!Enum.TryParse(contentItem.Order, true, out PlaybackOrder playbackOrder))
            // {
            //     continue;
            // }
            //
            // switch (contentItem)
            // {
            //     case YamlPlayoutContentCollectionItem collectionItem:
            //         // also applies history
            //         await schedulingEngine.AddCollection(
            //             collectionItem.Key,
            //             collectionItem.Collection,
            //             playbackOrder);
            //         break;
            // }

            await applyHistoryHandler.Handle(
                filteredHistory.ToImmutableList(),
                context,
                contentItem,
                logger,
                cancellationToken);
        }

        if (mode is PlayoutBuildMode.Reset)
        {
            // handle all on-reset instructions
            foreach (YamlPlayoutInstruction instruction in playoutDefinition.Reset)
            {
                Option<IYamlPlayoutHandler> maybeHandler = GetHandlerForInstruction(
                    handlers,
                    enumeratorCache,
                    instruction);

                foreach (IYamlPlayoutHandler handler in maybeHandler)
                {
                    if (!handler.Reset)
                    {
                        logger.LogInformation(
                            "Skipping unsupported reset instruction {Instruction}",
                            instruction.GetType().Name);
                    }
                    else
                    {
                        await handler.Handle(
                            context,
                            instruction,
                            mode,
                            _ => Task.CompletedTask,
                            logger,
                            cancellationToken);
                    }
                }
            }
        }

        if (DetectCycle(context.Definition))
        {
            logger.LogError("YAML sequence contains a cycle; unable to build playout");
            return BaseError.New("YAML sequence contains a cycle; unable to build playout");
        }

        var flattenCount = 0;
        while (context.Definition.Playout.Any(x => x is YamlPlayoutSequenceInstruction))
        {
            if (flattenCount > 100)
            {
                logger.LogError(
                    "YAML playout definition contains sequence nesting that is too deep; this introduces undefined behavior");
                break;
            }

            FlattenSequences(context, context.Definition.Playout);
            flattenCount++;
        }

        // flatten each schedule's playout the same way as the default playout
        foreach (YamlPlayoutScheduleItem schedule in context.Definition.Schedules)
        {
            var scheduleFlattenCount = 0;
            while (schedule.Playout.Any(x => x is YamlPlayoutSequenceInstruction))
            {
                if (scheduleFlattenCount > 100)
                {
                    logger.LogError(
                        "YAML schedule '{Schedule}' contains sequence nesting that is too deep; this introduces undefined behavior",
                        schedule.Name);
                    break;
                }

                FlattenSequences(context, schedule.Playout);
                scheduleFlattenCount++;
            }
        }

        context.RestoreSequenceOrders();

        int currentWindowIndex = 0;
        if (context.CurrentTime < effectiveWindows[0].Start)
        {
            context.CurrentTime = effectiveWindows[0].Start;
        }

        // handle all playout instructions
        while (context.CurrentTime < finish)
        {
            while (currentWindowIndex < effectiveWindows.Count && context.CurrentTime >= effectiveWindows[currentWindowIndex].End)
            {
                currentWindowIndex++;
                if (currentWindowIndex < effectiveWindows.Count)
                {
                    context.CurrentTime = effectiveWindows[currentWindowIndex].Start;
                }
            }

            if (currentWindowIndex >= effectiveWindows.Count)
            {
                break;
            }

            if (context.CurrentTime < effectiveWindows[currentWindowIndex].Start)
            {
                context.CurrentTime = effectiveWindows[currentWindowIndex].Start;
            }
            // select the active schedule (if any) for the current time; a null name means the default playout
            string activeScheduleName = null;
            foreach (YamlPlayoutScheduleItem activeSchedule in
                     AlternateScheduleSelector.GetScheduleForDate(context.Definition.Schedules, context.CurrentTime))
            {
                activeScheduleName = activeSchedule.Name;
            }

            if (!string.Equals(activeScheduleName, context.ActiveSchedule, StringComparison.Ordinal))
            {
                logger.LogDebug(
                    "Switching sequential playout to schedule {Schedule} at {Time}",
                    activeScheduleName ?? "(default)",
                    context.CurrentTime);

                context.SwitchToSchedule(activeScheduleName);

                // split the EPG guide group at the schedule boundary
                context.AdvanceGuideGroup();
            }

            List<YamlPlayoutInstruction> instructions = context.CurrentInstructions;

            if (context.InstructionIndex >= instructions.Count)
            {
                logger.LogInformation("Reached the end of the YAML playout definition; stopping");
                break;
            }

            YamlPlayoutInstruction instruction = instructions[context.InstructionIndex];
            //logger.LogDebug("Current playout instruction: {Instruction}", instruction.GetType().Name);

            Option<IYamlPlayoutHandler> maybeHandler = GetHandlerForInstruction(handlers, enumeratorCache, instruction);

            foreach (IYamlPlayoutHandler handler in maybeHandler)
            {
                if (!await handler.Handle(context, instruction, mode, ExecuteSequenceLocal, logger, cancellationToken))
                {
                    logger.LogInformation("YAML playout instruction handler failed");
                }

                continue;

                async Task ExecuteSequenceLocal(string sequence)
                {
                    await ExecuteSequence(
                        handlers,
                        fillerSequences,
                        enumeratorCache,
                        mode,
                        context,
                        sequence,
                        cancellationToken);
                }
            }

            if (!instruction.ChangesIndex)
            {
                //logger.LogDebug("Moving to next instruction");
                context.InstructionIndex++;
            }
        }

        result = CleanUpHistory(referenceData, start, result);

        DateTime maxTime = context.CurrentTime.UtcDateTime;
        if (context.AddedItems.Count > 0)
        {
            maxTime = context.AddedItems.Max(i => i.Finish);
        }

        var anchor = new PlayoutAnchor
        {
            NextStart = maxTime,
            Context = context.Serialize()
        };

        context.AdvanceGuideGroup();

        // logger.LogDebug(
        //     "Saving yaml context at {Start}, instruction {Instruction}",
        //     maxTime,
        //     context.InstructionIndex);

        playout.Anchor = anchor;

        result.AddedItems.AddRange(context.AddedItems);
        result.AddedHistory.AddRange(context.AddedHistory);

        return result;
    }

    private async Task ExecuteSequence(
        Dictionary<YamlPlayoutInstruction, IYamlPlayoutHandler> handlers,
        Dictionary<string, List<YamlPlayoutInstruction>> fillerSequences,
        EnumeratorCache enumeratorCache,
        PlayoutBuildMode mode,
        YamlPlayoutContext context,
        string sequence,
        CancellationToken cancellationToken)
    {
        List<YamlPlayoutInstruction> sequenceInstructions = GetFillerSequenceInstructions(
            context,
            fillerSequences,
            sequence);

        foreach (YamlPlayoutInstruction instruction in sequenceInstructions)
        {
            //logger.LogDebug("Current playout instruction: {Instruction}", instruction.GetType().Name);

            Option<IYamlPlayoutHandler> maybeHandler = GetHandlerForInstruction(handlers, enumeratorCache, instruction);

            foreach (IYamlPlayoutHandler handler in maybeHandler)
            {
                if (!await handler.Handle(
                        context,
                        instruction,
                        mode,
                        _ => Task.CompletedTask,
                        logger,
                        cancellationToken))
                {
                    logger.LogInformation("YAML playout instruction handler failed");
                }
            }
        }
    }

    // nested sequences are expanded once per build so their (cloned) instructions keep reusing the same handlers;
    // cycles are rejected before any filler sequence executes
    private static List<YamlPlayoutInstruction> GetFillerSequenceInstructions(
        YamlPlayoutContext context,
        Dictionary<string, List<YamlPlayoutInstruction>> fillerSequences,
        string sequence)
    {
        if (fillerSequences.TryGetValue(sequence, out List<YamlPlayoutInstruction> cached))
        {
            return cached;
        }

        var result = new List<YamlPlayoutInstruction>();

        IEnumerable<YamlPlayoutInstruction> rawInstructions = context.Definition.Sequence
            .Filter(s => s.Key == sequence)
            .HeadOrNone()
            .Map(s => s.Items)
            .Flatten();

        foreach (YamlPlayoutInstruction instruction in rawInstructions)
        {
            if (instruction is not YamlPlayoutSequenceInstruction sequenceInstruction)
            {
                result.Add(instruction);
                continue;
            }

            List<YamlPlayoutInstruction> nestedInstructions = GetFillerSequenceInstructions(
                context,
                fillerSequences,
                sequenceInstruction.Sequence);

            if (!string.IsNullOrWhiteSpace(sequenceInstruction.CustomTitle))
            {
                nestedInstructions = nestedInstructions
                    .Map(i =>
                    {
                        YamlPlayoutInstruction copy = i.Clone();
                        copy.CustomTitle = sequenceInstruction.CustomTitle;
                        return copy;
                    })
                    .ToList();
            }

            int repeat = sequenceInstruction.Repeat > 0 ? sequenceInstruction.Repeat : 1;
            for (var r = 0; r < repeat; r++)
            {
                result.AddRange(nestedInstructions);
            }
        }

        fillerSequences.Add(sequence, result);
        return result;
    }

    private static bool DetectCycle(YamlPlayoutDefinition definition)
    {
        var graph = new AdjGraph();

        foreach (YamlPlayoutSequenceItem sequence in definition.Sequence)
        {
            foreach (YamlPlayoutSequenceInstruction instruction in
                     sequence.Items.OfType<YamlPlayoutSequenceInstruction>())
            {
                graph.AddEdge(sequence.Key, instruction.Sequence);
            }
        }

        return graph.HasAnyCycle();
    }

    private async Task<int> GetDaysToBuild(CancellationToken cancellationToken) =>
        await configElementRepository
            .GetValue<int>(ConfigElementKey.PlayoutDaysToBuild, cancellationToken)
            .IfNoneAsync(2);

    private static void FlattenSequences(YamlPlayoutContext context, List<YamlPlayoutInstruction> playout)
    {
        var rawInstructions = playout.ToImmutableList();
        playout.Clear();

        foreach (YamlPlayoutInstruction instruction in rawInstructions)
        {
            switch (instruction)
            {
                case YamlPlayoutSequenceInstruction sequenceInstruction:
                    List<YamlPlayoutInstruction> sequenceInstructions = context.Definition.Sequence
                        .Filter(s => s.Key == sequenceInstruction.Sequence)
                        .HeadOrNone()
                        .Map(s => s.Items)
                        .Flatten()
                        .ToList();

                    var sequenceGuid = Guid.NewGuid();
                    string sequenceFingerprint = Convert.ToHexString(SHA256.HashData(
                        Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(sequenceInstructions, Formatting.None))));
                    int repeat = sequenceInstruction.Repeat > 0 ? sequenceInstruction.Repeat : 1;

                    for (var r = 0; r < repeat; r++)
                    {
                        // insert independent instructions so each flattened sequence keeps its own shuffle state
                        for (var index = 0; index < sequenceInstructions.Count; index++)
                        {
                            YamlPlayoutInstruction instructionCopy = sequenceInstructions[index].Clone();
                            instructionCopy.SequenceKey = sequenceInstruction.Sequence;
                            instructionCopy.SequenceGuid = sequenceGuid;
                            instructionCopy.SequenceIndex = r * sequenceInstructions.Count + index;
                            instructionCopy.SequenceShuffled = false;
                            instructionCopy.SequenceFingerprint = sequenceFingerprint;

                            // copy custom title
                            if (!string.IsNullOrWhiteSpace(sequenceInstruction.CustomTitle))
                            {
                                instructionCopy.CustomTitle = sequenceInstruction.CustomTitle;
                            }

                            playout.Add(instructionCopy);
                        }
                    }

                    break;
                default:
                    playout.Add(instruction);
                    break;
            }
        }
    }

    private static Option<IYamlPlayoutHandler> GetHandlerForInstruction(
        Dictionary<YamlPlayoutInstruction, IYamlPlayoutHandler> handlers,
        EnumeratorCache enumeratorCache,
        YamlPlayoutInstruction instruction)
    {
        if (handlers.TryGetValue(instruction, out IYamlPlayoutHandler handler))
        {
            return Optional(handler);
        }

        handler = instruction switch
        {
            YamlPlayoutRepeatInstruction => new YamlPlayoutRepeatHandler(),
            YamlPlayoutWaitUntilInstruction => new YamlPlayoutWaitUntilHandler(),
            YamlPlayoutEpgGroupInstruction => new YamlPlayoutEpgGroupHandler(),
            YamlPlayoutShuffleSequenceInstruction => new YamlPlayoutShuffleSequenceHandler(),
            YamlPlayoutPreRollInstruction => new YamlPlayoutPreRollHandler(),
            YamlPlayoutPostRollInstruction => new YamlPlayoutPostRollHandler(),
            YamlPlayoutMidRollInstruction => new YamlPlayoutMidRollHandler(),

            YamlPlayoutSkipItemsInstruction => new YamlPlayoutSkipItemsHandler(enumeratorCache),
            YamlPlayoutSkipToItemInstruction => new YamlPlayoutSkipToItemHandler(enumeratorCache),
            YamlPlayoutRewindInstruction => new YamlPlayoutRewindHandler(),

            // content handlers
            YamlPlayoutAllInstruction => new YamlPlayoutAllHandler(enumeratorCache),
            YamlPlayoutCountInstruction => new YamlPlayoutCountHandler(enumeratorCache),
            YamlPlayoutDurationInstruction => new YamlPlayoutDurationHandler(enumeratorCache),
            YamlPlayoutPadToNextInstruction => new YamlPlayoutPadToNextHandler(enumeratorCache),
            YamlPlayoutPadUntilInstruction => new YamlPlayoutPadUntilHandler(enumeratorCache),

            _ => null
        };

        if (handler != null)
        {
            handlers.Add(instruction, handler);
        }

        return Optional(handler);
    }

    private async Task<Option<YamlPlayoutDefinition>> LoadYamlDefinition(
        string fileName,
        bool isImport,
        CancellationToken cancellationToken)
    {
        try
        {
            string yaml = await File.ReadAllTextAsync(fileName, cancellationToken);
            if (!await sequentialScheduleValidator.ValidateSchedule(yaml, isImport))
            {
                return Option<YamlPlayoutDefinition>.None;
            }

            IDeserializer deserializer = new DeserializerBuilder()
                .WithNamingConvention(CamelCaseNamingConvention.Instance)
                .WithTypeDiscriminatingNodeDeserializer(o =>
                {
                    var contentKeyMappings = new Dictionary<string, Type>
                    {
                        { "collection", typeof(YamlPlayoutContentCollectionItem) },
                        { "marathon", typeof(YamlPlayoutContentMarathonItem) },
                        { "playlist", typeof(YamlPlayoutContentPlaylistItem) },
                        { "search", typeof(YamlPlayoutContentSearchItem) },
                        { "show", typeof(YamlPlayoutContentShowItem) },
                        { "smart_collection", typeof(YamlPlayoutContentSmartCollectionItem) }
                    };

                    o.AddUniqueKeyTypeDiscriminator<YamlPlayoutContentItem>(contentKeyMappings);

                    var instructionKeyMappings = new Dictionary<string, Type>
                    {
                        { "all", typeof(YamlPlayoutAllInstruction) },
                        { "count", typeof(YamlPlayoutCountInstruction) },
                        { "duration", typeof(YamlPlayoutDurationInstruction) },
                        { "epg_group", typeof(YamlPlayoutEpgGroupInstruction) },
                        { "pad_to_next", typeof(YamlPlayoutPadToNextInstruction) },
                        { "pad_until", typeof(YamlPlayoutPadUntilInstruction) },
                        { "pre_roll", typeof(YamlPlayoutPreRollInstruction) },
                        { "post_roll", typeof(YamlPlayoutPostRollInstruction) },
                        { "mid_roll", typeof(YamlPlayoutMidRollInstruction) },
                        { "repeat", typeof(YamlPlayoutRepeatInstruction) },
                        { "rewind", typeof(YamlPlayoutRewindInstruction) },
                        { "sequence", typeof(YamlPlayoutSequenceInstruction) },
                        { "shuffle_sequence", typeof(YamlPlayoutShuffleSequenceInstruction) },
                        { "skip_items", typeof(YamlPlayoutSkipItemsInstruction) },
                        { "skip_to_item", typeof(YamlPlayoutSkipToItemInstruction) },
                        { "wait_until", typeof(YamlPlayoutWaitUntilInstruction) }
                    };

                    o.AddUniqueKeyTypeDiscriminator<YamlPlayoutInstruction>(instructionKeyMappings);
                })
                .Build();

            return deserializer.Deserialize<YamlPlayoutDefinition>(yaml);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Error loading YAML playout definition");
            return Option<YamlPlayoutDefinition>.None;
        }
    }

    private static PlayoutBuildResult CleanUpHistory(
        PlayoutReferenceData referenceData,
        DateTimeOffset start,
        PlayoutBuildResult result)
    {
        var groups = new Dictionary<string, List<PlayoutHistory>>();
        foreach (PlayoutHistory history in referenceData.PlayoutHistory)
        {
            if (!groups.TryGetValue(history.Key, out List<PlayoutHistory> group))
            {
                group = [];
                groups[history.Key] = group;
            }

            group.Add(history);
        }

        foreach ((string _, List<PlayoutHistory> group) in groups)
        {
            //logger.LogDebug("History key {Key} has {Count} items in group", key, group.Count);
            Option<DateTime> whenToKeep = group
                .Filter(h => h.Finish < start.UtcDateTime)
                .OrderByDescending(h => h.When)
                .Map(h => h.When)
                .HeadOrNone();

            foreach (DateTime toKeep in whenToKeep)
            {
                // keep the most recent item from each history group that has already been played completely
                IEnumerable<PlayoutHistory> toDelete = group
                    .Filter(h => h.Finish < start.UtcDateTime)
                    .Filter(h => h.When != toKeep);

                foreach (PlayoutHistory delete in toDelete)
                {
                    result.HistoryToRemove.Add(delete.Id);
                }
            }
        }

        return result;
    }

    private async Task<Either<BaseError, PlayoutBuildResult>> BuildFromDatabasePlaylist(
        DateTimeOffset start,
        Playout playout,
        PlayoutReferenceData referenceData,
        PlayoutBuildMode mode,
        CancellationToken cancellationToken)
    {
        int playlistId = playout.SourceId ?? 0;
        if (playlistId <= 0)
        {
            logger.LogWarning("Playout {PlayoutId} has no Playlist SourceId configured; aborting.", playout.Id);
            return PlayoutBuildResult.Empty;
        }

        Dictionary<PlaylistItem, List<MediaItem>> itemMap =
            await mediaCollectionRepository.GetPlaylistItemMap(playlistId, cancellationToken);

        if (itemMap == null || itemMap.Count == 0)
        {
            logger.LogWarning("Playlist {PlaylistId} for playout {PlayoutId} has no items; aborting.", playlistId, playout.Id);
            return PlayoutBuildResult.Empty;
        }

        var orderedPlaylistItems = itemMap.Keys.OrderBy(k => k.Index).ToList();
        var queue = new List<CommercialQueueItem>();

        foreach (PlaylistItem playlistItem in orderedPlaylistItems)
        {
            if (!itemMap.TryGetValue(playlistItem, out List<MediaItem> items) || items == null || items.Count == 0)
            {
                continue;
            }

            List<MediaItem> candidateItems = items;
            if (playlistItem.IsRerun)
            {
                candidateItems = RerunMediaFilter.FilterForRerun(
                    items,
                    referenceData?.PlayoutHistory,
                    start,
                    playlistItem.RerunWindowDays,
                    logger);
            }

            List<MediaItem> sortedItems = playlistItem.PlaybackOrder switch
            {
                PlaybackOrder.Shuffle or PlaybackOrder.Random => candidateItems.OrderBy(_ => new Random(playout.Seed).Next()).ToList(),
                _ => candidateItems
            };

            if (playlistItem.Count.HasValue && !playlistItem.PlayAll && playlistItem.Count.Value > 0)
            {
                sortedItems = sortedItems.Take(playlistItem.Count.Value).ToList();
            }

            // Suporte a Comerciais Inline do HMCast 3.0 (PlaylistItemCommercial)
            if (playlistItem.Commercials != null && playlistItem.Commercials.Count > 0)
            {
                List<CommercialQueueItem> queueItems = CommercialPlayoutBuilder.BuildPlaylistQueueItems(
                    playlistItem,
                    sortedItems,
                    mediaCollectionRepository,
                    new Random(playout.Seed));

                queue.AddRange(queueItems);
            }
            else
            {
                foreach (MediaItem item in sortedItems)
                {
                    TimeSpan duration = CommercialPlayoutBuilder.GetMediaDuration(item);
                    if (duration <= TimeSpan.Zero) duration = TimeSpan.FromMinutes(30);
                    queue.Add(new CommercialQueueItem(item, FillerKind.None, TimeSpan.Zero, duration));
                }
            }
        }

        if (queue.Count == 0)
        {
            logger.LogWarning("Playlist {PlaylistId} resolved 0 media items; aborting.", playlistId);
            return PlayoutBuildResult.Empty;
        }

        // Aplicar regras de PlaybackOrder e DeliveryMode do Playout (HMCast 3.0, D17, D19)
        if (playout.PlaybackOrder == PlayoutPlaybackOrder.Aleatorio)
        {
            var random = new Random(playout.Seed != 0 ? playout.Seed : (int)DateTime.UtcNow.Ticks);
            queue = queue.OrderBy(_ => random.Next()).ToList();
        }

        int queueIndex = 0;
        if (playout.PlaybackOrder == PlayoutPlaybackOrder.Sequencial)
        {
            if (mode is PlayoutBuildMode.Reset)
            {
                queueIndex = 0;
            }
            else
            {
                if (referenceData?.ExistingItems?.Count > 0)
                {
                    int? lastMediaId = referenceData.ExistingItems
                        .OrderBy(i => i.Finish)
                        .LastOrDefault()?.MediaItemId;

                    if (lastMediaId.HasValue)
                    {
                        int found = queue.FindIndex(q => q.MediaItem.Id == lastMediaId.Value);
                        if (found >= 0)
                        {
                            queueIndex = (found + 1) % queue.Count;
                        }
                    }
                }
                else if (playout.Anchor?.ScheduleItemsEnumeratorState != null)
                {
                    queueIndex = playout.Anchor.ScheduleItemsEnumeratorState.Index % queue.Count;
                }
            }
        }

        IReadOnlyList<Playout> channelPlayouts = referenceData?.ChannelPlayouts ?? new[] { playout };
        int daysToBuild = playout.DaysToBuild > 0 ? playout.DaysToBuild : await GetDaysToBuild(cancellationToken);
        DateTimeOffset targetEnd = start.AddDays(daysToBuild);

        IReadOnlyList<PlayoutWindow> effectiveWindows = ChannelScheduleResolver.GetEffectiveWindows(
            playout,
            channelPlayouts,
            start,
            targetEnd);

        if (effectiveWindows.Count == 0)
        {
            logger.LogInformation("Playout {PlayoutId} has no effective windows between {Start} and {TargetEnd}", playout.Id, start, targetEnd);
            return PlayoutBuildResult.Empty with
            {
                RemoveBefore = start,
                ClearItems = mode is PlayoutBuildMode.Reset
            };
        }

        var itemsToAdd = new List<PlayoutItem>();

        foreach (PlayoutWindow window in effectiveWindows)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            DateTimeOffset current = window.Start;

            while (current < window.End && !cancellationToken.IsCancellationRequested)
            {
                CommercialQueueItem queueItem = queue[queueIndex % queue.Count];
                TimeSpan duration = queueItem.Duration;
                if (duration <= TimeSpan.Zero)
                {
                    duration = TimeSpan.FromMinutes(30);
                }

                DateTimeOffset itemFinish = current.Add(duration);

                var playoutItem = new PlayoutItem
                {
                    PlayoutId = playout.Id,
                    MediaItemId = queueItem.MediaItem.Id,
                    Start = current.UtcDateTime,
                    Finish = itemFinish.UtcDateTime,
                    InPoint = queueItem.InPoint,
                    OutPoint = queueItem.InPoint + duration,
                    FillerKind = queueItem.FillerKind
                };

                itemsToAdd.Add(playoutItem);
                current = itemFinish;
                queueIndex++;

                if (playout.DeliveryMode == PlayoutDeliveryMode.PlayOnce && queueIndex >= queue.Count)
                {
                    playout.CompletedAt = itemFinish;
                    goto AllPlaylistWindowsDone;
                }
            }
        }
AllPlaylistWindowsDone:

        if (playout.CompletedAt == null)
        {
            playout.Anchor ??= new PlayoutAnchor();
            playout.Anchor.ScheduleItemsEnumeratorState = new CollectionEnumeratorState
            {
                Index = queueIndex % queue.Count,
                Seed = playout.Seed
            };
            playout.Anchor.NextStart = itemsToAdd.Count > 0 ? itemsToAdd.Last().Finish : start.UtcDateTime;
        }
        else
        {
            playout.Anchor = null;
        }

        logger.LogInformation(
            "Built {Count} items for database playlist playout {PlayoutId} ({DeliveryMode})",
            itemsToAdd.Count,
            playout.Id,
            playout.DeliveryMode);

        PlayoutBuildResult result = PlayoutBuildResult.Empty with
        {
            AddedItems = itemsToAdd,
            RemoveBefore = start,
            ClearItems = mode is PlayoutBuildMode.Reset
        };

        return result;
    }

    private Task<List<MediaItem>> ResolveCommercialMediaItems(
        CommercialPreset preset,
        CancellationToken cancellationToken) =>
        CommercialPlayoutBuilder.ResolveCommercialMediaItems(preset, mediaCollectionRepository, cancellationToken);

    private static TimeSpan GetMediaDuration(MediaItem mediaItem) =>
        CommercialPlayoutBuilder.GetMediaDuration(mediaItem);
}
