using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.FFmpeg;
using ErsatzTV.Core.FFmpeg.Engine.State;

namespace ErsatzTV.Core.FFmpeg;

public class FFmpegComplexFilterBuilder
{
    private bool _boxBlur;
    private Option<IDisplaySize> _padToSize = None;
    private string _pixelFormat;
    private IDisplaySize _resolution;
    private Option<IDisplaySize> _scaleToSize = None;
    private Option<string> _subtitle;
    private Option<CoverArtOptions> _coverArt;
    private Option<int> _coverArtIndex;

    public FFmpegComplexFilterBuilder WithScaling(IDisplaySize scaleToSize)
    {
        _scaleToSize = Some(scaleToSize);
        return this;
    }

    public FFmpegComplexFilterBuilder WithBlackBars(IDisplaySize padToSize)
    {
        _padToSize = Some(padToSize);
        return this;
    }

    public FFmpegComplexFilterBuilder WithInputPixelFormat(Option<string> maybePixelFormat)
    {
        foreach (string pixelFormat in maybePixelFormat)
        {
            _pixelFormat = pixelFormat;
        }

        return this;
    }

    public FFmpegComplexFilterBuilder WithCoverArt(
        Option<CoverArtOptions> coverArt,
        IDisplaySize resolution,
        Option<int> coverArtIndex)
    {
        _coverArt = coverArt;
        _resolution = resolution;
        _coverArtIndex = coverArtIndex;
        return this;
    }

    public FFmpegComplexFilterBuilder WithBoxBlur(bool boxBlur)
    {
        _boxBlur = boxBlur;
        return this;
    }

    public FFmpegComplexFilterBuilder WithSubtitleFile(Option<string> subtitleFile)
    {
        foreach (string file in subtitleFile)
        {
            string effectiveFile = file;
            string fontsDir = FileSystemLayout.ResourcesCacheFolder;

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                fontsDir = fontsDir
                    .Replace(@"\", @"/\")
                    .Replace(@":/", @"\\:/");

                effectiveFile = effectiveFile
                    .Replace(@"\", @"/\")
                    .Replace(@":/", @"\\:/");
            }

            _subtitle = $"subtitles={effectiveFile}:fontsdir={fontsDir}";
        }

        return this;
    }

    public Option<FFmpegComplexFilter> Build(
        bool videoOnly,
        int videoInput,
        int videoStreamIndex,
        int audioInput,
        Option<int> audioStreamIndex,
        bool isSong)
    {
        // since .Contains is used on pixel format, we need it to be not null
        _pixelFormat ??= string.Empty;

        var complexFilter = new StringBuilder();

        var videoLabel = $"{videoInput}:{(isSong ? "v" : videoStreamIndex.ToString(CultureInfo.InvariantCulture))}";
        string audioLabel = audioStreamIndex.Match(index => $"{audioInput}:{index}", () => "0:a");

        var videoFilterQueue = new List<string>();
        var coverArtPreprocess = new List<string>();
        string coverArtOverlay = string.Empty;

        if (isSong)
        {
            videoFilterQueue.Add("format=yuv420p");
        }

        bool scaleOrPad = _scaleToSize.IsSome || _padToSize.IsSome;
        bool usesSoftwareFilters = _padToSize.IsSome || _coverArt.IsSome;

        var softwareFilterQueue = new List<string>();
        if (usesSoftwareFilters)
        {
            if (_boxBlur)
            {
                softwareFilterQueue.Add("boxblur=40");
            }

            if (videoOnly)
            {
                softwareFilterQueue.Add("deband");
            }

            foreach (CoverArtOptions coverArt in _coverArt)
            {
                double horizontalMargin = Math.Round(coverArt.HorizontalMarginPercent / 100.0 * _resolution.Width);
                double verticalMargin = Math.Round(coverArt.VerticalMarginPercent / 100.0 * _resolution.Height);

                string position = coverArt.Location switch
                {
                    ScreenLocation.BottomLeft => $"x={horizontalMargin}:y=H-h-{verticalMargin}",
                    ScreenLocation.TopLeft => $"x={horizontalMargin}:y={verticalMargin}",
                    ScreenLocation.TopRight => $"x=W-w-{horizontalMargin}:y={verticalMargin}",
                    ScreenLocation.TopMiddle => $"x=(W-w)/2:y={verticalMargin}",
                    ScreenLocation.RightMiddle => $"x=W-w-{horizontalMargin}:y=(H-h)/2",
                    ScreenLocation.BottomMiddle => $"x=(W-w)/2:y=H-h-{verticalMargin}",
                    ScreenLocation.LeftMiddle => $"x={horizontalMargin}:y=(H-h)/2",
                    _ => $"x=W-w-{horizontalMargin}:y=H-h-{verticalMargin}"
                };

                double width = Math.Round(coverArt.WidthPercent / 100.0 * _resolution.Width);
                coverArtPreprocess.Add($"scale={width}:-1");

                coverArtOverlay = $"overlay={position}";
            }
        }

        string outputPixelFormat = null;

        _scaleToSize.IfSome(size =>
        {
            string filter = videoOnly switch
            {
                true =>
                    $"scale={size.Width}:{size.Height}:force_original_aspect_ratio=increase,crop={size.Width}:{size.Height}",
                false => $"scale={size.Width}:{size.Height}:flags=fast_bilinear"
            };

            if (!string.IsNullOrWhiteSpace(filter))
            {
                videoFilterQueue.Add(filter);
            }
        });

        if (scaleOrPad && !_boxBlur)
        {
            videoFilterQueue.Add("setsar=1");
        }

        videoFilterQueue.AddRange(softwareFilterQueue);

        _padToSize.IfSome(size => videoFilterQueue.Add($"pad={size.Width}:{size.Height}:(ow-iw)/2:(oh-ih)/2"));

        foreach (string subtitle in _subtitle)
        {
            videoFilterQueue.Add(subtitle);
        }

        if (videoFilterQueue.Count != 0 || !string.IsNullOrWhiteSpace(coverArtOverlay))
        {
            if (videoFilterQueue.Count != 0)
            {
                complexFilter.Append(CultureInfo.InvariantCulture, $"[{videoLabel}]");
                var filters = string.Join(",", videoFilterQueue);
                complexFilter.Append(filters);
            }

            if (!string.IsNullOrWhiteSpace(coverArtOverlay))
            {
                if (videoFilterQueue.Count != 0)
                {
                    complexFilter.Append("[vt];");
                }

                var coverArtLabel = $"[{audioInput + 1}:v]";
                foreach (int index in _coverArtIndex)
                {
                    coverArtLabel = $"[{audioInput + 1}:{index}]";
                }

                if (coverArtPreprocess.Count > 0)
                {
                    var joined = string.Join(",", coverArtPreprocess);
                    complexFilter.Append(CultureInfo.InvariantCulture, $"{coverArtLabel}{joined}[cap];");
                    coverArtLabel = "[cap]";
                }

                complexFilter.Append(
                    videoFilterQueue.Count != 0
                        ? $"[vt]{coverArtLabel}{coverArtOverlay}"
                        : $"[{videoLabel}]{coverArtLabel}{coverArtOverlay}");
            }

            videoLabel = "[v]";
            complexFilter.Append(videoLabel);
        }

        var filterResult = complexFilter.ToString();
        return string.IsNullOrWhiteSpace(filterResult)
            ? Option<FFmpegComplexFilter>.None
            : new FFmpegComplexFilter(filterResult, videoLabel, audioLabel, outputPixelFormat);
    }
}
