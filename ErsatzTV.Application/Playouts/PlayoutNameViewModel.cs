using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using ErsatzTV.Core.Domain;

namespace ErsatzTV.Application.Playouts;

public record PlayoutNameViewModel(
    int PlayoutId,
    PlayoutScheduleKind ScheduleKind,
    string ChannelName,
    string ChannelNumber,
    ChannelPlayoutMode PlayoutMode,
    string ScheduleName,
    string ScheduleFile,
    TimeSpan? DbDailyRebuildTime,
    PlayoutBuildStatus BuildStatus,
    ProgramScheduleSourceKind SourceKind = ProgramScheduleSourceKind.Schedule,
    bool IsEnabled = true,
    PlayoutCalendarMode CalendarMode = PlayoutCalendarMode.SempreAtivo,
    PlayoutDeliveryMode DeliveryMode = PlayoutDeliveryMode.Loop,
    PlayoutRuntimeStatus RuntimeStatus = PlayoutRuntimeStatus.ActiveInTransmission,
    ChannelMode ChannelMode = ChannelMode.Television,
    PlayoutPlaybackOrder PlaybackOrder = PlayoutPlaybackOrder.Sequencial,
    PlayoutWindowEndBehavior WindowEndBehavior = PlayoutWindowEndBehavior.TerminarItemAtual,
    DateTimeOffset? CompletedAt = null,
    string SourceName = null,
    IReadOnlyList<PlayoutCalendarRuleDto> CalendarRules = null,
    TimeSpan? DailyStartTime = null,
    TimeSpan? DailyEndTime = null,
    int ChannelId = 0)
{
    [JsonIgnore]
    public Option<TimeSpan> DailyRebuildTime => Optional(DbDailyRebuildTime);

    public string ScheduleFile { get; set; } = ScheduleFile;
    public bool IsEnabled { get; set; } = IsEnabled;
    public PlayoutRuntimeStatus RuntimeStatus { get; set; } = RuntimeStatus;
    public string SourceName { get; set; } = SourceName;
}
