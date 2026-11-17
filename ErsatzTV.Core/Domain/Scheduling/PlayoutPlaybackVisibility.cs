namespace ErsatzTV.Core.Domain.Scheduling;

public static class PlayoutPlaybackVisibility
{
    public static bool IsDeliveryVisible(ProgramScheduleSourceKind sourceKind) =>
        sourceKind switch
        {
            ProgramScheduleSourceKind.Schedule => false,
            ProgramScheduleSourceKind.MediaItem => true,
            ProgramScheduleSourceKind.Playlist => true,
            ProgramScheduleSourceKind.Library => true,
            ProgramScheduleSourceKind.Folder => true,
            ProgramScheduleSourceKind.Collection => true,
            _ => true
        };

    public static bool IsPlaybackOrderVisible(ProgramScheduleSourceKind sourceKind) =>
        sourceKind switch
        {
            ProgramScheduleSourceKind.Schedule => false,
            ProgramScheduleSourceKind.MediaItem => false,
            ProgramScheduleSourceKind.Playlist => true,
            ProgramScheduleSourceKind.Library => true,
            ProgramScheduleSourceKind.Folder => true,
            ProgramScheduleSourceKind.Collection => true,
            _ => true
        };

    public static (bool DeliveryVisible, bool PlaybackOrderVisible) GetVisibility(ProgramScheduleSourceKind sourceKind) =>
        (IsDeliveryVisible(sourceKind), IsPlaybackOrderVisible(sourceKind));
}
