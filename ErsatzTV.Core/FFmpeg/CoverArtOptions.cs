using ErsatzTV.Core.FFmpeg.Engine.State;

namespace ErsatzTV.Core.FFmpeg;

public record CoverArtOptions(
    string ImagePath,
    ScreenLocation Location,
    int HorizontalMarginPercent,
    int VerticalMarginPercent,
    int WidthPercent);
