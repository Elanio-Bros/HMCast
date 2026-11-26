using Microsoft.Extensions.Caching.Memory;

namespace ErsatzTV.Application.FFmpegProfiles;

public record VaapiCapabilitiesViewModel(List<string> Devices, List<string> Displays);

public record GetVaapiCapabilitiesQuery : IRequest<VaapiCapabilitiesViewModel>;

public class GetVaapiCapabilitiesQueryHandler(IMemoryCache memoryCache)
    : IRequestHandler<GetVaapiCapabilitiesQuery, VaapiCapabilitiesViewModel>
{
    public Task<VaapiCapabilitiesViewModel> Handle(
        GetVaapiCapabilitiesQuery request,
        CancellationToken cancellationToken)
    {
        if (!memoryCache.TryGetValue("ffmpeg.vaapi_devices", out List<string> vaapiDevices) || vaapiDevices is null)
        {
            vaapiDevices = ["/dev/dri/renderD128"];
        }

        if (!memoryCache.TryGetValue("ffmpeg.vaapi_displays", out List<string> vaapiDisplays) || vaapiDisplays is null)
        {
            vaapiDisplays = ["drm"];
        }

        return Task.FromResult(new VaapiCapabilitiesViewModel(
            vaapiDevices.OrderBy(s => s).ToList(),
            vaapiDisplays.OrderBy(s => s).ToList()));
    }
}
